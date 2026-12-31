using CourseScheduling.Domain;
using CourseScheduling.Domain.Scheduling;

namespace CourseScheduling.Api.Features.ExcelTimetableImport;

public sealed record ExcelSheetInfoDto(string Name, int RowCount, int ColumnCount, int MergedCellCount);

public sealed record ExcelInspectResultDto(
    string FileName,
    string TermLabel,
    bool TermHasExistingSessions,
    int ExistingSessionCount,
    IReadOnlyList<ExcelSheetInfoDto> Sheets,
    string? SuggestedCoursesSheet,
    string? SuggestedStaffSheet);

/// <summary>Staged new entity created only when the user presses final Confirm (never persisted during Preview).</summary>
public sealed record NewRoomDraft(string Code, RoomType Type);
public sealed record NewStaffDraft(string FullName, StaffRole Role, string? Email = null, EmploymentType EmploymentType = EmploymentType.FullTime);
public sealed record NewCourseDraft(string Code, string Name, int LecturePeriods = 2, IReadOnlyList<SessionType>? Components = null);
public sealed record NewGroupDraft(string Name, int? ProgramId, int? Level, int? StudentCount = null, int? SectionId = null);

public sealed record GroupScopeChoice(int ProgramId, int Level, int? SectionId = null);

public sealed record ExcelGroupScopeOptionDto(int ProgramId, int Level, int? SectionId, string Label);

public sealed record ExcelPlannedGroupDto(
    string Key,
    string Name,
    int ProgramId,
    string ProgramName,
    int Level,
    int? SectionId,
    string? DepartmentName,
    IReadOnlyList<string> Courses);

public sealed record ExcelEntityResolution(
    /// <summary>staff | room | course | group</summary>
    string Kind,
    string Key,
    /// <summary>link | create | tba | skip | scope</summary>
    string Action,
    int? ExistingId = null,
    NewRoomDraft? NewRoom = null,
    NewStaffDraft? NewStaff = null,
    NewCourseDraft? NewCourse = null,
    NewGroupDraft? NewGroup = null,
    GroupScopeChoice? GroupScope = null,
    IReadOnlyList<GroupScopeChoice>? GroupScopes = null);

public sealed record ExcelCellDecision(
    /// <summary>sessionType | noGroup | adjacentMerge | linePair</summary>
    string Kind,
    string Key,
    /// <summary>e.g. "Lecture", "Lab", "Tutorial", "wholeLevel", "skip", "merge", "separate"</summary>
    string Choice);

public sealed record ExcelImportResolutions(
    IReadOnlyList<ExcelEntityResolution>? Entities = null,
    IReadOnlyList<ExcelCellDecision>? Decisions = null);

public sealed record ExcelMatchCandidateDto(int Id, string Label, string Reason, double Score);

public sealed record ExcelEntityIssueDto(
    string Kind,
    string Key,
    string RawText,
    int Occurrences,
    IReadOnlyList<string> CellAddresses,
    /// <summary>fuzzy | unknown | ambiguous | shared</summary>
    string Status,
    IReadOnlyList<ExcelMatchCandidateDto> Candidates,
    bool Resolved,
    string? ResolutionSummary,
    bool RequiresGroupScope = false,
    IReadOnlyList<ExcelGroupScopeOptionDto>? ScopeOptions = null,
    bool IsSharedDefault = false,
    IReadOnlyList<GroupScopeChoice>? SelectedScopes = null);

public sealed record ExcelCellDecisionDto(
    string Kind,
    string Key,
    string Title,
    string Detail,
    IReadOnlyList<string> CellAddresses,
    string? SuggestedChoice,
    IReadOnlyList<ExcelChoiceOptionDto> Options,
    bool Resolved,
    string? Chosen);

public sealed record ExcelChoiceOptionDto(string Value, string Label);

public sealed record ExcelMergeMismatchDto(
    string CellAddress,
    string CoursesMerge,
    string StaffMerge,
    string Detail);

public sealed record ExcelSkippedCellDto(
    string CellAddress,
    string RoomCode,
    string RawCourse,
    string RawStaff,
    string Reason);

public sealed record ExcelPreviewSessionDto(
    string Key,
    string CellAddress,
    TeachingDay Day,
    int StartPeriod,
    int PeriodCount,
    bool IsOnline,
    string? RoomLabel,
    string CourseCode,
    string CourseName,
    SessionType? Type,
    IReadOnlyList<string> Groups,
    IReadOnlyList<string> Staff,
    bool StaffTba,
    bool WholeLevel,
    bool WillImport,
    string? SkipReason,
    IReadOnlyList<SchedulingIssue> Issues,
    IReadOnlyList<string>? Audiences = null);

public sealed record ExcelPreviewTotalsDto(
    int CellsRead,
    int SessionsToCreate,
    int SessionsSkipped,
    int WithConflicts,
    int WithWarnings,
    int PendingEntityDecisions,
    int PendingCellDecisions,
    int MergeMismatches,
    int ExcludedRoomCells,
    int NewRooms,
    int NewStaff,
    int NewCourses,
    int NewGroups);

public sealed record ExcelAutoMatchedItemDto(
    string Kind,
    string Key,
    string RawText,
    string MatchedLabel,
    int Occurrences);

public sealed record ExcelImportPreviewDto(
    string FileName,
    string TermLabel,
    string CoursesSheet,
    string StaffSheet,
    bool TermHasExistingSessions,
    int ExistingSessionCount,
    bool CanCommit,
    ExcelPreviewTotalsDto Totals,
    IReadOnlyList<ExcelEntityIssueDto> EntityIssues,
    IReadOnlyList<ExcelCellDecisionDto> CellDecisions,
    IReadOnlyList<ExcelMergeMismatchDto> MergeMismatches,
    IReadOnlyList<ExcelSkippedCellDto> SkippedCells,
    IReadOnlyList<ExcelPreviewSessionDto> Sessions,
    IReadOnlyList<ExcelAutoMatchedItemDto>? AutoMatched = null,
    IReadOnlyList<ExcelPlannedGroupDto>? GroupsToCreate = null,
    IReadOnlyList<ExcelGroupScopeOptionDto>? GroupScopeOptions = null);

public sealed record ExcelImportCommitResultDto(
    int RoomsCreated,
    int StaffCreated,
    int CoursesCreated,
    int GroupsCreated,
    int OfferingsCreated,
    int SessionsCreated,
    int SessionsSkipped,
    int WarningsCount);
