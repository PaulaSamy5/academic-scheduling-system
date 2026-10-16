using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using CourseScheduling.Api.Common;
using CourseScheduling.Api.Features.Scheduling;
using CourseScheduling.Domain;
using CourseScheduling.Domain.Entities;
using CourseScheduling.Domain.Scheduling;
using CourseScheduling.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace CourseScheduling.Api.Features.TimetableImport;

/// <summary>
/// Turns a parsed timetable PDF into a reviewable plan, then writes it once the scheduler confirms.
///
/// Two rules shape the whole class. First, the scheduler is never asked about one row at a time: anything
/// the system will not decide alone becomes a single entry in <see cref="ImportIssueDto"/> covering every
/// class it affects. Second, a clash is not a reason to refuse a class — an old timetable is a draft that
/// gets tidied up afterwards (R-TERM-06), so clashes are carried in and marked. Only the things the
/// database physically cannot store (a class held in person with no room, a class with no course) are left
/// out, and those are listed.
/// </summary>
public sealed class TimetableImportService(SchedulingDbContext db, TimetableLoader loader)
{
    private static readonly Regex CohortLabel = new(@"^Level\s*([1-4])\s*\(([A-Za-z]{1,3})\)$", RegexOptions.Compiled);

    /// <summary>Reads the file and works out everything, touching the database only to read.</summary>
    public async Task<ImportPreviewDto> PreviewAsync(
        int termId, Stream pdf, string fileName, IReadOnlyList<ImportResolutionDto> resolutions, CancellationToken ct)
    {
        var plan = await BuildPlanAsync(termId, pdf, resolutions, ct);
        return ToPreview(plan, fileName);
    }

    public async Task<ImportCommitResultDto> CommitAsync(
        int termId, Stream pdf, IReadOnlyList<ImportResolutionDto> resolutions, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.LockTermAsync(termId, ct);

        var plan = await BuildPlanAsync(termId, pdf, resolutions, ct);
        var result = await WriteAsync(plan, ct);

        await tx.CommitAsync(ct);
        return result;
    }

    // ---------------------------------------------------------------- planning

    private async Task<ImportPlan> BuildPlanAsync(
        int termId, Stream pdf, IReadOnlyList<ImportResolutionDto> resolutions, CancellationToken ct)
    {
        var term = await db.Terms.AsNoTracking().Include(t => t.AcademicYear).FirstOrDefaultAsync(t => t.Id == termId, ct)
            ?? throw BusinessRuleException.NotFound("Term");

        var rooms = await db.Rooms.AsNoTracking().ToListAsync(ct);
        var staff = await db.Staff.AsNoTracking().Where(s => s.IsActive).ToListAsync(ct);
        var courses = await db.Courses.AsNoTracking().ToListAsync(ct);
        var programs = await db.Programs.AsNoTracking().Where(p => p.IsActive).ToListAsync(ct);
        var specializations = await db.Specializations.AsNoTracking().Where(s => s.IsActive).ToListAsync(ct);
        var sections = await db.Sections.AsNoTracking().Where(s => s.AcademicYearId == term.AcademicYearId).ToListAsync(ct);
        var groups = await db.Groups.AsNoTracking().Where(g => g.AcademicYearId == term.AcademicYearId && !g.IsArchived).ToListAsync(ct);

        // What is already on this term's timetable, so a class is never added twice and clashes with the
        // existing week are reported, not only clashes inside the file.
        var existingTerm = await loader.LoadAsync(termId, [], ct);

        var roomCodes = rooms.Select(r => r.Code).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var parsed = new PdfTimetableParser().Parse(pdf, roomCodes);

        var plan = new ImportPlan
        {
            Term = term,
            Existing = existingTerm,
            ProgramName = ProgramNameFrom(parsed.DocumentTitle),
            Rooms = rooms,
            ExistingPrograms = programs,
            ExistingSpecializations = specializations,
            ExistingSections = sections,
            ExistingGroups = groups,
            ExistingCourses = courses,
        };

        var answers = resolutions.Where(r => r.Choice is not null).ToDictionary(r => r.IssueId, r => r.Choice!, StringComparer.Ordinal);

        // ---- resolve each class ------------------------------------------------
        var resolved = new List<ResolvedCell>();
        foreach (var cell in parsed.Cells)
        {
            if (cell.Cohort is null)
            {
                continue;
            }

            var matchedStaff = new List<StaffMatch>();
            foreach (var raw in cell.Staff)
            {
                matchedStaff.Add(MatchStaff(raw, staff, plan, answers, Where(cell)));
            }

            var courseCode = cell.CourseCode;
            if (courseCode is null)
            {
                var issue = plan.Issue(ImportIssueKind.MissingCourseCode, $"code:{cell.Cohort}:{cell.Day}:{cell.StartPeriod}",
                    "A class has no course code",
                    $"The file writes “{Shorten(cell.RawText)}” without a course code, so it cannot be attached to a course.",
                    blocking: true,
                    suggested: SuggestCourseByName(cell.CourseName ?? cell.RawText, parsed.Cells),
                    ifIgnored: "This class is left out of the import.",
                    options: parsed.Cells.Where(c => c.CourseCode is not null)
                        .Select(c => c.CourseCode!).Distinct().Order()
                        .Select(c => new ImportIssueOptionDto(c, c)).ToList());
                issue.Where.Add(Where(cell));
                issue.Affected++;
                courseCode = answers.GetValueOrDefault(issue.Id);
            }

            var roomCode = cell.RoomCode;
            if (roomCode is null)
            {
                var token = cell.UnmatchedRoomToken;
                var kind = token is null ? ImportIssueKind.MissingRoom : ImportIssueKind.UnknownRoom;
                var issue = plan.Issue(kind, $"room:{token ?? "none"}",
                    token is null ? "A class has no room" : $"Room “{token}” is not a room in the system",
                    token is null
                        ? "The file gives a course and a teacher but no room. A class held in person must have one."
                        : $"The file writes “{token}”, which does not match any room on the Rooms page.",
                    blocking: true,
                    suggested: token is null ? null : NearestRoom(token, roomCodes),
                    ifIgnored: "These classes are left out of the import.",
                    options: rooms.Where(r => r.IsActive).OrderBy(r => r.Type).ThenBy(r => r.Code)
                        .Select(r => new ImportIssueOptionDto(r.Code, $"{r.Code} ({r.Type})")).ToList());
                issue.Where.Add(Where(cell));
                issue.Affected++;
                roomCode = answers.GetValueOrDefault(issue.Id);
            }

            resolved.Add(new ResolvedCell(cell, courseCode, roomCode, matchedStaff));
        }

        // ---- course catalogue ---------------------------------------------------
        var byCode = courses.ToDictionary(c => c.Code, StringComparer.OrdinalIgnoreCase);
        foreach (var group in resolved.Where(r => r.CourseCode is not null).GroupBy(r => r.CourseCode!, StringComparer.OrdinalIgnoreCase))
        {
            var name = BestCourseName(group);
            if (byCode.TryGetValue(group.Key, out var existing))
            {
                plan.CourseIds[group.Key] = existing.Id;
                if (!string.Equals(existing.Name, name, StringComparison.OrdinalIgnoreCase) && name is not null)
                {
                    var issue = plan.Issue(ImportIssueKind.CourseNameDiffers, $"course:{group.Key}",
                        $"{group.Key} already exists under a different name",
                        $"The catalogue calls it “{existing.Name}”; the file calls it “{name}”. A course code can only have one name.",
                        blocking: false,
                        suggested: existing.Name,
                        ifIgnored: "The catalogue name is kept and the file's name ignored.",
                        options:
                        [
                            new ImportIssueOptionDto(existing.Name, $"Keep “{existing.Name}”"),
                            new ImportIssueOptionDto(name, $"Rename to “{name}”"),
                        ]);
                    issue.Affected = group.Count();
                    plan.CourseRenames[group.Key] = answers.GetValueOrDefault(issue.Id, existing.Name);
                }
            }
            else
            {
                plan.NewCourses[group.Key] = name ?? group.Key;
            }
        }

        // ---- academic structure -------------------------------------------------
        BuildStructure(plan, resolved);

        // ---- sessions, merged ---------------------------------------------------
        plan.Sessions = MergeSessions(resolved, plan);
        MarkAlreadyOnTimetable(plan);

        // ---- conflicts, through the real engine ---------------------------------
        EvaluateConflicts(plan);

        return plan;
    }

