namespace CourseScheduling.Domain;

/// <summary>
/// Which teaching components a staff assignment covers (R-STF-18). A Doctor covers the Lecture; a Teaching Assistant covers the
/// Tutorial / Section, the Lab, or both. The same bit mask as a course's components (see <see cref="CourseComponents"/>), so there
/// is one vocabulary for "what is taught" and "who teaches it". One place knows what is valid.
/// </summary>
public static class StaffComponents
{
    private const TeachingComponents TaParts = TeachingComponents.Tutorial | TeachingComponents.Lab;

    /// <summary>
    /// What an assignment covers when nothing is chosen: a Doctor the Lecture, a TA every non-lecture component the course has
    /// (or both when the course has neither, so an assignment is never empty).
    /// </summary>
    public static TeachingComponents DefaultFor(StaffRole role, TeachingComponents? courseComponents = null)
    {
        if (role == StaffRole.Doctor)
        {
            return TeachingComponents.Lecture;
        }

        var covered = TaParts & (courseComponents ?? CourseComponents.All);
        return covered == TeachingComponents.None ? TaParts : covered;
    }

    /// <summary>Valid stored values: a Doctor exactly Lecture; a TA Tutorial, Lab or both, never Lecture and never empty.</summary>
    public static bool IsValid(StaffRole role, TeachingComponents components) =>
        role == StaffRole.Doctor
            ? components == TeachingComponents.Lecture
            : components != TeachingComponents.None && (components & ~TaParts) == TeachingComponents.None;

    /// <summary>
    /// Turns the chosen types into a valid set for this role on this course. A Doctor is always Lecture whatever was sent. A TA
    /// must choose Tutorial and/or Lab, and only ones the course has; nothing chosen means every non-lecture component the course
    /// has (<paramref name="courseComponents"/>), which is refused when the course has none.
    /// </summary>
    public static bool TryNormalize(StaffRole role, IEnumerable<SessionType>? chosen, TeachingComponents courseComponents, out TeachingComponents set, out string? error)
    {
        error = null;
        if (role == StaffRole.Doctor)
        {
            set = TeachingComponents.Lecture;
            return true;
        }

        set = TeachingComponents.None;
        foreach (var type in chosen ?? [])
        {
            if (type == SessionType.Lecture)
            {
                error = "A Teaching Assistant teaches Tutorials / Sections and Labs, not Lectures.";
                return false;
            }

            set |= CourseComponents.MaskOf(type);
        }

        if (set == TeachingComponents.None)
        {
            set = TaParts & courseComponents;
            if (set == TeachingComponents.None)
            {
                error = "This course has no Tutorial / Section or Lab, so a Teaching Assistant has nothing to teach on it.";
                return false;
            }

            return true;
        }

        var missing = set & ~courseComponents;
        if (missing != TeachingComponents.None)
        {
            var names = string.Join(" and ", CourseComponents.ToTypes(missing).Select(CourseComponents.PluralName));
            error = $"This course has no {names}. Add the component to the course first.";
            return false;
        }

        return true;
    }

    /// <summary>Whether an assignment covers a session type (a staff entry with no component of that type is not a default for it).</summary>
    public static bool Covers(TeachingComponents components, SessionType type) => CourseComponents.Includes(components, type);
}
