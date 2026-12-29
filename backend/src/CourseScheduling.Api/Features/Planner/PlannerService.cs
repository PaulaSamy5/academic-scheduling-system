using System.Text.Json;
using CourseScheduling.Api.Common;
using CourseScheduling.Api.Features.Groups;
using CourseScheduling.Api.Features.Scheduling;
using CourseScheduling.Domain;
using CourseScheduling.Domain.Entities;
using CourseScheduling.Domain.LectureSplitting;
using CourseScheduling.Domain.Planning;
using CourseScheduling.Domain.Planning.Chat;
using CourseScheduling.Domain.Scheduling;
using CourseScheduling.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace CourseScheduling.Api.Features.Planner;

/// <summary>
/// The AI Timetable Planner. It reads the term, hands the planning problem to the pure engine in the Domain project, and keeps drafts. It
/// never writes to the official timetable except in <see cref="ApplyAsync"/>, which re-validates everything on the server first.
/// </summary>
public sealed class PlannerService(SchedulingDbContext db, TimetableLoader loader)
{
    private const int MaxDraftBytes = 12 * 1024 * 1024;

    internal sealed record UnitMeta(IReadOnlyList<int> OfferingStaffIds, IReadOnlyList<SessionGroupInput> Groups, int? BatchId, string? SplitLabel);

    internal sealed record Built(
        PlannerProblem Problem, IReadOnlyList<PlannerUnitDto> Units, IReadOnlyDictionary<string, UnitMeta> Meta,
        IReadOnlyList<PlannerRoomDto> Rooms, int KeptInPlace, int ExistingUnits, int NewUnits, ChatLexicon Lexicon);

    // ── read / preview ───────────────────────────────────────────────────────────

    public async Task<PlannerPreviewDto> PreviewAsync(int termId, PlannerRunRequest request, CancellationToken ct)
    {
        var built = await BuildAsync(termId, request.Scope, ConfigOf(request.Config, request.Directives), request.Pinned, ct);
        var diagnostics = await Task.Run(() => PlanDiagnostics.Analyze(built.Problem), ct);
        diagnostics = diagnostics.Concat(await ExistingConflictNoticeAsync(termId, ct)).ToList();
        return new PlannerPreviewDto(built.Units, built.Rooms, diagnostics, diagnostics.Any(d => d.Severity == DiagnosticSeverity.Blocker),
            built.KeptInPlace, built.ExistingUnits, built.NewUnits, built.Problem.Config);
    }

    public async Task<PlannerGenerateDto> GenerateAsync(int termId, PlannerRunRequest request, CancellationToken ct)
    {
        var built = await BuildAsync(termId, request.Scope, ConfigOf(request.Config, request.Directives), request.Pinned, ct);
        var result = await Task.Run(() => TimetablePlanner.Generate(built.Problem, request.AllowPartial, ct), ct);
        var diagnostics = result.Diagnostics.Concat(await ExistingConflictNoticeAsync(termId, ct)).ToList();
        var checks = result.Candidates.Select(c =>
        {
            var verdict = Validate(built, c.Placements.Select(p => p.ToDto()).ToList());
            return new CandidateCheckDto(c.Id, verdict.Conflicts, verdict.Warnings);
        }).ToList();
        return new PlannerGenerateDto(built.Units, built.Rooms, diagnostics, result.Blocked, result.Candidates, checks, result.ElapsedMs, built.KeptInPlace, built.Problem.Config);
    }

    public async Task<PlannerValidateDto> ValidateAsync(int termId, PlannerValidateRequest request, CancellationToken ct)
    {
        var built = await BuildAsync(termId, request.Scope, ConfigOf(request.Config, request.Directives), null, ct);
        return Validate(built, request.Placements);
    }

    internal static PlannerValidateDto Validate(Built built, IReadOnlyList<PlacementDto> placements)
    {
        var known = built.Problem.Units.Select(u => u.Key).ToHashSet();
        var unknown = placements.Where(p => !known.Contains(p.Key)).Select(p => p.Key).Distinct().ToList();
        var result = TimetablePlanner.Validate(built.Problem, placements.Where(p => known.Contains(p.Key)).Select(ToDomain).ToList());
        return new PlannerValidateDto(
            result.IsValid && unknown.Count == 0, result.Conflicts + unknown.Count, result.Warnings, result.Units, result.PlanIssues, result.Metrics, result.MissingKeys, unknown);
    }

