using CourseScheduling.Api.Common;
using CourseScheduling.Api.Features.Groups;
using CourseScheduling.Domain;
using CourseScheduling.Domain.Entities;
using CourseScheduling.Domain.LectureSplitting;
using CourseScheduling.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace CourseScheduling.Api.Features.LectureSplitting;

/// <summary>
/// Lecture Splitting: reads, previews and saves a course's manual lecture distribution. The rules live in
/// <c>CourseScheduling.Domain.LectureSplitting</c> (pure, unit-tested); this class only loads data, calls them and writes.
/// A save never rewrites a session's groups, time, room or staff: it can only link, unlink or (on the user's explicit choice) delete
/// sessions of a batch that is being removed. Every write runs under the term lock, checks the plan version and the impact hash.
/// </summary>
public sealed class LectureSplitService(SchedulingDbContext db)
{
    // ── reads ─────────────────────────────────────────────────────────────────────────────────────────────

    public async Task<LectureSplitPlanDto> GetAsync(LectureSplitScope scope, CancellationToken ct)
    {
        var ctx = await LoadAsync(scope, track: false, ct);
        return ToPlanDto(ctx);
    }

    /// <summary>One summary per saved plan of the term (what the Timetable needs for its cards and notices).</summary>
    public async Task<IReadOnlyList<LectureSplitSummaryDto>> ListAsync(int termId, CancellationToken ct)
    {
        var term = await db.Terms.AsNoTracking().FirstOrDefaultAsync(t => t.Id == termId, ct) ?? throw BusinessRuleException.NotFound("Term");
        var plans = await db.LectureSplitPlans.AsNoTracking()
            .Include(p => p.Batches).ThenInclude(b => b.Groups)
            .Where(p => p.Offering.TermId == termId)
            .ToListAsync(ct);
        if (plans.Count == 0)
        {
            return [];
        }

        var offeringIds = plans.Select(p => p.OfferingId).Distinct().ToList();
        var audiences = await db.OfferingAudiences.AsNoTracking().Where(a => offeringIds.Contains(a.OfferingId)).ToListAsync(ct);
        var groups = await YearGroupsAsync(term.AcademicYearId, ct);
        var splitGroups = groups.Select(SplitGroupMapping.ToSplitGroup).ToList();

        return plans
            .OrderBy(p => p.OfferingId).ThenBy(p => p.ProgramId).ThenBy(p => p.Level)
            .Select(p =>
            {
                var targets = audiences.Where(a => a.OfferingId == p.OfferingId).Select(SplitGroupMapping.ToTarget).ToList();
                var eligible = AudienceCoverage.EligibleGroups(targets, splitGroups, term.AcademicYearId, p.ProgramId, p.Level);
                var saved = SavedBatches(p);
                var health = LectureSplitRules.Health(eligible, saved);
                return new LectureSplitSummaryDto(
                    p.Id, p.OfferingId, p.ProgramId, p.Level, p.Version, StatusOf(health),
                    health.UnassignedGroupIds, health.IneligibleGroupIds,
                    saved.Select(b => new LectureSplitSummaryBatchDto(b.Id, b.Position, b.Label, DisplayLabel(b.Position, b.Label), b.GroupIds)).ToList());
            })
            .ToList();
    }

    // ── preview ───────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>What saving this distribution would do, without saving anything: problems, and the effect on existing sessions.</summary>
    public async Task<LectureSplitPreviewDto> PreviewAsync(LectureSplitScope scope, PreviewLectureSplitRequest request, CancellationToken ct)
    {
        var ctx = await LoadAsync(scope, track: false, ct);
        var inputs = ToInputs(request.Batches);
        var issues = Validate(ctx, inputs);
        return BuildPreview(ctx, inputs, issues);
    }

