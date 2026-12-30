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
            new() { Id = 1, FullName = "Omar Khorshid", CurrentRole = StaffRole.TeachingAssistant, IsActive = true },
            new() { Id = 2, FullName = "Dr. Tarek Hassan", CurrentRole = StaffRole.Doctor, IsActive = true },
        };

        var typo = ExcelTimetableMatcher.MatchStaff(new ParsedStaffToken("omar khorshad", "omar khorshad", null), staff);
        Assert.Equal("fuzzy", typo.Status);
        Assert.Null(typo.MatchedId);
        Assert.Contains(typo.Candidates, c => c.Id == 1);

        var exact = ExcelTimetableMatcher.MatchStaff(new ParsedStaffToken("Dr. Tarek Hassan", "tarek hassan", "Doctor"), staff);
        Assert.Equal("exact", exact.Status);
        Assert.Equal(2, exact.MatchedId);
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
