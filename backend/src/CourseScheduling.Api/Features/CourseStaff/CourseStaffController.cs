using CourseScheduling.Api.Common;
using CourseScheduling.Api.Features.Groups;
using CourseScheduling.Api.Features.Scheduling;
using CourseScheduling.Domain;
using CourseScheduling.Domain.Entities;
using CourseScheduling.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CourseScheduling.Api.Features.CourseStaff;

/// <summary>
/// Yearly teaching staff of a catalogue Course (R-STF-18): a Doctor (or several, one primary) and TAs per component, kept per
/// academic year so one year never overwrites another. They are defaults: a new offering starts with them, and an explicit step adds
/// what existing offerings are missing. Nothing here removes or changes staff already on an offering.
///
/// A year's staff is what is saved, or, for a course with nothing saved yet, what its existing offerings and sessions amount to
/// (<see cref="RecognizedStaffService"/>). Anything those records do not settle is shown for review, never guessed.
/// </summary>
[ApiController]
public sealed class CourseStaffController(SchedulingDbContext db, SchedulingService scheduling) : ControllerBase
{
    // ── Reading ──────────────────────────────────────────────────────────

    /// <summary>
    /// Every course's staff for one academic year, read fresh from the database: the saved yearly staff, or what the year's offerings
    /// amount to for a course with none saved. Courses with neither are not listed.
    /// </summary>
    [HttpGet("api/academic-years/{yearId:int}/course-staff")]
    public async Task<IReadOnlyList<CourseYearStaffDto>> ListForYear(int yearId, CancellationToken ct)
    {
        if (!await db.AcademicYears.AnyAsync(y => y.Id == yearId, ct))
        {
            throw BusinessRuleException.NotFound("Academic year");
        }

        var effective = await EffectiveStaff.LoadAsync(db, yearId, ct);
        return effective.Values.Where(e => e.Entries.Count > 0 || e.Unresolved.Count > 0)
            .OrderBy(e => e.Course.Code)
            .Select(ToDto)
            .ToList();
    }

    // ── Saving one course's assignment for one year ───────────────────────

    /// <summary>Replaces the course's staff for that year with exactly the list given (an empty list clears it).</summary>
    [HttpPut("api/courses/{courseId:int}/year-staff/{yearId:int}")]
    public async Task<IReadOnlyList<YearStaffDto>> Save(int courseId, int yearId, SaveYearStaffRequest request, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var (_, rows) = await SaveYearAsync(courseId, yearId, request, ct);
        await tx.CommitAsync(ct);
        return Order(rows).Select(ToDto).ToList();
    }

    /// <summary>
    /// Saves the course's staff for the year and, in the same transaction, adds whoever is missing to the course's offering in the term
    /// the person is working in. Only that term's offering is touched: other terms are not changed, and nobody already on the
    /// offering is changed or removed. One request, one transaction: either both the yearly staff and the offering are written, or neither.
    /// </summary>
    [HttpPut("api/courses/{courseId:int}/year-staff/{yearId:int}/save-to-term/{termId:int}")]
    public async Task<SaveToTermResultDto> SaveToTerm(int courseId, int yearId, int termId, SaveYearStaffRequest request, CancellationToken ct)
    {
        var term = await db.Terms.AsNoTracking().Include(t => t.AcademicYear).FirstOrDefaultAsync(t => t.Id == termId, ct) ?? throw BusinessRuleException.NotFound("Term");
        if (term.AcademicYearId != yearId)
        {
            throw new BusinessRuleException("That term does not belong to the academic year being saved.");
        }

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var (course, rows) = await SaveYearAsync(courseId, yearId, request, ct);

        // The rows just saved, in this transaction, are the year's staff: they are not read from the database again.
        await db.LockTermAsync(termId, ct);
        var yearStaff = rows;
        var offerings = await db.Offerings.Include(o => o.Staff).ThenInclude(s => s.StaffMember).Include(o => o.Staff).ThenInclude(s => s.Groups)
            .Where(o => o.CourseId == courseId && o.TermId == termId).ToListAsync(ct);
        var reports = new List<OfferingSyncDto>();
        foreach (var offering in offerings)
        {
            var plan = YearStaffSync.Plan(offering, course, yearStaff);
            foreach (var added in plan.ToAdd)
            {
                offering.Staff.Add(added);
            }

            YearStaffSync.ApplyYearLinks(offering, yearStaff);   // R-STF-19

            reports.Add(new OfferingSyncDto(
                offering.Id, termId, TermLabel(term),
                plan.ToAdd.Select(a => a.StaffMember.FullName).ToList(), plan.AlreadyThere, plan.Differs, plan.Skipped,
                plan.ToAdd.Count == 0 && plan.Differs.Count == 0 && plan.Skipped.Count == 0, Applied: plan.ToAdd.Count > 0));
        }

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        // R-STF-19: sessions of the offering that were still TBA get the people responsible for their Groups (each one fully re-checked).
        for (var i = 0; i < reports.Count; i++)
        {
            var fill = await scheduling.FillStaffFromGroupLinksAsync(reports[i].OfferingId, ct);
            reports[i] = reports[i] with { SessionsFilled = fill.Filled, SessionsLeftTba = fill.Skipped };
        }

        return new SaveToTermResultDto(Order(rows).Select(ToDto).ToList(), TermLabel(term), reports);
    }