    /// <summary>What removing the whole plan would do to the sessions linked to its batches.</summary>
    public async Task<LectureSplitPreviewDto> PreviewRemoveAsync(LectureSplitScope scope, CancellationToken ct)
    {
        var ctx = await LoadAsync(scope, track: false, ct);
        if (ctx.Plan is null)
        {
            throw BusinessRuleException.NotFound("Lecture split");
        }

        return BuildPreview(ctx, [], []);
    }

    // ── save ──────────────────────────────────────────────────────────────────────────────────────────────

    public async Task<LectureSplitPlanDto> SaveAsync(LectureSplitScope scope, SaveLectureSplitRequest request, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.LockTermAsync(scope.TermId, ct);
        var ctx = await LoadAsync(scope, track: true, ct);
        CheckVersion(ctx.Plan, request.ExpectedVersion);

        var inputs = ToInputs(request.Batches);
        var issues = Validate(ctx, inputs);
        if (issues.Count > 0)
        {
            throw Problem("This distribution cannot be saved yet.", new LectureSplitProblem("SplitInvalid", issues));
        }

        var impact = LectureSplitImpact.Compute(SavedBatches(ctx.Plan), inputs, SessionRows(ctx));
        RequireFreshAcknowledgement(impact, request.AcknowledgedImpactHash);
        var resolutions = ToResolutions(request.Resolutions);
        ThrowIfAny(LectureSplitImpact.CheckResolutions(impact, resolutions), "Every session of a removed lecture needs a decision.");
        var links = CheckLinks(ctx, impact, inputs, request.LinkSessions);

        try
        {
            var now = DateTime.UtcNow;
            await ApplyResolutionsAsync(ctx, resolutions, ct);
            var plan = await ApplyPlanAsync(ctx, inputs, now, ct);
            await ApplyLinksAsync(ctx, plan, links, ct);
            await tx.CommitAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw Problem("This lecture split was changed by someone else. Reload it and try again.",
                new LectureSplitProblem(SplitIssueCodes.VersionStale, [], null, ctx.Plan?.Version), StatusCodes.Status409Conflict);
        }

        db.ChangeTracker.Clear();
        return await GetAsync(scope, ct);
    }

    /// <summary>Removes the plan. Its sessions are never touched unless the user decided, per session, to keep them unlinked or to delete them.</summary>
    public async Task RemoveAsync(LectureSplitScope scope, RemoveLectureSplitRequest request, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.LockTermAsync(scope.TermId, ct);
        var ctx = await LoadAsync(scope, track: true, ct);
        if (ctx.Plan is null)
        {
            throw BusinessRuleException.NotFound("Lecture split");
        }

        CheckVersion(ctx.Plan, request.ExpectedVersion);
        var impact = LectureSplitImpact.Compute(SavedBatches(ctx.Plan), [], SessionRows(ctx));
        RequireFreshAcknowledgement(impact, request.AcknowledgedImpactHash);
        var resolutions = ToResolutions(request.Resolutions);
        ThrowIfAny(LectureSplitImpact.CheckResolutions(impact, resolutions), "Every session of a removed lecture needs a decision.");

        try
        {
            await ApplyResolutionsAsync(ctx, resolutions, ct);
            db.LectureSplitPlans.Remove(ctx.Plan);   // batches and their group rows go with it
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw Problem("This lecture split was changed by someone else. Reload it and try again.",
                new LectureSplitProblem(SplitIssueCodes.VersionStale, [], null, ctx.Plan.Version), StatusCodes.Status409Conflict);
        }
    }