    /// <summary>
    /// Cohorts become groups. A lettered cohort ("Level 1 (A)") is a plain group on its level; a cohort named
    /// after a specialization ("Level 3 (MIS)") needs a department too, because the database only allows a
    /// specialization on a group that sits inside one.
    /// </summary>
    private static void BuildStructure(ImportPlan plan, List<ResolvedCell> resolved)
    {
        var program = plan.ExistingPrograms.FirstOrDefault(p =>
            string.Equals(p.Name, plan.ProgramName, StringComparison.OrdinalIgnoreCase));
        plan.ProgramId = program?.Id;

        foreach (var cohort in resolved.Select(r => r.Cell.Cohort!).Distinct().Order(StringComparer.Ordinal))
        {
            var match = CohortLabel.Match(cohort);
            if (!match.Success)
            {
                continue;
            }

            var level = int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
            var label = match.Groups[2].Value.ToUpperInvariant();
            var isSpecialization = label.Length > 1;
            var groupName = isSpecialization ? label : $"Group {label}";

            var existing = plan.ExistingGroups.FirstOrDefault(g =>
                g.Level == level && string.Equals(g.Name, groupName, StringComparison.OrdinalIgnoreCase)
                && (plan.ProgramId is null || g.ProgramId == plan.ProgramId));

            var planned = new PlannedGroup(cohort, groupName, level, isSpecialization ? label : null, existing?.Id);
            plan.Groups[cohort] = planned;

            if (existing is null && isSpecialization)
            {
                plan.NewSpecializations.Add(label);
                plan.NewDepartments.Add((label, level));
            }
        }
    }

