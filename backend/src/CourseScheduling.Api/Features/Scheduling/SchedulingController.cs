using CourseScheduling.Domain.Scheduling;
using Microsoft.AspNetCore.Mvc;

namespace CourseScheduling.Api.Features.Scheduling;

[ApiController]
public sealed class SchedulingController(SchedulingService scheduling) : ControllerBase
{
    /// <summary>All sessions of a term, each with any issues it currently has (e.g. an inactive teacher).</summary>
    [HttpGet("api/terms/{termId:int}/timetable")]
    public Task<TimetableDto> Timetable(int termId, CancellationToken ct) => scheduling.GetTimetableAsync(termId, ct);

    /// <summary>
    /// Read-only: saved sessions whose length differs from the rule (R-SES-12: lab 2 periods, tutorial 1, lecture as set on the
    /// course). Nothing is changed; this is the list to review before deciding what to do with each.
    /// </summary>
    [HttpGet("api/terms/{termId:int}/duration-report")]
    public Task<IReadOnlyList<DurationIssueDto>> DurationReport(int termId, CancellationToken ct) => scheduling.DurationReportAsync(termId, ct);

    /// <summary>Checks a placement without saving: conflicts, warnings, free rooms and selectable staff.</summary>
    [HttpPost("api/terms/{termId:int}/sessions/check")]
    public Task<PlacementCheckDto> Check(int termId, CheckPlacementRequest request, CancellationToken ct) =>
        scheduling.CheckAsync(termId, request, ct);

    /// <summary>Rates every day/start period for a session being composed (used to colour the timetable while dragging).</summary>
    [HttpPost("api/terms/{termId:int}/sessions/week")]
    public Task<IReadOnlyList<SlotAvailability>> Week(int termId, CheckPlacementRequest request, CancellationToken ct) =>
        scheduling.WeekAsync(termId, request, ct);

    [HttpPost("api/terms/{termId:int}/sessions")]
    public Task<SessionDto> Create(int termId, SessionDraft draft, CancellationToken ct) => scheduling.CreateAsync(termId, draft, ct);

    [HttpPut("api/sessions/{sessionId:int}")]
    public Task<SessionDto> Update(int sessionId, SessionDraft draft, CancellationToken ct) => scheduling.UpdateAsync(sessionId, draft, ct);

    [HttpDelete("api/sessions/{sessionId:int}")]
    public async Task<IActionResult> Delete(int sessionId, CancellationToken ct)
    {
        await scheduling.DeleteAsync(sessionId, ct);
        return NoContent();
    }

    /// <summary>Removes every session from the term's timetable in one locked transaction.</summary>
    [HttpDelete("api/terms/{termId:int}/sessions")]
    public async Task<IActionResult> ClearTimetable(int termId, CancellationToken ct)
    {
        await scheduling.ClearTimetableAsync(termId, ct);
        return NoContent();
    }
}
