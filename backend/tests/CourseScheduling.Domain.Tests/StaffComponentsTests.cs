using CourseScheduling.Domain;

namespace CourseScheduling.Domain.Tests;

public class StaffComponentsTests
{
    private const TeachingComponents LecTut = TeachingComponents.Lecture | TeachingComponents.Tutorial;
    private const TeachingComponents LecLab = TeachingComponents.Lecture | TeachingComponents.Lab;

    // ── What is a valid stored value ───────────────────────────────────────

    [Theory]
    [InlineData(StaffRole.Doctor, 1, true)]
    [InlineData(StaffRole.Doctor, 2, false)]
    [InlineData(StaffRole.Doctor, 6, false)]
    [InlineData(StaffRole.Doctor, 7, false)]
    [InlineData(StaffRole.TeachingAssistant, 2, true)]
    [InlineData(StaffRole.TeachingAssistant, 4, true)]
    [InlineData(StaffRole.TeachingAssistant, 6, true)]
    [InlineData(StaffRole.TeachingAssistant, 1, false)]
    [InlineData(StaffRole.TeachingAssistant, 3, false)]
    [InlineData(StaffRole.TeachingAssistant, 0, false)]
    [InlineData(StaffRole.TeachingAssistant, 7, false)]
    public void A_doctor_covers_exactly_the_Lecture_and_a_TA_tutorial_lab_or_both(StaffRole role, int mask, bool valid) =>
        Assert.Equal(valid, StaffComponents.IsValid(role, (TeachingComponents)mask));

    // ── Defaults ───────────────────────────────────────────────────────────

    [Fact]
    public void A_doctor_defaults_to_the_Lecture_whatever_the_course_has() =>
        Assert.Equal(TeachingComponents.Lecture, StaffComponents.DefaultFor(StaffRole.Doctor, CourseComponents.All));

    [Theory]
    [InlineData(1, 6)]   // a Lecture-only course: nothing to cover, so both (an assignment is never empty)
    [InlineData(3, 2)]   // Lecture + Tutorial
    [InlineData(5, 4)]   // Lecture + Lab
    [InlineData(7, 6)]   // all three
    public void A_TA_defaults_to_every_non_lecture_component_the_course_has(int courseMask, int expected) =>
        Assert.Equal((TeachingComponents)expected, StaffComponents.DefaultFor(StaffRole.TeachingAssistant, (TeachingComponents)courseMask));

    [Fact]
    public void With_no_course_given_a_TA_defaults_to_both() =>
        Assert.Equal(TeachingComponents.Tutorial | TeachingComponents.Lab, StaffComponents.DefaultFor(StaffRole.TeachingAssistant));

    // ── Turning what was chosen into a valid set ───────────────────────────

    [Fact]
    public void A_doctor_is_always_the_Lecture_whatever_was_sent()
    {
        Assert.True(StaffComponents.TryNormalize(StaffRole.Doctor, [SessionType.Lab, SessionType.Tutorial], CourseComponents.All, out var set, out _));
        Assert.Equal(TeachingComponents.Lecture, set);
        Assert.True(StaffComponents.TryNormalize(StaffRole.Doctor, null, LecTut, out set, out _));
        Assert.Equal(TeachingComponents.Lecture, set);
    }

    [Theory]
    [InlineData(new[] { SessionType.Tutorial }, 7, 2)]
    [InlineData(new[] { SessionType.Lab }, 7, 4)]
    [InlineData(new[] { SessionType.Tutorial, SessionType.Lab }, 7, 6)]
    [InlineData(new[] { SessionType.Lab, SessionType.Lab }, 5, 4)]   // a repeat is harmless
    public void A_TA_gets_what_was_chosen_when_the_course_has_it(SessionType[] chosen, int courseMask, int expected)
    {
        Assert.True(StaffComponents.TryNormalize(StaffRole.TeachingAssistant, chosen, (TeachingComponents)courseMask, out var set, out var error), error);
        Assert.Equal((TeachingComponents)expected, set);
    }