    private static List<PlannedSession> MergeSessions(List<ResolvedCell> resolved, ImportPlan plan)
    {
        var merged = new Dictionary<string, PlannedSession>(StringComparer.Ordinal);
        foreach (var cell in resolved)
        {
            var type = SessionTypeOf(cell, plan);
            var staffKey = string.Join("+", cell.Staff.Where(s => s.StaffId is not null).Select(s => s.StaffId).Order());
            var key = string.Join("|", cell.CourseCode, type, cell.Cell.Day, cell.Cell.StartPeriod,
                cell.Cell.PeriodCount, cell.RoomCode, staffKey);

            if (!merged.TryGetValue(key, out var session))
            {
                session = new PlannedSession
                {
                    CourseCode = cell.CourseCode,
                    CourseName = cell.Cell.CourseName,
                    Type = type,
                    Day = cell.Cell.Day,
                    StartPeriod = cell.Cell.StartPeriod,
                    PeriodCount = cell.Cell.PeriodCount,
                    RoomCode = cell.RoomCode,
                    Staff = cell.Staff.Where(s => s.StaffId is not null).ToList(),
                };
                merged[key] = session;
            }

            var split = cell.Cell.GroupMarker ?? (cell.Cell.SectionMarker is not null && Regex.IsMatch(cell.Cell.SectionMarker, @"G\d")
                ? cell.Cell.SectionMarker.Trim('(', ')')
                : null);
            if (!session.Groups.Any(g => g.Cohort == cell.Cell.Cohort && g.Split == split))
            {
                session.Groups.Add(new PlannedSessionGroup(cell.Cell.Cohort!, split));
            }
        }

        var sessions = merged.Values
            .OrderBy(s => s.Day)
            .ThenBy(s => s.StartPeriod)
            .ThenBy(s => s.CourseCode, StringComparer.Ordinal)
            .ToList();

        for (var i = 0; i < sessions.Count; i++)
        {
            sessions[i].Index = i + 1;
            if (sessions[i].CourseCode is null)
            {
                sessions[i].SkipReason = "No course could be identified for this class.";
            }
            else if (sessions[i].RoomCode is null)
            {
                sessions[i].SkipReason = "No room could be identified, and a class held in person must have one.";
            }
        }

        return sessions;
    }

    /// <summary>
    /// The file never writes Lecture/Tutorial/Lab. A doctor can only teach a lecture (R-STF-07); a teaching
    /// assistant is taking a lab when the room is a lab or the file says so, and a tutorial otherwise.
    /// </summary>
    private static SessionType SessionTypeOf(ResolvedCell cell, ImportPlan plan)
    {
        if (cell.Cell.Staff.Any(s => s.IsDoctor))
        {
            return SessionType.Lecture;
        }

        var isLabRoom = cell.RoomCode is not null && plan.Rooms
            .Any(r => string.Equals(r.Code, cell.RoomCode, StringComparison.OrdinalIgnoreCase) && r.Type == RoomType.Lab);
        if (cell.Cell.IsLabMarker || isLabRoom)
        {
            return SessionType.Lab;
        }

        return cell.Cell.Staff.Count > 0 ? SessionType.Tutorial : SessionType.Lecture;
    }

    /// <summary>
    /// Runs the real conflict engine over the planned week, so the report says exactly what the application
    /// itself would say. Planned groups and sessions get temporary ids; nothing is saved.
    /// </summary>
    private void EvaluateConflicts(ImportPlan plan)
    {
        var importable = plan.Sessions.Where(s => s.SkipReason is null && !s.AlreadyOnTimetable).ToList();
        var groupIds = new Dictionary<string, int>(StringComparer.Ordinal);
        var nextGroupId = -1;
        foreach (var cohort in plan.Groups.Keys)
        {
            groupIds[cohort] = plan.Groups[cohort].ExistingId ?? nextGroupId--;
        }

        var roomIds = plan.Rooms.ToDictionary(r => r.Code, r => r.Id, StringComparer.OrdinalIgnoreCase);

        var scheduled = importable.Select((s, i) => new ScheduledSession(
            -(i + 1),
            $"{s.CourseCode} {s.Type}",
            new PeriodSpan(s.Day, s.StartPeriod, s.PeriodCount),
            s.RoomCode is not null && roomIds.TryGetValue(s.RoomCode, out var rid) ? rid : null,
            s.Groups.Select(g => new GroupAttendance(
                groupIds[g.Cohort],
                g.Split is null ? Participation.Whole : Participation.Part,
                null,
                g.Split)).ToList(),
            s.Staff.Select(x => x.StaffId!.Value).ToList())).ToList();

        // Classes already scheduled this term take part in the check too, labelled so the scheduler can tell a
        // clash with the existing week from a clash inside the file.
        var existing = plan.Existing.Schedule;
        var alreadyThere = existing.Sessions
            .Select(s => s with { Title = $"{s.Title} (already on the timetable)" })
            .ToList();

        var groupFacts = existing.Groups.ToDictionary(kv => kv.Key, kv => kv.Value);
        foreach (var (cohort, id) in groupIds.Where(kv => kv.Value < 0))
        {
            groupFacts[id] = new GroupFacts(id, plan.Groups[cohort].Name, plan.Term.AcademicYearId, null, false);
        }

        var schedule = new TermSchedule
        {
            TermType = plan.Term.Type,
            AcademicYearId = plan.Term.AcademicYearId,
            Sessions = alreadyThere.Concat(scheduled).ToList(),
            Groups = groupFacts,
            Staff = existing.Staff,
            Rooms = existing.Rooms,
        };

        for (var i = 0; i < importable.Count; i++)
        {
            var s = importable[i];
            var candidate = new PlacementCandidate
            {
                SessionId = -(i + 1),
                SessionType = s.Type,
                IsOnline = false,
                Span = new PeriodSpan(s.Day, s.StartPeriod, s.PeriodCount),
                RoomId = scheduled[i].RoomId,
                RoomIsNewSelection = false,
                Groups = scheduled[i].Groups
                    .Select(g => new CandidateGroup(g.GroupId, g.Participation, g.PartStudentCount, false)).ToList(),
                Staff = s.Staff.Select(x => new CandidateStaff(x.StaffId!.Value, x.Role!.Value, false)).ToList(),
            };

            s.Warnings.AddRange(ConflictEngine.Evaluate(candidate, schedule)
                .Issues.Where(issue => issue.Severity != IssueSeverity.Info));

            // R-CRS-08: an existing course that does not have this component. The class is still imported (an import flags,
            // it does not reject), but it is called out so the course's Teaching components can be updated.
            var known = plan.ExistingCourses.FirstOrDefault(c => string.Equals(c.Code, s.CourseCode, StringComparison.OrdinalIgnoreCase));
            if (known is not null && !CourseComponents.Includes(known.Components, s.Type))
            {
                s.Warnings.Add(new SchedulingIssue(IssueSeverity.Warning, IssueCodes.ComponentNotOffered, "R-CRS-08",
                    $"{s.CourseCode} has no {CourseComponents.PluralName(s.Type)} in its Teaching components. This class is imported anyway; add {CourseComponents.Label(s.Type)} to the course if it should be there.", []));
            }

            // The room rule the product owner added: labs belong in lab rooms, and only labs may use them.
            var room = plan.Rooms.FirstOrDefault(r => string.Equals(r.Code, s.RoomCode, StringComparison.OrdinalIgnoreCase));
            if (room is not null)
            {
                if (s.Type == SessionType.Lab && room.Type != RoomType.Lab)
                {
                    s.Warnings.Add(new SchedulingIssue(IssueSeverity.Conflict, "RoomTypeMismatch", "R-ROOM-04",
                        $"{s.CourseCode} is a lab but room {room.Code} is a lecture room.", []));
                }
                else if (s.Type != SessionType.Lab && room.Type == RoomType.Lab)
                {
                    s.Warnings.Add(new SchedulingIssue(IssueSeverity.Conflict, "RoomTypeMismatch", "R-ROOM-04",
                        $"{s.CourseCode} is a {s.Type.ToString().ToLowerInvariant()} but room {room.Code} is a lab.", []));
                }
            }
        }
    }

