using CourseScheduling.Domain.LectureSplitting;

namespace CourseScheduling.Domain.Tests;

/// <summary>Shared fixtures: Business Technology Level 1 with groups A–P (ids 101–116) in academic year 1, program 2.</summary>
internal static class SplitFixtures
{
    public const int Year = 1, Business = 1, Bt = 2;

    public static SplitGroup G(int id, string name, int program = Bt, int level = 1, string? section = null, int? sectionId = null, int? spec = null, bool archived = false, int year = Year) =>
        new(id, name, section, year, program, level, sectionId, spec, archived);

    /// <summary>A–P as ids 101–116, deliberately returned out of order so the tests prove the order comes from the rules.</summary>
    public static List<SplitGroup> BtLevel1()
    {
        var groups = Enumerable.Range(0, 16).Select(i => G(101 + i, ((char)('A' + i)).ToString())).ToList();
        groups.Reverse();
        return groups;
    }

    public static readonly AudienceTarget BtL1 = new(Bt, null, null, 1);

    public static int[] Ids(int from, int to) => Enumerable.Range(from, to - from + 1).ToArray();

    /// <summary>ECO101's example: A–F, G–K, L–P.</summary>
    public static List<BatchInput> ThreeLectures() =>
    [
        new(null, null, Ids(101, 106)),
        new(null, null, Ids(107, 111)),
        new(null, null, Ids(112, 116)),
    ];
}

public class GroupOrderingTests
{
    [Theory]
    [InlineData("Group 2", "Group 10", -1)]
    [InlineData("Group 10", "Group 2", 1)]
    [InlineData("A", "B", -1)]
    [InlineData("a", "A", 0)]
    [InlineData("Group 02", "Group 2", 0)]
    [InlineData("Group 2", "Group 2b", -1)]
    [InlineData("", "A", -1)]
    [InlineData(null, "A", -1)]
    [InlineData("  A ", "A", 0)]
    [InlineData("L1 G9", "L1 G10", -1)]
    public void Natural_order_compares_digits_by_value_and_ignores_case(string? a, string? b, int expected) =>
        Assert.Equal(expected, GroupOrdering.CompareNatural(a, b));

    [Fact]
    public void Numbered_groups_follow_numeric_order_not_alphabetical()
    {
        var ordered = GroupOrdering.Order(new[] { 1, 10, 2, 11, 3 }.Select(n => SplitFixtures.G(n, $"Group {n}")));
        Assert.Equal([1, 2, 3, 10, 11], ordered.Select(g => g.Id));
    }

    [Fact]
    public void Department_comes_first_then_name()
    {
        var ordered = GroupOrdering.Order(
        [
            SplitFixtures.G(1, "A", section: "Marketing"),
            SplitFixtures.G(2, "B", section: "Accounting"),
            SplitFixtures.G(3, "A", section: "Accounting"),
            SplitFixtures.G(4, "C"),                           // no department sorts first
        ]);
        Assert.Equal([4, 3, 2, 1], ordered.Select(g => g.Id));
    }

    [Fact]
    public void Groups_the_comparison_cannot_tell_apart_fall_back_to_id_so_the_order_is_stable()
    {
        var one = GroupOrdering.Order([SplitFixtures.G(9, "a"), SplitFixtures.G(3, "A")]);
        var two = GroupOrdering.Order([SplitFixtures.G(3, "A"), SplitFixtures.G(9, "a")]);
        Assert.Equal([3, 9], one.Select(g => g.Id));
        Assert.Equal([3, 9], two.Select(g => g.Id));
    }
}

public class AudienceCoverageTests
{
    private static SplitGroup Group(int? program, int? level, int? section = null, int? spec = null) =>
        new(1, "A", null, 1, program, level, section, spec, false);

