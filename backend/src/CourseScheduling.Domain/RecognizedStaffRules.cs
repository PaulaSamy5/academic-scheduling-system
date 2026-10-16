namespace CourseScheduling.Domain;

/// <summary>One person on one of a course's offerings in an academic year, as stored.</summary>
public sealed record OfferingStaffFact(int StaffId, StaffRole Role, bool IsPrimary, TeachingComponents Stored, bool IsActive);

/// <summary>
/// Everything known about who teaches one course in one academic year: the offering staff of all its offerings in that year's terms,
/// and, per person, which non-lecture session types they are actually scheduled for (<paramref name="Taught"/>).
/// </summary>
public sealed record CourseStaffFacts(TeachingComponents CourseComponents, IReadOnlyList<OfferingStaffFact> OfferingStaff, IReadOnlyDictionary<int, TeachingComponents> Taught);

/// <summary>Where a recognised TA's components came from.</summary>
public enum ComponentEvidence
{
    None = 0,

    /// <summary>The offering records a deliberate choice (not the default Tutorial + Lab).</summary>
    Recorded = 1,

    /// <summary>The sessions the person is scheduled for.</summary>
    Sessions = 2,

    /// <summary>The course has only one non-lecture component, so there is nothing to choose.</summary>
    CourseHasOne = 3,
}

/// <summary>One recognised person. <c>Resolved</c> false means the records do not settle what they teach; nothing is guessed.</summary>
public sealed record RecognizedEntry(
    int StaffId,
    StaffRole Role,
    bool IsActive,
    bool IsPrimary,
    TeachingComponents Components,
    bool Resolved,
    string? Reason,
    TeachingComponents? Suggested,
    ComponentEvidence Evidence);

/// <summary><c>PrimaryCandidates</c> is set when there are several Doctors and the records do not say which one is primary.</summary>
public sealed record RecognizedResult(IReadOnlyList<RecognizedEntry> Entries, IReadOnlyList<int>? PrimaryCandidates, string? PrimaryReason)
{
    public bool Ready => PrimaryCandidates is null && Entries.All(e => e.Resolved);
}

/// <summary>
/// Reads a course's existing offering staff and works out the yearly assignment they amount to (R-STF-18), conservatively.
/// A Doctor is a Doctor; the primary is the one the offerings mark, or the only Doctor, and with several Doctors and none marked it is
/// left for a person to choose. A TA's components come, in this order, from a recorded non-default choice, from the sessions they
/// are scheduled for, or from the course having only one non-lecture component. Otherwise they stay unresolved. The stored Tutorial +
/// Lab value alone proves nothing: it is what every TA was given when components were introduced.
/// </summary>
public static class RecognizedStaffRules
{
    private const TeachingComponents Both = TeachingComponents.Tutorial | TeachingComponents.Lab;

    public static RecognizedResult Recognize(CourseStaffFacts facts)
    {
        var entries = new List<RecognizedEntry>();
        var courseTa = facts.CourseComponents & Both;

        var people = facts.OfferingStaff.GroupBy(o => o.StaffId).ToList();
        var doctors = new List<IGrouping<int, OfferingStaffFact>>();
        foreach (var person in people)
        {
            // The role a person had can differ between offerings (R-STF-06). That is not settled by the records, so it is not guessed.
            var roles = person.Select(p => p.Role).Distinct().ToList();
            if (roles.Count > 1)
            {
                entries.Add(new RecognizedEntry(person.Key, roles[0], person.All(p => p.IsActive), false, TeachingComponents.None, false,
                    "Their role differs between this year's offerings, so it is not clear whether they are a Doctor or a TA here.", null, ComponentEvidence.None));
                continue;
            }

            if (roles[0] == StaffRole.Doctor)
            {
                doctors.Add(person);
            }
        }

        // ── Doctors ──────────────────────────────────────────────────────
        var primaryIds = doctors.Where(d => d.Any(x => x.IsPrimary)).Select(d => d.Key).ToList();
        int? primary = null;
        IReadOnlyList<int>? candidates = null;
        string? primaryReason = null;
        if (primaryIds.Count == 1)
        {
            primary = primaryIds[0];
        }
        else if (doctors.Count == 1)
        {
            primary = doctors[0].Key;
        }
        else if (doctors.Count > 1)
        {
            candidates = (primaryIds.Count > 1 ? primaryIds : doctors.Select(d => d.Key).ToList());
            primaryReason = primaryIds.Count > 1
                ? "Different offerings name different primary Doctors."
                : $"{doctors.Count} Doctors and none is marked primary.";
        }

        foreach (var d in doctors)
        {
            entries.Add(new RecognizedEntry(d.Key, StaffRole.Doctor, d.All(x => x.IsActive), d.Key == primary, TeachingComponents.Lecture, true, null, null, ComponentEvidence.None));
        }

        // ── Teaching Assistants ──────────────────────────────────────────
        foreach (var person in people.Where(p => p.All(x => x.Role == StaffRole.TeachingAssistant) && p.Select(x => x.Role).Distinct().Count() == 1))
        {
            var id = person.Key;
            var active = person.All(x => x.IsActive);
            var taught = (facts.Taught.TryGetValue(id, out var t) ? t : TeachingComponents.None) & Both;
            var stored = person.Aggregate(TeachingComponents.None, (set, x) => set | x.Stored) & Both;
            var explicitChoice = stored != TeachingComponents.None && stored != Both;

            RecognizedEntry Unresolved(string reason, TeachingComponents? suggestion) =>
                new(id, StaffRole.TeachingAssistant, active, false, TeachingComponents.None, false, reason, suggestion, ComponentEvidence.None);

            if (courseTa == TeachingComponents.None)
            {
                entries.Add(Unresolved("The course has no Tutorial / Section or Lab, so this TA cannot be tied to a component. Add the component to the course first.", null));
            }
            else if (explicitChoice)
            {
                var comps = stored & courseTa;
                if (comps == TeachingComponents.None)
                {
                    entries.Add(Unresolved("The component recorded for them is not one the course has.", (taught & courseTa) is var s1 && s1 != TeachingComponents.None ? s1 : null));
                }
                else if ((taught & ~stored) != TeachingComponents.None)
                {
                    entries.Add(Unresolved("The component recorded for them does not match the sessions they are scheduled for.", (stored | taught) & courseTa));
                }
                else
                {
                    entries.Add(new RecognizedEntry(id, StaffRole.TeachingAssistant, active, false, comps, true, null, null, ComponentEvidence.Recorded));
                }
            }
            else if (taught != TeachingComponents.None)
            {
                var onCourse = taught & courseTa;
                if ((taught & ~courseTa) != TeachingComponents.None)
                {
                    entries.Add(Unresolved("They are scheduled for a component the course no longer has.", onCourse == TeachingComponents.None ? null : onCourse));
                }
                else
                {
                    entries.Add(new RecognizedEntry(id, StaffRole.TeachingAssistant, active, false, onCourse, true, null, null, ComponentEvidence.Sessions));
                }
            }
            else if (courseTa is TeachingComponents.Tutorial or TeachingComponents.Lab)
            {
                entries.Add(new RecognizedEntry(id, StaffRole.TeachingAssistant, active, false, courseTa, true, null, null, ComponentEvidence.CourseHasOne));
            }
            else
            {
                entries.Add(Unresolved("No session shows whether they teach Tutorials, Labs or both.", null));
            }
        }

        return new RecognizedResult(entries, candidates, primaryReason);
    }
}
