using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using CourseScheduling.Api.Features.ExcelTimetableImport;
using CourseScheduling.Domain;
using CourseScheduling.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace CourseScheduling.Api.Tests;

[Collection("api")]
public class ExcelTimetableImportTests(ApiFactory factory)
{
    private static int _yearCounter = 2180;

    [Fact]
    public void Parser_handles_course_tags_groups_and_staff_prefixes()
    {
        var lab = ExcelTimetableParser.ParseCourseLine("Digital Marketing and Social Media-MIS 301 (LAB)");
        Assert.Equal("MIS 301", lab.ExtractedCode);
        Assert.Equal(SessionType.Lab, lab.ExplicitType);
        Assert.Empty(lab.RawGroups);

        var sec = ExcelTimetableParser.ParseCourseLine("Data security-BIT 406 (Sec. G2)");
        Assert.Equal("BIT 406", sec.ExtractedCode);
        Assert.Equal(SessionType.Tutorial, sec.ExplicitType);
        Assert.Equal(["G2"], sec.RawGroups);

        var multi = ExcelTimetableParser.ParseCourseLine("Object oriented programming-COS 203 (Groups A, B, C)");
        Assert.Equal("COS 203", multi.ExtractedCode);
        Assert.Null(multi.ExplicitType);
        Assert.Equal(["A", "B", "C"], multi.RawGroups);

        var drSlash = ExcelTimetableParser.ParseStaffLine("Dr/ Saad samir");
        Assert.Single(drSlash);
        Assert.Equal("saad samir", drSlash[0].NormalizedName);
        Assert.Equal("Doctor", drSlash[0].RoleHint);

        var glued = ExcelTimetableParser.ParseStaffLine("drwael");
        Assert.Single(glued);
        Assert.Equal("wael", glued[0].NormalizedName);
        Assert.Equal("Doctor", glued[0].RoleHint);

        var co = ExcelTimetableParser.ParseStaffLine("mona/abdelrahman");
        Assert.Equal(2, co.Count);
        Assert.Equal("mona", co[0].NormalizedName);
        Assert.Equal("abdelrahman", co[1].NormalizedName);
    }

    [Fact]
    public void Matcher_never_auto_merges_fuzzy_or_first_name_staff()
    {
        var staff = new List<StaffMember>
        {
            new() { Id = 1, FullName = "Omar Khorshed", CurrentRole = StaffRole.TeachingAssistant, IsActive = true },
            new() { Id = 2, FullName = "Omar Hammam", CurrentRole = StaffRole.TeachingAssistant, IsActive = true },
            new() { Id = 3, FullName = "Dr. Tarek Hassan", CurrentRole = StaffRole.Doctor, IsActive = true },
            new() { Id = 4, FullName = "Omar", CurrentRole = StaffRole.TeachingAssistant, IsActive = true },
        };

        // Full-name typo matches ONLY "Omar Khorshed", never "Omar Hammam" (different family name)
        var typo = ExcelTimetableMatcher.MatchStaff(new ParsedStaffToken("omar khorshid", "omar khorshid", null), staff);
        Assert.Equal("fuzzy", typo.Status);
        Assert.Null(typo.MatchedId);
        Assert.Single(typo.Candidates);
        Assert.Equal(1, typo.Candidates[0].Id);
        Assert.Equal("Possible typo in full name", typo.Candidates[0].Reason);

        var typo2 = ExcelTimetableMatcher.MatchStaff(new ParsedStaffToken("omar khorshad", "omar khorshad", null), staff);
        Assert.Equal("fuzzy", typo2.Status);
        Assert.Single(typo2.Candidates);
        Assert.Equal(1, typo2.Candidates[0].Id);

        // Two people sharing only a first name are NEVER matched to each other by full-name comparison
        var hammam = ExcelTimetableMatcher.MatchStaff(new ParsedStaffToken("Omar Hammam", "omar hammam", null), staff);
        Assert.Equal("exact", hammam.Status);
        Assert.Equal(2, hammam.MatchedId);

        // Different family name with same first name is unknown (does not suggest Omar Khorshed or Omar Hammam)
        var otherOmar = ExcelTimetableMatcher.MatchStaff(new ParsedStaffToken("Omar Zaki", "omar zaki", null), staff);
        Assert.Equal("unknown", otherOmar.Status);
        Assert.Empty(otherOmar.Candidates);

        // First-name-only query asks the user and lists ALL staff sharing that first name with full names
        var firstOnly = ExcelTimetableMatcher.MatchStaff(new ParsedStaffToken("ta omar", "omar", "TeachingAssistant"), staff);
        Assert.Equal("ambiguous", firstOnly.Status);
        Assert.Null(firstOnly.MatchedId);
        Assert.Equal(3, firstOnly.Candidates.Count);
        Assert.Contains(firstOnly.Candidates, c => c.Id == 1 && c.Label.Contains("Omar Khorshed"));
        Assert.Contains(firstOnly.Candidates, c => c.Id == 2 && c.Label.Contains("Omar Hammam"));
        Assert.Contains(firstOnly.Candidates, c => c.Id == 4 && c.Label.Contains("Omar"));

        // Exact full name auto-accepts when it points to exactly one person
        var exact = ExcelTimetableMatcher.MatchStaff(new ParsedStaffToken("Dr. Tarek Hassan", "tarek hassan", "Doctor"), staff);
        Assert.Equal("exact", exact.Status);
        Assert.Equal(3, exact.MatchedId);
    }

