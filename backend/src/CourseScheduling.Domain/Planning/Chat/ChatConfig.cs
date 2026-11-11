namespace CourseScheduling.Domain.Planning.Chat;

/// <summary>Turns the administrator's requests (the directives) into the engine's configuration. The college's own day rules are always on.</summary>
public static class ChatConfig
{
    /// <summary>A quick search for chat edits (one candidate): the draft is repaired, not rebuilt from nothing.</summary>
    public static PlannerConfig Quick(int seed = 1) => new() { Seed = seed, Iterations = 700, TimeLimitMs = 6000, CandidateCount = 1 };

    public static PlannerConfig From(IReadOnlyList<ChatDirective> directives, PlannerConfig? start = null)
    {
        var cfg = start ?? Quick();
        List<StaffOff> staffOff = [];
        List<RoleDayOff> roles = [];
        List<StaffMaxDays> maxDays = [];
        List<SpreadRule> spread = [];
        List<LevelOff> levelOff = [];
        List<CohortWeekend> cohortWeekends = [];
        List<GroupWeekend> groupWeekends = [];
        List<int> focus = [];
        var extraLevels = new List<int>(cfg.ExtraHolidayLevels);
        TeachingDay? preferred = cfg.PreferredWeekend;
        var gaps = cfg.Gaps;
        var late = cfg.LateSessions;
        var align = cfg.AlignTasByCourse;

        foreach (var d in directives)
        {
            var programs = d.ProgramId is { } p ? new[] { p } : [];
            switch (d.Kind)
            {
                case DirectiveKinds.StaffDayOff when d.StaffId is { } s && d.Day is { } day:
                    staffOff.Add(new StaffOff(s, day));
                    break;
                case DirectiveKinds.StaffOnlyDay when d.StaffId is { } s && d.Day is { } only:
                    // "his only day is Thursday": every other teaching day is a day off for that person
                    foreach (var other in SchedulingRules.Days.Where(x => x != only)) staffOff.Add(new StaffOff(s, other));
                    break;
                case DirectiveKinds.RoleDayOff when d.Role is { } role && d.Day is { } day:
                    roles.Add(new RoleDayOff(role, day));
                    break;
                case DirectiveKinds.StaffMaxDays when d.StaffId is { } s && d.Count is { } n:
                    maxDays.Add(new StaffMaxDays(s, n, 8));
                    break;
                case DirectiveKinds.SpreadSessions when d.Level is { } l && d.Type is { } type:
                    spread.Add(new SpreadRule(l, programs, type));
                    break;
                case DirectiveKinds.LevelDayOff when d.Level is { } l && d.Day is { } day:
                    // Saturday or Thursday is the level's weekly holiday; any other day is an extra holiday (Level 4 has one by default)
                    if (day is TeachingDay.Saturday or TeachingDay.Thursday) cohortWeekends.Add(new CohortWeekend(l, programs, day));
                    else
                    {
                        levelOff.Add(new LevelOff(l, programs, day));
                        if (!extraLevels.Contains(l)) extraLevels.Add(l);
                    }

                    break;
                case DirectiveKinds.GroupWeekend when d.GroupId is { } g && d.Day is { } day:
                    groupWeekends.Add(new GroupWeekend(g, day));
                    break;
                case DirectiveKinds.PreferWeekend when d.Day is { } day:
                    preferred = day;
                    break;
                case DirectiveKinds.MinimizeGaps:
                    gaps = new SoftRule { Enabled = true, Weight = 10 };
                    break;
                case DirectiveKinds.NoLate:
                    late = new SoftRule { Enabled = true, Weight = 8, Target = 5 };
                    break;
                case DirectiveKinds.AlignTas:
                    align = true;
                    break;
                case DirectiveKinds.FocusGroup when d.GroupId is { } g:
                    focus.Add(g);
                    break;
            }
        }

        return cfg with
        {
            StaffOffDays = staffOff, RoleDayOffs = roles, StaffMaxDays = maxDays, SpreadSessions = spread, LevelOffDays = levelOff, CohortWeekends = cohortWeekends,
            GroupWeekends = groupWeekends, FocusGroups = focus, ExtraHolidayLevels = extraLevels, PreferredWeekend = preferred, Gaps = gaps, LateSessions = late, AlignTasByCourse = align,
        };
    }

    /// <summary>Adds requests; a later one about the same subject replaces the earlier one.</summary>
    public static List<ChatDirective> Merge(IReadOnlyList<ChatDirective> existing, IEnumerable<ChatDirective> added)
    {
        var list = existing.ToList();
        foreach (var d in added)
        {
            list.RemoveAll(x => x.Subject == d.Subject);
            list.Add(d);
        }

        return list;
    }
}
