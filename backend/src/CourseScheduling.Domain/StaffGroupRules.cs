namespace CourseScheduling.Domain;

/// <summary>One person's group links, as the rules see them.</summary>
public sealed record StaffGroupLink(int StaffId, string FullName, StaffRole Role, TeachingComponents Components, bool IsActive, IReadOnlyCollection<int> GroupIds);

/// <summary>
/// Which Groups each of a course's teachers is responsible for (R-STF-19), and who that makes the staff of a Session.
/// Pure rules, no database: the yearly staff, the offering's staff and the Session defaults all use these, so they always agree.
/// </summary>
public static class StaffGroupRules
{
    /// <summary>
    /// The first problem with a set of links, or null when they are fine. A Group has at most one TA for each component (two TAs of
    /// the same component cannot share a Group). A TA may be responsible for any number of Groups (one TA often runs the Section or
    /// Lab of several Groups), like a Doctor, and several Doctors may share one Group.
    /// </summary>
    public static string? Validate(IReadOnlyList<StaffGroupLink> people, Func<int, string> groupName)
    {
        foreach (var p in people.Where(p => p.Role == StaffRole.TeachingAssistant))
        {
            foreach (var groupId in p.GroupIds.Distinct())
            {
                var other = people.FirstOrDefault(o =>
                    o.StaffId != p.StaffId && o.Role == StaffRole.TeachingAssistant && o.GroupIds.Contains(groupId) && (o.Components & p.Components) != 0);
                if (other is not null)
                {
                    return $"{groupName(groupId)} already has a TA ({other.FullName}). A Group has one TA for each of Tutorial and Lab.";
                }
            }
        }

        return null;
    }

    /// <summary>
    /// The people who are the staff of a new Session of this type for these Groups: every active Doctor (for a Lecture) or TA (for
    /// a Tutorial / Lab they cover) who is responsible for at least one of the Groups. Nobody is guessed: no matching link, no staff
    /// (the Session starts TBA, or with the offering's usual default).
    /// </summary>
    public static IReadOnlyList<int> StaffForSession(IEnumerable<(int Id, StaffGroupLink Link)> staff, SessionType type, IReadOnlyCollection<int> groupIds)
    {
        if (groupIds.Count == 0)
        {
            return [];
        }

        var mask = CourseComponents.MaskOf(type);
        return staff
            .Where(s => s.Link.IsActive && (s.Link.Components & mask) != 0 && s.Link.GroupIds.Any(groupIds.Contains))
            .Select(s => s.Id)
            .Distinct()
            .ToList();
    }
}
