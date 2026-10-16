using CourseScheduling.Domain;
using Xunit;

namespace CourseScheduling.Domain.Tests;

public class AudienceOverlapTests
{
    private const int Business = 1;
    private const int BusinessTech = 2;
    private const int DeptA = 10;
    private const int DeptB = 11;

    private static AudienceScope Common(int level) => new(null, level, null);
    private static AudienceScope Program(int programId, int level) => new(programId, level, null);
    private static AudienceScope Dept(int programId, int level, int sectionId) => new(programId, level, sectionId);

    [Theory]
    [InlineData(Business)]
    [InlineData(BusinessTech)]
    public void Common_blocks_every_program_at_the_same_level_in_both_directions(int programId)
    {
        Assert.True(AudienceOverlap.Overlaps(Common(1), Program(programId, 1)));
        Assert.True(AudienceOverlap.Overlaps(Program(programId, 1), Common(1)));
        Assert.True(AudienceOverlap.Overlaps(Common(1), Dept(programId, 1, DeptA)));
    }

    [Fact]
    public void Common_does_not_block_other_levels()
    {
        Assert.False(AudienceOverlap.Overlaps(Common(1), Program(Business, 2)));
        Assert.False(AudienceOverlap.Overlaps(Common(1), Common(2)));
    }

    [Fact]
    public void Program_wide_overlaps_its_departments_but_not_other_programs_or_levels()
    {
        Assert.True(AudienceOverlap.Overlaps(Program(Business, 1), Dept(Business, 1, DeptA)));
        Assert.True(AudienceOverlap.Overlaps(Dept(Business, 1, DeptA), Program(Business, 1)));
        Assert.False(AudienceOverlap.Overlaps(Program(Business, 1), Program(BusinessTech, 1)));
        Assert.False(AudienceOverlap.Overlaps(Program(Business, 1), Dept(BusinessTech, 1, DeptA)));
        Assert.False(AudienceOverlap.Overlaps(Program(Business, 1), Program(Business, 2)));
    }

    [Fact]
    public void Different_departments_are_separate_but_the_same_department_overlaps()
    {
        Assert.False(AudienceOverlap.Overlaps(Dept(Business, 1, DeptA), Dept(Business, 1, DeptB)));
        Assert.True(AudienceOverlap.Overlaps(Dept(Business, 1, DeptA), Dept(Business, 1, DeptA)));
    }

    [Fact]
    public void Specialization_never_separates_audiences()
    {
        // Specialization is not part of the scope, so "Dept A + Marketing" and "Dept A + Finance" are both just Dept A.
        Assert.True(AudienceOverlap.Overlaps(Dept(Business, 1, DeptA), Dept(Business, 1, DeptA)));
        // A specialization-only audience is program-wide and so overlaps any department of its program.
        Assert.True(AudienceOverlap.Overlaps(Program(Business, 1), Dept(Business, 1, DeptB)));
        Assert.True(AudienceOverlap.Overlaps(Program(Business, 1), Program(Business, 1)));
    }

    [Fact]
    public void A_legacy_audience_without_a_level_counts_as_every_level_of_its_program()
    {
        var anyLevel = new AudienceScope(Business, null, null);
        Assert.True(AudienceOverlap.Overlaps(anyLevel, Program(Business, 3)));
        Assert.True(AudienceOverlap.Overlaps(Common(2), anyLevel));
        Assert.False(AudienceOverlap.Overlaps(anyLevel, Program(BusinessTech, 3)));
    }
}
