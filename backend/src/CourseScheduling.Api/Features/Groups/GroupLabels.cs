using CourseScheduling.Domain;
using CourseScheduling.Domain.Entities;

namespace CourseScheduling.Api.Features.Groups;

public static class GroupLabels
{
    /// <summary>A user-facing label such as "Group A · Business / MIS · L3" (names are not unique on their own, R-GRP-03).</summary>
    public static string Describe(StudentGroup group)
    {
        var context = string.Join(" / ", new[] { group.Program?.Name, group.Specialization?.Name, group.Section?.Name }.Where(s => !string.IsNullOrEmpty(s)));
        var parts = new List<string> { group.Name };
        if (context.Length > 0)
        {
            parts.Add(context);
        }

        if (group.Level is { } level)
        {
            parts.Add(SchedulingRules.FormatShortLevel(level));
        }

        return string.Join(" · ", parts);
    }
}