    private static string TermLabel(Term t) => $"{t.Type} {t.AcademicYear.Label}";

    /// <summary>Validates and writes one course's yearly staff, and returns the course and the saved rows (each with its person loaded). The caller owns the transaction.</summary>
    private async Task<(Course Course, List<CourseYearStaff> Rows)> SaveYearAsync(int courseId, int yearId, SaveYearStaffRequest request, CancellationToken ct)
    {
        var course = await db.Courses.FirstOrDefaultAsync(c => c.Id == courseId, ct) ?? throw BusinessRuleException.NotFound("Course");
        if (!await db.AcademicYears.AnyAsync(y => y.Id == yearId, ct))
        {
            throw BusinessRuleException.NotFound("Academic year");
        }

        var wanted = request.Staff ?? [];
        if (wanted.GroupBy(w => w.StaffId).Any(g => g.Count() > 1))
        {
            throw new BusinessRuleException("A person can be listed only once for a course. Give them every component they teach in one entry.");
        }

        // Loaded once and handed on to ReconcileAsync, which writes to these same rows: each database round trip counts when the database is remote.
        var current = await db.CourseYearStaff.Include(x => x.StaffMember).Include(x => x.Groups).Where(x => x.CourseId == courseId && x.AcademicYearId == yearId).ToListAsync(ct);
        var wantedIds = wanted.Select(w => w.StaffId).ToList();
        var members = await db.Staff.Where(s => wantedIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, ct);

        var built = new List<AssignedPerson>();
        foreach (var w in wanted)
        {
            if (!members.TryGetValue(w.StaffId, out var member))
            {
                throw BusinessRuleException.NotFound("Staff member");
            }

            var already = current.FirstOrDefault(c => c.StaffMemberId == member.Id);
            if (!member.IsActive && already is null)
            {
                throw new BusinessRuleException($"{member.FullName} is inactive and cannot be assigned (R-STF-14).");
            }

            // An entry that was already there keeps the role it had; a new one takes the person's current role (R-STF-06).
            var role = already?.RoleAtAssignment ?? member.CurrentRole;
            if (!StaffComponents.TryNormalize(role, w.Components, course.Components, out var components, out var error))
            {
                throw new BusinessRuleException($"{member.FullName}: {error}");
            }

            if (w.IsPrimaryDoctor == true && role != StaffRole.Doctor)
            {
                throw new BusinessRuleException($"{member.FullName}: only a Doctor can be the Primary Doctor.");
            }

            built.Add(new AssignedPerson(member.Id, role, member.CurrentRole, role == StaffRole.Doctor && w.IsPrimaryDoctor == true, components, member.IsActive));
        }

        // R-STF-09: a Primary Doctor is optional. Several Doctors with none chosen is a valid state and is saved as it is (nobody is
        // picked for the person); two chosen is a mistake.
        if (built.Count(b => b.Role == StaffRole.Doctor && b.IsPrimary) > 1)
        {
            throw new BusinessRuleException("Only one Doctor can be the Primary Doctor.");
        }

        // R-STF-19: the Groups each person is responsible for. Nothing sent for a person means their links stay as they were.
        var links = await ValidateGroupLinksAsync(yearId, wanted, built, current, members, ct);

        var rows = await ReconcileAsync(courseId, yearId, built, ct, current, members);
        foreach (var row in rows.Where(r => links.ContainsKey(r.StaffMemberId)))
        {
            var ids = links[row.StaffMemberId];
            row.Groups.RemoveAll(g => !ids.Contains(g.GroupId));
            foreach (var id in ids.Where(id => row.Groups.All(g => g.GroupId != id)))
            {
                row.Groups.Add(new CourseYearStaffGroup { GroupId = id });
            }
        }

        await db.SaveChangesAsync(ct);
        return (course, rows);
    }

