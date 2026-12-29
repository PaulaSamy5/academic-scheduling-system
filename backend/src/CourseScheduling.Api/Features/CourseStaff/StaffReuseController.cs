using CourseScheduling.Api.Common;
using CourseScheduling.Domain;
using CourseScheduling.Domain.Entities;
using CourseScheduling.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CourseScheduling.Api.Features.CourseStaff;

/// <summary>
/// Reusing an earlier term's staff (R-STF-10: each term's offering staff is its own). For each course offered in the selected term, the
/// same course's offering in an earlier term is the source. Courses are matched by the course's own id, and only when both offerings
/// are for the same students (same Program, Level, Specialization and Department by name). Whatever cannot be matched safely is
/// reported, never guessed.
///
/// A preview changes nothing. Applying needs the preview's code for each course, so what is written is exactly what was reviewed, and
/// it only ever adds missing people to the selected term's existing offerings: nobody is removed or changed, nothing is created or
/// deleted, and the yearly staff are not touched.
/// </summary>
[ApiController]
public sealed class StaffReuseController(SchedulingDbContext db) : ControllerBase
{
    public const string New = "new";
    public const string Same = "same";
    public const string Skipped = "skipped";
    public const string NoSource = "noSource";
    public const string NoStaff = "noStaff";
    public const string DifferentAudience = "differentAudience";
    public const string NotOffered = "notOffered";

    /// <summary>What reusing <paramref name="sourceTermId"/>'s staff would add to <paramref name="termId"/>'s offerings. Changes nothing.</summary>
    [HttpGet("api/terms/{termId:int}/staff-reuse/preview")]
    public async Task<StaffReusePreviewDto> Preview(int termId, [FromQuery] int sourceTermId, [FromQuery] int? courseId, CancellationToken ct)
    {
        var plan = await BuildAsync(termId, sourceTermId, ct);
        return plan.ToDto(courseId);
    }

    /// <summary>Adds the reviewed people, for the courses chosen. Each choice carries the preview's code for that course; if the data moved on, nothing is written.</summary>
    [HttpPost("api/terms/{termId:int}/staff-reuse")]
    public async Task<StaffReuseResultDto> Apply(int termId, ApplyStaffReuseRequest request, CancellationToken ct)
    {
        var chosen = (request.Courses ?? []).GroupBy(c => c.CourseId).Select(g => g.First()).ToList();
        if (chosen.Count == 0)
        {
            throw new BusinessRuleException("Choose at least one course to reuse staff for.");
        }

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.LockTermAsync(termId, ct);
        var plan = await BuildAsync(termId, request.SourceTermId, ct);   // read again under the lock: this is what gets written

        var stale = new List<string>();
        var rows = new List<BuiltRow>();
        foreach (var c in chosen)
        {
            var row = plan.Rows.FirstOrDefault(r => r.Course.Id == c.CourseId);
            if (row is null || row.Status != New || row.Code != c.PlanCode)
            {
                stale.Add(row?.Course.Code ?? $"course #{c.CourseId}");
                continue;
            }

            rows.Add(row);
        }

        if (stale.Count > 0)
        {
            throw BusinessRuleException.Conflict(
                $"The staff for {string.Join(", ", stale)} changed since you reviewed them, so nothing was written. Review them again.", stale);
        }

        var applied = new List<StaffReuseAppliedDto>();
        foreach (var row in rows)
        {
            foreach (var add in row.Plan!.ToAdd)
            {
                row.TargetOffering!.Staff.Add(add);
            }

            applied.Add(new StaffReuseAppliedDto(row.Course.Id, row.Course.Code, row.Plan.ToAdd.Select(a => a.StaffMember.FullName).ToList(), row.Plan.Skipped));
        }

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new StaffReuseResultDto(plan.SourceLabel, plan.TargetLabel, applied);
    }

    // ── Building the plan ─────────────────────────────────────────────────────

