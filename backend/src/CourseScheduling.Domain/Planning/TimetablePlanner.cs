using System.Diagnostics;
using CourseScheduling.Domain.Scheduling;

namespace CourseScheduling.Domain.Planning;

/// <summary>
/// The scheduling agent's engine. It is a constraint-aware local search, not a second rule system: every placement it makes is accepted
/// only if the existing <see cref="ConflictEngine"/> allows it, so no overlap, eligibility, availability or duration rule can be
/// broken. On top of that it optimises the administrator's preferences (see <see cref="PlannerConfig"/>) by building a timetable
/// greedily, then improving it with seeded, randomised moves. The same input and seed always give the same result.
/// </summary>
public static class TimetablePlanner
{
    public static PlannerResult Generate(PlannerProblem problem, bool allowPartial = false, CancellationToken ct = default)
    {
        var clock = Stopwatch.StartNew();
        var diagnostics = PlanDiagnostics.Analyze(problem);
        var blocked = diagnostics.Any(d => d.Severity == DiagnosticSeverity.Blocker);
        if (blocked && !allowPartial)
        {
            return new PlannerResult([], diagnostics, true, problem.Units.Count, (int)clock.ElapsedMilliseconds);
        }

        var cfg = problem.Config;
        var count = Math.Clamp(cfg.CandidateCount, 1, 3);
        var perCandidateMs = Math.Max(500, cfg.TimeLimitMs / count);
        var hasLevelRule = cfg.LevelFreeDays.Any(r => r.Enabled);
        (string Profile, string Name)[] profiles =
        [
            ("balanced", "Balanced as configured"),
            ("gaps", "Fewest gaps"),
            ("freedays", hasLevelRule ? "Free days first (staff and level)" : "Staff free days first"),
        ];

        var candidates = new List<PlanCandidate>();
        var seen = new HashSet<string>();
        for (var i = 0; i < count; i++)
        {
            ct.ThrowIfCancellationRequested();
            for (var attempt = 0; attempt < 2; attempt++)
            {
                var seed = cfg.Seed + i * 7919 + attempt * 104729;
                var run = new Search(problem, profiles[i].Profile, seed, perCandidateMs, ct).Run();
                var signature = string.Join('|', run.Placed.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => $"{kv.Key}@{kv.Value.Day}{kv.Value.StartPeriod}"));
                if (!seen.Add(signature))
                {
                    continue;
                }

                candidates.Add(PlanExplainer.Build(problem, $"c{candidates.Count + 1}", profiles[i].Name, profiles[i].Profile, seed, run));
                break;
            }
        }