    /// <summary>
    /// A class is already on the timetable when the term holds one with the same course, type, day, periods,
    /// room and groups. Teachers are left out of the comparison on purpose: it is the same class even if its
    /// teacher was changed after an earlier import, and that edit must be neither undone nor doubled.
    /// </summary>
    private static void MarkAlreadyOnTimetable(ImportPlan plan)
    {
        var existing = plan.Existing.Sessions
            .Select(s => ClassKey(s.Offering.Course.Code, s.Type, s.Day, s.StartPeriod, s.PeriodCount, s.Room?.Code,
                s.Groups.Select(g => g.GroupId)))
            .ToHashSet(StringComparer.Ordinal);
        if (existing.Count == 0)
        {
            return;
        }

        foreach (var session in plan.Sessions.Where(s => s.SkipReason is null))
        {
            var groupIds = session.Groups.Select(g => plan.Groups[g.Cohort].ExistingId).ToList();
            if (groupIds.Any(id => id is null))
            {
                continue; // a group that does not exist yet cannot already be timetabled
            }

            session.AlreadyOnTimetable = existing.Contains(ClassKey(
                session.CourseCode!, session.Type, session.Day, session.StartPeriod, session.PeriodCount,
                session.RoomCode, groupIds.Select(id => id!.Value)));
        }
    }

    private static string ClassKey(
        string code, SessionType type, TeachingDay day, int start, int count, string? room, IEnumerable<int> groups) =>
        string.Join("|", code.ToUpperInvariant(), type, day, start, count, room?.ToUpperInvariant(),
            string.Join(",", groups.Distinct().Order()));

    // ---------------------------------------------------------------- matching

    private StaffMatch MatchStaff(
        ParsedStaff raw, List<StaffMember> staff, ImportPlan plan, IReadOnlyDictionary<string, string> answers, string where)
    {
        var wanted = raw.IsDoctor ? StaffRole.Doctor : StaffRole.TeachingAssistant;
        var pool = staff.Where(s => s.CurrentRole == wanted).ToList();
        var key = Normalise(raw.Name);

        var exact = pool.Where(s => Normalise(s.FullName) == key).ToList();
        if (exact.Count == 1)
        {
            return plan.Remember(exact[0]);
        }

        if (exact.Count == 0)
        {
            var tokens = Tokens(raw.Name);
            var partial = pool.Where(s =>
            {
                var dbTokens = Tokens(s.FullName);
                return tokens.Count > 0 && tokens.All(t => dbTokens.Any(d => d.StartsWith(t, StringComparison.Ordinal) || t.StartsWith(d, StringComparison.Ordinal)));
            }).ToList();

            if (partial.Count == 1)
            {
                return plan.Remember(partial[0]);
            }

            if (partial.Count == 0)
            {
                // The file spells some names more than one way ("Omar Khorshad" / "Omar Khorshed").
                var close = pool.Select(s => (Score: Similarity(key, Normalise(s.FullName)), Staff: s))
                    .Where(x => x.Score >= 0.85).ToList();
                if (close.Count == 1)
                {
                    return plan.Remember(close[0].Staff);
                }

                var unknown = plan.Issue(ImportIssueKind.UnknownStaff, $"staff:{key}",
                    $"“{raw.Name}” does not match anyone on the staff list",
                    raw.IsDoctor
                        ? $"No doctor is called “{raw.Name}”. Placeholders like “Dr. English” are a data-quality note, not a person (R-STF-02)."
                        : $"No teaching assistant is called “{raw.Name}”.",
                    blocking: false,
                    suggested: null,
                    ifIgnored: "These classes are imported with the teacher left as not yet assigned.",
                    options: pool.OrderBy(s => s.FullName)
                        .Select(s => new ImportIssueOptionDto(s.Id.ToString(CultureInfo.InvariantCulture), s.FullName)).ToList());
                unknown.Affected++;
                unknown.Where.Add(where);

                return Apply(unknown.Id, pool, plan, answers);
            }

            exact = partial;
        }

        var ambiguous = plan.Issue(ImportIssueKind.AmbiguousStaff, $"staff:{key}",
            $"“{raw.Name}” matches more than one person",
            $"The file gives only “{raw.Name}”. It could be {Join(exact.Select(s => s.FullName))}.",
            blocking: false,
            suggested: null,
            ifIgnored: "These classes are imported with the teacher left as not yet assigned.",
            options: exact.OrderBy(s => s.FullName)
                .Select(s => new ImportIssueOptionDto(s.Id.ToString(CultureInfo.InvariantCulture), s.FullName)).ToList());
        ambiguous.Affected++;
        ambiguous.Where.Add(where);

        return Apply(ambiguous.Id, exact, plan, answers);
    }

