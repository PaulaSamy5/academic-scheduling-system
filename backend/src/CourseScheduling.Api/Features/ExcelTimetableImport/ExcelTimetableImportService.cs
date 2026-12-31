using CourseScheduling.Api.Common;
using CourseScheduling.Domain;
using CourseScheduling.Domain.Entities;
using CourseScheduling.Domain.Scheduling;
using CourseScheduling.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace CourseScheduling.Api.Features.ExcelTimetableImport;

public sealed class ExcelTimetableImportService(SchedulingDbContext db, CourseCodeFormat codeFormat)
{
    public async Task<ExcelInspectResultDto> InspectAsync(int termId, Stream fileStream, string fileName, CancellationToken ct)
    {
        var term = await db.Terms.AsNoTracking().Include(t => t.AcademicYear).FirstOrDefaultAsync(t => t.Id == termId, ct)
            ?? throw BusinessRuleException.NotFound("Term");
        var existingSessions = await db.Sessions.CountAsync(s => s.TermId == termId, ct);
        var sheets = ReadSheetsSafe(fileStream);
        var (coursesSheet, staffSheet) = ExcelTimetableParser.SuggestSheets(sheets);

        return new ExcelInspectResultDto(
            fileName,
            $"{term.Type} {term.AcademicYear.Label}",
            existingSessions > 0,
            existingSessions,
            sheets.Select(s => new ExcelSheetInfoDto(s.Name, s.MaxRow, s.MaxCol, s.Merges.Count)).ToList(),
            coursesSheet,
            staffSheet);
    }

    public async Task<ExcelImportPreviewDto> PreviewAsync(
        int termId,
        Stream fileStream,
        string fileName,
        string coursesSheetName,
        string staffSheetName,
        ExcelImportResolutions resolutions,
        CancellationToken ct)
    {
        var built = await BuildPlanAsync(termId, fileStream, fileName, coursesSheetName, staffSheetName, resolutions, ct);
        return built.Preview;
    }

    public async Task<ExcelImportCommitResultDto> CommitAsync(
        int termId,
        Stream fileStream,
        string fileName,
        string coursesSheetName,
        string staffSheetName,
        ExcelImportResolutions resolutions,
        CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.LockTermAsync(termId, ct);

        if (await db.Sessions.AnyAsync(s => s.TermId == termId, ct))
        {
            throw BusinessRuleException.Conflict("This term already has sessions on the timetable. Import is blocked to protect existing data.");
        }

        var built = await BuildPlanAsync(termId, fileStream, fileName, coursesSheetName, staffSheetName, resolutions, ct);
        if (!built.Preview.CanCommit)
        {
            var pending = built.Preview.Totals.PendingEntityDecisions + built.Preview.Totals.PendingCellDecisions;
            throw BusinessRuleException.Conflict(pending > 0
                ? $"Resolve all {pending} pending decision(s) before importing."
                : "This import cannot be committed because there are blocking issues.");
        }

        var term = built.Term;
        var roomsCreated = 0;
        var staffCreated = 0;
        var coursesCreated = 0;
        var groupsCreated = 0;
        var offeringsCreated = 0;
        var sessionsCreated = 0;
        var sessionsSkipped = built.Preview.Totals.SessionsSkipped;

        var roomIdMap = new Dictionary<string, int>(StringComparer.Ordinal);
        var staffIdMap = new Dictionary<string, int>(StringComparer.Ordinal);
        var courseIdMap = new Dictionary<string, int>(StringComparer.Ordinal);
        var groupIdMap = new Dictionary<string, int>(StringComparer.Ordinal);

        // 1. Create approved new Rooms (never modify existing)
        foreach (var (key, draft) in built.NewRooms)
        {
            if (draft.Type is not (RoomType.Lecture or RoomType.Lab))
            {
                throw new BusinessRuleException($"Room \"{draft.Code}\" requires a valid type (Lecture or Lab).");
            }

            var code = Text.Required(draft.Code, "Room code");
            var existing = await db.Rooms.FirstOrDefaultAsync(r => r.Code.ToLower() == code.ToLower(), ct);
            if (existing is not null)
            {
                roomIdMap[key] = existing.Id;
                continue;
            }

            var room = new Room { Code = code, Type = draft.Type, IsActive = true };
            db.Rooms.Add(room);
            await db.SaveChangesAsync(ct);
            roomIdMap[key] = room.Id;
            roomsCreated++;
        }

        // 2. Create approved new Staff
        foreach (var (key, draft) in built.NewStaff)
        {
            var fullName = Text.Required(draft.FullName, "Staff full name");
            var email = string.IsNullOrWhiteSpace(draft.Email) ? null : draft.Email.Trim().ToLowerInvariant();
            if (email is not null && await db.Staff.AnyAsync(s => s.Email == email, ct))
            {
                throw BusinessRuleException.Conflict($"Email \"{email}\" is already used by an existing staff member.");
            }

            var member = new StaffMember
            {
                FullName = fullName,
                Email = email,
                CurrentRole = draft.Role,
                EmploymentType = draft.EmploymentType,
                IsActive = true,
            };
            db.Staff.Add(member);
            await db.SaveChangesAsync(ct);
            staffIdMap[key] = member.Id;
            staffCreated++;
        }

        // 3. Create approved new Courses
        foreach (var (key, draft) in built.NewCourses)
        {
            var code = CourseCodeFormat.Normalize(Text.Required(draft.Code, "Course code"));
            if (!codeFormat.IsValid(code))
            {
                throw new BusinessRuleException($"Course code \"{code}\" is not valid (e.g. \"COS 203\").");
            }

            var name = Text.Required(draft.Name, "Course name");
            var existing = await db.Courses.FirstOrDefaultAsync(c => c.Code == code, ct);
            if (existing is not null)
            {
                courseIdMap[key] = existing.Id;
                continue;
            }

            TeachingComponents comps = CourseComponents.Default;
            if (draft.Components is { Count: > 0 } && CourseComponents.TryFromTypes(draft.Components, out var parsedComps, out _))
            {
                comps = parsedComps;
            }

            var course = new Course
            {
                Code = code,
                Name = name,
                LecturePeriods = Math.Clamp(draft.LecturePeriods, 1, 7),
                Components = comps,
                IsActive = true,
            };
            db.Courses.Add(course);
            await db.SaveChangesAsync(ct);
            courseIdMap[key] = course.Id;
            coursesCreated++;
        }

        // 4. Create approved / auto-resolved new Groups (reuse existing by normalized name + program + level + department)
        var existingYearGroups = await db.Groups
            .Where(g => g.AcademicYearId == term.AcademicYearId && !g.IsArchived)
            .ToListAsync(ct);

        foreach (var (key, draft) in built.NewGroups)
        {
            var name = Text.Required(draft.Name, "Group name");
            if (draft.Level is { } lvl && !SchedulingRules.IsValidLevel(lvl, term.Type))
            {
                throw new BusinessRuleException(lvl == SchedulingRules.NewcomersLevel
                    ? "Newcomers is only available in the Spring term."
                    : "Level must be 1, 2, 3 or 4.");
            }

            var normName = NormalizeGroupKey(name);
            var existingGroup = existingYearGroups.FirstOrDefault(g =>
                NormalizeGroupKey(g.Name) == normName
                && g.ProgramId == draft.ProgramId
                && g.Level == draft.Level
                && g.SectionId == draft.SectionId);
            if (existingGroup is not null)
            {
                groupIdMap[key] = existingGroup.Id;
                continue;
            }

            var group = new StudentGroup
            {
                AcademicYearId = term.AcademicYearId,
                Name = name,
                ProgramId = draft.ProgramId,
                Level = draft.Level,
                SectionId = draft.SectionId,
                StudentCount = draft.StudentCount is > 0 ? draft.StudentCount : null,
                IsArchived = false,
            };
            db.Groups.Add(group);
            await db.SaveChangesAsync(ct);
            existingYearGroups.Add(group);
            groupIdMap[key] = group.Id;
            groupsCreated++;
        }

        // Resolve final IDs for linked + newly created items (negative temp IDs from preview belong to staged items)
        int? ResolveRoom(string key, int? existingId) => existingId is > 0 ? existingId : (roomIdMap.TryGetValue(key, out var id) ? id : null);
        int? ResolveCourse(string key, int? existingId) => existingId is > 0 ? existingId : (courseIdMap.TryGetValue(key, out var id) ? id : null);
        int? ResolveStaff(string key, int? existingId) => existingId is > 0 ? existingId : (staffIdMap.TryGetValue(key, out var id) ? id : null);
        int? ResolveGroup(string key, int? existingId) => existingId is > 0 ? existingId : (groupIdMap.TryGetValue(key, out var id) ? id : null);

        var staffLookup = await db.Staff.AsNoTracking().ToDictionaryAsync(s => s.Id, ct);
        var offeringsByCourse = await db.Offerings
            .Include(o => o.Staff)
            .Include(o => o.Audiences)
            .Where(o => o.TermId == termId)
            .ToDictionaryAsync(o => o.CourseId, ct);

        // 5. Create Offerings (only if missing), OfferingStaff (only if missing), and Sessions
        foreach (var s in built.PlanSessions.Where(x => x.WillImport && x.Type is not null))
        {
            var courseId = ResolveCourse(s.CourseKey, s.CourseId)
                ?? throw new BusinessRuleException($"Course missing for cell {s.CellAddress}.");
            var roomId = s.IsOnline ? null : ResolveRoom(s.RoomKey, s.RoomId);
            if (!s.IsOnline && roomId is null)
            {
                throw new BusinessRuleException($"Room missing for cell {s.CellAddress}.");
            }

            if (!offeringsByCourse.TryGetValue(courseId, out var offering))
            {
                offering = new CourseOffering { TermId = termId, CourseId = courseId };
                db.Offerings.Add(offering);
                await db.SaveChangesAsync(ct);
                offeringsByCourse[courseId] = offering;
                offeringsCreated++;
            }

            // Attach all selected audiences (program/level/department) to the shared offering without duplicating or removing existing ones
            if (s.SelectedScopes is { Count: > 0 })
            {
                var addedAudience = false;
                foreach (var sc in s.SelectedScopes)
                {
                    var already = offering.Audiences.Any(a =>
                        a.ProgramId == sc.ProgramId
                        && a.Level == sc.Level
                        && a.SectionId == sc.SectionId);
                    if (!already)
                    {
                        var aud = new OfferingAudience
                        {
                            OfferingId = offering.Id,
                            ProgramId = sc.ProgramId,
                            Level = sc.Level,
                            SectionId = sc.SectionId,
                        };
                        db.OfferingAudiences.Add(aud);
                        offering.Audiences.Add(aud);
                        addedAudience = true;
                    }
                }
                if (addedAudience)
                {
                    await db.SaveChangesAsync(ct);
                }
            }

            var session = new Session
            {
                TermId = termId,
                OfferingId = offering.Id,
                Type = s.Type!.Value,
                IsOnline = s.IsOnline,
                Day = s.Day,
                StartPeriod = s.StartPeriod,
                PeriodCount = s.PeriodCount,
                RoomId = roomId,
                RoomStatus = RoomAssignment.Confirmed,
            };

            var seenGroups = new HashSet<int>();
            foreach (var gRef in s.Groups)
            {
                var gId = ResolveGroup(gRef.Key, gRef.ExistingId);
                if (gId is { } id && seenGroups.Add(id))
                {
                    session.Groups.Add(new SessionGroup { GroupId = id, Participation = Participation.Whole });
                }
            }

            var seenStaff = new HashSet<int>();
            foreach (var stRef in s.Staff)
            {
                var staffId = ResolveStaff(stRef.Key, stRef.ExistingId);
                if (staffId is not { } id || !seenStaff.Add(id)) continue;

                var member = staffLookup[id];
                var os = offering.Staff.FirstOrDefault(x => x.StaffMemberId == id);
                if (os is null)
                {
                    var comps = member.CurrentRole == StaffRole.Doctor
                        ? TeachingComponents.Lecture
                        : (s.Type == SessionType.Lab ? TeachingComponents.Lab : TeachingComponents.Tutorial);
                    os = new OfferingStaff
                    {
                        OfferingId = offering.Id,
                        StaffMemberId = id,
                        RoleAtAssignment = member.CurrentRole,
                        IsPrimaryDoctor = false,
                        Components = comps,
                    };
                    db.OfferingStaff.Add(os);
                    await db.SaveChangesAsync(ct);
                    offering.Staff.Add(os);
                }

                session.Staff.Add(new SessionStaff { OfferingStaffId = os.Id });
            }

            db.Sessions.Add(session);
            sessionsCreated++;
        }

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        return new ExcelImportCommitResultDto(
            roomsCreated, staffCreated, coursesCreated, groupsCreated,
            offeringsCreated, sessionsCreated, sessionsSkipped, built.Preview.Totals.WithWarnings);
    }