    /// <summary>Sessions in the term that already have a hard conflict: the planner cannot fix what it is told to leave alone, so it says so.</summary>
    private async Task<IReadOnlyList<PlanDiagnostic>> ExistingConflictNoticeAsync(int termId, CancellationToken ct)
    {
        var timetable = await loader.LoadAsync(termId, [], ct);
        var overlaps = 0;
        var seen = new HashSet<(int, int)>();
        var list = timetable.Schedule.Sessions;
        for (var i = 0; i < list.Count; i++)
        {
            for (var j = i + 1; j < list.Count; j++)
            {
                var a = list[i];
                var b = list[j];
                if (!a.Span.Overlaps(b.Span)) continue;
                var clash = (a.RoomId.HasValue && a.RoomId == b.RoomId)
                    || a.StaffIds.Intersect(b.StaffIds).Any()
                    || a.Groups.Any(ga => b.Groups.Any(gb => gb.GroupId == ga.GroupId && ga.Participation == Participation.Whole && gb.Participation == Participation.Whole));
                if (clash && seen.Add((a.SessionId, b.SessionId))) overlaps++;
            }
        }

        return overlaps == 0
            ? []
            : [new PlanDiagnostic(DiagnosticSeverity.Warning, "ExistingConflicts",
                $"The timetable already has {overlaps} pair(s) of overlapping sessions (room, teacher or group). Sessions in the plan are re-placed without them; sessions outside the plan stay as they are.",
                [], "Include those sessions in the scope so the planner can resolve them.")];
    }

    // ── building the problem from the database ───────────────────────────────────

