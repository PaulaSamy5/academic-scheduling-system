namespace CourseScheduling.Domain;

/// <summary>
/// The part of an offering audience that decides whether two audiences collide. Specialization is deliberately
/// absent: a Specialization never separates two audiences (it is independent of Department, and the same students
/// can carry any of them), so it cannot make an otherwise-overlapping pair "different".
/// </summary>
public readonly record struct AudienceScope(int? ProgramId, int? Level, int? SectionId);

public static class AudienceOverlap
{
    /// <summary>
    /// Whether one course may not be offered to both audiences (they would reach some of the same students):
    /// <list type="bullet">
    /// <item>Different Levels are independent. A legacy audience with no Level counts as every Level.</item>
    /// <item>Common (no Program) covers every Program, Department and Specialization at its Level.</item>
    /// <item>Different Programs are independent.</item>
    /// <item>Within one Program and Level, only two different Departments are separate. Program-wide, any
    /// Specialization-only audience, and anything inside the same Department all overlap.</item>
    /// </list>
    /// </summary>
    public static bool Overlaps(AudienceScope a, AudienceScope b)
    {
        if (a.Level is { } levelA && b.Level is { } levelB && levelA != levelB)
        {
            return false;
        }

        if (a.ProgramId is null || b.ProgramId is null)
        {
            return true;
        }

        if (a.ProgramId != b.ProgramId)
        {
            return false;
        }

        return !(a.SectionId is { } sectionA && b.SectionId is { } sectionB && sectionA != sectionB);
    }
}
