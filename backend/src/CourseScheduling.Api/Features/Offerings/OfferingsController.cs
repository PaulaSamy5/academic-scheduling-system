using CourseScheduling.Api.Features.CourseStaff;
using CourseScheduling.Api.Common;
using CourseScheduling.Domain;
using CourseScheduling.Domain.Entities;
using CourseScheduling.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CourseScheduling.Api.Features.Offerings;

/// <summary>
/// Courses offered in a term, who takes them (audience) and who teaches them (R-CRS-02, R-ACAD-09, R-STF-08..10).
/// </summary>
[ApiController]
public sealed class OfferingsController(SchedulingDbContext db) : ControllerBase
{
    [HttpGet("api/terms/{termId:int}/offerings")]
    public async Task<IReadOnlyList<OfferingDto>> List(int termId, CancellationToken ct)
    {
        var offerings = await Query().Where(o => o.TermId == termId).ToListAsync(ct);
        return offerings.OrderBy(o => o.Course.Code).Select(ToDto).ToList();
    }

    /// <summary>
    /// Offers a Course this term. When a Level/Program/Specialization context is given (the drill-down flow),
    /// the matching audience is attached in the same call, and an existing Offering for this Course is reused
    /// rather than rejected, so a Course may carry several audience contexts (R-ACAD-09).
    /// </summary>
    [HttpPost("api/terms/{termId:int}/offerings")]
    public async Task<OfferingDto> Create(int termId, CreateOfferingRequest request, CancellationToken ct)
    {
        var term = await db.Terms.AsNoTracking().FirstOrDefaultAsync(t => t.Id == termId, ct)
            ?? throw BusinessRuleException.NotFound("Term");

        var course = await db.Courses.FirstOrDefaultAsync(c => c.Id == request.CourseId, ct) ?? throw BusinessRuleException.NotFound("Course");
        if (!course.IsActive)
        {
            throw new BusinessRuleException($"{course.Code} is inactive and cannot be offered.");
        }

        var hasContext = request.ProgramId is not null || request.SpecializationId is not null || request.Level is not null || request.SectionId is not null;
        var academicYearId = term.AcademicYearId;
        var level = await ValidateAudienceContextAsync(request.ProgramId, request.SpecializationId, request.Level, request.SectionId, academicYearId, term.Type, hasContext, ct);
        if (hasContext && level is null)
        {
            throw new BusinessRuleException("A course audience must specify a Level.");
        }

        var offering = await db.Offerings.Include(o => o.Audiences).FirstOrDefaultAsync(o => o.TermId == termId && o.CourseId == course.Id, ct);
        if (offering is null)
        {
            offering = new CourseOffering { TermId = termId, CourseId = course.Id };
            db.Offerings.Add(offering);
            // R-STF-18: a new offering starts with the course's staff for this term's academic year. Existing offerings are never touched here.
            await YearStaffSync.AddDefaultsToNewOfferingAsync(db, offering, course, academicYearId, ct);
        }
        else if (!hasContext)
        {
            throw BusinessRuleException.Conflict($"{course.Code} is already offered this term.");
        }

        if (hasContext)
        {
            if (offering.Audiences.Any(a => a.ProgramId == request.ProgramId && a.SpecializationId == request.SpecializationId && a.Level == level && a.SectionId == request.SectionId))
            {
                throw BusinessRuleException.Conflict($"{course.Code} is already offered in this context.");
            }

            await EnsureNoOverlapAsync(offering, course.Code, request.ProgramId, level, request.SectionId, ct);
            offering.Audiences.Add(new OfferingAudience { ProgramId = request.ProgramId, SpecializationId = request.SpecializationId, SectionId = request.SectionId, Level = level });
        }

        await db.SaveChangesAsync(ct);
        return await GetAsync(offering.Id, ct);
    }