    [Theory]
    // audience (program, spec, section, level) vs group (program, level, section, spec) -> covered?
    [InlineData(null, null, null, 1, 2, 1, null, null, true)]    // common at level 1 reaches any program
    [InlineData(null, null, null, 1, 2, 2, null, null, false)]   // ...but not another level
    [InlineData(2, null, null, 1, 2, 1, 7, 9, true)]             // program-wide reaches its departments and specializations
    [InlineData(2, null, null, 1, 1, 1, null, null, false)]      // another program
    [InlineData(2, null, 7, 3, 2, 3, 7, null, true)]             // department audience reaches that department
    [InlineData(2, null, 7, 3, 2, 3, 8, null, false)]            // ...not another department
    [InlineData(2, 9, null, 3, 2, 3, 7, 9, true)]                // specialization audience reaches groups tagged with it
    [InlineData(2, 9, null, 3, 2, 3, 7, 10, false)]
    [InlineData(2, null, null, null, 2, 4, null, null, true)]    // an audience with no level reaches every level
    public void Covers_matches_the_rule_the_timetable_always_used(
        int? aProgram, int? aSpec, int? aSection, int? aLevel, int? gProgram, int? gLevel, int? gSection, int? gSpec, bool expected) =>
        Assert.Equal(expected, AudienceCoverage.Covers(new AudienceTarget(aProgram, aSpec, aSection, aLevel), Group(gProgram, gLevel, gSection, gSpec)));

    [Fact]
    public void Eligible_groups_are_this_program_and_level_only_in_group_order()
    {
        var groups = SplitFixtures.BtLevel1();
        var eligible = AudienceCoverage.EligibleGroups([SplitFixtures.BtL1], groups, SplitFixtures.Year, SplitFixtures.Bt, 1);
        Assert.Equal(SplitFixtures.Ids(101, 116), eligible.Select(g => g.Id));
    }

    [Fact]
    public void A_common_audience_gives_each_program_its_own_eligible_list_and_never_mixes_them()
    {
        var groups = SplitFixtures.BtLevel1().Concat(
        [
            SplitFixtures.G(201, "A", SplitFixtures.Business),
            SplitFixtures.G(202, "B", SplitFixtures.Business),
        ]).ToList();
        AudienceTarget[] common = [new(null, null, null, 1)];

        Assert.Equal([201, 202], AudienceCoverage.EligibleGroups(common, groups, SplitFixtures.Year, SplitFixtures.Business, 1).Select(g => g.Id));
        Assert.Equal(16, AudienceCoverage.EligibleGroups(common, groups, SplitFixtures.Year, SplitFixtures.Bt, 1).Count);
    }

    [Fact]
    public void Archived_groups_other_years_other_levels_and_uncovered_groups_are_not_eligible()
    {
        var groups = new[]
        {
            SplitFixtures.G(1, "A"),
            SplitFixtures.G(2, "B", archived: true),
            SplitFixtures.G(3, "C", year: 2),
            SplitFixtures.G(4, "D", level: 2),
            SplitFixtures.G(5, "E", section: "Accounting", sectionId: 7),
        };
        var eligible = AudienceCoverage.EligibleGroups([new AudienceTarget(SplitFixtures.Bt, null, null, 1)], groups, SplitFixtures.Year, SplitFixtures.Bt, 1);
        Assert.Equal([1, 5], eligible.Select(g => g.Id));   // E is in a department of the same program and level: program-wide audience reaches it
    }

    [Fact]
    public void A_department_audience_leaves_the_other_departments_out()
    {
        var groups = new[]
        {
            SplitFixtures.G(1, "A", level: 3, section: "Accounting", sectionId: 7),
            SplitFixtures.G(2, "A", level: 3, section: "Marketing", sectionId: 8),
        };
        var eligible = AudienceCoverage.EligibleGroups([new AudienceTarget(SplitFixtures.Bt, null, 7, 3)], groups, SplitFixtures.Year, SplitFixtures.Bt, 3);
        Assert.Equal([1], eligible.Select(g => g.Id));
    }
}

public class LectureSplitRulesTests
{
    private static List<SplitGroup> Eligible() => GroupOrdering.Order(SplitFixtures.BtLevel1());

    private static IReadOnlyList<SplitIssue> Validate(params BatchInput[] batches) => LectureSplitRules.Validate(Eligible(), batches);

    [Fact]
    public void The_example_distribution_is_valid()
    {
        Assert.Empty(LectureSplitRules.Validate(Eligible(), SplitFixtures.ThreeLectures()));
    }

    [Fact]
    public void One_lecture_with_every_group_is_valid()
    {
        Assert.Empty(Validate(new BatchInput(null, null, SplitFixtures.Ids(101, 116))));
    }

