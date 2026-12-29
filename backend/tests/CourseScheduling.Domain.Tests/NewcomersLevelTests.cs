using CourseScheduling.Domain;
using CourseScheduling.Domain.Scheduling;
using Xunit;

namespace CourseScheduling.Domain.Tests;

public class NewcomersLevelTests
{
    [Theory]
    [InlineData(0, true)]
    [InlineData(1, true)]
    [InlineData(2, true)]
    [InlineData(3, true)]
    [InlineData(4, true)]
    [InlineData(-1, false)]
    [InlineData(5, false)]
    public void Valid_levels_include_newcomers_before_level_one(int level, bool expected)
    {
        Assert.Equal(expected, SchedulingRules.IsValidLevel(level));
    }

    [Theory]
    [InlineData(TermType.Fall, false)]
    [InlineData(TermType.Spring, true)]
    [InlineData(TermType.Summer, false)]
    public void Newcomers_is_only_allowed_in_spring(TermType termType, bool expected)
    {
        Assert.Equal(expected, SchedulingRules.IsLevelAllowedInTerm(SchedulingRules.NewcomersLevel, termType));
        Assert.Equal(expected, SchedulingRules.IsValidLevel(SchedulingRules.NewcomersLevel, termType));
        Assert.True(SchedulingRules.IsLevelAllowedInTerm(1, termType));
    }

    [Fact]
    public void Specializations_do_not_include_newcomers()
    {
        Assert.False(SchedulingRules.IsSpecializationLevel(SchedulingRules.NewcomersLevel));
        Assert.True(SchedulingRules.IsSpecializationLevel(1));
        Assert.False(SchedulingRules.IsSpecializationAvailableAt(1, SchedulingRules.NewcomersLevel));
    }

    [Fact]
    public void Level_labels_format_newcomers_clearly()
    {
        Assert.Equal("Newcomers", SchedulingRules.FormatLevel(SchedulingRules.NewcomersLevel));
        Assert.Equal("Newcomers", SchedulingRules.FormatShortLevel(SchedulingRules.NewcomersLevel));
        Assert.Equal("Level 1", SchedulingRules.FormatLevel(1));
        Assert.Equal("L1", SchedulingRules.FormatShortLevel(1));
    }

    [Theory]
    [InlineData(TermType.Fall, true)]
    [InlineData(TermType.Summer, true)]
    [InlineData(TermType.Spring, false)]
    public void Conflict_engine_blocks_newcomers_group_outside_spring(TermType termType, bool expectConflict)
    {
        var schedule = new TermSchedule
        {
            TermType = termType,
            AcademicYearId = 1,
            Sessions = [],
            Groups = new Dictionary<int, GroupFacts>
            {
                [1] = new(1, "Group A · Business · Newcomers", 1, 50, false, ProgramId: 1, Level: SchedulingRules.NewcomersLevel),
            },
            Staff = new Dictionary<int, StaffFacts>(),
            Rooms = new Dictionary<int, RoomFacts>
            {
                [1] = new(1, "B01", RoomType.Lecture, true),
            },
        };

        var candidate = new PlacementCandidate
        {
            SessionType = SessionType.Lecture,
            IsOnline = false,
            Span = new PeriodSpan(TeachingDay.Monday, 1, 2),
            RoomId = 1,
            Groups = [new CandidateGroup(1, Participation.Whole, null)],
            Staff = [],
        };

        var evaluation = ConflictEngine.Evaluate(candidate, schedule);
        var hasWrongTerm = evaluation.Issues.Any(i => i.Code == IssueCodes.GroupWrongTerm && i.Severity == IssueSeverity.Conflict);
        Assert.Equal(expectConflict, hasWrongTerm);
    }
}
