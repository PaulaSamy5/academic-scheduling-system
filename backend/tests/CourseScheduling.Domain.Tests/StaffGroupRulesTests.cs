using CourseScheduling.Domain;

namespace CourseScheduling.Domain.Tests;

public class StaffGroupRulesTests
{
    private const TeachingComponents Tut = TeachingComponents.Tutorial;
    private const TeachingComponents Lab = TeachingComponents.Lab;

    private static StaffGroupLink Ta(int id, TeachingComponents c, params int[] groups) =>
        new(id, $"TA{id}", StaffRole.TeachingAssistant, c, true, groups);

    private static StaffGroupLink Doc(int id, params int[] groups) =>
        new(id, $"Dr{id}", StaffRole.Doctor, TeachingComponents.Lecture, true, groups);

    private static string Name(int id) => $"G{id}";

    [Fact]
    public void A_TA_and_a_doctor_can_each_have_several_groups()
    {
        Assert.Null(StaffGroupRules.Validate([Ta(1, Lab, 10, 11, 12), Doc(2, 10, 11, 12)], Name));
    }

    [Fact]
    public void Two_TAs_with_several_groups_each_are_fine_while_their_groups_differ()
    {
        Assert.Null(StaffGroupRules.Validate([Ta(1, Lab, 10, 11), Ta(2, Lab, 12, 13)], Name));
        Assert.NotNull(StaffGroupRules.Validate([Ta(1, Lab, 10, 11), Ta(2, Lab, 11, 13)], Name));
    }

    [Fact]
    public void The_same_group_twice_for_one_TA_is_one_group()
    {
        Assert.Null(StaffGroupRules.Validate([Ta(1, Lab, 10, 10)], Name));
    }

    [Fact]
    public void Two_TAs_of_the_same_component_cannot_share_a_group()
    {
        var error = StaffGroupRules.Validate([Ta(1, Lab, 10), Ta(2, Lab, 10)], Name);
        Assert.NotNull(error);
        Assert.Contains("G10 already has a TA (TA2)", error);
    }

    [Fact]
    public void A_Tutorial_TA_and_a_Lab_TA_can_share_a_group()
    {
        Assert.Null(StaffGroupRules.Validate([Ta(1, Tut, 10), Ta(2, Lab, 10)], Name));
    }

    [Fact]
    public void A_TA_covering_both_clashes_with_either_single_component_TA()
    {
        Assert.NotNull(StaffGroupRules.Validate([Ta(1, Tut | Lab, 10), Ta(2, Lab, 10)], Name));
    }

    [Fact]
    public void Several_doctors_may_share_a_group()
    {
        Assert.Null(StaffGroupRules.Validate([Doc(1, 10), Doc(2, 10)], Name));
    }

    // ── Who becomes the staff of a Session ─────────────────────────────────

    private static List<(int, StaffGroupLink)> Team(params StaffGroupLink[] people) => people.Select(p => (p.StaffId * 100, p)).ToList();

    [Fact]
    public void A_lab_for_a_group_gets_that_groups_lab_TA()
    {
        var team = Team(Ta(1, Lab, 10), Ta(2, Lab, 11), Doc(3, 10, 11));
        Assert.Equal([100], StaffGroupRules.StaffForSession(team, SessionType.Lab, [10]));
    }

    [Fact]
    public void A_lecture_for_several_groups_gets_every_linked_doctor_once()
    {
        var team = Team(Doc(1, 10), Doc(2, 11), Doc(3, 12), Ta(4, Tut, 10));
        Assert.Equal([100, 200], StaffGroupRules.StaffForSession(team, SessionType.Lecture, [10, 11]));
    }

    [Fact]
    public void A_tutorial_does_not_get_a_lab_only_TA()
    {
        Assert.Empty(StaffGroupRules.StaffForSession(Team(Ta(1, Lab, 10)), SessionType.Tutorial, [10]));
    }

    [Fact]
    public void An_inactive_person_is_never_picked()
    {
        var gone = Ta(1, Lab, 10) with { IsActive = false };
        Assert.Empty(StaffGroupRules.StaffForSession(Team(gone), SessionType.Lab, [10]));
    }

    [Fact]
    public void No_groups_or_no_link_means_nobody_is_picked()
    {
        var team = Team(Ta(1, Lab, 10));
        Assert.Empty(StaffGroupRules.StaffForSession(team, SessionType.Lab, []));
        Assert.Empty(StaffGroupRules.StaffForSession(team, SessionType.Lab, [99]));
    }
}
