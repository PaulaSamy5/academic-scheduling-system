using CourseScheduling.Domain;
using CourseScheduling.Domain.Entities;
using Xunit;

namespace CourseScheduling.Domain.Tests;

public class SpecializationLevelTests
{
    [Theory]
    [InlineData(2, 1, false)] // lower than the start level: not available
    [InlineData(2, 2, true)]  // equal: available
    [InlineData(2, 3, true)]  // higher: available
    [InlineData(2, 4, true)]
    [InlineData(1, 1, true)]  // Level 1 start means no restriction
    [InlineData(3, 2, false)]
    [InlineData(3, 3, true)]
    [InlineData(4, 3, false)]
    [InlineData(4, 4, true)]
    public void A_specialization_is_available_from_its_minimum_level_upwards(int minimum, int level, bool expected)
    {
        Assert.Equal(expected, SchedulingRules.IsSpecializationAvailableAt(minimum, level));
    }

    [Fact]
    public void Each_starting_level_follows_the_same_rule_across_all_levels()
    {
        foreach (var minimum in new[] { 1, 2, 3, 4 })
        {
            var available = Enumerable.Range(SchedulingRules.MinLevel, SchedulingRules.MaxLevel)
                .Where(l => SchedulingRules.IsSpecializationAvailableAt(minimum, l)).ToArray();
            Assert.Equal(Enumerable.Range(minimum, SchedulingRules.MaxLevel - minimum + 1), available);
        }
    }

    [Fact]
    public void A_new_specialization_defaults_to_level_one_so_existing_rows_are_unrestricted()
    {
        var specialization = new Specialization { Name = "Any" };
        Assert.Equal(SchedulingRules.MinLevel, specialization.MinimumLevel);
        Assert.True(SchedulingRules.IsSpecializationAvailableAt(specialization.MinimumLevel, SchedulingRules.MinLevel));
    }
}
