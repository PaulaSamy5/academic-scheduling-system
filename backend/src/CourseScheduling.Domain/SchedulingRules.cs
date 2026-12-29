namespace CourseScheduling.Domain;

/// <summary>Fixed scheduling constants and simple rule lookups from REQUIREMENTS.md.</summary>
public static class SchedulingRules
{
    /// <summary>R-TIME-02: exactly 7 periods per day.</summary>
    public const int PeriodsPerDay = 7;

    /// <summary>R-TIME-03: each period is 50 minutes (informational; no clock times are defined, R-TIME-08).</summary>
    public const int MinutesPerPeriod = 50;

    /// <summary>R-ACAD-08: fixed academic levels 1–4, plus optional Spring-only Newcomers cohort before Level 1.</summary>
    public const int NewcomersLevel = 0;
    public const int MinLevel = 1;
    public const int MaxLevel = 4;

    public static readonly IReadOnlyList<TeachingDay> Days = Enum.GetValues<TeachingDay>();

    /// <summary>R-TIME-06 / R-TIME-07: maximum session length per term.</summary>
    public static int MaxPeriodsPerSession(TermType termType) => termType == TermType.Summer ? 7 : 3;

    /// <summary>R-STF-07: Doctor → Lecture only; TA → Tutorial and Lab only.</summary>
    public static bool CanTeach(StaffRole role, SessionType sessionType) => role switch
    {
        StaffRole.Doctor => sessionType == SessionType.Lecture,
        StaffRole.TeachingAssistant => sessionType is SessionType.Tutorial or SessionType.Lab,
        _ => false,
    };

    public static bool IsValidLevel(int level) => level is NewcomersLevel or (>= MinLevel and <= MaxLevel);

    public static bool IsSpecializationLevel(int level) => level is >= MinLevel and <= MaxLevel;

    /// <summary>Newcomers (level 0) is only allowed in the Spring term.</summary>
    public static bool IsLevelAllowedInTerm(int level, TermType termType) => level != NewcomersLevel || termType == TermType.Spring;

    public static bool IsValidLevel(int level, TermType termType) => IsValidLevel(level) && IsLevelAllowedInTerm(level, termType);

    public static string FormatLevel(int level) => level == NewcomersLevel ? "Newcomers" : $"Level {level}";

    public static string FormatShortLevel(int level) => level == NewcomersLevel ? "Newcomers" : $"L{level}";

    /// <summary>R-SES-12: a Lab is always 100 minutes (2 periods).</summary>
    public const int LabPeriods = 2;

    /// <summary>R-SES-12: a Tutorial / Section is always 50 minutes (1 period).</summary>
    public const int TutorialPeriods = 1;

    /// <summary>R-SES-12: a Lecture's length belongs to its Course (Course.LecturePeriods); this is the starting value.</summary>
    public const int DefaultLecturePeriods = 2;

    /// <summary>The number of periods a session of this type must last (R-SES-12). 50 minutes = 1 period.</summary>
    public static int ExpectedPeriods(SessionType type, int lecturePeriods) => type switch
    {
        SessionType.Lab => LabPeriods,
        SessionType.Tutorial => TutorialPeriods,
        _ => lecturePeriods,
    };

    public static int MinutesFor(int periods) => periods * MinutesPerPeriod;

    /// <summary>
    /// A Specialization is usable from its MinimumLevel upwards: one starting at Level 2 is available at Levels 2, 3
    /// and 4, never at Level 1. (R-ACAD-06: Level 3 is the normal start, but the start level is chosen per specialization.)
    /// </summary>
    public static bool IsSpecializationAvailableAt(int minimumLevel, int level) => level >= minimumLevel;
}
