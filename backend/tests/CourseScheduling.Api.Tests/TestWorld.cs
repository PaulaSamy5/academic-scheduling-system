using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CourseScheduling.Api.Features.LectureSplitting;
using CourseScheduling.Api.Features.Scheduling;
using CourseScheduling.Domain;
using CourseScheduling.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace CourseScheduling.Api.Tests;

/// <summary>
/// One self-contained slice of data per test (its own academic year, term, programs, groups and course), so tests never see each other's rows
/// and can run in any order. Groups of the Business Technology program are "A".."P"; Business has its own groups.
/// </summary>
public sealed class World
{
    private static int _counter = 2000;

    public int YearId { get; init; }
    public int TermId { get; init; }
    public int BtId { get; init; }
    public int BusinessId { get; init; }
    public int OfferingId { get; init; }
    public string CourseCode { get; init; } = "";
    public List<int> Bt { get; init; } = [];          // A..P (ids in order)
    public List<int> Business { get; init; } = [];    // A..C
    public IReadOnlyList<int> RoomIds { get; init; } = [];

    public int[] BtRange(int from, int to) => Bt.Skip(from).Take(to - from + 1).ToArray();   // 0-based, inclusive: BtRange(0, 5) = A–F

    public static async Task<World> CreateAsync(ApiFactory f, int btGroups = 16, int businessGroups = 3, bool commonAudience = true)
    {
        var n = Interlocked.Increment(ref _counter);
        return await f.WithDbAsync(async db =>
        {
            var year = new AcademicYear { StartYear = n };
            var term = new Term { AcademicYear = year, Type = TermType.Fall };
            var bt = new AcademicProgram { Name = $"BT {n}" };
            var biz = new AcademicProgram { Name = $"Business {n}" };
            var course = new Course { Code = $"LSP {n}", Name = $"Lecture split test {n}" };
            var offering = new CourseOffering { Term = term, Course = course };
            offering.Audiences.Add(commonAudience
                ? new OfferingAudience { Level = 1 }                                   // common: reaches every program at Level 1
                : new OfferingAudience { Program = bt, Level = 1 });
            db.AddRange(year, term, bt, biz, course, offering);
            await db.SaveChangesAsync();

            StudentGroup Make(AcademicProgram p, string name) => new() { AcademicYearId = year.Id, Name = name, ProgramId = p.Id, Level = 1 };
            var btRows = Enumerable.Range(0, btGroups).Select(i => Make(bt, ((char)('A' + i)).ToString())).ToList();
            var bizRows = Enumerable.Range(0, businessGroups).Select(i => Make(biz, ((char)('A' + i)).ToString())).ToList();
            db.Groups.AddRange(btRows.Concat(bizRows));
            await db.SaveChangesAsync();

            return new World
            {
                YearId = year.Id, TermId = term.Id, BtId = bt.Id, BusinessId = biz.Id, OfferingId = offering.Id, CourseCode = course.Code,
                Bt = btRows.Select(g => g.Id).ToList(), Business = bizRows.Select(g => g.Id).ToList(),
                RoomIds = await db.Rooms.OrderBy(r => r.Id).Select(r => r.Id).ToListAsync(),
            };
        });
    }

    // ── URLs ─────────────────────────────────────────────────────────────────────────────────────────

    public string PlanUrl(int? programId = null, string suffix = "", int offeringId = 0) =>
        $"/api/terms/{TermId}/offerings/{(offeringId == 0 ? OfferingId : offeringId)}/lecture-split{suffix}?programId={programId ?? BtId}&level=1";
}

/// <summary>Typed helpers over the real HTTP API, so each test reads as the user's steps.</summary>
public sealed class Api(HttpClient http, World w)
{
    public HttpClient Http => http;

    public static LectureBatchInputDto Batch(IEnumerable<int> groupIds, int? id = null, string? label = null) => new(id, label, groupIds.ToList());

    public async Task<LectureSplitPlanDto> GetPlanAsync(int? programId = null) =>
        (await http.GetFromJsonAsync<LectureSplitPlanDto>(w.PlanUrl(programId), ApiFactory.Json))!;

    public async Task<LectureSplitPreviewDto> PreviewAsync(IEnumerable<LectureBatchInputDto> batches, int? programId = null)
    {
        var r = await http.PostAsJsonAsync(w.PlanUrl(programId, "/preview"), new PreviewLectureSplitRequest(batches.ToList()), ApiFactory.Json);
        r.EnsureSuccessStatusCode();
        return (await r.Content.ReadFromJsonAsync<LectureSplitPreviewDto>(ApiFactory.Json))!;
    }