    [Fact]
    public void No_batches_is_refused()
    {
        Assert.Equal(SplitIssueCodes.NoBatches, Assert.Single(Validate()).Code);
    }

    [Fact]
    public void Every_eligible_group_must_be_assigned_and_the_missing_ones_are_named()
    {
        var issues = Validate(new BatchInput(null, null, SplitFixtures.Ids(101, 106)), new BatchInput(null, null, SplitFixtures.Ids(107, 111)));
        var missing = issues.Where(i => i.Code == SplitIssueCodes.GroupUnassigned).ToList();
        Assert.Equal(5, missing.Count);
        Assert.Equal(SplitFixtures.Ids(112, 116), missing.Select(i => i.GroupId!.Value));
    }

    [Fact]
    public void A_group_in_two_batches_is_refused_and_both_lectures_are_named()
    {
        var issues = Validate(
            new BatchInput(null, null, SplitFixtures.Ids(101, 108)),
            new BatchInput(null, null, SplitFixtures.Ids(108, 116)));
        var issue = Assert.Single(issues);
        Assert.Equal(SplitIssueCodes.GroupDuplicated, issue.Code);
        Assert.Equal(108, issue.GroupId);
        Assert.Equal(1, issue.BatchIndex);
        Assert.Contains("Lecture 1 and Lecture 2", issue.Message);
    }

    [Fact]
    public void A_group_listed_twice_in_one_batch_is_refused()
    {
        var issues = Validate(new BatchInput(null, null, [..SplitFixtures.Ids(101, 116), 101]));
        Assert.Equal(SplitIssueCodes.GroupDuplicated, Assert.Single(issues).Code);
    }

    [Fact]
    public void An_empty_batch_is_refused()
    {
        var issues = Validate(new BatchInput(null, null, SplitFixtures.Ids(101, 116)), new BatchInput(null, null, []));
        var issue = Assert.Single(issues);
        Assert.Equal(SplitIssueCodes.EmptyBatch, issue.Code);
        Assert.Equal(1, issue.BatchIndex);
    }

    [Fact]
    public void A_group_outside_the_audience_is_refused()
    {
        var issues = Validate(new BatchInput(null, null, [..SplitFixtures.Ids(101, 116), 999]));
        Assert.Equal(SplitIssueCodes.GroupNotEligible, Assert.Single(issues).Code);
    }

    [Fact]
    public void More_batches_than_groups_is_refused()
    {
        var one = LectureSplitRules.Validate([SplitFixtures.G(1, "A")], [new(null, null, [1]), new(null, null, [])]);
        Assert.Contains(one, i => i.Code == SplitIssueCodes.TooManyBatches);
    }

    [Fact]
    public void A_long_label_is_refused_but_a_normal_or_missing_one_is_fine()
    {
        Assert.Empty(Validate(new BatchInput(null, "Morning lecture", SplitFixtures.Ids(101, 116))));
        var issues = Validate(new BatchInput(null, new string('x', 51), SplitFixtures.Ids(101, 116)));
        Assert.Equal(SplitIssueCodes.LabelTooLong, Assert.Single(issues).Code);
    }

    [Fact]
    public void The_same_saved_batch_listed_twice_is_refused()
    {
        var issues = Validate(new BatchInput(5, null, SplitFixtures.Ids(101, 108)), new BatchInput(5, null, SplitFixtures.Ids(109, 116)));
        Assert.Contains(issues, i => i.Code == SplitIssueCodes.BatchDuplicated);
    }

    [Fact]
    public void A_batch_may_mix_departments_when_all_are_eligible()
    {
        var groups = GroupOrdering.Order(
        [
            SplitFixtures.G(1, "A", level: 3, section: "Accounting", sectionId: 7),
            SplitFixtures.G(2, "B", level: 3, section: "Accounting", sectionId: 7),
            SplitFixtures.G(3, "A", level: 3, section: "Marketing", sectionId: 8, spec: 4),
        ]);
        Assert.Empty(LectureSplitRules.Validate(groups, [new(null, null, [1, 2, 3])]));
    }

    // ── ranges ──────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void A_range_runs_by_position_in_the_group_order_inclusive()
    {
        var ids = Eligible().Select(g => g.Id).ToList();
        var range = LectureSplitRules.ExpandRange(ids, 101, 106);
        Assert.True(range.IsValid);
        Assert.Equal(SplitFixtures.Ids(101, 106), range.GroupIds);
        Assert.Equal([105], LectureSplitRules.ExpandRange(ids, 105, 105).GroupIds);
    }

