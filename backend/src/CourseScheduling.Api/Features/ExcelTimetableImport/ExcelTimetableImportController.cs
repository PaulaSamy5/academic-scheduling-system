using System.Text.Json;
using System.Text.Json.Serialization;
using CourseScheduling.Api.Common;
using Microsoft.AspNetCore.Mvc;

namespace CourseScheduling.Api.Features.ExcelTimetableImport;

[ApiController]
[Route("api/terms/{termId:int}/excel-timetable-import")]
public sealed class ExcelTimetableImportController(ExcelTimetableImportService service, IConfiguration configuration) : ControllerBase
{
    private const long MaxFileBytes = 15 * 1024 * 1024;

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    private ActionResult? DisabledIfOff() =>
        configuration.GetValue<bool>("Features:ExcelTimetableImport")
            ? null
            : StatusCode(StatusCodes.Status503ServiceUnavailable, new ProblemDetails
            {
                Status = StatusCodes.Status503ServiceUnavailable,
                Title = "Coming soon",
                Detail = "Excel timetable import is currently disabled.",
            });

    [HttpPost("inspect")]
    [RequestSizeLimit(MaxFileBytes)]
    public async Task<ActionResult<ExcelInspectResultDto>> Inspect(int termId, IFormFile? file, CancellationToken ct)
    {
        if (DisabledIfOff() is { } disabled) return disabled;
        ValidateFile(file);
        await using var stream = file!.OpenReadStream();
        return await service.InspectAsync(termId, stream, file.FileName, ct);
    }

    [HttpPost("preview")]
    [RequestSizeLimit(MaxFileBytes)]
    public async Task<ActionResult<ExcelImportPreviewDto>> Preview(
        int termId,
        IFormFile? file,
        [FromForm] string? coursesSheet,
        [FromForm] string? staffSheet,
        [FromForm] string? resolutions,
        CancellationToken ct)
    {
        if (DisabledIfOff() is { } disabled) return disabled;
        ValidateFile(file);
        if (string.IsNullOrWhiteSpace(coursesSheet) || string.IsNullOrWhiteSpace(staffSheet))
        {
            throw new BusinessRuleException("Select both the courses sheet and the staff sheet.");
        }

        await using var stream = file!.OpenReadStream();
        return await service.PreviewAsync(termId, stream, file.FileName, coursesSheet.Trim(), staffSheet.Trim(), ParseResolutions(resolutions), ct);
    }

    [HttpPost("commit")]
    [RequestSizeLimit(MaxFileBytes)]
    public async Task<ActionResult<ExcelImportCommitResultDto>> Commit(
        int termId,
        IFormFile? file,
        [FromForm] string? coursesSheet,
        [FromForm] string? staffSheet,
        [FromForm] string? resolutions,
        CancellationToken ct)
    {
        if (DisabledIfOff() is { } disabled) return disabled;
        ValidateFile(file);
        if (string.IsNullOrWhiteSpace(coursesSheet) || string.IsNullOrWhiteSpace(staffSheet))
        {
            throw new BusinessRuleException("Select both the courses sheet and the staff sheet.");
        }

        await using var stream = file!.OpenReadStream();
        return await service.CommitAsync(termId, stream, file.FileName, coursesSheet.Trim(), staffSheet.Trim(), ParseResolutions(resolutions), ct);
    }

    private static void ValidateFile(IFormFile? file)
    {
        if (file is null || file.Length == 0)
        {
            throw new BusinessRuleException("Choose an Excel (.xlsx) file to import.");
        }

        if (!file.FileName.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase))
        {
            throw new BusinessRuleException("Only .xlsx Excel files are supported.");
        }
    }

    private static ExcelImportResolutions ParseResolutions(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new ExcelImportResolutions();
        }

        try
        {
            return JsonSerializer.Deserialize<ExcelImportResolutions>(json, JsonOptions) ?? new ExcelImportResolutions();
        }
        catch (JsonException)
        {
            throw new BusinessRuleException("The submitted resolutions could not be read.");
        }
    }
}
