using CourseScheduling.Domain.Entities;

namespace CourseScheduling.Domain;

/// <summary>
/// A Department exists as one row per Level (linked copies); the copies are the same Department when they share
/// Academic Year, Program and name. A Specialization belongs to one Department: it is stored against the copy it was
/// created in (its owner) and applies to every copy of that Department at or above its MinimumLevel.
/// </summary>
public static class SpecializationScope
{
    public static bool SameDepartment(StudentGroupSection a, StudentGroupSection b) =>
        a.AcademicYearId == b.AcademicYearId
        && a.ProgramId == b.ProgramId
        && string.Equals(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);

    /// <summary>Whether a specialization (owned by <paramref name="owner"/>, starting at <paramref name="minimumLevel"/>)
    /// can be used inside the Department copy <paramref name="target"/>.</summary>
    public static bool IsAvailableIn(StudentGroupSection owner, int minimumLevel, StudentGroupSection target) =>
        SameDepartment(owner, target) && SchedulingRules.IsSpecializationAvailableAt(minimumLevel, target.Level);
}