    internal async Task<Built> BuildAsync(int termId, PlannerScopeDto? scopeIn, PlannerConfig? configIn, IReadOnlyList<PlacementDto>? pinned, CancellationToken ct)
    {
        var scope = scopeIn ?? new PlannerScopeDto();
        var programIds = scope.ProgramIds ?? [];
        var levels = scope.Levels ?? [];
        var offeringIds = scope.OfferingIds ?? [];
        var config = Sanitize(configIn ?? new PlannerConfig());

        var loaded = await loader.LoadAsync(termId, [], ct);
        var term = loaded.Term;
        var staffRoles = await db.Staff.AsNoTracking().ToDictionaryAsync(s => s.Id, s => s.CurrentRole, ct);
        var yearGroups = await db.Groups.AsNoTracking().Include(g => g.Program).Include(g => g.Specialization).Include(g => g.Section)
            .Where(g => g.AcademicYearId == term.AcademicYearId && !g.IsArchived
                && (term.Type == TermType.Spring || g.Level != SchedulingRules.NewcomersLevel)).ToListAsync(ct);
        var offerings = await db.Offerings.AsNoTracking().Where(o => o.TermId == termId)
            .Include(o => o.Course).Include(o => o.Audiences)
            .Include(o => o.Staff).ThenInclude(s => s.StaffMember)
            .Include(o => o.Staff).ThenInclude(s => s.Groups)
            .AsSplitQuery().ToListAsync(ct);
        // only the programs of this term's groups and course audiences, so a name in the chat can never mean a program of another year
        var termProgramIds = yearGroups.Select(g => g.ProgramId).Concat(offerings.SelectMany(o => o.Audiences.Select(x => x.ProgramId))).OfType<int>().ToHashSet();
        var programRows = await db.Programs.AsNoTracking().Where(pr => termProgramIds.Contains(pr.Id)).ToListAsync(ct);
        var plans = await db.LectureSplitPlans.AsNoTracking().Where(p => p.Offering.TermId == termId)
            .Include(p => p.Batches).ThenInclude(b => b.Groups).ToListAsync(ct);

        bool InScope(IEnumerable<LevelTag> tags) => tags.Any(t =>
            (programIds.Count == 0 || t.ProgramId is null || programIds.Contains(t.ProgramId.Value)) &&
            (levels.Count == 0 || t.Level is null || levels.Contains(t.Level.Value)));

        var units = new List<PlanUnit>();
        var dtos = new List<PlannerUnitDto>();
        var meta = new Dictionary<string, UnitMeta>();
        var baseSessions = new List<ScheduledSession>();
        var baseTags = new Dictionary<int, IReadOnlyList<LevelTag>>();

        // 1 ─ sessions already on the timetable: in scope they may move, otherwise they stay and block what they block today
        for (var i = 0; i < loaded.Sessions.Count; i++)
        {
            var s = loaded.Sessions[i];
            var tags = s.Groups.Count > 0
                ? s.Groups.Select(g => new LevelTag(g.Group.ProgramId, g.Group.Level)).Distinct().ToList()
                : s.Offering.Audiences.Select(a => new LevelTag(a.ProgramId, a.Level)).Distinct().ToList();
            var movable = scope.IncludeScheduled && InScope(tags) && (offeringIds.Count == 0 || offeringIds.Contains(s.OfferingId));
            if (!movable)
            {
                baseSessions.Add(loaded.Schedule.Sessions[i]);
                baseTags[s.Id] = tags;
                continue;
            }

            var key = $"S{s.Id}";
            var staff = s.Staff.Select(x => new CandidateStaff(x.OfferingStaff.StaffMemberId, x.OfferingStaff.RoleAtAssignment, false)).ToList();
            var groups = s.Groups.Select(g => new CandidateGroup(g.GroupId, g.Participation, g.PartStudentCount, false)).ToList();
            var current = new Placement(key, s.Day, s.StartPeriod, s.RoomId);
            units.Add(new PlanUnit
            {
                Key = key, SessionId = s.Id, OfferingId = s.OfferingId, CourseCode = s.Offering.Course.Code, Title = TimetableLoader.Title(s),
                Type = s.Type, PeriodCount = s.PeriodCount, IsOnline = s.IsOnline, Groups = groups, Staff = staff,
                Cohorts = s.Offering.Audiences.Select(a => new AudienceScope(a.ProgramId, a.Level, a.SectionId)).ToList(),
                Tags = tags, LectureBatchId = s.LectureBatchId, SplitLabel = s.SplitLabel,
                ExpectedPeriods = SchedulingRules.ExpectedPeriods(s.Type, s.Offering.Course.LecturePeriods), Current = current,
            });
            meta[key] = new UnitMeta(s.Staff.Select(x => x.OfferingStaffId).ToList(),
                s.Groups.Select(g => new SessionGroupInput(g.GroupId, g.Participation, g.PartStudentCount)).ToList(), s.LectureBatchId, s.SplitLabel);
            dtos.Add(new PlannerUnitDto(
                key, s.Id, false, s.OfferingId, s.Offering.CourseId, s.Offering.Course.Code, s.Offering.Course.Name, s.Type, s.PeriodCount, s.IsOnline,
                s.Groups.OrderBy(g => g.Group.Name).Select(g => GroupDto(g.Group)).ToList(),
                s.Staff.Select(x => new PlannerStaffDto(x.OfferingStaff.StaffMemberId, x.OfferingStaffId, x.OfferingStaff.StaffMember.FullName, x.OfferingStaff.RoleAtAssignment)).ToList(),
                s.LectureBatchId, s.LectureBatch is null ? null : BatchLabel(s.LectureBatch),
                s.LectureBatch?.Groups.Select(g => g.GroupId).Order().ToList(), current.ToDto()));
        }

        var existingUnits = units.Count;

        // 2 ─ components of the offerings that are not on the timetable yet (the "To schedule" cards)
        if (scope.IncludeUnscheduled)
        {
            foreach (var o in offerings.Where(o => offeringIds.Count == 0 || offeringIds.Contains(o.Id)))
            {
                var targets = o.Audiences.Select(a => new AudienceTarget(a.ProgramId, a.SpecializationId, a.SectionId, a.Level)).ToList();
                var covered = yearGroups.Where(g => AudienceCoverage.CoversAny(targets, ToSplit(g))).ToList();
                var types = CourseComponents.ToTypes(o.Course.Components);
                var existing = loaded.Sessions.Where(x => x.OfferingId == o.Id).ToList();

                void AddNew(string key, SessionType type, IReadOnlyList<StudentGroup> groups, LectureBatch? batch, string label)
                {
                    var ids = groups.Select(g => g.Id).ToList();
                    var chosen = PickStaff(o, type, ids);
                    var tags = groups.Count > 0
                        ? groups.Select(g => new LevelTag(g.ProgramId, g.Level)).Distinct().ToList()
                        : o.Audiences.Select(a => new LevelTag(a.ProgramId, a.Level)).Distinct().ToList();
                    var periods = SchedulingRules.ExpectedPeriods(type, o.Course.LecturePeriods);
                    units.Add(new PlanUnit
                    {
                        Key = key, OfferingId = o.Id, CourseCode = o.Course.Code, Title = $"{o.Course.Code} {type}{(label.Length > 0 ? " · " + label : "")}",
                        Type = type, PeriodCount = periods,
                        Groups = groups.Select(g => new CandidateGroup(g.Id, Participation.Whole, null)).ToList(),
                        Staff = chosen.Select(x => new CandidateStaff(x.StaffMemberId, x.RoleAtAssignment)).ToList(),
                        Cohorts = o.Audiences.Select(a => new AudienceScope(a.ProgramId, a.Level, a.SectionId)).ToList(),
                        Tags = tags, LectureBatchId = batch?.Id, ExpectedPeriods = periods,
                    });
                    meta[key] = new UnitMeta(chosen.Select(x => x.Id).ToList(), ids.Select(id => new SessionGroupInput(id, Participation.Whole, null)).ToList(), batch?.Id, null);
                    dtos.Add(new PlannerUnitDto(
                        key, null, true, o.Id, o.CourseId, o.Course.Code, o.Course.Name, type, periods, false,
                        groups.OrderBy(g => g.Name).Select(GroupDto).ToList(),
                        chosen.Select(x => new PlannerStaffDto(x.StaffMemberId, x.Id, x.StaffMember.FullName, x.RoleAtAssignment)).ToList(),
                        batch?.Id, batch is null ? null : BatchLabel(batch), batch?.Groups.Select(g => g.GroupId).Order().ToList(), null));
                }

                if (covered.Count == 0)
                {
                    // a level that is not divided into groups: one cohort for the whole audience
                    if (!InScope(o.Audiences.Select(a => new LevelTag(a.ProgramId, a.Level)))) continue;
                    foreach (var type in types.Where(t => existing.All(x => x.Type != t)))
                    {
                        AddNew($"N:{o.Id}:{type}:level", type, [], null, "whole level");
                    }

                    continue;
                }

                var coveredInScope = covered.Where(g => InScope([new LevelTag(g.ProgramId, g.Level)])).ToList();
                if (coveredInScope.Count == 0) continue;

                // Lecture Splitting: a plan makes one unit per lecture (batch) that has no session yet, each with its OWN planned groups
                var groupsById = yearGroups.ToDictionary(g => g.Id);
                var plannedScopes = new HashSet<(int?, int?)>();
                foreach (var plan in plans.Where(p => p.OfferingId == o.Id && InScope([new LevelTag(p.ProgramId, p.Level)])))
                {
                    plannedScopes.Add((plan.ProgramId, plan.Level));
                    foreach (var batch in plan.Batches.OrderBy(b => b.Position))
                    {
                        if (existing.Any(x => x.LectureBatchId == batch.Id)) continue;
                        var members = batch.Groups.Select(g => groupsById.GetValueOrDefault(g.GroupId)).OfType<StudentGroup>().ToList();
                        if (members.Count == 0) continue;
                        AddNew($"N:{o.Id}:Lecture:b{batch.Id}", SessionType.Lecture, members, batch, BatchLabel(batch));
                    }
                }

                var noPlan = coveredInScope.Where(g => !plannedScopes.Contains((g.ProgramId, g.Level))).ToList();
                if (noPlan.Count > 0 && existing.All(x => !(x.Type == SessionType.Lecture && x.Groups.Count == 0)))
                {
                    var attending = existing.Where(x => x.Type == SessionType.Lecture).SelectMany(x => x.Groups.Select(g => g.GroupId)).ToHashSet();
                    var pending = noPlan.Where(g => !attending.Contains(g.Id)).OrderBy(g => g.Id).ToList();
                    if (pending.Count > 0) AddNew($"N:{o.Id}:Lecture:g{string.Join('-', pending.Select(g => g.Id))}", SessionType.Lecture, pending, null, "");
                }

                foreach (var type in types.Where(t => t != SessionType.Lecture))
                {
                    if (existing.Any(x => x.Type == type && x.Groups.Count == 0)) continue;
                    foreach (var g in coveredInScope.OrderBy(g => g.Id))
                    {
                        if (existing.Any(x => x.Type == type && x.Groups.Any(sg => sg.GroupId == g.Id))) continue;
                        AddNew($"N:{o.Id}:{type}:g{g.Id}", type, [g], null, g.Name);
                    }
                }
            }
        }

        var problem = new PlannerProblem
        {
            Base = new TermSchedule
            {
                TermType = loaded.Schedule.TermType,
                AcademicYearId = loaded.Schedule.AcademicYearId,
                Sessions = baseSessions,
                Groups = loaded.Schedule.Groups,
                Staff = loaded.Schedule.Staff,
                Rooms = loaded.Schedule.Rooms,
            },
            Units = units.OrderBy(u => u.CourseCode, StringComparer.Ordinal).ThenBy(u => u.Key, StringComparer.Ordinal).ToList(),
            Config = config,
            StaffRoles = staffRoles,
            BaseTags = baseTags,
            Pinned = (pinned ?? []).Where(p => units.Any(u => u.Key == p.Key)).Select(ToDomain).ToList(),
        };
        var rooms = loaded.Schedule.Rooms.Values.OrderBy(r => r.Type).ThenBy(r => r.Code, StringComparer.OrdinalIgnoreCase)
            .Select(r => new PlannerRoomDto(r.RoomId, r.Code, r.Type)).ToList();
        var lexicon = new ChatLexicon(
            offerings.SelectMany(o => o.Staff).Select(os => os.StaffMember).Where(m => m.IsActive).DistinctBy(m => m.Id).Select(m => new ChatStaff(m.Id, m.FullName, m.CurrentRole)).ToList(),
            yearGroups.Select(g => new ChatGroup(g.Id, g.Name, GroupLabels.Describe(g), g.ProgramId, g.Level)).ToList(),
            programRows.Select(pr => new ChatProgram(pr.Id, pr.Name)).ToList());
        return new Built(problem, dtos.OrderBy(d => d.CourseCode, StringComparer.Ordinal).ThenBy(d => d.Key, StringComparer.Ordinal).ToList(),
            meta, rooms, baseSessions.Count, existingUnits, units.Count - existingUnits, lexicon);
    }

