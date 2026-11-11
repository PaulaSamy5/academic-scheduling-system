using CourseScheduling.Domain;
using CourseScheduling.Domain.Entities;
using CourseScheduling.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace CourseScheduling.Api.Features.CourseStaff;

/// <summary>One course's staff for one academic year as the persisted records really say it (R-STF-18).</summary>
public sealed class EffectiveAssignment
{
    public sealed record Entry(int StaffId, string FullName, string? Email, StaffRole Role, StaffRole CurrentRole, bool IsActive, bool IsPrimary, TeachingComponents Components, IReadOnlyList<int>? GroupIds = null);

    /// <summary>A person the records identify but whose role on the course they do not settle. Never guessed.</summary>
    public sealed record Pending(int StaffId, string FullName, StaffRole Role, bool IsActive, string Reason, TeachingComponents? Suggested);

    public required Course Course { get; init; }

    /// <summary><c>saved</c>: the year's saved yearly staff. <c>recognized</c>: worked out from the year's offerings and sessions. <c>none</c>.</summary>
    public string Kind { get; init; } = "none";

    public List<Entry> Entries { get; init; } = [];
    public List<Pending> Unresolved { get; init; } = [];
    public IReadOnlyList<int>? PrimaryCandidates { get; init; }
    public string? PrimaryReason { get; init; }
    public IReadOnlyList<string> Terms { get; init; } = [];
    public IReadOnlyList<ComponentEvidence> Evidence { get; init; } = [];

    /// <summary>True when the records leave something for a person to decide, so it cannot be copied or saved as it stands.</summary>
    public bool NeedsReview => Unresolved.Count > 0 || PrimaryCandidates is not null;

    /// <summary>Why the assignment needs review, in one sentence a person can act on; null when nothing is left to decide.</summary>
    public string? ReviewReason
    {
        get
        {
            if (!NeedsReview)
            {
                return null;
            }

            var parts = new List<string>();
            if (PrimaryCandidates is not null)
            {
                parts.Add(PrimaryReason ?? "The primary Doctor is not settled.");
            }

            if (Unresolved.Count > 0)
            {
                parts.Add($"{string.Join(", ", Unresolved.Take(3).Select(u => u.FullName))}{(Unresolved.Count > 3 ? ", …" : "")}: {Unresolved[0].Reason}");
            }

            return string.Join(" ", parts);
        }
    }

    public CopySide ToCopySide() => new(
        Entries.Select(e => new AssignedPerson(e.StaffId, e.Role, e.CurrentRole, e.IsPrimary, e.Components, e.IsActive)).ToList(),
        ReviewReason);
}

/// <summary>Works out, from the persisted offerings and the sessions scheduled on them, who taught each course in an academic year.</summary>
public static class RecognizedStaffService
{
    public sealed record RecognizedCourse(Course Course, IReadOnlyList<string> Terms, RecognizedResult Result, IReadOnlyDictionary<int, StaffMember> People);

    public static async Task<Dictionary<int, RecognizedCourse>> LoadAsync(SchedulingDbContext db, int academicYearId, CancellationToken ct)
    {
        var year = await db.AcademicYears.AsNoTracking().FirstAsync(y => y.Id == academicYearId, ct);
        var offerings = await db.Offerings.AsNoTracking()
            .Include(o => o.Course).Include(o => o.Term).Include(o => o.Staff).ThenInclude(s => s.StaffMember)
            .Where(o => o.Term.AcademicYearId == academicYearId && o.Staff.Any())
            .ToListAsync(ct);
        var offeringIds = offerings.Select(o => o.Id).ToList();

        // The sessions are the evidence of who teaches Tutorials and who teaches Labs.
        var taught = await db.SessionStaff.AsNoTracking()
            .Where(ss => offeringIds.Contains(ss.OfferingStaff.OfferingId) && ss.Session.Type != SessionType.Lecture)
            .Select(ss => new { ss.OfferingStaff.Offering.CourseId, ss.OfferingStaff.StaffMemberId, ss.Session.Type })
            .Distinct()
            .ToListAsync(ct);

        var result = new Dictionary<int, RecognizedCourse>();
        foreach (var group in offerings.GroupBy(o => o.CourseId))
        {
            var course = group.First().Course;
            var facts = group.SelectMany(o => o.Staff).Select(s => new OfferingStaffFact(s.StaffMemberId, s.RoleAtAssignment, s.IsPrimaryDoctor, s.Components, s.StaffMember.IsActive)).ToList();
            var taughtBy = taught.Where(t => t.CourseId == course.Id)
                .GroupBy(t => t.StaffMemberId)
                .ToDictionary(g => g.Key, g => g.Aggregate(TeachingComponents.None, (set, t) => set | CourseComponents.MaskOf(t.Type)));
            var people = group.SelectMany(o => o.Staff).Select(s => s.StaffMember).DistinctBy(s => s.Id).ToDictionary(s => s.Id);
            var terms = group.OrderBy(o => o.Term.Type).Select(o => $"{o.Term.Type} {year.Label}").ToList();
            result[course.Id] = new RecognizedCourse(course, terms, RecognizedStaffRules.Recognize(new CourseStaffFacts(course.Components, facts, taughtBy)), people);
        }

        return result;
    }
}