    [HttpDelete("api/offerings/{id:int}")]
    public async Task<IActionResult> Delete(int id, CancellationToken ct)
    {
        var offering = await db.Offerings.FirstOrDefaultAsync(o => o.Id == id, ct) ?? throw BusinessRuleException.NotFound("Course offering");
        if (await db.Sessions.AnyAsync(s => s.OfferingId == id, ct))
        {
            throw BusinessRuleException.Conflict("This course already has sessions on the timetable. Remove them first.");
        }

        db.Offerings.Remove(offering);
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    // ── Audience: which Programs/Levels take the course this term ──────────

    [HttpPost("api/offerings/{id:int}/audiences")]
    public async Task<OfferingDto> AddAudience(int id, AddAudienceRequest request, CancellationToken ct)
    {
        var offering = await db.Offerings.Include(o => o.Audiences).Include(o => o.Term).Include(o => o.Course).FirstOrDefaultAsync(o => o.Id == id, ct)
            ?? throw BusinessRuleException.NotFound("Course offering");

        var level = await ValidateAudienceContextAsync(
            request.ProgramId, request.SpecializationId, request.Level, request.SectionId, offering.Term.AcademicYearId, offering.Term.Type, hasContext: true, ct);

        if (level is null)
        {
            throw new BusinessRuleException("A course audience must specify a Level.");
        }

        if (offering.Audiences.Any(a => a.ProgramId == request.ProgramId && a.SpecializationId == request.SpecializationId && a.Level == level && a.SectionId == request.SectionId))
        {
            throw BusinessRuleException.Conflict("This audience is already listed for the course.");
        }

        await EnsureNoOverlapAsync(offering, offering.Course.Code, request.ProgramId, level, request.SectionId, ct);
        offering.Audiences.Add(new OfferingAudience { ProgramId = request.ProgramId, SpecializationId = request.SpecializationId, SectionId = request.SectionId, Level = level });
        await db.SaveChangesAsync(ct);
        return await GetAsync(id, ct);
    }

    /// <summary>
    /// One course may not reach the same students through two audiences (see <see cref="AudienceOverlap"/>): Common at a
    /// Level covers every Program, a Program covers its Departments and Specializations, and only two different
    /// Departments of the same Program and Level are separate. Only new audiences are checked; existing ones are kept.
    /// </summary>
    private async Task EnsureNoOverlapAsync(CourseOffering offering, string courseCode, int? programId, int? level, int? sectionId, CancellationToken ct)
    {
        var candidate = new AudienceScope(programId, level, sectionId);
        var clash = offering.Audiences.FirstOrDefault(a => AudienceOverlap.Overlaps(new AudienceScope(a.ProgramId, a.Level, a.SectionId), candidate));
        if (clash is null)
        {
            return;
        }

        var programName = clash.ProgramId is { } pid ? await db.Programs.Where(p => p.Id == pid).Select(p => p.Name).FirstOrDefaultAsync(ct) : null;
        var sectionName = clash.SectionId is { } sid ? await db.Sections.Where(s => s.Id == sid).Select(s => s.Name).FirstOrDefaultAsync(ct) : null;
        var levelText = clash.Level is { } l ? SchedulingRules.FormatLevel(l) : "every level";
        var where = clash.ProgramId is null
            ? $"Common for {levelText}"
            : sectionName is not null ? $"{programName ?? "its program"}, Department {sectionName}, {levelText}" : $"{programName ?? "its program"}, {levelText}";
        throw BusinessRuleException.Conflict($"{courseCode} is already assigned to {where}, which overlaps this audience.");
    }

    /// <summary>
    /// Validates an audience context (R-ACAD-09) and returns the effective Level to store. A Program must exist and
    /// the Specialization, if any, must belong to it. A null Program means "common to every Program at this Level"
    /// (hasContext distinguishes that from a bare Create call with no context at all, which skips this check
    /// entirely): the Specialization and Department must then be unset and the Level must be given.
    /// A Department (Section, 2026-10-03), if given, must belong to the same Program and to the same academic year
    /// as the offering's term; its own Level then becomes the effective Level (a Department is inherently
    /// Level-specific), overriding/confirming whatever Level was passed in.
    /// </summary>
    private async Task<int?> ValidateAudienceContextAsync(
        int? programId, int? specializationId, int? level, int? sectionId, int academicYearId, TermType termType, bool hasContext, CancellationToken ct)
    {
        int? specializationMinimumLevel = null;
        string? specializationName = null;
        if (programId is { } pid)
        {
            if (!await db.Programs.AnyAsync(p => p.Id == pid, ct))
            {
                throw BusinessRuleException.NotFound("Program");
            }

            StudentGroupSection? chosenSection = null;
            if (sectionId is { } chosenId)
            {
                chosenSection = await db.Sections.FirstOrDefaultAsync(s => s.Id == chosenId, ct);
            }

            if (specializationId is { } specId)
            {
                var specialization = await db.Specializations.Include(s => s.Section).FirstOrDefaultAsync(s => s.Id == specId && s.ProgramId == pid, ct)
                    ?? throw new BusinessRuleException("The specialization does not belong to the selected program.");
                if (chosenSection is null)
                {
                    throw new BusinessRuleException($"{specialization.Name} belongs to Department \"{specialization.Section.Name}\": choose that department to use it.");
                }

                if (!SpecializationScope.SameDepartment(specialization.Section, chosenSection))
                {
                    throw new BusinessRuleException($"{specialization.Name} belongs to Department \"{specialization.Section.Name}\", not \"{chosenSection.Name}\".");
                }

                specializationMinimumLevel = specialization.MinimumLevel;
                specializationName = specialization.Name;
            }

            if (sectionId is { } secId)
            {
                var section = await db.Sections.FirstOrDefaultAsync(s => s.Id == secId, ct) ?? throw BusinessRuleException.NotFound("Department");
                if (section.ProgramId != pid)
                {
                    throw new BusinessRuleException("The department does not belong to the selected program.");
                }

                if (section.AcademicYearId != academicYearId)
                {
                    throw new BusinessRuleException("The department belongs to a different academic year than this course's term.");
                }

                if (level is { } requestedLevel && requestedLevel != section.Level)
                {
                    throw new BusinessRuleException($"\"{section.Name}\" is a {SchedulingRules.FormatLevel(section.Level)} department, not {SchedulingRules.FormatLevel(requestedLevel)}.");
                }

                level = section.Level;
            }
        }
        else if (hasContext)
        {
            if (specializationId is not null)
            {
                throw new BusinessRuleException("A common audience (no program) cannot have a specialization.");
            }

            if (sectionId is not null)
            {
                throw new BusinessRuleException("A common audience (no program) cannot have a department.");
            }

            if (level is null)
            {
                throw new BusinessRuleException("A common audience (no program) must specify a Level.");
            }
        }

        if (level is { } lvl)
        {
            if (!SchedulingRules.IsValidLevel(lvl))
            {
                throw new BusinessRuleException("Level must be Newcomers (0), 1, 2, 3 or 4.");
            }

            if (!SchedulingRules.IsLevelAllowedInTerm(lvl, termType))
            {
                throw new BusinessRuleException("Newcomers is only available in the Spring term.");
            }
        }

        if (specializationMinimumLevel is { } minimum && level is { } audienceLevel
            && !SchedulingRules.IsSpecializationAvailableAt(minimum, audienceLevel))
        {
            throw new BusinessRuleException($"{specializationName} starts at Level {minimum} and cannot be used for {SchedulingRules.FormatLevel(audienceLevel)}.");
        }

        return level;
    }

    [HttpDelete("api/offerings/{id:int}/audiences/{audienceId:int}")]
    public async Task<OfferingDto> RemoveAudience(int id, int audienceId, CancellationToken ct)
    {
        var audience = await db.OfferingAudiences.FirstOrDefaultAsync(a => a.Id == audienceId && a.OfferingId == id, ct)
            ?? throw BusinessRuleException.NotFound("Audience");
        db.OfferingAudiences.Remove(audience);
        await db.SaveChangesAsync(ct);
        return await GetAsync(id, ct);
    }

    // ── Teaching staff of the offering ─────────────────────────────────────

    /// <summary>
    /// Adds a staff member to the offering with their current role as a snapshot (R-STF-06). The Primary Doctor is optional
    /// (R-STF-09): a Doctor becomes primary only when the request asks for it, never automatically.
    /// </summary>
    [HttpPost("api/offerings/{id:int}/staff")]
    public async Task<OfferingDto> AddStaff(int id, AddOfferingStaffRequest request, CancellationToken ct)
    {
        var offering = await db.Offerings.Include(o => o.Staff).Include(o => o.Course).FirstOrDefaultAsync(o => o.Id == id, ct)
            ?? throw BusinessRuleException.NotFound("Course offering");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.LockTermAsync(offering.TermId, ct);

        var member = await db.Staff.FirstOrDefaultAsync(s => s.Id == request.StaffId, ct) ?? throw BusinessRuleException.NotFound("Staff member");
        if (!member.IsActive)
        {
            throw new BusinessRuleException($"{member.FullName} is inactive and cannot be assigned (R-STF-14).");
        }

        if (offering.Staff.Any(s => s.StaffMemberId == member.Id))
        {
            throw BusinessRuleException.Conflict($"{member.FullName} is already teaching this course.");
        }

        var isDoctor = member.CurrentRole == StaffRole.Doctor;
        var makePrimary = isDoctor && request.MakePrimary == true;
        if (makePrimary)
        {
            offering.Staff.ForEach(s => s.IsPrimaryDoctor = false);
            await db.SaveChangesAsync(ct); // release the "one primary" unique index before setting the new one
        }

        // R-STF-18: what they teach. Nothing chosen = a Doctor the Lecture, a TA every non-lecture component the course has.
        if (!StaffComponents.TryNormalize(member.CurrentRole, request.Components, offering.Course.Components, out var components, out var componentsError))
        {
            throw new BusinessRuleException($"{member.FullName}: {componentsError}");
        }

        offering.Staff.Add(new OfferingStaff { StaffMemberId = member.Id, RoleAtAssignment = member.CurrentRole, IsPrimaryDoctor = makePrimary, Components = components });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await GetAsync(id, ct);
    }

    /// <summary>Changes what a TA on the offering teaches (Tutorial / Section, Lab or both). It only changes who the cards start with.</summary>
    [HttpPut("api/offerings/{id:int}/staff/{offeringStaffId:int}/components")]
    public async Task<OfferingDto> SetStaffComponents(int id, int offeringStaffId, SetStaffComponentsRequest request, CancellationToken ct)
    {
        var offering = await db.Offerings.Include(o => o.Staff).ThenInclude(s => s.StaffMember).Include(o => o.Course).FirstOrDefaultAsync(o => o.Id == id, ct)
            ?? throw BusinessRuleException.NotFound("Course offering");
        var target = offering.Staff.FirstOrDefault(s => s.Id == offeringStaffId) ?? throw BusinessRuleException.NotFound("Teaching staff entry");
        if (target.RoleAtAssignment == StaffRole.Doctor)
        {
            throw new BusinessRuleException("A Doctor teaches the Lecture; only a Teaching Assistant has components to choose.");
        }

        if (request.Components is not { Count: > 0 })
        {
            throw new BusinessRuleException("Choose Tutorial / Section, Lab or both.");
        }

        if (!StaffComponents.TryNormalize(target.RoleAtAssignment, request.Components, offering.Course.Components, out var components, out var error))
        {
            throw new BusinessRuleException($"{target.StaffMember.FullName}: {error}");
        }

        target.Components = components;
        await db.SaveChangesAsync(ct);
        return await GetAsync(id, ct);
    }

    [HttpPut("api/offerings/{id:int}/staff/{offeringStaffId:int}/primary")]
    public async Task<OfferingDto> MakePrimary(int id, int offeringStaffId, CancellationToken ct)
    {
        var offering = await db.Offerings.Include(o => o.Staff).ThenInclude(s => s.StaffMember).FirstOrDefaultAsync(o => o.Id == id, ct)
            ?? throw BusinessRuleException.NotFound("Course offering");
        var target = offering.Staff.FirstOrDefault(s => s.Id == offeringStaffId) ?? throw BusinessRuleException.NotFound("Teaching staff entry");
        if (target.RoleAtAssignment != StaffRole.Doctor)
        {
            throw new BusinessRuleException("Only a Doctor can be the Primary Doctor.");
        }

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        offering.Staff.ForEach(s => s.IsPrimaryDoctor = false);
        await db.SaveChangesAsync(ct);
        target.IsPrimaryDoctor = true;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await GetAsync(id, ct);
    }

    /// <summary>Clears the Primary Doctor: the offering then has none, which is a valid state (R-STF-09). No other Doctor is chosen instead.</summary>
    [HttpDelete("api/offerings/{id:int}/staff/{offeringStaffId:int}/primary")]
    public async Task<OfferingDto> ClearPrimary(int id, int offeringStaffId, CancellationToken ct)
    {
        var offering = await db.Offerings.Include(o => o.Staff).FirstOrDefaultAsync(o => o.Id == id, ct)
            ?? throw BusinessRuleException.NotFound("Course offering");
        var target = offering.Staff.FirstOrDefault(s => s.Id == offeringStaffId) ?? throw BusinessRuleException.NotFound("Teaching staff entry");
        if (target.IsPrimaryDoctor)
        {
            target.IsPrimaryDoctor = false;
            await db.SaveChangesAsync(ct);
        }

        return await GetAsync(id, ct);
    }

    /// <summary>A12: staff cannot be removed while assigned to the offering's sessions. Removing the Primary Doctor leaves the offering with none.</summary>
    [HttpDelete("api/offerings/{id:int}/staff/{offeringStaffId:int}")]
    public async Task<OfferingDto> RemoveStaff(int id, int offeringStaffId, CancellationToken ct)
    {
        var offering = await db.Offerings.Include(o => o.Staff).ThenInclude(s => s.StaffMember).FirstOrDefaultAsync(o => o.Id == id, ct)
            ?? throw BusinessRuleException.NotFound("Course offering");
        var target = offering.Staff.FirstOrDefault(s => s.Id == offeringStaffId) ?? throw BusinessRuleException.NotFound("Teaching staff entry");

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.LockTermAsync(offering.TermId, ct);
        var sessionCount = await db.SessionStaff.CountAsync(s => s.OfferingStaffId == offeringStaffId, ct);
        if (sessionCount > 0)
        {
            throw BusinessRuleException.Conflict(
                $"{target.StaffMember.FullName} is assigned to {sessionCount} session(s) of this course. Remove them from those sessions first.");
        }

        db.OfferingStaff.Remove(target);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await GetAsync(id, ct);
    }

    private IQueryable<CourseOffering> Query() => db.Offerings.AsNoTracking()
        .Include(o => o.Course)
        .Include(o => o.Audiences).ThenInclude(a => a.Program)
        .Include(o => o.Audiences).ThenInclude(a => a.Specialization)
        .Include(o => o.Audiences).ThenInclude(a => a.Section)
        .Include(o => o.Staff).ThenInclude(s => s.StaffMember)
        .Include(o => o.Staff).ThenInclude(s => s.Groups)
        .Include(o => o.Sessions)
        .AsSplitQuery();

    private async Task<OfferingDto> GetAsync(int id, CancellationToken ct) => ToDto(await Query().FirstAsync(o => o.Id == id, ct));

    private static OfferingDto ToDto(CourseOffering o) => new(
        o.Id,
        o.TermId,
        o.CourseId,
        o.Course.Code,
        o.Course.Name,
        o.Audiences
            .OrderBy(a => a.ProgramId is null ? 0 : 1).ThenBy(a => a.Program?.Name).ThenBy(a => a.Level)
            .Select(a => new AudienceDto(a.Id, a.ProgramId, a.Program?.Name, a.SpecializationId, a.Specialization?.Name, a.SectionId, a.Section?.Name, a.Level))
            .ToList(),
        o.Staff
            .OrderByDescending(s => s.IsPrimaryDoctor).ThenBy(s => s.RoleAtAssignment).ThenBy(s => s.StaffMember.FullName)
            .Select(s => new OfferingStaffDto(s.Id, s.StaffMemberId, s.StaffMember.FullName, s.StaffMember.Email, s.RoleAtAssignment, s.IsPrimaryDoctor, s.StaffMember.IsActive, CourseComponents.ToTypes(s.Components), s.Groups.Select(g => g.GroupId).Order().ToList()))
            .ToList(),
        new SessionCountsDto(
            o.Sessions.Count(s => s.Type == SessionType.Lecture),
            o.Sessions.Count(s => s.Type == SessionType.Tutorial),
            o.Sessions.Count(s => s.Type == SessionType.Lab)),
        o.Course.LecturePeriods,
        CourseComponents.ToTypes(o.Course.Components));
}

public sealed record OfferingDto(
    int Id,
    int TermId,
    int CourseId,
    string CourseCode,
    string CourseName,
    IReadOnlyList<AudienceDto> Audiences,
    IReadOnlyList<OfferingStaffDto> Staff,
    SessionCountsDto ScheduledSessions,
    int LecturePeriods,
    IReadOnlyList<SessionType> Components);

/// <summary>ProgramId/ProgramName are null for a "common to every Program at this Level" audience (R-ACAD-09). SectionId/SectionName (the "Department") are an optional narrowing within the Program, independent of Specialization.</summary>
public sealed record AudienceDto(int Id, int? ProgramId, string? ProgramName, int? SpecializationId, string? SpecializationName, int? SectionId, string? SectionName, int? Level);

public sealed record OfferingStaffDto(int Id, int StaffId, string FullName, string? Email, StaffRole Role, bool IsPrimaryDoctor, bool IsActive, IReadOnlyList<SessionType> Components, IReadOnlyList<int>? GroupIds = null);   // R-STF-19: the Groups this person is responsible for

public sealed record SessionCountsDto(int Lecture, int Tutorial, int Lab);

/// <summary>ProgramId/SpecializationId/Level together describe the drill-down context to attach in the same call (R-ACAD-09).</summary>
public sealed record CreateOfferingRequest(int CourseId, int? ProgramId, int? SpecializationId, int? Level, int? SectionId = null);

public sealed record AddAudienceRequest(int? ProgramId, int? SpecializationId, int? SectionId, int? Level);

/// <summary><c>Components</c> for a TA: Tutorial and/or Lab (blank = every one the course has). A Doctor is always Lecture.</summary>
public sealed record AddOfferingStaffRequest(int StaffId, bool? MakePrimary, IReadOnlyList<SessionType>? Components = null);

public sealed record SetStaffComponentsRequest(IReadOnlyList<SessionType> Components);
