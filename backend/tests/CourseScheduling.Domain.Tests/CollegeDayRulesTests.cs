using CourseScheduling.Domain.Planning;
using CourseScheduling.Domain.Scheduling;

namespace CourseScheduling.Domain.Tests;

/// <summary>
/// The college's day rules in the planner: five study days (Saturday OR Thursday off), Level 4 one more free weekday, every kind of session
/// counting, requests for a day off, and Business and Business Technology deciding independently.
/// </summary>
public class CollegeDayRulesTests
{
    private const int Bt = 1, Biz = 2;

    // groups: 1,2 = BT Level 1; 3,4 = BT Level 4; 5 = Business Level 4; 6 = Business Level 2
    private static readonly Dictionary<int, GroupFacts> Groups = new()
    {
        [1] = new(1, "A · BT · L1", 1, 30, false, Bt, 1), [2] = new(2, "B · BT · L1", 1, 30, false, Bt, 1),
        [3] = new(3, "A · BT · L4", 1, 30, false, Bt, 4), [4] = new(4, "B · BT · L4", 1, 30, false, Bt, 4),
        [5] = new(5, "A · Business · L4", 1, 30, false, Biz, 4), [6] = new(6, "A · Business · L2", 1, 30, false, Biz, 2),
    };

    private static StaffFacts Person(int id, string name, AvailabilityStatus status = AvailabilityStatus.NotSet, params TeachingDay[] days) =>
        new(id, name, true, EmploymentType.FullTime, status, days.Length == 0 ? null : days);

    private static readonly TeachingDay[] SatToWed = [TeachingDay.Saturday, TeachingDay.Sunday, TeachingDay.Monday, TeachingDay.Tuesday, TeachingDay.Wednesday];
    private static readonly TeachingDay[] SunToThu = [TeachingDay.Sunday, TeachingDay.Monday, TeachingDay.Tuesday, TeachingDay.Wednesday, TeachingDay.Thursday];

    private static PlannerProblem Problem(IEnumerable<PlanUnit> units, PlannerConfig? config = null, IEnumerable<StaffFacts>? staff = null)
    {
        var people = (staff ?? [Person(10, "Dr A"), Person(11, "Dr B"), Person(12, "Dr C"), Person(20, "TA One"), Person(21, "TA Two"), Person(22, "TA Three")]).ToList();
        return new PlannerProblem
        {
            Base = new TermSchedule
            {
                TermType = TermType.Fall, AcademicYearId = 1, Sessions = [], Groups = Groups, Staff = people.ToDictionary(p => p.StaffId),
                Rooms = Enumerable.Range(1, 6).ToDictionary(i => i, i => new RoomFacts(i, i <= 4 ? $"10{i}" : $"B0{i}", i <= 4 ? RoomType.Lecture : RoomType.Lab, true)),
            },
            Units = units.ToList(),
            Config = config ?? new PlannerConfig { Iterations = 800, TimeLimitMs = 9000, CandidateCount = 1 },
            StaffRoles = people.ToDictionary(p => p.StaffId, p => p.StaffId < 20 ? StaffRole.Doctor : StaffRole.TeachingAssistant),
        };
    }

    private static PlanUnit Unit(string key, SessionType type, int staff, params int[] groups)
    {
        var first = Groups[groups[0]];
        var periods = type == SessionType.Lab ? 2 : type == SessionType.Tutorial ? 1 : 2;
        return new PlanUnit
        {
            Key = key, OfferingId = key.GetHashCode(), CourseCode = "C" + key, Title = $"{key} {type}", Type = type, PeriodCount = periods, ExpectedPeriods = periods,
            Groups = groups.Select(g => new CandidateGroup(g, Participation.Whole, null)).ToList(),
            Staff = staff == 0 ? [] : [new CandidateStaff(staff, staff < 20 ? StaffRole.Doctor : StaffRole.TeachingAssistant)],
            Cohorts = [new AudienceScope(first.ProgramId, first.Level, null)],
            Tags = [new LevelTag(first.ProgramId, first.Level)],
        };
    }

