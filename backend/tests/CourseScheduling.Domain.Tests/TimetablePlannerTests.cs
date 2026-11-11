using CourseScheduling.Domain.Planning;
using CourseScheduling.Domain.Scheduling;

namespace CourseScheduling.Domain.Tests;

/// <summary>The scheduling agent's engine, tested on small hand-made worlds with no database and no UI.</summary>
public class TimetablePlannerTests
{
    // groups 1,2 = Level 4 (program 1); groups 3,4 = Level 1 (program 1)
    private static readonly Dictionary<int, GroupFacts> Groups = new()
    {
        [1] = new(1, "A · BT · L4", 1, 30, false),
        [2] = new(2, "B · BT · L4", 1, 30, false),
        [3] = new(3, "A · BT · L1", 1, 30, false),
        [4] = new(4, "B · BT · L1", 1, 30, false),
    };

    private static StaffFacts Staff(int id, string name, AvailabilityStatus status = AvailabilityStatus.NotSet, params TeachingDay[] days) =>
        new(id, name, true, EmploymentType.FullTime, status, days.Length == 0 ? null : days);

    private static PlannerProblem Problem(
        PlannerConfig? config = null,
        IEnumerable<PlanUnit>? units = null,
        IEnumerable<StaffFacts>? staff = null,
        IEnumerable<ScheduledSession>? fixedSessions = null,
        IReadOnlyDictionary<int, IReadOnlyList<LevelTag>>? baseTags = null,
        IEnumerable<Placement>? pinned = null)
    {
        var staffList = (staff ?? [Staff(10, "Ahmed"), Staff(11, "Sara"), Staff(20, "Omar"), Staff(21, "Mona")]).ToList();
        var rooms = new Dictionary<int, RoomFacts>
        {
            [1] = new(1, "101", RoomType.Lecture, true), [2] = new(2, "102", RoomType.Lecture, true),
            [3] = new(3, "B01", RoomType.Lab, true), [4] = new(4, "B02", RoomType.Lab, true),
        };
        var roles = staffList.ToDictionary(s => s.StaffId, s => s.StaffId < 20 ? StaffRole.Doctor : StaffRole.TeachingAssistant);
        return new PlannerProblem
        {
            Base = new TermSchedule
            {
                TermType = TermType.Fall,
                AcademicYearId = 1,
                Sessions = (fixedSessions ?? []).ToList(),
                Groups = Groups,
                Staff = staffList.ToDictionary(s => s.StaffId),
                Rooms = rooms,
            },
            Units = (units ?? []).ToList(),
            Config = config ?? new PlannerConfig { Iterations = 600, TimeLimitMs = 8000 },
            StaffRoles = roles,
            BaseTags = baseTags ?? new Dictionary<int, IReadOnlyList<LevelTag>>(),
            Pinned = (pinned ?? []).ToList(),
        };
    }

    private static PlanUnit Lecture(string key, int staff, int periods, params int[] groups) => Unit(key, SessionType.Lecture, periods, staff, groups);

    private static PlanUnit Lab(string key, int staff, params int[] groups) => Unit(key, SessionType.Lab, 2, staff, groups);

    private static PlanUnit Unit(string key, SessionType type, int periods, int staff, int[] groups, int? batch = null)
    {
        var level = groups.Length > 0 && groups[0] <= 2 ? 4 : 1;
        return new PlanUnit
        {
            Key = key,
            OfferingId = 1,
            CourseCode = "CRS" + key,
            Title = $"{key} {type}",
            Type = type,
            PeriodCount = periods,
            Groups = groups.Select(g => new CandidateGroup(g, Participation.Whole, null)).ToList(),
            Staff = staff == 0 ? [] : [new CandidateStaff(staff, staff < 20 ? StaffRole.Doctor : StaffRole.TeachingAssistant)],
            Cohorts = [new AudienceScope(1, level, null)],
            Tags = [new LevelTag(1, level)],
            ExpectedPeriods = periods,
            LectureBatchId = batch,
        };
    }

    private static IEnumerable<PlanUnit> DoctorWeek() =>
    [
        Lecture("L1", 10, 2, 3), Lecture("L2", 10, 2, 4), Lecture("L3", 10, 2, 1), Lecture("L4", 10, 2, 2),
        Lecture("L5", 11, 2, 3), Lecture("L6", 11, 2, 4),
        Lab("B1", 20, 3), Lab("B2", 20, 4), Lab("B3", 21, 1), Lab("B4", 21, 2),
    ];

