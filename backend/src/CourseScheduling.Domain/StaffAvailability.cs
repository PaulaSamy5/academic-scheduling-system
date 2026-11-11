namespace CourseScheduling.Domain;

/// <summary>
/// Teaching-day availability of a staff member (R-STF-17, amended 2026-11-03). Provisional days are evidence (for example the
/// days the person appears in the published timetable), never proof that other days are impossible, so they only warn.
/// Confirmed days reject a new session outside them. Part-time (adjunct) staff with no days get a reminder; full-time staff
/// with no days are unrestricted.
/// </summary>
public static class StaffAvailability
{
    /// <summary>The days in week order, without repeats.</summary>
    public static IReadOnlyList<TeachingDay> Normalize(IEnumerable<TeachingDay> days) =>
        days.Distinct().OrderBy(d => d).ToList();

    /// <summary>Why a status/day combination cannot be saved, or null when it can.</summary>
    public static string? Validate(AvailabilityStatus status, IReadOnlyCollection<TeachingDay> days)
    {
        if (!Enum.IsDefined(status))
        {
            return "Unknown availability status.";
        }

        if (days.Any(d => !Enum.IsDefined(d)))
        {
            return "Available days must be Saturday to Thursday.";
        }

        if (status == AvailabilityStatus.NotSet && days.Count > 0)
        {
            return "Choose Provisional or Confirmed for the selected days, or clear the days.";
        }

        if (status != AvailabilityStatus.NotSet && days.Count == 0)
        {
            return "Select at least one available day, or set availability to Not set.";
        }

        return null;
    }

    /// <summary>"Sunday", "Sunday and Tuesday", "Saturday, Sunday and Tuesday".</summary>
    public static string DayList(IReadOnlyList<TeachingDay> days)
    {
        var names = Normalize(days).Select(d => d.ToString()).ToList();
        return names.Count switch
        {
            0 => "no days",
            1 => names[0],
            _ => $"{string.Join(", ", names[..^1])} and {names[^1]}",
        };
    }
}