    private static StaffMatch Apply(
        string issueId, List<StaffMember> candidates, ImportPlan plan, IReadOnlyDictionary<string, string> answers)
    {
        if (answers.TryGetValue(issueId, out var choice)
            && int.TryParse(choice, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id))
        {
            var chosen = candidates.FirstOrDefault(s => s.Id == id);
            if (chosen is not null)
            {
                return plan.Remember(chosen);
            }
        }

        return new StaffMatch(null, null);
    }

    private static string? SuggestCourseByName(string text, IReadOnlyList<ParsedCell> all)
    {
        var key = Normalise(text);
        return all.Where(c => c.CourseCode is not null && c.CourseName is not null)
            .Select(c => (Score: Similarity(key, Normalise(c.CourseName!)), c.CourseCode))
            .Where(x => x.Score >= 0.8)
            .OrderByDescending(x => x.Score)
            .Select(x => x.CourseCode)
            .FirstOrDefault();
    }

    private static string? NearestRoom(string token, IReadOnlySet<string> rooms) =>
        rooms.Select(r => (Score: Similarity(Normalise(token), Normalise(r)), Room: r))
            .Where(x => x.Score >= 0.6)
            .OrderByDescending(x => x.Score)
            .Select(x => x.Room)
            .FirstOrDefault();

    private static string? BestCourseName(IEnumerable<ResolvedCell> cells)
    {
        var names = cells
            .Select(c => c.Cell.CourseName)
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Select(n => Regex.Replace(n!, @"\s+", " ").Trim())
            .Select(n => Regex.Replace(n, @"^(?:Dr|T\.?A)\.?\s*\S+\s*", "", RegexOptions.IgnoreCase))
            .Where(n => n.Length > 0)
            .GroupBy(n => n, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(g => g.Count())
            .ThenByDescending(g => g.Key.Length)
            .ToList();
        return names.Count > 0 ? names[0].Key : null;
    }

    // ---------------------------------------------------------------- writing

    private async Task<ImportCommitResultDto> WriteAsync(ImportPlan plan, CancellationToken ct)
    {
        var created = new ImportCounters();

        // Program
        var programId = plan.ProgramId;
        if (programId is null)
        {
            var program = new AcademicProgram { Name = plan.ProgramName };
            db.Programs.Add(program);
            await db.SaveChangesAsync(ct);
            programId = program.Id;
            created.Programs++;
        }

        // Departments for the cohorts named after a specialization, then the specialization inside each one
        var sectionIds = new Dictionary<(string Name, int Level), int>();
        foreach (var (name, level) in plan.NewDepartments.Distinct())
        {
            var existing = plan.ExistingSections.FirstOrDefault(s =>
                s.ProgramId == programId && s.Level == level && string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase));
            if (existing is not null)
            {
                sectionIds[(name, level)] = existing.Id;
                continue;
            }

            var section = new StudentGroupSection
            {
                AcademicYearId = plan.Term.AcademicYearId,
                ProgramId = programId.Value,
                Level = level,
                Name = name,
            };
            db.Sections.Add(section);
            await db.SaveChangesAsync(ct);
            sectionIds[(name, level)] = section.Id;
            created.Departments++;
        }

        // A specialization belongs to a department, so each one is created inside the department made for it, or
        // reused when that department (at any Level) already has it and it is available at this Level.
        var familySpecs = await db.Specializations.Include(sp => sp.Section)
            .Where(sp => sp.ProgramId == programId.Value && sp.Section.AcademicYearId == plan.Term.AcademicYearId).ToListAsync(ct);
        var specIds = new Dictionary<(string Name, int Level), int>();
        foreach (var (name, level) in plan.NewDepartments.Distinct().OrderBy(d => d.Level))
        {
            if (!plan.NewSpecializations.Contains(name))
            {
                continue;
            }

            var targetId = sectionIds[(name, level)];
            var target = await db.Sections.FirstAsync(sec => sec.Id == targetId, ct);
            var reusable = familySpecs.FirstOrDefault(sp =>
                string.Equals(sp.Name, name, StringComparison.OrdinalIgnoreCase)
                && SpecializationScope.IsAvailableIn(sp.Section, sp.MinimumLevel, target));
            if (reusable is not null)
            {
                specIds[(name, level)] = reusable.Id;
                continue;
            }

            var spec = new Specialization { ProgramId = programId.Value, SectionId = target.Id, Name = name, MinimumLevel = level };
            db.Specializations.Add(spec);
            await db.SaveChangesAsync(ct);
            spec.Section = target;
            familySpecs.Add(spec);
            specIds[(name, level)] = spec.Id;
            created.Specializations++;
        }

        // Groups
        var groupIds = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var (cohort, planned) in plan.Groups)
        {
            if (planned.ExistingId is { } id)
            {
                groupIds[cohort] = id;
                continue;
            }

            var group = new StudentGroup
            {
                AcademicYearId = plan.Term.AcademicYearId,
                Name = planned.Name,
                ProgramId = programId,
                Level = planned.Level,
            };
            if (planned.SpecializationName is { } spec)
            {
                group.SpecializationId = specIds[(spec, planned.Level)];
                group.SectionId = sectionIds[(spec, planned.Level)];
            }

            db.Groups.Add(group);
            await db.SaveChangesAsync(ct);
            groupIds[cohort] = group.Id;
            created.Groups++;
        }

