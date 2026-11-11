namespace CourseScheduling.Domain.LectureSplitting;

/// <summary>A batch as the user defines it. Id is null for a batch that does not exist yet. Membership is always explicit group ids.</summary>
public sealed record BatchInput(int? Id, string? Label, IReadOnlyList<int> GroupIds);

/// <summary>A batch as saved.</summary>
public sealed record SavedBatch(int Id, int Position, string? Label, IReadOnlyList<int> GroupIds);

/// <summary>A problem with a proposed distribution. BatchIndex is the 0-based position in the submitted list.</summary>
public sealed record SplitIssue(string Code, string Message, int? BatchIndex = null, int? GroupId = null);

/// <summary>Stable codes the API and UI can rely on.</summary>
public static class SplitIssueCodes
{
    public const string NoBatches = "SplitNoBatches";
    public const string TooManyBatches = "SplitTooManyBatches";
    public const string EmptyBatch = "SplitEmptyBatch";
    public const string GroupDuplicated = "SplitGroupDuplicated";
    public const string GroupNotEligible = "SplitGroupNotEligible";
    public const string GroupUnassigned = "SplitGroupUnassigned";
    public const string LabelTooLong = "SplitLabelTooLong";
    public const string BatchDuplicated = "SplitBatchDuplicated";
    public const string RemovalUnresolved = "SplitRemovalUnresolved";
    public const string ResolutionNotNeeded = "SplitResolutionNotNeeded";
    public const string BatchUnknown = "SplitBatchUnknown";
    public const string LinkNotAllowed = "SplitLinkNotAllowed";
    public const string VersionStale = "SplitVersionStale";
    public const string ImpactStale = "SplitImpactStale";
    public const string ImpactNotAcknowledged = "SplitImpactNotAcknowledged";
}

public enum RangeError
{
    None = 0,
    FromNotInList = 1,
    ToNotInList = 2,
    ToBeforeFrom = 3,
}

public sealed record RangeResult(IReadOnlyList<int> GroupIds, RangeError Error)
{
    public bool IsValid => Error == RangeError.None;
}

/// <summary>A stretch of consecutive groups (in the group order) that all belong to one batch.</summary>
public sealed record GroupRun(int FirstGroupId, int LastGroupId, int Count);

/// <summary>Where a saved plan no longer fits today's groups (decision 4: shown, never silently repaired).</summary>
public sealed record PlanHealth(IReadOnlyList<int> UnassignedGroupIds, IReadOnlyList<int> IneligibleGroupIds)
{
    public bool NeedsAttention => UnassignedGroupIds.Count > 0 || IneligibleGroupIds.Count > 0;
}

/// <summary>
/// The rules of a manual lecture distribution. Pure (no database), like <c>ConflictEngine</c>: the caller supplies the eligible
/// groups already in the group order, and nothing here ever decides a distribution. It only checks one and helps express it.
/// </summary>
public static class LectureSplitRules
{
    public const int MaxLabelLength = 50;

    /// <summary>
    /// Checks a distribution for saving. Every eligible group must be in exactly one batch; no batch may be empty or hold a
    /// group twice, a group of another batch, or a group outside the eligible list. Returns every problem found (empty = valid).
    /// </summary>
    public static IReadOnlyList<SplitIssue> Validate(IReadOnlyList<SplitGroup> eligibleOrdered, IReadOnlyList<BatchInput> batches)
    {
        var issues = new List<SplitIssue>();
        var eligible = eligibleOrdered.ToDictionary(g => g.Id);
        string Name(int id) => eligible.TryGetValue(id, out var g) ? g.Name : $"Group #{id}";

        if (batches.Count == 0)
        {
            issues.Add(new SplitIssue(SplitIssueCodes.NoBatches, "Add at least one lecture."));
            return issues;
        }

        if (batches.Count > eligibleOrdered.Count)
        {
            issues.Add(new SplitIssue(SplitIssueCodes.TooManyBatches,
                $"There are {batches.Count} lectures but only {eligibleOrdered.Count} group{(eligibleOrdered.Count == 1 ? "" : "s")} to share between them."));
        }

        foreach (var duplicate in batches.Where(b => b.Id is not null).GroupBy(b => b.Id).Where(g => g.Count() > 1))
        {
            issues.Add(new SplitIssue(SplitIssueCodes.BatchDuplicated, $"Lecture #{duplicate.Key} is listed more than once."));
        }

        var owner = new Dictionary<int, int>();   // group id -> index of the first batch that holds it
        for (var i = 0; i < batches.Count; i++)
        {
            var batch = batches[i];
            var number = i + 1;

            if (batch.Label is { } label && label.Trim().Length > MaxLabelLength)
            {
                issues.Add(new SplitIssue(SplitIssueCodes.LabelTooLong, $"Lecture {number}: the name can be at most {MaxLabelLength} characters.", i));
            }

            if (batch.GroupIds.Count == 0)
            {
                issues.Add(new SplitIssue(SplitIssueCodes.EmptyBatch, $"Lecture {number} has no groups.", i));
                continue;
            }

            var seenHere = new HashSet<int>();
            foreach (var groupId in batch.GroupIds)
            {
                if (!seenHere.Add(groupId))
                {
                    issues.Add(new SplitIssue(SplitIssueCodes.GroupDuplicated, $"Lecture {number} lists {Name(groupId)} more than once.", i, groupId));
                    continue;
                }

                if (!eligible.ContainsKey(groupId))
                {
                    issues.Add(new SplitIssue(SplitIssueCodes.GroupNotEligible, $"{Name(groupId)} is not in this course's audience for this program and level.", i, groupId));
                    continue;
                }

                if (owner.TryGetValue(groupId, out var first))
                {
                    issues.Add(new SplitIssue(SplitIssueCodes.GroupDuplicated, $"{Name(groupId)} is in Lecture {first + 1} and Lecture {number}. A group can attend only one lecture of this course.", i, groupId));
                    continue;
                }

                owner[groupId] = i;
            }
        }

        foreach (var group in eligibleOrdered.Where(g => !owner.ContainsKey(g.Id)))
        {
            issues.Add(new SplitIssue(SplitIssueCodes.GroupUnassigned, $"{group.Name} is not in any lecture yet.", null, group.Id));
        }

        return issues;
    }

