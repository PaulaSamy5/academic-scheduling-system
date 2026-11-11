using CourseScheduling.Domain.Scheduling;

namespace CourseScheduling.Domain.Planning;

/// <summary>Shared helpers that turn plan units into what the conflict engine and the scorer read.</summary>
internal static class PlanWorld
{
    public static ScheduledSession ToScheduled(PlanUnit u, int id, Placement pl) => new(
        id,
        u.Title,
        new PeriodSpan(pl.Day, pl.StartPeriod, u.PeriodCount),
        u.IsOnline ? null : pl.RoomId,
        u.Groups.Select(g => new GroupAttendance(g.GroupId, g.Participation, g.PartStudentCount, u.SplitLabel)).ToList(),
        u.Staff.Select(s => s.StaffId).ToList(),
        u.Cohorts);

    /// <summary>
    /// The candidate the engine checks. A unit that stays exactly where it is today is checked as a SAVED session (so a
    /// session that predates a rule is warned about, never rejected, as everywhere else); anything moved or new is checked strictly.
    /// </summary>
    public static PlacementCandidate ToCandidate(PlanUnit u, int id, PeriodSpan span, int? roomId, bool asSaved) => new()
    {
        SessionId = id,
        SessionType = u.Type,
        IsOnline = u.IsOnline,
        Span = span,
        RoomId = u.IsOnline ? null : roomId,
        RoomStatus = RoomAssignment.Confirmed,
        RoomIsNewSelection = !asSaved,
        Groups = u.Groups.Select(g => g with { IsNewAssignment = !asSaved }).ToList(),
        Staff = u.Staff.Select(s => s with { IsNewAssignment = !asSaved }).ToList(),
        Cohorts = u.Cohorts,
        ExpectedPeriods = u.ExpectedPeriods,
        DurationIsNew = !asSaved,
        SavedDay = asSaved ? u.Current?.Day : null,
        TypeIsOffered = true,
        TypeIsNew = !asSaved,
    };

    public static bool IsAtCurrent(PlanUnit u, Placement pl) =>
        u.Current is { } c && c.Day == pl.Day && c.StartPeriod == pl.StartPeriod && c.RoomId == pl.RoomId;

    public static TermSchedule ScheduleOf(PlannerProblem p, List<ScheduledSession> live) => new()
    {
        TermType = p.Base.TermType,
        AcademicYearId = p.Base.AcademicYearId,
        Sessions = live,
        Groups = p.Base.Groups,
        Staff = p.Base.Staff,
        Rooms = p.Base.Rooms,
    };

    public static List<ScoredItem> BaseItems(PlannerProblem p)
    {
        var items = new List<ScoredItem>(p.Base.Sessions.Count);
        foreach (var s in p.Base.Sessions)
        {
            var tags = p.BaseTags.TryGetValue(s.SessionId, out var t) ? t.ToArray() : [];
            items.Add(new ScoredItem($"B{s.SessionId}", (int)s.Span.Day, s.Span.StartPeriod, s.Span.PeriodCount,
                s.Groups.Select(g => g.GroupId).ToArray(), s.StaffIds.ToArray(), tags, s.RoomId, false));
        }

        return items;
    }

    public static List<ScoredItem> ItemsOf(PlannerProblem p, IReadOnlyDictionary<string, Placement> placed, List<ScoredItem>? baseItems = null)
    {
        var items = new List<ScoredItem>(baseItems ?? BaseItems(p));
        foreach (var u in p.Units)
        {
            if (!placed.TryGetValue(u.Key, out var pl)) continue;
            items.Add(new ScoredItem(u.Key, (int)pl.Day, pl.StartPeriod, u.PeriodCount,
                u.Groups.Select(g => g.GroupId).ToArray(), u.Staff.Select(s => s.StaffId).ToArray(), u.Tags.ToArray(), u.IsOnline ? null : pl.RoomId, true, (int)u.Type, u.OfferingId));
        }

        return items;
    }

    public static HashSet<int> MovableStaff(PlannerProblem p) => p.Units.SelectMany(u => u.Staff.Select(s => s.StaffId)).ToHashSet();

    public static HashSet<int> MovableGroups(PlannerProblem p) => p.Units.SelectMany(u => u.Groups.Select(g => g.GroupId)).ToHashSet();

    /// <summary>The room a unit may use under the lab rule: labs only in lab rooms, everything else never in them.</summary>
    public static bool RoomFits(PlanUnit u, RoomFacts room, bool keepLabsInLabRooms) =>
        !keepLabsInLabRooms || (u.Type == SessionType.Lab) == (room.Type == RoomType.Lab);
}
