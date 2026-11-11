using System.Security.Cryptography;
using System.Text;

namespace CourseScheduling.Domain.LectureSplitting;

/// <summary>A saved lecture session of the offering, reduced to what the plan cares about. BatchId is null while it is not linked to a batch.</summary>
public sealed record OfferingLectureSession(int SessionId, int? BatchId, IReadOnlyList<int> GroupIds);

/// <summary>How a session's real groups differ from its batch's planned groups. Added = attends but is not planned; Removed = planned but does not attend.</summary>
public sealed record GroupDrift(IReadOnlyList<int> Added, IReadOnlyList<int> Removed)
{
    public bool IsNone => Added.Count == 0 && Removed.Count == 0;
}

public enum BatchChange { Unchanged = 0, Changed = 1, Removed = 2, Added = 3 }

public sealed record BatchImpact(int? BatchId, int? NewIndex, BatchChange Change, IReadOnlyList<int> GroupsAdded, IReadOnlyList<int> GroupsRemoved);

public enum SessionImpactKind
{
    /// <summary>Its batch did not change.</summary>
    Unaffected = 0,

    /// <summary>Its batch changed and the session's groups now equal the new plan: any difference there was is gone. Nothing about the session changes.</summary>
    NowMatchesPlan = 1,

    /// <summary>Its batch changed and the session's groups no longer equal the plan. The session is kept as it is and shown as "differs from plan".</summary>
    NowDiffersFromPlan = 2,

    /// <summary>Its batch is being removed. The user must choose what happens to the session (detach or delete); it is never decided for them.</summary>
    BatchRemoved = 3,
}

public sealed record SessionImpact(int SessionId, int BatchId, SessionImpactKind Kind, GroupDrift DriftBefore, GroupDrift? DriftAfter);

/// <summary>How an existing session that is not linked to a batch relates to a proposed plan.</summary>
public enum SessionFit
{
    /// <summary>It has no groups (a whole-level cohort). Never linked automatically.</summary>
    Groupless = 0,

    /// <summary>Its groups are exactly one batch's groups. May be linked, when the user ticks it.</summary>
    ExactMatch = 1,

    /// <summary>Its groups are some of one batch's groups. May be linked, when the user ticks it; it then shows as differing from the plan.</summary>
    SubsetOfOneBatch = 2,

    /// <summary>Its groups come from more than one batch. Never linked: it stays as it is, marked "not linked to a lecture batch".</summary>
    CrossesBatches = 3,

    /// <summary>It has groups that no batch contains (outside the plan). Never linked.</summary>
    HasGroupsOutsidePlan = 4,
}

public sealed record SessionClassification(int SessionId, SessionFit Fit, int? BatchIndex, IReadOnlyList<int> BatchIndexesTouched)
{
    /// <summary>Only an exact or partial match can be linked, and only on the user's explicit choice.</summary>
    public bool CanBeLinked => Fit is SessionFit.ExactMatch or SessionFit.SubsetOfOneBatch;
}

public enum RemovalAction { Detach = 0, Delete = 1 }

public sealed record LectureSplitImpactResult(
    IReadOnlyList<BatchImpact> Batches,
    IReadOnlyList<SessionImpact> Sessions,
    IReadOnlyList<SessionClassification> UnlinkedSessions,
    string Hash)
{
    /// <summary>Linked sessions whose batch is being removed: each needs a decision before the plan can be saved.</summary>
    public IReadOnlyList<int> SessionsNeedingDecision => Sessions.Where(s => s.Kind == SessionImpactKind.BatchRemoved).Select(s => s.SessionId).ToList();

    /// <summary>True when saving would leave a linked session differing from the plan or detached/deleted: the user must confirm explicitly.</summary>
    public bool RequiresAcknowledgement => Sessions.Any(s => s.Kind is SessionImpactKind.NowDiffersFromPlan or SessionImpactKind.BatchRemoved);
}