    private static PlanCandidate First(PlannerResult r)
    {
        Assert.False(r.Blocked);
        Assert.NotEmpty(r.Candidates);
        return r.Candidates[0];
    }

    // 1 ─ a valid schedule: every hard rule satisfied, proven by the engine itself, not by the planner's own bookkeeping
    [Fact]
    public void A_generated_schedule_breaks_no_hard_rule()
    {
        var p = Problem(units: DoctorWeek());
        var result = TimetablePlanner.Generate(p);
        foreach (var c in result.Candidates)
        {
            Assert.Empty(c.Unscheduled);
            var check = TimetablePlanner.Validate(p, c.Placements);
            Assert.True(check.IsValid, string.Join("; ", check.Units.SelectMany(u => u.Issues).Select(i => i.Message)));
            Assert.Equal(0, check.Conflicts);
            Assert.Equal(p.Units.Count, c.Placements.Count);
        }
    }

    [Fact]
    public void Labs_go_to_lab_rooms_and_lectures_do_not()
    {
        var p = Problem(units: DoctorWeek());
        var c = First(TimetablePlanner.Generate(p));
        foreach (var pl in c.Placements)
        {
            var type = p.Units.Single(u => u.Key == pl.Key).Type;
            Assert.Equal(type == SessionType.Lab, p.Base.Rooms[pl.RoomId!.Value].Type == RoomType.Lab);
        }
    }

    // 2 ─ a doctor with at least one free day (here as a HARD rule)
    [Fact]
    public void A_doctor_gets_at_least_one_completely_free_day()
    {
        var cfg = new PlannerConfig { Iterations = 600, TimeLimitMs = 8000, DoctorFreeDays = new FreeDayRule { Min = 1, Preferred = 1, Hard = true } };
        var c = First(TimetablePlanner.Generate(Problem(cfg, DoctorWeek())));
        Assert.All(c.Metrics.Staff.Where(s => s.Role == StaffRole.Doctor), s => Assert.True(s.FreeDays.Count >= 1, s.Name));
    }

    // 3 ─ two preferred free days when it is possible
    [Fact]
    public void A_doctor_gets_two_free_days_when_the_load_allows_it()
    {
        var c = First(TimetablePlanner.Generate(Problem(units: DoctorWeek())));
        // Sara has 4 periods, Ahmed 8: both fit in 2 days, so 2+ free days are reachable
        Assert.All(c.Metrics.Staff.Where(s => s.Role == StaffRole.Doctor), s => Assert.True(s.FreeDays.Count >= 2, $"{s.Name} has {s.FreeDays.Count}"));
        Assert.Equal(c.Metrics.DoctorCount, c.Metrics.DoctorsAtPreferred);
    }

    // 4 ─ a TA with one free day
    [Fact]
    public void A_TA_gets_a_free_day_and_a_free_day_means_no_session_at_all()
    {
        var cfg = new PlannerConfig { Iterations = 600, TimeLimitMs = 8000, TaFreeDays = new FreeDayRule { Min = 1, Preferred = 2, Hard = true } };
        var p = Problem(cfg, DoctorWeek());
        var c = First(TimetablePlanner.Generate(p));
        foreach (var ta in c.Metrics.Staff.Where(s => s.Role == StaffRole.TeachingAssistant))
        {
            Assert.True(ta.FreeDays.Count >= 1);
            // independent check straight from the placements
            var used = c.Placements.Where(pl => p.Units.Single(u => u.Key == pl.Key).Staff.Any(s => s.StaffId == ta.StaffId)).Select(pl => pl.Day).ToHashSet();
            Assert.Equal(6 - used.Count, ta.FreeDays.Count);
        }
    }