        return new PlannerResult(candidates, diagnostics, blocked, problem.Units.Count, (int)clock.ElapsedMilliseconds);
    }

    /// <summary>
    /// Scores any arrangement (for example after the administrator edited a draft) without searching: every unit is checked by the
    /// conflict engine against everything else in the term, and the preference numbers are recomputed.
    /// </summary>
    public static PlanValidation Validate(PlannerProblem problem, IReadOnlyList<Placement> placements)
    {
        var byKey = placements.GroupBy(p => p.Key).ToDictionary(g => g.Key, g => g.Last());
        var live = new List<ScheduledSession>(problem.Base.Sessions);
        var ids = new Dictionary<string, int>();
        for (var i = 0; i < problem.Units.Count; i++)
        {
            var u = problem.Units[i];
            if (!byKey.TryGetValue(u.Key, out var pl)) continue;
            var id = u.EngineId(i);
            ids[u.Key] = id;
            live.Add(PlanWorld.ToScheduled(u, id, pl));
        }

        var schedule = PlanWorld.ScheduleOf(problem, live);
        var results = new List<UnitValidation>();
        var provisional = 0;
        for (var i = 0; i < problem.Units.Count; i++)
        {
            var u = problem.Units[i];
            if (!byKey.TryGetValue(u.Key, out var pl)) continue;
            var span = new PeriodSpan(pl.Day, pl.StartPeriod, u.PeriodCount);
            var candidate = PlanWorld.ToCandidate(u, ids[u.Key], span, pl.RoomId, PlanWorld.IsAtCurrent(u, pl));
            var issues = ConflictEngine.Evaluate(candidate, schedule, EvaluationMode.Final).Issues.Where(x => x.Severity != IssueSeverity.Info).ToList();

            if (!u.IsOnline && pl.RoomId is { } roomId && schedule.Rooms.TryGetValue(roomId, out var room)
                && !PlanWorld.RoomFits(u, room, problem.Config.KeepLabsInLabRooms))
            {
                issues.Add(new SchedulingIssue(IssueSeverity.Warning, "RoomTypeMismatch", "R-ROOM-04",
                    $"{(u.Type == SessionType.Lab ? "A lab" : "A lecture or tutorial")} is in {room.Code}, a {(room.Type == RoomType.Lab ? "lab" : "lecture")} room. The planner keeps labs in lab rooms.", []));
            }

            if (problem.Policy.Breach(problem, u, pl.Day) is { } breach)
            {
                issues.Add(new SchedulingIssue(IssueSeverity.Conflict, "DayOff", "R-PLN-13", breach, []));
            }

            provisional += issues.Count(x => x.Code == IssueCodes.StaffOutsideProvisionalDays);
            results.Add(new UnitValidation(u.Key, issues));
        }

        var moved = problem.Units.Count(u => u.Current is not null && byKey.TryGetValue(u.Key, out var p) && !PlanWorld.IsAtCurrent(u, p));
        var metrics = PlanScorer.Score(problem, PlanWorld.ItemsOf(problem, byKey), PlanWorld.MovableStaff(problem), PlanWorld.MovableGroups(problem),
            problem.Units.Count - byKey.Count(kv => problem.Units.Any(u => u.Key == kv.Key)), provisional, moved, "balanced");

        var planIssues = PlanExplainer.HardRuleBreaks(problem, metrics);
        var conflicts = results.Sum(r => r.Issues.Count(i => i.Severity == IssueSeverity.Conflict)) + planIssues.Count;
        var warnings = results.Sum(r => r.Issues.Count(i => i.Severity == IssueSeverity.Warning));
        var missing = problem.Units.Where(u => !byKey.ContainsKey(u.Key)).Select(u => u.Key).ToList();
        return new PlanValidation(conflicts == 0, results, planIssues, metrics, missing, conflicts, warnings);
    }
}

public sealed record UnitValidation(string Key, IReadOnlyList<SchedulingIssue> Issues);

public sealed record PlanValidation(
    bool IsValid, IReadOnlyList<UnitValidation> Units, IReadOnlyList<string> PlanIssues, PlanMetrics Metrics, IReadOnlyList<string> MissingKeys, int Conflicts, int Warnings);

internal sealed record SearchRun(
    Dictionary<string, Placement> Placed, Dictionary<string, int> Provisional, Dictionary<string, List<string>> Reasons, PlanMetrics Metrics, int Iterations);

/// <summary>One seeded run: greedy construction, then local search. Not thread-safe; one instance per run.</summary>
internal sealed class Search
{
    private readonly PlannerProblem _p;
    private readonly PlannerConfig _cfg;
    private readonly string _profile;
    private readonly Random _rng;
    private readonly CancellationToken _ct;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly int _budgetMs;

    private readonly List<ScheduledSession> _live;
    private readonly TermSchedule _schedule;
    private readonly PlanUnit[] _units;
    private readonly Dictionary<string, int> _ids = [];
    private readonly Dictionary<string, Placement> _placed = [];
    private readonly Dictionary<string, ScheduledSession> _liveOf = [];
    private readonly Dictionary<string, int> _prov = [];
    private readonly Dictionary<string, List<string>> _reasons = [];
    private readonly Dictionary<int, int[]> _staffDays = [];
    private readonly int[][] _levelDays;
    private readonly List<LevelFreeDayRule> _levelRules;
    private readonly HashSet<int> _movableStaff;
    private readonly HashSet<int> _movableGroups;
    private readonly HashSet<string> _pinned;
    private readonly List<ScoredItem> _baseItems;
    private readonly Dictionary<string, bool[]> _forbidden = [];
    private static readonly int Days = PlanScorer.DayCount;