    [Fact]
    public void A_range_follows_the_group_order_even_when_ids_and_names_are_not_in_step()
    {
        // Group 2 has the highest id, yet comes before Group 10 in the order, so "Group 2 → Group 10" is two groups.
        var groups = GroupOrdering.Order([SplitFixtures.G(30, "Group 10"), SplitFixtures.G(20, "Group 3"), SplitFixtures.G(10, "Group 2")]);
        var ids = groups.Select(g => g.Id).ToList();
        Assert.Equal([10, 20, 30], ids);
        Assert.Equal([10, 20, 30], LectureSplitRules.ExpandRange(ids, 10, 30).GroupIds);
    }

    [Fact]
    public void A_range_with_To_before_From_is_an_error_not_swapped()
    {
        var ids = Eligible().Select(g => g.Id).ToList();
        var range = LectureSplitRules.ExpandRange(ids, 110, 104);
        Assert.False(range.IsValid);
        Assert.Equal(RangeError.ToBeforeFrom, range.Error);
        Assert.Empty(range.GroupIds);
    }

    [Fact]
    public void A_range_naming_a_group_that_is_not_listed_is_an_error()
    {
        var ids = Eligible().Select(g => g.Id).ToList();
        Assert.Equal(RangeError.FromNotInList, LectureSplitRules.ExpandRange(ids, 999, 104).Error);
        Assert.Equal(RangeError.ToNotInList, LectureSplitRules.ExpandRange(ids, 101, 999).Error);
    }

    [Fact]
    public void Runs_tell_a_range_from_a_custom_pick()
    {
        var ids = Eligible().Select(g => g.Id).ToList();
        var range = Assert.Single(LectureSplitRules.Runs(ids, SplitFixtures.Ids(101, 106)));
        Assert.Equal(new GroupRun(101, 106, 6), range);

        var custom = LectureSplitRules.Runs(ids, [101, 102, 103, 106, 110, 111]);
        Assert.Equal([new GroupRun(101, 103, 3), new GroupRun(106, 106, 1), new GroupRun(110, 111, 2)], custom);
        Assert.Empty(LectureSplitRules.Runs(ids, []));
    }

    // ── plan health ────────────────────────────────────────────────────────────────────────────────

    private static List<SavedBatch> SavedThree() =>
        SplitFixtures.ThreeLectures().Select((b, i) => new SavedBatch(31 + i, i + 1, b.Label, b.GroupIds)).ToList();

    [Fact]
    public void A_plan_that_still_fits_is_healthy()
    {
        var health = LectureSplitRules.Health(Eligible(), SavedThree());
        Assert.False(health.NeedsAttention);
    }

    [Fact]
    public void A_group_added_later_is_reported_as_unassigned_and_not_placed_anywhere()
    {
        var eligible = GroupOrdering.Order(Eligible().Append(SplitFixtures.G(117, "Q")));
        var health = LectureSplitRules.Health(eligible, SavedThree());
        Assert.True(health.NeedsAttention);
        Assert.Equal([117], health.UnassignedGroupIds);
        Assert.Empty(health.IneligibleGroupIds);
    }

    [Fact]
    public void A_member_that_stops_being_eligible_is_reported_for_example_when_archived()
    {
        var eligible = Eligible().Where(g => g.Id != 108).ToList();
        var health = LectureSplitRules.Health(eligible, SavedThree());
        Assert.True(health.NeedsAttention);
        Assert.Equal([108], health.IneligibleGroupIds);
    }
}

public class LectureSplitImpactTests
{
    private static List<SavedBatch> Saved() =>
        SplitFixtures.ThreeLectures().Select((b, i) => new SavedBatch(31 + i, i + 1, null, b.GroupIds)).ToList();

    /// <summary>The saved plan, re-submitted unchanged (ids kept).</summary>
    private static List<BatchInput> Same() => Saved().Select(b => new BatchInput(b.Id, b.Label, b.GroupIds)).ToList();

    private static OfferingLectureSession Session(int id, int? batch, params int[] groups) => new(id, batch, groups);