    // 5 ─ Level 4 keeps a midweek day free across ALL its groups
    [Fact]
    public void Level_4_has_a_free_midweek_day_for_every_one_of_its_groups()
    {
        var cfg = new PlannerConfig
        {
            Iterations = 800, TimeLimitMs = 8000,
            LevelFreeDays = [new LevelFreeDayRule { Level = 4, Days = [TeachingDay.Monday, TeachingDay.Tuesday, TeachingDay.Wednesday], Count = 1, Hard = true }],
        };
        var p = Problem(cfg, DoctorWeek());
        var c = First(TimetablePlanner.Generate(p));
        var level4 = p.Units.Where(u => u.Tags.Any(t => t.Level == 4)).Select(u => u.Key).ToHashSet();
        var busy = c.Placements.Where(pl => level4.Contains(pl.Key)).Select(pl => pl.Day).ToHashSet();
        var midweek = new[] { TeachingDay.Monday, TeachingDay.Tuesday, TeachingDay.Wednesday };
        Assert.Contains(midweek, d => !busy.Contains(d));
        Assert.All(c.Metrics.Levels, l => Assert.True(l.Met));
        Assert.Contains(c.Explanations, e => e.Contains("Level 4 has"));
    }

    // 6 ─ an impossible free-day request is explained, not silently relaxed
    [Fact]
    public void An_impossible_hard_free_day_rule_is_reported_as_a_blocker()
    {
        // 12 lectures of 3 periods = 36 periods = all 6 days for one doctor (a Fall session is at most 3 periods)
        var heavy = Enumerable.Range(1, 12).Select(i => Lecture($"H{i}", 10, 3, i % 2 == 0 ? 3 : 4)).ToList();
        var cfg = new PlannerConfig { Iterations = 200, TimeLimitMs = 4000, DoctorFreeDays = new FreeDayRule { Min = 1, Preferred = 1, Hard = true } };
        var result = TimetablePlanner.Generate(Problem(cfg, heavy));
        Assert.True(result.Blocked);
        Assert.Empty(result.Candidates);
        var blocker = Assert.Single(result.Diagnostics, d => d.Code == "FreeDayImpossible");
        Assert.Contains("Ahmed", blocker.Message);
        Assert.NotNull(blocker.Suggestion);

        // as a preference it is only a note, and the plan is still produced
        var soft = cfg with { DoctorFreeDays = new FreeDayRule { Min = 1, Preferred = 1, Hard = false } };
        var relaxed = TimetablePlanner.Generate(Problem(soft, heavy));
        Assert.False(relaxed.Blocked);
        Assert.NotEmpty(relaxed.Candidates);
    }

    [Fact]
    public void A_soft_preference_that_cannot_be_met_is_listed_as_unmet_with_a_reason()
    {
        var heavy = Enumerable.Range(1, 8).Select(i => Lecture($"H{i}", 10, 3, i % 2 == 0 ? 3 : 4)).ToList();   // 24 periods = 4 days minimum
        var cfg = new PlannerConfig { Iterations = 300, TimeLimitMs = 4000, DoctorFreeDays = new FreeDayRule { Min = 1, Preferred = 3, Hard = false } };
        var c = First(TimetablePlanner.Generate(Problem(cfg, heavy)));
        var line = Assert.Single(c.Unmet, u => u.Contains("Ahmed"));
        Assert.Contains("at least 4 day", line);
    }

    // 7 ─ confirmed availability is a hard rule
    [Fact]
    public void Confirmed_availability_is_never_broken()
    {
        var staff = new[] { Staff(10, "Ahmed", AvailabilityStatus.Confirmed, TeachingDay.Saturday, TeachingDay.Sunday), Staff(11, "Sara"), Staff(20, "Omar"), Staff(21, "Mona") };
        var p = Problem(units: DoctorWeek(), staff: staff);
        foreach (var c in TimetablePlanner.Generate(p).Candidates)
        {
            var days = c.Placements.Where(pl => p.Units.Single(u => u.Key == pl.Key).Staff.Any(s => s.StaffId == 10)).Select(pl => pl.Day);
            Assert.All(days, d => Assert.True(d is TeachingDay.Saturday or TeachingDay.Sunday, d.ToString()));
        }
    }

