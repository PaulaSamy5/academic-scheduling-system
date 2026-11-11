using CourseScheduling.Domain.Scheduling;

namespace CourseScheduling.Domain.Planning;

/// <summary>One group's week as the college rules set it: the weekly holiday (Saturday or Thursday), the extra holiday of Level 4, and so the days it studies.</summary>
public sealed record GroupDaysInfo(
    int GroupId, string Name, int? ProgramId, int? Level, TeachingDay Weekend, TeachingDay? ExtraOff,
    IReadOnlyList<TeachingDay> OffDays, IReadOnlyList<TeachingDay> WorkingDays);

/// <summary>
/// The college's day rules, worked out once per run. Each group studies five days (four for a level with an extra holiday): Saturday or
/// Thursday is off, never both as study days, and Level 4 has one more free weekday. The choices are made per program and level, so Business
/// and Business Technology never depend on each other, and they follow staff availability: the holiday goes to the day more of the level's
/// teachers cannot come. The administrator's requests (through the chat) override every choice. Days off are HARD for the search.
/// </summary>
public sealed class DayPolicy
{
    private static readonly TeachingDay[] Midweek = [TeachingDay.Sunday, TeachingDay.Monday, TeachingDay.Tuesday, TeachingDay.Wednesday];

    public static readonly DayPolicy None = new(new Dictionary<int, GroupDaysInfo>(), new Dictionary<(int?, int), (TeachingDay, TeachingDay?)>());

    private readonly Dictionary<(int? Program, int Level), (TeachingDay Weekend, TeachingDay? Extra)> _cohorts;

    public IReadOnlyDictionary<int, GroupDaysInfo> Groups { get; }

    private DayPolicy(IReadOnlyDictionary<int, GroupDaysInfo> groups, IReadOnlyDictionary<(int?, int), (TeachingDay, TeachingDay?)> cohorts)
    {
        Groups = groups;
        _cohorts = cohorts.ToDictionary(kv => kv.Key, kv => kv.Value);
    }

    public static DayPolicy Decide(PlannerProblem p)
    {
        var cfg = p.Config;
        if (!cfg.EnforceCollegeDays) return None;

        // who is in each program/level, and which of them teach it
        var cohortGroups = new Dictionary<(int? Program, int Level), List<int>>();
        foreach (var gid in p.Units.SelectMany(u => u.Groups.Select(g => g.GroupId)).Distinct())
        {
            if (p.Base.Groups.GetValueOrDefault(gid) is not { Level: { } level } facts) continue;
            var key = (facts.ProgramId, level);
            if (!cohortGroups.TryGetValue(key, out var list)) cohortGroups[key] = list = [];
            list.Add(gid);
        }

        var cohorts = new Dictionary<(int?, int), (TeachingDay, TeachingDay?)>();
        var groups = new Dictionary<int, GroupDaysInfo>();
        foreach (var (key, ids) in cohortGroups.OrderBy(kv => kv.Key.Level).ThenBy(kv => kv.Key.Program))
        {
            var staff = p.Units.Where(u => u.Groups.Any(g => ids.Contains(g.GroupId))).SelectMany(u => u.Staff.Select(s => s.StaffId)).ToList();
            double Blocked(TeachingDay day) => staff.Sum(id => Unavailable(p, id, day));

            // Saturday or Thursday: off goes to the day more of the level's teachers cannot come; a tie goes to the preferred day, else it alternates by level
            var weekend = cfg.CohortWeekends.LastOrDefault(w => w.Level == key.Level && (w.ProgramIds.Count == 0 || key.Program is { } pr && w.ProgramIds.Contains(pr)))?.Day;
            if (weekend is null)
            {
                var sat = Blocked(TeachingDay.Saturday);
                var thu = Blocked(TeachingDay.Thursday);
                weekend = sat > thu ? TeachingDay.Saturday
                    : thu > sat ? TeachingDay.Thursday
                    : cfg.PreferredWeekend is TeachingDay.Saturday or TeachingDay.Thursday ? cfg.PreferredWeekend.Value
                    : key.Level % 2 == 1 ? TeachingDay.Saturday : TeachingDay.Thursday;
            }

            TeachingDay? extra = null;
            if (cfg.ExtraHolidayLevels.Contains(key.Level))
            {
                extra = cfg.LevelOffDays.LastOrDefault(o => o.Level == key.Level && (o.ProgramIds.Count == 0 || key.Program is { } pr && o.ProgramIds.Contains(pr)))?.Day;
                extra ??= Midweek.Select(d => (Day: d, Score: Blocked(d))).OrderByDescending(x => x.Score).ThenBy(x => x.Day == TeachingDay.Tuesday ? 0 : 1).ThenBy(x => x.Day).First().Day;
                if (extra == weekend) extra = Midweek.Where(d => d != weekend).OrderBy(d => d == TeachingDay.Tuesday ? 0 : 1).First();
            }

            cohorts[(key.Program, key.Level)] = (weekend.Value, extra);
            foreach (var gid in ids)
            {
                var facts = p.Base.Groups[gid];
                var own = cfg.GroupWeekends.LastOrDefault(w => w.GroupId == gid)?.Day ?? weekend.Value;
                var off = new List<TeachingDay> { own };
                if (extra is { } e && e != own) off.Add(e);
                groups[gid] = new GroupDaysInfo(gid, facts.DisplayName, facts.ProgramId, facts.Level, own, extra, off.OrderBy(d => d).ToList(),
                    SchedulingRules.Days.Where(d => !off.Contains(d)).ToList());
            }
        }

        return new DayPolicy(groups, cohorts);
    }