    public Task<HttpResponseMessage> SaveRawAsync(SaveLectureSplitRequest request, int? programId = null) =>
        http.PutAsJsonAsync(w.PlanUrl(programId), request, ApiFactory.Json);

    /// <summary>Creates a plan (version 0) and returns it; fails the test if the server refuses.</summary>
    public async Task<LectureSplitPlanDto> CreatePlanAsync(IEnumerable<LectureBatchInputDto> batches, int? programId = null)
    {
        var r = await SaveRawAsync(new SaveLectureSplitRequest(0, null, batches.ToList()), programId);
        await Assert200(r);
        return (await r.Content.ReadFromJsonAsync<LectureSplitPlanDto>(ApiFactory.Json))!;
    }

    /// <summary>The example distribution: A–F, G–K, L–P (BT).</summary>
    public Task<LectureSplitPlanDto> CreateThreeLecturePlanAsync() =>
        CreatePlanAsync([Batch(w.BtRange(0, 5)), Batch(w.BtRange(6, 10)), Batch(w.BtRange(11, 15))]);

    public async Task<LectureSplitPlanDto> SavePlanAsync(LectureSplitPlanDto current, IEnumerable<LectureBatchInputDto> batches, string? hash = null,
        IReadOnlyList<RemovalResolutionDto>? resolutions = null, IReadOnlyList<LinkSessionDto>? links = null)
    {
        var r = await SaveRawAsync(new SaveLectureSplitRequest(current.Version, hash, batches.ToList(), resolutions, links), current.ProgramId);
        await Assert200(r);
        return (await r.Content.ReadFromJsonAsync<LectureSplitPlanDto>(ApiFactory.Json))!;
    }

    public Task<HttpResponseMessage> PostSessionRawAsync(SessionDraft draft) => http.PostAsJsonAsync($"/api/terms/{w.TermId}/sessions", draft, ApiFactory.Json);

    public async Task<SessionDto> CreateSessionAsync(SessionDraft draft)
    {
        var r = await PostSessionRawAsync(draft);
        await Assert200(r);
        return (await r.Content.ReadFromJsonAsync<SessionDto>(ApiFactory.Json))!;
    }

    public Task<HttpResponseMessage> PutSessionRawAsync(int id, SessionDraft draft) => http.PutAsJsonAsync($"/api/sessions/{id}", draft, ApiFactory.Json);

    public async Task<SessionDto> UpdateSessionAsync(int id, SessionDraft draft)
    {
        var r = await PutSessionRawAsync(id, draft);
        await Assert200(r);
        return (await r.Content.ReadFromJsonAsync<SessionDto>(ApiFactory.Json))!;
    }

    /// <summary>A lecture draft (2 periods) on the given slot, in the given room, with whole groups and no staff (TBA).</summary>
    public SessionDraft Draft(IEnumerable<int> groups, TeachingDay day, int start, int room, int? batchId = null, int periods = 2, SessionType type = SessionType.Lecture) =>
        new(w.OfferingId, type, false, day, start, periods, w.RoomIds[room], null,
            groups.Select(g => new SessionGroupInput(g, Participation.Whole, null)).ToList(), [], RoomAssignment.Confirmed, batchId);

    public async Task<List<SessionDto>> TimetableAsync() =>
        (await http.GetFromJsonAsync<TimetableDto>($"/api/terms/{w.TermId}/timetable", ApiFactory.Json))!.Sessions.ToList();

    public static async Task Assert200(HttpResponseMessage r)
    {
        if (!r.IsSuccessStatusCode)
        {
            Assert.Fail($"Expected success but got {(int)r.StatusCode}: {await r.Content.ReadAsStringAsync()}");
        }
    }

    /// <summary>The error a refused request carries: HTTP status, the title, and our problem code (and any current hash/version) from "details".</summary>
    public static async Task<(HttpStatusCode Status, string Title, string? Code, JsonElement Details)> ProblemAsync(HttpResponseMessage r)
    {
        var body = await r.Content.ReadFromJsonAsync<JsonElement>();
        var title = body.TryGetProperty("title", out var t) ? t.GetString() ?? "" : "";
        if (!body.TryGetProperty("details", out var d))
        {
            return (r.StatusCode, title, null, default);
        }

        string? code = d.ValueKind == JsonValueKind.Object && d.TryGetProperty("code", out var c) ? c.GetString()
            : d.ValueKind == JsonValueKind.Array ? "issues" : null;
        return (r.StatusCode, title, code, d);
    }

    public static IEnumerable<string> IssueCodes(JsonElement details) =>
        details.TryGetProperty("issues", out var issues) ? issues.EnumerateArray().Select(i => i.GetProperty("code").GetString()!) : [];
}
