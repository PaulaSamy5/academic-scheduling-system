using CourseScheduling.Api.Common;
using CourseScheduling.Domain;
using CourseScheduling.Domain.Entities;
using CourseScheduling.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MiniExcelLibs;

namespace CourseScheduling.Api.Features.Courses;

/// <summary>The permanent course catalogue (R-CRS-01..06) plus bulk import.</summary>
[ApiController]
[Route("api/courses")]
public sealed class CoursesController(SchedulingDbContext db, CourseCodeFormat codeFormat) : ControllerBase
{
    [HttpGet]
    public async Task<IReadOnlyList<CourseDto>> List(CancellationToken ct) =>
        (await db.Courses.AsNoTracking().OrderBy(c => c.Code).ToListAsync(ct)).Select(ToDto).ToList();

    private static CourseDto ToDto(Course c) => new(c.Id, c.Code, c.Name, c.IsActive, c.LecturePeriods, CourseComponents.ToTypes(c.Components));

    [HttpGet("code-format")]
    public CourseCodeFormatDto CodeFormat() => new(codeFormat.Pattern, "COS 203");

    [HttpPost]
    public async Task<CourseDto> Create(SaveCourseRequest request, CancellationToken ct)
    {
        var (code, name) = await ValidateAsync(request, null, ct);
        var course = new Course
        {
            Code = code,
            Name = name,
            LecturePeriods = ValidLecturePeriods(request.LecturePeriods) ?? SchedulingRules.DefaultLecturePeriods,
            Components = ValidComponents(request.Components) ?? CourseComponents.Default,
        };
        db.Courses.Add(course);
        await db.SaveChangesAsync(ct);
        return ToDto(course);
    }

    /// <summary>R-CRS-05: the code may change; the course's identity (Id) never does.</summary>
    [HttpPut("{id:int}")]
    public async Task<CourseDto> Update(int id, SaveCourseRequest request, CancellationToken ct)
    {
        var course = await db.Courses.FirstOrDefaultAsync(c => c.Id == id, ct) ?? throw BusinessRuleException.NotFound("Course");
        var (code, name) = await ValidateAsync(request, id, ct);
        course.Code = code;
        course.Name = name;
        course.IsActive = request.IsActive ?? course.IsActive;
        // Changing the lecture length only affects lectures placed from now on; saved sessions are never rewritten.
        course.LecturePeriods = ValidLecturePeriods(request.LecturePeriods) ?? course.LecturePeriods;

        // R-CRS-08: switching a component off never deletes or rewrites a saved session. When sessions of that type exist, the
        // change has to be acknowledged, and the answer lists exactly what stays on the timetable.
        var newComponents = ValidComponents(request.Components);
        if (newComponents is { } wanted && wanted != course.Components)
        {
            var impact = await ComponentImpactAsync(id, CourseComponents.Removed(course.Components, wanted), ct);
            if (impact.NeedsAcknowledgement && request.AcknowledgeExistingSessions != true)
            {
                throw BusinessRuleException.Conflict(
                    $"{course.Code} has {impact.TotalSessions} scheduled session(s) of a component you are turning off: {Describe(impact)}. " +
                    "They stay on the timetable exactly as they are (nothing is deleted or moved), but no new ones of that type can be scheduled. " +
                    "Confirm to apply the change.",
                    impact);
            }

            course.Components = wanted;
        }

        await db.SaveChangesAsync(ct);
        return ToDto(course);
    }

    /// <summary>
    /// What switching components off would leave behind: the saved sessions of those types, per term. Nothing is changed.
    /// </summary>
    [HttpGet("{id:int}/components-impact")]
    public async Task<ComponentImpactDto> ComponentsImpact(int id, [FromQuery(Name = "components")] SessionType[] components, CancellationToken ct)
    {
        var course = await db.Courses.AsNoTracking().FirstOrDefaultAsync(c => c.Id == id, ct) ?? throw BusinessRuleException.NotFound("Course");
        var wanted = ValidComponents(components) ?? course.Components;
        return await ComponentImpactAsync(id, CourseComponents.Removed(course.Components, wanted), ct);
    }

