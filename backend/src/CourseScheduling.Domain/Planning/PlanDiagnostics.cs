using CourseScheduling.Domain.Scheduling;

namespace CourseScheduling.Domain.Planning;

/// <summary>
/// Looks at the chosen scope BEFORE anything is generated and reports what would stop a complete timetable, so an impossible request
/// is explained instead of silently relaxed. A Blocker means a complete valid timetable cannot be built as asked.
/// </summary>
public static class PlanDiagnostics
{
    private static readonly int Days = PlanScorer.DayCount;

    public static IReadOnlyList<PlanDiagnostic> Analyze(PlannerProblem p)
    {
        var found = new List<PlanDiagnostic>();
        var cfg = p.Config;
        var units = p.Units;
        var perDay = SchedulingRules.PeriodsPerDay;

        // ── missing information ─────────────────────────────────────────────
        var noStaff = units.Where(u => u.Staff.Count == 0).Select(u => u.Key).ToList();
        if (noStaff.Count > 0)
        {
            found.Add(new PlanDiagnostic(DiagnosticSeverity.Warning, "NoStaff",
                $"{noStaff.Count} session(s) have no teacher assigned (TBA). They are placed, but staff preferences and staff clashes cannot be checked for them.",
                noStaff, "Assign staff under Courses & teaching → Assign staff, then generate again."));
        }

        var noAudience = units.Where(u => u.Groups.Count == 0 && u.Cohorts.Count == 0).Select(u => u.Key).ToList();
        if (noAudience.Count > 0)
        {
            found.Add(new PlanDiagnostic(DiagnosticSeverity.Warning, "NoAudience",
                $"{noAudience.Count} session(s) have no groups and no course audience, so clashes with other sessions cannot be checked.",
                noAudience, "Set the course audience (Courses & teaching) so the planner knows who attends."));
        }

        // ── rooms ───────────────────────────────────────────────────────────
        var activeRooms = p.Base.Rooms.Values.Where(r => r.IsActive).ToList();
        foreach (var type in new[] { SessionType.Lab, SessionType.Lecture })
        {
            var needing = units.Where(u => !u.IsOnline && (u.Type == SessionType.Lab) == (type == SessionType.Lab)).ToList();
            if (needing.Count == 0) continue;
            var rooms = activeRooms.Where(r => !cfg.KeepLabsInLabRooms || (r.Type == RoomType.Lab) == (type == SessionType.Lab)).ToList();
            var label = type == SessionType.Lab ? "lab" : "lecture";
            if (rooms.Count == 0)
            {
                found.Add(new PlanDiagnostic(DiagnosticSeverity.Blocker, "NoRooms",
                    $"There is no active {label} room for {needing.Count} session(s).", needing.Select(u => u.Key).ToList(),
                    "Add or activate a room, or turn off \"keep labs in lab rooms\"."));
                continue;
            }

            var periods = needing.Sum(u => u.PeriodCount);
            var fixedPeriods = p.Base.Sessions.Where(s => s.RoomId is { } r && rooms.Any(x => x.RoomId == r)).Sum(s => s.Span.PeriodCount);
            var capacity = rooms.Count * Days * perDay;
            if (periods + fixedPeriods > capacity)
            {
                found.Add(new PlanDiagnostic(DiagnosticSeverity.Blocker, "RoomCapacity",
                    $"{periods + fixedPeriods} {label}-room periods are needed but only {capacity} exist ({rooms.Count} room(s) × {Days} days × {perDay} periods).",
                    needing.Select(u => u.Key).ToList(), "Add rooms, make some sessions online, or reduce the scope."));
            }
        }

        // ── staff load and the free-day rules ───────────────────────────────
        var movableStaff = PlanWorld.MovableStaff(p);
        foreach (var staffId in movableStaff)
        {
            var facts = p.Base.Staff.GetValueOrDefault(staffId);
            var name = facts?.Name ?? $"Staff #{staffId}";
            var role = p.StaffRoles.GetValueOrDefault(staffId, StaffRole.TeachingAssistant);
            var periods = units.Where(u => u.Staff.Any(s => s.StaffId == staffId)).Sum(u => u.PeriodCount)
                          + p.Base.Sessions.Where(s => s.StaffIds.Contains(staffId)).Sum(s => s.Span.PeriodCount);
            var usable = facts is { Availability: AvailabilityStatus.Confirmed, AvailableDays: { Count: > 0 } d } ? d.Count : Days;
            var keys = units.Where(u => u.Staff.Any(s => s.StaffId == staffId)).Select(u => u.Key).ToList();

            if (periods > usable * perDay)
            {
                found.Add(new PlanDiagnostic(DiagnosticSeverity.Blocker, "StaffOverloaded",
                    $"{name} has {periods} periods to teach but only {usable} available day(s) × {perDay} periods = {usable * perDay}.",
                    keys, "Assign some sessions to another teacher, or widen the availability."));
                continue;
            }

            var rule = role == StaffRole.Doctor ? cfg.DoctorFreeDays : cfg.TaFreeDays;
            if (!rule.Enabled) continue;
            var minFree = Math.Min(rule.Min, Days - 1);
            var neededDays = (int)Math.Ceiling(periods / (double)perDay);
            if (rule.Hard && Days - neededDays < minFree)
            {
                found.Add(new PlanDiagnostic(DiagnosticSeverity.Blocker, "FreeDayImpossible",
                    $"{name} cannot have {minFree} completely free day(s): {periods} periods need at least {neededDays} of the {Days} teaching days.",
                    keys, $"Make the {(role == StaffRole.Doctor ? "Doctor" : "TA")} free-day rule a preference instead of a requirement, or lower the number of free days."));
            }
            else if (Days - neededDays < Math.Max(minFree, Math.Min(rule.Preferred, Days - 1)))
            {
                found.Add(new PlanDiagnostic(DiagnosticSeverity.Info, "FreeDayTight",
                    $"{name}: {periods} periods need at least {neededDays} day(s), so at most {Days - neededDays} free day(s) are possible.", keys, null));
            }
        }

        // ── group load ──────────────────────────────────────────────────────
        foreach (var groupId in PlanWorld.MovableGroups(p))
        {
            var periods = units.Where(u => u.Groups.Any(g => g.GroupId == groupId)).Sum(u => u.PeriodCount)
                          + p.Base.Sessions.Where(s => s.Groups.Any(g => g.GroupId == groupId)).Sum(s => s.Span.PeriodCount);
            var workingDays = p.Policy.Groups.TryGetValue(groupId, out var days) ? days.WorkingDays.Count : Days;
            if (periods > workingDays * perDay)
            {
                var name = p.Base.Groups.GetValueOrDefault(groupId)?.DisplayName ?? $"Group #{groupId}";
                found.Add(new PlanDiagnostic(DiagnosticSeverity.Blocker, "GroupOverloaded",
                    $"{name} has {periods} periods but its {workingDays} working days have only {workingDays * perDay}.",
                    units.Where(u => u.Groups.Any(g => g.GroupId == groupId)).Select(u => u.Key).ToList(),
                    "Reduce the sessions for this group or remove some from the scope."));
            }
        }

        // ── level free days ─────────────────────────────────────────────────
        foreach (var rule in cfg.LevelFreeDays.Where(r => r.Enabled))
        {
            var allowed = (rule.Days.Count == 0 ? SchedulingRules.Days : rule.Days).Select(d => (int)d).Distinct().ToList();
            var tagged = units.Where(u => u.Tags.Any(t => PlanScorer.TagMatches(rule, t))).ToList();
            if (tagged.Count == 0)
            {
                found.Add(new PlanDiagnostic(DiagnosticSeverity.Warning, "LevelRuleEmpty",
                    $"Level {rule.Level}: no session in the selected scope belongs to this level, so its free-day rule has nothing to work on.", [], "Select Level " + rule.Level + " in the scope or remove the rule."));
                continue;
            }

            if (allowed.Count < rule.Count)
            {
                found.Add(new PlanDiagnostic(DiagnosticSeverity.Blocker, "LevelFreeDayImpossible",
                    $"Level {rule.Level} must keep {rule.Count} free day(s) but only {allowed.Count} day(s) are allowed to be the free one.", [], "Allow more days or lower the count."));
                continue;
            }

            // sessions that stay where they are already occupy some of the allowed days
            var occupied = p.Base.Sessions
                .Where(s => p.BaseTags.TryGetValue(s.SessionId, out var t) && t.Any(x => PlanScorer.TagMatches(rule, x)))
                .Select(s => (int)s.Span.Day).Where(allowed.Contains).ToHashSet();
            if (allowed.Count - occupied.Count < rule.Count)
            {
                found.Add(new PlanDiagnostic(rule.Hard ? DiagnosticSeverity.Blocker : DiagnosticSeverity.Warning, "LevelFreeDayBroken",
                    $"Level {rule.Level}: sessions that are not part of this plan already use {occupied.Count} of the {allowed.Count} allowed days, so {rule.Count} free day(s) is not possible.",
                    [], "Include those sessions in the scope so they can move, or allow more days."));
            }

            var daysLeft = Days - rule.Count;
            foreach (var group in tagged.SelectMany(u => u.Groups.Select(g => g.GroupId)).Distinct())
            {
                var periods = units.Where(u => u.Groups.Any(g => g.GroupId == group)).Sum(u => u.PeriodCount);
                if (periods > daysLeft * perDay && rule.Hard)
                {
                    var name = p.Base.Groups.GetValueOrDefault(group)?.DisplayName ?? $"Group #{group}";
                    found.Add(new PlanDiagnostic(DiagnosticSeverity.Blocker, "LevelFreeDayImpossible",
                        $"{name} has {periods} periods, which do not fit in {daysLeft} days if Level {rule.Level} keeps {rule.Count} day(s) free.", [],
                        "Make the level free day a preference or lower the number of free days."));
                }
            }
        }

        // ── sessions with no possible time at all (against the rest of the term as it is) ──
        var world = PlanWorld.ScheduleOf(p, new List<ScheduledSession>(p.Base.Sessions));
        for (var i = 0; i < units.Count; i++)
        {
            var u = units[i];
            var why = new Dictionary<string, int>();
            var slots = 0;
            var feasible = false;
            var forbidden = p.Policy.Forbidden(p, u);
            for (var day = 0; day < Days && !feasible; day++)
            {
                if (forbidden[day])
                {
                    why["DayOff"] = why.GetValueOrDefault("DayOff") + 1;
                    continue;
                }

                for (var start = 1; start + u.PeriodCount - 1 <= perDay && !feasible; start++)
                {
                    slots++;
                    var span = new PeriodSpan((TeachingDay)day, start, u.PeriodCount);
                    var ev = ConflictEngine.Evaluate(PlanWorld.ToCandidate(u, u.EngineId(i), span, null, false), world, EvaluationMode.SlotPreview);
                    var conflicts = ev.Issues.Where(x => x.Severity == IssueSeverity.Conflict).ToList();
                    if (conflicts.Count == 0 && (u.IsOnline || ev.AvailableRooms.Any(r => PlanWorld.RoomFits(u, r, cfg.KeepLabsInLabRooms))))
                    {
                        feasible = true;
                        break;
                    }

                    foreach (var c in conflicts) why[c.Code] = why.GetValueOrDefault(c.Code) + 1;
                    if (conflicts.Count == 0) why["NoRoomOfType"] = why.GetValueOrDefault("NoRoomOfType") + 1;
                }
            }

            if (!feasible)
            {
                var top = string.Join("; ", why.OrderByDescending(kv => kv.Value).Take(3).Select(kv => $"{PlanExplainer.ReasonText(kv.Key)} ({kv.Value}/{slots})"));
                found.Add(new PlanDiagnostic(DiagnosticSeverity.Blocker, "NoPossibleTime",
                    $"{u.Title} has no possible time even before anything else is moved: {top}.", [u.Key],
                    "Check the teacher's confirmed availability, the course audience, or the sessions that stay in place."));
            }
        }

        return found
            .OrderBy(d => d.Severity)
            .ThenBy(d => d.Code, StringComparer.Ordinal)
            .ToList();
    }
}
