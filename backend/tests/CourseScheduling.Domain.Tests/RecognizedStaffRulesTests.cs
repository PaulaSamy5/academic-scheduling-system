using CourseScheduling.Domain;

namespace CourseScheduling.Domain.Tests;

public class RecognizedStaffRulesTests
{
    private const TeachingComponents Tut = TeachingComponents.Tutorial;
    private const TeachingComponents Lab = TeachingComponents.Lab;
    private const TeachingComponents Both = TeachingComponents.Tutorial | TeachingComponents.Lab;
    private const TeachingComponents LecBoth = TeachingComponents.Lecture | Both;
    private const TeachingComponents LecLab = TeachingComponents.Lecture | Lab;
    private const TeachingComponents LecTut = TeachingComponents.Lecture | Tut;
    private const TeachingComponents LecOnly = TeachingComponents.Lecture;

    private static OfferingStaffFact Doc(int id, bool primary = false, bool active = true) => new(id, StaffRole.Doctor, primary, TeachingComponents.Lecture, active);
    private static OfferingStaffFact Ta(int id, TeachingComponents stored = Both, bool active = true) => new(id, StaffRole.TeachingAssistant, false, stored, active);

    private static CourseStaffFacts Facts(TeachingComponents course, OfferingStaffFact[] staff, params (int Id, TeachingComponents Taught)[] taught) =>
        new(course, staff, taught.ToDictionary(t => t.Id, t => t.Taught));

    private static RecognizedEntry Entry(RecognizedResult r, int id) => r.Entries.Single(e => e.StaffId == id);

    // ── Doctors and the primary ─────────────────────────────────────────────

    [Fact]
    public void A_single_Doctor_no_offering_marks_primary_is_not_made_primary()
    {
        var r = RecognizedStaffRules.Recognize(Facts(LecOnly, [Doc(1)]));
        Assert.True(r.Ready);
        Assert.False(Entry(r, 1).IsPrimary);   // the primary is optional: nobody is picked for the person
    }

    [Fact]
    public void The_Doctor_an_offering_marks_primary_is_the_primary()
    {
        var r = RecognizedStaffRules.Recognize(Facts(LecOnly, [Doc(1), Doc(2, primary: true), Doc(3)]));
        Assert.True(r.Ready);
        Assert.Equal([2], r.Entries.Where(e => e.IsPrimary).Select(e => e.StaffId));
    }

    [Fact]
    public void Several_Doctors_and_none_marked_is_settled_with_no_primary()
    {
        var r = RecognizedStaffRules.Recognize(Facts(LecOnly, [Doc(1), Doc(2), Doc(3)]));
        Assert.True(r.Ready);                                 // no primary is a valid state, not something to review
        Assert.Null(r.PrimaryCandidates);
        Assert.Null(r.PrimaryReason);
        Assert.DoesNotContain(r.Entries, e => e.IsPrimary);   // nothing was guessed
        Assert.Equal(3, r.Entries.Count);
        Assert.All(r.Entries, e => Assert.True(e.Resolved));
    }

    [Fact]
    public void Different_primaries_in_different_offerings_are_not_settled_either()
    {
        var r = RecognizedStaffRules.Recognize(Facts(LecOnly, [Doc(1, primary: true), Doc(2, primary: true)]));
        Assert.False(r.Ready);
        Assert.Equal([1, 2], r.PrimaryCandidates!.OrderBy(x => x));
        Assert.Contains("different primary", r.PrimaryReason);
    }

    [Fact]
    public void The_same_Doctor_on_two_offerings_is_one_entry()
    {
        var r = RecognizedStaffRules.Recognize(Facts(LecOnly, [Doc(1, primary: true), Doc(1, primary: true)]));
        Assert.Single(r.Entries);
        Assert.True(r.Ready);
    }

    // ── TA components ──────────────────────────────────────────────────────

    [Fact]
    public void A_TA_scheduled_only_for_Labs_is_a_Lab_TA()
    {
        var r = RecognizedStaffRules.Recognize(Facts(LecBoth, [Doc(1), Ta(10)], (10, Lab)));
        Assert.Equal(Lab, Entry(r, 10).Components);
        Assert.Equal(ComponentEvidence.Sessions, Entry(r, 10).Evidence);
        Assert.True(r.Ready);
    }

    [Fact]
    public void A_TA_scheduled_only_for_Tutorials_is_a_Tutorial_TA()
    {
        var r = RecognizedStaffRules.Recognize(Facts(LecBoth, [Doc(1), Ta(10)], (10, Tut)));
        Assert.Equal(Tut, Entry(r, 10).Components);
    }

