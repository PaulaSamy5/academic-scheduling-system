using CourseScheduling.Api.Common;
using CourseScheduling.Api.Features.AcademicYears;
using CourseScheduling.Api.Features.Groups;
using CourseScheduling.Domain;
using CourseScheduling.Domain.Entities;
using CourseScheduling.Domain.Scheduling;
using CourseScheduling.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace CourseScheduling.Api.Features.Scheduling;

/// <summary>
/// Places, moves and removes Sessions. Every write re-checks the full rule set inside a per-Term advisory lock, so the
/// rules in REQUIREMENTS.md §12 hold even with several schedulers working at once.
/// </summary>
public sealed class SchedulingService(SchedulingDbContext db, TimetableLoader loader)
{
    public async Task<TimetableDto> GetTimetableAsync(int termId, CancellationToken ct)
    {
        var loaded = await loader.LoadAsync(termId, [], ct);
        var sessions = loaded.Sessions
            .OrderBy(s => s.Day).ThenBy(s => s.StartPeriod).ThenBy(s => s.Offering.Course.Code)
            .Select(s => ToDto(s, HealthIssues(s, loaded.Schedule)))
            .ToList();
        return new TimetableDto(ToTermDto(loaded.Term), sessions);
    }

    public async Task<IReadOnlyList<DurationIssueDto>> DurationReportAsync(int termId, CancellationToken ct)
    {
        var loaded = await loader.LoadAsync(termId, [], ct);
        return loaded.Sessions
            .Select(s => (Session: s, Expected: SchedulingRules.ExpectedPeriods(s.Type, s.Offering.Course.LecturePeriods)))
            .Where(x => x.Session.PeriodCount != x.Expected)
            .OrderBy(x => x.Session.Offering.Course.Code).ThenBy(x => x.Session.Type).ThenBy(x => x.Session.Day).ThenBy(x => x.Session.StartPeriod)
            .Select(x => new DurationIssueDto(
                x.Session.Id, x.Session.Offering.Course.Code, x.Session.Type, x.Session.Day, x.Session.StartPeriod,
                x.Session.PeriodCount, x.Expected,
                x.Session.Type == SessionType.Lecture ? "Set on the course (Course catalogue → Edit → Lecture length)" : "Fixed by rule"))
            .ToList();
    }

    public async Task<PlacementCheckDto> CheckAsync(int termId, CheckPlacementRequest request, CancellationToken ct)
    {
        var draft = request.Draft;
        if (draft.Day is null || draft.StartPeriod is null)
        {
            throw new BusinessRuleException("Choose a day and start period to check.");
        }

        var existing = request.SessionId is { } id ? await LoadSessionAsync(id, termId, ct) : null;
        var loaded = await loader.LoadAsync(termId, draft.Groups.Select(g => g.GroupId), ct);
        var (candidate, preIssues, offeringStaff) = await BuildCandidateAsync(termId, draft, existing, ct);
        var mode = draft.IsOnline || draft.RoomId.HasValue || draft.RoomStatus == RoomAssignment.Tba ? EvaluationMode.Final : EvaluationMode.SlotPreview;
        var evaluation = ConflictEngine.Evaluate(candidate, loaded.Schedule, mode);
        var issues = preIssues.Concat(evaluation.Issues).ToList();

        var busyStaff = loaded.Schedule.Sessions
            .Where(s => s.SessionId != request.SessionId && s.Span.Overlaps(candidate.Span))
            .SelectMany(s => s.StaffIds)
            .ToHashSet();
        var staffOptions = offeringStaff
            .OrderByDescending(s => s.IsPrimaryDoctor).ThenBy(s => s.StaffMember.FullName)
            .Select(s => new StaffOptionDto(
                s.Id, s.StaffMemberId, s.StaffMember.FullName, s.RoleAtAssignment, s.IsPrimaryDoctor, s.StaffMember.IsActive,
                SchedulingRules.CanTeach(s.RoleAtAssignment, draft.Type), busyStaff.Contains(s.StaffMemberId)))
            .ToList();

        return new PlacementCheckDto(
            issues.All(i => i.Severity != IssueSeverity.Conflict),
            issues,
            evaluation.AvailableRooms.Select(r => new RoomOptionDto(r.RoomId, r.Code, r.Type)).ToList(),
            staffOptions);
    }

