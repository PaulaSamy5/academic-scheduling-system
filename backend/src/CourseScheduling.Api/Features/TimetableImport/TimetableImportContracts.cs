using CourseScheduling.Domain;

namespace CourseScheduling.Api.Features.TimetableImport;

/// <summary>
/// The review report. Everything the scheduler needs to decide whether to import, in their language:
/// what will be created, what was recognised, what still needs a choice, and what clashes.
/// Producing it writes nothing to the database.
/// </summary>
public sealed record ImportPreviewDto(
    string FileName,
    string TermLabel,
    ImportTotalsDto Totals,
    IReadOnlyList<PlannedCreationDto> WillCreate,
    IReadOnlyList<MatchSummaryDto> Matched,
    IReadOnlyList<ImportIssueDto> NeedsAttention,
    IReadOnlyList<ImportConflictDto> Conflicts,
    IReadOnlyList<ImportSessionDto> Sessions);

public sealed record ImportTotalsDto(
    int ClassesRead,
    int Sessions,
    int WillImport,
    int Skipped,
    int AlreadyOnTimetable,
    int WithWarnings,
    int StaffPending,
    int NeedsAttention);

/// <summary>A kind of record the import would add, with examples so the count is not taken on trust.</summary>
public sealed record PlannedCreationDto(
    string RecordType,
    int AlreadyThere,
    int WillBeAdded,
    IReadOnlyList<string> Examples);

/// <summary>How well one kind of thing in the file lined up with what the system already knows.</summary>
public sealed record MatchSummaryDto(
    string RecordType,
    int Recognised,
    int NotRecognised,
    IReadOnlyList<string> NotRecognisedExamples);

public enum ImportIssueKind
{
    /// <summary>A name in the file matches more than one person.</summary>
    AmbiguousStaff = 0,

    /// <summary>A name in the file matches nobody.</summary>
    UnknownStaff = 1,

    /// <summary>The room written in the file is not a room the system knows.</summary>
    UnknownRoom = 2,

    /// <summary>No room is written at all, and a class held in person must have one.</summary>
    MissingRoom = 3,

    /// <summary>No course code is written, so the class cannot be attached to a course.</summary>
    MissingCourseCode = 4,

    /// <summary>The file names an existing course differently from the catalogue.</summary>
    CourseNameDiffers = 5,
}

public sealed record ImportIssueOptionDto(string Value, string Label);

/// <summary>
/// Something the system will not decide on its own. It is shown once with the number of classes it
/// affects, never once per row. <see cref="Blocking"/> marks the cases the database cannot store at all,
/// so those classes are left out unless a choice is made.
/// </summary>
public sealed record ImportIssueDto(
    string Id,
    ImportIssueKind Kind,
    string Title,
    string Detail,
    IReadOnlyList<string> Where,
    int AffectedClasses,
    bool Blocking,
    string? SuggestedValue,
    string WhatHappensIfIgnored,
    IReadOnlyList<ImportIssueOptionDto> Options);

/// <summary>A clash the import will carry in and mark, rather than refuse (R-TERM-06's "a copy is a draft").</summary>
public sealed record ImportConflictDto(
    string Code,
    string RuleId,
    string Message,
    string Where);

public sealed record ImportSessionDto(
    int Index,
    string? CourseCode,
    string? CourseName,
    SessionType Type,
    TeachingDay Day,
    int StartPeriod,
    int PeriodCount,
    string? RoomCode,
    IReadOnlyList<string> Staff,
    IReadOnlyList<string> Groups,
    bool StaffPending,
    bool WillImport,
    string? SkipReason,
    IReadOnlyList<string> Warnings);

/// <summary>One answer to an <see cref="ImportIssueDto"/>. A null choice means "leave it as it is".</summary>
public sealed record ImportResolutionDto(string IssueId, string? Choice);

public sealed record ImportCommitResultDto(
    int ProgramsCreated,
    int SpecializationsCreated,
    int DepartmentsCreated,
    int GroupsCreated,
    int CoursesCreated,
    int OfferingsCreated,
    int StaffAssignmentsCreated,
    int SessionsCreated,
    int SessionsSkipped,
    int SessionsAlreadyPresent,
    int SessionsWithWarnings);