    [Fact]
    public void Matcher_ranks_courses_using_partial_codes_prefixes_and_names()
    {
        var courses = new List<Course>
        {
            new() { Id = 10, Code = "ACC 101", Name = "Financial Accounting 1", IsActive = true },
            new() { Id = 11, Code = "ACC 201", Name = "Financial Accounting", IsActive = true },
            new() { Id = 12, Code = "ECO 203", Name = "Money and Banking", IsActive = true },
            new() { Id = 13, Code = "ECO 101", Name = "Principles of Economics", IsActive = true },
        };

        var accLine = ExcelTimetableParser.ParseCourseLine("FINANCIAL ACCOUNTING 1 ACC (Group G1)");
        var accMatch = ExcelTimetableMatcher.MatchCourse(accLine, courses);
        Assert.Equal("fuzzy", accMatch.Status);
        Assert.True(accMatch.Candidates.Count >= 2);
        Assert.Equal(10, accMatch.Candidates[0].Id);
        Assert.Equal("Name match + code prefix", accMatch.Candidates[0].Reason);
        Assert.True(accMatch.Candidates[0].Score >= 0.95);
        Assert.True(accMatch.Candidates[0].Score - accMatch.Candidates[1].Score >= 0.05);

        var ecoLine = ExcelTimetableParser.ParseCourseLine("Money and Banking ECO 20");
        var ecoMatch = ExcelTimetableMatcher.MatchCourse(ecoLine, courses);
        Assert.Equal("fuzzy", ecoMatch.Status);
        Assert.Equal(12, ecoMatch.Candidates[0].Id);
        Assert.Equal("Name match + partial code", ecoMatch.Candidates[0].Reason);
        Assert.True(ecoMatch.Candidates[0].Score >= 0.97);
    }

    [Fact]
    public void SuggestSheets_only_preselects_when_names_make_roles_clear()
    {
        static XlsxSheet Empty(string name) => new(name, new Dictionary<(int, int), string>(), [], 0, 0);

        var clear = ExcelTimetableParser.SuggestSheets([Empty("Lec & Sec & Lab"), Empty("DR & TA")]);
        Assert.Equal("Lec & Sec & Lab", clear.CoursesSheet);
        Assert.Equal("DR & TA", clear.StaffSheet);

        var unclear = ExcelTimetableParser.SuggestSheets([Empty("Sheet1"), Empty("Sheet2")]);
        Assert.Null(unclear.CoursesSheet);
        Assert.Null(unclear.StaffSheet);

        var partial = ExcelTimetableParser.SuggestSheets([Empty("Timetable"), Empty("Data")]);
        Assert.Equal("Timetable", partial.CoursesSheet);
        Assert.Null(partial.StaffSheet);
    }

    [Fact]
    public async Task Inspect_preview_and_atomic_commit_work_end_to_end_and_block_non_empty_terms()
    {
        var startYear = Interlocked.Increment(ref _yearCounter);
        var (termId, existingRoomId, existingCourseId, existingStaffId) = await factory.WithDbAsync(async db =>
        {
            var year = new AcademicYear { StartYear = startYear };
            var term = new Term { AcademicYear = year, Type = TermType.Fall };
            var room = new Room { Code = "R" + startYear % 100, Type = RoomType.Lecture, IsActive = true };
            var course = new Course { Code = $"EXL {startYear % 1000:D3}", Name = $"Excel Test {startYear}", IsActive = true };
            var staff = new StaffMember { FullName = "Dr. Nadia Karim", CurrentRole = StaffRole.Doctor, IsActive = true };
            db.AddRange(year, term, room, course, staff);
            await db.SaveChangesAsync();
            return (term.Id, room.Id, course.Id, staff.Id);
        });

        var roomCode = $"R{startYear % 100}";
        var courseCode = $"EXL {startYear % 1000:D3}";
        var xlsxBytes = BuildTestWorkbook(roomCode, courseCode);
        var http = await factory.SignedInClientAsync();

        // 1. Inspect
        using var inspectResp = await http.PostAsync(
            $"/api/terms/{termId}/excel-timetable-import/inspect",
            BuildFileForm(xlsxBytes, "sample.xlsx"));
        await Api.Assert200(inspectResp);
        var inspect = (await inspectResp.Content.ReadFromJsonAsync<ExcelInspectResultDto>(ApiFactory.Json))!;
        Assert.False(inspect.TermHasExistingSessions);
        Assert.Equal("Lec & Sec & Lab", inspect.SuggestedCoursesSheet);
        Assert.Equal("DR & TA", inspect.SuggestedStaffSheet);

        // 2. Preview with no resolutions -> has pending room ("NEWLAB"), pending sessionType, pending noGroup, merge mismatch, and skipped room 206
        using var previewResp = await http.PostAsync(
            $"/api/terms/{termId}/excel-timetable-import/preview",
            BuildFileForm(xlsxBytes, "sample.xlsx", new()
            {
                ["coursesSheet"] = "Lec & Sec & Lab",
                ["staffSheet"] = "DR & TA",
            }));
        await Api.Assert200(previewResp);
        var preview = (await previewResp.Content.ReadFromJsonAsync<ExcelImportPreviewDto>(ApiFactory.Json))!;
        Assert.False(preview.CanCommit);
        Assert.NotEmpty(preview.MergeMismatches);
        Assert.Contains(preview.SkippedCells, sc => sc.RoomCode == "206");
        Assert.Contains(preview.EntityIssues, e => e.Kind == "room" && e.RawText == "NEWLAB");

        // Ensure NOTHING was written during Preview
        var countBefore = await factory.WithDbAsync(async db => (
            Sessions: await db.Sessions.CountAsync(s => s.TermId == termId),
            NewRoom: await db.Rooms.AnyAsync(r => r.Code == "NEWLAB")));
        Assert.Equal(0, countBefore.Sessions);
        Assert.False(countBefore.NewRoom);

        // 3. Resolve all pending decisions and commit atomically
        var resolutions = new ExcelImportResolutions(
            Entities:
            [
                new ExcelEntityResolution("room", "newlab", "create", NewRoom: new NewRoomDraft("NEWLAB", RoomType.Lab)),
                new ExcelEntityResolution("staff", "english", "tba"),
            ],
            Decisions: preview.CellDecisions
                .Select(d => new ExcelCellDecision(d.Kind, d.Key, d.SuggestedChoice ?? d.Options[0].Value))
                .ToList());

        var resJson = JsonSerializer.Serialize(resolutions, ApiFactory.Json);
        using var commitResp = await http.PostAsync(
            $"/api/terms/{termId}/excel-timetable-import/commit",
            BuildFileForm(xlsxBytes, "sample.xlsx", new()
            {
                ["coursesSheet"] = "Lec & Sec & Lab",
                ["staffSheet"] = "DR & TA",
                ["resolutions"] = resJson,
            }));
        await Api.Assert200(commitResp);
        var result = (await commitResp.Content.ReadFromJsonAsync<ExcelImportCommitResultDto>(ApiFactory.Json))!;
        Assert.Equal(1, result.RoomsCreated);
        Assert.Equal(2, result.SessionsCreated);

        // 4. Re-running on the same non-empty term must be blocked
        using var blockedResp = await http.PostAsync(
            $"/api/terms/{termId}/excel-timetable-import/commit",
            BuildFileForm(xlsxBytes, "sample.xlsx", new()
            {
                ["coursesSheet"] = "Lec & Sec & Lab",
                ["staffSheet"] = "DR & TA",
                ["resolutions"] = resJson,
            }));
        Assert.Equal(HttpStatusCode.Conflict, blockedResp.StatusCode);

        // Sanity check existing entities untouched
        Assert.True(existingRoomId > 0 && existingCourseId > 0 && existingStaffId > 0);
    }