    public async Task<IReadOnlyList<SlotAvailability>> WeekAsync(int termId, CheckPlacementRequest request, CancellationToken ct)
    {
        var draft = request.Draft with { Day = TeachingDay.Saturday, StartPeriod = 1, RoomId = null };
        var existing = request.SessionId is { } id ? await LoadSessionAsync(id, termId, ct) : null;
        var loaded = await loader.LoadAsync(termId, draft.Groups.Select(g => g.GroupId), ct);
        var (candidate, preIssues, _) = await BuildCandidateAsync(termId, draft, existing, ct);
        var week = ConflictEngine.EvaluateWeek(candidate, loaded.Schedule);

        // Problems that do not depend on the time (e.g. staff not on this course) make every slot a conflict.
        if (preIssues.Count == 0)
        {
            return week;
        }

        return week.Select(s => s with { Status = SlotStatus.Conflict, Issues = preIssues.Concat(s.Issues).ToList() }).ToList();
    }

    public async Task<SessionDto> CreateAsync(int termId, SessionDraft draft, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.LockTermAsync(termId, ct);

        await EvaluateOrThrowAsync(termId, null, draft, ct);
        var now = DateTime.UtcNow;
        var session = new Session
        {
            OfferingId = draft.OfferingId,
            TermId = termId,
            CreatedAtUtc = now,
        };
        Apply(session, draft, now);
        db.Sessions.Add(session);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await GetSessionDtoAsync(termId, session.Id, ct);
    }

    public async Task<SessionDto> UpdateAsync(int sessionId, SessionDraft draft, CancellationToken ct)
    {
        var termId = await db.Sessions.Where(s => s.Id == sessionId).Select(s => (int?)s.TermId).FirstOrDefaultAsync(ct)
            ?? throw BusinessRuleException.NotFound("Session");

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.LockTermAsync(termId, ct);

        var session = await db.Sessions.Include(s => s.Groups).Include(s => s.Staff).FirstAsync(s => s.Id == sessionId, ct);
        if (draft.OfferingId != session.OfferingId)
        {
            throw new BusinessRuleException("A session cannot be moved to a different course.");
        }

        await EvaluateOrThrowAsync(termId, session, draft, ct);
        Apply(session, draft, DateTime.UtcNow);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await GetSessionDtoAsync(termId, session.Id, ct);
    }