public static class EffectiveStaff
{
    /// <summary>
    /// Every course's staff for the year, from what is actually saved: the saved yearly staff where there is any, otherwise what the
    /// year's offerings and sessions amount to. Always read fresh from the database.
    /// </summary>
    public static async Task<Dictionary<int, EffectiveAssignment>> LoadAsync(SchedulingDbContext db, int academicYearId, CancellationToken ct)
    {
        var saved = await db.CourseYearStaff.AsNoTracking().Include(x => x.StaffMember).Include(x => x.Groups).Include(x => x.Course)
            .Where(x => x.AcademicYearId == academicYearId).ToListAsync(ct);
        var recognized = await RecognizedStaffService.LoadAsync(db, academicYearId, ct);

        var result = new Dictionary<int, EffectiveAssignment>();
        foreach (var g in saved.GroupBy(x => x.CourseId))
        {
            result[g.Key] = new EffectiveAssignment
            {
                Course = g.First().Course,
                Kind = "saved",
                Entries = g.OrderByDescending(x => x.IsPrimaryDoctor).ThenBy(x => x.RoleAtAssignment).ThenBy(x => x.StaffMember.FullName)
                    .Select(x => new EffectiveAssignment.Entry(x.StaffMemberId, x.StaffMember.FullName, x.StaffMember.Email, x.RoleAtAssignment, x.StaffMember.CurrentRole, x.StaffMember.IsActive, x.IsPrimaryDoctor, x.Components, x.Groups.Select(lg => lg.GroupId).Order().ToList()))
                    .ToList(),
            };
        }

        foreach (var (courseId, r) in recognized.Where(kv => !result.ContainsKey(kv.Key)))
        {
            result[courseId] = FromRecognized(r);
        }

        return result;
    }

    public static EffectiveAssignment FromRecognized(RecognizedStaffService.RecognizedCourse r)
    {
        var entries = new List<EffectiveAssignment.Entry>();
        var unresolved = new List<EffectiveAssignment.Pending>();
        foreach (var e in r.Result.Entries.OrderByDescending(x => x.IsPrimary).ThenBy(x => x.Role).ThenBy(x => r.People[x.StaffId].FullName))
        {
            var p = r.People[e.StaffId];
            if (e.Resolved)
            {
                entries.Add(new EffectiveAssignment.Entry(e.StaffId, p.FullName, p.Email, e.Role, p.CurrentRole, e.IsActive, e.IsPrimary, e.Components));
            }
            else
            {
                unresolved.Add(new EffectiveAssignment.Pending(e.StaffId, p.FullName, e.Role, e.IsActive, e.Reason ?? "Not settled by the records.", e.Suggested));
            }
        }

        return new EffectiveAssignment
        {
            Course = r.Course,
            Kind = "recognized",
            Entries = entries,
            Unresolved = unresolved,
            PrimaryCandidates = r.Result.PrimaryCandidates,
            PrimaryReason = r.Result.PrimaryReason,
            Terms = r.Terms,
            Evidence = r.Result.Entries.Select(e => e.Evidence).ToList(),
        };
    }
}
