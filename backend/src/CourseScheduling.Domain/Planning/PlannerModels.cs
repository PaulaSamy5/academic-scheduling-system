using CourseScheduling.Domain.Scheduling;

namespace CourseScheduling.Domain.Planning;

/// <summary>Who a session is for, as the level rules need it: a program (null = any) and a level (null = any).</summary>
public readonly record struct LevelTag(int? ProgramId, int? Level);

/// <summary>Where a unit sits in a plan: a day, a start period and (in person) a room.</summary>
public sealed record Placement(string Key, TeachingDay Day, int StartPeriod, int? RoomId);

/// <summary>
/// One weekly meeting the planner has to place: a session already on the timetable that may be moved, or a course component still
/// waiting to be scheduled. The planner never changes WHO attends (groups), WHO teaches or how long it lasts; it only chooses the
/// day, the start period and the room. Lecture Splitting batches are separate units, each with its own groups.
/// </summary>
public sealed record PlanUnit
{
    /// <summary>Stable id: "S{sessionId}" for a saved session, "N:..." for a new one. The same data always gives the same key.</summary>
    public required string Key { get; init; }
    public int? SessionId { get; init; }
    public required int OfferingId { get; init; }
    public required string CourseCode { get; init; }
    public required string Title { get; init; }
    public required SessionType Type { get; init; }
    public required int PeriodCount { get; init; }
    public bool IsOnline { get; init; }
    public IReadOnlyList<CandidateGroup> Groups { get; init; } = [];
    public IReadOnlyList<CandidateStaff> Staff { get; init; } = [];
    public IReadOnlyList<AudienceScope> Cohorts { get; init; } = [];
    public IReadOnlyList<LevelTag> Tags { get; init; } = [];
    public int? LectureBatchId { get; init; }
    public string? SplitLabel { get; init; }

    /// <summary>The length the rules expect (R-SES-12), so a NEW session is checked against it.</summary>
    public int? ExpectedPeriods { get; init; }

    /// <summary>Where it is today (a saved session); null for a new unit.</summary>
    public Placement? Current { get; init; }

    public bool IsExisting => SessionId.HasValue;
    public int EngineId(int index) => SessionId ?? -(index + 1);
}

/// <summary>Everything one planning run works on. <see cref="Base"/> holds the sessions that stay where they are.</summary>
public sealed class PlannerProblem
{
    /// <summary>The term as it is, WITHOUT the units: sessions outside the plan's scope or kept in place.</summary>
    public required TermSchedule Base { get; init; }
    public required IReadOnlyList<PlanUnit> Units { get; init; }
    public required PlannerConfig Config { get; init; }
    public required IReadOnlyDictionary<int, StaffRole> StaffRoles { get; init; }

    /// <summary>Program/level of the sessions in <see cref="Base"/>, by session id, for the level free-day rules.</summary>
    public IReadOnlyDictionary<int, IReadOnlyList<LevelTag>> BaseTags { get; init; } = new Dictionary<int, IReadOnlyList<LevelTag>>();

    /// <summary>Units the administrator has fixed in place; a regeneration never moves them.</summary>
    public IReadOnlyList<Placement> Pinned { get; init; } = [];

    private DayPolicy? _policy;

    /// <summary>The college day rules for this run, decided once from the data and the administrator's requests.</summary>
    public DayPolicy Policy => _policy ??= DayPolicy.Decide(this);

    /// <summary>The same problem with other preferences (and so a fresh day policy).</summary>
    public PlannerProblem With(PlannerConfig config, IReadOnlyList<Placement>? pinned = null) => new()
    {
        Base = Base, Units = Units, Config = config, StaffRoles = StaffRoles, BaseTags = BaseTags, Pinned = pinned ?? Pinned,
    };
}

public sealed record UnscheduledUnit(string Key, string Title, IReadOnlyList<string> Reasons);

/// <summary>One staff member's days: which have sessions and which are completely free (across the whole scope, not per group).</summary>
public sealed record StaffDays(int StaffId, string Name, StaffRole Role, IReadOnlyList<TeachingDay> UsedDays, IReadOnlyList<TeachingDay> FreeDays, int Periods);

public sealed record LevelFreeResult(int Level, string Label, IReadOnlyList<TeachingDay> AllowedDays, IReadOnlyList<TeachingDay> FreeDays, int Required, bool Met, bool Hard);

public sealed record ScoreComponent(string Name, double Penalty, string Detail);

/// <summary>What a plan looks like, in numbers an administrator can compare.</summary>
public sealed record PlanMetrics(
    int Placed,
    int Unscheduled,
    double Objective,
    IReadOnlyList<ScoreComponent> Components,
    IReadOnlyList<StaffDays> Staff,
    int DoctorCount, int DoctorsAtMin, int DoctorsAtPreferred, double DoctorAverageFreeDays,
    int TaCount, int TasAtMin, int TasAtPreferred, double TaAverageFreeDays,
    IReadOnlyList<LevelFreeResult> Levels,
    int TotalGaps,
    double LoadImbalance,
    int LongDayExcess,
    int RoomChanges,
    int ProvisionalDayWarnings);

public sealed record PlanCandidate(
    string Id,
    string Name,
    string Profile,
    int Seed,
    IReadOnlyList<Placement> Placements,
    IReadOnlyList<UnscheduledUnit> Unscheduled,
    PlanMetrics Metrics,
    IReadOnlyList<string> Explanations,
    IReadOnlyList<string> Unmet,
    IReadOnlyList<GroupDaysInfo>? GroupDays = null);

public enum DiagnosticSeverity
{
    /// <summary>The run cannot give a complete valid timetable until this is fixed or a constraint is relaxed.</summary>
    Blocker = 0,
    Warning = 1,
    Info = 2,
}

public sealed record PlanDiagnostic(DiagnosticSeverity Severity, string Code, string Message, IReadOnlyList<string> UnitKeys, string? Suggestion);

public sealed record PlannerResult(IReadOnlyList<PlanCandidate> Candidates, IReadOnlyList<PlanDiagnostic> Diagnostics, bool Blocked, int Units, int ElapsedMs);
