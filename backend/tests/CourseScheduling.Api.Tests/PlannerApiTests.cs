using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CourseScheduling.Api.Features.Planner;
using CourseScheduling.Api.Features.Scheduling;
using CourseScheduling.Domain;
using CourseScheduling.Domain.Entities;
using CourseScheduling.Domain.Planning;
using Microsoft.EntityFrameworkCore;

namespace CourseScheduling.Api.Tests;

/// <summary>The AI Timetable Planner over real HTTP: drafts never touch the official timetable, only a confirmed and re-validated apply does.</summary>
[Collection("api")]
public class PlannerApiTests(ApiFactory factory)
{
    private sealed record Setup(World World, Api Api, int CourseId, int Doctor, int Ta, int DoctorOffering, int TaOffering);

    private static readonly PlannerConfig Fast = new() { Iterations = 300, TimeLimitMs = 6000 };

    private async Task<Setup> StartAsync(int groups = 4, Action<Course>? configure = null)
    {
        var world = await World.CreateAsync(factory, btGroups: groups);
        var api = new Api(await factory.SignedInClientAsync(), world);
        var n = Guid.NewGuid().ToString("N")[..6];
        var data = await factory.WithDbAsync(async db =>
        {
            var course = await db.Courses.FirstAsync(c => c.Code == world.CourseCode);
            course.Components = CourseComponents.All;
            configure?.Invoke(course);
            var doctor = new StaffMember { FullName = $"Dr Plan {n}", CurrentRole = StaffRole.Doctor };
            var ta = new StaffMember { FullName = $"TA Plan {n}", CurrentRole = StaffRole.TeachingAssistant };
            db.Staff.AddRange(doctor, ta);
            await db.SaveChangesAsync();
            var dOff = new OfferingStaff { OfferingId = world.OfferingId, StaffMemberId = doctor.Id, RoleAtAssignment = StaffRole.Doctor, IsPrimaryDoctor = true, Components = TeachingComponents.Lecture };
            var tOff = new OfferingStaff { OfferingId = world.OfferingId, StaffMemberId = ta.Id, RoleAtAssignment = StaffRole.TeachingAssistant, Components = TeachingComponents.Tutorial | TeachingComponents.Lab };
            db.OfferingStaff.AddRange(dOff, tOff);
            await db.SaveChangesAsync();
            return (course.Id, doctor.Id, ta.Id, dOff.Id, tOff.Id);
        });
        return new Setup(world, api, data.Item1, data.Item2, data.Item3, data.Item4, data.Item5);
    }

    private static PlannerScopeDto BtScope(Setup s) => new([s.World.BtId], [1]);

    private async Task<PlannerGenerateDto> GenerateAsync(Setup s, PlannerConfig? config = null, PlannerScopeDto? scope = null, IReadOnlyList<PlacementDto>? pinned = null)
    {
        var r = await s.Api.Http.PostAsJsonAsync($"/api/terms/{s.World.TermId}/planner/generate",
            new PlannerRunRequest(scope ?? BtScope(s), config ?? Fast, pinned), ApiFactory.Json);
        await Api.Assert200(r);
        return (await r.Content.ReadFromJsonAsync<PlannerGenerateDto>(ApiFactory.Json))!;
    }

    private static List<PlacementDto> Dtos(PlanCandidate c) => c.Placements.Select(p => new PlacementDto(p.Key, p.Day, p.StartPeriod, p.RoomId)).ToList();

    private Task<int> SessionCountAsync(Setup s) => factory.WithDbAsync(db => db.Sessions.CountAsync(x => x.TermId == s.World.TermId));

    private Task<HttpResponseMessage> ApplyAsync(Setup s, IReadOnlyList<PlacementDto> placements, bool confirm = true, PlannerConfig? config = null) =>
        s.Api.Http.PostAsJsonAsync($"/api/terms/{s.World.TermId}/planner/apply", new PlannerApplyRequest(BtScope(s), config ?? Fast, placements, confirm), ApiFactory.Json);