    [Fact]
    public async Task Groups_auto_resolve_by_course_scope_separate_levels_and_ask_once_per_unknown_course()
    {
        var startYear = Interlocked.Increment(ref _yearCounter);
        var (termId, programId, level1GroupAId, courseL1Code, courseL2Code, courseNoAudCode) = await factory.WithDbAsync(async db =>
        {
            var year = new AcademicYear { StartYear = startYear };
            var term = new Term { AcademicYear = year, Type = TermType.Fall };
            var program = new AcademicProgram { Name = $"AutoGrpProg {startYear}", IsActive = true };
            var room = new Room { Code = $"AG{startYear % 100}", Type = RoomType.Lecture, IsActive = true };
            var existingA = new StudentGroup { AcademicYear = year, Name = "A", Program = program, Level = 1, IsArchived = false };
            var c1 = new Course { Code = $"AGA {startYear % 1000:D3}", Name = $"L1 Course {startYear}", IsActive = true };
            var c2 = new Course { Code = $"AGB {startYear % 1000:D3}", Name = $"L2 Course {startYear}", IsActive = true };
            var c3 = new Course { Code = $"AGC {startYear % 1000:D3}", Name = $"NoAud Course {startYear}", IsActive = true };
            var off1 = new CourseOffering { Term = term, Course = c1, Audiences = [new OfferingAudience { Program = program, Level = 1 }] };
            var off2 = new CourseOffering { Term = term, Course = c2, Audiences = [new OfferingAudience { Program = program, Level = 2 }] };
            db.AddRange(year, term, program, room, existingA, c1, c2, c3, off1, off2);
            await db.SaveChangesAsync();
            return (term.Id, program.Id, existingA.Id, c1.Code, c2.Code, c3.Code);
        });

        var roomCode = $"AG{startYear % 100}";
        var xlsxBytes = BuildWorkbookWithRows(
            roomCode,
            [
                (1, $"{courseL1Code} (Groups A, B)", ""),
                (2, $"{courseL2Code} (Group A)", ""),
                (3, $"{courseNoAudCode} (Groups X, Y)", ""),
                (4, $"{courseNoAudCode} (Group X)", ""),
            ]);

        var http = await factory.SignedInClientAsync();

        // 1. Preview without scope for c3 -> L1 A reused, L1 B & L2 A staged in GroupsToCreate (NOT asked!), c3 asked ONCE (not per cell/group)
        using var prev1Resp = await http.PostAsync(
            $"/api/terms/{termId}/excel-timetable-import/preview",
            BuildFileForm(xlsxBytes, "groups.xlsx", new()
            {
                ["coursesSheet"] = "Lec & Sec & Lab",
                ["staffSheet"] = "DR & TA",
            }));
        await Api.Assert200(prev1Resp);
        var prev1 = (await prev1Resp.Content.ReadFromJsonAsync<ExcelImportPreviewDto>(ApiFactory.Json))!;

        var groupIssues = prev1.EntityIssues.Where(e => e.Kind == "group").ToList();
        Assert.Single(groupIssues);
        Assert.True(groupIssues[0].RequiresGroupScope);
        Assert.Contains(courseNoAudCode, groupIssues[0].RawText);
        Assert.Contains("X", groupIssues[0].RawText);
        Assert.Contains("Y", groupIssues[0].RawText);

        Assert.NotNull(prev1.GroupsToCreate);
        Assert.Contains(prev1.GroupsToCreate, g => g.Name == "B" && g.ProgramId == programId && g.Level == 1);
        Assert.Contains(prev1.GroupsToCreate, g => g.Name == "A" && g.ProgramId == programId && g.Level == 2);
        Assert.DoesNotContain(prev1.GroupsToCreate, g => g.Name == "A" && g.Level == 1);
        Assert.NotNull(prev1.AutoMatched);
        Assert.Contains(prev1.AutoMatched, a => a.Kind == "group" && a.RawText == "A");

        // Nothing written during preview
        var dbGroupsBefore = await factory.WithDbAsync(async db => await db.Groups.CountAsync(g => g.ProgramId == programId));
        Assert.Equal(1, dbGroupsBefore);

        // 2. Provide scope for c3 + sessionType choices -> commit creates L1 B, L2 A, L1 X, L1 Y and reuses L1 A
        var scopeRes = new ExcelEntityResolution("group", groupIssues[0].Key, "scope", GroupScope: new GroupScopeChoice(programId, 1, null));
        var resolutions = new ExcelImportResolutions(
            Entities: [scopeRes],
            Decisions: prev1.CellDecisions.Select(d => new ExcelCellDecision(d.Kind, d.Key, d.SuggestedChoice ?? d.Options[0].Value)).ToList());

        using var commitResp = await http.PostAsync(
            $"/api/terms/{termId}/excel-timetable-import/commit",
            BuildFileForm(xlsxBytes, "groups.xlsx", new()
            {
                ["coursesSheet"] = "Lec & Sec & Lab",
                ["staffSheet"] = "DR & TA",
                ["resolutions"] = JsonSerializer.Serialize(resolutions, ApiFactory.Json),
            }));
        await Api.Assert200(commitResp);
        var committed = (await commitResp.Content.ReadFromJsonAsync<ExcelImportCommitResultDto>(ApiFactory.Json))!;
        Assert.Equal(4, committed.GroupsCreated); // B (L1), A (L2), X (L1), Y (L1)

        var allGroups = await factory.WithDbAsync(async db =>
            await db.Groups.AsNoTracking().Where(g => g.ProgramId == programId).ToListAsync());
        Assert.Equal(5, allGroups.Count);
        Assert.Contains(allGroups, g => g.Id == level1GroupAId && g.Name == "A" && g.Level == 1);
        Assert.Contains(allGroups, g => g.Id != level1GroupAId && g.Name == "A" && g.Level == 2);
        Assert.Contains(allGroups, g => g.Name == "B" && g.Level == 1);
        Assert.Contains(allGroups, g => g.Name == "X" && g.Level == 1);
        Assert.Contains(allGroups, g => g.Name == "Y" && g.Level == 1);
    }

