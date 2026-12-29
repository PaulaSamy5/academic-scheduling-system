using CourseScheduling.Api.Common;
using CourseScheduling.Domain;
using CourseScheduling.Domain.Entities;
using CourseScheduling.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CourseScheduling.Api.Features.Programs;

/// <summary>
/// Programs and their specializations, managed in-app (R-ACAD-04..07). Normally deactivated, never deleted (A11),
/// but a Program with nothing referencing it (no Specializations ever created, no Departments, no Groups, no
/// course audience entries) or a Specialization with nothing referencing it (no Groups, no child Specializations)
/// can be hard-deleted — a deliberate, explicitly-requested exception to A11 for these two entities.
/// </summary>
[ApiController]
[Route("api/programs")]
public sealed class ProgramsController(SchedulingDbContext db) : ControllerBase
{
    [HttpGet]
    public async Task<IReadOnlyList<ProgramDto>> List(CancellationToken ct)
    {
        var programs = await db.Programs.AsNoTracking().Include(p => p.Specializations).OrderBy(p => p.Name).ToListAsync(ct);
        return programs.Select(ToDto).ToList();
    }

    [HttpPost]
    public async Task<ProgramDto> Create(SaveProgramRequest request, CancellationToken ct)
    {
        var name = Text.Required(request.Name, "Program name");
        await EnsureUniqueProgramName(name, null, ct);
        var program = new AcademicProgram { Name = name };
        db.Programs.Add(program);
        await db.SaveChangesAsync(ct);
        return ToDto(program);
    }

    [HttpPut("{id:int}")]
    public async Task<ProgramDto> Update(int id, SaveProgramRequest request, CancellationToken ct)
    {
        var program = await db.Programs.Include(p => p.Specializations).FirstOrDefaultAsync(p => p.Id == id, ct)
            ?? throw BusinessRuleException.NotFound("Program");
        var name = Text.Required(request.Name, "Program name");
        await EnsureUniqueProgramName(name, id, ct);
        program.Name = name;
        program.IsActive = request.IsActive ?? program.IsActive;
        await db.SaveChangesAsync(ct);
        return ToDto(program);
    }