    /// <summary>
    /// The Groups each listed person will be responsible for (R-STF-19): what was sent, or what they already had when nothing was sent.
    /// Refuses a Group of another academic year or an archived one, and two TAs of the same component on one
    /// Group. The result only holds the people whose links were sent (the others are left exactly as they are).
    /// </summary>
    private async Task<Dictionary<int, List<int>>> ValidateGroupLinksAsync(
        int yearId, IReadOnlyList<YearStaffInput> wanted, IReadOnlyList<AssignedPerson> built, List<CourseYearStaff> current,
        Dictionary<int, StaffMember> members, CancellationToken ct)
    {
        var sent = wanted.Where(w => w.GroupIds is not null).ToDictionary(w => w.StaffId, w => w.GroupIds!.Distinct().ToList());
        var sentIds = sent.Values.SelectMany(x => x).Distinct().ToList();
        var groups = await db.Groups.AsNoTracking().Include(g => g.Program).Include(g => g.Section).Where(g => sentIds.Contains(g.Id)).ToDictionaryAsync(g => g.Id, ct);
        foreach (var id in sentIds)
        {
            if (!groups.TryGetValue(id, out var g))
            {
                throw BusinessRuleException.NotFound("Group");
            }

            if (g.AcademicYearId != yearId)
            {
                throw new BusinessRuleException($"{GroupLabels.Describe(g)} belongs to another academic year, so it cannot be linked here.");
            }

            if (g.IsArchived && !current.Any(c => c.Groups.Any(x => x.GroupId == id)))
            {
                throw new BusinessRuleException($"{GroupLabels.Describe(g)} is archived and cannot be newly linked.");
            }
        }

        var all = built.Select(b => new StaffGroupLink(
            b.StaffId, members[b.StaffId].FullName, b.Role, b.Components, b.IsActive,
            sent.TryGetValue(b.StaffId, out var ids) ? ids : current.FirstOrDefault(c => c.StaffMemberId == b.StaffId)?.Groups.Select(x => x.GroupId).ToList() ?? [])).ToList();
        var error = StaffGroupRules.Validate(all, id => groups.TryGetValue(id, out var g) ? GroupLabels.Describe(g) : "That group");
        if (error is not null)
        {
            throw new BusinessRuleException(error);
        }

        return sent;
    }

    /// <summary>
    /// Makes the course's saved yearly staff for that year exactly <paramref name="wanted"/>, in place: rows that stay keep their
    /// identity. The one-primary unique index needs the old primary released before a new one is set, so a row is released only when
    /// it stops being the primary; a primary who stays primary is not written twice. <paramref name="loaded"/> and
    /// <paramref name="loadedMembers"/> are what the caller already read (tracked), so they are not read again. The caller owns the transaction.
    /// </summary>
    private async Task<List<CourseYearStaff>> ReconcileAsync(
        int courseId, int yearId, IReadOnlyList<AssignedPerson> wanted, CancellationToken ct,
        List<CourseYearStaff>? loaded = null, Dictionary<int, StaffMember>? loadedMembers = null)
    {
        var current = loaded ?? await db.CourseYearStaff.Include(x => x.StaffMember).Where(x => x.CourseId == courseId && x.AcademicYearId == yearId).ToListAsync(ct);
        var ids = wanted.Select(w => w.StaffId).ToList();
        var members = loadedMembers ?? await db.Staff.Where(s => ids.Contains(s.Id)).ToDictionaryAsync(s => s.Id, ct);

        foreach (var row in current.Where(c => wanted.All(w => w.StaffId != c.StaffMemberId)))
        {
            db.CourseYearStaff.Remove(row);
        }

        foreach (var row in current.Where(c => c.IsPrimaryDoctor && !wanted.Any(w => w.StaffId == c.StaffMemberId && w.IsPrimary)))
        {
            row.IsPrimaryDoctor = false;
        }

        await db.SaveChangesAsync(ct);   // does nothing, and costs no round trip, when nothing was released or removed

        foreach (var w in wanted)
        {
            var row = current.FirstOrDefault(c => c.StaffMemberId == w.StaffId);
            if (row is null)
            {
                row = new CourseYearStaff { CourseId = courseId, AcademicYearId = yearId, StaffMemberId = w.StaffId, StaffMember = members[w.StaffId] };
                db.CourseYearStaff.Add(row);
                current.Add(row);
            }

            row.RoleAtAssignment = w.Role;
            row.Components = w.Components;
            row.IsPrimaryDoctor = w.IsPrimary;
        }

        await db.SaveChangesAsync(ct);
        return current.Where(c => wanted.Any(w => w.StaffId == c.StaffMemberId)).ToList();
    }