    /// <summary>
    /// Who teaches a new unit, the same way the timetable fills a new card: the people responsible for its groups (R-STF-19), else the
    /// primary doctor for a lecture, else the only eligible person. Nobody is guessed: otherwise the session starts TBA.
    /// </summary>
    private static List<OfferingStaff> PickStaff(CourseOffering o, SessionType type, IReadOnlyCollection<int> groupIds)
    {
        var eligible = o.Staff.Where(s => s.StaffMember.IsActive && SchedulingRules.CanTeach(s.RoleAtAssignment, type)).ToList();
        var linked = o.Staff.Where(s => s.Groups.Count > 0)
            .Select(s => (s.Id, new StaffGroupLink(s.StaffMemberId, s.StaffMember.FullName, s.RoleAtAssignment, s.Components, s.StaffMember.IsActive, s.Groups.Select(g => g.GroupId).ToList())))
            .ToList();
        var byLink = StaffGroupRules.StaffForSession(linked, type, groupIds.ToList());
        if (byLink.Count > 0) return o.Staff.Where(s => byLink.Contains(s.Id)).ToList();
        if (type == SessionType.Lecture && eligible.FirstOrDefault(s => s.IsPrimaryDoctor) is { } primary) return [primary];
        return eligible.Count == 1 ? eligible : [];
    }

