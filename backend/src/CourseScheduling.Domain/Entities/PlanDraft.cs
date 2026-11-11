namespace CourseScheduling.Domain.Entities;

/// <summary>
/// A saved draft of the scheduling agent (AI Timetable Planner). It is only ever a proposal: it lives in its own table and is never
/// read as the official timetable. The scope, the preferences, the generated candidates and the administrator's working copy are kept
/// as JSON, so the original suggestion stays intact while the working copy is edited. Applying a draft is a separate, explicit action.
/// </summary>
public class PlanDraft
{
    public int Id { get; set; }
    public int TermId { get; set; }
    public Term Term { get; set; } = null!;
    public required string Name { get; set; }

    /// <summary>The whole saved state as JSON (scope, configuration, candidates, working placements, selected candidate).</summary>
    public required string PayloadJson { get; set; }

    public string? CreatedBy { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
}