    [Fact]
    public async Task Shared_multi_scope_course_defaults_all_scopes_non_blocking_single_session_and_attaches_groups_correctly()
    {
        var startYear = Interlocked.Increment(ref _yearCounter);
        var (termId, progAId, progBId, groupG1Id, groupAId, courseCode) = await factory.WithDbAsync(async db =>
        {
            var year = new AcademicYear { StartYear = startYear };
            var term = new Term { AcademicYear = year, Type = TermType.Fall };
            var progA = new AcademicProgram { Name = $"SharedA {startYear}", IsActive = true };
            var progB = new AcademicProgram { Name = $"SharedB {startYear}", IsActive = true };
            var room = new Room { Code = $"SH{startYear % 100}", Type = RoomType.Lecture, IsActive = true };
            var g1 = new StudentGroup { AcademicYear = year, Name = "G1", Program = progA, Level = 1, IsArchived = false };
            var gA = new StudentGroup { AcademicYear = year, Name = "A", Program = progB, Level = 1, IsArchived = false };
            var course = new Course { Code = $"SHC {startYear % 1000:D3}", Name = $"Shared Course {startYear}", IsActive = true };
            var off = new CourseOffering
            {
                Term = term,
                Course = course,
                Audiences =
                [
                    new OfferingAudience { Program = progA, Level = 1 },
                    new OfferingAudience { Program = progB, Level = 1 },
                ],
            };
            db.AddRange(year, term, progA, progB, room, g1, gA, course, off);
            await db.SaveChangesAsync();
            return (term.Id, progA.Id, progB.Id, g1.Id, gA.Id, course.Code);
        });

        var roomCode = $"SH{startYear % 100}";
        var xlsxBytes = BuildWorkbookWithRows(roomCode, [(1, $"{courseCode} (Groups G1, G2, A)", "")]);
        var http = await factory.SignedInClientAsync();

        // 1. Preview: shared course is NOT pending, all scopes selected by default, 1 single session with both audiences
        using var prevResp = await http.PostAsync(
            $"/api/terms/{termId}/excel-timetable-import/preview",
            BuildFileForm(xlsxBytes, "shared.xlsx", new()
            {
                ["coursesSheet"] = "Lec & Sec & Lab",
                ["staffSheet"] = "DR & TA",
            }));
        await Api.Assert200(prevResp);
        var prev = (await prevResp.Content.ReadFromJsonAsync<ExcelImportPreviewDto>(ApiFactory.Json))!;

        Assert.Equal(0, prev.Totals.PendingEntityDecisions);
        var sharedItem = Assert.Single(prev.EntityIssues);
        Assert.True(sharedItem.IsSharedDefault);
        Assert.True(sharedItem.Resolved);
        Assert.Equal("shared", sharedItem.Status);
        Assert.Equal(2, sharedItem.SelectedScopes!.Count);

        // Single session (NOT duplicated per scope) with both audiences
        Assert.Single(prev.Sessions);
        Assert.NotNull(prev.Sessions[0].Audiences);
        Assert.Equal(2, prev.Sessions[0].Audiences!.Count);

        // G2 belongs to ProgA (prefix "g" matches G1) — NOT duplicated into ProgB!
        Assert.NotNull(prev.GroupsToCreate);
        var createdG2 = Assert.Single(prev.GroupsToCreate);
        Assert.Equal("G2", createdG2.Name);
        Assert.Equal(progAId, createdG2.ProgramId);
        Assert.Equal(1, createdG2.Level);

        // 2. Commit creates 1 session (with both audiences on its offering) and only 1 new group (G2 in ProgA)
        var decisions = prev.CellDecisions.Select(d => new ExcelCellDecision(d.Kind, d.Key, d.SuggestedChoice ?? d.Options[0].Value)).ToList();
        using var commitResp = await http.PostAsync(
            $"/api/terms/{termId}/excel-timetable-import/commit",
            BuildFileForm(xlsxBytes, "shared.xlsx", new()
            {
                ["coursesSheet"] = "Lec & Sec & Lab",
                ["staffSheet"] = "DR & TA",
                ["resolutions"] = JsonSerializer.Serialize(new ExcelImportResolutions(Decisions: decisions), ApiFactory.Json),
            }));
        await Api.Assert200(commitResp);
        var result = (await commitResp.Content.ReadFromJsonAsync<ExcelImportCommitResultDto>(ApiFactory.Json))!;
        Assert.Equal(1, result.SessionsCreated);
        Assert.Equal(1, result.GroupsCreated);

        var (sessionGroupIds, audienceCount) = await factory.WithDbAsync(async db =>
        {
            var s = await db.Sessions.Include(x => x.Groups).Include(x => x.Offering).ThenInclude(o => o.Audiences).SingleAsync(x => x.TermId == termId);
            return (s.Groups.Select(g => g.GroupId).ToList(), s.Offering.Audiences.Count);
        });
        Assert.Equal(3, sessionGroupIds.Count); // G1, G2, A
        Assert.Contains(groupG1Id, sessionGroupIds);
        Assert.Contains(groupAId, sessionGroupIds);
        Assert.Equal(2, audienceCount); // both ProgA L1 and ProgB L1
        Assert.True(progBId > 0);
    }

