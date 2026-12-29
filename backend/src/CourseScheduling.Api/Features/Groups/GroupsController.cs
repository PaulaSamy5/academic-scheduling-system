using CourseScheduling.Api.Common;
using CourseScheduling.Domain;
using CourseScheduling.Api.Features.LectureSplitting;
using CourseScheduling.Domain.Entities;
using CourseScheduling.Domain.LectureSplitting;
using CourseScheduling.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CourseScheduling.Api.Features.Groups;

/// <summary>Student groups, each belonging to one academic year (R-GRP-05..13).</summary>
[ApiController]
public sealed class GroupsController(SchedulingDbContext db) : ControllerBase
{
    [HttpGet("api/academic-years/{yearId:int}/groups")]
    public async Task<IReadOnlyList<GroupDto>> List(int yearId, [FromQuery] int? termId = null, CancellationToken ct = default)
    {
        var includeNewcomers = await ShouldIncludeNewcomersAsync(yearId, termId, ct);
        var sessionCounts = await db.SessionGroups.AsNoTracking()
            .Where(sg => sg.Group.AcademicYearId == yearId)
            .GroupBy(sg => sg.GroupId)
            .Select(g => new { GroupId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.GroupId, x => x.Count, ct);

        var query = Query().Where(g => g.AcademicYearId == yearId);
        if (!includeNewcomers)
        {
            query = query.Where(g => g.Level != SchedulingRules.NewcomersLevel);
        }

        var groups = await query.ToListAsync(ct);
        return groups
            // One group order everywhere (Domain GroupOrdering: department, then natural name, then id), the same the Timetable's selector and
            // the Lecture Splitting From/To ranges use. Never plain alphabetical, so "Group 2" comes before "Group 10".
            .OrderBy(g => g.Program?.Name).ThenBy(g => g.Level).ThenBy(g => g.ToSplitGroup(), GroupOrdering.Comparer)
            .Select(g => ToDto(g, sessionCounts.GetValueOrDefault(g.Id)))
            .ToList();
    }

    [HttpPost("api/academic-years/{yearId:int}/groups")]
    public async Task<GroupDto> Create(int yearId, SaveGroupRequest request, CancellationToken ct)
    {
        if (!await db.AcademicYears.AnyAsync(y => y.Id == yearId, ct))
        {
            throw BusinessRuleException.NotFound("Academic year");
        }

        var group = new StudentGroup { AcademicYearId = yearId, Name = "" };
        await ApplyAsync(group, request, ct);
        db.Groups.Add(group);
        await db.SaveChangesAsync(ct);
        return await GetAsync(group.Id, ct);
    }

    [HttpPut("api/groups/{id:int}")]
    public async Task<GroupDto> Update(int id, SaveGroupRequest request, CancellationToken ct)
    {
        var group = await db.Groups.FirstOrDefaultAsync(g => g.Id == id, ct) ?? throw BusinessRuleException.NotFound("Group");
        await ApplyAsync(group, request, ct);
        group.IsArchived = request.IsArchived ?? group.IsArchived;
        await db.SaveChangesAsync(ct);
        return await GetAsync(id, ct);
    }

    /// <summary>What deleting this group together with its timetable entries would remove (nothing is changed by asking).</summary>
    [HttpGet("api/groups/{id:int}/timetable-impact")]
    public async Task<GroupTimetableImpactDto> TimetableImpact(int id, CancellationToken ct)
    {
        if (!await db.Groups.AnyAsync(g => g.Id == id, ct))
        {
            throw BusinessRuleException.NotFound("Group");
        }

        var lectureSplits = await db.LectureBatchGroups.CountAsync(x => x.GroupId == id, ct);
        var rows = await db.SessionGroups.AsNoTracking().Where(sg => sg.GroupId == id)
            .Select(sg => new { sg.Session.TermId, OnlyThisGroup = sg.Session.Groups.Count == 1 })
            .ToListAsync(ct);
        var termIds = rows.Select(r => r.TermId).Distinct().ToList();
        var terms = await db.Terms.AsNoTracking().Include(t => t.AcademicYear).Where(t => termIds.Contains(t.Id)).ToDictionaryAsync(t => t.Id, ct);
        var perTerm = rows.GroupBy(r => r.TermId).OrderBy(g => g.Key)
            .Select(g => new TermImpactDto($"{terms[g.Key].Type} {terms[g.Key].AcademicYear.Label}", g.Count(r => r.OnlyThisGroup), g.Count(r => !r.OnlyThisGroup)))
            .ToList();
        return new GroupTimetableImpactDto(perTerm.Sum(t => t.SessionsDeleted), perTerm.Sum(t => t.SessionsKept), perTerm, lectureSplits);
    }

    /// <summary>
    /// A group that is not on the timetable is simply deleted. One that is, is refused unless <c>removeFromTimetable</c> is set: then,
    /// in one locked transaction, the sessions that belong only to this group are deleted (their cards go back to "To schedule"),
    /// sessions it shares with other groups just lose it, and then the group is deleted.
    /// </summary>
    [HttpDelete("api/groups/{id:int}")]
    public async Task<GroupDeleteResultDto> Delete(int id, [FromQuery] bool removeFromTimetable = false, CancellationToken ct = default)
    {
        var group = await db.Groups.FirstOrDefaultAsync(g => g.Id == id, ct) ?? throw BusinessRuleException.NotFound("Group");
        var onTimetable = await db.SessionGroups.AnyAsync(sg => sg.GroupId == id, ct);
        var inLectureSplit = await db.LectureBatchGroups.AnyAsync(x => x.GroupId == id, ct);
        if ((onTimetable || inLectureSplit) && !removeFromTimetable)
        {
            throw BusinessRuleException.Conflict(onTimetable
                ? "This group is on the timetable. Remove it from the timetable too, or archive it instead of deleting it."
                : "This group is part of a lecture split. Remove it from the split too, or archive it instead of deleting it.");
        }

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var deleted = 0;
        var kept = 0;
        if (onTimetable || inLectureSplit)
        {
            // Lock every affected term (always in the same order, so two deletes can't deadlock) before touching its sessions or plans.
            var sessionTerms = await db.SessionGroups.Where(sg => sg.GroupId == id).Select(sg => sg.Session.TermId).Distinct().ToListAsync(ct);
            var planTerms = await db.LectureBatchGroups.Where(x => x.GroupId == id).Select(x => x.Batch.Plan.Offering.TermId).Distinct().ToListAsync(ct);
            var termIds = sessionTerms.Union(planTerms).OrderBy(t => t).ToList();
            foreach (var termId in termIds)
            {
                await db.LockTermAsync(termId, ct);
            }

            // A lecture whose only group this is, and which already has sessions, cannot just lose its last group: the split has to be edited first.
            await EnsureLectureSplitsCanLoseAsync(id, ct);

            var sessions = await db.Sessions.Include(s => s.Groups).Where(s => s.Groups.Any(sg => sg.GroupId == id)).ToListAsync(ct);
            foreach (var session in sessions)
            {
                if (session.Groups.All(sg => sg.GroupId == id))
                {
                    db.Sessions.Remove(session);
                    deleted++;
                }
                else
                {
                    db.SessionGroups.RemoveRange(session.Groups.Where(sg => sg.GroupId == id));
                    kept++;
                }
            }

            await db.SaveChangesAsync(ct);
            await RemoveFromLectureSplitsAsync(id, ct);
        }

        db.Groups.Remove(group);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new GroupDeleteResultDto(deleted, kept);
    }

    /// <summary>Refuses the delete when it would leave a lecture of a split empty although that lecture already has sessions (R-LSP-09).</summary>
    private async Task EnsureLectureSplitsCanLoseAsync(int groupId, CancellationToken ct)
    {
        var rows = await db.LectureBatchGroups.AsNoTracking().Where(x => x.GroupId == groupId)
            .Select(x => new
            {
                x.BatchId, x.Batch.Position, x.Batch.Label, x.Batch.Plan.Offering.Course.Code,
                Members = x.Batch.Groups.Count, HasSessions = x.Batch.Sessions.Any(),
            })
            .ToListAsync(ct);
        var blocked = rows.FirstOrDefault(r => r.Members == 1 && r.HasSessions);
        if (blocked is not null)
        {
            var name = string.IsNullOrWhiteSpace(blocked.Label) ? $"Lecture {blocked.Position}" : blocked.Label.Trim();
            throw BusinessRuleException.Conflict($"This is the only group of {name} in the lecture split of {blocked.Code}, and that lecture already has sessions. Edit the lecture split first, then delete the group.");
        }
    }

    /// <summary>
    /// Takes a deleted group out of every lecture split that lists it. A lecture left with no groups (and no sessions) is removed and the
    /// others are renumbered; a plan left with no lectures is removed. Nothing else about a plan changes, and each changed plan's version moves on.
    /// </summary>
    private async Task RemoveFromLectureSplitsAsync(int groupId, CancellationToken ct)
    {
        var planIds = await db.LectureBatchGroups.Where(x => x.GroupId == groupId).Select(x => x.PlanId).Distinct().ToListAsync(ct);
        if (planIds.Count == 0)
        {
            return;
        }

        var now = DateTime.UtcNow;
        var plans = await db.LectureSplitPlans.Include(p => p.Batches).ThenInclude(b => b.Groups).Where(p => planIds.Contains(p.Id)).ToListAsync(ct);
        foreach (var plan in plans)
        {
            foreach (var batch in plan.Batches.ToList())
            {
                var member = batch.Groups.FirstOrDefault(x => x.GroupId == groupId);
                if (member is null)
                {
                    continue;
                }

                batch.Groups.Remove(member);
                db.LectureBatchGroups.Remove(member);
                if (batch.Groups.Count == 0)
                {
                    plan.Batches.Remove(batch);
                    db.LectureBatches.Remove(batch);
                }
            }

            plan.Version++;
            plan.UpdatedAtUtc = now;
        }

        await db.SaveChangesAsync(ct);

        foreach (var plan in plans)
        {
            if (plan.Batches.Count == 0)
            {
                db.LectureSplitPlans.Remove(plan);
                continue;
            }

            // Renumber without ever holding two batches at one position (the database keeps positions unique per plan).
            var ordered = plan.Batches.OrderBy(b => b.Position).ToList();
            foreach (var batch in ordered)
            {
                batch.Position = 1000 + batch.Id;
            }

            await db.SaveChangesAsync(ct);
            for (var i = 0; i < ordered.Count; i++)
            {
                ordered[i].Position = i + 1;
            }
        }

        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// A Level is either Direct-Groups mode or Department mode, never both (mutual exclusivity checked against
    /// existing Sections/Groups below, since Postgres can't express a cross-table rule declaratively). A Group is
    /// either fully Unassigned (no Program, no Level, no Section) or fully placed: placed via a Section means
    /// Program/Level are derived from it; placed directly means Program/Level come from the request. A
    /// Specialization only ever exists inside a Section/Department (ck_groups_specialization_needs_section).
    /// </summary>
    private async Task ApplyAsync(StudentGroup group, SaveGroupRequest request, CancellationToken ct)
    {
        var name = Text.Required(request.Name, "Group name");

        if (request.StudentCount is <= 0)
        {
            throw new BusinessRuleException("Student count must be greater than zero (or left empty).");
        }

        int? programId = null;
        int? groupLevel = null;
        StudentGroupSection? placedSection = null;

        if (request.SectionId is { } sectionId)
        {
            var section = await db.Sections.FirstOrDefaultAsync(s => s.Id == sectionId, ct)
                ?? throw BusinessRuleException.NotFound("Section");
            placedSection = section;

            if (section.AcademicYearId != group.AcademicYearId)
            {
                throw new BusinessRuleException("The selected section belongs to a different academic year.");
            }

            programId = section.ProgramId;
            groupLevel = section.Level;
        }
        else if (request.ProgramId is { } directProgramId)
        {
            if (request.Level is not { } directLevel || !SchedulingRules.IsValidLevel(directLevel))
            {
                throw new BusinessRuleException("Level must be Newcomers (0), 1, 2, 3 or 4.");
            }

            if (request.SpecializationId is not null)
            {
                throw new BusinessRuleException("A specialization requires a Department (direct Groups under a Level cannot have one).");
            }

            var directProgram = await db.Programs.FirstOrDefaultAsync(p => p.Id == directProgramId, ct)
                ?? throw BusinessRuleException.NotFound("Program");
            if (!directProgram.IsActive && directProgramId != group.ProgramId)
            {
                throw new BusinessRuleException($"{directProgram.Name} is inactive and cannot be used for groups.");
            }

            var hasDepartments = await db.Sections.AnyAsync(s =>
                s.AcademicYearId == group.AcademicYearId && s.ProgramId == directProgramId && s.Level == directLevel, ct);
            if (hasDepartments)
            {
                throw BusinessRuleException.Conflict($"{SchedulingRules.FormatLevel(directLevel)} is organized into Departments. Groups must be added inside a Department.");
            }

            programId = directProgramId;
            groupLevel = directLevel;
        }
        else if (request.SpecializationId is not null)
        {
            throw new BusinessRuleException("A specialization requires a Department (every placed Group belongs to one).");
        }

        if (request.SpecializationId is { } specId)
        {
            var specialization = await db.Specializations.FirstOrDefaultAsync(s => s.Id == specId, ct)
                ?? throw BusinessRuleException.NotFound("Specialization");
            if (specialization.ProgramId != programId)
            {
                throw new BusinessRuleException($"{specialization.Name} does not belong to the selected section's program.");
            }

            // A specialization belongs to one Department (and its copies at higher Levels), so a group can only use
            // one of its own Department's specializations.
            var owner = await db.Sections.FirstAsync(s => s.Id == specialization.SectionId, ct);
            if (placedSection is null || !SpecializationScope.SameDepartment(owner, placedSection))
            {
                throw new BusinessRuleException($"{specialization.Name} belongs to Department \"{owner.Name}\" and can only be used by groups in that department.");
            }

            if (groupLevel is { } placedLevel && !SchedulingRules.IsSpecializationAvailableAt(specialization.MinimumLevel, placedLevel))
            {
                throw new BusinessRuleException($"{specialization.Name} starts at Level {specialization.MinimumLevel} and cannot be used at {SchedulingRules.FormatLevel(placedLevel)}.");
            }

            if (!specialization.IsActive && specId != group.SpecializationId)
            {
                throw new BusinessRuleException($"{specialization.Name} is inactive and cannot be used for groups.");
            }
        }

        var duplicate = await db.Groups.AnyAsync(g =>
            g.Id != group.Id &&
            g.AcademicYearId == group.AcademicYearId &&
            g.ProgramId == programId &&
            g.SpecializationId == request.SpecializationId &&
            g.Level == groupLevel &&
            g.SectionId == request.SectionId &&
            g.Name.ToLower() == name.ToLower(), ct);
        if (duplicate)
        {
            throw BusinessRuleException.Conflict($"\"{name}\" already exists in the same place for this academic year.");
        }

        if (groupLevel == SchedulingRules.NewcomersLevel)
        {
            await EnsureSpringTermAsync(group.AcademicYearId, request.TermId, ct);
        }
        else if (request.TermId is { } termId)
        {
            await EnsureTermInYearAsync(group.AcademicYearId, termId, ct);
        }

        group.Name = name;
        group.ProgramId = programId;
        group.SpecializationId = request.SpecializationId;
        group.Level = groupLevel;
        group.SectionId = request.SectionId;
        group.StudentCount = request.StudentCount;
    }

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

    private IQueryable<StudentGroup> Query() =>
        db.Groups.AsNoTracking().Include(g => g.Program).Include(g => g.Specialization).Include(g => g.Section);

    private async Task<GroupDto> GetAsync(int id, CancellationToken ct)
    {
        var group = await Query().FirstAsync(g => g.Id == id, ct);
        return ToDto(group, await db.SessionGroups.CountAsync(sg => sg.GroupId == id, ct));
    }

    private static GroupDto ToDto(StudentGroup g, int sessionCount) => new(
        g.Id, g.AcademicYearId, g.Name, g.ProgramId, g.Program?.Name, g.SpecializationId, g.Specialization?.Name,
        g.Level, g.SectionId, g.Section?.Name, g.StudentCount, g.IsArchived, GroupLabels.Describe(g), sessionCount);
}

public sealed record GroupDto(
    int Id,
    int AcademicYearId,
    string Name,
    int? ProgramId,
    string? ProgramName,
    int? SpecializationId,
    string? SpecializationName,
    int? Level,
    int? SectionId,
    string? SectionName,
    int? StudentCount,
    bool IsArchived,
    string DisplayName,
    int SessionCount);

/// <summary>
/// ProgramId/Level are only used for a direct Group (no SectionId) — when SectionId is given they're ignored and
/// derived from it instead, so the two can never drift out of sync (see ApplyAsync).
/// </summary>
public sealed record SaveGroupRequest(string Name, int? SectionId, int? ProgramId, int? Level, int? SpecializationId, int? StudentCount, bool? IsArchived, int? TermId = null);

public sealed record TermImpactDto(string TermLabel, int SessionsDeleted, int SessionsKept);

/// <summary><c>SessionsDeleted</c>: sessions only this group is in. <c>SessionsKept</c>: shared sessions that would just lose the group.</summary>
/// <summary><c>LectureSplits</c>: how many lecture splits (Lecture Splitting) list this group; deleting it takes it out of each of them.</summary>
public sealed record GroupTimetableImpactDto(int SessionsDeleted, int SessionsKept, IReadOnlyList<TermImpactDto> Terms, int LectureSplits = 0);

public sealed record GroupDeleteResultDto(int SessionsDeleted, int SessionsKept);
