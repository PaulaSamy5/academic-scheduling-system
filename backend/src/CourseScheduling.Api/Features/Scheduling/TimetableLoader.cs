using CourseScheduling.Domain;
using CourseScheduling.Api.Common;
using CourseScheduling.Api.Features.Groups;
using CourseScheduling.Domain.Entities;
using CourseScheduling.Domain.Scheduling;
using CourseScheduling.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace CourseScheduling.Api.Features.Scheduling;

public sealed record LoadedTerm(Term Term, IReadOnlyList<Session> Sessions, TermSchedule Schedule);

/// <summary>Reads one Term's timetable and builds the snapshot the conflict engine needs (DOMAIN-MODEL §4).</summary>
public sealed class TimetableLoader(SchedulingDbContext db)
{
    public async Task<LoadedTerm> LoadAsync(int termId, IEnumerable<int> extraGroupIds, CancellationToken ct)
    {
        var term = await db.Terms.AsNoTracking().Include(t => t.AcademicYear).FirstOrDefaultAsync(t => t.Id == termId, ct)
            ?? throw BusinessRuleException.NotFound("Term");

        var sessions = await db.Sessions.AsNoTracking()
            .Where(s => s.TermId == termId)
            .Include(s => s.Offering).ThenInclude(o => o.Course)
            .Include(s => s.Offering).ThenInclude(o => o.Audiences)
            .Include(s => s.Room)
            .Include(s => s.LectureBatch).ThenInclude(b => b!.Groups)
            .Include(s => s.Groups).ThenInclude(g => g.Group).ThenInclude(g => g.Program)
            .Include(s => s.Groups).ThenInclude(g => g.Group).ThenInclude(g => g.Specialization)
            .Include(s => s.Staff).ThenInclude(s => s.OfferingStaff).ThenInclude(os => os.StaffMember)
            .AsSplitQuery()
            .ToListAsync(ct);

        var extra = extraGroupIds.ToList();
        var groups = await db.Groups.AsNoTracking()
            .Include(g => g.Program).Include(g => g.Specialization)
            .Where(g => g.AcademicYearId == term.AcademicYearId || extra.Contains(g.Id))
            .ToListAsync(ct);
        var staff = await db.Staff.AsNoTracking().Include(s => s.AvailableDays).ToListAsync(ct);
        var rooms = await db.Rooms.AsNoTracking().ToListAsync(ct);

        var schedule = new TermSchedule
        {
            TermType = term.Type,
            AcademicYearId = term.AcademicYearId,
            Sessions = sessions.Select(ToScheduled).ToList(),
            Groups = groups.ToDictionary(g => g.Id, g => new GroupFacts(g.Id, GroupLabels.Describe(g), g.AcademicYearId, g.StudentCount, g.IsArchived, g.ProgramId, g.Level)),
            Staff = staff.ToDictionary(s => s.Id, s => new StaffFacts(
                s.Id, s.FullName, s.IsActive, s.EmploymentType, s.AvailabilityStatus,
                StaffAvailability.Normalize(s.AvailableDays.Select(d => d.Day)))),
            Rooms = rooms.ToDictionary(r => r.Id, r => new RoomFacts(r.Id, r.Code, r.Type, r.IsActive)),
        };

        return new LoadedTerm(term, sessions, schedule);
    }

    public static string Title(Session s) =>
        $"{s.Offering.Course.Code} {s.Type}{(string.IsNullOrWhiteSpace(s.SplitLabel) ? "" : $" ({s.SplitLabel})")}";

    private static ScheduledSession ToScheduled(Session s) => new(
        s.Id,
        Title(s),
        new PeriodSpan(s.Day, s.StartPeriod, s.PeriodCount),
        s.RoomId,
        s.Groups.Select(g => new GroupAttendance(g.GroupId, g.Participation, g.PartStudentCount, s.SplitLabel)).ToList(),
        s.Staff.Select(st => st.OfferingStaff.StaffMemberId).ToList(),
        s.Offering.Audiences.Select(a => new AudienceScope(a.ProgramId, a.Level, a.SectionId)).ToList());
}