    // ── drift ──────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Drift_names_who_attends_without_being_planned_and_who_is_planned_but_absent()
    {
        var drift = LectureSplitImpact.Drift([101, 102, 103], [102, 103, 104]);
        Assert.Equal([104], drift.Added);
        Assert.Equal([101], drift.Removed);
        Assert.True(LectureSplitImpact.Drift([101, 102], [102, 101]).IsNone);
    }

    // ── classifying sessions that are not linked ──────────────────────────────────────────────────

    [Fact]
    public void An_imported_session_of_exactly_one_batch_can_be_linked_when_the_user_chooses()
    {
        var c = Assert.Single(LectureSplitImpact.Classify(SplitFixtures.ThreeLectures(), [Session(1, null, 101, 102, 103, 104, 105, 106)]));
        Assert.Equal(SessionFit.ExactMatch, c.Fit);
        Assert.Equal(0, c.BatchIndex);
        Assert.True(c.CanBeLinked);
    }

    [Fact]
    public void A_session_of_some_of_one_batchs_groups_is_a_partial_match()
    {
        var c = Assert.Single(LectureSplitImpact.Classify(SplitFixtures.ThreeLectures(), [Session(1, null, 107, 108)]));
        Assert.Equal(SessionFit.SubsetOfOneBatch, c.Fit);
        Assert.Equal(1, c.BatchIndex);
        Assert.True(c.CanBeLinked);
    }

    [Fact]
    public void A_session_spanning_several_batches_is_never_linkable_and_names_the_batches_it_touches()
    {
        // The Fall 2026 import merged lectures across cohorts: A–K in one session crosses batch 1 (A–F) and batch 2 (G–K).
        var c = Assert.Single(LectureSplitImpact.Classify(SplitFixtures.ThreeLectures(), [Session(7, null, SplitFixtures.Ids(101, 111))]));
        Assert.Equal(SessionFit.CrossesBatches, c.Fit);
        Assert.Null(c.BatchIndex);
        Assert.Equal([0, 1], c.BatchIndexesTouched);
        Assert.False(c.CanBeLinked);
    }

    [Fact]
    public void A_whole_level_session_with_no_groups_is_reported_not_linked()
    {
        var c = Assert.Single(LectureSplitImpact.Classify(SplitFixtures.ThreeLectures(), [Session(1, null)]));
        Assert.Equal(SessionFit.Groupless, c.Fit);
        Assert.False(c.CanBeLinked);
    }

    [Fact]
    public void A_session_with_a_group_no_batch_contains_is_not_linkable()
    {
        var c = Assert.Single(LectureSplitImpact.Classify(SplitFixtures.ThreeLectures(), [Session(1, null, 101, 999)]));
        Assert.Equal(SessionFit.HasGroupsOutsidePlan, c.Fit);
        Assert.False(c.CanBeLinked);
    }

    [Fact]
    public void Adoption_is_allowed_only_when_all_the_sessions_groups_are_the_batchs()
    {
        Assert.True(LectureSplitImpact.CanAdopt([101, 102], SplitFixtures.Ids(101, 106)));
        Assert.False(LectureSplitImpact.CanAdopt([101, 107], SplitFixtures.Ids(101, 106)));
        Assert.False(LectureSplitImpact.CanAdopt([], SplitFixtures.Ids(101, 106)));
    }

    // ── impact of an edit ─────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Saving_the_plan_unchanged_affects_no_session()
    {
        var impact = LectureSplitImpact.Compute(Saved(), Same(), [Session(1, 31, SplitFixtures.Ids(101, 106)), Session(2, 32, 107, 108)]);
        Assert.All(impact.Batches, b => Assert.Equal(BatchChange.Unchanged, b.Change));
        Assert.All(impact.Sessions, s => Assert.Equal(SessionImpactKind.Unaffected, s.Kind));
        Assert.False(impact.RequiresAcknowledgement);
        Assert.Empty(impact.SessionsNeedingDecision);
    }

    [Fact]
    public void Changing_an_unscheduled_batch_needs_no_confirmation()
    {
        var proposed = Same();
        proposed[1] = proposed[1] with { GroupIds = SplitFixtures.Ids(107, 110) };
        proposed[2] = proposed[2] with { GroupIds = SplitFixtures.Ids(111, 116) };
        var impact = LectureSplitImpact.Compute(Saved(), proposed, []);
        Assert.Equal(BatchChange.Changed, impact.Batches[1].Change);
        Assert.Equal([111], impact.Batches[2].GroupsAdded);
        Assert.Equal([111], impact.Batches[1].GroupsRemoved);
        Assert.False(impact.RequiresAcknowledgement);
    }

