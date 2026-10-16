namespace CourseScheduling.Domain;

/// <summary>
/// Which teaching components a Course has (R-CRS-08). Lecture is always included; Tutorial / Section and Lab are optional.
/// Stored on the Course as a bit mask, so the course is the single source of truth: offerings, the To-Schedule cards and the
/// placement rules all read it from there.
/// </summary>
[Flags]
public enum TeachingComponents
{
    None = 0,
    Lecture = 1,
    Tutorial = 2,
    Lab = 4,
}

/// <summary>The one place that knows what a valid component set is and how it maps to session types.</summary>
public static class CourseComponents
{
    /// <summary>What a new course starts with when nothing is chosen.</summary>
    public const TeachingComponents Default = TeachingComponents.Lecture;

    public const TeachingComponents All = TeachingComponents.Lecture | TeachingComponents.Tutorial | TeachingComponents.Lab;

    private static readonly SessionType[] Order = [SessionType.Lecture, SessionType.Tutorial, SessionType.Lab];

    public static TeachingComponents MaskOf(SessionType type) => type switch
    {
        SessionType.Lecture => TeachingComponents.Lecture,
        SessionType.Tutorial => TeachingComponents.Tutorial,
        SessionType.Lab => TeachingComponents.Lab,
        _ => TeachingComponents.None,
    };

    public static bool Includes(TeachingComponents set, SessionType type) => (set & MaskOf(type)) != 0;

    /// <summary>The session types in a set, in the fixed order Lecture, Tutorial, Lab.</summary>
    public static IReadOnlyList<SessionType> ToTypes(TeachingComponents set) => Order.Where(t => Includes(set, t)).ToList();

    /// <summary>The components that are in <paramref name="before"/> but not in <paramref name="after"/>.</summary>
    public static IReadOnlyList<SessionType> Removed(TeachingComponents before, TeachingComponents after) =>
        ToTypes(before & ~after);

    /// <summary>Whether a stored value is one of the valid sets (Lecture is always present, nothing unknown).</summary>
    public static bool IsValid(TeachingComponents set) => (set & TeachingComponents.Lecture) != 0 && (set & ~All) == 0;

    /// <summary>Plural, lower-case name used in messages ("labs").</summary>
    public static string PluralName(SessionType type) => type switch
    {
        SessionType.Tutorial => "tutorials / sections",
        SessionType.Lab => "labs",
        _ => "lectures",
    };

    /// <summary>Display name ("Tutorial / Section").</summary>
    public static string Label(SessionType type) => type switch
    {
        SessionType.Tutorial => "Tutorial / Section",
        SessionType.Lab => "Lab",
        _ => "Lecture",
    };

    /// <summary>
    /// Builds a set from the chosen session types. A repeated type is harmless; an unknown type, an empty choice, or a choice
    /// without Lecture is not valid.
    /// </summary>
    public static bool TryFromTypes(IEnumerable<SessionType>? types, out TeachingComponents set, out string? error)
    {
        set = TeachingComponents.None;
        error = null;
        if (types is null)
        {
            error = "Choose the teaching components of the course.";
            return false;
        }

        foreach (var type in types)
        {
            var mask = MaskOf(type);
            if (mask == TeachingComponents.None)
            {
                error = $"Unknown teaching component \"{type}\". Use Lecture, Tutorial / Section or Lab.";
                return false;
            }

            set |= mask;
        }

        if ((set & TeachingComponents.Lecture) == 0)
        {
            error = "Every course has a Lecture. Tutorial / Section and Lab are optional additions to it.";
            return false;
        }

        return true;
    }

    /// <summary>
    /// Reads a spreadsheet cell such as "Lecture + Lab", "Lecture, Tutorial / Section, Lab" or "lec/tut". Separators are
    /// comma, semicolon, plus, slash-with-spaces, pipe or "and". Blank means "not stated" (<paramref name="stated"/> false).
    /// </summary>
    public static bool TryParse(string? text, out TeachingComponents set, out bool stated, out string? error)
    {
        set = Default;
        error = null;
        stated = !string.IsNullOrWhiteSpace(text);
        if (!stated)
        {
            return true;
        }

        var types = new List<SessionType>();
        // "Tutorial / Section" is one component, so a slash only separates when it has no spaces around it ("lec/lab").
        var normalised = text!.Replace("Tutorial / Section", "Tutorial", StringComparison.OrdinalIgnoreCase)
                              .Replace("Tutorial/Section", "Tutorial", StringComparison.OrdinalIgnoreCase);
        foreach (var raw in normalised.Split([',', ';', '+', '|', '/', '&'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                     .SelectMany(p => p.Split(" and ", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)))
        {
            var token = raw.Trim().ToLowerInvariant();
            switch (token)
            {
                case "lecture" or "lectures" or "lec":
                    types.Add(SessionType.Lecture);
                    break;
                case "tutorial" or "tutorials" or "tut" or "section" or "sections":
                    types.Add(SessionType.Tutorial);
                    break;
                case "lab" or "labs" or "laboratory":
                    types.Add(SessionType.Lab);
                    break;
                default:
                    set = Default;
                    error = $"Unknown teaching component \"{raw}\". Use Lecture, Tutorial / Section and Lab (for example \"Lecture + Lab\").";
                    return false;
            }
        }

        return TryFromTypes(types, out set, out error);
    }
}