    // ── Saving what the records already say ───────────────────────────────

    /// <summary>
    /// Saves, as the year's yearly staff, what the year's offerings and sessions say for courses where that is fully settled and
    /// nothing is saved yet. A course that needs review is left alone and listed; so is every course that already has saved staff.
    /// Offerings are not touched. <c>CourseIds</c> narrows the courses considered (none = all).
    /// </summary>
    [HttpPost("api/academic-years/{yearId:int}/course-staff/save-recognized")]
    public async Task<SaveRecognizedResultDto> SaveRecognized(int yearId, SaveRecognizedRequest request, CancellationToken ct)
    {
        if (!await db.AcademicYears.AnyAsync(y => y.Id == yearId, ct))
        {
            throw BusinessRuleException.NotFound("Academic year");
        }

        var only = request.CourseIds?.ToHashSet();
        var effective = await EffectiveStaff.LoadAsync(db, yearId, ct);
        var saved = new List<SavedRecognizedDto>();
        var left = new List<LeftOutDto>();
        foreach (var e in effective.Values.Where(e => e.Entries.Count > 0 || e.Unresolved.Count > 0).OrderBy(e => e.Course.Code))
        {
            if (only is not null && !only.Contains(e.Course.Id))
            {
                continue;
            }

            if (e.Kind == "saved")
            {
                left.Add(new LeftOutDto(e.Course.Id, e.Course.Code, "Already saved: not changed."));
                continue;
            }

            if (e.NeedsReview)
            {
                left.Add(new LeftOutDto(e.Course.Id, e.Course.Code, $"Needs review: {e.ReviewReason}"));
                continue;
            }

            // Inactive people cannot be newly assigned (R-STF-14): they are left out and reported. If that would be the primary, the
            // choice of a new one is not made for the person.
            var inactive = e.Entries.Where(x => !x.IsActive).ToList();
            if (inactive.Any(x => x.IsPrimary) && e.Entries.Count(x => x.Role == StaffRole.Doctor) > 1)
            {
                left.Add(new LeftOutDto(e.Course.Id, e.Course.Code, "Needs review: the primary Doctor is inactive and cannot be assigned, and another Doctor would have to take over."));
                continue;
            }

            var people = e.Entries.Where(x => x.IsActive).Select(x => new AssignedPerson(x.StaffId, x.Role, x.CurrentRole, x.IsPrimary, x.Components, x.IsActive)).ToList();
            if (people.Count == 0)
            {
                left.Add(new LeftOutDto(e.Course.Id, e.Course.Code, "Everyone found is inactive."));
                continue;
            }

            await using var tx = await db.Database.BeginTransactionAsync(ct);
            await ReconcileAsync(e.Course.Id, yearId, people, ct);
            await tx.CommitAsync(ct);
            saved.Add(new SavedRecognizedDto(e.Course.Id, e.Course.Code, people.Count, inactive.Select(x => x.FullName).ToList()));
        }

        return new SaveRecognizedResultDto(saved, left);
    }

    // ── Bringing a year's staff into the offerings that already exist ──────

    /// <summary>What the course's yearly staff would add to each of its offerings in that year. Changes nothing.</summary>
    [HttpGet("api/courses/{courseId:int}/year-staff/{yearId:int}/offerings")]
    public async Task<IReadOnlyList<OfferingSyncDto>> PreviewOfferings(int courseId, int yearId, CancellationToken ct) =>
        (await SyncAsync(courseId, yearId, apply: false, ct)).Select(r => r.Report).ToList();

