namespace CourseScheduling.Domain.Planning;

/// <summary>How many days off a group of staff should get. A free day has no lecture, tutorial or lab at all, counted across the whole scope.</summary>
public sealed record FreeDayRule
{
    public bool Enabled { get; init; } = true;

    /// <summary>The least number of completely free days wanted.</summary>
    public int Min { get; init; } = 1;

    /// <summary>The number wanted when it is possible (never below <see cref="Min"/>).</summary>
    public int Preferred { get; init; } = 2;

    /// <summary>Hard: a placement that would leave fewer than <see cref="Min"/> free days is never made. Soft (default): it is only penalised.</summary>
    public bool Hard { get; init; }

    /// <summary>0–10: how much a missing free day costs against the other preferences.</summary>
    public int Weight { get; init; } = 6;
}

/// <summary>A day or days that should stay free for every group of one level (across all the programs/groups in scope).</summary>
public sealed record LevelFreeDayRule
{
    public bool Enabled { get; init; } = true;
    public int Level { get; init; } = 4;

    /// <summary>Only these programs (empty = every program in scope).</summary>
    public IReadOnlyList<int> ProgramIds { get; init; } = [];

    /// <summary>The days that may be the free one (for example Sunday–Tuesday for a midweek day). Empty = any day.</summary>
    public IReadOnlyList<TeachingDay> Days { get; init; } = [];

    /// <summary>How many of those days must be free for the whole level.</summary>
    public int Count { get; init; } = 1;
    public bool Hard { get; init; }
    public int Weight { get; init; } = 8;
}

/// <summary>A person who must have no session at all on a day (a request, enforced as a hard rule during the search).</summary>
public sealed record StaffOff(int StaffId, TeachingDay Day);

/// <summary>All the doctors or all the TAs should be free on a day where possible (a preference).</summary>
public sealed record RoleDayOff(StaffRole Role, TeachingDay Day, int Weight = 6);

/// <summary>A person should teach on at most this many days (a preference).</summary>
public sealed record StaffMaxDays(int StaffId, int Max, int Weight = 6);

/// <summary>The extra weekday off of a level (for the programs given, or all): no session of any type on that day.</summary>
public sealed record LevelOff(int Level, IReadOnlyList<int> ProgramIds, TeachingDay Day);

/// <summary>Which of Saturday or Thursday is off for one group (a request).</summary>
public sealed record GroupWeekend(int GroupId, TeachingDay Day);

/// <summary>Which of Saturday or Thursday is off for a whole level (of the programs given, or all).</summary>
public sealed record CohortWeekend(int Level, IReadOnlyList<int> ProgramIds, TeachingDay Day);

/// <summary>Keep the sessions of this type of a level on different days (for each group), as far as possible.</summary>
public sealed record SpreadRule(int Level, IReadOnlyList<int> ProgramIds, SessionType Type, int Weight = 5);

public sealed record SoftRule
{
    public bool Enabled { get; init; } = true;
    public int Weight { get; init; } = 3;

    /// <summary>The limit the rule works against, when it has one (periods or sessions per day).</summary>
    public int? Target { get; init; }
}

/// <summary>
/// The administrator's scheduling preferences. Hard rules (no overlaps, eligibility, confirmed availability, durations) belong to the
/// conflict engine and cannot be switched off here. Everything in this class is a preference, and only <c>Hard = true</c> turns a
/// free-day preference into a rule that is never broken.
/// </summary>
public sealed record PlannerConfig
{
    public int Seed { get; init; } = 1;

    /// <summary>How hard the optimiser searches per candidate (moves tried).</summary>
    public int Iterations { get; init; } = 3000;
    public int CandidateCount { get; init; } = 3;
    public int TimeLimitMs { get; init; } = 20000;

    public FreeDayRule DoctorFreeDays { get; init; } = new();
    public FreeDayRule TaFreeDays { get; init; } = new();
    public IReadOnlyList<LevelFreeDayRule> LevelFreeDays { get; init; } = [];

    public SoftRule Gaps { get; init; } = new() { Weight = 5 };
    public SoftRule DailyLoad { get; init; } = new() { Weight = 3 };

    /// <summary>Target = the longest wanted day for a group, in periods from first to last session.</summary>
    public SoftRule LongDays { get; init; } = new() { Weight = 4, Target = 5 };

    /// <summary>Target = the most sessions wanted in one day for a group.</summary>
    public SoftRule SessionsPerDay { get; init; } = new() { Weight = 3, Target = 4 };

    /// <summary>Target = the most back-to-back periods wanted without a break for a group.</summary>
    public SoftRule ConsecutiveRun { get; init; } = new() { Weight = 2, Target = 4 };
    public SoftRule RoomChanges { get; init; } = new() { Weight = 2 };

    /// <summary>Prefer to leave a session where it is now. Off by default: a re-plan is free to move anything.</summary>
    public SoftRule KeepCurrentSlots { get; init; } = new() { Enabled = false, Weight = 2 };

    /// <summary>Prefer days a part-time person is provisionally available (a Warning from the conflict engine otherwise).</summary>
    public SoftRule ProvisionalDays { get; init; } = new() { Weight = 4 };

    // ── the college's day rules (always on) and the requests the chat adds ─────────────────────────

    /// <summary>
    /// Every group studies five days a week: Saturday OR Thursday is its weekly holiday (never both as study days), and the levels in
    /// <see cref="ExtraHolidayLevels"/> have one more completely free weekday. A day with any session at all (lecture, section or lab) is not free.
    /// </summary>
    public bool EnforceCollegeDays { get; init; } = true;
    public IReadOnlyList<int> ExtraHolidayLevels { get; init; } = [4];

    /// <summary>"Attend the working days": a group with enough sessions should use every one of its working days.</summary>
    public SoftRule GroupDays { get; init; } = new() { Weight = 8 };
    public TeachingDay? PreferredWeekend { get; init; }
    public IReadOnlyList<CohortWeekend> CohortWeekends { get; init; } = [];
    public IReadOnlyList<GroupWeekend> GroupWeekends { get; init; } = [];
    public IReadOnlyList<LevelOff> LevelOffDays { get; init; } = [];
    public IReadOnlyList<StaffOff> StaffOffDays { get; init; } = [];
    public IReadOnlyList<RoleDayOff> RoleDayOffs { get; init; } = [];
    public IReadOnlyList<StaffMaxDays> StaffMaxDays { get; init; } = [];
    public IReadOnlyList<SpreadRule> SpreadSessions { get; init; } = [];

    /// <summary>No session should end after this period (a preference); off by default.</summary>
    public SoftRule LateSessions { get; init; } = new() { Enabled = false, Weight = 5, Target = 5 };

    /// <summary>TAs of the same course should teach on the same days.</summary>
    public bool AlignTasByCourse { get; init; }

    /// <summary>Groups whose daily distribution the administrator asked to improve: their gap, long-day and balance terms count extra.</summary>
    public IReadOnlyList<int> FocusGroups { get; init; } = [];

    /// <summary>Labs only in lab rooms and lectures/tutorials never in them (the room rule recorded on 2026-10-03). Applied as a hard filter.</summary>
    public bool KeepLabsInLabRooms { get; init; } = true;
}
