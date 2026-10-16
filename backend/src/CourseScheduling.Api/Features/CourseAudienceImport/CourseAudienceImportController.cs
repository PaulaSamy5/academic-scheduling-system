using System.Text.Json;
using CourseScheduling.Api.Common;
using Microsoft.AspNetCore.Mvc;

namespace CourseScheduling.Api.Features.CourseAudienceImport;

/// <summary>
/// Bringing in the Course &amp; Audience workbook. Same two-step shape as the PDF timetable import: <c>preview</c> reads
/// the file and reports what would happen without touching the database; <c>commit</c> writes it only after the report
/// has been read. The file is sent twice, so no half-finished import is ever held on the server.
/// </summary>
[ApiController]
public sealed class CourseAudienceImportController(CourseAudienceImportService import) : ControllerBase
{
    private const long MaxBytes = 10 * 1024 * 1024;
    private const string TemplateFileName = "Course_Audience_Import_Template.xlsx";

    /// <summary>The official import template, exactly as it ships with the application.</summary>
    [HttpGet("api/audience-import/template")]
    public IActionResult Template()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Templates", TemplateFileName);
        if (!System.IO.File.Exists(path))
        {
            throw BusinessRuleException.NotFound("The import template");
        }

        return PhysicalFile(path, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", TemplateFileName);
    }

    /// <summary>Reads the workbook and returns the review report. Writes nothing.</summary>
    [HttpPost("api/terms/{termId:int}/audience-import/preview")]
    [RequestSizeLimit(MaxBytes)]
    public async Task<AudienceImportPreviewDto> Preview(int termId, IFormFile file, [FromForm] string? resolutions, CancellationToken ct)
    {
        await using var stream = OpenWorkbook(file);
        return await import.PreviewAsync(termId, stream, file.FileName, ParseResolutions(resolutions), ct);
    }

    /// <summary>Writes the import in one transaction. Only call this once the report has been confirmed.</summary>
    [HttpPost("api/terms/{termId:int}/audience-import/commit")]
    [RequestSizeLimit(MaxBytes)]
    public async Task<AudienceImportCommitResultDto> Commit(int termId, IFormFile file, [FromForm] string? resolutions, CancellationToken ct)
    {
        await using var stream = OpenWorkbook(file);
        return await import.CommitAsync(termId, stream, ParseResolutions(resolutions), ct);
    }

    private static Stream OpenWorkbook(IFormFile? file)
    {
        if (file is null || file.Length == 0)
        {
            throw new BusinessRuleException("Choose the Excel workbook to import.");
        }

        if (!file.FileName.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase))
        {
            throw new BusinessRuleException("The workbook must be an Excel .xlsx file (use the official template).");
        }

        return file.OpenReadStream();
    }

    private static IReadOnlyList<AudienceImportResolutionDto> ParseResolutions(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<List<AudienceImportResolutionDto>>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web)) ?? [];
        }
        catch (JsonException)
        {
            throw new BusinessRuleException("The choices sent with the import could not be read. Reload the page and try again.");
        }
    }
}
