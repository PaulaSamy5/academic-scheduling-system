using CourseScheduling.Domain.Scheduling;

namespace CourseScheduling.Domain.Planning;

/// <summary>Writes the plain-language side of a plan: why it looks the way it does and what could not be achieved. No claim is made that is not backed by the numbers.</summary>
internal static class PlanExplainer
{
    public static string ReasonText(string code) => code switch
    {
        IssueCodes.StaffOverlap => "the teacher is already teaching",
        IssueCodes.GroupOverlap => "the group already has a session",
        IssueCodes.CohortOverlap => "the same level already has a session",
        IssueCodes.RoomOverlap => "the room is taken",
        IssueCodes.NoRoomAvailable => "every room is occupied",
        "NoRoomOfType" => "no free room of the right type (labs only in lab rooms)",
        IssueCodes.StaffUnavailableDay => "the teacher is not available that day (confirmed availability)",
        IssueCodes.StaffInactive => "the teacher is inactive",
        IssueCodes.StaffRoleNotAllowed => "the teacher's role cannot teach this type of session",
        IssueCodes.SessionTooLong => "the session is longer than the term allows",
        IssueCodes.WrongDuration => "the session length does not match its type",
        IssueCodes.PeriodOutOfDay => "it does not fit in the day",
        "FreeDayRule" => "it would use a day that a hard free-day rule keeps free",
        "DayOff" => "it would fall on a day off (the group's holiday, or a day a teacher asked to be off)",
        _ => code,
    };

    private static string DayList(IEnumerable<TeachingDay> days)
    {
        var list = days.ToList();
        return list.Count == 0 ? "no day" : string.Join(", ", list);
    }

    public static IReadOnlyList<string> HardRuleBreaks(PlannerProblem p, PlanMetrics m)
    {
        var broken = new List<string>();
        foreach (var s in m.Staff)
        {
            var rule = s.Role == StaffRole.Doctor ? p.Config.DoctorFreeDays : p.Config.TaFreeDays;
            if (rule.Enabled && rule.Hard && s.FreeDays.Count < Math.Min(rule.Min, PlanScorer.DayCount - 1))
            {
                broken.Add($"{s.Name} must have {rule.Min} completely free day(s) but has {s.FreeDays.Count}.");
            }
        }

        broken.AddRange(m.Levels.Where(l => l.Hard && !l.Met)
            .Select(l => $"{l.Label} must have {l.Required} completely free day(s) among {DayList(l.AllowedDays)} but has {l.FreeDays.Count}."));
        return broken;
    }

    public static PlanCandidate Build(PlannerProblem p, string id, string name, string profile, int seed, SearchRun run)
    {
        var m = run.Metrics;
        var cfg = p.Config;
        var explanations = new List<string>
        {
            profile switch
            {
                "gaps" => "Profile: fewest gaps. Empty periods inside a group's day, long days and room changes count 4 times more than in the balanced plan; free days count half.",
                "freedays" => "Profile: free days first. Staff and level free days count 3 times more than in the balanced plan; gaps count half.",
                _ => "Profile: balanced. Every preference counts with the weight you set.",
            },
        };
        var unmet = new List<string>();

        foreach (var s in m.Staff.Where(s => s.Periods > 0))
        {
            var rule = s.Role == StaffRole.Doctor ? cfg.DoctorFreeDays : cfg.TaFreeDays;
            var who = s.Role == StaffRole.Doctor && !s.Name.StartsWith("Dr", StringComparison.OrdinalIgnoreCase) ? "Dr. " + s.Name : s.Name;
            var sessions = s.UsedDays.Count;
            if (!rule.Enabled)
            {
                continue;
            }

            if (s.FreeDays.Count >= rule.Preferred)
            {
                explanations.Add($"{who} teaches on {DayList(s.UsedDays)} only, so {DayList(s.FreeDays)} {(s.FreeDays.Count == 1 ? "is" : "are")} completely free.");
                continue;
            }

            var neededDays = (int)Math.Ceiling(s.Periods / (double)SchedulingRules.PeriodsPerDay);
            var byLoad = PlanScorer.DayCount - neededDays;
            var reason = byLoad < rule.Preferred
                ? $"{s.Periods} periods need at least {neededDays} day(s) of the {PlanScorer.DayCount} teaching days."
                : "the groups, rooms and other staff left no way to fit all their sessions into fewer days in this run.";
            var achieved = s.FreeDays.Count >= rule.Min;
            var line = $"{who}: {s.FreeDays.Count} free day(s) achieved ({DayList(s.FreeDays)}); {(achieved ? $"{rule.Preferred} preferred" : $"at least {rule.Min} wanted")}. {char.ToUpper(reason[0])}{reason[1..]}";
            unmet.Add(line);
            if (achieved) explanations.Add($"{who} teaches on {DayList(s.UsedDays)}. Two free days could not be achieved: {reason} One free day was achieved.".Replace("Two", rule.Preferred.ToString()));
        }

        foreach (var l in m.Levels)
        {
            if (l.Met)
            {
                explanations.Add($"{l.Label} has {DayList(l.FreeDays)} free across all selected groups.");
            }
            else
            {
                unmet.Add($"{l.Label}: needs {l.Required} free day(s) among {DayList(l.AllowedDays)} across all its groups, but only {l.FreeDays.Count} could be kept free in this plan.");
            }
        }

        if (m.Unscheduled > 0)
        {
            unmet.Add($"{m.Unscheduled} session(s) could not be placed without breaking a hard rule; see the list of unscheduled sessions.");
        }

        if (m.TotalGaps > 0) explanations.Add($"{m.TotalGaps} empty period(s) remain inside group days.");

        var placements = run.Placed.Values.OrderBy(x => x.Key, StringComparer.Ordinal).ToList();
        var unscheduled = p.Units.Where(u => !run.Placed.ContainsKey(u.Key))
            .Select(u => new UnscheduledUnit(u.Key, u.Title, run.Reasons.GetValueOrDefault(u.Key) ?? ["No possible time was found."]))
            .ToList();
        return new PlanCandidate(id, name, profile, seed, placements, unscheduled, m, explanations, unmet, p.Policy.Groups.Values.OrderBy(g => g.Level).ThenBy(g => g.Name, StringComparer.Ordinal).ToList());
    }
}
