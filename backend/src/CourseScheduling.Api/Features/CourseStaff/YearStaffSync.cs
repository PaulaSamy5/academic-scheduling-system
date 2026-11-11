using CourseScheduling.Domain;
using CourseScheduling.Domain.Entities;
using CourseScheduling.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace CourseScheduling.Api.Features.CourseStaff;

/// <summary>What bringing a course's yearly staff into one offering would do (R-STF-18). Used for new offerings, for the preview and
/// for the apply step, so all three always agree.</summary>
public sealed record OfferingSyncPlan(
    IReadOnlyList<OfferingStaff> ToAdd,
    IReadOnlyList<string> AlreadyThere,
    IReadOnlyList<SyncDifferenceDto> Differs,
    IReadOnlyList<SyncSkipDto> Skipped);

public sealed record SyncDifferenceDto(string Name, IReadOnlyList<SessionType> OfferingHas, IReadOnlyList<SessionType> YearHas);

public sealed record SyncSkipDto(string Name, string Reason);

public static class YearStaffSync
{
    /// <summary>
    /// Adds what the offering is missing and leaves everything else alone: nobody is removed, nobody's components or primary status are
    /// changed. Staff already on the offering that differ from the year assignment are reported, not touched. An inactive person is
    /// never added (R-STF-14), and a TA only gets components the course has now; one with none left is skipped and reported. The
    /// offering's staff must be loaded. The rules themselves live in <see cref="OfferingStaffPlanner"/>.
    /// </summary>
    public static OfferingSyncPlan Plan(CourseOffering offering, Course course, IEnumerable<CourseYearStaff> yearStaff)
    {
        var list = yearStaff.ToList();
        var wanted = list
            .Select(y => new WantedStaff(y.StaffMemberId, y.StaffMember.FullName, y.RoleAtAssignment, y.StaffMember.CurrentRole, y.StaffMember.IsActive, y.IsPrimaryDoctor, y.Components))
            .ToList();
        return PlanFrom(offering, course.Components, wanted, list.ToDictionary(y => y.StaffMemberId, y => y.StaffMember));
    }

    /// <summary>The same plan for any list of wanted people (a course's yearly staff, or an earlier term's offering staff). <paramref name="members"/> holds each wanted person.</summary>
    public static OfferingSyncPlan PlanFrom(CourseOffering offering, TeachingComponents courseComponents, IReadOnlyList<WantedStaff> wanted, IReadOnlyDictionary<int, StaffMember> members)
    {
        var present = offering.Staff
            .Select(s => new PresentStaff(s.StaffMemberId, s.StaffMember?.FullName ?? string.Empty, s.RoleAtAssignment, s.IsPrimaryDoctor, s.Components))
            .ToList();
        var plan = OfferingStaffPlanner.Plan(wanted, present, courseComponents);

        var toAdd = plan.ToAdd
            .Select(a => new OfferingStaff
            {
                OfferingId = offering.Id,
                StaffMemberId = a.StaffId,
                StaffMember = members[a.StaffId],
                RoleAtAssignment = a.Role,
                IsPrimaryDoctor = a.IsPrimary,
                Components = a.Components,
            })
            .ToList();
        var differs = plan.Differs.Select(d => new SyncDifferenceDto(d.FullName, CourseComponents.ToTypes(d.Present), CourseComponents.ToTypes(d.Wanted))).ToList();
        var skipped = plan.Skipped.Select(s => new SyncSkipDto(s.FullName, s.Reason)).ToList();
        return new OfferingSyncPlan(toAdd, plan.AlreadyThere, differs, skipped);
    }

    /// <summary>The yearly staff of a course, with each person loaded.</summary>
    public static Task<List<CourseYearStaff>> LoadAsync(SchedulingDbContext db, int courseId, int academicYearId, CancellationToken ct) =>
        db.CourseYearStaff.Include(x => x.StaffMember).Include(x => x.Groups).Where(x => x.CourseId == courseId && x.AcademicYearId == academicYearId).ToListAsync(ct);

    /// <summary>
    /// A brand-new offering starts with its course's staff for that academic year (R-STF-18). Existing offerings are never touched by this.
    /// The offering's own staff list is filled in memory, so the caller's SaveChanges stores it.
    /// </summary>
    public static async Task AddDefaultsToNewOfferingAsync(SchedulingDbContext db, CourseOffering offering, Course course, int academicYearId, CancellationToken ct)
    {
        if (course.Id == 0)
        {
            return;   // a course created in the same operation cannot have yearly staff yet
        }

        var year = await LoadAsync(db, course.Id, academicYearId, ct);
        if (year.Count == 0)
        {
            return;
        }

        foreach (var added in Plan(offering, course, year).ToAdd)
        {
            offering.Staff.Add(added);
        }

        ApplyYearLinks(offering, year);
    }

    /// <summary>
    /// R-STF-19: gives the offering's staff the Group links the yearly staff has. Add-only, like the staff themselves: a person who
    /// already has links on the offering keeps them, and a link that would break the rules (two TAs of one component on a Group)
    /// is left out. The offering's staff and their links must be loaded.
    /// </summary>
    public static void ApplyYearLinks(CourseOffering offering, IEnumerable<CourseYearStaff> yearStaff)
    {
        foreach (var y in yearStaff.Where(y => y.Groups.Count > 0))
        {
            var target = offering.Staff.FirstOrDefault(s => s.StaffMemberId == y.StaffMemberId);
            if (target is null || target.Groups.Count > 0)
            {
                continue;
            }

            var wanted = y.Groups.Select(g => g.GroupId).Distinct().ToList();
            var tentative = offering.Staff.Select(s => new StaffGroupLink(
                s.StaffMemberId, s.StaffMember?.FullName ?? string.Empty, s.RoleAtAssignment, s.Components, s.StaffMember?.IsActive ?? true,
                s == target ? wanted : s.Groups.Select(g => g.GroupId).ToList())).ToList();
            if (StaffGroupRules.Validate(tentative, id => $"Group {id}") is not null)
            {
                continue;
            }

            foreach (var id in wanted)
            {
                target.Groups.Add(new OfferingStaffGroup { GroupId = id });
            }
        }
    }
}