    // 1 ─ the demand comes from the course's components and groups; candidates are valid
    [Fact]
    public async Task Generate_builds_units_from_the_course_and_returns_valid_candidates_without_changing_the_timetable()
    {
        var s = await StartAsync();
        var before = await SessionCountAsync(s);
        var result = await GenerateAsync(s);

        // 1 lecture for the 4 groups + 4 tutorials + 4 labs
        Assert.Equal(9, result.Units.Count);
        Assert.Equal(1, result.Units.Count(u => u.Type == SessionType.Lecture));
        Assert.All(result.Units, u => Assert.True(u.IsNew));
        Assert.False(result.Blocked);
        Assert.NotEmpty(result.Candidates);

        foreach (var c in result.Candidates)
        {
            Assert.Empty(c.Unscheduled);
            var check = await s.Api.Http.PostAsJsonAsync($"/api/terms/{s.World.TermId}/planner/validate", new PlannerValidateRequest(BtScope(s), Fast, Dtos(c)), ApiFactory.Json);
            await Api.Assert200(check);
            var verdict = (await check.Content.ReadFromJsonAsync<PlannerValidateDto>(ApiFactory.Json))!;
            Assert.True(verdict.IsValid, string.Join("; ", verdict.Units.SelectMany(u => u.Issues).Select(i => i.Message)));
        }

        Assert.Equal(before, await SessionCountAsync(s));   // generating is read-only
    }

    // 16 ─ a draft is saved without touching the official timetable
    [Fact]
    public async Task Saving_a_draft_never_changes_the_official_timetable_and_it_can_be_loaded_updated_and_deleted()
    {
        var s = await StartAsync();
        var result = await GenerateAsync(s);
        var before = await SessionCountAsync(s);
        var payload = JsonSerializer.SerializeToElement(new { candidates = result.Candidates, working = Dtos(result.Candidates[0]), selected = result.Candidates[0].Id }, ApiFactory.Json);

        var created = await s.Api.Http.PostAsJsonAsync($"/api/terms/{s.World.TermId}/planner/drafts", new SavePlanDraftRequest("First try", payload), ApiFactory.Json);
        await Api.Assert200(created);
        var draft = (await created.Content.ReadFromJsonAsync<PlanDraftDto>(ApiFactory.Json))!;
        Assert.Equal("First try", draft.Name);

        var loaded = (await s.Api.Http.GetFromJsonAsync<PlanDraftDto>($"/api/planner/drafts/{draft.Id}", ApiFactory.Json))!;
        Assert.Equal(result.Candidates[0].Id, loaded.Payload.GetProperty("selected").GetString());

        var renamed = await s.Api.Http.PutAsJsonAsync($"/api/terms/{s.World.TermId}/planner/drafts/{draft.Id}", new SavePlanDraftRequest("Renamed", payload), ApiFactory.Json);
        await Api.Assert200(renamed);
        var list = (await s.Api.Http.GetFromJsonAsync<List<PlanDraftSummaryDto>>($"/api/terms/{s.World.TermId}/planner/drafts", ApiFactory.Json))!;
        Assert.Equal("Renamed", Assert.Single(list).Name);

        Assert.Equal(before, await SessionCountAsync(s));

        Assert.Equal(HttpStatusCode.NoContent, (await s.Api.Http.DeleteAsync($"/api/planner/drafts/{draft.Id}")).StatusCode);
        Assert.Empty((await s.Api.Http.GetFromJsonAsync<List<PlanDraftSummaryDto>>($"/api/terms/{s.World.TermId}/planner/drafts", ApiFactory.Json))!);
        Assert.Equal(before, await SessionCountAsync(s));
    }

    // 17 ─ a confirmed, valid apply writes the sessions and nothing else
    [Fact]
    public async Task Apply_creates_the_planned_sessions_with_their_groups_and_staff()
    {
        var s = await StartAsync();
        var candidate = (await GenerateAsync(s)).Candidates[0];
        var response = await ApplyAsync(s, Dtos(candidate));
        await Api.Assert200(response);
        var done = (await response.Content.ReadFromJsonAsync<PlannerApplyDto>(ApiFactory.Json))!;
        Assert.Equal(9, done.Created);
        Assert.Equal(0, done.Updated);

        var timetable = await s.Api.TimetableAsync();
        Assert.Equal(9, timetable.Count);
        Assert.DoesNotContain(timetable.SelectMany(t => t.Issues), i => i.Severity == CourseScheduling.Domain.Scheduling.IssueSeverity.Conflict);
        var lecture = Assert.Single(timetable, t => t.Type == SessionType.Lecture);
        Assert.Equal(4, lecture.Groups.Count);
        Assert.StartsWith("Dr Plan", Assert.Single(lecture.Staff).FullName);
        Assert.All(timetable.Where(t => t.Type != SessionType.Lecture), t => Assert.StartsWith("TA Plan", Assert.Single(t.Staff).FullName));

        // what is on the timetable now is what was planned
        foreach (var p in candidate.Placements)
        {
            Assert.Contains(timetable, t => t.Day == p.Day && t.StartPeriod == p.StartPeriod && t.RoomId == p.RoomId);
        }
    }

