using CourseScheduling.Domain;
using CourseScheduling.Domain.Scheduling;

namespace CourseScheduling.Domain.Tests;

public class CourseComponentsTests
{
    // ── Valid sets: Lecture is always there ─────────────────────────────────

    [Theory]
    [InlineData(new[] { SessionType.Lecture }, 1)]
    [InlineData(new[] { SessionType.Lecture, SessionType.Tutorial }, 3)]
    [InlineData(new[] { SessionType.Lecture, SessionType.Lab }, 5)]
    [InlineData(new[] { SessionType.Lecture, SessionType.Tutorial, SessionType.Lab }, 7)]
    [InlineData(new[] { SessionType.Lab, SessionType.Lecture, SessionType.Lab }, 5)]   // order and repeats do not matter
    public void The_four_valid_combinations_are_accepted(SessionType[] chosen, int mask)
    {
        Assert.True(CourseComponents.TryFromTypes(chosen, out var set, out var error), error);
        Assert.Equal(mask, (int)set);
        Assert.True(CourseComponents.IsValid(set));
    }

    [Theory]
    [InlineData(new SessionType[0])]
    [InlineData(new[] { SessionType.Tutorial })]
    [InlineData(new[] { SessionType.Lab })]
    [InlineData(new[] { SessionType.Tutorial, SessionType.Lab })]
    public void A_set_without_Lecture_is_refused_with_an_explanation(SessionType[] chosen)
    {
        Assert.False(CourseComponents.TryFromTypes(chosen, out _, out var error));
        Assert.Contains("Lecture", error);
    }

    [Fact]
    public void No_choice_at_all_is_refused_and_an_unknown_type_is_refused()
    {
        Assert.False(CourseComponents.TryFromTypes(null, out _, out _));
        Assert.False(CourseComponents.TryFromTypes([SessionType.Lecture, (SessionType)99], out _, out var error));
        Assert.Contains("Unknown", error);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(2, false)]
    [InlineData(3, true)]
    [InlineData(4, false)]
    [InlineData(5, true)]
    [InlineData(6, false)]
    [InlineData(7, true)]
    [InlineData(9, false)]
    public void Only_masks_1_3_5_and_7_are_valid_stored_values(int mask, bool valid) =>
        Assert.Equal(valid, CourseComponents.IsValid((TeachingComponents)mask));

    [Fact]
    public void The_types_of_a_set_come_back_in_a_fixed_order()
    {
        Assert.Equal([SessionType.Lecture, SessionType.Tutorial, SessionType.Lab], CourseComponents.ToTypes(CourseComponents.All));
        Assert.Equal([SessionType.Lecture, SessionType.Lab], CourseComponents.ToTypes(TeachingComponents.Lab | TeachingComponents.Lecture));
        Assert.True(CourseComponents.Includes(CourseComponents.All, SessionType.Tutorial));
        Assert.False(CourseComponents.Includes(CourseComponents.Default, SessionType.Lab));
    }

    [Fact]
    public void What_a_change_removes_is_the_difference()
    {
        Assert.Equal([SessionType.Tutorial, SessionType.Lab], CourseComponents.Removed(CourseComponents.All, CourseComponents.Default));
        Assert.Equal([SessionType.Lab], CourseComponents.Removed(CourseComponents.All, TeachingComponents.Lecture | TeachingComponents.Tutorial));
        Assert.Empty(CourseComponents.Removed(CourseComponents.Default, CourseComponents.All));   // adding removes nothing
    }

    [Fact]
    public void A_new_course_starts_with_the_Lecture_only()
    {
        Assert.Equal(TeachingComponents.Lecture, new CourseScheduling.Domain.Entities.Course { Code = "COS 101", Name = "x" }.Components);
    }

    // ── Reading a spreadsheet cell ─────────────────────────────────────────