    private sealed record EntityRef(string Key, int? ExistingId, string Display);

    private sealed record PlanSession(
        string Key,
        string CellAddress,
        TeachingDay Day,
        int StartPeriod,
        int PeriodCount,
        bool IsOnline,
        string RoomKey,
        int? RoomId,
        string RoomDisplay,
        string CourseKey,
        int? CourseId,
        string CourseCode,
        string CourseName,
        SessionType? Type,
        IReadOnlyList<EntityRef> Groups,
        IReadOnlyList<EntityRef> Staff,
        bool StaffTba,
        bool WholeLevel,
        bool WillImport,
        string? SkipReason,
        IReadOnlyList<GroupScopeChoice>? SelectedScopes = null);

    private sealed record BuiltPlan(
        Term Term,
        ExcelImportPreviewDto Preview,
        List<PlanSession> PlanSessions,
        Dictionary<string, NewRoomDraft> NewRooms,
        Dictionary<string, NewStaffDraft> NewStaff,
        Dictionary<string, NewCourseDraft> NewCourses,
        Dictionary<string, NewGroupDraft> NewGroups);

    private async Task<BuiltPlan> BuildPlanAsync(
        int termId,
        Stream fileStream,
        string fileName,
        string coursesSheetName,
        string staffSheetName,
        ExcelImportResolutions resolutions,
        CancellationToken ct)
    {
        var term = await db.Terms.AsNoTracking().Include(t => t.AcademicYear).FirstOrDefaultAsync(t => t.Id == termId, ct)
            ?? throw BusinessRuleException.NotFound("Term");
        var existingSessionCount = await db.Sessions.CountAsync(s => s.TermId == termId, ct);

        var sheets = ReadSheetsSafe(fileStream);
        var coursesSheet = sheets.FirstOrDefault(s => s.Name == coursesSheetName)
            ?? throw new BusinessRuleException($"Sheet \"{coursesSheetName}\" was not found in the uploaded file.");
        var staffSheet = sheets.FirstOrDefault(s => s.Name == staffSheetName)
            ?? throw new BusinessRuleException($"Sheet \"{staffSheetName}\" was not found in the uploaded file.");
        if (coursesSheet.Name == staffSheet.Name)
        {
            throw new BusinessRuleException("Choose two different sheets for courses and staff.");
        }

        var parsed = ExcelTimetableParser.Parse(coursesSheet, staffSheet);

        var rooms = await db.Rooms.AsNoTracking().ToListAsync(ct);
        var staffList = await db.Staff.AsNoTracking().ToListAsync(ct);
        var courses = await db.Courses.AsNoTracking().ToListAsync(ct);
        var groups = await db.Groups.AsNoTracking()
            .Include(g => g.Program)
            .Include(g => g.Section)
            .Where(g => g.AcademicYearId == term.AcademicYearId)
            .ToListAsync(ct);
        var programs = await db.Programs.AsNoTracking()
            .OrderBy(p => p.Name)
            .ToListAsync(ct);
        var programMap = programs.ToDictionary(p => p.Id);
        var yearSections = await db.Sections.AsNoTracking()
            .Where(s => s.AcademicYearId == term.AcademicYearId)
            .OrderBy(s => s.Name)
            .ToListAsync(ct);
        var yearSectionMap = yearSections.ToDictionary(s => s.Id);
        var offeringAudiences = await db.Offerings.AsNoTracking()
            .Include(o => o.Term).ThenInclude(t => t.AcademicYear)
            .Include(o => o.Audiences).ThenInclude(a => a.Section)
            .Where(o => o.Audiences.Any())
            .ToListAsync(ct);

        var validLevels = term.Type == TermType.Spring
            ? new[] { SchedulingRules.NewcomersLevel, 1, 2, 3, 4 }
            : [1, 2, 3, 4];

        string FormatScopeLabel(int programId, int level, int? sectionId)
        {
            var progName = programMap.TryGetValue(programId, out var p) ? p.Name : $"Program #{programId}";
            var lvlLabel = level == SchedulingRules.NewcomersLevel ? "Newcomers" : $"Level {level}";
            if (sectionId is { } sid && yearSectionMap.TryGetValue(sid, out var sec))
            {
                return $"{progName} · {lvlLabel} · {sec.Name}";
            }
            return $"{progName} · {lvlLabel}";
        }

        var allScopeOptions = new List<ExcelGroupScopeOptionDto>();
        foreach (var p in programs.Where(x => x.IsActive))
        {
            foreach (var lvl in validLevels)
            {
                var secs = yearSections.Where(s => s.ProgramId == p.Id && s.Level == lvl).ToList();
                if (secs.Count > 0)
                {
                    foreach (var sec in secs)
                    {
                        allScopeOptions.Add(new ExcelGroupScopeOptionDto(p.Id, lvl, sec.Id, FormatScopeLabel(p.Id, lvl, sec.Id)));
                    }
                }
                else
                {
                    allScopeOptions.Add(new ExcelGroupScopeOptionDto(p.Id, lvl, null, FormatScopeLabel(p.Id, lvl, null)));
                }
            }
        }

        var allHistoricalGroups = await db.Groups.AsNoTracking()
            .Include(g => g.Section)
            .Where(g => !g.IsArchived && g.ProgramId != null && g.Level != null)
            .ToListAsync(ct);

        IReadOnlyList<GroupScopeChoice> ResolveCourseScopes(int courseId)
        {
            var forCourse = offeringAudiences.Where(o => o.CourseId == courseId).ToList();
            if (forCourse.Count == 0) return [];

            var source = forCourse.Where(o => o.TermId == termId).ToList();
            if (source.Count == 0)
            {
                source = forCourse.Where(o => o.Term.AcademicYearId == term.AcademicYearId).ToList();
            }
            if (source.Count == 0)
            {
                var bestTerm = forCourse
                    .OrderByDescending(o => o.Term.Type == term.Type)
                    .ThenByDescending(o => o.Term.AcademicYear.StartYear)
                    .ThenByDescending(o => o.TermId)
                    .First();
                source = [bestTerm];
            }

            var scopes = new HashSet<GroupScopeChoice>();
            foreach (var off in source)
            {
                var sameYear = off.Term.AcademicYearId == term.AcademicYearId;
                foreach (var a in off.Audiences)
                {
                    var lvl = a.Section?.Level ?? a.Level;
                    if (lvl is null || !SchedulingRules.IsValidLevel(lvl.Value, term.Type)) continue;

                    if (a.ProgramId is not { } pid || !programMap.ContainsKey(pid))
                    {
                        foreach (var p in programs.Where(x => x.IsActive))
                        {
                            var secs = yearSections.Where(s => s.ProgramId == p.Id && s.Level == lvl.Value).ToList();
                            if (secs.Count > 0)
                            {
                                foreach (var sec in secs) scopes.Add(new GroupScopeChoice(p.Id, lvl.Value, sec.Id));
                            }
                            else
                            {
                                scopes.Add(new GroupScopeChoice(p.Id, lvl.Value, null));
                            }
                        }
                        continue;
                    }

                    var levelSections = yearSections.Where(s => s.ProgramId == pid && s.Level == lvl.Value).ToList();
                    if (a.SectionId is { } sid)
                    {
                        if (sameYear && yearSectionMap.ContainsKey(sid))
                        {
                            scopes.Add(new GroupScopeChoice(pid, lvl.Value, sid));
                        }
                        else if (a.Section is not null)
                        {
                            var secKey = ExcelTimetableMatcher.TrivialKey(a.Section.Name);
                            var matchedSec = levelSections.FirstOrDefault(s => ExcelTimetableMatcher.TrivialKey(s.Name) == secKey);
                            if (matchedSec is not null)
                            {
                                scopes.Add(new GroupScopeChoice(pid, lvl.Value, matchedSec.Id));
                            }
                            else if (levelSections.Count > 0)
                            {
                                foreach (var sec in levelSections) scopes.Add(new GroupScopeChoice(pid, lvl.Value, sec.Id));
                            }
                            else
                            {
                                scopes.Add(new GroupScopeChoice(pid, lvl.Value, null));
                            }
                        }
                    }
                    else
                    {
                        if (levelSections.Count > 0)
                        {
                            foreach (var sec in levelSections) scopes.Add(new GroupScopeChoice(pid, lvl.Value, sec.Id));
                        }
                        else
                        {
                            scopes.Add(new GroupScopeChoice(pid, lvl.Value, null));
                        }
                    }
                }
            }

            return scopes
                .OrderBy(sc => FormatScopeLabel(sc.ProgramId, sc.Level, sc.SectionId), StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        bool IsValidScope(GroupScopeChoice picked) =>
            programMap.ContainsKey(picked.ProgramId)
            && SchedulingRules.IsValidLevel(picked.Level, term.Type)
            && (picked.SectionId is null || yearSectionMap.TryGetValue(picked.SectionId.Value, out var pickedSec) && pickedSec.ProgramId == picked.ProgramId && pickedSec.Level == picked.Level);

        string GroupNamingFamily(string normName)
        {
            if (normName.Length == 1 && char.IsLetter(normName[0])) return "single-letter";
            var letters = new string(normName.TakeWhile(char.IsLetter).ToArray());
            var digits = new string(normName.SkipWhile(char.IsLetter).ToArray());
            if (letters.Length > 0 && digits.Length > 0 && digits.All(char.IsDigit)) return $"prefix:{letters}";
            return $"exact:{normName}";
        }

        // Pre-scan single-scope courses in this workbook so shared-course missing groups (e.g. G1/G2 vs A..N)
        // attach to the right scope regardless of row order in the Excel grid.
        var sheetScopeFamilies = new Dictionary<GroupScopeChoice, HashSet<string>>();
        foreach (var s in parsed.Slots)
        {
            if (s.Course.RawGroups.Count == 0) continue;
            var cm = ExcelTimetableMatcher.MatchCourse(s.Course, courses);
            if (cm.Status != "exact" || cm.MatchedId is not { } scid) continue;
            var scList = ResolveCourseScopes(scid);
            if (scList.Count != 1) continue;
            if (!sheetScopeFamilies.TryGetValue(scList[0], out var fams))
            {
                fams = new HashSet<string>(StringComparer.Ordinal);
                sheetScopeFamilies[scList[0]] = fams;
            }
            foreach (var rg in s.Course.RawGroups)
            {
                fams.Add(GroupNamingFamily(NormalizeGroupKey(rg.Trim())));
            }
        }

        bool ScopeMatchesGroupFamily(GroupScopeChoice sc, string family, IReadOnlyDictionary<string, NewGroupDraft> stagedNew)
        {
            if (sheetScopeFamilies.TryGetValue(sc, out var fams) && fams.Contains(family)) return true;

            // Check current year's existing groups first
            var currentNames = groups
                .Where(g => !g.IsArchived && g.ProgramId == sc.ProgramId && g.Level == sc.Level && g.SectionId == sc.SectionId)
                .Select(g => NormalizeGroupKey(g.Name))
                .ToList();
            if (currentNames.Any(n => GroupNamingFamily(n) == family)) return true;

            // Check groups already staged for this scope in the current import
            if (stagedNew.Values.Any(ng => ng.ProgramId == sc.ProgramId && ng.Level == sc.Level && ng.SectionId == sc.SectionId && GroupNamingFamily(NormalizeGroupKey(ng.Name)) == family))
            {
                return true;
            }

            // Fall back to naming patterns from other years for the same program + level
            var secName = sc.SectionId is { } sid && yearSectionMap.TryGetValue(sid, out var s) ? ExcelTimetableMatcher.TrivialKey(s.Name) : null;
            return allHistoricalGroups
                .Where(g => g.ProgramId == sc.ProgramId && g.Level == sc.Level)
                .Where(g => secName is null
                    ? g.SectionId is null
                    : g.Section is not null && ExcelTimetableMatcher.TrivialKey(g.Section.Name) == secName)
                .Any(g => GroupNamingFamily(NormalizeGroupKey(g.Name)) == family);
        }

        var entityRes = (resolutions.Entities ?? [])
            .GroupBy(r => $"{r.Kind}:{r.Key}", StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Last(), StringComparer.Ordinal);
        var cellDec = (resolutions.Decisions ?? [])
            .GroupBy(d => $"{d.Kind}:{d.Key}", StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Last().Choice, StringComparer.Ordinal);

        var entityIssues = new Dictionary<string, (string Kind, string Key, string Raw, List<string> Cells, string Status, IReadOnlyList<ExcelMatchCandidateDto> Candidates, bool Resolved, string? Summary, bool RequiresGroupScope, IReadOnlyList<ExcelGroupScopeOptionDto>? ScopeOptions, bool IsSharedDefault, IReadOnlyList<GroupScopeChoice>? SelectedScopes)>(StringComparer.Ordinal);
        var courseScopeGroupsSeen = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        var plannedGroups = new Dictionary<string, (string Name, int ProgramId, int Level, int? SectionId, HashSet<string> Courses)>(StringComparer.Ordinal);
        var autoMatched = new Dictionary<string, (string Kind, string Key, string Raw, string MatchedLabel, HashSet<string> Cells)>(StringComparer.Ordinal);
        var newRooms = new Dictionary<string, NewRoomDraft>(StringComparer.Ordinal);
        var newStaff = new Dictionary<string, NewStaffDraft>(StringComparer.Ordinal);
        var newCourses = new Dictionary<string, NewCourseDraft>(StringComparer.Ordinal);
        var newGroups = new Dictionary<string, NewGroupDraft>(StringComparer.Ordinal);

        void TrackAutoMatch(string kind, string key, string raw, string matchedLabel, string cell)
        {
            var id = $"{kind}:{key}";
            if (!autoMatched.TryGetValue(id, out var existing))
            {
                autoMatched[id] = (kind, key, raw, matchedLabel, [cell]);
            }
            else
            {
                existing.Cells.Add(cell);
            }
        }

        void TrackIssue(string kind, string key, string raw, string cell, string status, IReadOnlyList<ExcelMatchCandidateDto> candidates, bool resolved, string? summary, bool requiresGroupScope = false, IReadOnlyList<ExcelGroupScopeOptionDto>? scopeOptions = null, bool isSharedDefault = false, IReadOnlyList<GroupScopeChoice>? selectedScopes = null)
        {
            var id = $"{kind}:{key}";
            if (!entityIssues.TryGetValue(id, out var existing))
            {
                entityIssues[id] = (kind, key, raw, [cell], status, candidates, resolved, summary, requiresGroupScope, scopeOptions, isSharedDefault, selectedScopes);
            }
            else if (!existing.Cells.Contains(cell))
            {
                existing.Cells.Add(cell);
            }
        }

        // Virtual negative IDs for staged new items so ConflictEngine checks clashes among new items too
        var nextTempId = -1;
        var tempRoomIds = new Dictionary<string, int>(StringComparer.Ordinal);
        var tempStaffIds = new Dictionary<string, int>(StringComparer.Ordinal);
        var tempGroupIds = new Dictionary<string, int>(StringComparer.Ordinal);
        var virtualRooms = rooms.ToDictionary(r => r.Id, r => new RoomFacts(r.Id, r.Code, r.Type, r.IsActive));
        var virtualStaff = staffList.ToDictionary(s => s.Id, s => new StaffFacts(s.Id, s.FullName, s.IsActive, s.EmploymentType));
        var virtualGroups = groups.ToDictionary(g => g.Id, g => new GroupFacts(g.Id, $"{g.Name} · {g.Program?.Name ?? "Unassigned"}", g.AcademicYearId, g.StudentCount, g.IsArchived, g.ProgramId, g.Level));
        var staffRoles = staffList.ToDictionary(s => s.Id, s => s.CurrentRole);
        var courseMap = courses.ToDictionary(c => c.Id);
        var roomMap = rooms.ToDictionary(r => r.Id);

        // Adjacent identical non-merged slots detection
        var cellDecisions = new List<ExcelCellDecisionDto>();
        var mergedDropKeys = new HashSet<string>(StringComparer.Ordinal);
        var mergedSpanOverrides = new Dictionary<string, (int PeriodCount, string CellAddr)>(StringComparer.Ordinal);

        var byRowDay = parsed.Slots
            .Where(s => !s.IsLineCountMismatch)
            .GroupBy(s => (s.Row, s.Day))
            .ToList();

        foreach (var grp in byRowDay)
        {
            var ordered = grp.OrderBy(s => s.StartPeriod).ToList();
            for (var i = 0; i < ordered.Count - 1; i++)
            {
                var a = ordered[i];
                var b = ordered[i + 1];
                if (a.StartPeriod + a.PeriodCount != b.StartPeriod) continue;
                if (a.RawCourseLine.Equals(b.RawCourseLine, StringComparison.OrdinalIgnoreCase)
                    && a.RawStaffLine.Equals(b.RawStaffLine, StringComparison.OrdinalIgnoreCase))
                {
                    var key = $"{a.Key}+{b.Key}";
                    cellDec.TryGetValue($"adjacentMerge:{key}", out var rawChoice);
                    var choice = rawChoice is "merge" or "separate" ? rawChoice : "merge";
                    cellDecisions.Add(new ExcelCellDecisionDto(
                        "adjacentMerge",
                        key,
                        $"Merge adjacent identical cells ({a.RoomCode})",
                        $"{a.Day} P{a.StartPeriod}–P{a.StartPeriod + a.PeriodCount - 1} and P{b.StartPeriod}–P{b.StartPeriod + b.PeriodCount - 1} both contain \"{a.RawCourseLine}\". Auto-merged; change if needed.",
                        [a.CellAddress, b.CellAddress],
                        "merge",
                        [
                            new("merge", $"Merge into 1 session (P{a.StartPeriod}–P{b.StartPeriod + b.PeriodCount - 1})"),
                            new("separate", "Keep as 2 separate sessions"),
                        ],
                        true,
                        choice));

                    if (choice == "merge")
                    {
                        mergedDropKeys.Add(b.Key);
                        mergedSpanOverrides[a.Key] = (a.PeriodCount + b.PeriodCount, $"{a.CellAddress} + {b.CellAddress}");
                        i++; // skip paired b
                    }
                }
            }
        }

        var planSessions = new List<PlanSession>();
        foreach (var slot in parsed.Slots)
        {
            if (mergedDropKeys.Contains(slot.Key)) continue;

            var periodCount = slot.PeriodCount;
            var cellAddress = slot.CellAddress;
            if (mergedSpanOverrides.TryGetValue(slot.Key, out var ov))
            {
                periodCount = ov.PeriodCount;
                cellAddress = ov.CellAddr;
            }

            var willImport = true;
            string? skipReason = null;

            // Line-count mismatch -> default to importing course with Staff TBA (non-blocking, overridable)
            if (slot.IsLineCountMismatch)
            {
                cellDec.TryGetValue($"linePair:{slot.Key}", out var rawPairChoice);
                var pairChoice = rawPairChoice is "skip" or "leaveTba" ? rawPairChoice : "leaveTba";
                cellDecisions.Add(new ExcelCellDecisionDto(
                    "linePair",
                    slot.Key,
                    $"Mismatched course/staff lines at {slot.CellAddress}",
                    $"{slot.LineMismatchNote ?? "Course and staff line counts differ."} Auto-set to Staff TBA; change if needed.",
                    [slot.CellAddress],
                    "leaveTba",
                    [
                        new("leaveTba", "Import course with Staff TBA"),
                        new("skip", "Skip this session"),
                    ],
                    true,
                    pairChoice));
                if (pairChoice == "skip")
                {
                    willImport = false;
                    skipReason = "Skipped due to mismatched lines.";
                }
            }

            // Room resolution
            var roomKey = ExcelTimetableMatcher.TrivialKey(slot.RoomCode).Replace(" ", "");
            int? resolvedRoomId = null;
            var roomDisplay = slot.IsOnline ? "Online" : slot.RoomCode;
            RoomType? knownRoomType = null;

            if (!slot.IsOnline)
            {
                var rMatch = ExcelTimetableMatcher.MatchRoom(slot.RoomCode, rooms);
                if (rMatch.Status == "exact" && rMatch.MatchedId is { } rid)
                {
                    resolvedRoomId = rid;
                    roomDisplay = roomMap[rid].Code;
                    knownRoomType = roomMap[rid].Type;
                    TrackAutoMatch("room", roomKey, slot.RoomCode, $"{roomMap[rid].Code} ({roomMap[rid].Type})", cellAddress);
                }
                else if (entityRes.TryGetValue($"room:{roomKey}", out var rRes))
                {
                    if (rRes.Action == "link" && rRes.ExistingId is { } lid && roomMap.TryGetValue(lid, out var linkedRoom))
                    {
                        resolvedRoomId = lid;
                        roomDisplay = linkedRoom.Code;
                        knownRoomType = linkedRoom.Type;
                        TrackIssue("room", roomKey, slot.RoomCode, cellAddress, "unknown", [], true, $"Linked to {linkedRoom.Code}");
                    }
                    else if (rRes.Action == "create" && rRes.NewRoom is { } nr && nr.Type is RoomType.Lecture or RoomType.Lab)
                    {
                        newRooms[roomKey] = nr;
                        if (!tempRoomIds.TryGetValue(roomKey, out var tid))
                        {
                            tid = nextTempId--;
                            tempRoomIds[roomKey] = tid;
                            virtualRooms[tid] = new RoomFacts(tid, nr.Code, nr.Type, true);
                        }
                        resolvedRoomId = tid;
                        roomDisplay = $"{nr.Code} (new)";
                        knownRoomType = nr.Type;
                        TrackIssue("room", roomKey, slot.RoomCode, cellAddress, "unknown", [], true, $"New {nr.Type} room: {nr.Code}");
                    }
                    else if (rRes.Action == "skip")
                    {
                        willImport = false;
                        skipReason = $"Room \"{slot.RoomCode}\" skipped.";
                        TrackIssue("room", roomKey, slot.RoomCode, cellAddress, "unknown", [], true, "Skipped");
                    }
                    else
                    {
                        TrackIssue("room", roomKey, slot.RoomCode, cellAddress, "unknown", [], false, null);
                    }
                }
                else
                {
                    TrackIssue("room", roomKey, slot.RoomCode, cellAddress, "unknown", [], false, null);
                }
            }

            // Course resolution
            var courseKey = !string.IsNullOrEmpty(slot.Course.NormalizedCodeKey)
                ? slot.Course.NormalizedCodeKey.ToLowerInvariant()
                : ExcelTimetableMatcher.TrivialKey(slot.Course.RawName);
            if (string.IsNullOrEmpty(courseKey)) courseKey = ExcelTimetableMatcher.TrivialKey(slot.RawCourseLine);
            int? resolvedCourseId = null;
            var courseCodeDisplay = slot.Course.ExtractedCode ?? "(no code)";
            var courseNameDisplay = slot.Course.RawName.Length > 0 ? slot.Course.RawName : slot.RawCourseLine;

            var cMatch = ExcelTimetableMatcher.MatchCourse(slot.Course, courses);
            if (cMatch.Status == "exact" && cMatch.MatchedId is { } cid)
            {
                resolvedCourseId = cid;
                courseCodeDisplay = courseMap[cid].Code;
                courseNameDisplay = courseMap[cid].Name;
                TrackAutoMatch("course", courseKey, slot.RawCourseLine, $"{courseMap[cid].Code} — {courseMap[cid].Name}", cellAddress);
            }
            else if (entityRes.TryGetValue($"course:{courseKey}", out var cRes))
            {
                if (cRes.Action == "link" && cRes.ExistingId is { } lid && courseMap.TryGetValue(lid, out var lc))
                {
                    resolvedCourseId = lid;
                    courseCodeDisplay = lc.Code;
                    courseNameDisplay = lc.Name;
                    TrackIssue("course", courseKey, slot.RawCourseLine, cellAddress, cMatch.Status, cMatch.Candidates, true, $"Linked to {lc.Code}");
                }
                else if (cRes.Action == "create" && cRes.NewCourse is { } nc && !string.IsNullOrWhiteSpace(nc.Code) && !string.IsNullOrWhiteSpace(nc.Name))
                {
                    newCourses[courseKey] = nc;
                    courseCodeDisplay = nc.Code;
                    courseNameDisplay = $"{nc.Name} (new)";
                    TrackIssue("course", courseKey, slot.RawCourseLine, cellAddress, cMatch.Status, cMatch.Candidates, true, $"New course: {nc.Code}");
                }
                else if (cRes.Action == "skip")
                {
                    willImport = false;
                    skipReason = $"Course \"{slot.RawCourseLine}\" skipped.";
                    TrackIssue("course", courseKey, slot.RawCourseLine, cellAddress, cMatch.Status, cMatch.Candidates, true, "Skipped");
                }
                else
                {
                    TrackIssue("course", courseKey, slot.RawCourseLine, cellAddress, cMatch.Status, cMatch.Candidates, false, null);
                }
            }
            else
            {
                TrackIssue("course", courseKey, slot.RawCourseLine, cellAddress, cMatch.Status, cMatch.Candidates, false, null);
            }

            // Session type (explicit tag OR automatic logical default:
            // 1 period -> Tutorial/Section; 2+ periods in a Lab room -> Lab; otherwise -> Lecture).
            // Never blocks Confirm; still listed as resolved so the user can override it if needed.
            SessionType? sessionType = slot.Course.ExplicitType;
            if (sessionType is null && willImport)
            {
                var suggested = periodCount == 1
                    ? SessionType.Tutorial
                    : knownRoomType == RoomType.Lab
                        ? SessionType.Lab
                        : SessionType.Lecture;
                cellDec.TryGetValue($"sessionType:{slot.Key}", out var chosenType);
                var parsedType = Enum.TryParse<SessionType>(chosenType, ignoreCase: true, out var tVal) ? tVal : (SessionType?)null;
                var effectiveType = parsedType ?? suggested;
                var periodWord = periodCount == 1 ? "1 period" : $"{periodCount} periods";
                cellDecisions.Add(new ExcelCellDecisionDto(
                    "sessionType",
                    slot.Key,
                    $"Session type for {courseCodeDisplay} ({slot.Day} P{slot.StartPeriod})",
                    $"Auto-selected {effectiveType} ({periodWord}, room: {roomDisplay}). Change if needed.",
                    [cellAddress],
                    suggested.ToString(),
                    [
                        new("Lecture", "Lecture"),
                        new("Tutorial", "Tutorial / Section"),
                        new("Lab", "Lab"),
                    ],
                    true,
                    effectiveType.ToString()));
                sessionType = effectiveType;
            }

            // Group resolution (shared courses with 2+ scopes select ALL scopes by default, never blocking Confirm)
            var groupRefs = new List<EntityRef>();
            var wholeLevel = false;
            var sessionSelectedScopes = resolvedCourseId is { } cidDefaultScope
                ? ResolveCourseScopes(cidDefaultScope)
                : [];
            var scopeKeyForSession = resolvedCourseId is { } cidKeyCheck ? $"id:{cidKeyCheck}" : $"course:{courseKey}";
            if (entityRes.TryGetValue($"group:{scopeKeyForSession}", out var sessionScopeOverride) && sessionScopeOverride.Action == "scope")
            {
                var overrideList = sessionScopeOverride.GroupScopes is { Count: > 0 }
                    ? sessionScopeOverride.GroupScopes.Where(IsValidScope).Distinct().ToList()
                    : sessionScopeOverride.GroupScope is { } one && IsValidScope(one) ? [one] : [];
                if (overrideList.Count > 0)
                {
                    sessionSelectedScopes = overrideList;
                }
            }

            if (slot.Course.RawGroups.Count == 0 && willImport)
            {
                cellDec.TryGetValue($"noGroup:{slot.Key}", out var rawNgChoice);
                var ngChoice = rawNgChoice is "wholeLevel" or "skip" ? rawNgChoice : "wholeLevel";
                cellDecisions.Add(new ExcelCellDecisionDto(
                    "noGroup",
                    slot.Key,
                    $"No group listed for {courseCodeDisplay} ({slot.Day} P{slot.StartPeriod})",
                    $"Cell {cellAddress} does not specify any group. Auto-set to Whole level; change if needed.",
                    [cellAddress],
                    "wholeLevel",
                    [
                        new("wholeLevel", "Whole level (no specific group)"),
                        new("skip", "Skip this session"),
                    ],
                    true,
                    ngChoice));
                if (ngChoice == "wholeLevel") wholeLevel = true;
                else if (ngChoice == "skip")
                {
                    willImport = false;
                    skipReason = "Skipped (no group specified).";
                }
            }
            else if (willImport)
            {
                // Shared courses (2+ scopes) are normal: select ALL scopes by default, don't count as "left", don't block Confirm.
                // Groups attach under each selected scope where they belong; missing ones are created ONLY on final Confirm.
                var scopeKey = scopeKeyForSession;
                var hasCourseReady = resolvedCourseId is not null || newCourses.ContainsKey(courseKey);

                if (hasCourseReady)
                {
                    if (!courseScopeGroupsSeen.TryGetValue(scopeKey, out var seenGroupNames))
                    {
                        seenGroupNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                        courseScopeGroupsSeen[scopeKey] = seenGroupNames;
                    }
                    foreach (var rg in slot.Course.RawGroups) seenGroupNames.Add(rg.Trim());

                    var defaultScopes = resolvedCourseId is { } cidForScope ? ResolveCourseScopes(cidForScope) : [];
                    var defaultScopeOptions = defaultScopes
                        .Select(sc => new ExcelGroupScopeOptionDto(sc.ProgramId, sc.Level, sc.SectionId, FormatScopeLabel(sc.ProgramId, sc.Level, sc.SectionId)))
                        .ToList();

                    IReadOnlyList<GroupScopeChoice> activeScopes = [];
                    var skippedScope = false;

                    if (entityRes.TryGetValue($"group:{scopeKey}", out var gsRes))
                    {
                        if (gsRes.Action == "scope")
                        {
                            var pickedList = gsRes.GroupScopes is { Count: > 0 }
                                ? gsRes.GroupScopes.Where(IsValidScope).Distinct().ToList()
                                : gsRes.GroupScope is { } one && IsValidScope(one) ? [one] : [];
                            if (pickedList.Count > 0)
                            {
                                activeScopes = pickedList;
                                sessionSelectedScopes = activeScopes;
                                TrackIssue(
                                    "group",
                                    scopeKey,
                                    $"{courseCodeDisplay} — {courseNameDisplay}",
                                    cellAddress,
                                    defaultScopes.Count > 1 ? "shared" : "resolved",
                                    [],
                                    true,
                                    string.Join(", ", activeScopes.Select(s => FormatScopeLabel(s.ProgramId, s.Level, s.SectionId))),
                                    true,
                                    defaultScopeOptions.Count > 0 ? defaultScopeOptions : null,
                                    defaultScopes.Count > 1,
                                    activeScopes);
                            }
                        }
                        else if (gsRes.Action == "skip")
                        {
                            skippedScope = true;
                            TrackIssue(
                                "group",
                                scopeKey,
                                $"{courseCodeDisplay} — {courseNameDisplay}",
                                cellAddress,
                                "unknown",
                                [],
                                true,
                                "Groups omitted",
                                true,
                                defaultScopeOptions.Count > 0 ? defaultScopeOptions : null,
                                false,
                                []);
                        }
                    }

                    if (activeScopes.Count == 0 && !skippedScope)
                    {
                        if (defaultScopes.Count == 1)
                        {
                            activeScopes = defaultScopes;
                            sessionSelectedScopes = activeScopes;
                        }
                        else if (defaultScopes.Count > 1)
                        {
                            // Shared course: normal! All scopes selected by default, non-blocking, not counted as "left"
                            activeScopes = defaultScopes;
                            sessionSelectedScopes = activeScopes;
                            TrackIssue(
                                "group",
                                scopeKey,
                                $"{courseCodeDisplay} — {courseNameDisplay}",
                                cellAddress,
                                "shared",
                                [],
                                true,
                                string.Join(", ", activeScopes.Select(s => FormatScopeLabel(s.ProgramId, s.Level, s.SectionId))),
                                true,
                                defaultScopeOptions,
                                true,
                                activeScopes);
                        }
                    }

                    if (activeScopes.Count > 0)
                    {
                        var addedGroupKeys = new HashSet<string>(StringComparer.Ordinal);
                        foreach (var rawGroup in slot.Course.RawGroups)
                        {
                            var cleanName = rawGroup.Trim();
                            var gNorm = NormalizeGroupKey(cleanName);

                            // 1. Attach any existing groups in the selected scopes that match this group name
                            var matchedExisting = groups
                                .Where(g => !g.IsArchived
                                    && NormalizeGroupKey(g.Name) == gNorm
                                    && activeScopes.Any(sc => g.ProgramId == sc.ProgramId && g.Level == sc.Level && g.SectionId == sc.SectionId))
                                .ToList();

                            if (matchedExisting.Count > 0)
                            {
                                foreach (var existing in matchedExisting)
                                {
                                    var gKey = $"existing:{existing.Id}";
                                    if (addedGroupKeys.Add(gKey))
                                    {
                                        groupRefs.Add(new EntityRef(gKey, existing.Id, existing.Name));
                                    }
                                    TrackAutoMatch("group", gKey, cleanName, $"{existing.Name} ({FormatScopeLabel(existing.ProgramId!.Value, existing.Level!.Value, existing.SectionId)})", cellAddress);
                                }
                                continue;
                            }

                            // 2. Group is missing: attach under the selected scope(s) where it belongs (by naming family) or all selected scopes
                            var targetScopes = activeScopes;
                            if (activeScopes.Count > 1)
                            {
                                var family = GroupNamingFamily(gNorm);
                                var patternMatched = activeScopes.Where(sc => ScopeMatchesGroupFamily(sc, family, newGroups)).ToList();
                                if (patternMatched.Count > 0)
                                {
                                    targetScopes = patternMatched;
                                }
                            }

                            foreach (var scope in targetScopes)
                            {
                                var newKey = $"p{scope.ProgramId}_l{scope.Level}_s{scope.SectionId?.ToString() ?? "none"}_{gNorm}";
                                if (!newGroups.ContainsKey(newKey))
                                {
                                    newGroups[newKey] = new NewGroupDraft(cleanName, scope.ProgramId, scope.Level, null, scope.SectionId);
                                }
                                if (!tempGroupIds.TryGetValue(newKey, out var tid))
                                {
                                    tid = nextTempId--;
                                    tempGroupIds[newKey] = tid;
                                    virtualGroups[tid] = new GroupFacts(tid, $"{cleanName} ({FormatScopeLabel(scope.ProgramId, scope.Level, scope.SectionId)})", term.AcademicYearId, null, false, scope.ProgramId, scope.Level);
                                }
                                if (!plannedGroups.TryGetValue(newKey, out var pg))
                                {
                                    pg = (cleanName, scope.ProgramId, scope.Level, scope.SectionId, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
                                    plannedGroups[newKey] = pg;
                                }
                                pg.Courses.Add(courseCodeDisplay);
                                if (addedGroupKeys.Add(newKey))
                                {
                                    groupRefs.Add(new EntityRef(newKey, null, $"{cleanName} (new)"));
                                }
                            }
                        }
                    }
                    else if (!skippedScope)
                    {
                        // 0 scopes anywhere in DB -> genuinely unknown, ask once per course
                        TrackIssue(
                            "group",
                            scopeKey,
                            $"{courseCodeDisplay} — {courseNameDisplay}",
                            cellAddress,
                            "unknown",
                            [],
                            false,
                            null,
                            true,
                            null,
                            false,
                            []);
                    }
                }
            }

            // Staff resolution
            var staffRefs = new List<EntityRef>();
            var staffTba = slot.StaffTokens.Count == 0;
            foreach (var st in slot.StaffTokens)
            {
                var stKey = ExcelTimetableMatcher.StaffKey(st.NormalizedName);
                var sMatch = ExcelTimetableMatcher.MatchStaff(st, staffList);
                if (sMatch.Status == "exact" && sMatch.MatchedId is { } sid)
                {
                    var sm = staffList.First(x => x.Id == sid);
                    staffRefs.Add(new EntityRef(stKey, sid, sm.FullName));
                    TrackAutoMatch("staff", stKey, st.RawToken, $"{sm.FullName} ({(sm.CurrentRole == StaffRole.Doctor ? "Dr" : "TA")})", cellAddress);
                }
                else if (entityRes.TryGetValue($"staff:{stKey}", out var sRes))
                {
                    if (sRes.Action == "link" && sRes.ExistingId is { } lid)
                    {
                        var sm = staffList.FirstOrDefault(x => x.Id == lid);
                        if (sm is not null)
                        {
                            staffRefs.Add(new EntityRef(stKey, lid, sm.FullName));
                            TrackIssue("staff", stKey, st.RawToken, cellAddress, sMatch.Status, sMatch.Candidates, true, $"Linked to {sm.FullName}");
                        }
                    }
                    else if (sRes.Action == "create" && sRes.NewStaff is { } ns && !string.IsNullOrWhiteSpace(ns.FullName))
                    {
                        newStaff[stKey] = ns;
                        if (!tempStaffIds.TryGetValue(stKey, out var tid))
                        {
                            tid = nextTempId--;
                            tempStaffIds[stKey] = tid;
                            virtualStaff[tid] = new StaffFacts(tid, ns.FullName, true, ns.EmploymentType);
                            staffRoles[tid] = ns.Role;
                        }
                        staffRefs.Add(new EntityRef(stKey, null, $"{ns.FullName} (new)"));
                        TrackIssue("staff", stKey, st.RawToken, cellAddress, sMatch.Status, sMatch.Candidates, true, $"New {ns.Role}: {ns.FullName}");
                    }
                    else if (sRes.Action == "tba")
                    {
                        TrackIssue("staff", stKey, st.RawToken, cellAddress, sMatch.Status, sMatch.Candidates, true, "Leave Staff TBA");
                    }
                    else
                    {
                        TrackIssue("staff", stKey, st.RawToken, cellAddress, sMatch.Status, sMatch.Candidates, false, null);
                    }
                }
                else
                {
                    TrackIssue("staff", stKey, st.RawToken, cellAddress, sMatch.Status, sMatch.Candidates, false, null);
                }
            }

            if (staffRefs.Count == 0) staffTba = true;

            planSessions.Add(new PlanSession(
                slot.Key, cellAddress, slot.Day, slot.StartPeriod, periodCount,
                slot.IsOnline, roomKey, resolvedRoomId, roomDisplay,
                courseKey, resolvedCourseId, courseCodeDisplay, courseNameDisplay,
                sessionType, groupRefs, staffRefs, staffTba, wholeLevel, willImport, skipReason,
                sessionSelectedScopes));
        }

        // Run ConflictEngine across all proposed sessions
        var scheduledSoFar = new List<ScheduledSession>();
        var previewSessions = new List<ExcelPreviewSessionDto>();
        var seqId = 1;
        foreach (var ps in planSessions)
        {
            var issues = new List<SchedulingIssue>();
            if (ps.WillImport && ps.Type is { } sType)
            {
                var rId = ps.IsOnline ? null : ps.RoomId;
                var candidateGroups = ps.Groups
                    .Select(g => g.ExistingId ?? (tempGroupIds.TryGetValue(g.Key, out var tid) ? tid : (int?)null))
                    .Where(id => id is not null)
                    .Select(id => new CandidateGroup(id!.Value, Participation.Whole, null))
                    .ToList();
                var candidateStaff = ps.Staff
                    .Select(st => st.ExistingId ?? (tempStaffIds.TryGetValue(st.Key, out var tid) ? tid : (int?)null))
                    .Where(id => id is not null)
                    .Select(id => new CandidateStaff(id!.Value, staffRoles.GetValueOrDefault(id.Value, sType == SessionType.Lecture ? StaffRole.Doctor : StaffRole.TeachingAssistant)))
                    .ToList();

                var schedule = new TermSchedule
                {
                    TermType = term.Type,
                    AcademicYearId = term.AcademicYearId,
                    Sessions = scheduledSoFar,
                    Groups = virtualGroups,
                    Staff = virtualStaff,
                    Rooms = virtualRooms,
                };
                var eval = ConflictEngine.Evaluate(new PlacementCandidate
                {
                    SessionType = sType,
                    IsOnline = ps.IsOnline,
                    Span = new PeriodSpan(ps.Day, ps.StartPeriod, ps.PeriodCount),
                    RoomId = rId,
                    RoomStatus = RoomAssignment.Confirmed,
                    Groups = candidateGroups,
                    Staff = candidateStaff,
                }, schedule, rId is null && !ps.IsOnline ? EvaluationMode.SlotPreview : EvaluationMode.Final);

                issues.AddRange(eval.Issues);
                scheduledSoFar.Add(new ScheduledSession(
                    seqId++,
                    $"{ps.CourseCode} {sType}",
                    new PeriodSpan(ps.Day, ps.StartPeriod, ps.PeriodCount),
                    rId,
                    candidateGroups.Select(g => new GroupAttendance(g.GroupId, Participation.Whole, null)).ToList(),
                    candidateStaff.Select(st => st.StaffId).ToList()));
            }

            previewSessions.Add(new ExcelPreviewSessionDto(
                ps.Key, ps.CellAddress, ps.Day, ps.StartPeriod, ps.PeriodCount, ps.IsOnline, ps.IsOnline ? "Online" : ps.RoomDisplay,
                ps.CourseCode, ps.CourseName, ps.Type,
                ps.Groups.Select(g => g.Display).ToList(),
                ps.Staff.Select(st => st.Display).ToList(),
                ps.StaffTba, ps.WholeLevel, ps.WillImport, ps.SkipReason, issues,
                ps.SelectedScopes is { Count: > 0 }
                    ? ps.SelectedScopes.Select(sc => FormatScopeLabel(sc.ProgramId, sc.Level, sc.SectionId)).ToList()
                    : null));
        }

        static int SuggestionRank(string status, IReadOnlyList<ExcelMatchCandidateDto> candidates, IReadOnlyList<ExcelGroupScopeOptionDto>? scopeOptions)
        {
            if (candidates.Count == 1 && status != "ambiguous") return 0; // Single clear suggestion first
            if (candidates.Count > 1 || (scopeOptions is { Count: > 0 })) return 1; // Multiple suggestions next
            return 2; // Unknown / no suggestion last
        }

        var issueDtos = entityIssues.Values
            .OrderBy(i => i.Resolved)
            .ThenBy(i => i.Kind switch { "staff" => 0, "room" => 1, "course" => 2, _ => 3 })
            .ThenBy(i => SuggestionRank(i.Status, i.Candidates, i.ScopeOptions))
            .ThenBy(i => i.Raw, StringComparer.OrdinalIgnoreCase)
            .Select(i =>
            {
                var raw = i.RequiresGroupScope && courseScopeGroupsSeen.TryGetValue(i.Key, out var gNames) && gNames.Count > 0
                    ? $"{i.Raw} (groups: {string.Join(", ", gNames.Order(StringComparer.OrdinalIgnoreCase))})"
                    : i.Raw;
                return new ExcelEntityIssueDto(
                    i.Kind, i.Key, raw, i.Cells.Count, i.Cells, i.Status, i.Candidates,
                    i.Resolved, i.Summary, i.RequiresGroupScope, i.ScopeOptions,
                    i.IsSharedDefault, i.SelectedScopes);
            })
            .ToList();

        var groupsToCreateDtos = plannedGroups
            .OrderBy(kv => kv.Value.Level)
            .ThenBy(kv => programMap.TryGetValue(kv.Value.ProgramId, out var p) ? p.Name : "")
            .ThenBy(kv => kv.Value.SectionId is { } sid && yearSectionMap.TryGetValue(sid, out var s) ? s.Name : "")
            .ThenBy(kv => kv.Value.Name, StringComparer.OrdinalIgnoreCase)
            .Select(kv => new ExcelPlannedGroupDto(
                kv.Key,
                kv.Value.Name,
                kv.Value.ProgramId,
                programMap.TryGetValue(kv.Value.ProgramId, out var p) ? p.Name : $"Program #{kv.Value.ProgramId}",
                kv.Value.Level,
                kv.Value.SectionId,
                kv.Value.SectionId is { } sid && yearSectionMap.TryGetValue(sid, out var s) ? s.Name : null,
                kv.Value.Courses.Order(StringComparer.OrdinalIgnoreCase).ToList()))
            .ToList();

        var orderedDecisions = cellDecisions
            .OrderBy(d => d.Resolved)
            .ThenBy(d => d.Kind)
            .ThenBy(d => d.CellAddresses.FirstOrDefault())
            .ToList();

        var pendingEntities = issueDtos.Count(i => !i.Resolved);
        var pendingDecisions = orderedDecisions.Count(d => !d.Resolved);
        var sessionsToCreate = previewSessions.Count(s => s.WillImport);
        var sessionsSkipped = previewSessions.Count(s => !s.WillImport);
        var withConflicts = previewSessions.Count(s => s.Issues.Any(i => i.Severity == IssueSeverity.Conflict));
        var withWarnings = previewSessions.Count(s => s.Issues.Any(i => i.Severity == IssueSeverity.Warning));

        var canCommit = existingSessionCount == 0 && pendingEntities == 0 && pendingDecisions == 0 && sessionsToCreate > 0;

        var totals = new ExcelPreviewTotalsDto(
            parsed.Slots.Count,
            sessionsToCreate,
            sessionsSkipped,
            withConflicts,
            withWarnings,
            pendingEntities,
            pendingDecisions,
            parsed.MergeMismatches.Count,
            parsed.ExcludedOrUnreadableCells.Count,
            newRooms.Count,
            newStaff.Count,
            newCourses.Count,
            newGroups.Count);

        var autoMatchedDtos = autoMatched.Values
            .OrderBy(a => a.Kind switch { "staff" => 0, "room" => 1, "course" => 2, _ => 3 })
            .ThenBy(a => a.MatchedLabel, StringComparer.OrdinalIgnoreCase)
            .Select(a => new ExcelAutoMatchedItemDto(a.Kind, a.Key, a.Raw, a.MatchedLabel, a.Cells.Count))
            .ToList();

        var preview = new ExcelImportPreviewDto(
            fileName,
            $"{term.Type} {term.AcademicYear.Label}",
            coursesSheet.Name,
            staffSheet.Name,
            existingSessionCount > 0,
            existingSessionCount,
            canCommit,
            totals,
            issueDtos,
            orderedDecisions,
            parsed.MergeMismatches,
            parsed.ExcludedOrUnreadableCells,
            previewSessions,
            autoMatchedDtos,
            groupsToCreateDtos,
            allScopeOptions);

        return new BuiltPlan(term, preview, planSessions, newRooms, newStaff, newCourses, newGroups);
    }

    private static string NormalizeGroupKey(string rawGroup) =>
        ExcelTimetableMatcher.TrivialKey(rawGroup).Replace("group ", "").Trim();

    private static IReadOnlyList<XlsxSheet> ReadSheetsSafe(Stream stream)
    {
        try
        {
            if (stream.CanSeek) stream.Position = 0;
            return XlsxGridReader.ReadWorkbook(stream);
        }
        catch (Exception ex) when (ex is InvalidDataException or FormatException)
        {
            throw new BusinessRuleException($"Could not read the Excel workbook: {ex.Message}");
        }
    }
}
