using System.Text.Json;
using CourseScheduling.Api.Common;
using Microsoft.AspNetCore.Mvc;

namespace CourseScheduling.Api.Features.TimetableImport;

/// <summary>
/// Importing a timetable that already exists on paper. Two steps, deliberately: <c>preview</c> reads the
/// file and reports what would happen without touching the database, and <c>commit</c> writes it only after
/// the scheduler has read that report. The same file is sent twice, so no half-finished import is ever held
/// on the server.
/// </summary>
[ApiController]
[Route("api/terms/{termId:int}/timetable-import")]
public sealed class TimetableImportController(TimetableImportService import) : ControllerBase
{
    private const long MaxBytes = 25 * 1024 * 1024;

    /// <summary>Reads the file and returns the review report. Writes nothing.</summary>
    [HttpPost("preview")]
    [RequestSizeLimit(MaxBytes)]
    public async Task<ImportPreviewDto> Preview(
        int termId, IFormFile file, [FromForm] string? resolutions, CancellationToken ct)
    {
        await using var stream = OpenPdf(file);
        return await import.PreviewAsync(termId, stream, file.FileName, ParseResolutions(resolutions), ct);
    }

    /// <summary>Writes the import. Only call this once the scheduler has confirmed the report.</summary>
    [HttpPost("commit")]
    [RequestSizeLimit(MaxBytes)]
    public async Task<ImportCommitResultDto> Commit(
        int termId, IFormFile file, [FromForm] string? resolutions, CancellationToken ct)
    {
        await using var stream = OpenPdf(file);
        return await import.CommitAsync(termId, stream, ParseResolutions(resolutions), ct);
    }

    private static Stream OpenPdf(IFormFile? file)
    {
        if (file is null || file.Length == 0)
        {
            throw new BusinessRuleException("Choose a timetable file to import.");
        }

        if (!file.FileName.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase))
        {
            throw new BusinessRuleException("The timetable must be a PDF file.");
        }

        return file.OpenReadStream();
    }

    private static IReadOnlyList<ImportResolutionDto> ParseResolutions(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<List<ImportResolutionDto>>(
                json, new JsonSerializerOptions(JsonSerializerDefaults.Web)) ?? [];
        }
        catch (JsonException)
        {
            throw new BusinessRuleException("The choices sent with the import could not be read. Reload the page and try again.");
        }
    }
}