    [Fact]
    public void Changing_the_range_of_a_scheduled_batch_leaves_the_session_alone_and_marks_it_as_differing()
    {
        // Lecture 2 was G–K and is scheduled for exactly G–K. The user moves K into Lecture 3.
        var proposed = Same();
        proposed[1] = proposed[1] with { GroupIds = SplitFixtures.Ids(107, 110) };
        proposed[2] = proposed[2] with { GroupIds = SplitFixtures.Ids(111, 116) };
        var impact = LectureSplitImpact.Compute(Saved(), proposed, [Session(2, 32, SplitFixtures.Ids(107, 111))]);

        var s = Assert.Single(impact.Sessions);
        Assert.Equal(SessionImpactKind.NowDiffersFromPlan, s.Kind);
        Assert.True(s.DriftBefore.IsNone);
        Assert.Equal([111], s.DriftAfter!.Added);          // K still attends the session but is no longer planned for it
        Assert.True(impact.RequiresAcknowledgement);
        Assert.Empty(impact.SessionsNeedingDecision);      // it stays linked: nothing to decide, only to confirm
    }

    [Fact]
    public void A_session_that_already_differed_can_become_matching_when_the_plan_is_brought_in_line()
    {
        // The session was adjusted at scheduling time to G–J (planned G–K). The user now changes the plan to G–J as well.
        var proposed = Same();
        proposed[1] = proposed[1] with { GroupIds = SplitFixtures.Ids(107, 110) };
        proposed[2] = proposed[2] with { GroupIds = SplitFixtures.Ids(111, 116) };
        var impact = LectureSplitImpact.Compute(Saved(), proposed, [Session(2, 32, SplitFixtures.Ids(107, 110))]);

        var s = Assert.Single(impact.Sessions);
        Assert.Equal([111], s.DriftBefore.Removed);
        Assert.Equal(SessionImpactKind.NowMatchesPlan, s.Kind);
        Assert.False(impact.RequiresAcknowledgement);
    }

    [Fact]
    public void Removing_a_batch_with_a_session_demands_a_decision_for_that_session()
    {
        var proposed = new List<BatchInput> { Same()[0], new(32, null, SplitFixtures.Ids(107, 116)) };   // Lecture 3 folded into Lecture 2
        var impact = LectureSplitImpact.Compute(Saved(), proposed,
            [Session(3, 33, SplitFixtures.Ids(112, 116)), Session(1, 31, SplitFixtures.Ids(101, 106))]);

        Assert.Contains(impact.Batches, b => b.BatchId == 33 && b.Change == BatchChange.Removed);
        Assert.Equal([3], impact.SessionsNeedingDecision);
        Assert.True(impact.RequiresAcknowledgement);
        Assert.Equal(SessionImpactKind.Unaffected, impact.Sessions.Single(s => s.SessionId == 1).Kind);
    }

    [Fact]
    public void A_removed_batch_without_sessions_needs_no_decision()
    {
        var proposed = new List<BatchInput> { Same()[0], new(32, null, SplitFixtures.Ids(107, 116)) };
        var impact = LectureSplitImpact.Compute(Saved(), proposed, []);
        Assert.Empty(impact.SessionsNeedingDecision);
        Assert.False(impact.RequiresAcknowledgement);
    }

    [Fact]
    public void Resolutions_must_cover_exactly_the_sessions_of_removed_batches()
    {
        var proposed = new List<BatchInput> { Same()[0], new(32, null, SplitFixtures.Ids(107, 116)) };
        var impact = LectureSplitImpact.Compute(Saved(), proposed, [Session(3, 33, SplitFixtures.Ids(112, 116))]);

        Assert.Equal(SplitIssueCodes.RemovalUnresolved, Assert.Single(LectureSplitImpact.CheckResolutions(impact, new Dictionary<int, RemovalAction>())).Code);
        Assert.Empty(LectureSplitImpact.CheckResolutions(impact, new Dictionary<int, RemovalAction> { [3] = RemovalAction.Detach }));
        Assert.Empty(LectureSplitImpact.CheckResolutions(impact, new Dictionary<int, RemovalAction> { [3] = RemovalAction.Delete }));
        var extra = LectureSplitImpact.CheckResolutions(impact, new Dictionary<int, RemovalAction> { [3] = RemovalAction.Detach, [9] = RemovalAction.Delete });
        Assert.Equal(SplitIssueCodes.ResolutionNotNeeded, Assert.Single(extra).Code);
    }