    /// <summary>Adds the staff those offerings are missing. Nobody is removed or changed; people already there are left as they are.</summary>
    [HttpPost("api/courses/{courseId:int}/year-staff/{yearId:int}/apply")]
    public async Task<IReadOnlyList<OfferingSyncDto>> ApplyToOfferings(int courseId, int yearId, CancellationToken ct) =>
        (await SyncAsync(courseId, yearId, apply: true, ct)).Select(r => r.Report).ToList();

    private async Task<List<(OfferingSyncPlan Plan, OfferingSyncDto Report)>> SyncAsync(int courseId, int yearId, bool apply, CancellationToken ct)
    {
        var course = await db.Courses.AsNoTracking().FirstOrDefaultAsync(c => c.Id == courseId, ct) ?? throw BusinessRuleException.NotFound("Course");
        var year = await YearStaffSync.LoadAsync(db, courseId, yearId, ct);
        var offerings = await db.Offerings.Include(o => o.Staff).ThenInclude(s => s.StaffMember).Include(o => o.Staff).ThenInclude(s => s.Groups).Include(o => o.Term).ThenInclude(t => t.AcademicYear)
            .Where(o => o.CourseId == courseId && o.Term.AcademicYearId == yearId).OrderBy(o => o.Term.Type).ToListAsync(ct);

        var result = new List<(OfferingSyncPlan, OfferingSyncDto)>();
        foreach (var offering in offerings)
        {
            await using var tx = apply ? await db.Database.BeginTransactionAsync(ct) : null;
            if (apply)
            {
                await db.LockTermAsync(offering.TermId, ct);
            }

            var plan = YearStaffSync.Plan(offering, course, year);
            if (apply)
            {
                foreach (var a in plan.ToAdd)
                {
                    offering.Staff.Add(a);
                }

                YearStaffSync.ApplyYearLinks(offering, year);   // R-STF-19
                await db.SaveChangesAsync(ct);   // does nothing when there was nothing to add
            }

            if (tx is not null)
            {
                await tx.CommitAsync(ct);
            }

            var fill = apply ? await scheduling.FillStaffFromGroupLinksAsync(offering.Id, ct) : new StaffFillResult(0, []);
            var label = $"{offering.Term.Type} {offering.Term.AcademicYear.Label}";
            result.Add((plan, new OfferingSyncDto(
                offering.Id, offering.TermId, label,
                plan.ToAdd.Select(a => a.StaffMember.FullName).ToList(), plan.AlreadyThere, plan.Differs, plan.Skipped,
                plan.ToAdd.Count == 0 && plan.Differs.Count == 0 && plan.Skipped.Count == 0, apply, fill.Filled, fill.Skipped)));
        }

        return result;
    }

    // ── Copying a year's assignments to another year ───────────────────────

    /// <summary>
    /// What copying one year's staff to another would do, course by course and under each mode, comparing both years' actual staff
    /// (saved, or recognised from their offerings): new (the target has none), same, update (it has staff that differs: who is
    /// missing, who differs, who is extra), review (the source's records need a person's decision) or skipped. Changes nothing.
    /// </summary>
    [HttpGet("api/course-staff/copy-preview")]
    public async Task<CopyPreviewDto> CopyPreview([FromQuery] int sourceYearId, [FromQuery] int targetYearId, CancellationToken ct) =>
        (await BuildCopyAsync(sourceYearId, targetYearId, ct)).Preview;

