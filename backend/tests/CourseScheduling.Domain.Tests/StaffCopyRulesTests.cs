using CourseScheduling.Domain;

namespace CourseScheduling.Domain.Tests;

public class StaffCopyRulesTests
{
    private const TeachingComponents Tut = TeachingComponents.Tutorial;
    private const TeachingComponents Lab = TeachingComponents.Lab;
    private const TeachingComponents Both = TeachingComponents.Tutorial | TeachingComponents.Lab;
    private const TeachingComponents CourseBoth = TeachingComponents.Lecture | Both;

    private static AssignedPerson Doc(int id, bool primary = false, bool active = true) =>
        new(id, StaffRole.Doctor, StaffRole.Doctor, primary, TeachingComponents.Lecture, active);

    private static AssignedPerson Ta(int id, TeachingComponents comps, bool active = true) =>
        new(id, StaffRole.TeachingAssistant, StaffRole.TeachingAssistant, false, comps, active);

    private static CopySide Side(params AssignedPerson[] people) => new(people);

    private static CopyPlan Plan(CopySide source, CopySide target, TeachingComponents course = CourseBoth) => StaffCopyRules.Plan(source, target, course);

    [Fact]
    public void An_empty_target_gets_the_whole_assignment()
    {
        var p = Plan(Side(Doc(1, true), Ta(10, Lab)), Side());
        Assert.Equal(CopyStatus.New, p.Status);
        Assert.Equal(2, p.AfterOverwrite!.Count);
        Assert.Equal(p.AfterOverwrite, p.AfterFill);
    }

    [Fact]
    public void An_identical_target_is_the_same_even_in_a_different_order()
    {
        var p = Plan(Side(Doc(1, true), Ta(10, Lab), Ta(11, Tut)), Side(Ta(11, Tut), Doc(1, true), Ta(10, Lab)));
        Assert.Equal(CopyStatus.Same, p.Status);
        Assert.Null(p.AfterFill);
        Assert.Null(p.AfterOverwrite);
    }

    [Fact]
    public void A_target_with_only_some_of_the_people_is_an_update_listing_who_is_missing()
    {
        var p = Plan(Side(Doc(1, true), Ta(10, Lab), Ta(11, Tut)), Side(Doc(1, true), Ta(10, Lab)));
        Assert.Equal(CopyStatus.Update, p.Status);
        Assert.Equal([11], p.Missing.Select(m => m.StaffId));
        Assert.Empty(p.Differs);
        Assert.Empty(p.Extra);
        Assert.Equal([1, 10, 11], p.AfterFill!.Select(x => x.StaffId).OrderBy(x => x));
    }

    [Fact]
    public void Fill_keeps_a_conflicting_existing_person_exactly_as_they_are()
    {
        // Same TA, different component: a conflict. Fill must not change it; only the missing person is added.
        var p = Plan(Side(Doc(1, true), Ta(10, Lab), Ta(11, Tut)), Side(Doc(1, true), Ta(10, Tut)));
        Assert.Single(p.Differs);
        Assert.Equal(Tut, p.AfterFill!.Single(x => x.StaffId == 10).Components);
        Assert.Contains(p.AfterFill!, x => x.StaffId == 11);
        // Overwrite is exactly the source.
        Assert.Equal(Lab, p.AfterOverwrite!.Single(x => x.StaffId == 10).Components);
        Assert.DoesNotContain(p.AfterOverwrite!, x => x.StaffId == 99);
    }

    [Fact]
    public void A_conflict_alone_gives_fill_nothing_to_do_but_overwrite_something()
    {
        var p = Plan(Side(Doc(1, true), Ta(10, Lab)), Side(Doc(1, true), Ta(10, Tut)));
        Assert.Equal(CopyStatus.Update, p.Status);
        Assert.Null(p.AfterFill);
        Assert.NotNull(p.AfterOverwrite);
    }

    [Fact]
    public void People_only_the_target_has_are_reported_as_extra_and_kept_by_fill()
    {
        var p = Plan(Side(Doc(1, true)), Side(Doc(1, true), Ta(10, Both)));
        Assert.Equal(CopyStatus.Update, p.Status);
        Assert.Equal([10], p.Extra.Select(e => e.StaffId));
        Assert.Null(p.AfterFill);                  // nothing missing to add
        Assert.Single(p.AfterOverwrite!);          // overwrite would drop the extra TA
    }

