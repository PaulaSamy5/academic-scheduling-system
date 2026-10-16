namespace CourseScheduling.Api.Features.CourseAudienceImport;

/// <summary>
/// The review report for a Course &amp; Audience workbook. Building it writes nothing to the database. Every row of the
/// Course Catalog and Audience Mapping sheets appears once, with what would happen to it and why.
/// </summary>
public sealed record AudienceImportPreviewDto(
    string FileName,
    string TermLabel,
    AudienceImportTotalsDto Totals,
    IReadOnlyList<ImportCourseRowDto> Courses,
    IReadOnlyList<ImportAudienceRowDto> Audiences,
    string TeachingPatternNote);

public sealed record AudienceImportTotalsDto(
    int CoursesNew,
    int CoursesExisting,
    int CoursesWithProblems,
    int OfferingsToCreate,
    int AudiencesToAdd,
    int AudiencesAlreadyThere,
    int NeedsChoice,
    int Conflicts,
    int Errors,
    int Skipped);

/// <summary>One row of the Course Catalog sheet. Status: New, Exists, Review (new but flagged in the template, held back
/// until the user chooses to import it), Error or Skipped.</summary>
public sealed record ImportCourseRowDto(int Row, string Code, string? Name, string Status, string? Message);

/// <summary>
/// One row of the Audience Mapping sheet. Status: WillAdd, AlreadyThere, NeedsChoice, Conflict, Error or Skipped.
/// <c>Resolved</c> is the audience as it would be stored; <c>Choices</c> are the real options a NeedsChoice row can be
/// pointed at, and <c>Suggested</c> the one that matches by name (never applied without being chosen).
/// </summary>
public sealed record ImportAudienceRowDto(
    int Row,
    string CourseCode,
    string AsWritten,
    string Status,
    string? Resolved,
    string? Message,
    IReadOnlyList<ImportChoiceDto> Choices,
    ImportChoiceDto? Suggested,
    string? ChosenKey);

public sealed record ImportChoiceDto(string Key, string Label);

/// <summary>The user's pick for one row: a key from that audience row's Choices or "skip"; or "import" for a catalogue row
/// held back for review (<c>Sheet</c> = "catalog"). <c>Sheet</c> is "audience" when omitted.</summary>
public sealed record AudienceImportResolutionDto(int Row, string Choice, string? Sheet = null);

public sealed record AudienceImportCommitResultDto(
    int CoursesCreated,
    int OfferingsCreated,
    int AudiencesAdded,
    int AudiencesAlreadyThere,
    int RowsNotImported);
