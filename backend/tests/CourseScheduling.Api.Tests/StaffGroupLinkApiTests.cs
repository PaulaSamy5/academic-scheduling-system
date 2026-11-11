using System.Net.Http.Json;
using System.Text.Json;
using CourseScheduling.Api.Features.CourseStaff;
using CourseScheduling.Api.Features.Offerings;
using CourseScheduling.Api.Features.Scheduling;
using CourseScheduling.Domain;
using CourseScheduling.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace CourseScheduling.Api.Tests;

/// <summary>R-STF-19: the Groups a Doctor or TA is responsible for are saved with the yearly staff, reach the offering, and fill TBA sessions.</summary>
[Collection("api")]
public class StaffGroupLinkApiTests(ApiFactory factory)
{
    private sealed record Setup(World World, Api Api, int CourseId, int Doctor, int Ta1, int Ta2);

    private async Task<Setup> StartAsync()
    {
        var world = await World.CreateAsync(factory, btGroups: 4);
        var api = new Api(await factory.SignedInClientAsync(), world);
        var n = Guid.NewGuid().ToString("N")[..6];
        var (courseId, doctor, ta1, ta2) = await factory.WithDbAsync(async db =>
        {
            var course = await db.Courses.FirstAsync(c => c.Code == world.CourseCode);
            course.Components = CourseComponents.All;
            var staff = new[]
            {
                new StaffMember { FullName = $"Dr Link {n}", CurrentRole = StaffRole.Doctor },
                new StaffMember { FullName = $"TA One {n}", CurrentRole = StaffRole.TeachingAssistant },
                new StaffMember { FullName = $"TA Two {n}", CurrentRole = StaffRole.TeachingAssistant },
            };
            db.Staff.AddRange(staff);
            await db.SaveChangesAsync();
            return (course.Id, staff[0].Id, staff[1].Id, staff[2].Id);
        });
        return new Setup(world, api, courseId, doctor, ta1, ta2);
    }

    private static YearStaffInput Doc(int id, params int[] groups) => new(id, null, [SessionType.Lecture], groups);
    private static YearStaffInput Ta(int id, SessionType type, params int[] groups) => new(id, null, [type], groups);

    private Task<HttpResponseMessage> SaveAsync(Setup s, params YearStaffInput[] people) =>
        s.Api.Http.PutAsJsonAsync($"/api/courses/{s.CourseId}/year-staff/{s.World.YearId}/save-to-term/{s.World.TermId}", new SaveYearStaffRequest(people), ApiFactory.Json);

    private static async Task<SaveToTermResultDto> OkAsync(HttpResponseMessage r)
    {
        await Api.Assert200(r);
        return (await r.Content.ReadFromJsonAsync<SaveToTermResultDto>(ApiFactory.Json))!;
    }

    private async Task<OfferingDto> OfferingAsync(Setup s) =>
        (await s.Api.Http.GetFromJsonAsync<List<OfferingDto>>($"/api/terms/{s.World.TermId}/offerings", ApiFactory.Json))!.Single(o => o.Id == s.World.OfferingId);

    private SessionDraft Lab(Setup s, int group, TeachingDay day, int start, IReadOnlyList<int>? staffIds = null) =>
        new(s.World.OfferingId, SessionType.Lab, false, day, start, 2, s.World.RoomIds[0],
            null, [new SessionGroupInput(group, Participation.Whole, null)], staffIds ?? [], RoomAssignment.Confirmed);

    [Fact]
    public async Task Saved_links_reach_the_offering_and_the_yearly_record()
    {
        var s = await StartAsync();
        var g = s.World.Bt;
        var result = await OkAsync(await SaveAsync(s, Doc(s.Doctor, g[0], g[1]), Ta(s.Ta1, SessionType.Lab, g[0]), Ta(s.Ta2, SessionType.Lab, g[1])));

        Assert.Equal([g[0], g[1]], result.Staff.Single(x => x.StaffId == s.Doctor).GroupIds!.Order());
        Assert.Equal([g[0]], result.Staff.Single(x => x.StaffId == s.Ta1).GroupIds);

        var offering = await OfferingAsync(s);
        Assert.Equal([g[0]], offering.Staff.Single(x => x.StaffId == s.Ta1).GroupIds);
        Assert.Equal([g[0], g[1]], offering.Staff.Single(x => x.StaffId == s.Doctor).GroupIds!.Order());

        var year = await s.Api.Http.GetFromJsonAsync<List<CourseYearStaffDto>>($"/api/academic-years/{s.World.YearId}/course-staff", ApiFactory.Json);
        Assert.Equal([g[1]], year!.Single(c => c.CourseId == s.CourseId).Staff.Single(x => x.StaffId == s.Ta2).GroupIds);
    }