        // Courses
        var courseIds = new Dictionary<string, int>(plan.CourseIds, StringComparer.OrdinalIgnoreCase);
        foreach (var (code, name) in plan.NewCourses)
        {
            // A course created from a timetable has the components its sessions show (Lecture is always there), so the courses
            // this import makes agree with the classes it places. Existing courses are never changed by an import.
            var seen = plan.Sessions.Where(x => string.Equals(x.CourseCode, code, StringComparison.OrdinalIgnoreCase)).Select(x => x.Type);
            var course = new Course { Code = code, Name = name, Components = CourseComponents.Default | seen.Aggregate(TeachingComponents.None, (set, t) => set | CourseComponents.MaskOf(t)) };
            db.Courses.Add(course);
            await db.SaveChangesAsync(ct);
            courseIds[code] = course.Id;
            created.Courses++;
        }

        foreach (var (code, name) in plan.CourseRenames)
        {
            var course = await db.Courses.FirstAsync(c => c.Id == plan.CourseIds[code], ct);
            course.Name = name;
        }

        await db.SaveChangesAsync(ct);

        // Offerings, their audiences and their staff
        var offeringIds = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var offeringStaffIds = new Dictionary<(int Offering, int Staff), int>();
        foreach (var session in plan.Sessions.Where(s => s.SkipReason is null && !s.AlreadyOnTimetable))
        {
            var code = session.CourseCode!;
            if (!offeringIds.TryGetValue(code, out var offeringId))
            {
                var courseId = courseIds[code];
                var existing = await db.Offerings.FirstOrDefaultAsync(o => o.TermId == plan.Term.Id && o.CourseId == courseId, ct);
                if (existing is null)
                {
                    existing = new CourseOffering { TermId = plan.Term.Id, CourseId = courseId };
                    db.Offerings.Add(existing);
                    await db.SaveChangesAsync(ct);
                    created.Offerings++;
                }

                offeringId = existing.Id;
                offeringIds[code] = offeringId;
            }

            foreach (var match in session.Staff.Where(m => m.StaffId is not null))
            {
                var pair = (offeringId, match.StaffId!.Value);
                if (offeringStaffIds.ContainsKey(pair))
                {
                    continue;
                }

                var existing = await db.OfferingStaff
                    .FirstOrDefaultAsync(os => os.OfferingId == offeringId && os.StaffMemberId == match.StaffId, ct);
                if (existing is null)
                {
                    existing = new OfferingStaff
                    {
                        OfferingId = offeringId,
                        StaffMemberId = match.StaffId.Value,
                        RoleAtAssignment = match.Role!.Value,
                        IsPrimaryDoctor = false,
                        Components = StaffComponents.DefaultFor(match.Role!.Value),
                    };
                    db.OfferingStaff.Add(existing);
                    await db.SaveChangesAsync(ct);
                    created.StaffAssignments++;
                }

                offeringStaffIds[pair] = existing.Id;
            }
        }

        // Sessions. Clashes are carried in and marked rather than refused, so this does not run the
        // placement check that SchedulingService applies to hand-made sessions (R-TERM-06).
        var now = DateTime.UtcNow;
        foreach (var session in plan.Sessions)
        {
            if (session.SkipReason is not null)
            {
                created.SessionsSkipped++;
                continue;
            }

            if (session.AlreadyOnTimetable)
            {
                created.SessionsAlreadyPresent++;
                continue;
            }

            var offeringId = offeringIds[session.CourseCode!];
            var entity = new Session
            {
                OfferingId = offeringId,
                TermId = plan.Term.Id,
                Type = session.Type,
                IsOnline = false,
                Day = session.Day,
                StartPeriod = session.StartPeriod,
                PeriodCount = session.PeriodCount,
                RoomId = plan.Rooms.First(r => string.Equals(r.Code, session.RoomCode, StringComparison.OrdinalIgnoreCase)).Id,
                SplitLabel = session.Groups.Select(g => g.Split).FirstOrDefault(s => s is not null),
                CreatedAtUtc = now,
                UpdatedAtUtc = now,
            };

            foreach (var g in session.Groups)
            {
                entity.Groups.Add(new SessionGroup
                {
                    GroupId = groupIds[g.Cohort],
                    Participation = g.Split is null ? Participation.Whole : Participation.Part,
                });
            }

            foreach (var match in session.Staff.Where(m => m.StaffId is not null))
            {
                entity.Staff.Add(new SessionStaff { OfferingStaffId = offeringStaffIds[(offeringId, match.StaffId!.Value)] });
            }

            db.Sessions.Add(entity);
            created.Sessions++;
            if (session.Warnings.Count > 0)
            {
                created.SessionsWithWarnings++;
            }
        }

        await db.SaveChangesAsync(ct);