    // 18 ─ an invalid apply is refused and changes nothing
    [Fact]
    public async Task Apply_is_refused_with_nothing_changed_when_the_draft_breaks_a_rule()
    {
        var s = await StartAsync();
        var candidate = (await GenerateAsync(s)).Candidates[0];
        var edited = Dtos(candidate);
        // put two of the same group's sessions in the same slot
        var first = edited[0];
        edited[1] = edited[1] with { Day = first.Day, StartPeriod = first.StartPeriod, RoomId = first.RoomId };
        var before = await SessionCountAsync(s);

        var response = await ApplyAsync(s, edited);
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(before, await SessionCountAsync(s));
    }

    [Fact]
    public async Task Apply_needs_an_explicit_confirmation()
    {
        var s = await StartAsync();
        var candidate = (await GenerateAsync(s)).Candidates[0];
        var response = await ApplyAsync(s, Dtos(candidate), confirm: false);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0, await SessionCountAsync(s));
    }

    [Fact]
    public async Task Apply_refuses_a_session_that_is_not_part_of_the_plan()
    {
        var s = await StartAsync();
        var candidate = (await GenerateAsync(s)).Candidates[0];
        var edited = Dtos(candidate);
        edited.Add(new PlacementDto("N:0:Lecture:forged", TeachingDay.Sunday, 1, s.World.RoomIds[0]));
        var response = await ApplyAsync(s, edited);
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(0, await SessionCountAsync(s));
    }

    // existing sessions: moved, but groups, staff, type and length are kept
    [Fact]
    public async Task Replanning_an_existing_session_changes_only_its_time_and_room()
    {
        var s = await StartAsync(groups: 2);
        var session = await s.Api.CreateSessionAsync(new SessionDraft(s.World.OfferingId, SessionType.Lecture, false, TeachingDay.Thursday, 6, 2, s.World.RoomIds[0], null,
            s.World.Bt.Take(2).Select(g => new SessionGroupInput(g, Participation.Whole, null)).ToList(), [s.DoctorOffering], RoomAssignment.Confirmed));

        var result = await GenerateAsync(s, scope: new PlannerScopeDto([s.World.BtId], [1], null, true, false));
        var unit = Assert.Single(result.Units);
        Assert.Equal(session.Id, unit.SessionId);
        Assert.False(unit.IsNew);
        var candidate = result.Candidates[0];

        // force a move to a different day so the change is visible
        var target = new PlacementDto(unit.Key, TeachingDay.Sunday, 3, s.World.RoomIds[1]);
        var response = await ApplyAsync(s, [target], config: Fast);
        await Api.Assert200(response);

        var after = (await s.Api.TimetableAsync()).Single(t => t.Id == session.Id);
        Assert.Equal(TeachingDay.Sunday, after.Day);
        Assert.Equal(3, after.StartPeriod);
        Assert.Equal(2, after.PeriodCount);
        Assert.Equal(SessionType.Lecture, after.Type);
        Assert.Equal(2, after.Groups.Count);
        Assert.Equal(s.Doctor, Assert.Single(after.Staff).StaffId);
        Assert.NotEmpty(candidate.Placements);
    }

    // 7 ─ confirmed availability reaches the API
    [Fact]
    public async Task Confirmed_availability_is_respected_by_every_candidate()
    {
        var s = await StartAsync();
        await factory.WithDbAsync(async db =>
        {
            var doctor = await db.Staff.Include(x => x.AvailableDays).FirstAsync(x => x.Id == s.Doctor);
            doctor.AvailabilityStatus = AvailabilityStatus.Confirmed;
            doctor.AvailableDays = [new StaffAvailableDay { Day = TeachingDay.Monday }, new StaffAvailableDay { Day = TeachingDay.Tuesday }];
            await db.SaveChangesAsync();
        });

        var result = await GenerateAsync(s);
        var lecture = result.Units.Single(u => u.Type == SessionType.Lecture);
        foreach (var c in result.Candidates)
        {
            var placed = c.Placements.Single(p => p.Key == lecture.Key);
            Assert.True(placed.Day is TeachingDay.Monday or TeachingDay.Tuesday, placed.Day.ToString());
        }
    }

    // 10 ─ Lecture Splitting: each lecture (batch) is its own unit with its own planned groups
    [Fact]
    public async Task Lecture_batches_become_separate_units_and_keep_their_link_when_applied()
    {
        var s = await StartAsync(groups: 4, c => c.Components = TeachingComponents.Lecture);
        var g = s.World.Bt;
        var plan = await s.Api.CreatePlanAsync([Api.Batch([g[0], g[1]]), Api.Batch([g[2], g[3]])]);

        var result = await GenerateAsync(s);
        var lectures = result.Units.Where(u => u.Type == SessionType.Lecture).ToList();
        Assert.Equal(2, lectures.Count);
        Assert.Equal([[g[0], g[1]], [g[2], g[3]]], lectures.Select(u => u.Groups.Select(x => x.GroupId).Order().ToArray()).OrderBy(x => x[0]).ToArray());
        Assert.All(lectures, u => Assert.NotNull(u.LectureBatchId));
        Assert.All(lectures, u => Assert.Equal(2, u.PlannedGroupIds!.Count));
        Assert.Equal(plan.Batches.Select(b => b.Id).Order(), lectures.Select(u => u.LectureBatchId!.Value).Order());

        await Api.Assert200(await ApplyAsync(s, Dtos(result.Candidates[0])));
        var timetable = await s.Api.TimetableAsync();
        Assert.Equal(2, timetable.Count(t => t.LectureBatch is not null));
        Assert.All(timetable, t => Assert.Equal(2, t.Groups.Count));
    }

    // 6 ─ an impossible request is explained, not silently relaxed
    [Fact]
    public async Task An_impossible_hard_rule_blocks_generation_and_says_why()
    {
        var s = await StartAsync(groups: 4);
        // the course has labs but no lab room is active: a complete timetable is impossible, so the run is blocked instead of putting labs in lecture rooms
        await factory.WithDbAsync(async db =>
        {
            foreach (var room in await db.Rooms.Where(r => r.Type == RoomType.Lab).ToListAsync()) room.IsActive = false;
            await db.SaveChangesAsync();
        });

        try
        {
            var result = await GenerateAsync(s);
            Assert.True(result.Blocked);
            Assert.Empty(result.Candidates);
            Assert.Contains(result.Diagnostics, d => d.Severity == DiagnosticSeverity.Blocker && d.Code == "NoRooms");
        }
        finally
        {
            await factory.WithDbAsync(async db =>
            {
                foreach (var room in await db.Rooms.Where(r => r.Type == RoomType.Lab).ToListAsync()) room.IsActive = true;
                await db.SaveChangesAsync();
            });
        }
    }

    [Fact]
    public async Task Preview_lists_what_would_be_planned_and_changes_nothing()
    {
        var s = await StartAsync();
        var r = await s.Api.Http.PostAsJsonAsync($"/api/terms/{s.World.TermId}/planner/preview", new PlannerRunRequest(BtScope(s), Fast), ApiFactory.Json);
        await Api.Assert200(r);
        var preview = (await r.Content.ReadFromJsonAsync<PlannerPreviewDto>(ApiFactory.Json))!;
        Assert.Equal(9, preview.Units.Count);
        Assert.Equal(9, preview.NewUnits);
        Assert.Equal(0, preview.ExistingUnits);
        Assert.Equal(0, await SessionCountAsync(s));
    }

    // 15 ─ regeneration keeps what the administrator fixed
    [Fact]
    public async Task Regeneration_keeps_a_pinned_session_where_it_was_put()
    {
        var s = await StartAsync();
        var first = await GenerateAsync(s);
        var lecture = first.Units.Single(u => u.Type == SessionType.Lecture);
        var pin = new PlacementDto(lecture.Key, TeachingDay.Thursday, 4, s.World.RoomIds[0]);
        var again = await GenerateAsync(s, pinned: [pin]);
        Assert.All(again.Candidates, c =>
        {
            var p = c.Placements.Single(x => x.Key == lecture.Key);
            Assert.Equal((pin.Day, pin.StartPeriod), (p.Day, p.StartPeriod));
        });
    }

    [Fact]
    public async Task Generation_is_reproducible_over_the_api()
    {
        var s = await StartAsync();
        var one = await GenerateAsync(s);
        var two = await GenerateAsync(s);
        Assert.Equal(one.Candidates.Select(c => c.Placements), two.Candidates.Select(c => c.Placements));
    }
}