/// <summary>
/// What a change to a distribution does to sessions that already exist. It only describes; it never changes anything.
/// The original user-defined plan (batch groups) and the real attendance (session groups) stay separate, so any difference is
/// always visible as drift instead of being overwritten.
/// </summary>
public static class LectureSplitImpact
{
    public static GroupDrift Drift(IEnumerable<int> planned, IEnumerable<int> actual)
    {
        var plan = planned.ToHashSet();
        var real = actual.ToHashSet();
        return new GroupDrift(real.Where(id => !plan.Contains(id)).Order().ToList(), plan.Where(id => !real.Contains(id)).Order().ToList());
    }

    /// <summary>
    /// Compares the saved plan with a proposed one (batches are matched by id; a null id is a new batch) and says what each saved
    /// session of the offering would go through. Sessions linked to an unchanged batch are untouched; sessions not linked to any
    /// batch are only classified, so the user can decide later.
    /// </summary>
    public static LectureSplitImpactResult Compute(
        IReadOnlyList<SavedBatch> saved, IReadOnlyList<BatchInput> proposed, IReadOnlyList<OfferingLectureSession> sessions)
    {
        var savedById = saved.ToDictionary(b => b.Id);
        var proposedById = new Dictionary<int, (BatchInput Batch, int Index)>();
        for (var i = 0; i < proposed.Count; i++)
        {
            if (proposed[i].Id is { } id) proposedById.TryAdd(id, (proposed[i], i));
        }

        var batches = new List<BatchImpact>();
        for (var i = 0; i < proposed.Count; i++)
        {
            var batch = proposed[i];
            if (batch.Id is { } id && savedById.TryGetValue(id, out var before))
            {
                var drift = Drift(before.GroupIds, batch.GroupIds);   // added/removed relative to the old plan
                batches.Add(new BatchImpact(id, i, drift.IsNone ? BatchChange.Unchanged : BatchChange.Changed, drift.Added, drift.Removed));
            }
            else
            {
                batches.Add(new BatchImpact(null, i, BatchChange.Added, batch.GroupIds, []));
            }
        }

        foreach (var removed in saved.Where(b => !proposedById.ContainsKey(b.Id)))
        {
            batches.Add(new BatchImpact(removed.Id, null, BatchChange.Removed, [], removed.GroupIds));
        }

        var sessionImpacts = new List<SessionImpact>();
        foreach (var session in sessions.Where(s => s.BatchId is not null && savedById.ContainsKey(s.BatchId.Value)))
        {
            var batchId = session.BatchId!.Value;
            var driftBefore = Drift(savedById[batchId].GroupIds, session.GroupIds);
            if (!proposedById.TryGetValue(batchId, out var now))
            {
                sessionImpacts.Add(new SessionImpact(session.SessionId, batchId, SessionImpactKind.BatchRemoved, driftBefore, null));
                continue;
            }

            var driftAfter = Drift(now.Batch.GroupIds, session.GroupIds);
            var planChanged = !Drift(savedById[batchId].GroupIds, now.Batch.GroupIds).IsNone;
            var kind = !planChanged ? SessionImpactKind.Unaffected : driftAfter.IsNone ? SessionImpactKind.NowMatchesPlan : SessionImpactKind.NowDiffersFromPlan;
            sessionImpacts.Add(new SessionImpact(session.SessionId, batchId, kind, driftBefore, driftAfter));
        }

        var unlinked = Classify(proposed, sessions.Where(s => s.BatchId is null).ToList());
        var ordered = sessionImpacts.OrderBy(s => s.SessionId).ToList();
        return new LectureSplitImpactResult(batches, ordered, unlinked, HashOf(ordered, proposed));
    }

