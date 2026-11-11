using System.Text.Json;
using CourseScheduling.Domain;
using CourseScheduling.Domain.Planning;
using CourseScheduling.Domain.Planning.Chat;
using CourseScheduling.Domain.Scheduling;

namespace CourseScheduling.Api.Features.Planner;

/// <summary>What the planner works on. Empty lists mean "all". Nothing outside this scope is ever moved.</summary>
public sealed record PlannerScopeDto(
    IReadOnlyList<int>? ProgramIds = null,
    IReadOnlyList<int>? Levels = null,
    IReadOnlyList<int>? OfferingIds = null,
    bool IncludeScheduled = true,
    bool IncludeUnscheduled = true);

public sealed record PlacementDto(string Key, TeachingDay Day, int StartPeriod, int? RoomId);

public sealed record PlannerRunRequest(PlannerScopeDto? Scope, PlannerConfig? Config, IReadOnlyList<PlacementDto>? Pinned = null, bool AllowPartial = false, IReadOnlyList<ChatDirective>? Directives = null);

public sealed record PlannerValidateRequest(PlannerScopeDto? Scope, PlannerConfig? Config, IReadOnlyList<PlacementDto> Placements, IReadOnlyList<ChatDirective>? Directives = null);

public sealed record PlannerApplyRequest(PlannerScopeDto? Scope, PlannerConfig? Config, IReadOnlyList<PlacementDto> Placements, bool Confirm, IReadOnlyList<ChatDirective>? Directives = null);

public sealed record PlannerGroupDto(int GroupId, string Name, string DisplayName, int? ProgramId, int? Level, int? SpecializationId);

public sealed record PlannerStaffDto(int StaffId, int OfferingStaffId, string Name, StaffRole Role);

public sealed record PlannerRoomDto(int Id, string Code, RoomType Type);

/// <summary>One thing to place: who attends, who teaches, how long. Only the day, start period and room are the planner's to choose.</summary>
public sealed record PlannerUnitDto(
    string Key,
    int? SessionId,
    bool IsNew,
    int OfferingId,
    int CourseId,
    string CourseCode,
    string CourseName,
    SessionType Type,
    int PeriodCount,
    bool IsOnline,
    IReadOnlyList<PlannerGroupDto> Groups,
    IReadOnlyList<PlannerStaffDto> Staff,
    int? LectureBatchId,
    string? BatchLabel,
    IReadOnlyList<int>? PlannedGroupIds,
    PlacementDto? Current);

public sealed record PlannerPreviewDto(
    IReadOnlyList<PlannerUnitDto> Units,
    IReadOnlyList<PlannerRoomDto> Rooms,
    IReadOnlyList<PlanDiagnostic> Diagnostics,
    bool Blocked,
    int KeptInPlace,
    int ExistingUnits,
    int NewUnits,
    PlannerConfig Config);

/// <summary>What the conflict engine says about the finished candidate. Every placement is made through the engine, and this checks the whole arrangement again.</summary>
public sealed record CandidateCheckDto(string CandidateId, int Conflicts, int Warnings);

public sealed record PlannerGenerateDto(
    IReadOnlyList<PlannerUnitDto> Units,
    IReadOnlyList<PlannerRoomDto> Rooms,
    IReadOnlyList<PlanDiagnostic> Diagnostics,
    bool Blocked,
    IReadOnlyList<PlanCandidate> Candidates,
    IReadOnlyList<CandidateCheckDto> Checks,
    int ElapsedMs,
    int KeptInPlace,
    PlannerConfig Config);

public sealed record PlannerValidateDto(
    bool IsValid,
    int Conflicts,
    int Warnings,
    IReadOnlyList<UnitValidation> Units,
    IReadOnlyList<string> PlanIssues,
    PlanMetrics Metrics,
    IReadOnlyList<string> MissingKeys,
    IReadOnlyList<string> UnknownKeys);

public sealed record PlannerApplyDto(int Updated, int Created, int Unchanged, int NotPlaced);

public sealed record PlanDraftSummaryDto(int Id, int TermId, string Name, string? CreatedBy, DateTime CreatedAtUtc, DateTime UpdatedAtUtc);

public sealed record PlanDraftDto(int Id, int TermId, string Name, string? CreatedBy, DateTime CreatedAtUtc, DateTime UpdatedAtUtc, JsonElement Payload);

public sealed record SavePlanDraftRequest(string Name, JsonElement Payload);

// ── the chat ─────────────────────────────────────────────────────────────────

public sealed record ChatPendingDto(string Kind, Dictionary<string, string> Data);

public sealed record ChatContextDto(int? SelectedGroupId, int? SelectedStaffId);

/// <summary>One message of the chat. Everything the server needs to understand it comes with it, so the server keeps no conversation: the requests so far, the draft as it is now, and what is selected.</summary>
public sealed record ChatRequestDto(
    string? Message,
    string? Language,
    PlannerScopeDto? Scope,
    IReadOnlyList<ChatDirective>? Directives,
    IReadOnlyList<PlacementDto>? Working,
    ChatContextDto? Context,
    ChatPendingDto? Pending,
    string? Choice,
    bool Initial = false);

public sealed record ChatOptionDto(string Value, string Label);

public sealed record ChatQuestionDto(string Kind, string Text, IReadOnlyList<ChatOptionDto> Options, IReadOnlyDictionary<string, string> Data);

public sealed record ChatChangeDto(string Key, string Title, PlacementDto? From, PlacementDto To);

public sealed record RequestNoteDto(string Id, string Text);

/// <summary>The draft as the screen needs it: the sessions, where each one is, and the weekly days of every group.</summary>
public sealed record ChatPlanDto(
    IReadOnlyList<PlannerUnitDto> Units,
    IReadOnlyList<PlannerRoomDto> Rooms,
    IReadOnlyList<PlacementDto> Placements,
    IReadOnlyList<UnscheduledUnit> Unscheduled,
    IReadOnlyList<GroupDaysInfo> GroupDays,
    IReadOnlyList<StaffDays> StaffDays);

/// <summary>Outcome: generated (first timetable), applied (the draft changed), question (waiting for one short answer), rejected (cannot be done, draft unchanged), info.</summary>
public sealed record ChatResponseDto(
    string Outcome,
    string Reply,
    IReadOnlyList<string> Notes,
    ChatQuestionDto? Question,
    IReadOnlyList<ChatDirective> Directives,
    IReadOnlyList<RequestNoteDto> Requests,
    ChatPlanDto? Plan,
    IReadOnlyList<ChatChangeDto> Changes);
