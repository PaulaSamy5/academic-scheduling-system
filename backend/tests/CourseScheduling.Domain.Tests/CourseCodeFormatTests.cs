namespace CourseScheduling.Domain.Tests;

public class CourseCodeFormatTests
{
    [Theory]
    [InlineData("cos203", "COS 203")]
    [InlineData("  COS   203 ", "COS 203")]
    [InlineData("STA302", "STA 302")]
    [InlineData("mis 201", "MIS 201")]
    public void Normalize_produces_canonical_form(string input, string expected) =>
        Assert.Equal(expected, CourseCodeFormat.Normalize(input));

    [Theory]
    [InlineData("COS 203", true)]
    [InlineData("ACC 101", true)]
    [InlineData("HM 003", true)]
    [InlineData("COS-203", false)]
    [InlineData("203", false)]
    public void Default_pattern_validates(string code, bool valid) =>
        Assert.Equal(valid, new CourseCodeFormat().IsValid(code));

    [Fact]
    public void Pattern_is_configurable() =>
        Assert.True(new CourseCodeFormat(@"^[A-Z]+-\d+$").IsValid("COS-203"));
}