    /// <summary>The administrator's requests, when sent, decide the configuration (the college rules are always part of it).</summary>
    private static PlannerConfig? ConfigOf(PlannerConfig? config, IReadOnlyList<ChatDirective>? directives) =>
        directives is null ? config : ChatConfig.From(directives, config);

    private static PlannerConfig Sanitize(PlannerConfig c)
    {
        static int W(int w) => Math.Clamp(w, 0, 10);
        static FreeDayRule F(FreeDayRule r)
        {
            var min = Math.Clamp(r.Min, 0, 5);
            return r with { Min = min, Preferred = Math.Clamp(r.Preferred, min, 5), Weight = W(r.Weight) };
        }

        static SoftRule S(SoftRule r) => r with { Weight = W(r.Weight), Target = r.Target is { } t ? Math.Clamp(t, 1, 7) : null };
        return c with
        {
            Iterations = Math.Clamp(c.Iterations, 0, 20000),
            CandidateCount = Math.Clamp(c.CandidateCount, 1, 3),
            TimeLimitMs = Math.Clamp(c.TimeLimitMs, 1000, 60000),
            DoctorFreeDays = F(c.DoctorFreeDays),
            TaFreeDays = F(c.TaFreeDays),
            LevelFreeDays = c.LevelFreeDays.Select(r => r with { Level = Math.Clamp(r.Level, 1, 4), Count = Math.Clamp(r.Count, 1, 5), Weight = W(r.Weight) }).ToList(),
            Gaps = S(c.Gaps), DailyLoad = S(c.DailyLoad), LongDays = S(c.LongDays), SessionsPerDay = S(c.SessionsPerDay), ConsecutiveRun = S(c.ConsecutiveRun),
            RoomChanges = S(c.RoomChanges), KeepCurrentSlots = S(c.KeepCurrentSlots), ProvisionalDays = S(c.ProvisionalDays),
        };
    }