    /// <summary>
    /// Sorts sessions that are not linked to a batch against a plan. Nothing is linked here: a session that spans several batches,
    /// has no groups or holds groups outside the plan is reported and left exactly as it is.
    /// </summary>
    public static IReadOnlyList<SessionClassification> Classify(IReadOnlyList<BatchInput> plan, IReadOnlyList<OfferingLectureSession> unlinkedSessions)
    {
        var batchOfGroup = new Dictionary<int, int>();
        for (var i = 0; i < plan.Count; i++)
        {
            foreach (var groupId in plan[i].GroupIds) batchOfGroup.TryAdd(groupId, i);
        }

        var result = new List<SessionClassification>();
        foreach (var session in unlinkedSessions.OrderBy(s => s.SessionId))
        {
            var groups = session.GroupIds.Distinct().ToList();
            if (groups.Count == 0)
            {
                result.Add(new SessionClassification(session.SessionId, SessionFit.Groupless, null, []));
                continue;
            }

            var touched = groups.Where(batchOfGroup.ContainsKey).Select(id => batchOfGroup[id]).Distinct().Order().ToList();
            var outside = groups.Any(id => !batchOfGroup.ContainsKey(id));
            if (touched.Count > 1)
            {
                result.Add(new SessionClassification(session.SessionId, SessionFit.CrossesBatches, null, touched));
            }
            else if (outside || touched.Count == 0)
            {
                result.Add(new SessionClassification(session.SessionId, SessionFit.HasGroupsOutsidePlan, null, touched));
            }
            else
            {
                var index = touched[0];
                var exact = groups.Count == plan[index].GroupIds.Distinct().Count();
                result.Add(new SessionClassification(session.SessionId, exact ? SessionFit.ExactMatch : SessionFit.SubsetOfOneBatch, index, touched));
            }
        }

        return result;
    }

    /// <summary>Whether a session may be linked to a batch when an existing session is adopted: its groups must all be that batch's groups.</summary>
    public static bool CanAdopt(IEnumerable<int> sessionGroupIds, IEnumerable<int> batchGroupIds)
    {
        var session = sessionGroupIds.ToList();
        var batch = batchGroupIds.ToHashSet();
        return session.Count > 0 && session.All(batch.Contains);
    }

    /// <summary>Every session of a removed batch needs exactly one decision, and a decision may only name such a session.</summary>
    public static IReadOnlyList<SplitIssue> CheckResolutions(LectureSplitImpactResult impact, IReadOnlyDictionary<int, RemovalAction> resolutions)
    {
        var issues = new List<SplitIssue>();
        var needed = impact.SessionsNeedingDecision;
        foreach (var id in needed.Where(id => !resolutions.ContainsKey(id)))
        {
            issues.Add(new SplitIssue(SplitIssueCodes.RemovalUnresolved, $"Session #{id} belongs to a lecture that is being removed. Choose to keep it unlinked or to delete it."));
        }

        foreach (var id in resolutions.Keys.Where(id => !needed.Contains(id)))
        {
            issues.Add(new SplitIssue(SplitIssueCodes.ResolutionNotNeeded, $"Session #{id} does not belong to a removed lecture."));
        }

        return issues;
    }

    /// <summary>
    /// A fingerprint of the consequences for existing sessions. The preview returns it and the save must send it back: if a
    /// session or the plan changed in between, the hash differs and the confirmation no longer counts.
    /// </summary>
    private static string HashOf(IReadOnlyList<SessionImpact> sessions, IReadOnlyList<BatchInput> proposed)
    {
        var lines = new List<string>();
        foreach (var s in sessions.Where(s => s.Kind != SessionImpactKind.Unaffected))
        {
            lines.Add($"s|{s.SessionId}|{s.BatchId}|{s.Kind}|{string.Join(',', s.DriftBefore.Added)}/{string.Join(',', s.DriftBefore.Removed)}|{(s.DriftAfter is null ? "-" : $"{string.Join(',', s.DriftAfter.Added)}/{string.Join(',', s.DriftAfter.Removed)}")}");
        }

        foreach (var b in proposed.Where(b => b.Id is not null))
        {
            lines.Add($"b|{b.Id}|{string.Join(',', b.GroupIds.Order())}");
        }

        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', lines.Order(StringComparer.Ordinal))));
        return Convert.ToHexString(bytes, 0, 12).ToLowerInvariant();
    }
}