    [Fact]
    public async Task Sessions_that_had_no_staff_get_the_teacher_responsible_for_their_group()
    {
        var s = await StartAsync();
        var g = s.World.Bt;
        var lab0 = await s.Api.CreateSessionAsync(Lab(s, g[0], TeachingDay.Sunday, 1));
        var lab1 = await s.Api.CreateSessionAsync(Lab(s, g[1], TeachingDay.Monday, 1));
        var lecture = await s.Api.CreateSessionAsync(s.Api.Draft([g[0], g[1]], TeachingDay.Tuesday, 3, room: 1));
        var unlinked = await s.Api.CreateSessionAsync(Lab(s, g[2], TeachingDay.Wednesday, 1));
        Assert.All(new[] { lab0, lab1, lecture, unlinked }, x => Assert.True(x.IsStaffPending));

        var result = await OkAsync(await SaveAsync(s, Doc(s.Doctor, g[0], g[1]), Ta(s.Ta1, SessionType.Lab, g[0]), Ta(s.Ta2, SessionType.Lab, g[1])));
        Assert.Equal(3, result.Offerings.Single().SessionsFilled);

        var timetable = await s.Api.TimetableAsync();
        string[] Names(int id) => timetable.Single(x => x.Id == id).Staff.Select(x => x.FullName).ToArray();
        Assert.StartsWith("TA One", Assert.Single(Names(lab0.Id)));
        Assert.StartsWith("TA Two", Assert.Single(Names(lab1.Id)));
        Assert.StartsWith("Dr Link", Assert.Single(Names(lecture.Id)));
        Assert.Empty(Names(unlinked.Id));   // nobody is responsible for that group: nothing is guessed
    }

    [Fact]
    public async Task A_session_that_already_has_staff_is_never_changed()
    {
        var s = await StartAsync();
        var g = s.World.Bt;
        await OkAsync(await SaveAsync(s, Ta(s.Ta2, SessionType.Lab, g[3])));   // Ta2 is on the offering, linked to another group
        var ta2OnOffering = (await OfferingAsync(s)).Staff.Single(x => x.StaffId == s.Ta2).Id;
        var lab = await s.Api.CreateSessionAsync(Lab(s, g[0], TeachingDay.Sunday, 1, [ta2OnOffering]));

        var result = await OkAsync(await SaveAsync(s, Ta(s.Ta1, SessionType.Lab, g[0]), Ta(s.Ta2, SessionType.Lab, g[3])));
        Assert.Equal(0, result.Offerings.Single().SessionsFilled);
        var after = (await s.Api.TimetableAsync()).Single(x => x.Id == lab.Id);
        Assert.StartsWith("TA Two", Assert.Single(after.Staff).FullName);
    }

    [Fact]
    public async Task A_TA_can_have_several_groups()
    {
        var s = await StartAsync();
        var saved = await OkAsync(await SaveAsync(s, Ta(s.Ta1, SessionType.Lab, s.World.Bt[0], s.World.Bt[1])));
        Assert.Equal(2, saved.Staff.Single(x => x.StaffId == s.Ta1).GroupIds!.Count);
    }

    [Fact]
    public async Task Two_TAs_of_the_same_component_cannot_share_a_group_but_a_Tutorial_and_a_Lab_TA_can()
    {
        var s = await StartAsync();
        var group = s.World.Bt[0];
        var refused = await SaveAsync(s, Ta(s.Ta1, SessionType.Lab, group), Ta(s.Ta2, SessionType.Lab, group));
        Assert.False(refused.IsSuccessStatusCode);
        Assert.Contains("already has a TA", await refused.Content.ReadAsStringAsync());

        await OkAsync(await SaveAsync(s, Ta(s.Ta1, SessionType.Lab, group), Ta(s.Ta2, SessionType.Tutorial, group)));
    }

    [Fact]
    public async Task A_group_of_another_academic_year_is_refused()
    {
        var s = await StartAsync();
        var other = await World.CreateAsync(factory, btGroups: 1);
        var r = await SaveAsync(s, Ta(s.Ta1, SessionType.Lab, other.Bt[0]));
        Assert.False(r.IsSuccessStatusCode);
        Assert.Contains("another academic year", await r.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Leaving_the_groups_out_keeps_what_a_person_has_and_an_empty_list_clears_it()
    {
        var s = await StartAsync();
        var group = s.World.Bt[0];
        await OkAsync(await SaveAsync(s, Ta(s.Ta1, SessionType.Lab, group)));

        var kept = await OkAsync(await SaveAsync(s, new YearStaffInput(s.Ta1, null, [SessionType.Lab], null)));
        Assert.Equal([group], kept.Staff.Single().GroupIds);

        var cleared = await OkAsync(await SaveAsync(s, Ta(s.Ta1, SessionType.Lab)));
        Assert.Empty(cleared.Staff.Single().GroupIds!);
    }

    [Fact]
    public async Task Removing_a_person_from_the_year_takes_their_links_with_them()
    {
        var s = await StartAsync();
        await OkAsync(await SaveAsync(s, Ta(s.Ta1, SessionType.Lab, s.World.Bt[0]), Ta(s.Ta2, SessionType.Lab, s.World.Bt[1])));
        await OkAsync(await SaveAsync(s, Ta(s.Ta2, SessionType.Lab, s.World.Bt[1])));
        var left = await factory.WithDbAsync(db => db.CourseYearStaffGroups.CountAsync(x => x.CourseYearStaff.CourseId == s.CourseId));
        Assert.Equal(1, left);
    }
}