    [Fact]
    public void A_new_batch_is_reported_as_added_and_unlinked_sessions_never_count_as_affected()
    {
        var proposed = new List<BatchInput> { new(31, null, SplitFixtures.Ids(101, 106)), new(null, null, SplitFixtures.Ids(107, 116)) };
        var impact = LectureSplitImpact.Compute(Saved(), proposed, [Session(9, null, SplitFixtures.Ids(101, 116))]);

        Assert.Contains(impact.Batches, b => b.Change == BatchChange.Added && b.NewIndex == 1);
        Assert.Contains(impact.Batches, b => b.BatchId == 32 && b.Change == BatchChange.Removed);
        Assert.Contains(impact.Batches, b => b.BatchId == 33 && b.Change == BatchChange.Removed);
        Assert.Empty(impact.Sessions);                                                  // nothing linked, so nothing affected
        Assert.Equal(SessionFit.CrossesBatches, Assert.Single(impact.UnlinkedSessions).Fit);
        Assert.False(impact.RequiresAcknowledgement);
    }

    [Fact]
    public void Several_sessions_of_one_batch_are_all_reported()
    {
        // A batch with an additional weekly slot (decision 5): both sessions are linked to the same batch.
        var proposed = Same();
        proposed[0] = proposed[0] with { GroupIds = SplitFixtures.Ids(101, 105) };
        proposed[1] = proposed[1] with { GroupIds = SplitFixtures.Ids(106, 111) };
        var impact = LectureSplitImpact.Compute(Saved(), proposed,
            [Session(1, 31, SplitFixtures.Ids(101, 106)), Session(2, 31, SplitFixtures.Ids(101, 106))]);
        Assert.Equal([1, 2], impact.Sessions.Select(s => s.SessionId));
        Assert.All(impact.Sessions, s => Assert.Equal(SessionImpactKind.NowDiffersFromPlan, s.Kind));
    }

    // ── hash ──────────────────────────────────────────────────────────────────────────────────────

    private static string HashFor(IReadOnlyList<OfferingLectureSession> sessions)
    {
        var proposed = Same();
        proposed[1] = proposed[1] with { GroupIds = SplitFixtures.Ids(107, 110) };
        proposed[2] = proposed[2] with { GroupIds = SplitFixtures.Ids(111, 116) };
        return LectureSplitImpact.Compute(Saved(), proposed, sessions).Hash;
    }

    [Fact]
    public void The_hash_is_stable_for_the_same_impact_whatever_the_input_order()
    {
        var a = HashFor([Session(2, 32, SplitFixtures.Ids(107, 111)), Session(3, 33, SplitFixtures.Ids(112, 116))]);
        var b = HashFor([Session(3, 33, SplitFixtures.Ids(112, 116)), Session(2, 32, SplitFixtures.Ids(107, 111))]);
        Assert.Equal(a, b);
        Assert.Equal(24, a.Length);
    }

    [Fact]
    public void The_hash_changes_when_a_session_changed_after_the_preview()
    {
        var before = HashFor([Session(2, 32, SplitFixtures.Ids(107, 111))]);
        var after = HashFor([Session(2, 32, SplitFixtures.Ids(107, 110))]);   // someone edited the session's groups in between
        Assert.NotEqual(before, after);
    }

    [Fact]
    public void The_hash_changes_when_the_proposal_changes()
    {
        var first = LectureSplitImpact.Compute(Saved(), Same(), []).Hash;
        var changed = Same();
        changed[0] = changed[0] with { GroupIds = SplitFixtures.Ids(101, 105) };
        changed[1] = changed[1] with { GroupIds = SplitFixtures.Ids(106, 111) };
        Assert.NotEqual(first, LectureSplitImpact.Compute(Saved(), changed, []).Hash);
    }
}