        return new ImportCommitResultDto(
            created.Programs, created.Specializations, created.Departments, created.Groups,
            created.Courses, created.Offerings, created.StaffAssignments,
            created.Sessions, created.SessionsSkipped, created.SessionsAlreadyPresent, created.SessionsWithWarnings);
    }

    // ---------------------------------------------------------------- mapping to the report

    private ImportPreviewDto ToPreview(ImportPlan plan, string fileName)
    {
        var sessions = plan.Sessions.Select(s => new ImportSessionDto(
            s.Index,
            s.CourseCode,
            s.CourseName,
            s.Type,
            s.Day,
            s.StartPeriod,
            s.PeriodCount,
            s.RoomCode,
            s.Staff.Select(x => x.Name ?? "Not yet assigned").ToList(),
            s.Groups.Select(g => g.Split is null ? CohortText(g.Cohort) : $"{CohortText(g.Cohort)} ({g.Split})").ToList(),
            s.Staff.Count == 0,
            s.SkipReason is null && !s.AlreadyOnTimetable,
            s.SkipReason ?? (s.AlreadyOnTimetable ? "Already on the timetable, so it is not added again." : null),
            s.Warnings.Select(w => w.Message).ToList())).ToList();

        var willImport = sessions.Count(s => s.WillImport);
        var totals = new ImportTotalsDto(
            plan.Sessions.Sum(s => s.Groups.Count),
            plan.Sessions.Count,
            willImport,
            plan.Sessions.Count(s => s.SkipReason is not null),
            plan.Sessions.Count(s => s.SkipReason is null && s.AlreadyOnTimetable),
            plan.Sessions.Count(s => s.Warnings.Count > 0),
            sessions.Count(s => s.WillImport && s.StaffPending),
            plan.Issues.Count);

        var newGroups = plan.Groups.Values.Where(g => g.ExistingId is null).ToList();
        var creations = new List<PlannedCreationDto>
        {
            new("Programme", plan.ExistingPrograms.Count, plan.ProgramId is null ? 1 : 0,
                plan.ProgramId is null ? [plan.ProgramName] : []),
            new("Specializations", plan.ExistingSpecializations.Count, plan.NewSpecializations.Count,
                plan.NewSpecializations.Take(6).ToList()),
            new("Departments", plan.ExistingSections.Count, plan.NewDepartments.Count,
                plan.NewDepartments.Take(6).Select(d => $"{d.Name} (Level {d.Level})").ToList()),
            new("Student groups", plan.ExistingGroups.Count, newGroups.Count,
                newGroups.Take(6).Select(g => $"{g.Name} · Level {g.Level}").ToList()),
            new("Courses", plan.ExistingCourses.Count, plan.NewCourses.Count,
                plan.NewCourses.Take(6).Select(c => $"{c.Key} — {c.Value}").ToList()),
            new("Classes on the timetable", 0, willImport, []),
        };

        var matched = new List<MatchSummaryDto>
        {
            new("Courses", plan.CourseIds.Count + plan.NewCourses.Count, 0, []),
            new("Teaching staff", plan.StaffNames.Count,
                plan.Issues.Count(i => i.Kind is ImportIssueKind.UnknownStaff or ImportIssueKind.AmbiguousStaff),
                plan.Issues.Where(i => i.Kind is ImportIssueKind.UnknownStaff or ImportIssueKind.AmbiguousStaff)
                    .Select(i => i.Title).Take(6).ToList()),
            new("Rooms", plan.Sessions.Count(s => s.RoomCode is not null),
                plan.Issues.Count(i => i.Kind is ImportIssueKind.UnknownRoom or ImportIssueKind.MissingRoom),
                plan.Issues.Where(i => i.Kind is ImportIssueKind.UnknownRoom or ImportIssueKind.MissingRoom)
                    .Select(i => i.Title).Take(6).ToList()),
            new("Student groups", plan.Groups.Count, 0, []),
        };

        var conflicts = plan.Sessions
            .SelectMany(s => s.Warnings.Select(w => new ImportConflictDto(
                w.Code, w.RuleId, w.Message,
                $"{s.CourseCode} · {s.Day} · {PeriodText(s.StartPeriod, s.PeriodCount)}")))
            .DistinctBy(c => c.Message)
            .ToList();

        return new ImportPreviewDto(
            fileName,
            $"{plan.Term.Type} {plan.Term.AcademicYear.StartYear}/{plan.Term.AcademicYear.StartYear + 1}",
            totals,
            creations,
            matched,
            plan.Issues.Select(i => new ImportIssueDto(
                i.Id, i.Kind, i.Title, i.Detail, i.Where.Distinct().Take(8).ToList(), i.Affected,
                i.Blocking, i.Suggested, i.IfIgnored, i.Options)).ToList(),
            conflicts,
            sessions);
    }

    // ---------------------------------------------------------------- small helpers

    private static string ProgramNameFrom(string? documentTitle)
    {
        if (string.IsNullOrWhiteSpace(documentTitle))
        {
            return "Imported programme";
        }

        var head = documentTitle.Split('—', '–', '-')[0].Trim();
        head = Regex.Replace(head, @"\s*Department\s*$", "", RegexOptions.IgnoreCase).Trim();
        return head.Length > 0 ? head : "Imported programme";
    }

    private static string CohortText(string cohort) => cohort;

    private static string Where(ParsedCell cell) =>
        $"{cell.Cohort} · {cell.Day} · {PeriodText(cell.StartPeriod, cell.PeriodCount)}";

    private static string PeriodText(int start, int count) =>
        count == 1 ? $"period {start}" : $"periods {start}–{start + count - 1}";

    private static string Shorten(string text) => text.Length <= 60 ? text : text[..57] + "…";

    private static string Join(IEnumerable<string> values)
    {
        var list = values.ToList();
        return list.Count <= 1 ? list.FirstOrDefault() ?? "" : $"{string.Join(", ", list.Take(list.Count - 1))} or {list[^1]}";
    }

    private static string Normalise(string? value) =>
        Regex.Replace(value?.ToLowerInvariant() ?? "", "[^a-z0-9]", "");

    private static List<string> Tokens(string value) =>
        Regex.Split(value.ToLowerInvariant(), "[^a-z0-9]+").Where(t => t.Length > 0).ToList();

    /// <summary>Similarity in 0..1, used only to spot one spelling of a name against another.</summary>
    private static double Similarity(string a, string b)
    {
        if (a.Length == 0 || b.Length == 0)
        {
            return 0;
        }

        var previous = new int[b.Length + 1];
        var current = new int[b.Length + 1];
        for (var j = 0; j <= b.Length; j++)
        {
            previous[j] = j;
        }

        for (var i = 1; i <= a.Length; i++)
        {
            current[0] = i;
            for (var j = 1; j <= b.Length; j++)
            {
                var cost = a[i - 1] == b[j - 1] ? 0 : 1;
                current[j] = Math.Min(Math.Min(current[j - 1] + 1, previous[j] + 1), previous[j - 1] + cost);
            }

            (previous, current) = (current, previous);
        }

        return 1.0 - (double)previous[b.Length] / Math.Max(a.Length, b.Length);
    }

    // ---------------------------------------------------------------- plan model

    private sealed record ResolvedCell(ParsedCell Cell, string? CourseCode, string? RoomCode, List<StaffMatch> Staff);

    private sealed record StaffMatch(int? StaffId, StaffRole? Role)
    {
        public string? Name { get; init; }
    }

    private sealed record PlannedGroup(string Cohort, string Name, int Level, string? SpecializationName, int? ExistingId);

    private sealed record PlannedSessionGroup(string Cohort, string? Split);

    private sealed class PlannedSession
    {
        public int Index { get; set; }
        public string? CourseCode { get; init; }
        public string? CourseName { get; init; }
        public SessionType Type { get; init; }
        public TeachingDay Day { get; init; }
        public int StartPeriod { get; init; }
        public int PeriodCount { get; init; }
        public string? RoomCode { get; init; }
        public List<StaffMatch> Staff { get; init; } = [];
        public List<PlannedSessionGroup> Groups { get; } = [];
        public List<SchedulingIssue> Warnings { get; } = [];
        public string? SkipReason { get; set; }

        /// <summary>The term already has this exact class, so importing must not add it again.</summary>
        public bool AlreadyOnTimetable { get; set; }
    }

    private sealed class ImportIssue
    {
        public required string Id { get; init; }
        public required ImportIssueKind Kind { get; init; }
        public required string Title { get; init; }
        public required string Detail { get; init; }
        public required bool Blocking { get; init; }
        public string? Suggested { get; init; }
        public required string IfIgnored { get; init; }
        public required IReadOnlyList<ImportIssueOptionDto> Options { get; init; }
        public List<string> Where { get; } = [];
        public int Affected { get; set; }
    }

    private sealed class ImportCounters
    {
        public int Programs, Specializations, Departments, Groups, Courses, Offerings, StaffAssignments;
        public int Sessions, SessionsSkipped, SessionsAlreadyPresent, SessionsWithWarnings;
    }

    private sealed class ImportPlan
    {
        public required Term Term { get; init; }
        public required LoadedTerm Existing { get; init; }
        public required string ProgramName { get; init; }
        public int? ProgramId { get; set; }
        public required List<Room> Rooms { get; init; }
        public required List<AcademicProgram> ExistingPrograms { get; init; }
        public required List<Specialization> ExistingSpecializations { get; init; }
        public required List<StudentGroupSection> ExistingSections { get; init; }
        public required List<StudentGroup> ExistingGroups { get; init; }
        public required List<Course> ExistingCourses { get; init; }

        public Dictionary<string, PlannedGroup> Groups { get; } = new(StringComparer.Ordinal);
        public HashSet<string> NewSpecializations { get; } = new(StringComparer.OrdinalIgnoreCase);
        public HashSet<(string Name, int Level)> NewDepartments { get; } = [];
        public Dictionary<string, int> CourseIds { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, string> NewCourses { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, string> CourseRenames { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<int, string> StaffNames { get; } = [];
        public List<ImportIssue> Issues { get; } = [];
        public List<PlannedSession> Sessions { get; set; } = [];

        private readonly Dictionary<string, ImportIssue> _byKey = new(StringComparer.Ordinal);

        public StaffMatch Remember(StaffMember staff)
        {
            StaffNames[staff.Id] = staff.FullName;
            return new StaffMatch(staff.Id, staff.CurrentRole) { Name = staff.FullName };
        }

        /// <summary>
        /// One entry per distinct problem, not per row — the same unknown name on twelve classes is one
        /// question with a count, which is what keeps the review to a single screen.
        /// </summary>
        public ImportIssue Issue(
            ImportIssueKind kind, string key, string title, string detail, bool blocking,
            string? suggested, string ifIgnored, IReadOnlyList<ImportIssueOptionDto> options)
        {
            var id = Hash($"{kind}|{key}");
            if (_byKey.TryGetValue(id, out var existing))
            {
                return existing;
            }

            var issue = new ImportIssue
            {
                Id = id,
                Kind = kind,
                Title = title,
                Detail = detail,
                Blocking = blocking,
                Suggested = suggested,
                IfIgnored = ifIgnored,
                Options = options,
            };
            _byKey[id] = issue;
            Issues.Add(issue);
            return issue;
        }

        private static string Hash(string value) =>
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)))[..12].ToLowerInvariant();
    }
}