    [Fact]
    public void A_TA_scheduled_for_both_is_a_TA_for_both()
    {
        var r = RecognizedStaffRules.Recognize(Facts(LecBoth, [Ta(10)], (10, Both)));
        Assert.Equal(Both, Entry(r, 10).Components);
    }

    [Fact]
    public void The_default_Tutorial_plus_Lab_alone_proves_nothing_so_a_TA_with_no_sessions_is_unresolved()
    {
        var r = RecognizedStaffRules.Recognize(Facts(LecBoth, [Doc(1), Ta(10)]));
        var e = Entry(r, 10);
        Assert.False(e.Resolved);
        Assert.Null(e.Suggested);                 // no suggestion: there is nothing to base one on
        Assert.Equal(TeachingComponents.None, e.Components);
        Assert.Contains("No session shows", e.Reason);
        Assert.False(r.Ready);
    }

    [Theory]
    [InlineData(3, 2)]   // Lecture + Tutorial course: the only choice is Tutorial
    [InlineData(5, 4)]   // Lecture + Lab course: the only choice is Lab
    public void On_a_course_with_one_non_lecture_component_there_is_nothing_to_choose(int courseMask, int expected)
    {
        var r = RecognizedStaffRules.Recognize(Facts((TeachingComponents)courseMask, [Ta(10)]));
        Assert.Equal((TeachingComponents)expected, Entry(r, 10).Components);
        Assert.Equal(ComponentEvidence.CourseHasOne, Entry(r, 10).Evidence);
        Assert.True(r.Ready);
    }

    [Fact]
    public void A_recorded_non_default_choice_is_used()
    {
        var r = RecognizedStaffRules.Recognize(Facts(LecBoth, [Ta(10, stored: Lab)]));
        Assert.Equal(Lab, Entry(r, 10).Components);
        Assert.Equal(ComponentEvidence.Recorded, Entry(r, 10).Evidence);
    }

    [Fact]
    public void A_recorded_choice_that_contradicts_the_sessions_is_flagged_not_resolved()
    {
        var r = RecognizedStaffRules.Recognize(Facts(LecBoth, [Ta(10, stored: Tut)], (10, Lab)));
        var e = Entry(r, 10);
        Assert.False(e.Resolved);
        Assert.Equal(Both, e.Suggested);
        Assert.Contains("does not match", e.Reason);
    }

    [Fact]
    public void A_TA_on_a_Lecture_only_course_cannot_be_tied_to_a_component()
    {
        var r = RecognizedStaffRules.Recognize(Facts(LecOnly, [Doc(1), Ta(10)]));
        Assert.False(Entry(r, 10).Resolved);
        Assert.Contains("no Tutorial / Section or Lab", Entry(r, 10).Reason);
    }

    [Fact]
    public void A_TA_scheduled_for_a_component_the_course_no_longer_has_is_flagged()
    {
        var r = RecognizedStaffRules.Recognize(Facts(LecTut, [Ta(10)], (10, Both)));
        var e = Entry(r, 10);
        Assert.False(e.Resolved);
        Assert.Equal(Tut, e.Suggested);
        Assert.Contains("no longer has", e.Reason);
    }

    [Fact]
    public void The_same_TA_on_two_offerings_is_one_entry_and_their_sessions_are_combined()
    {
        var r = RecognizedStaffRules.Recognize(Facts(LecBoth, [Ta(10), Ta(10)], (10, Both)));
        Assert.Single(r.Entries);
        Assert.Equal(Both, Entry(r, 10).Components);
    }

    // ── Odd cases are never guessed ───────────────────────────────────────

    [Fact]
    public void A_person_who_is_a_Doctor_on_one_offering_and_a_TA_on_another_is_not_guessed()
    {
        var r = RecognizedStaffRules.Recognize(Facts(LecBoth, [Doc(7), Ta(7)]));
        var e = Entry(r, 7);
        Assert.False(e.Resolved);
        Assert.Contains("role differs", e.Reason);
    }

    [Fact]
    public void An_inactive_person_is_still_recognised_and_marked_inactive()
    {
        var r = RecognizedStaffRules.Recognize(Facts(LecBoth, [Doc(1, active: false), Ta(10, active: false)], (10, Lab)));
        Assert.All(r.Entries, e => Assert.False(e.IsActive));
        Assert.True(r.Ready);   // inactivity is a rule (R-STF-14) applied when saving, not an ambiguity in the records
    }

    [Fact]
    public void A_course_with_no_staff_recognises_nothing()
    {
        var r = RecognizedStaffRules.Recognize(Facts(LecBoth, []));
        Assert.Empty(r.Entries);
        Assert.True(r.Ready);
    }
}