    public Search(PlannerProblem p, string profile, int seed, int budgetMs, CancellationToken ct)
    {
        _p = p;
        _cfg = p.Config;
        _profile = profile;
        _rng = new Random(seed);
        _ct = ct;
        _budgetMs = budgetMs;
        _units = p.Units.ToArray();
        for (var i = 0; i < _units.Length; i++) _ids[_units[i].Key] = _units[i].EngineId(i);
        _live = new List<ScheduledSession>(p.Base.Sessions);
        _schedule = PlanWorld.ScheduleOf(p, _live);
        _levelRules = _cfg.LevelFreeDays.Where(r => r.Enabled).ToList();
        _levelDays = _levelRules.Select(_ => new int[Days]).ToArray();
        _movableStaff = PlanWorld.MovableStaff(p);
        _movableGroups = PlanWorld.MovableGroups(p);
        _pinned = p.Pinned.Select(x => x.Key).ToHashSet();
        _baseItems = PlanWorld.BaseItems(p);
        foreach (var u in p.Units) _forbidden[u.Key] = p.Policy.Forbidden(p, u);

        foreach (var s in p.Base.Sessions)
        {
            var tags = p.BaseTags.TryGetValue(s.SessionId, out var t) ? t : [];
            CountStaff(s.StaffIds, (int)s.Span.Day, +1);
            CountLevels(tags, (int)s.Span.Day, +1);
        }
    }

    public SearchRun Run()
    {
        Construct();
        var iterations = Improve();
        return Snapshot(iterations);
    }

    // ── counters used by the hard free-day rules ─────────────────────────────

    private void CountStaff(IEnumerable<int> staff, int day, int delta)
    {
        foreach (var id in staff)
        {
            if (!_staffDays.TryGetValue(id, out var arr)) _staffDays[id] = arr = new int[Days];
            arr[day] += delta;
        }
    }

    private void CountLevels(IEnumerable<LevelTag> tags, int day, int delta)
    {
        for (var r = 0; r < _levelRules.Count; r++)
        {
            if (tags.Any(t => PlanScorer.TagMatches(_levelRules[r], t))) _levelDays[r][day] += delta;
        }
    }

    private FreeDayRule RuleFor(int staffId) =>
        _p.StaffRoles.GetValueOrDefault(staffId, StaffRole.TeachingAssistant) == StaffRole.Doctor ? _cfg.DoctorFreeDays : _cfg.TaFreeDays;

    /// <summary>The administrator's HARD free-day rules: a placement that would take away a day that has to stay free is never made.</summary>
    private bool HardFreeDaysOk(PlanUnit u, int day)
    {
        foreach (var s in u.Staff)
        {
            var rule = RuleFor(s.StaffId);
            if (!rule.Enabled || !rule.Hard) continue;
            var arr = _staffDays.GetValueOrDefault(s.StaffId);
            if (arr is not null && arr[day] > 0) continue;
            var used = arr?.Count(c => c > 0) ?? 0;
            if (Days - used - 1 < Math.Min(rule.Min, Days - 1)) return false;
        }

        for (var r = 0; r < _levelRules.Count; r++)
        {
            var rule = _levelRules[r];
            if (!rule.Hard || !u.Tags.Any(t => PlanScorer.TagMatches(rule, t))) continue;
            var allowed = (rule.Days.Count == 0 ? SchedulingRules.Days : rule.Days).Select(d => (int)d).ToList();
            if (!allowed.Contains(day) || _levelDays[r][day] > 0) continue;
            if (allowed.Count(d => _levelDays[r][d] == 0) - 1 < rule.Count) return false;
        }

        return true;
    }

    // ── placing ──────────────────────────────────────────────────────────────

    private bool TryPlace(PlanUnit u, int day, int start, out Placement placement, out int provisional, Dictionary<string, int>? why)
    {
        placement = default!;
        provisional = 0;
        if (start + u.PeriodCount - 1 > SchedulingRules.PeriodsPerDay) return false;
        if (_forbidden[u.Key][day])
        {
            Why(why, "DayOff");
            return false;
        }

        if (!HardFreeDaysOk(u, day))
        {
            Why(why, "FreeDayRule");
            return false;
        }

        var span = new PeriodSpan((TeachingDay)day, start, u.PeriodCount);
        var evaluation = ConflictEngine.Evaluate(PlanWorld.ToCandidate(u, _ids[u.Key], span, null, false), _schedule, EvaluationMode.SlotPreview);
        var conflict = false;
        foreach (var issue in evaluation.Issues.Where(i => i.Severity == IssueSeverity.Conflict))
        {
            conflict = true;
            Why(why, issue.Code);
        }

        if (conflict) return false;

        int? room = null;
        if (!u.IsOnline)
        {
            var rooms = evaluation.AvailableRooms.Where(r => PlanWorld.RoomFits(u, r, _cfg.KeepLabsInLabRooms)).ToList();
            if (rooms.Count == 0)
            {
                Why(why, "NoRoomOfType");
                return false;
            }

            room = PickRoom(u, rooms, day, start);
        }

        provisional = evaluation.Issues.Count(i => i.Code == IssueCodes.StaffOutsideProvisionalDays);
        placement = new Placement(u.Key, (TeachingDay)day, start, room);
        return true;
    }