    private sealed record BuiltRow(
        Course Course, CourseOffering? TargetOffering, CourseOffering? SourceOffering, string Status, string? Reason, OfferingSyncPlan? Plan, string? Code);

    private sealed record Built(Term Source, Term Target, string SourceLabel, string TargetLabel, List<BuiltRow> Rows)
    {
        public StaffReusePreviewDto ToDto(int? onlyCourseId)
        {
            var rows = Rows.Where(r => onlyCourseId is null || r.Course.Id == onlyCourseId)
                .Select(r => new StaffReuseRowDto(
                    r.Course.Id, r.Course.Code, r.Course.Name, r.TargetOffering?.Id, r.SourceOffering?.Id, r.Status, r.Reason,
                    r.Plan?.ToAdd.Select(a => new ReuseAddDto(a.StaffMemberId, a.StaffMember.FullName, a.RoleAtAssignment, a.IsPrimaryDoctor, CourseComponents.ToTypes(a.Components))).ToList() ?? [],
                    r.Plan?.AlreadyThere ?? [], r.Plan?.Differs ?? [], r.Plan?.Skipped ?? [], r.Code))
                .ToList();
            return new StaffReusePreviewDto(Source.Id, SourceLabel, Target.Id, TargetLabel, rows);
        }
    }

    private async Task<Built> BuildAsync(int termId, int sourceTermId, CancellationToken ct)
    {
        var target = await db.Terms.AsNoTracking().Include(t => t.AcademicYear).FirstOrDefaultAsync(t => t.Id == termId, ct) ?? throw BusinessRuleException.NotFound("Term");
        var source = await db.Terms.AsNoTracking().Include(t => t.AcademicYear).FirstOrDefaultAsync(t => t.Id == sourceTermId, ct) ?? throw BusinessRuleException.NotFound("Source term");
        if (source.Id == target.Id)
        {
            throw new BusinessRuleException("Choose a different term to reuse staff from.");
        }

        if (!StaffReuseRules.IsEarlier(source.AcademicYear.StartYear, source.Type, target.AcademicYear.StartYear, target.Type))
        {
            throw new BusinessRuleException("Staff can only be reused from an earlier term.");
        }

        var sourceLabel = $"{source.Type} {source.AcademicYear.Label}";
        var targetLabel = $"{target.Type} {target.AcademicYear.Label}";
        var targetOfferings = await LoadAsync(target.Id, ct);
        var sourceByCourse = (await LoadAsync(source.Id, ct)).ToDictionary(o => o.CourseId);

        var rows = new List<BuiltRow>();
        foreach (var offering in targetOfferings.OrderBy(o => o.Course.Code, StringComparer.Ordinal))
        {
            var course = offering.Course;
            if (!sourceByCourse.Remove(course.Id, out var src))
            {
                rows.Add(new BuiltRow(course, offering, null, NoSource, $"{course.Code} was not offered in {sourceLabel}, so there is nothing to reuse.", null, null));
                continue;
            }

            if (!StaffReuseRules.SameContext(offering.Audiences.Select(Key), src.Audiences.Select(Key)))
            {
                rows.Add(new BuiltRow(course, offering, src, DifferentAudience,
                    $"Not matched safely: in {sourceLabel} it was for {StaffReuseRules.Describe(src.Audiences.Select(Describe))}, in {targetLabel} it is for {StaffReuseRules.Describe(offering.Audiences.Select(Describe))}.",
                    null, null));
                continue;
            }

            if (src.Staff.Count == 0)
            {
                rows.Add(new BuiltRow(course, offering, src, NoStaff, $"{course.Code} had no staff assigned in {sourceLabel}.", null, null));
                continue;
            }

            var members = src.Staff.ToDictionary(s => s.StaffMemberId, s => s.StaffMember);
            var wanted = src.Staff
                .Select(s => new WantedStaff(s.StaffMemberId, s.StaffMember.FullName, s.RoleAtAssignment, s.StaffMember.CurrentRole, s.StaffMember.IsActive, s.IsPrimaryDoctor, s.Components))
                .ToList();
            var plan = YearStaffSync.PlanFrom(offering, course.Components, wanted, members);
            var status = plan.ToAdd.Count > 0 ? New : plan.Skipped.Count > 0 ? Skipped : Same;
            var code = plan.ToAdd.Count > 0
                ? StaffReuseRules.PlanCode(plan.ToAdd.Select(a => (offering.Id, a.StaffMemberId, a.RoleAtAssignment, a.IsPrimaryDoctor, a.Components)))
                : null;
            rows.Add(new BuiltRow(course, offering, src, status, null, plan, code));
        }

        // Courses that ran in the source term but are not offered in the selected one: nothing to add to, and reported.
        foreach (var src in sourceByCourse.Values.OrderBy(o => o.Course.Code, StringComparer.Ordinal))
        {
            rows.Add(new BuiltRow(src.Course, null, src, NotOffered, $"{src.Course.Code} is not offered in {targetLabel} yet. Offer it first, then reuse its staff.", null, null));
        }

        return new Built(source, target, sourceLabel, targetLabel, rows);
    }

