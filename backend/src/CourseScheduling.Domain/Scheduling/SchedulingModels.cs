namespace CourseScheduling.Domain.Scheduling;

/// <summary>A block of whole, consecutive periods on one day (R-TIME-04).</summary>
public readonly record struct PeriodSpan(TeachingDay Day, int StartPeriod, int PeriodCount)
{
    public int EndPeriod => StartPeriod + PeriodCount - 1;

    /// <summary>Two spans overlap when they share at least one period on the same day.</summary>
    public bool Overlaps(PeriodSpan other) =>
        Day == other.Day && StartPeriod <= other.EndPeriod && other.StartPeriod <= EndPeriod;

    public bool Covers(int period) => period >= StartPeriod && period <= EndPeriod;

    public override string ToString() =>
        PeriodCount == 1 ? $"{Day} P{StartPeriod}" : $"{Day} P{StartPeriod}–P{EndPeriod}";
}

/// <summary>How a Group attends an already scheduled Session.</summary>
public sealed record GroupAttendance(int GroupId, Participation Participation, int? PartStudentCount, string? SplitLabel = null);

/// <summary>A Group on the Session being placed. IsNewAssignment is false for Groups already on an existing Session.</summary>
public sealed record CandidateGroup(int GroupId, Participation Participation, int? PartStudentCount, bool IsNewAssignment = true);

/// <summary>A staff member on the Session being placed. Role is the role at assignment (R-STF-06).</summary>
public sealed record CandidateStaff(int StaffId, StaffRole Role, bool IsNewAssignment = true);

/// <summary>The Session being placed, moved or edited.</summary>
public sealed record PlacementCandidate
{
    /// <summary>Set when an existing Session is being moved/edited, so it is not compared with itself.</summary>
    public int? SessionId { get; init; }
    public required SessionType SessionType { get; init; }
    public required bool IsOnline { get; init; }
    public required PeriodSpan Span { get; init; }
    public int? RoomId { get; init; }

    /// <summary>Tba: no room on purpose (R-ROOM-07). NeedsReview: the room is provisional (R-ROOM-08). Ignored for an online session.</summary>
    public RoomAssignment RoomStatus { get; init; } = RoomAssignment.Confirmed;

    /// <summary>False when an existing Session keeps its current room (so a later-deactivated room is not re-rejected).</summary>
    public bool RoomIsNewSelection { get; init; } = true;
    public IReadOnlyList<CandidateGroup> Groups { get; init; } = [];
    public IReadOnlyList<CandidateStaff> Staff { get; init; } = [];

    /// <summary>Who the course is for (its audiences). With no Groups, the whole audience is treated as one cohort.</summary>
    public IReadOnlyList<AudienceScope> Cohorts { get; init; } = [];

    /// <summary>How many periods this type must last (R-SES-12); null means unknown, so the length is not checked against it.</summary>
    public int? ExpectedPeriods { get; init; }

    /// <summary>True for a new session or one whose length is being changed. An existing session that keeps a length that
    /// predates the rule is only reported (Info), never rejected or rewritten.</summary>
    public bool DurationIsNew { get; init; } = true;

    /// <summary>The day the session is saved on, for an existing session; null for a new one. A session that stays on its
    /// saved day is only warned about when it falls outside confirmed availability, never rejected (R-STF-17).</summary>
    public TeachingDay? SavedDay { get; init; }

    /// <summary>Whether the course has this session's type among its teaching components (R-CRS-08).</summary>
    public bool TypeIsOffered { get; init; } = true;

    /// <summary>True for a new session or one whose type changes. A saved session of a type the course has since dropped is
    /// kept and only noted (Info), never rejected or rewritten.</summary>
    public bool TypeIsNew { get; init; } = true;
}

/// <summary>An already scheduled Session in the same Term, as the engine needs to see it.</summary>
public sealed record ScheduledSession(
    int SessionId,
    string Title,
    PeriodSpan Span,
    int? RoomId,
    IReadOnlyList<GroupAttendance> Groups,
    IReadOnlyList<int> StaffIds,
    IReadOnlyList<AudienceScope>? Cohorts = null);

public sealed record GroupFacts(int GroupId, string DisplayName, int AcademicYearId, int? StudentCount, bool IsArchived, int? ProgramId = null, int? Level = null);

/// <summary>A staff member as the engine sees it. Availability defaults to "not set" (unrestricted for full-time staff).</summary>
public sealed record StaffFacts(
    int StaffId,
    string Name,
    bool IsActive,
    EmploymentType Employment = EmploymentType.FullTime,
    AvailabilityStatus Availability = AvailabilityStatus.NotSet,
    IReadOnlyList<TeachingDay>? AvailableDays = null);