    private static void Why(Dictionary<string, int>? why, string code)
    {
        if (why is not null) why[code] = why.GetValueOrDefault(code) + 1;
    }

    /// <summary>The unit's current room if it is free, else the room of a back-to-back session of one of its groups, else the first free one.</summary>
    private int PickRoom(PlanUnit u, List<RoomFacts> rooms, int day, int start)
    {
        if (u.Current?.RoomId is { } current && rooms.Any(r => r.RoomId == current)) return current;
        var groups = u.Groups.Select(g => g.GroupId).ToHashSet();
        if (groups.Count > 0)
        {
            var end = start + u.PeriodCount - 1;
            foreach (var s in _live)
            {
                if ((int)s.Span.Day != day || s.RoomId is not { } rid || !rooms.Any(r => r.RoomId == rid)) continue;
                if (s.Span.StartPeriod != end + 1 && s.Span.EndPeriod != start - 1) continue;
                if (s.Groups.Any(g => groups.Contains(g.GroupId))) return rid;
            }
        }

        return rooms[0].RoomId;
    }

    private void Add(PlanUnit u, Placement pl, int provisional)
    {
        var s = PlanWorld.ToScheduled(u, _ids[u.Key], pl);
        _live.Add(s);
        _liveOf[u.Key] = s;
        _placed[u.Key] = pl;
        _prov[u.Key] = provisional;
        CountStaff(u.Staff.Select(x => x.StaffId), (int)pl.Day, +1);
        CountLevels(u.Tags, (int)pl.Day, +1);
        _reasons.Remove(u.Key);
    }

    private void Remove(PlanUnit u)
    {
        if (!_placed.Remove(u.Key, out var pl)) return;
        _live.Remove(_liveOf[u.Key]);
        _liveOf.Remove(u.Key);
        _prov.Remove(u.Key);
        CountStaff(u.Staff.Select(x => x.StaffId), (int)pl.Day, -1);
        CountLevels(u.Tags, (int)pl.Day, -1);
    }

    private PlanMetrics Measure(IReadOnlyDictionary<string, Placement> placed, IReadOnlyDictionary<string, int> prov)
    {
        var moved = _units.Count(u => u.Current is not null && placed.TryGetValue(u.Key, out var pl) && (pl.Day != u.Current.Day || pl.StartPeriod != u.Current.StartPeriod));
        return PlanScorer.Score(_p, PlanWorld.ItemsOf(_p, placed, _baseItems), _movableStaff, _movableGroups,
            _units.Length - placed.Count, prov.Values.Sum(), moved, _profile);
    }

    private double Objective() => Measure(_placed, _prov).Objective;

    // ── construction ─────────────────────────────────────────────────────────

    private double Difficulty(PlanUnit u)
    {
        var d = u.PeriodCount * 2.0 + u.Groups.Count * 0.5 + u.Staff.Count + (u.Type == SessionType.Lab ? 2 : 0);
        foreach (var s in u.Staff)
        {
            var facts = _p.Base.Staff.GetValueOrDefault(s.StaffId);
            if (facts is { AvailableDays: { Count: > 0 and < 6 } days }) d += (6 - days.Count) * 3;
        }

        return _pinned.Contains(u.Key) ? d + 1000 : d;
    }

    private void Construct()
    {
        foreach (var u in _units.OrderByDescending(Difficulty).ThenBy(u => u.Key, StringComparer.Ordinal))
        {
            _ct.ThrowIfCancellationRequested();
            if (_pinned.Contains(u.Key))
            {
                var pin = _p.Pinned.First(x => x.Key == u.Key);
                var why = new Dictionary<string, int>();
                if (TryPlace(u, (int)pin.Day, pin.StartPeriod, out var placement, out var prov, why))
                {
                    Add(u, placement with { RoomId = u.IsOnline ? null : (pin.RoomId ?? placement.RoomId) }, prov);
                }
                else
                {
                    // the fixed position no longer works (a rule or request changed): this session is placed freely instead
                    _pinned.Remove(u.Key);
                }

                if (_placed.ContainsKey(u.Key)) continue;
            }

            Placement? best = null;
            var bestProv = 0;
            var bestScore = double.MaxValue;
            var reasons = new Dictionary<string, int>();
            var slots = 0;
            foreach (var day in Enumerable.Range(0, Days))
            {
                for (var start = 1; start + u.PeriodCount - 1 <= SchedulingRules.PeriodsPerDay; start++)
                {
                    slots++;
                    if (!TryPlace(u, day, start, out var placement, out var prov, reasons)) continue;
                    _placed[u.Key] = placement;
                    _prov[u.Key] = prov;
                    var score = Objective() + _rng.NextDouble() * 0.05;
                    _placed.Remove(u.Key);
                    _prov.Remove(u.Key);
                    if (score < bestScore)
                    {
                        bestScore = score;
                        best = placement;
                        bestProv = prov;
                    }
                }
            }

            if (best is not null) Add(u, best, bestProv);
            else _reasons[u.Key] = Describe(reasons, slots, "every possible time");
        }
    }