    private Task<List<CourseOffering>> LoadAsync(int termId, CancellationToken ct) =>
        db.Offerings
            .Include(o => o.Course)
            .Include(o => o.Audiences).ThenInclude(a => a.Program)
            .Include(o => o.Audiences).ThenInclude(a => a.Section)
            .Include(o => o.Audiences).ThenInclude(a => a.Specialization)
            .Include(o => o.Staff).ThenInclude(s => s.StaffMember)
            .AsSplitQuery()
            .Where(o => o.TermId == termId)
            .ToListAsync(ct);

    private static AudienceKey Key(OfferingAudience a) => new(a.ProgramId, a.Level, a.SpecializationId, a.Section?.Name);

    private static string Describe(OfferingAudience a) =>
        $"{a.Program?.Name ?? "Common"}{(a.Level is { } level ? $" {SchedulingRules.FormatShortLevel(level)}" : "")}" + (a.Section is null ? "" : $" / {a.Section.Name}") + (a.Specialization is null ? "" : $" / {a.Specialization.Name}");
}

public sealed record ReuseAddDto(int StaffId, string FullName, StaffRole Role, bool IsPrimaryDoctor, IReadOnlyList<SessionType> Components);

/// <summary>
/// One course. <c>Status</c>: new (people would be added), same (nothing to add), skipped (nobody could be added: see <c>Skipped</c>),
/// noSource / noStaff / differentAudience (not matched safely, see <c>Reason</c>), or notOffered (ran in the source term, not in this one).
/// <c>PlanCode</c> identifies exactly what would be added and is sent back to apply it.
/// </summary>
public sealed record StaffReuseRowDto(
    int CourseId, string CourseCode, string CourseName, int? OfferingId, int? SourceOfferingId, string Status, string? Reason,
    IReadOnlyList<ReuseAddDto> ToAdd, IReadOnlyList<string> AlreadyThere, IReadOnlyList<SyncDifferenceDto> Differs, IReadOnlyList<SyncSkipDto> Skipped,
    string? PlanCode);

public sealed record StaffReusePreviewDto(int SourceTermId, string SourceTermLabel, int TargetTermId, string TargetTermLabel, IReadOnlyList<StaffReuseRowDto> Rows);

public sealed record ReuseSelection(int CourseId, string PlanCode);

public sealed record ApplyStaffReuseRequest(int SourceTermId, IReadOnlyList<ReuseSelection>? Courses);

public sealed record StaffReuseAppliedDto(int CourseId, string CourseCode, IReadOnlyList<string> Added, IReadOnlyList<SyncSkipDto> Skipped);

public sealed record StaffReuseResultDto(string SourceTermLabel, string TargetTermLabel, IReadOnlyList<StaffReuseAppliedDto> Applied);
