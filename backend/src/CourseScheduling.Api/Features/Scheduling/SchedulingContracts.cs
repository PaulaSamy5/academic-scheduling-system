using CourseScheduling.Api.Features.AcademicYears;
using CourseScheduling.Api.Features.LectureSplitting;
using CourseScheduling.Domain;
using CourseScheduling.Domain.Scheduling;

namespace CourseScheduling.Api.Features.Scheduling;

/// <summary>A session as composed in the scheduling workspace. Day/StartPeriod are empty while only previewing the week.</summary>
public sealed record SessionDraft(
    int OfferingId,
    SessionType Type,
    bool IsOnline,
    TeachingDay? Day,
    int? StartPeriod,
    int PeriodCount,
    int? RoomId,
    string? SplitLabel,
    IReadOnlyList<SessionGroupInput> Groups,
    IReadOnlyList<int> OfferingStaffIds,
    RoomAssignment RoomStatus = RoomAssignment.Confirmed,   // Tba: RoomId stays null on purpose (R-ROOM-07); NeedsReview: RoomId is provisional (R-ROOM-08)
    int? LectureBatchId = null);                            // Lecture Splitting: set on a new session to link it; on an update null means "unchanged" (a link is only changed through its own endpoint)

public sealed record SessionGroupInput(int GroupId, Participation Participation, int? PartStudentCount);

public sealed record CheckPlacementRequest(int? SessionId, SessionDraft Draft);

public sealed record RoomOptionDto(int Id, string Code, RoomType Type);

/// <summary>A teaching-staff option for the session being composed, with why it may not be selectable.</summary>
public sealed record StaffOptionDto(
    int OfferingStaffId,
    int StaffId,
    string FullName,
    StaffRole Role,
    bool IsPrimaryDoctor,
    bool IsActive,
    bool CanTeachType,
    bool IsBusy,
    EmploymentType EmploymentType,
    AvailabilityStatus AvailabilityStatus,
    IReadOnlyList<TeachingDay> AvailableDays);

public sealed record PlacementCheckDto(
    bool IsAllowed,
    IReadOnlyList<SchedulingIssue> Issues,
    IReadOnlyList<RoomOptionDto> AvailableRooms,
    IReadOnlyList<StaffOptionDto> StaffOptions);

public sealed record SessionGroupDto(
    int GroupId,
    string Name,
    string DisplayName,
    int? ProgramId,
    int? SpecializationId,
    int? Level,
    Participation Participation,
    int? PartStudentCount);

public sealed record SessionStaffDto(int OfferingStaffId, int StaffId, string FullName, StaffRole Role, bool IsActive);

public sealed record SessionDto(
    int Id,
    int OfferingId,
    int CourseId,
    string CourseCode,
    string CourseName,
    SessionType Type,
    bool IsOnline,
    TeachingDay Day,
    int StartPeriod,
    int PeriodCount,
    int? RoomId,
    string? RoomCode,
    RoomAssignment RoomStatus,
    string? SplitLabel,
    IReadOnlyList<SessionGroupDto> Groups,
    IReadOnlyList<SessionStaffDto> Staff,
    bool IsStaffPending,
    IReadOnlyList<SchedulingIssue> Issues,
    SessionLectureBatchDto? LectureBatch = null);

public sealed record TimetableDto(TermDto Term, IReadOnlyList<SessionDto> Sessions);

/// <summary>A saved session whose length differs from R-SES-12. Reported only; never changed automatically.</summary>
public sealed record DurationIssueDto(int SessionId, string CourseCode, SessionType Type, TeachingDay Day, int StartPeriod, int ActualPeriods, int ExpectedPeriods, string HowToFix);

/// <summary>What filling TBA sessions from the staff-to-group links did (R-STF-19): how many got staff, and which stayed TBA and why.</summary>
public sealed record StaffFillResult(int Filled, IReadOnlyList<string> Skipped);
