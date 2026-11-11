using Microsoft.AspNetCore.Mvc;

namespace CourseScheduling.Api.Features.LectureSplitting;

/// <summary>
/// Lecture Splitting (R-LSP-01..): a course's lecture audience divided into lecture batches by hand. Every endpoint needs sign-in like
/// the rest of the API. See docs/LECTURE-SPLITTING.md for the full contract.
/// </summary>
[ApiController]
public sealed class LectureSplitController(LectureSplitService service) : ControllerBase
{
    private const string Route = "api/terms/{termId:int}/offerings/{offeringId:int}/lecture-split";

    /// <summary>Every saved plan of the term, summarised (cards, Needs Attention notices).</summary>
    [HttpGet("api/terms/{termId:int}/lecture-splits")]
    public Task<IReadOnlyList<LectureSplitSummaryDto>> List(int termId, CancellationToken ct) => service.ListAsync(termId, ct);

    /// <summary>The plan of one course for one program and level, with its eligible groups, batches, linked sessions and unlinked sessions. Works before any plan exists.</summary>
    [HttpGet(Route)]
    public Task<LectureSplitPlanDto> Get(int termId, int offeringId, [FromQuery] int programId, [FromQuery] int level, CancellationToken ct) =>
        service.GetAsync(new LectureSplitScope(termId, offeringId, programId, level), ct);

    /// <summary>Checks a distribution and reports its effect on existing sessions. Saves nothing.</summary>
    [HttpPost(Route + "/preview")]
    public Task<LectureSplitPreviewDto> Preview(int termId, int offeringId, [FromQuery] int programId, [FromQuery] int level, PreviewLectureSplitRequest request, CancellationToken ct) =>
        service.PreviewAsync(new LectureSplitScope(termId, offeringId, programId, level), request, ct);

    /// <summary>Creates or replaces the plan. Needs the version the user saw and, when the preview said so, the impact hash it returned.</summary>
    [HttpPut(Route)]
    public Task<LectureSplitPlanDto> Save(int termId, int offeringId, [FromQuery] int programId, [FromQuery] int level, SaveLectureSplitRequest request, CancellationToken ct) =>
        service.SaveAsync(new LectureSplitScope(termId, offeringId, programId, level), request, ct);

    /// <summary>What removing the plan would do to its linked sessions. Saves nothing.</summary>
    [HttpPost(Route + "/remove-preview")]
    public Task<LectureSplitPreviewDto> RemovePreview(int termId, int offeringId, [FromQuery] int programId, [FromQuery] int level, CancellationToken ct) =>
        service.PreviewRemoveAsync(new LectureSplitScope(termId, offeringId, programId, level), ct);

    /// <summary>Removes the plan; the course goes back to its normal lecture card. Each linked session needs a decision first (POST so the body survives proxies).</summary>
    [HttpPost(Route + "/remove")]
    public async Task<IActionResult> Remove(int termId, int offeringId, [FromQuery] int programId, [FromQuery] int level, RemoveLectureSplitRequest request, CancellationToken ct)
    {
        await service.RemoveAsync(new LectureSplitScope(termId, offeringId, programId, level), request, ct);
        return NoContent();
    }

    /// <summary>Links a session to one of its course's lectures, or (null) takes it out of the plan. The session's groups never change.</summary>
    [HttpPut("api/sessions/{sessionId:int}/lecture-batch")]
    public async Task<IActionResult> SetSessionBatch(int sessionId, SetSessionBatchRequest request, CancellationToken ct)
    {
        await service.SetSessionBatchAsync(sessionId, request, ct);
        return NoContent();
    }
}