    /// <summary>
    /// A true delete, unlike everything else in this controller — only allowed when nothing references the
    /// Program at all (not even an inactive Specialization, since those have no delete endpoint of their own).
    /// Otherwise, deactivate it instead (PUT with IsActive: false).
    /// </summary>
    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id, CancellationToken ct)
    {
        var program = await db.Programs.FirstOrDefaultAsync(p => p.Id == id, ct) ?? throw BusinessRuleException.NotFound("Program");

        var specializationCount = await db.Specializations.CountAsync(s => s.ProgramId == id, ct);
        if (specializationCount > 0)
        {
            throw BusinessRuleException.Conflict(
                $"Cannot delete {program.Name}: it has {specializationCount} specialization(s) (active or not). Deactivate the program instead.");
        }

        var sectionCount = await db.Sections.CountAsync(s => s.ProgramId == id, ct);
        if (sectionCount > 0)
        {
            throw BusinessRuleException.Conflict($"Cannot delete {program.Name}: it has {sectionCount} department(s). Remove them first.");
        }

        var groupCount = await db.Groups.CountAsync(g => g.ProgramId == id, ct);
        if (groupCount > 0)
        {
            throw BusinessRuleException.Conflict($"Cannot delete {program.Name}: it has {groupCount} group(s). Remove them first.");
        }

        var audienceCount = await db.OfferingAudiences.CountAsync(a => a.ProgramId == id, ct);
        if (audienceCount > 0)
        {
            throw BusinessRuleException.Conflict($"Cannot delete {program.Name}: {audienceCount} course offering(s) target it in Courses & Teaching. Remove those first.");
        }

        db.Programs.Remove(program);
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    /// <summary>
    /// Creates a specialization inside a Department. It is stored against this Department copy and applies to the
    /// Department's copies from MinimumLevel upwards, so MinimumLevel can't be below the Level this copy sits at.
    /// </summary>
    [HttpPost("/api/sections/{sectionId:int}/specializations")]
    public async Task<SpecializationDto> AddSpecialization(int sectionId, SaveSpecializationRequest request, CancellationToken ct)
    {
        var section = await db.Sections.FirstOrDefaultAsync(s => s.Id == sectionId, ct)
            ?? throw BusinessRuleException.NotFound("Department");
        var name = Text.Required(request.Name, "Specialization name");
        if (request.MinimumLevel is not { } minimumLevel || !SchedulingRules.IsSpecializationLevel(minimumLevel))
        {
            throw new BusinessRuleException("Choose the Level (1–4) where this specialization starts.");
        }

        EnsureStartsWithinDepartment(section, minimumLevel);
        await EnsureNameFreeInDepartmentAsync(section, name, exceptId: null, ct);

        int? parentId = null;
        if (request.ParentSpecializationId is { } requestedParentId)
        {
            var parent = await db.Specializations.FirstOrDefaultAsync(s => s.Id == requestedParentId, ct)
                ?? throw BusinessRuleException.NotFound("Parent specialization");
            if (parent.SectionId != sectionId)
            {
                throw new BusinessRuleException($"{parent.Name} belongs to a different department.");
            }

            parentId = parent.Id;
        }

        var specialization = new Specialization
        {
            ProgramId = section.ProgramId,
            SectionId = section.Id,
            Name = name,
            ParentSpecializationId = parentId,
            MinimumLevel = minimumLevel,
        };
        db.Specializations.Add(specialization);
        await db.SaveChangesAsync(ct);
        return ToDto(specialization);
    }

    [HttpPut("/api/specializations/{id:int}")]
    public async Task<SpecializationDto> UpdateSpecialization(int id, SaveSpecializationRequest request, CancellationToken ct)
    {
        var specialization = await db.Specializations.Include(s => s.Section).FirstOrDefaultAsync(s => s.Id == id, ct)
            ?? throw BusinessRuleException.NotFound("Specialization");
        var name = Text.Required(request.Name, "Specialization name");
        await EnsureNameFreeInDepartmentAsync(specialization.Section, name, exceptId: id, ct);

        if (request.ParentSpecializationId is { } requestedParentId)
        {
            if (requestedParentId == id)
            {
                throw new BusinessRuleException("A specialization cannot be its own parent.");
            }

            var parent = await db.Specializations.FirstOrDefaultAsync(s => s.Id == requestedParentId, ct)
                ?? throw BusinessRuleException.NotFound("Parent specialization");
            if (parent.SectionId != specialization.SectionId)
            {
                throw new BusinessRuleException($"{parent.Name} belongs to a different department.");
            }

            await EnsureNoCycleAsync(id, requestedParentId, ct);
        }

        if (request.MinimumLevel is { } newMinimum && newMinimum != specialization.MinimumLevel)
        {
            if (!SchedulingRules.IsSpecializationLevel(newMinimum))
            {
                throw new BusinessRuleException("Level must be 1, 2, 3 or 4.");
            }

            EnsureStartsWithinDepartment(specialization.Section, newMinimum);

            // Raising the start level must not strand a group or audience that already uses it below the new level.
            var groupsBelow = await db.Groups.CountAsync(g => g.SpecializationId == id && g.Level < newMinimum, ct);
            var audiencesBelow = await db.OfferingAudiences.CountAsync(a => a.SpecializationId == id && a.Level < newMinimum, ct);
            if (groupsBelow + audiencesBelow > 0)
            {
                throw BusinessRuleException.Conflict(
                    $"Cannot start {specialization.Name} at Level {newMinimum}: {groupsBelow} group(s) and {audiencesBelow} course audience(s) already use it at a lower level.");
            }

            specialization.MinimumLevel = newMinimum;
        }

        specialization.Name = name;
        specialization.IsActive = request.IsActive ?? specialization.IsActive;
        specialization.ParentSpecializationId = request.ParentSpecializationId;
        await db.SaveChangesAsync(ct);
        return ToDto(specialization);
    }

    /// <summary>
    /// A true delete, same exception to A11 as Program's — only allowed when nothing references the
    /// Specialization: no Groups tagged with it, no course audience naming it, and no child Specialization.
    /// </summary>
    [HttpDelete("/api/specializations/{id:int}")]
    public async Task<IActionResult> DeleteSpecialization(int id, CancellationToken ct)
    {
        var specialization = await db.Specializations.FirstOrDefaultAsync(s => s.Id == id, ct)
            ?? throw BusinessRuleException.NotFound("Specialization");

        var groupCount = await db.Groups.CountAsync(g => g.SpecializationId == id, ct);
        if (groupCount > 0)
        {
            throw BusinessRuleException.Conflict($"Cannot delete {specialization.Name}: it has {groupCount} group(s) tagged with it. Remove or re-tag them first.");
        }

        var audienceCount = await db.OfferingAudiences.CountAsync(a => a.SpecializationId == id, ct);
        if (audienceCount > 0)
        {
            throw BusinessRuleException.Conflict($"Cannot delete {specialization.Name}: {audienceCount} course audience(s) use it. Remove those audiences first.");
        }

        var childCount = await db.Specializations.CountAsync(s => s.ParentSpecializationId == id, ct);
        if (childCount > 0)
        {
            throw BusinessRuleException.Conflict($"Cannot delete {specialization.Name}: it has {childCount} child specialization(s). Remove those first.");
        }

        db.Specializations.Remove(specialization);
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    private static void EnsureStartsWithinDepartment(StudentGroupSection section, int minimumLevel)
    {
        if (section.Level == SchedulingRules.NewcomersLevel)
        {
            throw new BusinessRuleException("Specializations are only available for Levels 1–4, not Newcomers.");
        }

        if (minimumLevel < section.Level)
        {
            throw new BusinessRuleException(
                $"\"{section.Name}\" starts at Level {section.Level}, so a specialization in it can start at Level {section.Level} or higher.");
        }
    }

    /// <summary>A name may be used once per Department, counting all of its linked copies at other Levels.</summary>
    private async Task EnsureNameFreeInDepartmentAsync(StudentGroupSection section, string name, int? exceptId, CancellationToken ct)
    {
        var lowerDepartment = section.Name.ToLower();
        var lowerName = name.ToLower();
        var taken = await db.Specializations.AnyAsync(s =>
            s.Id != exceptId &&
            s.Name.ToLower() == lowerName &&
            s.Section.AcademicYearId == section.AcademicYearId &&
            s.Section.ProgramId == section.ProgramId &&
            s.Section.Name.ToLower() == lowerDepartment, ct);
        if (taken)
        {
            throw BusinessRuleException.Conflict($"Department \"{section.Name}\" already has a specialization called \"{name}\".");
        }
    }

    /// <summary>Walks up from the proposed parent's own ancestor chain; rejects if it ever reaches back to
    /// <paramref name="specializationId"/>, which would make the specialization its own descendant.</summary>
    private async Task EnsureNoCycleAsync(int specializationId, int proposedParentId, CancellationToken ct)
    {
        int? currentId = proposedParentId;
        var guard = 0;
        while (currentId is { } cid)
        {
            if (cid == specializationId)
            {
                throw new BusinessRuleException("A specialization cannot be an ancestor of itself.");
            }

            if (++guard > 100)
            {
                break;
            }

            currentId = await db.Specializations.Where(s => s.Id == cid).Select(s => s.ParentSpecializationId).FirstOrDefaultAsync(ct);
        }
    }

    private async Task EnsureUniqueProgramName(string name, int? exceptId, CancellationToken ct)
    {
        if (await db.Programs.AnyAsync(p => p.Id != exceptId && p.Name.ToLower() == name.ToLower(), ct))
        {
            throw BusinessRuleException.Conflict($"A program called \"{name}\" already exists.");
        }
    }

    private static ProgramDto ToDto(AcademicProgram p) =>
        new(p.Id, p.Name, p.IsActive, p.Specializations.OrderBy(s => s.Name).Select(ToDto).ToList());

    private static SpecializationDto ToDto(Specialization s) => new(s.Id, s.ProgramId, s.SectionId, s.Name, s.IsActive, s.ParentSpecializationId, s.MinimumLevel);
}

public sealed record ProgramDto(int Id, string Name, bool IsActive, IReadOnlyList<SpecializationDto> Specializations);

/// <summary>ParentSpecializationId is null for a top-level specialization, or the Specialization this one is a sub-track of.</summary>
public sealed record SpecializationDto(int Id, int ProgramId, int SectionId, string Name, bool IsActive, int? ParentSpecializationId, int MinimumLevel);

public sealed record SaveProgramRequest(string Name, bool? IsActive);

public sealed record SaveSpecializationRequest(string Name, bool? IsActive, int? ParentSpecializationId, int? MinimumLevel);
