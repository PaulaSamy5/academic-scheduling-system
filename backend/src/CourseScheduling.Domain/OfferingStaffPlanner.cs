namespace CourseScheduling.Domain;

/// <summary>One person who should be on an offering: from the course's yearly staff, or from the same course's offering in an earlier term.</summary>
/// <param name="Role">The role they were assigned with (R-STF-06).</param>
/// <param name="CurrentRole">The role they have now. If it changed, the new role's defaults apply, never a stale mask.</param>
public sealed record WantedStaff(int StaffId, string FullName, StaffRole Role, StaffRole CurrentRole, bool IsActive, bool IsPrimary, TeachingComponents Components);

/// <summary>Someone already on the offering. They are never changed or removed.</summary>
public sealed record PresentStaff(int StaffId, string FullName, StaffRole Role, bool IsPrimary, TeachingComponents Components);

public sealed record PlannedAdd(int StaffId, string FullName, StaffRole Role, bool IsPrimary, TeachingComponents Components);

/// <summary>Already on the offering, with components that differ from the ones wanted. Reported, never changed.</summary>
public sealed record PlannedDifference(int StaffId, string FullName, TeachingComponents Present, TeachingComponents Wanted);

public sealed record PlannedSkip(int StaffId, string FullName, string Reason);

public sealed record OfferingStaffPlan(
    IReadOnlyList<PlannedAdd> ToAdd,
    IReadOnlyList<string> AlreadyThere,
    IReadOnlyList<PlannedDifference> Differs,
    IReadOnlyList<PlannedSkip> Skipped);

/// <summary>
/// What bringing a list of wanted people into one offering would do (R-STF-18). One place decides it, so saving a course's yearly
/// staff, a brand-new offering's defaults, and reusing an earlier term's staff can never disagree.
///
/// Only missing people are added. Nobody is removed, and nobody already there is changed (a difference is reported). An inactive
/// person is never added (R-STF-14). A TA only gets components the course has now: a component the course no longer has is left out,
/// and a TA with none left is skipped and reported, never added on a guess or with every component the course has. The primary Doctor
/// is optional (R-STF-09): one is added as primary only when the wanted list marks it and the offering has none, and no Doctor is
/// ever made primary on the system's own initiative. An existing primary is never displaced.
/// </summary>
public static class OfferingStaffPlanner
{
    private const TeachingComponents TaParts = TeachingComponents.Tutorial | TeachingComponents.Lab;

    public static OfferingStaffPlan Plan(IEnumerable<WantedStaff> wanted, IReadOnlyList<PresentStaff> present, TeachingComponents courseComponents)
    {
        var toAdd = new List<PlannedAdd>();
        var already = new List<string>();
        var differs = new List<PlannedDifference>();
        var skipped = new List<PlannedSkip>();
        var primarySeen = present.Any(p => p.IsPrimary);

        foreach (var w in wanted.OrderByDescending(x => x.IsPrimary).ThenBy(x => x.Role).ThenBy(x => x.FullName, StringComparer.Ordinal))
        {
            var existing = present.FirstOrDefault(p => p.StaffId == w.StaffId);
            if (existing is not null)
            {
                if (existing.Components == w.Components)
                {
                    already.Add(w.FullName);
                }
                else
                {
                    differs.Add(new PlannedDifference(w.StaffId, w.FullName, existing.Components, w.Components));
                }

                continue;
            }

            if (!w.IsActive)
            {
                skipped.Add(new PlannedSkip(w.StaffId, w.FullName, "inactive: inactive staff cannot be assigned (R-STF-14)"));
                continue;
            }

            // A role that changed since the assignment was made gets that role's default components, never a stale mask.
            var role = w.CurrentRole;
            var components = role == w.Role && StaffComponents.IsValid(role, w.Components) ? w.Components : StaffComponents.DefaultFor(role, courseComponents);
            if (role == StaffRole.TeachingAssistant)
            {
                var usable = components & courseComponents & TaParts;
                if (usable == TeachingComponents.None)
                {
                    var had = string.Join(" and ", CourseComponents.ToTypes(components).Select(CourseComponents.Label));
                    skipped.Add(new PlannedSkip(w.StaffId, w.FullName,
                        $"no component left on this course: saved as teaching {had}, which the course does not have. Choose what they teach in the Assign staff dialog"));
                    continue;
                }

                components = usable;
            }

            var makePrimary = role == StaffRole.Doctor && w.IsPrimary && !primarySeen;
            primarySeen |= makePrimary;
            toAdd.Add(new PlannedAdd(w.StaffId, w.FullName, role, makePrimary, components));
        }

        return new OfferingStaffPlan(toAdd, already, differs, skipped);
    }
}