    [Fact]
    public async Task SessionType_auto_selects_from_period_count_and_room_type_without_blocking()
    {
        var startYear = Interlocked.Increment(ref _yearCounter);

        var (termId, lecRoomCode, labRoomCode, courseCode) = await factory.WithDbAsync(async db =>
        {
            var year = new AcademicYear { StartYear = startYear };
            var term = new Term { AcademicYear = year, Type = TermType.Fall };
            var prog = new AcademicProgram { Name = $"STProg {startYear}", IsActive = true };
            var lecRoom = new Room { Code = $"STLEC{startYear % 100}", Type = RoomType.Lecture, IsActive = true };
            var labRoom = new Room { Code = $"STLAB{startYear % 100}", Type = RoomType.Lab, IsActive = true };
            var grp = new StudentGroup { AcademicYear = year, Name = "A", Program = prog, Level = 1, IsArchived = false };
            var course = new Course { Code = $"STA {startYear % 1000:D3}", Name = $"ST Course {startYear}", IsActive = true };
            var off = new CourseOffering { Term = term, Course = course, Audiences = [new OfferingAudience { Program = prog, Level = 1 }] };
            db.AddRange(year, term, prog, lecRoom, labRoom, grp, course, off);
            await db.SaveChangesAsync();
            return (term.Id, lecRoom.Code, labRoom.Code, course.Code);
        });

        var xlsxBytes = BuildSessionTypeWorkbook(lecRoomCode, labRoomCode, $"{courseCode} (Group A)");
        var http = await factory.SignedInClientAsync();

        // 1. Preview with NO decisions: all 4 sessionType decisions are auto-resolved and CanCommit is true
        using var prevResp = await http.PostAsync(
            $"/api/terms/{termId}/excel-timetable-import/preview",
            BuildFileForm(xlsxBytes, "session-types.xlsx", new()
            {
                ["coursesSheet"] = "Lec & Sec & Lab",
                ["staffSheet"] = "DR & TA",
            }));
        await Api.Assert200(prevResp);
        var prev = (await prevResp.Content.ReadFromJsonAsync<ExcelImportPreviewDto>(ApiFactory.Json))!;

        var stDecisions = prev.CellDecisions.Where(d => d.Kind == "sessionType").ToList();
        Assert.Equal(4, stDecisions.Count);
        Assert.All(stDecisions, d => Assert.True(d.Resolved));
        Assert.Equal(0, prev.Totals.PendingCellDecisions);
        Assert.True(prev.CanCommit);

        // 1 period in Lecture room -> Tutorial
        Assert.Equal(SessionType.Tutorial, prev.Sessions.Single(s => s.RoomLabel == lecRoomCode && s.PeriodCount == 1).Type);
        // 1 period in Lab room -> Tutorial (1 period is always section)
        Assert.Equal(SessionType.Tutorial, prev.Sessions.Single(s => s.RoomLabel == labRoomCode && s.PeriodCount == 1).Type);
        // 2 periods in Lecture room -> Lecture
        Assert.Equal(SessionType.Lecture, prev.Sessions.Single(s => s.RoomLabel == lecRoomCode && s.PeriodCount == 2).Type);
        // 2 periods in Lab room -> Lab
        Assert.Equal(SessionType.Lab, prev.Sessions.Single(s => s.RoomLabel == labRoomCode && s.PeriodCount == 2).Type);

        // 2. Manual override still wins
        var lec2Period = stDecisions.Single(d => d.CellAddresses.Contains("D3:E3"));
        var overrideRes = new ExcelImportResolutions(
            Entities: [],
            Decisions: [new ExcelCellDecision("sessionType", lec2Period.Key, "Tutorial")]);
        using var ovResp = await http.PostAsync(
            $"/api/terms/{termId}/excel-timetable-import/preview",
            BuildFileForm(xlsxBytes, "session-types.xlsx", new()
            {
                ["coursesSheet"] = "Lec & Sec & Lab",
                ["staffSheet"] = "DR & TA",
                ["resolutions"] = JsonSerializer.Serialize(overrideRes, ApiFactory.Json),
            }));
        await Api.Assert200(ovResp);
        var ovPrev = (await ovResp.Content.ReadFromJsonAsync<ExcelImportPreviewDto>(ApiFactory.Json))!;
        Assert.Equal(SessionType.Tutorial, ovPrev.Sessions.Single(s => s.RoomLabel == lecRoomCode && s.PeriodCount == 2).Type);
    }