    /// <summary>
    /// Applies the copy to the courses in <c>CourseIds</c> (none = every course the mode applies to). <c>skip</c>: only courses the
    /// target has no staff for. <c>fill</c>: also adds the people the target is missing, keeping everyone already there exactly as they
    /// are. <c>overwrite</c>: also replaces the target's staff with the source's, but only for differing courses named in
    /// <c>CourseIds</c> (a replacement is never implied), and that has to be acknowledged. Offerings are not touched: this only sets
    /// the yearly defaults.
    /// </summary>
    [HttpPost("api/course-staff/copy")]
    public async Task<CopyResultDto> Copy(CopyRequest request, CancellationToken ct)
    {
        var mode = (request.Mode ?? "skip").ToLowerInvariant();
        if (mode is not ("skip" or "fill" or "overwrite"))
        {
            throw new BusinessRuleException("Choose how to copy: skip matching courses, fill only what is missing, or overwrite existing staff.");
        }

        var (preview, plans) = await BuildCopyAsync(request.SourceYearId, request.TargetYearId, ct);
        var only = request.CourseIds?.ToHashSet();
        bool Chosen(int courseId) => only is null || only.Contains(courseId);
        var willReplace = mode == "overwrite" ? preview.Rows.Where(r => r.Status == "update" && only is not null && only.Contains(r.CourseId) && r.AfterOverwrite is not null).ToList() : [];
        if (willReplace.Count > 0 && request.AcknowledgeReplace != true)
        {
            throw BusinessRuleException.Conflict(
                $"This copy would replace the existing {preview.TargetYearLabel} staff of {willReplace.Count} course(s): " +
                $"{string.Join(", ", willReplace.Take(8).Select(r => r.CourseCode))}{(willReplace.Count > 8 ? ", …" : "")}. " +
                "Confirm that you understand to go ahead. Offerings that already exist are not changed either way.",
                willReplace.Select(r => r.CourseCode).ToList());
        }

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        int added = 0, filled = 0, peopleAdded = 0, replaced = 0, keptExisting = 0, blocked = 0;
        foreach (var row in preview.Rows)
        {
            var plan = plans[row.CourseId];
            IReadOnlyList<AssignedPerson>? write = null;
            switch (plan.Status)
            {
                case CopyStatus.New when Chosen(row.CourseId):
                    write = plan.AfterOverwrite;
                    added++;
                    break;
                case CopyStatus.Update when mode == "fill" && Chosen(row.CourseId):
                    write = plan.AfterFill;
                    if (write is not null)
                    {
                        filled++;
                        peopleAdded += plan.Missing.Count;
                    }
                    else
                    {
                        keptExisting++;
                        blocked += plan.FillBlocked is null ? 0 : 1;
                    }

                    break;
                case CopyStatus.Update when mode == "overwrite" && only is not null && only.Contains(row.CourseId) && plan.AfterOverwrite is not null:
                    write = plan.AfterOverwrite;
                    replaced++;
                    break;
                case CopyStatus.Update:
                    keptExisting++;
                    break;
            }

            if (write is not null)
            {
                await ReconcileAsync(row.CourseId, request.TargetYearId, write, ct);
            }
        }

        await tx.CommitAsync(ct);
        return new CopyResultDto(mode, added, filled, peopleAdded, replaced,
            plans.Values.Count(p => p.Status == CopyStatus.Same), plans.Values.Count(p => p.Status == CopyStatus.Skipped),
            plans.Values.Count(p => p.Status == CopyStatus.Review), keptExisting, blocked);
    }

    private async Task<(CopyPreviewDto Preview, Dictionary<int, CopyPlan> Plans)> BuildCopyAsync(int sourceYearId, int targetYearId, CancellationToken ct)
    {
        if (sourceYearId == targetYearId)
        {
            throw new BusinessRuleException("Choose two different academic years: copying a year onto itself changes nothing.");
        }

        var years = await db.AcademicYears.AsNoTracking().Where(y => y.Id == sourceYearId || y.Id == targetYearId).ToListAsync(ct);
        var sourceYear = years.FirstOrDefault(y => y.Id == sourceYearId) ?? throw BusinessRuleException.NotFound("Source academic year");
        var targetYear = years.FirstOrDefault(y => y.Id == targetYearId) ?? throw BusinessRuleException.NotFound("Target academic year");

        // Both years are read fresh and in the same way, so what is compared is what is really stored.
        var source = await EffectiveStaff.LoadAsync(db, sourceYearId, ct);
        var target = await EffectiveStaff.LoadAsync(db, targetYearId, ct);

        var rows = new List<CopyRowDto>();
        var plans = new Dictionary<int, CopyPlan>();
        foreach (var s in source.Values.Where(x => x.Entries.Count > 0 || x.Unresolved.Count > 0).OrderBy(x => x.Course.Code))
        {
            var course = s.Course;
            var t = target.GetValueOrDefault(course.Id);
            var targetSide = t?.ToCopySide() ?? new CopySide([]);
            var plan = StaffCopyRules.Plan(s.ToCopySide(), targetSide, course.Components);
            plans[course.Id] = plan;

            // A person's name for the screen, from either year.
            var names = s.Entries.Select(e => (e.StaffId, e.FullName, Email: e.Email))
                .Concat(s.Unresolved.Select(u => (u.StaffId, u.FullName, Email: (string?)null)))
                .Concat(t?.Entries.Select(e => (e.StaffId, e.FullName, Email: e.Email)) ?? [])
                .Concat(t?.Unresolved.Select(u => (u.StaffId, u.FullName, Email: (string?)null)) ?? [])
                .GroupBy(n => n.StaffId).ToDictionary(g => g.Key, g => g.First());
            YearStaffDto Person(AssignedPerson p) => ToDto(p, names[p.StaffId].FullName, names[p.StaffId].Email);
            List<YearStaffDto> People(IEnumerable<AssignedPerson> ps) => ps.OrderByDescending(p => p.IsPrimary).ThenBy(p => p.Role).ThenBy(p => names[p.StaffId].FullName).Select(Person).ToList();

            rows.Add(new CopyRowDto(
                course.Id, course.Code, course.Name, plan.Status.ToString().ToLowerInvariant(), s.Kind, t?.Kind ?? "none", plan.ReviewReason,
                People(s.ToCopySide().People),
                People(targetSide.People),
                t?.Unresolved.Select(ToDto).ToList() ?? [],
                People(plan.Missing),
                plan.Differs.Select(d => new CopyDifferenceDto(Person(d.Source), Person(d.Target))).ToList(),
                People(plan.Extra),
                plan.AfterFill is null ? null : People(plan.AfterFill),
                plan.FillBlocked,
                plan.AfterOverwrite is null ? null : People(plan.AfterOverwrite),
                plan.Skipped.Select(k => new SyncSkipDto(names[k.StaffId].FullName, k.Reason)).ToList()));
        }

        return (new CopyPreviewDto(sourceYear.Id, sourceYear.Label, targetYear.Id, targetYear.Label, rows), plans);
    }

