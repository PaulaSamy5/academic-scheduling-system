using CourseScheduling.Domain;

namespace CourseScheduling.Domain.Tests;

/// <summary>
/// What bringing wanted people into one offering does. The same rules serve saving a course's yearly staff into the selected term's
/// offering, a new offering's defaults, and reusing an earlier term's staff.
/// </summary>
public class OfferingStaffPlannerTests
{
    private const TeachingComponents Lec = TeachingComponents.Lecture;
    private const TeachingComponents Tut = TeachingComponents.Tutorial;
    private const TeachingComponents Lab = TeachingComponents.Lab;
    private const TeachingComponents LecTut = Lec | Tut;
    private const TeachingComponents LecLab = Lec | Lab;
    private const TeachingComponents All = Lec | Tut | Lab;

    private static WantedStaff Doctor(int id, string name, bool primary = false, bool active = true) =>
        new(id, name, StaffRole.Doctor, StaffRole.Doctor, active, primary, Lec);

    private static WantedStaff Ta(int id, string name, TeachingComponents comps, bool active = true) =>
        new(id, name, StaffRole.TeachingAssistant, StaffRole.TeachingAssistant, active, false, comps);

    private static PresentStaff HereDoctor(int id, string name, bool primary) => new(id, name, StaffRole.Doctor, primary, Lec);
    private static PresentStaff HereTa(int id, string name, TeachingComponents comps) => new(id, name, StaffRole.TeachingAssistant, false, comps);

    // ── Saving staff into the selected term's offering: only the missing people are added ───────────

    [Fact]
    public void Missing_people_are_added_with_what_they_teach_and_the_primary_Doctor_is_kept()
    {
        var plan = OfferingStaffPlanner.Plan([Doctor(1, "Idwa Doctor", primary: true), Ta(2, "Idwaa", Tut)], [], LecTut);

        Assert.Equal([(1, StaffRole.Doctor, true, Lec), (2, StaffRole.TeachingAssistant, false, Tut)], plan.ToAdd.Select(a => (a.StaffId, a.Role, a.IsPrimary, a.Components)));
        Assert.Empty(plan.Skipped);
        Assert.Empty(plan.Differs);
    }

    [Fact]
    public void People_already_on_the_offering_are_never_added_again_or_changed()
    {
        var plan = OfferingStaffPlanner.Plan([Doctor(1, "Sara", primary: true), Ta(2, "Ezz", Tut), Ta(3, "Ola", Tut)], [HereDoctor(1, "Sara", true), HereTa(2, "Ezz", Tut)], LecTut);

        Assert.Equal([3], plan.ToAdd.Select(a => a.StaffId));
        Assert.Equal(["Sara", "Ezz"], plan.AlreadyThere.OrderByDescending(x => x == "Sara"));
    }

    [Fact]
    public void A_deliberate_difference_on_the_offering_is_reported_and_left_alone()
    {
        // The offering has Ezz teaching both; the yearly staff say Tutorial. That is a choice made on the offering: nothing is added or changed.
        var plan = OfferingStaffPlanner.Plan([Ta(2, "Ezz", Tut)], [HereTa(2, "Ezz", Tut | Lab)], All);

        Assert.Empty(plan.ToAdd);
        var d = Assert.Single(plan.Differs);
        Assert.Equal((2, Tut | Lab, Tut), (d.StaffId, d.Present, d.Wanted));
    }

    [Fact]
    public void Running_the_same_plan_after_the_additions_finds_nothing_left_to_add()
    {
        var wanted = new[] { Doctor(1, "Sara", primary: true), Ta(2, "Ezz", Tut), Ta(3, "Ola", Tut) };
        var first = OfferingStaffPlanner.Plan(wanted, [], LecTut);
        var now = first.ToAdd.Select(a => new PresentStaff(a.StaffId, a.FullName, a.Role, a.IsPrimary, a.Components)).ToList();

        var second = OfferingStaffPlanner.Plan(wanted, now, LecTut);

        Assert.Empty(second.ToAdd);
        Assert.Empty(second.Differs);
        Assert.Equal(3, second.AlreadyThere.Count);
    }

    [Fact]
    public void An_inactive_person_is_never_added_and_is_reported()
    {
        var plan = OfferingStaffPlanner.Plan([Doctor(1, "Retired", primary: true, active: false), Ta(2, "Away", Tut, active: false), Ta(3, "Ola", Tut)], [], LecTut);

        Assert.Equal([3], plan.ToAdd.Select(a => a.StaffId));
        Assert.Equal([1, 2], plan.Skipped.Select(s => s.StaffId).Order());
        Assert.All(plan.Skipped, s => Assert.Contains("inactive", s.Reason));
    }

    // ── Components the course does not (or no longer does) support ─────────────────────────────────

    [Fact]
    public void A_component_the_course_does_not_have_is_never_copied()
    {
        // Saved with Tutorial + Lab; the course is Lecture + Lab. Only the Lab is added.
        var plan = OfferingStaffPlanner.Plan([Ta(2, "Omar", Tut | Lab)], [], LecLab);

        var add = Assert.Single(plan.ToAdd);
        Assert.Equal(Lab, add.Components);
        Assert.Empty(plan.Skipped);
    }