    /// <summary>
    /// Links a lecture session to a batch of its own course's plan, or takes it out of the plan. This is the only supported way to change a
    /// session's link (editing a session never does). Linking needs every group of the session to be one of the batch's planned groups;
    /// a session that spans batches or holds other groups stays unlinked. Neither direction changes the session's groups.
    /// </summary>
    public async Task SetSessionBatchAsync(int sessionId, SetSessionBatchRequest request, CancellationToken ct)
    {
        var termId = await db.Sessions.Where(s => s.Id == sessionId).Select(s => (int?)s.TermId).FirstOrDefaultAsync(ct)
            ?? throw BusinessRuleException.NotFound("Session");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.LockTermAsync(termId, ct);
        var session = await db.Sessions.Include(s => s.Groups).FirstAsync(s => s.Id == sessionId, ct);

        if (request.LectureBatchId is null)
        {
            session.LectureBatchId = null;
        }
        else
        {
            var batch = await db.LectureBatches.Include(b => b.Plan).Include(b => b.Groups)
                .FirstOrDefaultAsync(b => b.Id == request.LectureBatchId, ct) ?? throw BusinessRuleException.NotFound("Lecture");
            if (batch.Plan.OfferingId != session.OfferingId || session.Type != SessionType.Lecture)
            {
                throw new BusinessRuleException("A session can only be linked to a lecture of its own course.");
            }

            if (!LectureSplitImpact.CanAdopt(session.Groups.Select(g => g.GroupId), batch.Groups.Select(g => g.GroupId)))
            {
                throw Problem("This session cannot be linked to that lecture: its groups are not all groups of the lecture.",
                    new LectureSplitProblem(SplitIssueCodes.LinkNotAllowed, [new SplitIssue(SplitIssueCodes.LinkNotAllowed, "Its groups are not all groups of this lecture.")]));
            }

            session.LectureBatchId = batch.Id;
        }

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    // ── loading ───────────────────────────────────────────────────────────────────────────────────────────

    private sealed record Ctx(
        LectureSplitScope Scope,
        CourseOffering Offering,
        AcademicProgram Program,
        IReadOnlyList<StudentGroup> YearGroups,
        IReadOnlyList<SplitGroup> Eligible,
        LectureSplitPlan? Plan,
        IReadOnlyList<Session> Sessions);

    private async Task<Ctx> LoadAsync(LectureSplitScope scope, bool track, CancellationToken ct)
    {
        if (!SchedulingRules.IsValidLevel(scope.Level))
        {
            throw new BusinessRuleException("Level must be Newcomers (0), 1, 2, 3 or 4.");
        }

        var offerings = track ? db.Offerings.AsTracking() : db.Offerings.AsNoTracking();
        var offering = await offerings.Include(o => o.Audiences).Include(o => o.Course).Include(o => o.Term)
            .FirstOrDefaultAsync(o => o.Id == scope.OfferingId, ct) ?? throw BusinessRuleException.NotFound("Course offering");
        if (offering.TermId != scope.TermId)
        {
            throw new BusinessRuleException("This course is not offered in the selected term.");
        }

        if (!SchedulingRules.IsLevelAllowedInTerm(scope.Level, offering.Term.Type))
        {
            throw new BusinessRuleException("Newcomers is only available in the Spring term.");
        }

        var program = await db.Programs.AsNoTracking().FirstOrDefaultAsync(p => p.Id == scope.ProgramId, ct) ?? throw BusinessRuleException.NotFound("Program");
        var groups = await YearGroupsAsync(offering.Term.AcademicYearId, ct);
        var eligible = AudienceCoverage.EligibleGroups(
            offering.Audiences.Select(SplitGroupMapping.ToTarget), groups.Select(SplitGroupMapping.ToSplitGroup), offering.Term.AcademicYearId, scope.ProgramId, scope.Level);

        var plans = track ? db.LectureSplitPlans.AsTracking() : db.LectureSplitPlans.AsNoTracking();
        var plan = await plans.Include(p => p.Batches).ThenInclude(b => b.Groups)
            .FirstOrDefaultAsync(p => p.OfferingId == scope.OfferingId && p.ProgramId == scope.ProgramId && p.Level == scope.Level, ct);

        // The lecture sessions this plan concerns: its own linked ones, and unlinked ones that are whole-level or touch this program and level.
        var sessionQuery = track ? db.Sessions.AsTracking() : db.Sessions.AsNoTracking();
        var lectures = await sessionQuery.Include(s => s.Groups).Include(s => s.Room)
            .Where(s => s.OfferingId == scope.OfferingId && s.Type == SessionType.Lecture)
            .ToListAsync(ct);
        var batchIds = plan?.Batches.Select(b => b.Id).ToHashSet() ?? [];
        var inScope = groups.Where(g => g.ProgramId == scope.ProgramId && g.Level == scope.Level).Select(g => g.Id).ToHashSet();
        var relevant = lectures
            .Where(s => s.LectureBatchId is { } id
                ? batchIds.Contains(id)
                : s.Groups.Count == 0 || s.Groups.Any(g => inScope.Contains(g.GroupId)))
            .OrderBy(s => s.Day).ThenBy(s => s.StartPeriod).ThenBy(s => s.Id)
            .ToList();

        return new Ctx(scope, offering, program, groups, eligible, plan, relevant);
    }

    private Task<List<StudentGroup>> YearGroupsAsync(int academicYearId, CancellationToken ct) =>
        db.Groups.AsNoTracking().Include(g => g.Program).Include(g => g.Specialization).Include(g => g.Section)
            .Where(g => g.AcademicYearId == academicYearId).ToListAsync(ct);

    private static IReadOnlyList<SavedBatch> SavedBatches(LectureSplitPlan? plan) =>
        plan is null
            ? []
            : plan.Batches.OrderBy(b => b.Position)
                .Select(b => new SavedBatch(b.Id, b.Position, b.Label, b.Groups.Select(g => g.GroupId).Order().ToList())).ToList();

    private static IReadOnlyList<OfferingLectureSession> SessionRows(Ctx ctx) =>
        ctx.Sessions.Select(s => new OfferingLectureSession(s.Id, s.LectureBatchId, s.Groups.Select(g => g.GroupId).ToList())).ToList();

    private static string DisplayLabel(int position, string? label) => string.IsNullOrWhiteSpace(label) ? $"Lecture {position}" : label.Trim();

    private static LectureSplitStatus StatusOf(PlanHealth health) => health.NeedsAttention ? LectureSplitStatus.NeedsAttention : LectureSplitStatus.Complete;

    private static IReadOnlyList<BatchInput> ToInputs(IReadOnlyList<LectureBatchInputDto> batches) =>
        batches.Select(b => new BatchInput(b.Id, string.IsNullOrWhiteSpace(b.Label) ? null : b.Label.Trim(), b.GroupIds.ToList())).ToList();

    private static Dictionary<int, RemovalAction> ToResolutions(IReadOnlyList<RemovalResolutionDto>? resolutions)
    {
        var map = new Dictionary<int, RemovalAction>();
        foreach (var r in resolutions ?? [])
        {
            if (!map.TryAdd(r.SessionId, r.Action))
            {
                throw new BusinessRuleException($"Session #{r.SessionId} has more than one decision. Each session needs exactly one.");
            }
        }

        return map;
    }

    // ── checking ──────────────────────────────────────────────────────────────────────────────────────────

    private static List<SplitIssue> Validate(Ctx ctx, IReadOnlyList<BatchInput> inputs)
    {
        var issues = LectureSplitRules.Validate(ctx.Eligible, inputs).ToList();
        var known = ctx.Plan?.Batches.Select(b => b.Id).ToHashSet() ?? [];
        for (var i = 0; i < inputs.Count; i++)
        {
            if (inputs[i].Id is { } id && !known.Contains(id))
            {
                issues.Add(new SplitIssue(SplitIssueCodes.BatchUnknown, $"Lecture {i + 1} does not belong to this lecture split.", i));
            }
        }

        return issues;
    }

    private static void CheckVersion(LectureSplitPlan? plan, int expected)
    {
        var current = plan?.Version ?? 0;
        if (current != expected)
        {
            throw Problem(
                plan is null && expected != 0
                    ? "This lecture split no longer exists. Reload and start again."
                    : "This lecture split was changed by someone else since you opened it. Reload it and try again.",
                new LectureSplitProblem(SplitIssueCodes.VersionStale, [], null, current),
                StatusCodes.Status409Conflict);
        }
    }

    /// <summary>
    /// The server always recomputes the impact. A hash that no longer matches means the timetable or plan changed since the preview, so the
    /// confirmation does not count; a change that needs confirming and arrives without one is refused too.
    /// </summary>
    private static void RequireFreshAcknowledgement(LectureSplitImpactResult impact, string? acknowledgedHash)
    {
        if (acknowledgedHash is { Length: > 0 } && !string.Equals(acknowledgedHash, impact.Hash, StringComparison.Ordinal))
        {
            throw Problem("The timetable changed since you previewed this. Review the impact again before confirming.",
                new LectureSplitProblem(SplitIssueCodes.ImpactStale, [], impact.Hash), StatusCodes.Status409Conflict);
        }

        if (impact.RequiresAcknowledgement && string.IsNullOrEmpty(acknowledgedHash))
        {
            throw Problem("This change affects sessions that are already scheduled. Review the impact and confirm it first.",
                new LectureSplitProblem(SplitIssueCodes.ImpactNotAcknowledged, [], impact.Hash), StatusCodes.Status409Conflict);
        }
    }

    private static void ThrowIfAny(IReadOnlyList<SplitIssue> issues, string title)
    {
        if (issues.Count > 0)
        {
            throw Problem(title, new LectureSplitProblem(issues[0].Code, issues));
        }
    }

    /// <summary>A link is accepted only for a session the plan classifies as linkable, and only to the batch that classification names.</summary>
    private static List<(Session Session, int BatchIndex)> CheckLinks(
        Ctx ctx, LectureSplitImpactResult impact, IReadOnlyList<BatchInput> inputs, IReadOnlyList<LinkSessionDto>? requested)
    {
        var accepted = new List<(Session, int)>();
        var issues = new List<SplitIssue>();
        foreach (var link in requested ?? [])
        {
            var session = ctx.Sessions.FirstOrDefault(s => s.Id == link.SessionId);
            var fit = impact.UnlinkedSessions.FirstOrDefault(c => c.SessionId == link.SessionId);
            if (session is null || fit is null || !fit.CanBeLinked || fit.BatchIndex != link.BatchIndex || link.BatchIndex < 0 || link.BatchIndex >= inputs.Count)
            {
                issues.Add(new SplitIssue(SplitIssueCodes.LinkNotAllowed, $"Session #{link.SessionId} cannot be linked to Lecture {link.BatchIndex + 1}."));
                continue;
            }

            accepted.Add((session, link.BatchIndex));
        }

        if (accepted.Select(a => a.Item1.Id).Distinct().Count() != accepted.Count)
        {
            issues.Add(new SplitIssue(SplitIssueCodes.LinkNotAllowed, "A session can only be linked once."));
        }

        ThrowIfAny(issues, "Some sessions cannot be linked.");
        return accepted;
    }

    private static BusinessRuleException Problem(string title, LectureSplitProblem problem, int status = StatusCodes.Status400BadRequest) =>
        new(title, status, problem);

    // ── writing ───────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The user's decision for each session of a removed batch: keep it unlinked, or delete it. Nothing else touches a session here.</summary>
    private async Task ApplyResolutionsAsync(Ctx ctx, IReadOnlyDictionary<int, RemovalAction> resolutions, CancellationToken ct)
    {
        if (resolutions.Count == 0)
        {
            return;
        }

        foreach (var (sessionId, action) in resolutions)
        {
            var session = ctx.Sessions.First(s => s.Id == sessionId);
            if (action == RemovalAction.Delete)
            {
                db.Sessions.Remove(session);
            }
            else
            {
                session.LectureBatchId = null;   // its groups, time, room and staff stay exactly as they are
            }
        }

        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Writes the plan in three steps inside one transaction, because the database enforces "one batch per group" and "one position per
    /// batch" at every statement: first members and batches that go away (and parking the kept batches' positions), then the new members
    /// and batches with their final positions.
    /// </summary>
    private async Task<LectureSplitPlan> ApplyPlanAsync(Ctx ctx, IReadOnlyList<BatchInput> inputs, DateTime now, CancellationToken ct)
    {
        var plan = ctx.Plan;
        if (plan is null)
        {
            plan = new LectureSplitPlan
            {
                OfferingId = ctx.Scope.OfferingId, ProgramId = ctx.Scope.ProgramId, Level = ctx.Scope.Level,
                Version = 1, CreatedAtUtc = now, UpdatedAtUtc = now,
            };
            db.LectureSplitPlans.Add(plan);
            await db.SaveChangesAsync(ct);
        }
        else
        {
            plan.Version++;
            plan.UpdatedAtUtc = now;
        }

        var keep = inputs.Where(i => i.Id is not null).ToDictionary(i => i.Id!.Value);

        // Step 1: whatever goes away, and park the positions of the batches that stay.
        foreach (var batch in plan.Batches.ToList())
        {
            if (!keep.TryGetValue(batch.Id, out var input))
            {
                db.LectureBatches.Remove(batch);
                continue;
            }

            var wanted = input.GroupIds.ToHashSet();
            foreach (var member in batch.Groups.Where(g => !wanted.Contains(g.GroupId)).ToList())
            {
                batch.Groups.Remove(member);
                db.LectureBatchGroups.Remove(member);
            }

            batch.Position = 1000 + batch.Id;
        }

        await db.SaveChangesAsync(ct);

        // Step 2: final positions, labels, new members and new batches.
        for (var i = 0; i < inputs.Count; i++)
        {
            var input = inputs[i];
            LectureBatch batch;
            if (input.Id is { } id)
            {
                batch = plan.Batches.First(b => b.Id == id);
            }
            else
            {
                batch = new LectureBatch { PlanId = plan.Id };
                plan.Batches.Add(batch);
            }

            batch.Position = i + 1;
            batch.Label = input.Label;
            foreach (var groupId in input.GroupIds.Where(g => batch.Groups.All(m => m.GroupId != g)))
            {
                batch.Groups.Add(new LectureBatchGroup { PlanId = plan.Id, GroupId = groupId });
            }
        }

        await db.SaveChangesAsync(ct);
        return plan;
    }

    private async Task ApplyLinksAsync(Ctx ctx, LectureSplitPlan plan, IReadOnlyList<(Session Session, int BatchIndex)> links, CancellationToken ct)
    {
        if (links.Count == 0)
        {
            return;
        }

        var byPosition = plan.Batches.ToDictionary(b => b.Position);
        foreach (var (session, index) in links)
        {
            session.LectureBatchId = byPosition[index + 1].Id;
        }

        await db.SaveChangesAsync(ct);
    }

    // ── shaping ───────────────────────────────────────────────────────────────────────────────────────────

    private static LectureSplitPlanDto ToPlanDto(Ctx ctx)
    {
        var plan = ctx.Plan;
        var saved = SavedBatches(plan);
        var health = LectureSplitRules.Health(ctx.Eligible, saved);
        var eligibleIds = ctx.Eligible.Select(g => g.Id).ToHashSet();
        var byId = ctx.YearGroups.ToDictionary(g => g.Id);

        // Eligible groups plus planned members that are no longer eligible, all in the one group order.
        var shown = ctx.Eligible.Concat(health.IneligibleGroupIds.Where(byId.ContainsKey).Select(id => byId[id].ToSplitGroup()));
        var groups = GroupOrdering.Order(shown)
            .Select(g => { var row = byId[g.Id]; return ToGroupDto(row, eligibleIds.Contains(g.Id)); })
            .ToList();

        var plannedByBatch = saved.ToDictionary(b => b.Id, b => b.GroupIds);
        var batches = saved.Select(b => new SplitBatchDto(
                b.Id, b.Position, b.Label, DisplayLabel(b.Position, b.Label), b.GroupIds,
                ctx.Sessions.Where(s => s.LectureBatchId == b.Id).Select(s => ToSessionDto(s, plannedByBatch[b.Id])).ToList()))
            .ToList();

        var unlinked = plan is null
            ? []
            : ToUnlinked(ctx, saved.Select(b => new BatchInput(b.Id, b.Label, b.GroupIds)).ToList());

        return new LectureSplitPlanDto(
            ctx.Scope.TermId, ctx.Offering.Id, ctx.Offering.Course.Code, ctx.Offering.Course.Name,
            ctx.Program.Id, ctx.Program.Name, ctx.Scope.Level,
            plan?.Id, plan?.Version ?? 0,
            plan is null ? LectureSplitStatus.NotCreated : StatusOf(health),
            health.UnassignedGroupIds, health.IneligibleGroupIds, groups, batches, unlinked);
    }

    private static SplitGroupDto ToGroupDto(StudentGroup g, bool eligible) => new(
        g.Id, g.Name, GroupLabels.Describe(g), g.SectionId, g.Section?.Name, g.SpecializationId, g.Specialization?.Name,
        g.StudentCount, g.IsArchived, eligible);

    private static SplitSessionDto ToSessionDto(Session s, IReadOnlyList<int>? planned)
    {
        var actual = s.Groups.Select(g => g.GroupId).Order().ToList();
        var drift = planned is null ? new GroupDrift([], []) : LectureSplitImpact.Drift(planned, actual);
        return new SplitSessionDto(s.Id, s.LectureBatchId, s.Day, s.StartPeriod, s.PeriodCount, s.IsOnline, s.Room?.Code,
            actual, drift.Added, drift.Removed, planned is not null && !drift.IsNone);
    }

    private static List<UnlinkedSessionDto> ToUnlinked(Ctx ctx, IReadOnlyList<BatchInput> plan)
    {
        var unlinked = ctx.Sessions.Where(s => s.LectureBatchId is null).ToList();
        var rows = unlinked.Select(s => new OfferingLectureSession(s.Id, null, s.Groups.Select(g => g.GroupId).ToList())).ToList();
        return LectureSplitImpact.Classify(plan, rows)
            .Select(c => new UnlinkedSessionDto(
                ToSessionDto(unlinked.First(s => s.Id == c.SessionId), null), c.Fit,
                c.BatchIndex is { } i ? plan[i].Id : null, c.BatchIndex, c.CanBeLinked))
            .ToList();
    }

    private LectureSplitPreviewDto BuildPreview(Ctx ctx, IReadOnlyList<BatchInput> inputs, IReadOnlyList<SplitIssue> issues)
    {
        var saved = SavedBatches(ctx.Plan);
        var impact = LectureSplitImpact.Compute(saved, inputs, SessionRows(ctx));
        var labelOf = saved.ToDictionary(b => b.Id, b => DisplayLabel(b.Position, b.Label));
        var plannedOf = saved.ToDictionary(b => b.Id, b => b.GroupIds);
        var sessions = impact.Sessions.Select(i =>
        {
            var session = ctx.Sessions.First(s => s.Id == i.SessionId);
            return new SessionImpactDto(ToSessionDto(session, plannedOf[i.BatchId]), i.BatchId, labelOf[i.BatchId], i.Kind, i.DriftBefore, i.DriftAfter);
        }).ToList();

        var unlinked = impact.UnlinkedSessions.Select(c => new UnlinkedSessionDto(
            ToSessionDto(ctx.Sessions.First(s => s.Id == c.SessionId), null), c.Fit,
            c.BatchIndex is { } i && i < inputs.Count ? inputs[i].Id : null, c.BatchIndex, c.CanBeLinked)).ToList();

        return new LectureSplitPreviewDto(
            issues.Count == 0, issues, ctx.Plan?.Version ?? 0, impact.Batches, sessions, unlinked,
            impact.SessionsNeedingDecision, impact.RequiresAcknowledgement, impact.Hash);
    }
}
