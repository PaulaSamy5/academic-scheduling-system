using CourseScheduling.Domain;
using CourseScheduling.Domain.LectureSplitting;

namespace CourseScheduling.Api.Features.LectureSplitting;

/// <summary>Which plan: one course offering, for one program and level (Business and Business Technology never share a plan).</summary>
public sealed record LectureSplitScope(int TermId, int OfferingId, int ProgramId, int Level);

public enum LectureSplitStatus
{
    /// <summary>No plan has been saved: the course keeps its normal lecture card.</summary>
    NotCreated = 0,
    Complete = 1,

    /// <summary>The plan no longer fits the groups (a group is unassigned, or a member is no longer eligible). Nothing was changed for the user.</summary>
    NeedsAttention = 2,
}

/// <summary>A group in a plan's context, in the shared group order. IsEligible is false for a planned member that is no longer eligible (archived, moved, audience changed).</summary>
public sealed record SplitGroupDto(
    int Id,
    string Name,
    string DisplayName,
    int? SectionId,
    string? SectionName,
    int? SpecializationId,
    string? SpecializationName,
    int? StudentCount,
    bool IsArchived,
    bool IsEligible);

/// <summary>A lecture session as the plan sees it: its real groups and how they differ from the batch's planned groups.</summary>
public sealed record SplitSessionDto(
    int SessionId,
    int? BatchId,
    TeachingDay Day,
    int StartPeriod,
    int PeriodCount,
    bool IsOnline,
    string? RoomCode,
    IReadOnlyList<int> GroupIds,
    IReadOnlyList<int> AddedGroupIds,
    IReadOnlyList<int> RemovedGroupIds,
    bool DiffersFromPlan);

public sealed record SplitBatchDto(int Id, int Position, string? Label, string DisplayLabel, IReadOnlyList<int> GroupIds, IReadOnlyList<SplitSessionDto> Sessions);

/// <summary>A lecture session that belongs to no batch (imported, or scheduled before the plan), and how it relates to the plan. Never linked unless the user chooses.</summary>
public sealed record UnlinkedSessionDto(SplitSessionDto Session, SessionFit Fit, int? BatchId, int? BatchIndex, bool CanBeLinked);

public sealed record LectureSplitPlanDto(
    int TermId,
    int OfferingId,
    string CourseCode,
    string CourseName,
    int ProgramId,
    string ProgramName,
    int Level,
    int? PlanId,
    int Version,
    LectureSplitStatus Status,
    IReadOnlyList<int> UnassignedGroupIds,
    IReadOnlyList<int> IneligibleGroupIds,
    IReadOnlyList<SplitGroupDto> Groups,
    IReadOnlyList<SplitBatchDto> Batches,
    IReadOnlyList<UnlinkedSessionDto> UnlinkedSessions);

// ── requests ────────────────────────────────────────────────────────────────────────────────────────────────

/// <summary>A batch as submitted. Id is null for a new batch; Label is optional ("Lecture N" when empty).</summary>
public sealed record LectureBatchInputDto(int? Id, string? Label, IReadOnlyList<int> GroupIds);

public sealed record PreviewLectureSplitRequest(IReadOnlyList<LectureBatchInputDto> Batches);

public sealed record RemovalResolutionDto(int SessionId, RemovalAction Action);

/// <summary>Link an existing, unlinked session to the batch at this position of the submitted list. Only on the user's explicit choice.</summary>
public sealed record LinkSessionDto(int SessionId, int BatchIndex);

/// <summary>
/// ExpectedVersion is 0 when creating a plan, otherwise the version the user was looking at. AcknowledgedImpactHash is the hash the
/// preview returned: it is required when the preview said it must be confirmed, and refused when it is out of date.
/// </summary>
public sealed record SaveLectureSplitRequest(
    int ExpectedVersion,
    string? AcknowledgedImpactHash,
    IReadOnlyList<LectureBatchInputDto> Batches,
    IReadOnlyList<RemovalResolutionDto>? Resolutions = null,
    IReadOnlyList<LinkSessionDto>? LinkSessions = null);

public sealed record RemoveLectureSplitRequest(int ExpectedVersion, string? AcknowledgedImpactHash, IReadOnlyList<RemovalResolutionDto>? Resolutions = null);

/// <summary>Link a session to a batch of its course's plan, or (LectureBatchId null) take it out of the plan. Always explicit.</summary>
public sealed record SetSessionBatchRequest(int? LectureBatchId);

// ── preview ─────────────────────────────────────────────────────────────────────────────────────────────────

/// <summary>What one linked session would go through, with enough detail to show it.</summary>
public sealed record SessionImpactDto(
    SplitSessionDto Session,
    int BatchId,
    string BatchLabel,
    SessionImpactKind Kind,
    GroupDrift DriftBefore,
    GroupDrift? DriftAfter);

public sealed record LectureSplitPreviewDto(
    bool IsValid,
    IReadOnlyList<SplitIssue> Issues,
    int CurrentVersion,
    IReadOnlyList<BatchImpact> Batches,
    IReadOnlyList<SessionImpactDto> Sessions,
    IReadOnlyList<UnlinkedSessionDto> UnlinkedSessions,
    IReadOnlyList<int> SessionsNeedingDecision,
    bool RequiresAcknowledgement,
    string ImpactHash);

/// <summary>The details of a refused save (in the ProblemDetails "details" field): a code the UI can act on, the issues, and the current hash/version when the preview is stale.</summary>
public sealed record LectureSplitProblem(string Code, IReadOnlyList<SplitIssue> Issues, string? CurrentImpactHash = null, int? CurrentVersion = null);

// ── summaries for the Timetable page ────────────────────────────────────────────────────────────────────────

public sealed record LectureSplitSummaryBatchDto(int Id, int Position, string? Label, string DisplayLabel, IReadOnlyList<int> GroupIds);

/// <summary>Everything the Timetable needs to build the To Schedule cards and the Needs Attention notice, for one plan.</summary>
public sealed record LectureSplitSummaryDto(
    int PlanId,
    int OfferingId,
    int ProgramId,
    int Level,
    int Version,
    LectureSplitStatus Status,
    IReadOnlyList<int> UnassignedGroupIds,
    IReadOnlyList<int> IneligibleGroupIds,
    IReadOnlyList<LectureSplitSummaryBatchDto> Batches);

/// <summary>A session's batch, as the timetable shows it ("Lecture 2", planned groups, and how the real groups differ).</summary>
public sealed record SessionLectureBatchDto(
    int BatchId,
    int PlanId,
    int Position,
    string? Label,
    string DisplayLabel,
    IReadOnlyList<int> PlannedGroupIds,
    bool DiffersFromPlan,
    IReadOnlyList<int> AddedGroupIds,
    IReadOnlyList<int> RemovedGroupIds);