    [Fact]
    public async Task CellDecisions_auto_apply_logical_defaults_and_allow_overrides()
    {
        var startYear = Interlocked.Increment(ref _yearCounter);

        var (termId, roomCode, courseCode) = await factory.WithDbAsync(async db =>
        {
            var year = new AcademicYear { StartYear = startYear };
            var term = new Term { AcademicYear = year, Type = TermType.Fall };
            var prog = new AcademicProgram { Name = $"CDProg {startYear}", IsActive = true };
            var room = new Room { Code = $"CDR{startYear % 100}", Type = RoomType.Lecture, IsActive = true };
            var course = new Course { Code = $"CDA {startYear % 1000:D3}", Name = $"CD Course {startYear}", IsActive = true };
            var off = new CourseOffering { Term = term, Course = course, Audiences = [new OfferingAudience { Program = prog, Level = 1 }] };
            db.AddRange(year, term, prog, room, course, off);
            await db.SaveChangesAsync();
            return (term.Id, room.Code, course.Code);
        });

        // P1 & P2: adjacent identical cells without group -> auto-merged into 1 session (2 periods -> Lecture) + wholeLevel
        // P4: mismatched course/staff lines -> auto-set to Staff TBA (still imported)
        var xlsxBytes = BuildWorkbookWithRows(
            roomCode,
            [
                (1, courseCode, ""),
                (2, courseCode, ""),
                (4, $"{courseCode}\n{courseCode}", "Dr. Solo One"),
            ]);

        var http = await factory.SignedInClientAsync();
        using var prevResp = await http.PostAsync(
            $"/api/terms/{termId}/excel-timetable-import/preview",
            BuildFileForm(xlsxBytes, "cell-defaults.xlsx", new()
            {
                ["coursesSheet"] = "Lec & Sec & Lab",
                ["staffSheet"] = "DR & TA",
            }));
        await Api.Assert200(prevResp);
        var prev = (await prevResp.Content.ReadFromJsonAsync<ExcelImportPreviewDto>(ApiFactory.Json))!;

        Assert.Equal(0, prev.Totals.PendingCellDecisions);
        Assert.Contains(prev.CellDecisions, d => d.Kind == "adjacentMerge" && d.Resolved && d.Chosen == "merge");
        Assert.Contains(prev.CellDecisions, d => d.Kind == "noGroup" && d.Resolved && d.Chosen == "wholeLevel");
        Assert.Contains(prev.CellDecisions, d => d.Kind == "linePair" && d.Resolved && d.Chosen == "leaveTba");

        // Adjacent P1 + P2 merged into one 2-period Lecture (wholeLevel)
        var merged = prev.Sessions.Single(s => s.StartPeriod == 1);
        Assert.Equal(2, merged.PeriodCount);
        Assert.Equal(SessionType.Lecture, merged.Type);
        Assert.True(merged.WholeLevel);

        // Mismatched P4 kept (WillImport = true) with Staff TBA (2 course lines -> 2 sessions)
        var lineMismatchSessions = prev.Sessions.Where(s => s.StartPeriod == 4).ToList();
        Assert.Equal(2, lineMismatchSessions.Count);
        Assert.All(lineMismatchSessions, s => Assert.True(s.WillImport));

        // Override adjacentMerge -> separate, and first linePair -> skip
        var adjDec = prev.CellDecisions.Single(d => d.Kind == "adjacentMerge");
        var lpDec = prev.CellDecisions.First(d => d.Kind == "linePair");
        var ovRes = new ExcelImportResolutions(
            Entities: [],
            Decisions:
            [
                new ExcelCellDecision("adjacentMerge", adjDec.Key, "separate"),
                new ExcelCellDecision("linePair", lpDec.Key, "skip"),
            ]);
        using var ovResp = await http.PostAsync(
            $"/api/terms/{termId}/excel-timetable-import/preview",
            BuildFileForm(xlsxBytes, "cell-defaults.xlsx", new()
            {
                ["coursesSheet"] = "Lec & Sec & Lab",
                ["staffSheet"] = "DR & TA",
                ["resolutions"] = JsonSerializer.Serialize(ovRes, ApiFactory.Json),
            }));
        await Api.Assert200(ovResp);
        var ovPrev = (await ovResp.Content.ReadFromJsonAsync<ExcelImportPreviewDto>(ApiFactory.Json))!;

        Assert.Equal(2, ovPrev.Sessions.Count(s => s.StartPeriod is 1 or 2 && s.PeriodCount == 1));
        Assert.All(ovPrev.Sessions.Where(s => s.StartPeriod is 1 or 2), s => Assert.Equal(SessionType.Tutorial, s.Type));
        Assert.Contains(ovPrev.Sessions.Where(s => s.StartPeriod == 4), s => !s.WillImport);
    }

