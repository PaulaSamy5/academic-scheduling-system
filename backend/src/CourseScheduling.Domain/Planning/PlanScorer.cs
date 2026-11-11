using CourseScheduling.Domain.Scheduling;

namespace CourseScheduling.Domain.Planning;

/// <summary>One meeting as the scorer sees it, wherever it comes from (a placed unit or a session that stays in place).</summary>
internal readonly record struct ScoredItem(
    string Key, int Day, int Start, int Count, int[] GroupIds, int[] StaffIds, LevelTag[] Tags, int? RoomId, bool IsMovable, int Type = -1, int Offering = -1);

/// <summary>
/// Turns a timetable into one number (lower is better) plus the facts behind it. It only measures PREFERENCES and the college's "attend
/// every working day" target; whether a timetable is valid is the conflict engine's job and the day policy's. Every term is a plain sum, so
/// the same timetable always gets the same score.
/// </summary>
internal static class PlanScorer
{
    public static readonly int DayCount = SchedulingRules.Days.Count;

    public static double[] ProfileMultipliers(string profile) => profile switch
    {
        // free-days, level free day, gaps/long days/room changes, balance
        "gaps" => [0.5, 0.7, 4.0, 1.0],
        "freedays" => [3.0, 3.0, 0.5, 0.7],
        _ => [1.0, 1.0, 1.0, 1.0],
    };

