namespace CourseScheduling.Domain;

/// <summary>One person on one course's yearly staff. <c>CurrentRole</c> is the role the person has now (R-STF-06).</summary>
public sealed record AssignedPerson(int StaffId, StaffRole Role, StaffRole CurrentRole, bool IsPrimary, TeachingComponents Components, bool IsActive);

/// <summary>
/// One side of a copy: a course's effective staff in one year. <c>ReviewReason</c> is set when the records leave something for a
/// person to decide, so the side cannot be copied from, or filled into, as it stands.
/// </summary>
public sealed record CopySide(IReadOnlyList<AssignedPerson> People, string? ReviewReason = null)
{
    public bool NeedsReview => ReviewReason is not null;
}

public enum CopyStatus
{
    /// <summary>The target has no staff for the course: the whole assignment would be added.</summary>
    New,

    /// <summary>The target already has exactly this assignment.</summary>
    Same,

    /// <summary>The target has staff that differs: people missing, with different components or primary, or extra.</summary>
    Update,

    /// <summary>Nothing from the source could be copied (everyone was inactive or has nothing left to teach).</summary>
    Skipped,

    /// <summary>The source's own records are not settled, so nothing is copied from it.</summary>
    Review,
}

public sealed record PersonSkip(int StaffId, string Reason);

public sealed record PersonDifference(AssignedPerson Source, AssignedPerson Target);

/// <summary>
/// Everything a copy of one course would do under each mode, worked out in one place so the preview and the real copy cannot differ.
/// <c>AfterFill</c> keeps every existing target person untouched and adds the missing ones; <c>AfterOverwrite</c> is exactly the
/// source. Either is null when that mode would change nothing for this course.
/// </summary>
public sealed record CopyPlan(
    CopyStatus Status,
    string? ReviewReason,
    IReadOnlyList<AssignedPerson> Source,
    IReadOnlyList<PersonSkip> Skipped,
    IReadOnlyList<AssignedPerson> Missing,
    IReadOnlyList<PersonDifference> Differs,
    IReadOnlyList<AssignedPerson> Extra,
    IReadOnlyList<AssignedPerson>? AfterFill,
    string? FillBlocked,
    IReadOnlyList<AssignedPerson>? AfterOverwrite);

/// <summary>
/// Copying a course's yearly staff from one academic year to another (R-STF-18). A person in the source who is inactive, or who would
/// be left with nothing to teach on the course as it is now, is not copied (and is reported). Nothing in the target is ever removed or
/// changed except by the explicit overwrite mode.
/// </summary>
public static class StaffCopyRules
{
    public static CopyPlan Plan(CopySide source, CopySide target, TeachingComponents courseComponents)
    {
        var skipped = new List<PersonSkip>();
        if (source.NeedsReview)
        {
            return new CopyPlan(CopyStatus.Review, source.ReviewReason, source.People, skipped, [], [], target.People, null, null, null);
        }

        var keep = new List<AssignedPerson>();
        foreach (var s in source.People)
        {
            if (!s.IsActive)
            {
                skipped.Add(new PersonSkip(s.StaffId, "inactive: inactive staff cannot be assigned (R-STF-14)"));
                continue;
            }

            // The course's components decide what a TA can still cover; a person left with nothing to teach is skipped, not guessed at.
            var role = s.CurrentRole;
            var comps = role == s.Role ? s.Components : StaffComponents.DefaultFor(role, courseComponents);
            if (role == StaffRole.TeachingAssistant)
            {
                comps &= courseComponents;
                if (comps == TeachingComponents.None)
                {
                    skipped.Add(new PersonSkip(s.StaffId, "the course no longer has the component they taught"));
                    continue;
                }
            }

            keep.Add(s with { Role = role, Components = comps, IsPrimary = s.IsPrimary && role == StaffRole.Doctor });
        }

        // A primary that was skipped leaves the first remaining Doctor in charge.
        if (keep.Any(k => k.Role == StaffRole.Doctor) && !keep.Any(k => k.IsPrimary))
        {
            var first = keep.FindIndex(k => k.Role == StaffRole.Doctor);
            keep[first] = keep[first] with { IsPrimary = true };
        }

        if (keep.Count == 0)
        {
            return new CopyPlan(CopyStatus.Skipped, null, keep, skipped, [], [], target.People, null, null, null);
        }

        if (target.People.Count == 0 && !target.NeedsReview)
        {
            return new CopyPlan(CopyStatus.New, null, keep, skipped, keep, [], [], keep, null, keep);
        }

        var missing = new List<AssignedPerson>();
        var differs = new List<PersonDifference>();
        foreach (var k in keep)
        {
            var t = target.People.FirstOrDefault(p => p.StaffId == k.StaffId);
            if (t is null)
            {
                missing.Add(k);
            }
            else if (t.Role != k.Role || t.Components != k.Components || t.IsPrimary != k.IsPrimary)
            {
                differs.Add(new PersonDifference(k, t));
            }
        }

        var extra = target.People.Where(t => keep.All(k => k.StaffId != t.StaffId)).ToList();
        if (missing.Count == 0 && differs.Count == 0 && extra.Count == 0 && !target.NeedsReview)
        {
            return new CopyPlan(CopyStatus.Same, null, keep, skipped, missing, differs, extra, null, null, null);
        }

        // Fill keeps every existing target person exactly as they are and adds the missing ones. A missing Doctor is only made
        // primary when the target has no Doctor at all, so the target's own primary is never displaced.
        IReadOnlyList<AssignedPerson>? afterFill = null;
        string? blocked = null;
        if (target.NeedsReview)
        {
            blocked = target.ReviewReason;
        }
        else if (missing.Count > 0)
        {
            var targetHasDoctor = target.People.Any(p => p.Role == StaffRole.Doctor);
            afterFill = target.People
                .Concat(missing.Select(m => m with { IsPrimary = m.Role == StaffRole.Doctor && !targetHasDoctor && m.IsPrimary }))
                .ToList();
        }

        return new CopyPlan(CopyStatus.Update, null, keep, skipped, missing, differs, extra, afterFill, blocked, keep);
    }
}