    private static List<string> Describe(Dictionary<string, int> why, int slots, string scope)
    {
        if (why.Count == 0) return [$"No possible time was found for {scope}."];
        return why.OrderByDescending(kv => kv.Value).Take(3).Select(kv => $"{PlanExplainer.ReasonText(kv.Key)} ({kv.Value} of {slots} checks)").ToList();
    }

    // ── improvement ──────────────────────────────────────────────────────────

    private int Improve()
    {
        var movable = _units.Where(u => !_pinned.Contains(u.Key)).ToArray();
        if (movable.Length == 0) return 0;
        var current = Objective();
        var best = (Placed: new Dictionary<string, Placement>(_placed), Prov: new Dictionary<string, int>(_prov), Score: current);
        var iterations = _cfg.Iterations;
        var iteration = 0;
        for (; iteration < iterations; iteration++)
        {
            if ((iteration & 31) == 0)
            {
                _ct.ThrowIfCancellationRequested();
                if (_clock.ElapsedMilliseconds > _budgetMs) break;
            }

            var temperature = 3.0 * (1.0 - (double)iteration / iterations);
            var missing = movable.Where(u => !_placed.ContainsKey(u.Key)).ToList();
            var unit = missing.Count > 0 && _rng.NextDouble() < 0.3 ? missing[_rng.Next(missing.Count)] : movable[_rng.Next(movable.Length)];
            var had = _placed.TryGetValue(unit.Key, out var previous);
            var previousProv = _prov.GetValueOrDefault(unit.Key);
            if (had) Remove(unit);

            Placement? option = null;
            var optionProv = 0;
            var optionScore = double.MaxValue;
            var tries = 10;
            for (var k = 0; k < tries; k++)
            {
                var day = _rng.Next(Days);
                var maxStart = SchedulingRules.PeriodsPerDay - unit.PeriodCount + 1;
                var start = 1 + _rng.Next(maxStart);
                if (had && previous!.Day == (TeachingDay)day && previous.StartPeriod == start) continue;
                if (!TryPlace(unit, day, start, out var placement, out var prov, null)) continue;
                _placed[unit.Key] = placement;
                _prov[unit.Key] = prov;
                var score = Objective();
                _placed.Remove(unit.Key);
                _prov.Remove(unit.Key);
                if (score < optionScore)
                {
                    optionScore = score;
                    option = placement;
                    optionProv = prov;
                }
            }

            var accept = option is not null &&
                (optionScore < current - 1e-9 || (temperature > 0.01 && had && _rng.NextDouble() < Math.Exp(-(optionScore - current) / temperature)));
            if (accept)
            {
                Add(unit, option!, optionProv);
                current = optionScore;
            }
            else if (had)
            {
                Add(unit, previous!, previousProv);
            }

            if (current < best.Score - 1e-9)
            {
                best = (new Dictionary<string, Placement>(_placed), new Dictionary<string, int>(_prov), current);
            }
        }

        _placedBest = best.Placed;
        _provBest = best.Prov;
        return iteration;
    }

    private Dictionary<string, Placement>? _placedBest;
    private Dictionary<string, int>? _provBest;

    private SearchRun Snapshot(int iterations)
    {
        var placed = _placedBest ?? new Dictionary<string, Placement>(_placed);
        var prov = _provBest ?? new Dictionary<string, int>(_prov);
        var reasons = _units.Where(u => !placed.ContainsKey(u.Key))
            .ToDictionary(u => u.Key, u => _reasons.TryGetValue(u.Key, out var r) ? r : ["No possible time was found."]);
        return new SearchRun(placed, prov, reasons, Measure(placed, prov), iterations);
    }
}