    // 8 ─ provisional availability is a preference: kept to when possible, only a warning when not
    [Fact]
    public void Provisional_availability_is_preferred_but_never_blocks()
    {
        var staff = new[] { Staff(10, "Ahmed", AvailabilityStatus.Provisional, TeachingDay.Saturday, TeachingDay.Sunday, TeachingDay.Monday), Staff(11, "Sara"), Staff(20, "Omar"), Staff(21, "Mona") };
        var p = Problem(units: DoctorWeek(), staff: staff);
        var c = First(TimetablePlanner.Generate(p));
        Assert.Equal(0, c.Metrics.ProvisionalDayWarnings);

        // 8 lectures of 3 periods need 4 days, but only 3 are provisionally available: the 4th is allowed, with a warning
        var heavy = Enumerable.Range(1, 8).Select(i => Lecture($"H{i}", 10, 3, i % 2 == 0 ? 3 : 4)).ToList();
        var forced = TimetablePlanner.Generate(Problem(units: heavy, staff: staff));
        var fc = First(forced);
        Assert.Empty(fc.Unscheduled);
        Assert.True(fc.Metrics.ProvisionalDayWarnings >= 1);
        Assert.True(TimetablePlanner.Validate(Problem(units: heavy, staff: staff), fc.Placements).IsValid);
    }

    // 9 ─ several courses sharing an audience never overlap
    [Fact]
    public void Courses_that_share_a_group_never_overlap()
    {
        var units = new[] { Lecture("X1", 10, 2, 3), Lecture("X2", 11, 2, 3), Lab("X3", 20, 3), Lecture("X4", 10, 2, 3, 4) };
        var p = Problem(units: units);
        var c = First(TimetablePlanner.Generate(p));
        var forGroup3 = c.Placements.Where(pl => p.Units.Single(u => u.Key == pl.Key).Groups.Any(g => g.GroupId == 3)).ToList();
        for (var i = 0; i < forGroup3.Count; i++)
        {
            for (var j = i + 1; j < forGroup3.Count; j++)
            {
                var a = forGroup3[i];
                var b = forGroup3[j];
                var spanA = new PeriodSpan(a.Day, a.StartPeriod, p.Units.Single(u => u.Key == a.Key).PeriodCount);
                var spanB = new PeriodSpan(b.Day, b.StartPeriod, p.Units.Single(u => u.Key == b.Key).PeriodCount);
                Assert.False(spanA.Overlaps(spanB));
            }
        }
    }

    // 10 ─ lecture batches of one course are planned independently, each for its own groups only
    [Fact]
    public void Lecture_batches_are_scheduled_independently_with_their_own_groups()
    {
        var units = new[]
        {
            Unit("Q1", SessionType.Lecture, 2, 10, [3], batch: 101),
            Unit("Q2", SessionType.Lecture, 2, 11, [4], batch: 102),
        };
        var p = Problem(units: units);
        var c = First(TimetablePlanner.Generate(p));
        Assert.Equal(2, c.Placements.Count);
        // different groups with different teachers may share a time slot: nothing forces the batches apart
        Assert.Empty(c.Unscheduled);
        Assert.Equal([3], p.Units.Single(u => u.Key == "Q1").Groups.Select(g => g.GroupId));
        Assert.Equal([4], p.Units.Single(u => u.Key == "Q2").Groups.Select(g => g.GroupId));
    }

    // 11 ─ several distinct candidates, named for what they optimise
    [Fact]
    public void Up_to_three_distinct_candidates_are_produced_and_named_by_profile()
    {
        var result = TimetablePlanner.Generate(Problem(units: DoctorWeek()));
        Assert.InRange(result.Candidates.Count, 2, 3);
        Assert.Equal(result.Candidates.Count, result.Candidates.Select(c => string.Join('|', c.Placements.Select(p => $"{p.Key}{p.Day}{p.StartPeriod}{p.RoomId}"))).Distinct().Count());
        Assert.Contains(result.Candidates, c => c.Profile == "balanced");
        Assert.All(result.Candidates, c => Assert.False(string.IsNullOrWhiteSpace(c.Name)));
        Assert.All(result.Candidates, c => Assert.True(c.Metrics.Objective >= 0));
    }

