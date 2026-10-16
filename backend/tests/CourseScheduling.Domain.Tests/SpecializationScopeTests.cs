using CourseScheduling.Domain;
using CourseScheduling.Domain.Entities;
using Xunit;

namespace CourseScheduling.Domain.Tests;

public class SpecializationScopeTests
{
    private static StudentGroupSection Dept(string name, int level, int program = 1, int year = 1) =>
        new() { Name = name, Level = level, ProgramId = program, AcademicYearId = year };

    [Fact]
    public void Level_copies_of_a_department_are_the_same_department_ignoring_case()
    {
        Assert.True(SpecializationScope.SameDepartment(Dept("Business Administration", 3), Dept("business administration", 4)));
    }

    [Theory]
    [InlineData("Economics", 1, 1)]               // another department
    [InlineData("Business Administration", 2, 1)] // another program
    [InlineData("Business Administration", 1, 2)] // another academic year
    public void Different_name_program_or_year_is_a_different_department(string name, int program, int year)
    {
        Assert.False(SpecializationScope.SameDepartment(Dept("Business Administration", 3), Dept(name, 3, program == 2 ? 2 : 1, year)));
    }

    [Theory]
    [InlineData(3, 3, true)]  // equal level: available
    [InlineData(3, 4, true)]  // higher level: available
    [InlineData(4, 3, false)] // lower than its start: not available
    [InlineData(4, 4, true)]
    public void A_specialization_is_available_in_its_own_departments_copies_from_its_minimum_level(int minimum, int targetLevel, bool expected)
    {
        var owner = Dept("Business Administration", 3);
        Assert.Equal(expected, SpecializationScope.IsAvailableIn(owner, minimum, Dept("Business Administration", targetLevel)));
    }

    [Fact]
    public void A_specialization_is_never_available_in_another_department()
    {
        var owner = Dept("Business Administration", 3);
        Assert.False(SpecializationScope.IsAvailableIn(owner, 3, Dept("Economics", 3)));
        Assert.False(SpecializationScope.IsAvailableIn(owner, 3, Dept("Economics", 4)));
    }
}