    [Theory]
    [InlineData("Lecture", 1)]
    [InlineData("Lecture + Lab", 5)]
    [InlineData("Lecture + Tutorial / Section + Lab", 7)]
    [InlineData("Lecture, Tutorial", 3)]
    [InlineData("lec/tut/lab", 7)]
    [InlineData("LECTURE; LAB", 5)]
    [InlineData("Lecture and Section", 3)]
    [InlineData("Lectures, Labs", 5)]
    public void Spreadsheet_cells_are_understood(string cell, int mask)
    {
        Assert.True(CourseComponents.TryParse(cell, out var set, out var stated, out var error), error);
        Assert.True(stated);
        Assert.Equal(mask, (int)set);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void A_blank_cell_means_not_stated_and_gives_the_default(string? cell)
    {
        Assert.True(CourseComponents.TryParse(cell, out var set, out var stated, out _));
        Assert.False(stated);
        Assert.Equal(CourseComponents.Default, set);
    }

    [Theory]
    [InlineData("Lecture + Seminar")]
    [InlineData("Lab")]                    // valid words, but no Lecture
    [InlineData("Tutorial / Section")]
    public void A_bad_cell_is_refused_with_a_message(string cell)
    {
        Assert.False(CourseComponents.TryParse(cell, out _, out var stated, out var error));
        Assert.True(stated);
        Assert.False(string.IsNullOrWhiteSpace(error));
    }

    // ── The engine: a NEW session of a type the course does not have is a conflict; a saved one is only noted ──

    private static TermSchedule EmptySchedule() => new()
    {
        TermType = TermType.Fall,
        AcademicYearId = 1,
        Sessions = [],
        Groups = new Dictionary<int, GroupFacts> { [10] = new(10, "Group A", 1, 40, false) },
        Staff = new Dictionary<int, StaffFacts> { [200] = new(200, "TA X", true) },
        Rooms = new Dictionary<int, RoomFacts> { [1] = new(1, "G03", RoomType.Lab, true) },
    };

    private static PlacementCandidate Lab(bool offered, bool isNew, int? sessionId = null) => new()
    {
        SessionId = sessionId,
        SessionType = SessionType.Lab,
        IsOnline = false,
        Span = new PeriodSpan(TeachingDay.Monday, 2, 2),
        RoomId = 1,
        Groups = [new CandidateGroup(10, Participation.Whole, null)],
        Staff = [new CandidateStaff(200, StaffRole.TeachingAssistant)],
        TypeIsOffered = offered,
        TypeIsNew = isNew,
    };

    [Fact]
    public void A_new_lab_for_a_course_without_labs_is_rejected_with_an_explanation()
    {
        var e = ConflictEngine.Evaluate(Lab(offered: false, isNew: true), EmptySchedule());
        Assert.False(e.IsAllowed);
        var issue = Assert.Single(e.Issues, i => i.Code == IssueCodes.ComponentNotOffered);
        Assert.Equal(IssueSeverity.Conflict, issue.Severity);
        Assert.Contains("labs", issue.Message);
        Assert.Contains("Teaching components", issue.Message);
    }

    [Fact]
    public void A_saved_lab_of_a_course_that_dropped_labs_is_kept_and_only_noted()
    {
        var e = ConflictEngine.Evaluate(Lab(offered: false, isNew: false, sessionId: 5), EmptySchedule());
        Assert.True(e.IsAllowed);
        var issue = Assert.Single(e.Issues, i => i.Code == IssueCodes.ComponentNotOffered);
        Assert.Equal(IssueSeverity.Info, issue.Severity);
    }

    [Fact]
    public void A_lab_for_a_course_that_has_labs_raises_nothing()
    {
        var e = ConflictEngine.Evaluate(Lab(offered: true, isNew: true), EmptySchedule());
        Assert.DoesNotContain(e.Issues, i => i.Code == IssueCodes.ComponentNotOffered);
        Assert.True(e.IsAllowed);
    }

    [Fact]
    public void Every_slot_of_the_week_is_a_conflict_for_a_type_the_course_does_not_have()
    {
        var week = ConflictEngine.EvaluateWeek(Lab(offered: false, isNew: true), EmptySchedule());
        Assert.NotEmpty(week);
        Assert.All(week, s => Assert.Equal(SlotStatus.Conflict, s.Status));
    }
}