    [Fact]
    public void A_different_primary_is_a_difference_and_fill_never_displaces_the_targets_primary()
    {
        var p = Plan(Side(Doc(1, true), Doc(2)), Side(Doc(2, true)));
        Assert.Equal(CopyStatus.Update, p.Status);
        Assert.Equal([1], p.Missing.Select(m => m.StaffId));
        Assert.Single(p.Differs);
        var filled = p.AfterFill!;
        Assert.Equal([2], filled.Where(x => x.IsPrimary).Select(x => x.StaffId));
        Assert.False(filled.Single(x => x.StaffId == 1).IsPrimary);
    }

    [Fact]
    public void A_Doctor_added_to_a_target_with_no_Doctor_becomes_primary()
    {
        var p = Plan(Side(Doc(1, true), Ta(10, Lab)), Side(Ta(10, Lab)));
        Assert.True(p.AfterFill!.Single(x => x.StaffId == 1).IsPrimary);
    }

    [Fact]
    public void A_source_that_needs_review_is_never_copied()
    {
        var p = Plan(new CopySide([Doc(1)], "3 Doctors and none is marked primary."), Side());
        Assert.Equal(CopyStatus.Review, p.Status);
        Assert.Null(p.AfterFill);
        Assert.Null(p.AfterOverwrite);
        Assert.Contains("none is marked", p.ReviewReason);
    }

    [Fact]
    public void A_target_that_needs_review_blocks_fill_but_is_never_called_new_or_same()
    {
        var p = Plan(Side(Doc(1, true), Ta(10, Lab)), new CopySide([Doc(1, true)], "A TA's components are not settled."));
        Assert.Equal(CopyStatus.Update, p.Status);
        Assert.Null(p.AfterFill);
        Assert.Contains("not settled", p.FillBlocked);
        Assert.NotNull(p.AfterOverwrite);
    }

    [Fact]
    public void A_target_with_only_unresolved_records_is_still_not_new()
    {
        var p = Plan(Side(Doc(1, true)), new CopySide([], "Nothing is settled."));
        Assert.Equal(CopyStatus.Update, p.Status);
        Assert.Null(p.AfterFill);
    }

    [Fact]
    public void An_inactive_person_is_not_copied_and_is_reported()
    {
        var p = Plan(Side(Doc(1, true), Ta(10, Lab, active: false)), Side());
        Assert.Equal(CopyStatus.New, p.Status);
        Assert.Single(p.AfterOverwrite!);
        Assert.Contains("inactive", p.Skipped.Single().Reason);
    }

    [Fact]
    public void A_TA_whose_component_the_course_lost_is_skipped_and_one_who_keeps_some_is_narrowed()
    {
        var p = Plan(Side(Doc(1, true), Ta(10, Lab), Ta(11, Both)), Side(), TeachingComponents.Lecture | Tut);
        Assert.Equal([10], p.Skipped.Select(s => s.StaffId));
        Assert.Equal(Tut, p.AfterOverwrite!.Single(x => x.StaffId == 11).Components);
    }

    [Fact]
    public void If_the_primary_was_skipped_no_other_Doctor_is_made_primary()
    {
        var p = Plan(Side(Doc(1, true, active: false), Doc(2)), Side());
        Assert.Equal([2], p.AfterOverwrite!.Select(x => x.StaffId));
        Assert.DoesNotContain(p.AfterOverwrite!, x => x.IsPrimary);
    }

    [Fact]
    public void Doctors_with_no_primary_are_copied_with_no_primary()
    {
        var p = Plan(Side(Doc(1), Doc(2), Ta(10, Lab)), Side());
        Assert.Equal(CopyStatus.New, p.Status);
        Assert.DoesNotContain(p.AfterOverwrite!, x => x.IsPrimary);
    }

    [Fact]
    public void Nothing_left_to_copy_is_skipped()
    {
        var p = Plan(Side(Doc(1, true, active: false)), Side());
        Assert.Equal(CopyStatus.Skipped, p.Status);
    }

    [Fact]
    public void A_person_whose_role_changed_gets_the_default_for_the_new_role()
    {
        var was = new AssignedPerson(5, StaffRole.TeachingAssistant, StaffRole.Doctor, false, Lab, true);
        var p = Plan(Side(was), Side());
        var copied = p.AfterOverwrite!.Single();
        Assert.Equal(StaffRole.Doctor, copied.Role);
        Assert.Equal(TeachingComponents.Lecture, copied.Components);
        Assert.False(copied.IsPrimary);   // the person was not primary, and becoming the only Doctor does not make them one
    }
}