    /// <summary>Plenty of sessions for the groups, so "attend every working day" is possible: two lectures, two labs and a section each, spread over teachers.</summary>
    private static List<PlanUnit> Week(params int[] groups)
    {
        var list = new List<PlanUnit>();
        foreach (var g in groups)
        {
            list.Add(Unit($"G{g}L1", SessionType.Lecture, 10 + g % 3, g));
            list.Add(Unit($"G{g}L2", SessionType.Lecture, 10 + (g + 1) % 3, g));
            list.Add(Unit($"G{g}B1", SessionType.Lab, 20 + g % 3, g));
            list.Add(Unit($"G{g}B2", SessionType.Lab, 20 + (g + 1) % 3, g));
            list.Add(Unit($"G{g}T1", SessionType.Tutorial, 20 + (g + 2) % 3, g));
            list.Add(Unit($"G{g}T2", SessionType.Tutorial, 20 + g % 3, g));
        }

        return list;
    }

    private static PlanCandidate Run(PlannerProblem p)
    {
        var result = TimetablePlanner.Generate(p);
        Assert.False(result.Blocked, string.Join("; ", result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Blocker).Select(d => d.Message)));
        var c = Assert.Single(result.Candidates);
        Assert.Empty(c.Unscheduled);
        var check = TimetablePlanner.Validate(p, c.Placements);
        Assert.True(check.IsValid, string.Join("; ", check.Units.SelectMany(u => u.Issues).Select(i => i.Message)));
        return c;
    }

    private static HashSet<TeachingDay> DaysOf(PlannerProblem p, PlanCandidate c, int group) =>
        c.Placements.Where(pl => p.Units.Single(u => u.Key == pl.Key).Groups.Any(g => g.GroupId == group)).Select(pl => pl.Day).ToHashSet();

    // 1 ─ a normal group studies exactly five days and Saturday is off
    [Fact]
    public void A_group_studies_exactly_five_days_with_Saturday_off()
    {
        // the teachers cannot come on Saturday (confirmed), so Saturday is the day the level is off
        var staff = new[] { Person(10, "Dr A", AvailabilityStatus.Confirmed, SunToThu), Person(11, "Dr B", AvailabilityStatus.Confirmed, SunToThu), Person(12, "Dr C", AvailabilityStatus.Confirmed, SunToThu), Person(20, "TA One"), Person(21, "TA Two"), Person(22, "TA Three") };
        var p = Problem(Week(1, 2), staff: staff);
        var c = Run(p);
        Assert.Equal(TeachingDay.Saturday, p.Policy.Groups[1].Weekend);
        foreach (var g in new[] { 1, 2 })
        {
            var days = DaysOf(p, c, g);
            Assert.DoesNotContain(TeachingDay.Saturday, days);
            Assert.Equal(5, days.Count);
            Assert.Equal(SunToThu.ToHashSet(), days);
        }
    }

    // 2 ─ ... and Thursday is off
    [Fact]
    public void A_group_studies_exactly_five_days_with_Thursday_off()
    {
        var staff = new[] { Person(10, "Dr A", AvailabilityStatus.Confirmed, SatToWed), Person(11, "Dr B", AvailabilityStatus.Confirmed, SatToWed), Person(12, "Dr C", AvailabilityStatus.Confirmed, SatToWed), Person(20, "TA One"), Person(21, "TA Two"), Person(22, "TA Three") };
        var p = Problem(Week(1, 2), staff: staff);
        var c = Run(p);
        Assert.Equal(TeachingDay.Thursday, p.Policy.Groups[1].Weekend);
        foreach (var g in new[] { 1, 2 })
        {
            var days = DaysOf(p, c, g);
            Assert.DoesNotContain(TeachingDay.Thursday, days);
            Assert.Equal(SatToWed.ToHashSet(), days);
        }
    }

    [Fact]
    public void Never_both_Saturday_and_Thursday_as_study_days_whatever_the_data()
    {
        var p = Problem(Week(1, 2, 3, 4));
        var c = Run(p);
        foreach (var g in new[] { 1, 2, 3, 4 })
        {
            var days = DaysOf(p, c, g);
            Assert.False(days.Contains(TeachingDay.Saturday) && days.Contains(TeachingDay.Thursday), $"group {g}: {string.Join(",", days)}");
        }
    }

    // 3 ─ Level 4: four working days, two completely free days, the extra one the same for the whole level
    [Fact]
    public void Level_4_has_four_working_days_and_two_free_days_the_same_for_all_its_groups()
    {
        var p = Problem(Week(3, 4));
        var c = Run(p);
        var policy = p.Policy;
        Assert.NotNull(policy.Groups[3].ExtraOff);
        Assert.Equal(policy.Groups[3].ExtraOff, policy.Groups[4].ExtraOff);
        Assert.Equal(policy.Groups[3].Weekend, policy.Groups[4].Weekend);
        foreach (var g in new[] { 3, 4 })
        {
            var days = DaysOf(p, c, g);
            Assert.Equal(4, days.Count);
            Assert.DoesNotContain(policy.Groups[g].Weekend, days);
            Assert.DoesNotContain(policy.Groups[g].ExtraOff!.Value, days);
            Assert.Equal(2, 6 - days.Count);
        }
    }

    // 4 ─ every kind of session counts: a lab or a tutorial on a day off breaks the rule just like a lecture
    [Fact]
    public void A_lab_or_a_section_on_a_day_off_is_a_breach_like_a_lecture()
    {
        var p = Problem(Week(3, 4));
        var c = Run(p);
        var extra = p.Policy.Groups[3].ExtraOff!.Value;
        var weekend = p.Policy.Groups[3].Weekend;
        foreach (var type in new[] { SessionType.Lab, SessionType.Tutorial, SessionType.Lecture })
        {
            var unit = p.Units.First(u => u.Type == type && u.Groups.Any(g => g.GroupId == 3));
            foreach (var off in new[] { extra, weekend })
            {
                var moved = c.Placements.Select(pl => pl.Key == unit.Key ? pl with { Day = off } : pl).ToList();
                var check = TimetablePlanner.Validate(p, moved);
                var issue = check.Units.Single(u => u.Key == unit.Key).Issues.FirstOrDefault(i => i.Code == "DayOff");
                Assert.NotNull(issue);
                Assert.Equal(IssueSeverity.Conflict, issue!.Severity);
                Assert.False(check.IsValid);
            }
        }
    }

    // 5 ─ staff availability is respected on top of the day rules
    [Fact]
    public void Confirmed_availability_is_respected_with_the_day_rules()
    {
        var staff = new[] { Person(10, "Dr A", AvailabilityStatus.Confirmed, TeachingDay.Sunday, TeachingDay.Monday, TeachingDay.Tuesday), Person(11, "Dr B"), Person(12, "Dr C"), Person(20, "TA One"), Person(21, "TA Two"), Person(22, "TA Three") };
        var p = Problem(Week(1, 2), staff: staff);
        var c = Run(p);
        var days = c.Placements.Where(pl => p.Units.Single(u => u.Key == pl.Key).Staff.Any(s => s.StaffId == 10)).Select(pl => pl.Day);
        Assert.All(days, d => Assert.Contains(d, new[] { TeachingDay.Sunday, TeachingDay.Monday, TeachingDay.Tuesday }));
    }

    // 6 ─ a doctor's requested free day
    [Fact]
    public void A_doctors_requested_day_off_is_applied()
    {
        var cfg = new PlannerConfig { Iterations = 800, TimeLimitMs = 9000, CandidateCount = 1, StaffOffDays = [new StaffOff(10, TeachingDay.Monday)] };
        var p = Problem(Week(1, 2), cfg);
        var c = Run(p);
        var days = c.Placements.Where(pl => p.Units.Single(u => u.Key == pl.Key).Staff.Any(s => s.StaffId == 10)).Select(pl => pl.Day);
        Assert.DoesNotContain(TeachingDay.Monday, days);
        // a hand edit that puts him back on Monday is flagged
        var unit = p.Units.First(u => u.Staff.Any(s => s.StaffId == 10));
        var back = TimetablePlanner.Validate(p, c.Placements.Select(pl => pl.Key == unit.Key ? pl with { Day = TeachingDay.Monday } : pl).ToList());
        Assert.Contains(back.Units.Single(u => u.Key == unit.Key).Issues, i => i.Code == "DayOff");
    }

    // 7 ─ a TA's requested free day, and "free Saturday for the TAs" as a wish
    [Fact]
    public void A_TAs_requested_day_off_is_applied_and_all_TAs_are_freed_on_a_day_when_possible()
    {
        var cfg = new PlannerConfig { Iterations = 800, TimeLimitMs = 9000, CandidateCount = 1, StaffOffDays = [new StaffOff(20, TeachingDay.Wednesday)], RoleDayOffs = [new RoleDayOff(StaffRole.TeachingAssistant, TeachingDay.Saturday)] };
        var p = Problem(Week(1, 2), cfg);
        var c = Run(p);
        bool On(int staff, TeachingDay d) => c.Placements.Any(pl => pl.Day == d && p.Units.Single(u => u.Key == pl.Key).Staff.Any(s => s.StaffId == staff));
        Assert.False(On(20, TeachingDay.Wednesday));
        Assert.All(new[] { 20, 21, 22 }, ta => Assert.False(On(ta, TeachingDay.Saturday), $"TA {ta} works on Saturday"));
    }

    // 10 ─ a request that cannot be met is explained, not applied
    [Fact]
    public void A_day_off_that_leaves_no_possible_time_is_a_blocker_that_names_the_day_off()
    {
        var staff = new[] { Person(10, "Dr A", AvailabilityStatus.Confirmed, TeachingDay.Monday), Person(11, "Dr B"), Person(12, "Dr C"), Person(20, "TA One"), Person(21, "TA Two"), Person(22, "TA Three") };
        var cfg = new PlannerConfig { Iterations = 200, TimeLimitMs = 4000, CandidateCount = 1, StaffOffDays = [new StaffOff(10, TeachingDay.Monday)] };
        var result = TimetablePlanner.Generate(Problem(Week(3), cfg, staff));   // group 3's first lecture is Dr A's
        Assert.True(result.Blocked);
        Assert.Empty(result.Candidates);
        var blocker = result.Diagnostics.First(d => d.Code == "NoPossibleTime");
        Assert.Contains("day off", blocker.Message);
    }

    [Fact]
    public void A_level_with_only_a_few_sessions_is_not_forced_onto_days_it_has_no_sessions_for()
    {
        // 3 sessions cannot fill 4 days: the target is the number of sessions, never an invented one
        var p = Problem([Unit("S1", SessionType.Lecture, 10, 3), Unit("S2", SessionType.Lecture, 11, 3), Unit("S3", SessionType.Lab, 20, 3)]);
        var c = Run(p);
        Assert.InRange(DaysOf(p, c, 3).Count, 1, 3);
        Assert.True(c.Metrics.Components.All(x => x.Name != "Working days of each group" || x.Penalty == 0));
    }

    // 15 ─ Business and Business Technology decide on their own
    [Fact]
    public void Business_and_Business_Technology_have_independent_holidays_and_requests()
    {
        var staff = new[]
        {
            Person(10, "Dr A", AvailabilityStatus.Confirmed, SunToThu), Person(11, "Dr B", AvailabilityStatus.Confirmed, SatToWed), Person(12, "Dr C"),
            Person(20, "TA One"), Person(21, "TA Two"), Person(22, "TA Three"),
        };
        // BT Level 4 is taught by Dr A (no Saturday), Business Level 4 by Dr B (no Thursday)
        var units = new List<PlanUnit>();
        for (var i = 0; i < 4; i++) units.Add(Unit($"BT{i}", i % 2 == 0 ? SessionType.Lecture : SessionType.Lab, i % 2 == 0 ? 10 : 20, 3));
        for (var i = 0; i < 4; i++) units.Add(Unit($"BZ{i}", i % 2 == 0 ? SessionType.Lecture : SessionType.Lab, i % 2 == 0 ? 11 : 21, 5));
        var cfg = new PlannerConfig { Iterations = 500, TimeLimitMs = 6000, CandidateCount = 1, LevelOffDays = [new LevelOff(4, [Bt], TeachingDay.Wednesday)] };
        var p = Problem(units, cfg, staff);
        Assert.Equal(TeachingDay.Saturday, p.Policy.Groups[3].Weekend);     // BT: its doctor cannot come on Saturday
        Assert.Equal(TeachingDay.Thursday, p.Policy.Groups[5].Weekend);     // Business: its doctor cannot come on Thursday
        Assert.Equal(TeachingDay.Wednesday, p.Policy.Groups[3].ExtraOff);   // the request named BT only
        Assert.NotEqual(TeachingDay.Wednesday, p.Policy.Groups[5].ExtraOff);  // so Business keeps its own choice
        var c = Run(p);
        Assert.DoesNotContain(TeachingDay.Wednesday, DaysOf(p, c, 3));
    }

    [Fact]
    public void Without_a_reason_the_holiday_alternates_by_level_and_a_preference_overrides_it()
    {
        var p = Problem(Week(1, 6));
        Assert.Equal(TeachingDay.Saturday, p.Policy.Groups[1].Weekend);   // level 1
        Assert.Equal(TeachingDay.Thursday, p.Policy.Groups[6].Weekend);   // level 2
        var thursday = Problem(Week(1, 6), new PlannerConfig { PreferredWeekend = TeachingDay.Thursday });
        Assert.Equal(TeachingDay.Thursday, thursday.Policy.Groups[1].Weekend);
        Assert.Equal(TeachingDay.Thursday, thursday.Policy.Groups[6].Weekend);
        var own = Problem(Week(1, 2), new PlannerConfig { GroupWeekends = [new GroupWeekend(2, TeachingDay.Thursday)] });
        Assert.Equal(TeachingDay.Saturday, own.Policy.Groups[1].Weekend);
        Assert.Equal(TeachingDay.Thursday, own.Policy.Groups[2].Weekend);
    }

    [Fact]
    public void The_college_rules_can_be_left_out_of_a_run_that_does_not_want_them()
    {
        var p = Problem(Week(3), new PlannerConfig { EnforceCollegeDays = false, Iterations = 100, TimeLimitMs = 3000, CandidateCount = 1 });
        Assert.Empty(p.Policy.Groups);
    }

    [Fact]
    public void Soft_requests_cost_score_only_and_the_chat_ones_are_counted()
    {
        var cfg = new PlannerConfig { Iterations = 300, TimeLimitMs = 4000, CandidateCount = 1, AlignTasByCourse = true, SpreadSessions = [new SpreadRule(1, [], SessionType.Lab)], LateSessions = new SoftRule { Enabled = true, Weight = 5, Target = 5 }, StaffMaxDays = [new StaffMaxDays(10, 2)] };
        var c = Run(Problem(Week(1, 2), cfg));
        Assert.Contains(c.Metrics.Components, x => x.Name == "TAs of a course on the same days");
        Assert.Contains(c.Metrics.Components, x => x.Name == "Sessions of a level on different days");
        Assert.Contains(c.Metrics.Components, x => x.Name == "Late sessions");
        Assert.Contains(c.Metrics.Components, x => x.Name == "Requested days for teachers");
    }
}