    [Fact]
    public void A_TA_with_no_component_left_is_skipped_and_reported_never_added_on_a_guess()
    {
        // BUA 305: Omar is saved with only Tutorial; the course is Lecture + Lab. He must not become "every component the course has".
        var plan = OfferingStaffPlanner.Plan([Ta(2, "Omar Khorshed", Tut), Ta(3, "Ola", Lab)], [], LecLab);

        Assert.Equal([3], plan.ToAdd.Select(a => a.StaffId));
        var skip = Assert.Single(plan.Skipped);
        Assert.Equal(2, skip.StaffId);
        Assert.Contains("no component left on this course", skip.Reason);
        Assert.Contains("Tutorial / Section", skip.Reason);
    }

    [Fact]
    public void A_course_that_lost_every_TA_component_adds_no_TA_at_all()
    {
        var plan = OfferingStaffPlanner.Plan([Doctor(1, "Sara", primary: true), Ta(2, "Ezz", Tut | Lab)], [], Lec);

        Assert.Equal([1], plan.ToAdd.Select(a => a.StaffId));
        Assert.Single(plan.Skipped);
    }

    [Fact]
    public void A_course_with_every_component_keeps_whatever_the_TA_was_saved_with()
    {
        var plan = OfferingStaffPlanner.Plan([Ta(2, "Ezz", Tut | Lab), Ta(3, "Ola", Lab)], [], All);

        Assert.Equal([Tut | Lab, Lab], plan.ToAdd.OrderBy(a => a.StaffId).Select(a => a.Components));
    }

    [Fact]
    public void A_person_whose_role_changed_gets_the_new_roles_defaults_not_a_stale_mask()
    {
        // A Doctor who is now a TA: the old Lecture mask is meaningless, so they get what the course's TA components are.
        var nowTa = new WantedStaff(5, "Switched", StaffRole.Doctor, StaffRole.TeachingAssistant, true, false, Lec);
        var nowDoctor = new WantedStaff(6, "Promoted", StaffRole.TeachingAssistant, StaffRole.Doctor, true, false, Tut);

        var plan = OfferingStaffPlanner.Plan([nowTa, nowDoctor], [], LecLab);

        Assert.Equal([(5, StaffRole.TeachingAssistant, Lab), (6, StaffRole.Doctor, Lec)], plan.ToAdd.OrderBy(a => a.StaffId).Select(a => (a.StaffId, a.Role, a.Components)));
    }

    // ── The primary Doctor ───────────────────────────────────────────────────────────────────────

    [Fact]
    public void An_existing_primary_Doctor_is_never_displaced_by_a_new_one()
    {
        var plan = OfferingStaffPlanner.Plan([Doctor(2, "New", primary: true)], [HereDoctor(1, "Old", true)], Lec);

        var add = Assert.Single(plan.ToAdd);
        Assert.False(add.IsPrimary);
    }

    [Fact]
    public void With_no_Doctor_yet_the_wanted_primary_is_the_primary()
    {
        var plan = OfferingStaffPlanner.Plan([Doctor(1, "A"), Doctor(2, "B", primary: true), Doctor(3, "C")], [], Lec);

        Assert.Equal([2], plan.ToAdd.Where(a => a.IsPrimary).Select(a => a.StaffId));
    }

    [Fact]
    public void With_no_Doctor_yet_and_no_primary_named_no_Doctor_is_made_primary()
    {
        var plan = OfferingStaffPlanner.Plan([Doctor(1, "A"), Doctor(2, "B")], [], Lec);

        Assert.Equal(2, plan.ToAdd.Count);
        Assert.DoesNotContain(plan.ToAdd, a => a.IsPrimary);
    }

    [Fact]
    public void A_single_new_Doctor_with_no_primary_named_is_not_made_primary()
    {
        var plan = OfferingStaffPlanner.Plan([Doctor(1, "A")], [], Lec);

        Assert.DoesNotContain(plan.ToAdd, a => a.IsPrimary);
    }

    [Fact]
    public void An_offering_that_already_has_a_Doctor_but_no_primary_does_not_get_one_chosen_for_it()
    {
        var plan = OfferingStaffPlanner.Plan([Doctor(2, "New")], [HereDoctor(1, "Old", false)], Lec);

        Assert.DoesNotContain(plan.ToAdd, a => a.IsPrimary);
    }

    [Fact]
    public void The_result_does_not_depend_on_the_order_the_wanted_people_are_listed_in()
    {
        var a = OfferingStaffPlanner.Plan([Ta(3, "Ola", Tut), Doctor(1, "Sara", primary: true), Ta(2, "Ezz", Tut)], [], LecTut);
        var b = OfferingStaffPlanner.Plan([Ta(2, "Ezz", Tut), Ta(3, "Ola", Tut), Doctor(1, "Sara", primary: true)], [], LecTut);

        Assert.Equal(a.ToAdd, b.ToAdd);
    }
}