    public async Task DeleteAsync(int sessionId, CancellationToken ct)
    {
        var session = await db.Sessions.FirstOrDefaultAsync(s => s.Id == sessionId, ct) ?? throw BusinessRuleException.NotFound("Session");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.LockTermAsync(session.TermId, ct);
        db.Sessions.Remove(session);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    /// <summary>
    /// Removes every scheduled session from the given term in a single locked transaction.
    /// The per-term advisory lock ensures no concurrent scheduler can add sessions mid-delete.
    /// </summary>
    public async Task ClearTimetableAsync(int termId, CancellationToken ct)
    {
        if (!await db.Terms.AnyAsync(t => t.Id == termId, ct))
            throw BusinessRuleException.NotFound("Term");

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.LockTermAsync(termId, ct);
        await db.Sessions.Where(s => s.TermId == termId).ExecuteDeleteAsync(ct);
        await tx.CommitAsync(ct);
    }

    private async Task EvaluateOrThrowAsync(int termId, Session? existing, SessionDraft draft, CancellationToken ct)
    {
        if (draft.Day is null || draft.StartPeriod is null)
        {
            throw new BusinessRuleException("Choose a day and start period for the session.");
        }

        var loaded = await loader.LoadAsync(termId, draft.Groups.Select(g => g.GroupId), ct);
        var (candidate, preIssues, _) = await BuildCandidateAsync(termId, draft, existing, ct);
        var evaluation = ConflictEngine.Evaluate(candidate, loaded.Schedule, EvaluationMode.Final);
        var issues = preIssues.Concat(evaluation.Issues).ToList();
        var conflicts = issues.Where(i => i.Severity == IssueSeverity.Conflict).ToList();
        if (conflicts.Count > 0)
        {
            throw BusinessRuleException.Conflict(
                conflicts.Count == 1 ? conflicts[0].Message : $"The session cannot be placed: {conflicts.Count} conflicts.",
                issues);
        }
    }

    /// <summary>
    /// Turns a draft into an engine candidate. Checks that need the offering (R-CF-06: staff must be on the offering)
    /// are returned as issues so the UI shows them like any other conflict.
    /// </summary>
    private async Task<(PlacementCandidate Candidate, List<SchedulingIssue> PreIssues, List<OfferingStaff> OfferingStaff)> BuildCandidateAsync(
        int termId, SessionDraft draft, Session? existing, CancellationToken ct)
    {
        var offering = await db.Offerings.AsNoTracking()
            .Include(o => o.Staff).ThenInclude(s => s.StaffMember)
            .Include(o => o.Audiences)
            .Include(o => o.Course)
            .FirstOrDefaultAsync(o => o.Id == draft.OfferingId, ct)
            ?? throw BusinessRuleException.NotFound("Course offering");
        if (offering.TermId != termId)
        {
            throw new BusinessRuleException("This course is not offered in the selected term.");
        }

        var preIssues = new List<SchedulingIssue>();
        var staff = new List<CandidateStaff>();
        foreach (var offeringStaffId in draft.OfferingStaffIds)
        {
            var assignment = offering.Staff.FirstOrDefault(s => s.Id == offeringStaffId);
            if (assignment is null)
            {
                preIssues.Add(new SchedulingIssue(IssueSeverity.Conflict, "StaffNotOnOffering", "R-CF-06",
                    "Only staff assigned to this course can teach its sessions.", []));
                continue;
            }

            var isNew = existing is null || existing.Staff.All(s => s.OfferingStaffId != offeringStaffId);
            staff.Add(new CandidateStaff(assignment.StaffMemberId, assignment.RoleAtAssignment, isNew));
        }

        var groups = draft.Groups.Select(g => new CandidateGroup(
                g.GroupId,
                g.Participation,
                g.Participation == Participation.Part ? g.PartStudentCount : null,
                existing is null || existing.Groups.All(x => x.GroupId != g.GroupId)))
            .ToList();

        var candidate = new PlacementCandidate
        {
            SessionId = existing?.Id,
            SessionType = draft.Type,
            IsOnline = draft.IsOnline,
            Span = new PeriodSpan(draft.Day ?? TeachingDay.Saturday, draft.StartPeriod ?? 1, draft.PeriodCount),
            RoomId = draft.RoomId,
            RoomStatus = draft.IsOnline ? RoomAssignment.Confirmed : draft.RoomStatus,
            RoomIsNewSelection = existing is null || existing.RoomId != draft.RoomId,
            Groups = groups,
            Staff = staff,
            Cohorts = offering.Audiences.Select(a => new AudienceScope(a.ProgramId, a.Level, a.SectionId)).ToList(),
            ExpectedPeriods = SchedulingRules.ExpectedPeriods(draft.Type, offering.Course.LecturePeriods),
            DurationIsNew = existing is null || existing.PeriodCount != draft.PeriodCount || existing.Type != draft.Type,
            TypeIsOffered = CourseComponents.Includes(offering.Course.Components, draft.Type),
            TypeIsNew = existing is null || existing.Type != draft.Type,
        };
        return (candidate, preIssues, offering.Staff);
    }

    private static void Apply(Session session, SessionDraft draft, DateTime now)
    {
        session.Type = draft.Type;
        session.IsOnline = draft.IsOnline;
        session.Day = draft.Day!.Value;
        session.StartPeriod = draft.StartPeriod!.Value;
        session.PeriodCount = draft.PeriodCount;
        session.RoomId = draft.IsOnline ? null : draft.RoomId;
        session.RoomStatus = draft.IsOnline ? RoomAssignment.Confirmed : draft.RoomStatus;
        session.SplitLabel = Text.Optional(draft.SplitLabel);
        session.UpdatedAtUtc = now;

        // Reconcile in place: rows are keyed by (SessionId, GroupId) / (SessionId, OfferingStaffId), so removing and
        // re-adding the same key in one unit of work is not allowed.
        var wantedGroups = draft.Groups.ToDictionary(g => g.GroupId);
        session.Groups.RemoveAll(g => !wantedGroups.ContainsKey(g.GroupId));
        foreach (var input in wantedGroups.Values)
        {
            var row = session.Groups.FirstOrDefault(g => g.GroupId == input.GroupId);
            if (row is null)
            {
                row = new SessionGroup { GroupId = input.GroupId };
                session.Groups.Add(row);
            }

            row.Participation = input.Participation;
            row.PartStudentCount = input.Participation == Participation.Part ? input.PartStudentCount : null;
        }

        var wantedStaff = draft.OfferingStaffIds.ToHashSet();
        session.Staff.RemoveAll(s => !wantedStaff.Contains(s.OfferingStaffId));
        foreach (var id in wantedStaff.Where(id => session.Staff.All(s => s.OfferingStaffId != id)))
        {
            session.Staff.Add(new SessionStaff { OfferingStaffId = id });
        }
    }

    private async Task<Session> LoadSessionAsync(int sessionId, int termId, CancellationToken ct)
    {
        var session = await db.Sessions.AsNoTracking().Include(s => s.Groups).Include(s => s.Staff).FirstOrDefaultAsync(s => s.Id == sessionId, ct)
            ?? throw BusinessRuleException.NotFound("Session");
        return session.TermId == termId ? session : throw new BusinessRuleException("The session belongs to a different term.");
    }

    private async Task<SessionDto> GetSessionDtoAsync(int termId, int sessionId, CancellationToken ct)
    {
        var loaded = await loader.LoadAsync(termId, [], ct);
        var session = loaded.Sessions.First(s => s.Id == sessionId);
        return ToDto(session, HealthIssues(session, loaded.Schedule));
    }

    /// <summary>Re-checks a saved session against the current data (e.g. staff made inactive later, R-CF-09).</summary>
    private static IReadOnlyList<SchedulingIssue> HealthIssues(Session s, TermSchedule schedule)
    {
        var candidate = new PlacementCandidate
        {
            SessionId = s.Id,
            SessionType = s.Type,
            IsOnline = s.IsOnline,
            Span = new PeriodSpan(s.Day, s.StartPeriod, s.PeriodCount),
            RoomId = s.RoomId,
            RoomStatus = s.RoomStatus,
            RoomIsNewSelection = false,
            Groups = s.Groups.Select(g => new CandidateGroup(g.GroupId, g.Participation, g.PartStudentCount, false)).ToList(),
            Staff = s.Staff.Select(st => new CandidateStaff(st.OfferingStaff.StaffMemberId, st.OfferingStaff.RoleAtAssignment, false)).ToList(),
            Cohorts = s.Offering.Audiences.Select(a => new AudienceScope(a.ProgramId, a.Level, a.SectionId)).ToList(),
            ExpectedPeriods = SchedulingRules.ExpectedPeriods(s.Type, s.Offering.Course.LecturePeriods),
            DurationIsNew = false,   // a saved session is re-checked, not rejected, for a length that predates R-SES-12
            TypeIsOffered = CourseComponents.Includes(s.Offering.Course.Components, s.Type),
            TypeIsNew = false,       // likewise for a type the course has since dropped (R-CRS-08): kept, never rejected
        };
        return ConflictEngine.Evaluate(candidate, schedule).Issues.Where(i => i.Severity != IssueSeverity.Info).ToList();
    }

    private static SessionDto ToDto(Session s, IReadOnlyList<SchedulingIssue> issues) => new(
        s.Id,
        s.OfferingId,
        s.Offering.CourseId,
        s.Offering.Course.Code,
        s.Offering.Course.Name,
        s.Type,
        s.IsOnline,
        s.Day,
        s.StartPeriod,
        s.PeriodCount,
        s.RoomId,
        s.Room?.Code,
        s.RoomStatus,
        s.SplitLabel,
        s.Groups
            .OrderBy(g => g.Group.Name)
            .Select(g => new SessionGroupDto(g.GroupId, g.Group.Name, GroupLabels.Describe(g.Group), g.Group.ProgramId, g.Group.SpecializationId,
                g.Group.Level, g.Participation, g.PartStudentCount))
            .ToList(),
        s.Staff
            .Select(st => new SessionStaffDto(st.OfferingStaffId, st.OfferingStaff.StaffMemberId, st.OfferingStaff.StaffMember.FullName,
                st.OfferingStaff.RoleAtAssignment, st.OfferingStaff.StaffMember.IsActive))
            .ToList(),
        s.Staff.Count == 0,
        issues);

    private static TermDto ToTermDto(Term t) =>
        new(t.Id, t.AcademicYearId, t.AcademicYear.Label, t.Type, $"{t.Type} {t.AcademicYear.Label}", SchedulingRules.MaxPeriodsPerSession(t.Type));
}