public sealed record RoomFacts(int RoomId, string Code, RoomType Type, bool IsActive);

/// <summary>Everything the engine needs to know about one Term's timetable.</summary>
public sealed class TermSchedule
{
    public required TermType TermType { get; init; }
    public required int AcademicYearId { get; init; }
    public required IReadOnlyList<ScheduledSession> Sessions { get; init; }
    public required IReadOnlyDictionary<int, GroupFacts> Groups { get; init; }
    public required IReadOnlyDictionary<int, StaffFacts> Staff { get; init; }

    /// <summary>All rooms (active and inactive).</summary>
    public required IReadOnlyDictionary<int, RoomFacts> Rooms { get; init; }
}

public enum IssueSeverity
{
    /// <summary>Hard conflict: the placement is rejected.</summary>
    Conflict = 0,

    /// <summary>The placement is allowed, but the scheduler must be told.</summary>
    Warning = 1,

    /// <summary>A neutral indicator, such as "staff TBA".</summary>
    Info = 2,
}

public sealed record SchedulingIssue(
    IssueSeverity Severity,
    string Code,
    string RuleId,
    string Message,
    IReadOnlyList<int> RelatedSessionIds);

public sealed record PlacementEvaluation(IReadOnlyList<SchedulingIssue> Issues, IReadOnlyList<RoomFacts> AvailableRooms)
{
    public bool IsAllowed => Issues.All(i => i.Severity != IssueSeverity.Conflict);
}

public enum EvaluationMode
{
    /// <summary>A real placement: an in-person Session must have its room chosen.</summary>
    Final = 0,

    /// <summary>Checking a day/period before a room is chosen (e.g. when hovering a timetable cell).</summary>
    SlotPreview = 1,
}

public enum SlotStatus
{
    Available = 0,
    Warning = 1,
    Conflict = 2,
}

public sealed record SlotAvailability(
    TeachingDay Day,
    int StartPeriod,
    SlotStatus Status,
    int FreeRoomCount,
    IReadOnlyList<SchedulingIssue> Issues);

/// <summary>Stable issue codes that the API and UI can rely on.</summary>
public static class IssueCodes
{
    public const string SessionTooLong = "SessionTooLong";
    public const string WrongDuration = "WrongDuration";
    public const string ComponentNotOffered = "ComponentNotOffered";
    public const string PeriodOutOfDay = "PeriodOutOfDay";
    public const string GroupsNotAssigned = "GroupsNotAssigned";
    public const string CohortOverlap = "CohortOverlap";
    public const string DuplicateGroup = "DuplicateGroup";
    public const string UnknownGroup = "UnknownGroup";
    public const string GroupWrongYear = "GroupWrongYear";
    public const string GroupWrongTerm = "GroupWrongTerm";
    public const string GroupArchived = "GroupArchived";
    public const string InvalidPartCount = "InvalidPartCount";
    public const string OnlineWithRoom = "OnlineWithRoom";
    public const string RoomRequired = "RoomRequired";
    public const string RoomPending = "RoomPending";
    public const string RoomTbaWithRoom = "RoomTbaWithRoom";
    public const string RoomUnderReview = "RoomUnderReview";
    public const string UnknownRoom = "UnknownRoom";
    public const string RoomInactive = "RoomInactive";
    public const string RoomOverlap = "RoomOverlap";
    public const string NoRoomAvailable = "NoRoomAvailable";
    public const string DuplicateStaff = "DuplicateStaff";
    public const string UnknownStaff = "UnknownStaff";
    public const string StaffRoleNotAllowed = "StaffRoleNotAllowed";
    public const string StaffInactive = "StaffInactive";
    public const string StaffInactiveAssigned = "StaffInactiveAssigned";
    public const string StaffOverlap = "StaffOverlap";
    public const string StaffPending = "StaffPending";
    public const string StaffAvailabilityNotSet = "StaffAvailabilityNotSet";
    public const string StaffOutsideProvisionalDays = "StaffOutsideProvisionalDays";
    public const string StaffUnavailableDay = "StaffUnavailableDay";
    public const string StaffOutsideConfirmedDays = "StaffOutsideConfirmedDays";
    public const string GroupOverlap = "GroupOverlap";
    public const string SplitCapacityExceeded = "SplitCapacityExceeded";
    public const string SplitCapacityUnverified = "SplitCapacityUnverified";
}