    /// <summary>How much a person's availability keeps them from coming on a day: confirmed days count fully, provisional days half, and a request to be off counts double.</summary>
    private static double Unavailable(PlannerProblem p, int staffId, TeachingDay day)
    {
        var score = p.Config.StaffOffDays.Any(o => o.StaffId == staffId && o.Day == day) ? 2.0 : 0;
        if (p.Base.Staff.GetValueOrDefault(staffId) is { AvailableDays: { Count: > 0 } days } facts && !days.Contains(day))
        {
            score += facts.Availability == AvailabilityStatus.Confirmed ? 1.0 : facts.Availability == AvailabilityStatus.Provisional ? 0.5 : 0;
        }

        return score;
    }

    /// <summary>The days a unit may NOT use: its groups' holidays, a level's days off when it has no groups yet, and its teachers' requested days off.</summary>
    public bool[] Forbidden(PlannerProblem p, PlanUnit u)
    {
        var forbidden = new bool[PlanScorer.DayCount];
        foreach (var g in u.Groups)
        {
            if (Groups.TryGetValue(g.GroupId, out var info)) foreach (var d in info.OffDays) forbidden[(int)d] = true;
        }

        if (u.Groups.Count == 0)
        {
            foreach (var tag in u.Tags.Where(t => t.Level is not null))
            {
                foreach (var ((program, level), (weekend, extra)) in _cohorts)
                {
                    if (level != tag.Level || (tag.ProgramId is not null && program != tag.ProgramId)) continue;
                    forbidden[(int)weekend] = true;
                    if (extra is { } e) forbidden[(int)e] = true;
                }
            }
        }

        foreach (var s in u.Staff)
        {
            foreach (var off in p.Config.StaffOffDays.Where(o => o.StaffId == s.StaffId)) forbidden[(int)off.Day] = true;
        }

        return forbidden;
    }

    /// <summary>What the college rules say about one placement, in words for the issue list; null when it is fine.</summary>
    public string? Breach(PlannerProblem p, PlanUnit u, TeachingDay day)
    {
        foreach (var g in u.Groups)
        {
            if (Groups.TryGetValue(g.GroupId, out var info) && info.OffDays.Contains(day))
            {
                return info.ExtraOff == day
                    ? $"{info.Name} has {day} as its extra holiday, so it cannot have a lecture, section or lab then."
                    : $"{info.Name} has {day} as its weekly holiday, so it cannot have a lecture, section or lab then.";
            }
        }

        foreach (var s in u.Staff)
        {
            if (p.Config.StaffOffDays.Any(o => o.StaffId == s.StaffId && o.Day == day))
            {
                return $"{p.Base.Staff.GetValueOrDefault(s.StaffId)?.Name ?? "This teacher"} was asked to be off on {day}.";
            }
        }

        return null;
    }
}
