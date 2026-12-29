using CourseScheduling.Api.Common;
using CourseScheduling.Domain;
using CourseScheduling.Domain.Entities;
using CourseScheduling.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CourseScheduling.Api.Features.Groups;

/// <summary>
/// Sections ("Departments" in the UI): an optional container directly under a Level (Level → Department →
/// optional Specialization tag per Group → Groups). A Level is either Direct-Groups mode (Groups placed straight
/// on it, no Department) or Department mode (one or more Departments), never both — see GroupsController for the
/// other half of that mutual-exclusivity check. A Section is scoped only to an Academic Year, Program and Level.
/// </summary>
[ApiController]
public sealed class SectionsController(SchedulingDbContext db) : ControllerBase
{
    [HttpGet("api/academic-years/{yearId:int}/sections")]
    public async Task<IReadOnlyList<SectionDto>> List(int yearId, [FromQuery] int? termId = null, CancellationToken ct = default)
    {
        var includeNewcomers = await ShouldIncludeNewcomersAsync(yearId, termId, ct);
        var query = db.Sections.AsNoTracking()
            .Where(s => s.AcademicYearId == yearId);
        if (!includeNewcomers)
        {
            query = query.Where(s => s.Level != SchedulingRules.NewcomersLevel);
        }

        var sections = await query
            .Include(s => s.Program)
            .OrderBy(s => s.Program.Name).ThenBy(s => s.Level).ThenBy(s => s.Name)
            .ToListAsync(ct);

        var groupCounts = await db.Groups.AsNoTracking()
            .Where(g => g.AcademicYearId == yearId && g.SectionId != null)
            .GroupBy(g => g.SectionId!.Value)
            .Select(g => new { SectionId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.SectionId, x => x.Count, ct);

        return sections.Select(s => new SectionDto(s.Id, s.AcademicYearId, s.Name, s.ProgramId, s.Program.Name, s.Level, groupCounts.GetValueOrDefault(s.Id))).ToList();
    }

    [HttpPost("api/academic-years/{yearId:int}/sections")]
    public async Task<SectionDto> Create(int yearId, SaveSectionRequest request, CancellationToken ct)
    {
        if (!await db.AcademicYears.AnyAsync(y => y.Id == yearId, ct))
        {
            throw BusinessRuleException.NotFound("Academic year");
        }

        var section = new StudentGroupSection { AcademicYearId = yearId, Name = "" };
        await ApplyAsync(section, request, ct);
        db.Sections.Add(section);

        // A department carries on into every higher Level as a linked copy (same Academic Year, Program and name).
        // Newcomers (Spring-only) stays standalone and never copies into Levels 1–4.
        // A Level that already has it is left alone; a Level in Direct-Groups mode can't hold a department
        // (see ApplyAsync), so it is skipped and reported rather than altered.
        var alsoCreated = new List<int>();
        var skipped = new List<int>();
        if (section.Level >= SchedulingRules.MinLevel)
        {
            for (var higher = section.Level + 1; higher <= SchedulingRules.MaxLevel; higher++)
            {
                var lowerName = section.Name.ToLower();
                if (await db.Sections.AnyAsync(s => s.AcademicYearId == yearId && s.ProgramId == section.ProgramId && s.Level == higher && s.Name.ToLower() == lowerName, ct))
                {
                    continue;
                }

                if (await HasDirectGroupsAsync(yearId, section.ProgramId, higher, ct))
                {
                    skipped.Add(higher);
                    continue;
                }

                db.Sections.Add(new StudentGroupSection { AcademicYearId = yearId, ProgramId = section.ProgramId, Level = higher, Name = section.Name });
                alsoCreated.Add(higher);
            }
        }

        await db.SaveChangesAsync(ct);
        return (await GetAsync(section.Id, ct)) with { AlsoCreatedAtLevels = alsoCreated, SkippedLevels = skipped };
    }

    [HttpPut("api/sections/{id:int}")]
    public async Task<SectionDto> Update(int id, SaveSectionRequest request, CancellationToken ct)
    {
        var section = await db.Sections.FirstOrDefaultAsync(s => s.Id == id, ct) ?? throw BusinessRuleException.NotFound("Section");
        var oldName = section.Name;
        var sameSpot = request.ProgramId == section.ProgramId && request.Level == section.Level;
        await ApplyAsync(section, request, ct);

        // Linked copies share one name: renaming a department renames it at every Level it exists in. (Newcomers stays
        // standalone; moving a section to another Program or Level only moves this one section.)
        if (sameSpot && section.Level >= SchedulingRules.MinLevel && !string.Equals(oldName, section.Name, StringComparison.Ordinal))
        {
            var oldLower = oldName.ToLower();
            var newLower = section.Name.ToLower();
            var siblings = await db.Sections
                .Where(s => s.Id != id && s.AcademicYearId == section.AcademicYearId && s.ProgramId == section.ProgramId && s.Level >= SchedulingRules.MinLevel && s.Name.ToLower() == oldLower)
                .ToListAsync(ct);
            foreach (var sibling in siblings)
            {
                if (await db.Sections.AnyAsync(s => s.Id != sibling.Id && s.AcademicYearId == sibling.AcademicYearId && s.ProgramId == sibling.ProgramId
                                                     && s.Level == sibling.Level && s.Name.ToLower() == newLower, ct))
                {
                    throw BusinessRuleException.Conflict($"Cannot rename to \"{section.Name}\": {SchedulingRules.FormatLevel(sibling.Level)} already has a department with that name.");
                }

                sibling.Name = section.Name;
            }
        }

        await db.SaveChangesAsync(ct);
        return await GetAsync(id, ct);
    }

    /// <summary>
    /// Deletes the Department together with all its linked copies (same Academic Year, Program and name, at any
    /// Level) and, with them, their Groups. All-or-nothing: blocked, with nothing removed, if any of those Groups is on
    /// the timetable (SessionGroup) or any copy is still named by a course audience.
    /// </summary>
    [HttpDelete("api/sections/{id:int}")]
    public async Task<IActionResult> Delete(int id, CancellationToken ct)
    {
        var section = await db.Sections.AsNoTracking().FirstOrDefaultAsync(s => s.Id == id, ct)
            ?? throw BusinessRuleException.NotFound("Department");

        var lowerName = section.Name.ToLower();
        var copies = await db.Sections.Include(s => s.Groups)
            .Where(s => s.AcademicYearId == section.AcademicYearId && s.ProgramId == section.ProgramId && s.Name.ToLower() == lowerName
                && (section.Level == SchedulingRules.NewcomersLevel ? s.Id == section.Id : s.Level >= SchedulingRules.MinLevel))
            .OrderBy(s => s.Level)
            .ToListAsync(ct);
        var levels = string.Join(", ", copies.Select(c => SchedulingRules.FormatLevel(c.Level)));

        var groupIds = copies.SelectMany(c => c.Groups).Select(g => g.Id).ToList();
        var scheduledCount = await db.SessionGroups.CountAsync(sg => groupIds.Contains(sg.GroupId), ct);
        if (scheduledCount > 0)
        {
            throw BusinessRuleException.Conflict(
                $"\"{section.Name}\" cannot be deleted ({levels}): {scheduledCount} of its group(s) are already used in the timetable. Remove those sessions first.");
        }

        var sectionIds = copies.Select(c => c.Id).ToList();
        var audienceCount = await db.OfferingAudiences.CountAsync(a => a.SectionId != null && sectionIds.Contains(a.SectionId.Value), ct);
        if (audienceCount > 0)
        {
            throw BusinessRuleException.Conflict(
                $"\"{section.Name}\" cannot be deleted ({levels}): {audienceCount} course audience(s) refer to it. Remove those audiences first.");
        }

        // The department's specializations go with it, unless a course audience still names one of them.
        var specializations = await db.Specializations.Where(sp => sectionIds.Contains(sp.SectionId)).ToListAsync(ct);
        var specializationIds = specializations.Select(sp => sp.Id).ToList();
        var specAudienceCount = await db.OfferingAudiences.CountAsync(a => a.SpecializationId != null && specializationIds.Contains(a.SpecializationId.Value), ct);
        if (specAudienceCount > 0)
        {
            throw BusinessRuleException.Conflict(
                $"\"{section.Name}\" cannot be deleted ({levels}): {specAudienceCount} course audience(s) use its specializations. Remove those audiences first.");
        }

        db.Groups.RemoveRange(copies.SelectMany(c => c.Groups));
        db.Specializations.RemoveRange(specializations);
        db.Sections.RemoveRange(copies);
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    /// <summary>
    /// Copies the Departments (every Level) and their Specializations from another Academic Year into this one so a
    /// new year doesn't start empty. Groups are never copied. Safe to repeat: whatever already exists is left alone.
    /// A Level that holds groups directly can't take a department (Level mode), so it is skipped and reported.
    /// </summary>
    [HttpPost("api/academic-years/{yearId:int}/copy-structure")]
    public async Task<CopyStructureResultDto> CopyStructure(int yearId, CopyStructureRequest request, CancellationToken ct)
    {
        if (!await db.AcademicYears.AnyAsync(y => y.Id == yearId, ct))
        {
            throw BusinessRuleException.NotFound("Academic year");
        }

        if (request.FromYearId == yearId)
        {
            throw new BusinessRuleException("Choose a different academic year to copy from.");
        }

        if (!await db.AcademicYears.AnyAsync(y => y.Id == request.FromYearId, ct))
        {
            throw BusinessRuleException.NotFound("Source academic year");
        }

        var sourceSections = await db.Sections.AsNoTracking().Include(x => x.Program)
            .Where(x => x.AcademicYearId == request.FromYearId).OrderBy(x => x.Level).ThenBy(x => x.Name).ToListAsync(ct);
        var targetSections = await db.Sections.Where(x => x.AcademicYearId == yearId).ToListAsync(ct);
        var directGroups = await db.Groups.AsNoTracking()
            .Where(g => g.AcademicYearId == yearId && g.SectionId == null && g.ProgramId != null)
            .Select(g => new { ProgramId = g.ProgramId!.Value, Level = g.Level!.Value }).Distinct().ToListAsync(ct);
        var blockedLevels = directGroups.Select(g => (g.ProgramId, g.Level)).ToHashSet();

        var targetFor = new Dictionary<int, StudentGroupSection>();
        int created = 0, existing = 0;
        var skipped = new List<string>();
        foreach (var source in sourceSections)
        {
            var match = targetSections.FirstOrDefault(t => t.ProgramId == source.ProgramId && t.Level == source.Level
                && string.Equals(t.Name, source.Name, StringComparison.OrdinalIgnoreCase));
            if (match is not null)
            {
                targetFor[source.Id] = match;
                existing++;
                continue;
            }

            if (blockedLevels.Contains((source.ProgramId, source.Level)))
            {
                skipped.Add($"{source.Program.Name} · {SchedulingRules.FormatLevel(source.Level)} · {source.Name} (that level already holds groups directly)");
                continue;
            }

            var copy = new StudentGroupSection { AcademicYearId = yearId, ProgramId = source.ProgramId, Level = source.Level, Name = source.Name };
            db.Sections.Add(copy);
            targetSections.Add(copy);
            targetFor[source.Id] = copy;
            created++;
        }

        var sourceIds = sourceSections.Select(x => x.Id).ToList();
        var sourceSpecs = await db.Specializations.AsNoTracking().Where(sp => sourceIds.Contains(sp.SectionId))
            .OrderBy(sp => sp.ParentSpecializationId != null).ThenBy(sp => sp.Name).ToListAsync(ct);
        var targetIds = targetSections.Where(t => t.Id != 0).Select(t => t.Id).ToList();
        var existingSpecs = await db.Specializations.Include(sp => sp.Section).Where(sp => targetIds.Contains(sp.SectionId)).ToListAsync(ct);
        var copiedSpecFor = new Dictionary<int, Specialization>();
        int specsCreated = 0, specsExisting = 0;
        foreach (var source in sourceSpecs)
        {
            if (!targetFor.TryGetValue(source.SectionId, out var owner))
            {
                continue;
            }

            var already = existingSpecs.FirstOrDefault(sp => sp.ProgramId == owner.ProgramId
                && string.Equals(sp.Section.Name, owner.Name, StringComparison.OrdinalIgnoreCase)
                && string.Equals(sp.Name, source.Name, StringComparison.OrdinalIgnoreCase));
            if (already is not null)
            {
                copiedSpecFor[source.Id] = already;
                specsExisting++;
                continue;
            }

            var newSpec = new Specialization
            {
                ProgramId = owner.ProgramId,
                Section = owner,
                Name = source.Name,
                IsActive = source.IsActive,
                MinimumLevel = Math.Max(source.MinimumLevel, owner.Level),
                Parent = source.ParentSpecializationId is { } parentId && copiedSpecFor.TryGetValue(parentId, out var parent) ? parent : null,
            };
            db.Specializations.Add(newSpec);
            copiedSpecFor[source.Id] = newSpec;
            specsCreated++;
        }

        await db.SaveChangesAsync(ct);
        return new CopyStructureResultDto(created, existing, skipped, specsCreated, specsExisting);
    }

    private async Task ApplyAsync(StudentGroupSection section, SaveSectionRequest request, CancellationToken ct)
    {
        var name = Text.Required(request.Name, "Section name");

        if (!SchedulingRules.IsValidLevel(request.Level))
        {
            throw new BusinessRuleException("Level must be Newcomers (0), 1, 2, 3 or 4.");
        }

        if (request.Level == SchedulingRules.NewcomersLevel)
        {
            await EnsureSpringTermAsync(section.AcademicYearId, request.TermId, ct);
        }
        else if (request.TermId is { } termId)
        {
            await EnsureTermInYearAsync(section.AcademicYearId, termId, ct);
        }

        var program = await db.Programs.FirstOrDefaultAsync(p => p.Id == request.ProgramId, ct)
            ?? throw BusinessRuleException.NotFound("Program");
        if (!program.IsActive && request.ProgramId != section.ProgramId)
        {
            throw new BusinessRuleException($"{program.Name} is inactive and cannot be used.");
        }

        var duplicate = await db.Sections.AnyAsync(s =>
            s.Id != section.Id &&
            s.AcademicYearId == section.AcademicYearId &&
            s.ProgramId == request.ProgramId &&
            s.Level == request.Level &&
            s.Name.ToLower() == name.ToLower(), ct);

        if (duplicate)
        {
            throw BusinessRuleException.Conflict($"Section \"{name}\" already exists for {SchedulingRules.FormatLevel(request.Level)} in this academic year.");
        }

        // A Level is either Direct-Groups mode or Department mode, never both.
        if (await HasDirectGroupsAsync(section.AcademicYearId, request.ProgramId, request.Level, ct))
        {
            throw BusinessRuleException.Conflict($"{SchedulingRules.FormatLevel(request.Level)} already has direct groups. Move or edit them before creating a department.");
        }

        section.Name = name;
        section.ProgramId = request.ProgramId;
        section.Level = request.Level;
    }

    private Task<bool> HasDirectGroupsAsync(int yearId, int programId, int level, CancellationToken ct) =>
        db.Groups.AnyAsync(g => g.AcademicYearId == yearId && g.ProgramId == programId && g.Level == level && g.SectionId == null, ct);

    private async Task<bool> ShouldIncludeNewcomersAsync(int yearId, int? termId, CancellationToken ct)
    {
        if (termId is not { } tid)
        {
            return true;
        }

        var term = await EnsureTermInYearAsync(yearId, tid, ct);
        return term.Type == TermType.Spring;
    }

    private async Task<Term> EnsureTermInYearAsync(int yearId, int termId, CancellationToken ct)
    {
        var term = await db.Terms.AsNoTracking().FirstOrDefaultAsync(t => t.Id == termId, ct)
            ?? throw BusinessRuleException.NotFound("Term");
        if (term.AcademicYearId != yearId)
        {
            throw new BusinessRuleException("The selected term belongs to a different academic year.");
        }

        return term;
    }

    private async Task EnsureSpringTermAsync(int yearId, int? termId, CancellationToken ct)
    {
        if (termId is not { } tid)
        {
            throw new BusinessRuleException("Newcomers is only available in the Spring term. Select a Spring term first.");
        }

        var term = await EnsureTermInYearAsync(yearId, tid, ct);
        if (term.Type != TermType.Spring)
        {
            throw new BusinessRuleException("Newcomers is only available in the Spring term.");
        }
    }

    private async Task<SectionDto> GetAsync(int id, CancellationToken ct)
    {
        var s = await db.Sections.AsNoTracking().Include(x => x.Program).FirstAsync(x => x.Id == id, ct);
        var groupCount = await db.Groups.CountAsync(g => g.SectionId == id, ct);
        return new SectionDto(s.Id, s.AcademicYearId, s.Name, s.ProgramId, s.Program.Name, s.Level, groupCount);
    }
}

/// <summary>AlsoCreatedAtLevels / SkippedLevels are only filled in by Create: the higher Levels that received a linked
/// copy, and those that couldn't (they are in Direct-Groups mode).</summary>
public sealed record SectionDto(int Id, int AcademicYearId, string Name, int ProgramId, string ProgramName, int Level, int GroupCount,
    IReadOnlyList<int>? AlsoCreatedAtLevels = null, IReadOnlyList<int>? SkippedLevels = null);

public sealed record SaveSectionRequest(string Name, int ProgramId, int Level, int? TermId = null);

public sealed record CopyStructureRequest(int FromYearId);

public sealed record CopyStructureResultDto(
    int DepartmentsCreated, int DepartmentsAlreadyThere, IReadOnlyList<string> DepartmentsSkipped,
    int SpecializationsCreated, int SpecializationsAlreadyThere);