    /// <summary>
    /// The groups from <paramref name="fromId"/> to <paramref name="toId"/> inclusive, by position in the group order (never by name).
    /// A To that comes before From is an error, never silently swapped.
    /// </summary>
    public static RangeResult ExpandRange(IReadOnlyList<int> orderedGroupIds, int fromId, int toId)
    {
        var from = IndexOf(orderedGroupIds, fromId);
        var to = IndexOf(orderedGroupIds, toId);
        if (from < 0) return new RangeResult([], RangeError.FromNotInList);
        if (to < 0) return new RangeResult([], RangeError.ToNotInList);
        if (to < from) return new RangeResult([], RangeError.ToBeforeFrom);
        return new RangeResult(orderedGroupIds.Skip(from).Take(to - from + 1).ToList(), RangeError.None);
    }

    /// <summary>
    /// The consecutive stretches of <paramref name="memberIds"/> in the group order. A batch that is one run reopens as a
    /// From/To range ("A–F"); several runs mean a custom pick ("A–C, F"). Members not in the order are ignored.
    /// </summary>
    public static IReadOnlyList<GroupRun> Runs(IReadOnlyList<int> orderedGroupIds, IEnumerable<int> memberIds)
    {
        var members = memberIds.ToHashSet();
        var runs = new List<GroupRun>();
        int? first = null, last = null;
        var count = 0;
        foreach (var id in orderedGroupIds)
        {
            if (members.Contains(id))
            {
                first ??= id;
                last = id;
                count++;
                continue;
            }

            if (first is { } f)
            {
                runs.Add(new GroupRun(f, last!.Value, count));
                first = null;
                count = 0;
            }
        }

        if (first is { } tail)
        {
            runs.Add(new GroupRun(tail, last!.Value, count));
        }

        return runs;
    }

    /// <summary>
    /// How a saved plan stands against today's eligible groups: groups that became eligible and are in no batch (new group,
    /// unarchived, audience widened), and batch members that stopped being eligible (archived, audience narrowed, wrong
    /// year). Either makes the plan "Needs attention". Nothing is repaired here.
    /// </summary>
    public static PlanHealth Health(IReadOnlyList<SplitGroup> eligibleOrdered, IReadOnlyList<SavedBatch> saved)
    {
        var assigned = saved.SelectMany(b => b.GroupIds).ToHashSet();
        var eligibleIds = eligibleOrdered.Select(g => g.Id).ToHashSet();
        var unassigned = eligibleOrdered.Where(g => !assigned.Contains(g.Id)).Select(g => g.Id).ToList();
        var ineligible = saved.SelectMany(b => b.GroupIds).Where(id => !eligibleIds.Contains(id)).Distinct().Order().ToList();
        return new PlanHealth(unassigned, ineligible);
    }

    private static int IndexOf(IReadOnlyList<int> list, int id)
    {
        for (var i = 0; i < list.Count; i++)
        {
            if (list[i] == id) return i;
        }

        return -1;
    }
}