    [Fact]
    public void The_fewest_gaps_profile_does_not_have_more_gaps_than_the_balanced_one_on_a_crowded_group()
    {
        var units = Enumerable.Range(1, 8).Select(i => Lecture($"G{i}", i % 2 == 0 ? 10 : 11, 1, 3)).ToList();
        var cfg = new PlannerConfig { Iterations = 1200, TimeLimitMs = 10000, CandidateCount = 2 };
        var result = TimetablePlanner.Generate(Problem(cfg, units));
        var balanced = result.Candidates.Single(c => c.Profile == "balanced");
        var gaps = result.Candidates.Single(c => c.Profile == "gaps");
        Assert.True(gaps.Metrics.TotalGaps <= balanced.Metrics.TotalGaps + 1, $"gaps {gaps.Metrics.TotalGaps} vs balanced {balanced.Metrics.TotalGaps}");
    }

    // a term-sized scope still finishes inside its time limit, with every hard rule intact
    [Fact]
    public void A_term_sized_scope_finishes_in_time_with_no_hard_rule_broken()
    {
        var units = new List<PlanUnit>();
        // 4 groups with about 26 periods each: a full but possible week (the limit is 42 per group)
        for (var i = 0; i < 20; i++) units.Add(Lecture($"P{i}", i % 2 == 0 ? 10 : 11, 2, 1 + i % 4));
        for (var i = 0; i < 24; i++) units.Add(Lab($"Q{i}", i % 2 == 0 ? 20 : 21, 1 + i % 4));
        for (var i = 0; i < 16; i++) units.Add(Unit($"T{i}", SessionType.Tutorial, 1, i % 2 == 0 ? 20 : 21, [1 + i % 4]));
        var p = Problem(new PlannerConfig { Iterations = 2000, TimeLimitMs = 9000, CandidateCount = 3 }, units);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var result = TimetablePlanner.Generate(p);
        clock.Stop();
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(30), $"took {clock.Elapsed.TotalSeconds:0.0}s for {units.Count} sessions");
        Assert.NotEmpty(result.Candidates);
        foreach (var c in result.Candidates)
        {
            Assert.Empty(c.Unscheduled);
            Assert.Equal(0, TimetablePlanner.Validate(p, c.Placements).Conflicts);
        }

