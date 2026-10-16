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
    /// never added (R-STF-14). The offering's staff must be loaded.
    /// </summary>
    public static OfferingSyncPlan Plan(CourseOffering offering, Course course, IEnumerable<CourseYearStaff> yearStaff)
    {
        var toAdd = new List<OfferingStaff>();
        var already = new List<string>();
        var differs = new List<SyncDifferenceDto>();
        var skipped = new List<SyncSkipDto>();
        var primarySeen = offering.Staff.Any(s => s.IsPrimaryDoctor);
        var offeringHasDoctors = offering.Staff.Any(s => s.RoleAtAssignment == StaffRole.Doctor);

        foreach (var y in yearStaff.OrderByDescending(x => x.IsPrimaryDoctor).ThenBy(x => x.RoleAtAssignment).ThenBy(x => x.StaffMember.FullName))
        {
            var member = y.StaffMember;
            var existing = offering.Staff.FirstOrDefault(s => s.StaffMemberId == y.StaffMemberId);
            if (existing is not null)
            {
                if (existing.Components == y.Components)
                {
                    already.Add(member.FullName);
                }
                else
                {
                    differs.Add(new SyncDifferenceDto(member.FullName, CourseComponents.ToTypes(existing.Components), CourseComponents.ToTypes(y.Components)));
                }

                continue;
            }

            if (!member.IsActive)
            {
                skipped.Add(new SyncSkipDto(member.FullName, "inactive: inactive staff cannot be assigned (R-STF-14)"));
                continue;
            }

            // A role that changed since the year assignment was made gets that role's default components, never a stale mask.
            var role = member.CurrentRole;
            var components = role == y.RoleAtAssignment && StaffComponents.IsValid(role, y.Components) ? y.Components : StaffComponents.DefaultFor(role, course.Components);
            var makePrimary = role == StaffRole.Doctor && y.IsPrimaryDoctor && !primarySeen;
            primarySeen |= makePrimary;
            toAdd.Add(new OfferingStaff { OfferingId = offering.Id, StaffMemberId = member.Id, StaffMember = member, RoleAtAssignment = role, IsPrimaryDoctor = makePrimary, Components = components });
        }

        // R-STF-09: an offering with Doctors has exactly one Primary. If the offering had none and the primary is not among the new Doctors, the first new Doctor is.
        if (!primarySeen && !offeringHasDoctors)
        {
            var first = toAdd.FirstOrDefault(a => a.RoleAtAssignment == StaffRole.Doctor);
            if (first is not null)
            {
                first.IsPrimaryDoctor = true;
            }
        }

        return new OfferingSyncPlan(toAdd, already, differs, skipped);
    }

    /// <summary>The yearly staff of a course, with each person loaded.</summary>
    public static Task<List<CourseYearStaff>> LoadAsync(SchedulingDbContext db, int courseId, int academicYearId, CancellationToken ct) =>
        db.CourseYearStaff.Include(x => x.StaffMember).Where(x => x.CourseId == courseId && x.AcademicYearId == academicYearId).ToListAsync(ct);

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
    }
}