    public static PlanMetrics Score(
        PlannerProblem problem, IReadOnlyList<ScoredItem> items, IReadOnlyCollection<int> movableStaff, IReadOnlyCollection<int> movableGroups,
        int unscheduled, int provisionalWarnings, int movedFromCurrent, string profile)
    {
        var cfg = problem.Config;
        var mult = ProfileMultipliers(profile);
        var components = new List<ScoreComponent>();
        double total = 0;

        void Add(string name, double penalty, string detail)
        {
            total += penalty;
            components.Add(new ScoreComponent(name, Math.Round(penalty, 2), detail));
        }

        // ── staff free days (one count per person over EVERY session of theirs in the term) ──
        var staffDays = new Dictionary<int, HashSet<int>>();
        var staffPeriods = new Dictionary<int, int>();
        foreach (var item in items)
        {
            foreach (var staffId in item.StaffIds)
            {
                if (!staffDays.TryGetValue(staffId, out var set))
                {
                    staffDays[staffId] = set = [];
                }

                set.Add(item.Day);
                staffPeriods[staffId] = staffPeriods.GetValueOrDefault(staffId) + item.Count;
            }
        }

        var staffRows = new List<StaffDays>();
        double doctorPenalty = 0, taPenalty = 0;
        foreach (var staffId in movableStaff.OrderBy(id => problem.Base.Staff.GetValueOrDefault(id)?.Name))
        {
            var used = staffDays.GetValueOrDefault(staffId) ?? [];
            var role = problem.StaffRoles.GetValueOrDefault(staffId, StaffRole.TeachingAssistant);
            var rule = role == StaffRole.Doctor ? cfg.DoctorFreeDays : cfg.TaFreeDays;
            var free = DayCount - used.Count;
            if (rule.Enabled)
            {
                var min = Math.Min(rule.Min, DayCount - 1);
                var preferred = Math.Max(min, Math.Min(rule.Preferred, DayCount - 1));
                var penalty = rule.Weight * mult[0] * (10.0 * Math.Max(0, min - free) + 3.0 * Math.Max(0, preferred - free));
                if (role == StaffRole.Doctor) doctorPenalty += penalty; else taPenalty += penalty;
            }

            staffRows.Add(new StaffDays(
                staffId, problem.Base.Staff.GetValueOrDefault(staffId)?.Name ?? $"Staff #{staffId}", role,
                Days(used), Days(Enumerable.Range(0, DayCount).Where(d => !used.Contains(d))), staffPeriods.GetValueOrDefault(staffId)));
        }

        if (cfg.DoctorFreeDays.Enabled) Add("Doctor free days", doctorPenalty, $"At least {cfg.DoctorFreeDays.Min}, prefer {cfg.DoctorFreeDays.Preferred}");
        if (cfg.TaFreeDays.Enabled) Add("TA free days", taPenalty, $"At least {cfg.TaFreeDays.Min}, prefer {cfg.TaFreeDays.Preferred}");

        // ── requests about people ──
        double requested = 0;
        foreach (var r in cfg.RoleDayOffs)
        {
            var busy = items.Where(i => i.IsMovable && i.Day == (int)r.Day).SelectMany(i => i.StaffIds).Distinct()
                .Count(id => problem.StaffRoles.GetValueOrDefault(id, StaffRole.TeachingAssistant) == r.Role);
            requested += r.Weight * busy;
        }

        foreach (var m in cfg.StaffMaxDays)
        {
            requested += m.Weight * Math.Max(0, (staffDays.GetValueOrDefault(m.StaffId)?.Count ?? 0) - m.Max);
        }

        if (cfg.RoleDayOffs.Count + cfg.StaffMaxDays.Count > 0) Add("Requested days for teachers", requested, "from the chat");

        if (cfg.AlignTasByCourse)
        {
            double extraDays = 0;
            foreach (var course in items.Where(i => i.IsMovable && i.Offering >= 0 && i.StaffIds.Length > 0).GroupBy(i => i.Offering))
            {
                var perStaff = course.SelectMany(i => i.StaffIds.Select(s => (Staff: s, i.Day))).GroupBy(x => x.Staff).Select(g => g.Select(x => x.Day).Distinct().Count()).ToList();
                if (perStaff.Count < 2) continue;
                extraDays += course.Select(i => i.Day).Distinct().Count() - perStaff.Max();
            }

            Add("TAs of a course on the same days", 4.0 * extraDays, $"{extraDays:0} extra day(s)");
        }

        // ── level free days (kept for the API; the chat no longer sets them) ──
        var levels = new List<LevelFreeResult>();
        double levelPenalty = 0;
        foreach (var rule in cfg.LevelFreeDays.Where(r => r.Enabled))
        {
            var allowed = (rule.Days.Count == 0 ? SchedulingRules.Days : rule.Days).Select(d => (int)d).Distinct().ToList();
            var busy = items.Where(i => i.Tags.Any(t => TagMatches(rule, t))).Select(i => i.Day).ToHashSet();
            var freeAllowed = allowed.Where(d => !busy.Contains(d)).ToList();
            var met = freeAllowed.Count >= rule.Count;
            levelPenalty += rule.Weight * mult[1] * 10.0 * Math.Max(0, rule.Count - freeAllowed.Count);
            levels.Add(new LevelFreeResult(rule.Level, $"Level {rule.Level}", Days(allowed), Days(freeAllowed), rule.Count, met, rule.Hard));
        }

        if (levels.Count > 0) Add("Level free day", levelPenalty, string.Join("; ", cfg.LevelFreeDays.Where(r => r.Enabled).Select(r => $"Level {r.Level}: {r.Count} free day(s)")));

        // ── per group and day: gaps, long days, sessions per day, back-to-back runs, late sessions, room changes, balance ──
        var gaps = 0;
        var longExcess = 0;
        var sessionExcess = 0;
        var runExcess = 0;
        var roomChanges = 0;
        var lateExcess = 0;
        double imbalance = 0;
        double focusExtra = 0;
        double daysShort = 0;
        double spread = 0;
        var groupItems = new Dictionary<int, List<ScoredItem>>();
        foreach (var item in items)
        {
            foreach (var g in item.GroupIds)
            {
                if (!movableGroups.Contains(g)) continue;
                if (!groupItems.TryGetValue(g, out var list)) groupItems[g] = list = [];
                list.Add(item);
            }
        }

        var policy = problem.Policy;
        foreach (var (groupId, list) in groupItems)
        {
            var gGaps = 0;
            var gLong = 0;
            var gRun = 0;
            double gImbalance = 0;
            var dayLoads = new List<int>();
            foreach (var day in list.GroupBy(i => i.Day))
            {
                var ordered = day.OrderBy(i => i.Start).ToList();
                var occupied = new HashSet<int>();
                foreach (var i in ordered)
                {
                    for (var p = i.Start; p < i.Start + i.Count; p++) occupied.Add(p);
                }

                var first = occupied.Min();
                var last = occupied.Max();
                gGaps += (last - first + 1) - occupied.Count;
                var span = last - first + 1;
                if (cfg.LongDays.Enabled && cfg.LongDays.Target is { } maxSpan) gLong += Math.Max(0, span - maxSpan);
                if (cfg.SessionsPerDay.Enabled && cfg.SessionsPerDay.Target is { } maxSessions) sessionExcess += Math.Max(0, ordered.Count - maxSessions);
                if (cfg.LateSessions.Enabled && cfg.LateSessions.Target is { } lastWanted) lateExcess += Math.Max(0, last - lastWanted);

                // longest stretch of periods with no empty period between them
                var run = 0;
                var longest = 0;
                for (var p = first; p <= last; p++)
                {
                    run = occupied.Contains(p) ? run + 1 : 0;
                    longest = Math.Max(longest, run);
                }

                if (cfg.ConsecutiveRun.Enabled && cfg.ConsecutiveRun.Target is { } maxRun) gRun += Math.Max(0, longest - maxRun);

                for (var k = 1; k < ordered.Count; k++)
                {
                    var a = ordered[k - 1];
                    var b = ordered[k];
                    if (a.RoomId.HasValue && b.RoomId.HasValue && a.RoomId != b.RoomId && b.Start - (a.Start + a.Count) <= 1) roomChanges++;
                }

                dayLoads.Add(occupied.Count);
            }

            if (dayLoads.Count > 1)
            {
                var mean = dayLoads.Average();
                gImbalance = dayLoads.Sum(l => Math.Abs(l - mean)) / 2.0;
            }

            gaps += gGaps; longExcess += gLong; runExcess += gRun; imbalance += gImbalance;
            if (cfg.FocusGroups.Contains(groupId))
            {
                focusExtra += 3.0 * (cfg.Gaps.Weight * mult[2] * gGaps + cfg.LongDays.Weight * mult[2] * 2.0 * gLong + cfg.ConsecutiveRun.Weight * mult[2] * gRun + cfg.DailyLoad.Weight * mult[3] * gImbalance);
            }

            // "attend every working day": a group with enough sessions uses all of its working days (never more: the others are holidays)
            if (cfg.GroupDays.Enabled && policy.Groups.TryGetValue(groupId, out var info))
            {
                var attended = list.Select(i => i.Day).Distinct().Count();
                var target = Math.Min(info.WorkingDays.Count, list.Count);
                daysShort += Math.Max(0, target - attended);
            }

            // "keep the labs of a level on different days": two such sessions of one group on one day cost
            foreach (var rule in cfg.SpreadSessions)
            {
                var same = list.Where(i => i.IsMovable && i.Type == (int)rule.Type && i.Tags.Any(t => (t.Level is null || t.Level == rule.Level) && (rule.ProgramIds.Count == 0 || t.ProgramId is null || rule.ProgramIds.Contains(t.ProgramId.Value))))
                    .GroupBy(i => i.Day);
                spread += rule.Weight * same.Sum(g => Math.Max(0, g.Count() - 1));
            }
        }

        if (cfg.GroupDays.Enabled) Add("Working days of each group", cfg.GroupDays.Weight * 10.0 * daysShort, $"{daysShort:0} working day(s) without a session");
        if (cfg.Gaps.Enabled) Add("Gaps between sessions", cfg.Gaps.Weight * mult[2] * gaps, $"{gaps} empty period(s) inside group days");
        if (cfg.LongDays.Enabled) Add("Long days", cfg.LongDays.Weight * mult[2] * 2.0 * longExcess, $"{longExcess} period(s) beyond {cfg.LongDays.Target}");
        if (cfg.SessionsPerDay.Enabled) Add("Sessions per day", cfg.SessionsPerDay.Weight * mult[3] * 2.0 * sessionExcess, $"{sessionExcess} session(s) beyond {cfg.SessionsPerDay.Target} in a day");
        if (cfg.ConsecutiveRun.Enabled) Add("Back-to-back periods", cfg.ConsecutiveRun.Weight * mult[2] * runExcess, $"{runExcess} period(s) beyond {cfg.ConsecutiveRun.Target} in a row");
        if (cfg.DailyLoad.Enabled) Add("Daily load balance", cfg.DailyLoad.Weight * mult[3] * imbalance, $"imbalance {imbalance:0.#}");
        if (cfg.RoomChanges.Enabled) Add("Room changes", cfg.RoomChanges.Weight * mult[2] * roomChanges, $"{roomChanges} change(s) between back-to-back sessions");
        if (cfg.LateSessions.Enabled) Add("Late sessions", cfg.LateSessions.Weight * 2.0 * lateExcess, $"{lateExcess} period(s) after period {cfg.LateSessions.Target}");
        if (cfg.SpreadSessions.Count > 0) Add("Sessions of a level on different days", spread, "from the chat");
        if (focusExtra > 0) Add("Groups asked to be improved", focusExtra, "extra weight on their gaps, long days and balance");
        if (cfg.ProvisionalDays.Enabled && provisionalWarnings > 0) Add("Provisional days", cfg.ProvisionalDays.Weight * provisionalWarnings, $"{provisionalWarnings} session(s) outside provisional days");
        if (cfg.KeepCurrentSlots.Enabled && movedFromCurrent > 0) Add("Moved from current slot", cfg.KeepCurrentSlots.Weight * movedFromCurrent, $"{movedFromCurrent} session(s) moved");

        // a unit left unplaced is far worse than any preference
        if (unscheduled > 0) Add("Unscheduled sessions", 1000.0 * unscheduled, $"{unscheduled} session(s) could not be placed");

        var doctors = staffRows.Where(s => s.Role == StaffRole.Doctor).ToList();
        var tas = staffRows.Where(s => s.Role == StaffRole.TeachingAssistant).ToList();
        int AtLeast(List<StaffDays> rows, int n) => rows.Count(r => r.FreeDays.Count >= n);
        double Avg(List<StaffDays> rows) => rows.Count == 0 ? 0 : Math.Round(rows.Average(r => r.FreeDays.Count), 2);

        return new PlanMetrics(
            items.Count(i => i.IsMovable), unscheduled, Math.Round(total, 2), components, staffRows,
            doctors.Count, AtLeast(doctors, cfg.DoctorFreeDays.Min), AtLeast(doctors, cfg.DoctorFreeDays.Preferred), Avg(doctors),
            tas.Count, AtLeast(tas, cfg.TaFreeDays.Min), AtLeast(tas, cfg.TaFreeDays.Preferred), Avg(tas),
            levels, gaps, Math.Round(imbalance, 2), longExcess, roomChanges, provisionalWarnings);
    }

    public static bool TagMatches(LevelFreeDayRule rule, LevelTag tag) =>
        (tag.Level is null || tag.Level == rule.Level) &&
        (rule.ProgramIds.Count == 0 || tag.ProgramId is null || rule.ProgramIds.Contains(tag.ProgramId.Value));

    private static List<TeachingDay> Days(IEnumerable<int> days) => days.OrderBy(d => d).Select(d => (TeachingDay)d).ToList();
}
