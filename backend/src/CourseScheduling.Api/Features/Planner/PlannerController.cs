using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;

namespace CourseScheduling.Api.Features.Planner;

/// <summary>
/// The AI Timetable Planner (scheduling agent). Generating, validating and saving drafts never touch the official timetable; only
/// <c>apply</c> does, and it re-validates on the server and needs an explicit confirmation. Every endpoint needs sign-in like the rest.
/// </summary>
[ApiController]
public sealed class PlannerController(PlannerService planner, PlannerChatService chat) : ControllerBase
{
    /// <summary>What a run would work on and what would block it. Generates nothing.</summary>
    [HttpPost("api/terms/{termId:int}/planner/preview")]
    public Task<PlannerPreviewDto> Preview(int termId, PlannerRunRequest request, CancellationToken ct) => planner.PreviewAsync(termId, request, ct);

    /// <summary>Generates up to three distinct candidate timetables. Nothing is saved.</summary>
    [HttpPost("api/terms/{termId:int}/planner/generate")]
    public Task<PlannerGenerateDto> Generate(int termId, PlannerRunRequest request, CancellationToken ct) => planner.GenerateAsync(termId, request, ct);

    /// <summary>Checks an arrangement (for example an edited draft) with the conflict engine and recomputes its preference numbers.</summary>
    [HttpPost("api/terms/{termId:int}/planner/validate")]
    public Task<PlannerValidateDto> Validate(int termId, PlannerValidateRequest request, CancellationToken ct) => planner.ValidateAsync(termId, request, ct);

    /// <summary>Writes a validated draft to the official timetable. Needs <c>confirm: true</c>; refused, with nothing changed, if any rule is broken.</summary>
    [HttpPost("api/terms/{termId:int}/planner/apply")]
    public Task<PlannerApplyDto> Apply(int termId, PlannerApplyRequest request, CancellationToken ct) => planner.ApplyAsync(termId, request, ct);

    /// <summary>One message of the planner chat (Egyptian Arabic or English). Builds the first draft, changes the draft, asks one short question or explains why not. Never writes to the timetable.</summary>
    [HttpPost("api/terms/{termId:int}/planner/chat")]
    public Task<ChatResponseDto> Chat(int termId, ChatRequestDto request, CancellationToken ct) => chat.HandleAsync(termId, request, ct);

    [HttpGet("api/terms/{termId:int}/planner/drafts")]
    public Task<IReadOnlyList<PlanDraftSummaryDto>> Drafts(int termId, CancellationToken ct) => planner.ListDraftsAsync(termId, ct);

    [HttpGet("api/planner/drafts/{id:int}")]
    public Task<PlanDraftDto> Draft(int id, CancellationToken ct) => planner.GetDraftAsync(id, ct);

    [HttpPost("api/terms/{termId:int}/planner/drafts")]
    public Task<PlanDraftDto> CreateDraft(int termId, SavePlanDraftRequest request, CancellationToken ct) =>
        planner.SaveDraftAsync(termId, null, request, User.FindFirstValue(ClaimTypes.Email), ct);

    [HttpPut("api/terms/{termId:int}/planner/drafts/{id:int}")]
    public Task<PlanDraftDto> UpdateDraft(int termId, int id, SavePlanDraftRequest request, CancellationToken ct) =>
        planner.SaveDraftAsync(termId, id, request, User.FindFirstValue(ClaimTypes.Email), ct);

    [HttpDelete("api/planner/drafts/{id:int}")]
    public async Task<IActionResult> DeleteDraft(int id, CancellationToken ct)
    {
        await planner.DeleteDraftAsync(id, ct);
        return NoContent();
    }
}
