using CourseScheduling.Domain;

namespace CourseScheduling.Domain.Tests;

/// <summary>When staff from an earlier term may be reused for a course's offering, and what makes a reuse safe to apply.</summary>
public class StaffReuseRulesTests
{
    private static AudienceKey Key(int? program = 1, int? level = 1, int? spec = null, string? section = null) => new(program, level, spec, section);

    // ── Matching the offering: same course, same students ─────────────────────────────────────────

    [Fact]
    public void Offerings_with_the_same_audiences_in_any_order_match()
    {
        Assert.True(StaffReuseRules.SameContext([Key(1, 3, null, "Finance"), Key(1, 3, 7, "Accounting")], [Key(1, 3, 7, "Accounting"), Key(1, 3, null, "Finance")]));
    }

    [Theory]
    [InlineData(1, 1, null, null, 1, 2, null, null)]   // different Level
    [InlineData(1, 1, null, null, 2, 1, null, null)]   // different Program
    [InlineData(1, 1, 5, null, 1, 1, 6, null)]         // different Specialization
    [InlineData(1, 1, null, null, null, 1, null, null)] // Program vs Common
    public void A_different_Level_Program_or_Specialization_does_not_match(int? p1, int? l1, int? s1, string? d1, int? p2, int? l2, int? s2, string? d2)
    {
        Assert.False(StaffReuseRules.SameContext([Key(p1, l1, s1, d1)], [Key(p2, l2, s2, d2)]));
    }

    [Fact]
    public void A_Department_is_matched_by_name_because_each_academic_year_has_its_own()
    {
        // The Department of last year and this year are different records with the same name.
        Assert.True(StaffReuseRules.SameContext([Key(1, 3, null, "Business Administration")], [Key(1, 3, null, "  business   administration ")]));
        Assert.False(StaffReuseRules.SameContext([Key(1, 3, null, "Business Administration")], [Key(1, 3, null, "Finance")]));
        Assert.False(StaffReuseRules.SameContext([Key(1, 3, null, "Finance")], [Key(1, 3, null, null)]));
    }

    [Fact]
    public void An_offering_with_no_audience_yet_never_matches_one_that_has_one()
    {
        Assert.False(StaffReuseRules.SameContext([], [Key()]));
        Assert.False(StaffReuseRules.SameContext([Key()], []));
        Assert.True(StaffReuseRules.SameContext([], []));
    }

    [Fact]
    public void An_extra_audience_on_one_side_does_not_match()
    {
        Assert.False(StaffReuseRules.SameContext([Key(1, 3, null, "Finance")], [Key(1, 3, null, "Finance"), Key(1, 3, null, "Accounting")]));
    }

    // ── Which terms staff can come from ───────────────────────────────────────────────────────────

    [Fact]
    public void Only_an_earlier_term_can_be_the_source()
    {
        Assert.True(StaffReuseRules.IsEarlier(2026, TermType.Fall, 2027, TermType.Fall));      // last year's Fall
        Assert.True(StaffReuseRules.IsEarlier(2026, TermType.Fall, 2026, TermType.Spring));    // Fall before Spring of the same year
        Assert.True(StaffReuseRules.IsEarlier(2026, TermType.Spring, 2026, TermType.Summer));
        Assert.False(StaffReuseRules.IsEarlier(2026, TermType.Fall, 2026, TermType.Fall));     // never the same term
        Assert.False(StaffReuseRules.IsEarlier(2027, TermType.Fall, 2026, TermType.Spring));   // never a later one
    }

    // ── The code that ties an apply to the preview ────────────────────────────────────────────────

    [Fact]
    public void The_plan_code_is_the_same_for_the_same_additions_in_any_order()
    {
        var a = StaffReuseRules.PlanCode([(1, 10, StaffRole.Doctor, true, TeachingComponents.Lecture), (2, 20, StaffRole.TeachingAssistant, false, TeachingComponents.Lab)]);
        var b = StaffReuseRules.PlanCode([(2, 20, StaffRole.TeachingAssistant, false, TeachingComponents.Lab), (1, 10, StaffRole.Doctor, true, TeachingComponents.Lecture)]);

        Assert.Equal(a, b);
        Assert.Equal(12, a.Length);
    }

    [Fact]
    public void The_plan_code_changes_when_anything_to_be_written_changes()
    {
        var baseline = StaffReuseRules.PlanCode([(1, 10, StaffRole.TeachingAssistant, false, TeachingComponents.Lab)]);

        Assert.NotEqual(baseline, StaffReuseRules.PlanCode([(1, 10, StaffRole.TeachingAssistant, false, TeachingComponents.Tutorial)]));   // other component
        Assert.NotEqual(baseline, StaffReuseRules.PlanCode([(1, 11, StaffRole.TeachingAssistant, false, TeachingComponents.Lab)]));        // other person
        Assert.NotEqual(baseline, StaffReuseRules.PlanCode([(2, 10, StaffRole.TeachingAssistant, false, TeachingComponents.Lab)]));        // other offering
        Assert.NotEqual(baseline, StaffReuseRules.PlanCode([]));                                                                           // nothing to write
    }
}