        Console.WriteLine($"PERF {units.Count} sessions, {result.Candidates.Count} candidates in {clock.Elapsed.TotalSeconds:0.0}s, unscheduled per candidate: {string.Join("/", result.Candidates.Select(c => c.Unscheduled.Count))}");
    }

    // 12 ─ the same input and seed always give the same result
    [Fact]
    public void Generation_is_reproducible()
    {
        var one = TimetablePlanner.Generate(Problem(units: DoctorWeek()));
        var two = TimetablePlanner.Generate(Problem(units: DoctorWeek()));
        Assert.Equal(one.Candidates.Count, two.Candidates.Count);
        for (var i = 0; i < one.Candidates.Count; i++)
        {
            Assert.Equal(one.Candidates[i].Placements, two.Candidates[i].Placements);
            Assert.Equal(one.Candidates[i].Metrics.Objective, two.Candidates[i].Metrics.Objective);
        }

        var other = TimetablePlanner.Generate(Problem(new PlannerConfig { Seed = 99, Iterations = 600, TimeLimitMs = 8000 }, DoctorWeek()));
        Assert.NotEmpty(other.Candidates);
    }

    // 14 ─ editing a draft by hand: conflicts show immediately
    [Fact]
    public void Moving_a_session_onto_a_clash_is_reported_by_validation()
    {
        var p = Problem(units: DoctorWeek());
        var c = First(TimetablePlanner.Generate(p));
        var moved = c.Placements.ToList();
        var a = moved.First(x => p.Units.Single(u => u.Key == x.Key).Groups.Any(g => g.GroupId == 3));
        var b = moved.First(x => x.Key != a.Key && p.Units.Single(u => u.Key == x.Key).Groups.Any(g => g.GroupId == 3));
        moved[moved.IndexOf(b)] = b with { Day = a.Day, StartPeriod = a.StartPeriod };
        var check = TimetablePlanner.Validate(p, moved);
        Assert.False(check.IsValid);
        Assert.Contains(check.Units.SelectMany(u => u.Issues), i => i.Code is IssueCodes.GroupOverlap or IssueCodes.StaffOverlap or IssueCodes.RoomOverlap);
    }

    [Fact]
    public void A_fixed_session_that_stays_in_the_term_is_respected()
    {
        // Ahmed teaches a fixed lecture Saturday periods 1-2 for group 3: nothing else of his or group 3's may overlap it
        var fixedSession = new ScheduledSession(900, "Fixed", new PeriodSpan(TeachingDay.Saturday, 1, 2), 1,
            [new GroupAttendance(3, Participation.Whole, null)], [10]);
        var p = Problem(units: DoctorWeek(), fixedSessions: [fixedSession]);
        var c = First(TimetablePlanner.Generate(p));
        Assert.True(TimetablePlanner.Validate(p, c.Placements).IsValid);
        foreach (var pl in c.Placements.Where(pl => pl.Day == TeachingDay.Saturday))
        {
            var u = p.Units.Single(x => x.Key == pl.Key);
            if (u.Staff.Any(s => s.StaffId == 10) || u.Groups.Any(g => g.GroupId == 3))
            {
                Assert.False(new PeriodSpan(pl.Day, pl.StartPeriod, u.PeriodCount).Overlaps(fixedSession.Span));
            }
        }
    }

    // 15 ─ regenerating after edits keeps what the administrator fixed
    [Fact]
    public void A_pinned_session_stays_where_it_was_put()
    {
        var pin = new Placement("L1", TeachingDay.Thursday, 5, 1);
        var p = Problem(units: DoctorWeek(), pinned: [pin]);
        foreach (var c in TimetablePlanner.Generate(p).Candidates)
        {
            var placed = c.Placements.Single(x => x.Key == "L1");
            Assert.Equal(pin, placed);
        }
    }

    [Fact]
    public void A_session_with_no_possible_time_is_a_blocker_with_the_reason()
    {
        // Omar is available only on Saturday but has 4 labs of 2 periods for group 3 plus a fixed lab there: it cannot fit
        var staff = new[] { Staff(10, "Ahmed"), Staff(11, "Sara"), Staff(20, "Omar", AvailabilityStatus.Confirmed, TeachingDay.Saturday), Staff(21, "Mona") };
        var fixedSession = new ScheduledSession(901, "Fixed lab", new PeriodSpan(TeachingDay.Saturday, 1, 7), 3, [new GroupAttendance(3, Participation.Whole, null)], [21]);
        var p = Problem(units: [Lab("Z1", 20, 3)], staff: staff, fixedSessions: [fixedSession]);
        var result = TimetablePlanner.Generate(p);
        Assert.True(result.Blocked);
        Assert.Contains(result.Diagnostics, d => d.Code == "NoPossibleTime" && d.UnitKeys.Contains("Z1"));
    }

    [Fact]
    public void A_session_with_no_teacher_is_placed_and_flagged()
    {
        var p = Problem(units: [Lecture("T1", 0, 2, 3)]);
        var result = TimetablePlanner.Generate(p);
        Assert.Contains(result.Diagnostics, d => d.Code == "NoStaff");
        Assert.Single(First(result).Placements);
    }

    [Fact]
    public void Level_free_day_counts_sessions_that_stay_in_place()
    {
        // a fixed Level 4 session on Monday, Tuesday and Wednesday: only those days remain 'allowed', so the rule is broken by the fixed data
        var tags = new Dictionary<int, IReadOnlyList<LevelTag>> { [910] = [new LevelTag(1, 4)], [911] = [new LevelTag(1, 4)], [912] = [new LevelTag(1, 4)] };
        ScheduledSession Fixed(int id, TeachingDay d) => new(id, "F", new PeriodSpan(d, 1, 1), null, [new GroupAttendance(1, Participation.Whole, null)], []);
        var cfg = new PlannerConfig
        {
            Iterations = 100, TimeLimitMs = 3000,
            LevelFreeDays = [new LevelFreeDayRule { Level = 4, Days = [TeachingDay.Monday, TeachingDay.Tuesday, TeachingDay.Wednesday], Count = 1, Hard = true }],
        };
        var p = Problem(cfg, DoctorWeek(), fixedSessions: [Fixed(910, TeachingDay.Monday), Fixed(911, TeachingDay.Tuesday), Fixed(912, TeachingDay.Wednesday)], baseTags: tags);
        var result = TimetablePlanner.Generate(p);
        Assert.True(result.Blocked);
        Assert.Contains(result.Diagnostics, d => d.Code == "LevelFreeDayBroken");
    }
}