    private async Task<ComponentImpactDto> ComponentImpactAsync(int courseId, IReadOnlyList<SessionType> removed, CancellationToken ct)
    {
        if (removed.Count == 0)
        {
            return new ComponentImpactDto(removed, [], 0, false);
        }

        var rows = await db.Sessions.AsNoTracking()
            .Where(x => x.Offering.CourseId == courseId && removed.Contains(x.Type))
            .GroupBy(x => new { x.Type, x.Offering.TermId, TermType = x.Offering.Term.Type, x.Offering.Term.AcademicYear.StartYear })
            .Select(g => new { g.Key.Type, g.Key.TermId, g.Key.TermType, g.Key.StartYear, Count = g.Count() })
            .ToListAsync(ct);
        var items = rows
            .OrderByDescending(r => r.StartYear).ThenBy(r => r.TermType).ThenBy(r => r.Type)
            .Select(r => new ComponentImpactItemDto(r.Type, r.TermId, $"{r.TermType} {r.StartYear}/{r.StartYear + 1}", r.Count))
            .ToList();
        var total = items.Sum(i => i.Sessions);
        return new ComponentImpactDto(removed, items, total, total > 0);
    }

    private static string Describe(ComponentImpactDto impact) =>
        string.Join("; ", impact.Items.Select(i => $"{i.Sessions} {CourseComponents.PluralName(i.Type)} in {i.TermLabel}"));

    /// <summary>R-CRS-08: Lecture is always there; Tutorial / Section and Lab are optional. Null means "not given".</summary>
    private static TeachingComponents? ValidComponents(IReadOnlyList<SessionType>? chosen)
    {
        if (chosen is null)
        {
            return null;
        }

        if (!CourseComponents.TryFromTypes(chosen, out var set, out var error))
        {
            throw new BusinessRuleException(error!);
        }

        return set;
    }

    /// <summary>
    /// Everything that depends on a course: its offerings, one per term, with the audiences, staff assignments and
    /// scheduled sessions hanging off each. A course can only be deleted when this list is empty.
    /// </summary>
    [HttpGet("{id:int}/usage")]
    public async Task<CourseUsageDto> Usage(int id, CancellationToken ct)
    {
        var course = await db.Courses.AsNoTracking().FirstOrDefaultAsync(c => c.Id == id, ct) ?? throw BusinessRuleException.NotFound("Course");
        var offerings = await UsageOfAsync(id, ct);
        return new CourseUsageDto(course.Id, course.Code, offerings, offerings.Count == 0);
    }