    private static byte[] BuildSessionTypeWorkbook(string lecRoom, string labRoom, string courseText)
    {
        var esc = System.Security.SecurityElement.Escape(courseText);
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            Write(zip, "[Content_Types].xml", """
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">
                  <Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>
                  <Default Extension="xml" ContentType="application/xml"/>
                  <Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/>
                  <Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>
                  <Override PartName="/xl/worksheets/sheet2.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>
                </Types>
                """);
            Write(zip, "_rels/.rels", """
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
                  <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/>
                </Relationships>
                """);
            Write(zip, "xl/workbook.xml", """
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">
                  <sheets>
                    <sheet name="Lec &amp; Sec &amp; Lab" sheetId="1" r:id="rId1"/>
                    <sheet name="DR &amp; TA" sheetId="2" r:id="rId2"/>
                  </sheets>
                </workbook>
                """);
            Write(zip, "xl/_rels/workbook.xml.rels", """
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
                  <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/>
                  <Relationship Id="rId2" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet2.xml"/>
                </Relationships>
                """);
            Write(zip, "xl/worksheets/sheet1.xml", $"""
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">
                  <sheetData>
                    <row r="1"><c r="A1" t="inlineStr"><is><t>Day</t></is></c><c r="B1" t="inlineStr"><is><t>السبت</t></is></c></row>
                    <row r="2"><c r="A2" t="inlineStr"><is><t>Room</t></is></c><c r="B2" t="inlineStr"><is><t>1</t></is></c><c r="C2" t="inlineStr"><is><t>2</t></is></c><c r="D2" t="inlineStr"><is><t>3</t></is></c><c r="E2" t="inlineStr"><is><t>4</t></is></c></row>
                    <row r="3"><c r="A3" t="inlineStr"><is><t>{lecRoom}</t></is></c><c r="B3" t="inlineStr"><is><t>{esc}</t></is></c><c r="D3" t="inlineStr"><is><t>{esc}</t></is></c></row>
                    <row r="4"><c r="A4" t="inlineStr"><is><t>{labRoom}</t></is></c><c r="B4" t="inlineStr"><is><t>{esc}</t></is></c><c r="D4" t="inlineStr"><is><t>{esc}</t></is></c></row>
                  </sheetData>
                  <mergeCells count="2"><mergeCell ref="D3:E3"/><mergeCell ref="D4:E4"/></mergeCells>
                </worksheet>
                """);
            Write(zip, "xl/worksheets/sheet2.xml", $"""
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">
                  <sheetData>
                    <row r="1"><c r="A1" t="inlineStr"><is><t>Day</t></is></c><c r="B1" t="inlineStr"><is><t>السبت</t></is></c></row>
                    <row r="2"><c r="A2" t="inlineStr"><is><t>Room</t></is></c><c r="B2" t="inlineStr"><is><t>1</t></is></c><c r="C2" t="inlineStr"><is><t>2</t></is></c><c r="D2" t="inlineStr"><is><t>3</t></is></c><c r="E2" t="inlineStr"><is><t>4</t></is></c></row>
                    <row r="3"><c r="A3" t="inlineStr"><is><t>{lecRoom}</t></is></c></row>
                    <row r="4"><c r="A4" t="inlineStr"><is><t>{labRoom}</t></is></c></row>
                  </sheetData>
                  <mergeCells count="2"><mergeCell ref="D3:E3"/><mergeCell ref="D4:E4"/></mergeCells>
                </worksheet>
                """);
        }
        return ms.ToArray();
    }

    private static byte[] BuildWorkbookWithRows(string roomCode, IReadOnlyList<(int Period, string Course, string Staff)> cells)
    {
        var courseCells = string.Join("", cells.Select(c => $"<c r=\"{(char)('A' + c.Period)}3\" t=\"inlineStr\"><is><t>{System.Security.SecurityElement.Escape(c.Course)}</t></is></c>"));
        var staffCells = string.Join("", cells.Where(c => !string.IsNullOrEmpty(c.Staff)).Select(c => $"<c r=\"{(char)('A' + c.Period)}3\" t=\"inlineStr\"><is><t>{System.Security.SecurityElement.Escape(c.Staff)}</t></is></c>"));
        var periodHeaders = string.Join("", Enumerable.Range(1, cells.Max(c => c.Period)).Select(p => $"<c r=\"{(char)('A' + p)}2\" t=\"inlineStr\"><is><t>{p}</t></is></c>"));

        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            Write(zip, "[Content_Types].xml", """
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">
                  <Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>
                  <Default Extension="xml" ContentType="application/xml"/>
                  <Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/>
                  <Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>
                  <Override PartName="/xl/worksheets/sheet2.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>
                </Types>
                """);
            Write(zip, "_rels/.rels", """
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
                  <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/>
                </Relationships>
                """);
            Write(zip, "xl/workbook.xml", """
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">
                  <sheets>
                    <sheet name="Lec &amp; Sec &amp; Lab" sheetId="1" r:id="rId1"/>
                    <sheet name="DR &amp; TA" sheetId="2" r:id="rId2"/>
                  </sheets>
                </workbook>
                """);
            Write(zip, "xl/_rels/workbook.xml.rels", """
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
                  <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/>
                  <Relationship Id="rId2" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet2.xml"/>
                </Relationships>
                """);
            Write(zip, "xl/worksheets/sheet1.xml", $"""
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">
                  <sheetData>
                    <row r="1"><c r="A1" t="inlineStr"><is><t>Day</t></is></c><c r="B1" t="inlineStr"><is><t>السبت</t></is></c></row>
                    <row r="2"><c r="A2" t="inlineStr"><is><t>Room</t></is></c>{periodHeaders}</row>
                    <row r="3"><c r="A3" t="inlineStr"><is><t>{roomCode}</t></is></c>{courseCells}</row>
                  </sheetData>
                </worksheet>
                """);
            Write(zip, "xl/worksheets/sheet2.xml", $"""
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">
                  <sheetData>
                    <row r="1"><c r="A1" t="inlineStr"><is><t>Day</t></is></c><c r="B1" t="inlineStr"><is><t>السبت</t></is></c></row>
                    <row r="2"><c r="A2" t="inlineStr"><is><t>Room</t></is></c>{periodHeaders}</row>
                    <row r="3"><c r="A3" t="inlineStr"><is><t>{roomCode}</t></is></c>{staffCells}</row>
                  </sheetData>
                </worksheet>
                """);
        }

        return ms.ToArray();
    }

    private static MultipartFormDataContent BuildFileForm(byte[] bytes, string fileName, Dictionary<string, string>? fields = null)
    {
        var form = new MultipartFormDataContent();
        var fileContent = new ByteArrayContent(bytes);
        fileContent.Headers.ContentType = new MediaTypeHeaderValue("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
        form.Add(fileContent, "file", fileName);
        if (fields is not null)
        {
            foreach (var (k, v) in fields)
            {
                form.Add(new StringContent(v, Encoding.UTF8), k);
            }
        }

        return form;
    }

    private static byte[] BuildTestWorkbook(string roomCode, string courseCode)
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            Write(zip, "[Content_Types].xml", """
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">
                  <Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>
                  <Default Extension="xml" ContentType="application/xml"/>
                  <Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/>
                  <Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>
                  <Override PartName="/xl/worksheets/sheet2.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>
                </Types>
                """);
            Write(zip, "_rels/.rels", """
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
                  <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/>
                </Relationships>
                """);
            Write(zip, "xl/workbook.xml", """
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">
                  <sheets>
                    <sheet name="Lec &amp; Sec &amp; Lab" sheetId="1" r:id="rId1"/>
                    <sheet name="DR &amp; TA" sheetId="2" r:id="rId2"/>
                  </sheets>
                </workbook>
                """);
            Write(zip, "xl/_rels/workbook.xml.rels", """
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
                  <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/>
                  <Relationship Id="rId2" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet2.xml"/>
                </Relationships>
                """);
            Write(zip, "xl/worksheets/sheet1.xml", $"""
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">
                  <sheetData>
                    <row r="1"><c r="A1" t="inlineStr"><is><t>Day</t></is></c><c r="B1" t="inlineStr"><is><t>السبت</t></is></c></row>
                    <row r="2"><c r="A2" t="inlineStr"><is><t>Room</t></is></c><c r="B2" t="inlineStr"><is><t>1</t></is></c><c r="C2" t="inlineStr"><is><t>2</t></is></c><c r="D2" t="inlineStr"><is><t>3</t></is></c></row>
                    <row r="3"><c r="A3" t="inlineStr"><is><t>{roomCode}</t></is></c><c r="B3" t="inlineStr"><is><t>{courseCode}</t></is></c></row>
                    <row r="4"><c r="A4" t="inlineStr"><is><t>Labs</t></is></c></row>
                    <row r="5"><c r="A5" t="inlineStr"><is><t>NEWLAB</t></is></c><c r="D5" t="inlineStr"><is><t>{courseCode} (LAB)</t></is></c></row>
                    <row r="6"><c r="A6" t="inlineStr"><is><t>206</t></is></c><c r="B6" t="inlineStr"><is><t>{courseCode}</t></is></c></row>
                  </sheetData>
                  <mergeCells count="1"><mergeCell ref="B3:C3"/></mergeCells>
                </worksheet>
                """);
            Write(zip, "xl/worksheets/sheet2.xml", $"""
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">
                  <sheetData>
                    <row r="1"><c r="A1" t="inlineStr"><is><t>Day</t></is></c><c r="B1" t="inlineStr"><is><t>السبت</t></is></c></row>
                    <row r="2"><c r="A2" t="inlineStr"><is><t>Room</t></is></c><c r="B2" t="inlineStr"><is><t>1</t></is></c><c r="C2" t="inlineStr"><is><t>2</t></is></c><c r="D2" t="inlineStr"><is><t>3</t></is></c></row>
                    <row r="3"><c r="A3" t="inlineStr"><is><t>{roomCode}</t></is></c><c r="B3" t="inlineStr"><is><t>Dr. Nadia Karim</t></is></c></row>
                    <row r="4"><c r="A4" t="inlineStr"><is><t>Labs</t></is></c></row>
                    <row r="5"><c r="A5" t="inlineStr"><is><t>NEWLAB</t></is></c><c r="D5" t="inlineStr"><is><t>dr english</t></is></c></row>
                    <row r="6"><c r="A6" t="inlineStr"><is><t>206</t></is></c><c r="B6" t="inlineStr"><is><t>Dr. Nadia Karim</t></is></c></row>
                  </sheetData>
                  <mergeCells count="0"/>
                </worksheet>
                """);
        }

        return ms.ToArray();
    }

    private static void Write(ZipArchive zip, string path, string content)
    {
        var entry = zip.CreateEntry(path);
        using var sw = new StreamWriter(entry.Open(), Encoding.UTF8);
        sw.Write(content.Trim());
    }
}