    // ── Shapes ────────────────────────────────────────────────────────────

    private static IEnumerable<CourseYearStaff> Order(IEnumerable<CourseYearStaff> rows) =>
        rows.OrderByDescending(r => r.IsPrimaryDoctor).ThenBy(r => r.RoleAtAssignment).ThenBy(r => r.StaffMember.FullName);

    private static YearStaffDto ToDto(CourseYearStaff r) => new(
        r.Id, r.StaffMemberId, r.StaffMember.FullName, r.StaffMember.Email, r.RoleAtAssignment, r.IsPrimaryDoctor, CourseComponents.ToTypes(r.Components), r.StaffMember.IsActive,
        r.Groups.Select(g => g.GroupId).Order().ToList());

    private static YearStaffDto ToDto(AssignedPerson p, string fullName, string? email) => new(
        0, p.StaffId, fullName, email, p.Role, p.IsPrimary, CourseComponents.ToTypes(p.Components), p.IsActive, []);

    private static YearStaffDto ToDto(EffectiveAssignment.Entry e) => new(
        0, e.StaffId, e.FullName, e.Email, e.Role, e.IsPrimary, CourseComponents.ToTypes(e.Components), e.IsActive, e.GroupIds ?? []);

    private static PendingStaffDto ToDto(EffectiveAssignment.Pending p) => new(
        p.StaffId, p.FullName, p.Role, p.IsActive, p.Reason, p.Suggested is { } s ? CourseComponents.ToTypes(s) : null);

    private static CourseYearStaffDto ToDto(EffectiveAssignment e)
    {
        var status = e.Kind == "saved" ? "saved" : e.NeedsReview ? "review" : "ready";
        var people = e.Entries.Select(ToDto).ToList();
        var candidates = e.PrimaryCandidates?
            .Select(id => e.Entries.First(x => x.StaffId == id))
            .Select(x => new PrimaryCandidateDto(x.StaffId, x.FullName)).ToList();
        return new CourseYearStaffDto(
            e.Course.Id, e.Course.Code, e.Course.Name, e.Kind, status, people, e.Unresolved.Select(ToDto).ToList(),
            candidates, e.PrimaryReason, e.Terms);
    }
}

public sealed record YearStaffDto(int Id, int StaffId, string FullName, string? Email, StaffRole Role, bool IsPrimaryDoctor, IReadOnlyList<SessionType> Components, bool IsActive, IReadOnlyList<int>? GroupIds = null);

/// <summary>A person the existing records identify but whose role on the course they do not settle. <c>Suggested</c> is a hint only.</summary>
public sealed record PendingStaffDto(int StaffId, string FullName, StaffRole Role, bool IsActive, string Reason, IReadOnlyList<SessionType>? Suggested);

public sealed record PrimaryCandidateDto(int StaffId, string FullName);