    private static SplitGroup ToSplit(StudentGroup g) =>
        new(g.Id, g.Name, g.Section?.Name, g.AcademicYearId, g.ProgramId, g.Level, g.SectionId, g.SpecializationId, g.IsArchived);

    private static PlannerGroupDto GroupDto(StudentGroup g) => new(g.Id, g.Name, GroupLabels.Describe(g), g.ProgramId, g.Level, g.SpecializationId);

    private static string BatchLabel(LectureBatch b) => string.IsNullOrWhiteSpace(b.Label) ? $"Lecture {b.Position}" : b.Label.Trim();

    private static Placement ToDomain(PlacementDto p) => new(p.Key, p.Day, p.StartPeriod, p.RoomId);

    // ── apply (the only place the official timetable changes) ────────────────────

    /// <summary>
    /// Applies a draft to the official timetable, but only after the whole arrangement passes the server's own validation, inside one
    /// locked transaction. Sessions that already exist keep their groups, staff, type, length and lecture batch: only the day, start
    /// period and room change. New sessions are created from the course's own definition. Nothing is deleted.
    /// </summary>
    public async Task<PlannerApplyDto> ApplyAsync(int termId, PlannerApplyRequest request, CancellationToken ct)
    {
        if (!request.Confirm)
        {
            throw new BusinessRuleException("Applying a draft changes the official timetable. Confirm it explicitly to continue.");
        }

        if (request.Placements.Count == 0)
        {
            throw new BusinessRuleException("The draft has no sessions to apply.");
        }

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.LockTermAsync(termId, ct);

        var built = await BuildAsync(termId, request.Scope, ConfigOf(request.Config, request.Directives), null, ct);
        var validation = Validate(built, request.Placements);
        if (!validation.IsValid)
        {
            var issues = validation.Units.SelectMany(u => u.Issues).Where(i => i.Severity == IssueSeverity.Conflict).ToList();
            var reasons = validation.PlanIssues.Concat(validation.UnknownKeys.Select(k => $"{k} is no longer part of this plan; generate again.")).ToList();
            throw BusinessRuleException.Conflict(
                $"The draft cannot be applied: {validation.Conflicts} problem(s) remain. Nothing was changed.",
                new { issues, reasons });
        }

        var placements = request.Placements.GroupBy(p => p.Key).ToDictionary(g => g.Key, g => g.Last());
        var existingIds = built.Problem.Units.Where(u => u.SessionId.HasValue && placements.ContainsKey(u.Key)).Select(u => u.SessionId!.Value).ToList();
        var sessions = await db.Sessions.Include(s => s.Groups).Include(s => s.Staff).Where(s => existingIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, ct);
        var now = DateTime.UtcNow;
        int updated = 0, created = 0, unchanged = 0;
        foreach (var unit in built.Problem.Units)
        {
            if (!placements.TryGetValue(unit.Key, out var placement)) continue;
            if (unit.SessionId is { } id)
            {
                var session = sessions[id];
                if (session.Day == placement.Day && session.StartPeriod == placement.StartPeriod && session.RoomId == (unit.IsOnline ? null : placement.RoomId))
                {
                    unchanged++;
                    continue;
                }

                session.Day = placement.Day;
                session.StartPeriod = placement.StartPeriod;
                if (!unit.IsOnline)
                {
                    session.RoomId = placement.RoomId;
                    session.RoomStatus = RoomAssignment.Confirmed;
                }

                session.UpdatedAtUtc = now;
                updated++;
                continue;
            }

            var info = built.Meta[unit.Key];
            var draft = new SessionDraft(unit.OfferingId, unit.Type, false, placement.Day, placement.StartPeriod, unit.PeriodCount, placement.RoomId, null,
                info.Groups, info.OfferingStaffIds, RoomAssignment.Confirmed, info.BatchId);
            var created1 = new Session { OfferingId = unit.OfferingId, TermId = termId, CreatedAtUtc = now };
            SchedulingService.Apply(created1, draft, now, info.BatchId);
            db.Sessions.Add(created1);
            created++;
        }

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new PlannerApplyDto(updated, created, unchanged, built.Problem.Units.Count - placements.Count(p => built.Problem.Units.Any(u => u.Key == p.Key)));
    }