    [Theory]
    [InlineData(3, 2)]
    [InlineData(5, 4)]
    [InlineData(7, 6)]
    public void A_TA_with_no_choice_gets_every_component_the_course_has(int courseMask, int expected)
    {
        Assert.True(StaffComponents.TryNormalize(StaffRole.TeachingAssistant, [], (TeachingComponents)courseMask, out var set, out var error), error);
        Assert.Equal((TeachingComponents)expected, set);
    }

    [Fact]
    public void A_TA_cannot_be_given_a_component_the_course_does_not_have()
    {
        Assert.False(StaffComponents.TryNormalize(StaffRole.TeachingAssistant, [SessionType.Lab], LecTut, out _, out var error));
        Assert.Contains("labs", error);
        Assert.False(StaffComponents.TryNormalize(StaffRole.TeachingAssistant, [SessionType.Tutorial, SessionType.Lab], LecLab, out _, out error));
        Assert.Contains("tutorials", error);
    }

    // A course's components can change after TAs were assigned, so a TA can be stored with a component the course no longer has
    // (BUA 305: Lecture + Lab, Omar Khorshed stored with Tutorial). The assignment dialog must send only what the course offers.
    [Fact]
    public void A_TA_stored_with_a_component_the_course_no_longer_has_is_saved_once_only_the_usable_part_is_sent()
    {
        // What the old dialog sent: the stored Tutorial next to the Lab, which the course refuses.
        Assert.False(StaffComponents.TryNormalize(StaffRole.TeachingAssistant, [SessionType.Tutorial, SessionType.Lab], LecLab, out _, out var error));
        Assert.Contains("tutorials / sections", error);

        // What the dialog sends now: the same person with the unusable component left out.
        Assert.True(StaffComponents.TryNormalize(StaffRole.TeachingAssistant, [SessionType.Lab], LecLab, out var set, out error));
        Assert.Equal(TeachingComponents.Lab, set);
        Assert.Null(error);
    }

    // An empty choice is not a way to leave a component out: the server reads "nothing chosen" as "every component the course has".
    // That is why the dialog never sends an empty list for a TA and asks the person to decide instead.
    [Theory]
    [InlineData(TeachingComponents.Lecture | TeachingComponents.Lab, TeachingComponents.Lab)]
    [InlineData(TeachingComponents.Lecture | TeachingComponents.Tutorial, TeachingComponents.Tutorial)]
    [InlineData(TeachingComponents.Lecture | TeachingComponents.Tutorial | TeachingComponents.Lab, TeachingComponents.Tutorial | TeachingComponents.Lab)]
    public void An_empty_choice_for_a_TA_becomes_every_component_the_course_has(TeachingComponents course, TeachingComponents expected)
    {
        Assert.True(StaffComponents.TryNormalize(StaffRole.TeachingAssistant, [], course, out var set, out _));
        Assert.Equal(expected, set);
    }

    [Fact]
    public void A_TA_cannot_teach_Lectures()
    {
        Assert.False(StaffComponents.TryNormalize(StaffRole.TeachingAssistant, [SessionType.Lecture], CourseComponents.All, out _, out var error));
        Assert.Contains("not Lectures", error);
    }

    [Fact]
    public void A_TA_on_a_Lecture_only_course_has_nothing_to_teach()
    {
        Assert.False(StaffComponents.TryNormalize(StaffRole.TeachingAssistant, [], CourseComponents.Default, out _, out var error));
        Assert.Contains("nothing to teach", error);
    }

    [Fact]
    public void An_entry_covers_a_session_type_only_if_it_has_that_component()
    {
        Assert.True(StaffComponents.Covers(TeachingComponents.Lab, SessionType.Lab));
        Assert.False(StaffComponents.Covers(TeachingComponents.Lab, SessionType.Tutorial));
        Assert.True(StaffComponents.Covers(TeachingComponents.Lecture, SessionType.Lecture));
        Assert.False(StaffComponents.Covers(TeachingComponents.Tutorial | TeachingComponents.Lab, SessionType.Lecture));
    }
}