/// <summary>
/// One course's staff for the year. <c>Source</c> is <c>saved</c> (stored yearly staff) or <c>recognized</c> (worked out from the
/// year's offerings and sessions, not yet saved). <c>Status</c>: <c>saved</c>, <c>ready</c> (recognised and fully settled) or
/// <c>review</c> (something is left for a person: <c>Pending</c> people and/or an unchosen primary).
/// </summary>
public sealed record CourseYearStaffDto(
    int CourseId, string CourseCode, string CourseName, string Source, string Status,
    IReadOnlyList<YearStaffDto> Staff, IReadOnlyList<PendingStaffDto> Pending,
    IReadOnlyList<PrimaryCandidateDto>? PrimaryCandidates, string? PrimaryReason, IReadOnlyList<string> Terms);

/// <summary><c>Components</c> for a TA: Tutorial and/or Lab (blank = every one the course has). A Doctor is always Lecture.</summary>
/// <c>GroupIds</c> (R-STF-19): the Groups this person is responsible for; leave it out to keep what they have, send an empty list to clear.
public sealed record YearStaffInput(int StaffId, bool? IsPrimaryDoctor, IReadOnlyList<SessionType>? Components, IReadOnlyList<int>? GroupIds = null);

public sealed record SaveYearStaffRequest(IReadOnlyList<YearStaffInput>? Staff);

/// <summary>The saved yearly staff and what was added to the selected term's offering of the course, in one answer.</summary>
public sealed record SaveToTermResultDto(IReadOnlyList<YearStaffDto> Staff, string TermLabel, IReadOnlyList<OfferingSyncDto> Offerings);

public sealed record SaveRecognizedRequest(IReadOnlyList<int>? CourseIds);

public sealed record SavedRecognizedDto(int CourseId, string CourseCode, int People, IReadOnlyList<string> LeftOutInactive);

public sealed record LeftOutDto(int CourseId, string CourseCode, string Reason);

public sealed record SaveRecognizedResultDto(IReadOnlyList<SavedRecognizedDto> Saved, IReadOnlyList<LeftOutDto> LeftOut);

public sealed record OfferingSyncDto(
    int OfferingId, int TermId, string TermLabel,
    IReadOnlyList<string> Added, IReadOnlyList<string> AlreadyThere, IReadOnlyList<SyncDifferenceDto> Differs, IReadOnlyList<SyncSkipDto> Skipped,
    bool InSync, bool Applied,
    int SessionsFilled = 0, IReadOnlyList<string>? SessionsLeftTba = null);   // R-STF-19: TBA sessions that got their Group's staff, and the ones that could not

public sealed record CopyDifferenceDto(YearStaffDto Source, YearStaffDto Target);

/// <summary>
/// One course in a copy. <c>Status</c>: new / same / update / skipped / review. <c>AfterFill</c> and <c>AfterOverwrite</c> are the
/// target's staff after each mode (null when the mode changes nothing for the course); the real copy writes exactly these.
/// </summary>
public sealed record CopyRowDto(
    int CourseId, string CourseCode, string CourseName, string Status, string SourceKind, string TargetKind, string? ReviewReason,
    IReadOnlyList<YearStaffDto> Source, IReadOnlyList<YearStaffDto> Target, IReadOnlyList<PendingStaffDto> TargetPending,
    IReadOnlyList<YearStaffDto> Missing, IReadOnlyList<CopyDifferenceDto> Differs, IReadOnlyList<YearStaffDto> Extra,
    IReadOnlyList<YearStaffDto>? AfterFill, string? FillBlocked, IReadOnlyList<YearStaffDto>? AfterOverwrite,
    IReadOnlyList<SyncSkipDto> Skipped);

public sealed record CopyPreviewDto(int SourceYearId, string SourceYearLabel, int TargetYearId, string TargetYearLabel, IReadOnlyList<CopyRowDto> Rows);

/// <summary><c>Mode</c>: skip (default) / fill / overwrite. <c>CourseIds</c> limits the copy to those courses (none = all the mode applies to).</summary>
public sealed record CopyRequest(int SourceYearId, int TargetYearId, string? Mode, IReadOnlyList<int>? CourseIds, bool? AcknowledgeReplace);

public sealed record CopyResultDto(
    string Mode, int Added, int Filled, int PeopleAdded, int Replaced, int Same, int Skipped, int Review, int KeptExisting, int FillBlocked);