    // ── drafts ───────────────────────────────────────────────────────────────────

    public async Task<IReadOnlyList<PlanDraftSummaryDto>> ListDraftsAsync(int termId, CancellationToken ct) =>
        await db.PlanDrafts.AsNoTracking().Where(d => d.TermId == termId).OrderByDescending(d => d.UpdatedAtUtc)
            .Select(d => new PlanDraftSummaryDto(d.Id, d.TermId, d.Name, d.CreatedBy, d.CreatedAtUtc, d.UpdatedAtUtc)).ToListAsync(ct);

    public async Task<PlanDraftDto> GetDraftAsync(int id, CancellationToken ct)
    {
        var d = await db.PlanDrafts.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw BusinessRuleException.NotFound("Draft");
        return ToDraftDto(d);
    }

    public async Task<PlanDraftDto> SaveDraftAsync(int termId, int? id, SavePlanDraftRequest request, string? user, CancellationToken ct)
    {
        var name = request.Name?.Trim() ?? "";
        if (name.Length == 0 || name.Length > 120)
        {
            throw new BusinessRuleException("Give the draft a name of up to 120 characters.");
        }

        var json = request.Payload.GetRawText();
        if (json.Length > MaxDraftBytes)
        {
            throw new BusinessRuleException("This draft is too large to save.");
        }

        if (!await db.Terms.AnyAsync(t => t.Id == termId, ct))
        {
            throw BusinessRuleException.NotFound("Term");
        }

        var now = DateTime.UtcNow;
        PlanDraft draft;
        if (id is { } existingId)
        {
            draft = await db.PlanDrafts.FirstOrDefaultAsync(d => d.Id == existingId, ct) ?? throw BusinessRuleException.NotFound("Draft");
            draft.Name = name;
            draft.PayloadJson = json;
            draft.UpdatedAtUtc = now;
        }
        else
        {
            draft = new PlanDraft { TermId = termId, Name = name, PayloadJson = json, CreatedBy = user, CreatedAtUtc = now, UpdatedAtUtc = now };
            db.PlanDrafts.Add(draft);
        }

        await db.SaveChangesAsync(ct);
        return ToDraftDto(draft);
    }

    public async Task DeleteDraftAsync(int id, CancellationToken ct)
    {
        var draft = await db.PlanDrafts.FirstOrDefaultAsync(d => d.Id == id, ct) ?? throw BusinessRuleException.NotFound("Draft");
        db.PlanDrafts.Remove(draft);
        await db.SaveChangesAsync(ct);
    }

    private static PlanDraftDto ToDraftDto(PlanDraft d) =>
        new(d.Id, d.TermId, d.Name, d.CreatedBy, d.CreatedAtUtc, d.UpdatedAtUtc, JsonDocument.Parse(d.PayloadJson).RootElement.Clone());
}

internal static class PlacementExtensions
{
    public static PlacementDto ToDto(this Placement p) => new(p.Key, p.Day, p.StartPeriod, p.RoomId);
}