    /// <summary>
    /// A true delete — only for a course nothing refers to. Any offering (in any term) blocks it, because an offering
    /// carries the course's audiences, staff and sessions; stop offering the course in those terms first. This is
    /// separate from deactivating, which keeps the course and its history.
    /// </summary>
    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id, CancellationToken ct)
    {
        var course = await db.Courses.FirstOrDefaultAsync(c => c.Id == id, ct) ?? throw BusinessRuleException.NotFound("Course");
        var offerings = await UsageOfAsync(id, ct);
        if (offerings.Count > 0)
        {
            var where = string.Join("; ", offerings.Select(o =>
                $"{o.TermLabel} ({o.Audiences} audience(s), {o.Staff} staff assignment(s), {o.Sessions} scheduled session(s))"));
            throw BusinessRuleException.Conflict(
                $"Cannot delete {course.Code}: it is offered in {offerings.Count} term(s): {where}. Stop offering it in each of those terms first, or deactivate it instead.",
                offerings);
        }

        db.Courses.Remove(course);
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    private async Task<List<CourseUsageOfferingDto>> UsageOfAsync(int courseId, CancellationToken ct)
    {
        var rows = await db.Offerings.AsNoTracking()
            .Where(o => o.CourseId == courseId)
            .Select(o => new
            {
                o.Id,
                o.TermId,
                o.Term.Type,
                StartYear = o.Term.AcademicYear.StartYear,
                Audiences = o.Audiences.Count,
                Staff = o.Staff.Count,
                Sessions = o.Sessions.Count,
            })
            .ToListAsync(ct);
        return rows
            .OrderByDescending(r => r.StartYear).ThenBy(r => r.Type)
            .Select(r => new CourseUsageOfferingDto(r.Id, r.TermId, $"{r.Type} {r.StartYear}/{r.StartYear + 1}", r.Audiences, r.Staff, r.Sessions))
            .ToList();
    }

    /// <summary>Download a clean Excel template for bulk course import.</summary>
    [HttpGet("import-template")]
    public IActionResult DownloadTemplate()
    {
        var templateRows = new[]
        {
            new Dictionary<string, object>
            {
                { "Course Code", "MIS 201" },
                { "Course Name", "Management Information Systems" },
                { "Teaching Components", "Lecture + Tutorial / Section + Lab" }
            },
            new Dictionary<string, object>
            {
                { "Course Code", "COS 203" },
                { "Course Name", "Computer Organization" },
                { "Teaching Components", "Lecture + Lab" }
            },
            new Dictionary<string, object>
            {
                { "Course Code", "ACC 201" },
                { "Course Name", "Financial Accounting" },
                { "Teaching Components", "Lecture" }
            }
        };

        var stream = new MemoryStream();
        stream.SaveAs(templateRows);
        stream.Position = 0;

        return File(
            stream,
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            "Course_Import_Template.xlsx"
        );
    }

    /// <summary>Bulk import courses from an uploaded Excel file.</summary>
    [HttpPost("import")]
    public async Task<CourseImportResultDto> Import(IFormFile file, CancellationToken ct)
    {
        if (file == null || file.Length == 0)
        {
            throw new BusinessRuleException("Please select a valid Excel (.xlsx) file to upload.");
        }

        var ext = Path.GetExtension(file.FileName);
        if (!string.Equals(ext, ".xlsx", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(ext, ".xls", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(ext, ".csv", StringComparison.OrdinalIgnoreCase))
        {
            throw new BusinessRuleException("Unsupported file type. Please upload an Excel (.xlsx) file.");
        }

        using var memoryStream = new MemoryStream();
        await file.CopyToAsync(memoryStream, ct);
        memoryStream.Position = 0;

        List<IDictionary<string, object>> rows;
        try
        {
            rows = memoryStream.Query(useHeaderRow: true)
                .OfType<IDictionary<string, object>>()
                .ToList();
        }
        catch (Exception ex)
        {
            throw new BusinessRuleException($"Unable to parse Excel file: {ex.Message}");
        }

        if (rows.Count == 0)
        {
            throw new BusinessRuleException("The uploaded file contains no data rows.");
        }

        var existingCodesList = await db.Courses.AsNoTracking().Select(c => c.Code).ToListAsync(ct);
        var existingDbCodes = new HashSet<string>(existingCodesList, StringComparer.OrdinalIgnoreCase);
        var seenInFile = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var importedItems = new List<CourseImportItemDto>();
        var skippedItems = new List<CourseImportItemDto>();
        var errorItems = new List<CourseImportItemDto>();

        var newCoursesToSave = new List<Course>();

        int rowNum = 1; // Row 1 is header row in Excel
        foreach (var row in rows)
        {
            rowNum++;

            string? rawCode = ExtractValue(row, "Course Code", "CourseCode", "Code", "A");
            string? rawName = ExtractValue(row, "Course Name", "CourseName", "Name", "B");
            // Optional column: files made before it existed have none, and a blank cell means "not stated" (Lecture only).
            string? rawComponents = ExtractValue(row, "Teaching Components", "TeachingComponents", "Components", "Teaching Component");

            if (string.IsNullOrWhiteSpace(rawCode) && string.IsNullOrWhiteSpace(rawName))
            {
                // Blank row in Excel; skip silently
                continue;
            }

            if (string.IsNullOrWhiteSpace(rawCode))
            {
                errorItems.Add(new CourseImportItemDto(rowNum, rawCode, rawName, "Course code is missing or empty.", "ValidationError"));
                continue;
            }

            if (string.IsNullOrWhiteSpace(rawName))
            {
                errorItems.Add(new CourseImportItemDto(rowNum, rawCode, rawName, "Course name is missing or empty.", "ValidationError"));
                continue;
            }

            // Normalise code according to CourseCodeFormat
            string normalizedCode;
            try
            {
                normalizedCode = CourseCodeFormat.Normalize(rawCode);
            }
            catch
            {
                errorItems.Add(new CourseImportItemDto(rowNum, rawCode, rawName, $"Invalid code format: \"{rawCode}\"", "ValidationError"));
                continue;
            }

            if (!codeFormat.IsValid(normalizedCode))
            {
                errorItems.Add(new CourseImportItemDto(rowNum, rawCode, rawName, $"Course code \"{rawCode}\" does not match required format (e.g. \"COS 203\").", "ValidationError"));
                continue;
            }

            if (!CourseComponents.TryParse(rawComponents, out var components, out _, out var componentsError))
            {
                errorItems.Add(new CourseImportItemDto(rowNum, normalizedCode, rawName.Trim(), componentsError!, "ValidationError"));
                continue;
            }

            // Check duplicate in uploaded file
            if (!seenInFile.Add(normalizedCode))
            {
                skippedItems.Add(new CourseImportItemDto(rowNum, normalizedCode, rawName.Trim(), $"Duplicate course code inside uploaded file.", "DuplicateInFile"));
                continue;
            }

            // Check duplicate in database
            if (existingDbCodes.Contains(normalizedCode))
            {
                skippedItems.Add(new CourseImportItemDto(rowNum, normalizedCode, rawName.Trim(), $"Course already exists in system database.", "AlreadyExists"));
                continue;
            }

            // Valid new course
            var cleanName = rawName.Trim();
            newCoursesToSave.Add(new Course
            {
                Code = normalizedCode,
                Name = cleanName,
                IsActive = true,
                Components = components,
            });

            importedItems.Add(new CourseImportItemDto(rowNum, normalizedCode, cleanName,
                $"Imported successfully ({string.Join(" + ", CourseComponents.ToTypes(components).Select(CourseComponents.Label))}).", "Imported"));
        }

        if (newCoursesToSave.Count > 0)
        {
            await db.Courses.AddRangeAsync(newCoursesToSave, ct);
            await db.SaveChangesAsync(ct);
        }

        return new CourseImportResultDto(
            ImportedCount: importedItems.Count,
            SkippedCount: skippedItems.Count,
            ErrorCount: errorItems.Count,
            Imported: importedItems,
            Skipped: skippedItems,
            Errors: errorItems
        );
    }

    private static string? ExtractValue(IDictionary<string, object> row, params string[] possibleKeys)
    {
        foreach (var key in row.Keys)
        {
            foreach (var pk in possibleKeys)
            {
                if (string.Equals(key.Trim(), pk, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(key.Replace(" ", "").Replace("_", ""), pk.Replace(" ", "").Replace("_", ""), StringComparison.OrdinalIgnoreCase))
                {
                    var val = row[key]?.ToString();
                    if (!string.IsNullOrWhiteSpace(val)) return val;
                }
            }
        }

        // Fallback by position if key is generic column letter
        if (possibleKeys.Contains("A") && row.Values.Count > 0) return row.Values.ElementAtOrDefault(0)?.ToString();
        if (possibleKeys.Contains("B") && row.Values.Count > 1) return row.Values.ElementAtOrDefault(1)?.ToString();

        return null;
    }

    /// <summary>R-SES-12: a lecture lasts 1 to 7 periods (50 minutes each). A term may cap it lower when placing (R-TIME-06/07).</summary>
    private static int? ValidLecturePeriods(int? periods)
    {
        if (periods is null)
        {
            return null;
        }

        if (periods is < 1 or > 7)
        {
            throw new BusinessRuleException("A lecture lasts 1 to 7 periods (50 minutes each).");
        }

        return periods;
    }

    private async Task<(string Code, string Name)> ValidateAsync(SaveCourseRequest request, int? exceptId, CancellationToken ct)
    {
        var code = CourseCodeFormat.Normalize(Text.Required(request.Code, "Course code"));
        if (!codeFormat.IsValid(code))
        {
            throw new BusinessRuleException($"\"{code}\" is not a valid course code. Use a format like \"COS 203\".");
        }

        var name = Text.Required(request.Name, "Course name");
        if (await db.Courses.AnyAsync(c => c.Code == code && c.Id != exceptId, ct))
        {
            throw BusinessRuleException.Conflict($"Course code {code} is already used by another course.");
        }

        return (code, name);
    }
}

public sealed record CourseUsageOfferingDto(int OfferingId, int TermId, string TermLabel, int Audiences, int Staff, int Sessions);

/// <summary>What depends on a course. <c>CanDelete</c> is true only when there are no offerings at all.</summary>
public sealed record CourseUsageDto(int CourseId, string Code, IReadOnlyList<CourseUsageOfferingDto> Offerings, bool CanDelete);

public sealed record CourseDto(int Id, string Code, string Name, bool IsActive, int LecturePeriods, IReadOnlyList<SessionType> Components);

/// <summary>
/// <c>Components</c>: the teaching components (always including Lecture); null leaves them as they are (or Lecture only for a new
/// course). <c>AcknowledgeExistingSessions</c> must be true to switch off a component that already has saved sessions.
/// </summary>
public sealed record SaveCourseRequest(string Code, string Name, bool? IsActive, int? LecturePeriods = null,
    IReadOnlyList<SessionType>? Components = null, bool? AcknowledgeExistingSessions = null);

public sealed record ComponentImpactItemDto(SessionType Type, int TermId, string TermLabel, int Sessions);

/// <summary>The saved sessions that would stay behind if the <c>Removed</c> components were switched off.</summary>
public sealed record ComponentImpactDto(IReadOnlyList<SessionType> Removed, IReadOnlyList<ComponentImpactItemDto> Items, int TotalSessions, bool NeedsAcknowledgement);

public sealed record CourseCodeFormatDto(string Pattern, string Example);

public sealed record CourseImportResultDto(
    int ImportedCount,
    int SkippedCount,
    int ErrorCount,
    IReadOnlyList<CourseImportItemDto> Imported,
    IReadOnlyList<CourseImportItemDto> Skipped,
    IReadOnlyList<CourseImportItemDto> Errors
);

public sealed record CourseImportItemDto(
    int RowNumber,
    string? Code,
    string? Name,
    string Message,
    string Status
);
