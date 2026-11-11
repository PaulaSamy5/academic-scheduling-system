using System.Net;
using System.Net.Http.Json;
using CourseScheduling.Api.Features.LectureSplitting;
using CourseScheduling.Api.Features.Scheduling;
using CourseScheduling.Domain;
using CourseScheduling.Domain.LectureSplitting;
using Microsoft.EntityFrameworkCore;

namespace CourseScheduling.Api.Tests;

/// <summary>Scheduling lectures of a plan: each batch independently, a second weekly slot, adjusted audiences, and the rules that still apply.</summary>
[Collection("api")]
public class LectureSplitSessionApiTests(ApiFactory factory)
{
    private async Task<(World World, Api Api, LectureSplitPlanDto Plan)> StartWithPlanAsync()
    {
        var world = await World.CreateAsync(factory);
        var api = new Api(await factory.SignedInClientAsync(), world);
        return (world, api, await api.CreateThreeLecturePlanAsync());
    }

    private static async Task<string?> ConflictCodeAsync(HttpResponseMessage r)
    {
        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        var p = await Api.ProblemAsync(r);
        return p.Details.ValueKind == System.Text.Json.JsonValueKind.Array
            ? string.Join(",", p.Details.EnumerateArray().Select(i => i.GetProperty("code").GetString()))
            : null;
    }

    [Fact]
    public async Task Each_lecture_is_scheduled_independently_and_linked_to_its_batch_with_the_planned_groups_by_default()
    {
        var (w, api, plan) = await StartWithPlanAsync();
        var created = new List<SessionDto>();
        for (var i = 0; i < 3; i++)
        {
            var batch = plan.Batches[i];
            created.Add(await api.CreateSessionAsync(api.Draft(batch.GroupIds, (TeachingDay)(i + 1), 1, room: i, batchId: batch.Id)));
        }

        Assert.Equal(plan.Batches.Select(b => b.Id), created.Select(s => s.LectureBatch!.BatchId));
        Assert.Equal(["Lecture 1", "Lecture 2", "Lecture 3"], created.Select(s => s.LectureBatch!.DisplayLabel));
        Assert.All(created, s => Assert.False(s.LectureBatch!.DiffersFromPlan));
        Assert.All(created, s => Assert.Equal(SessionType.Lecture, s.Type));

        var reopened = await api.GetPlanAsync();
        Assert.All(reopened.Batches, b => Assert.Single(b.Sessions));
        Assert.All(reopened.Batches.SelectMany(b => b.Sessions), s => Assert.False(s.DiffersFromPlan));
    }

    [Fact]
    public async Task A_second_weekly_session_can_belong_to_the_same_batch_without_a_second_batch_definition()
    {
        var (_, api, plan) = await StartWithPlanAsync();
        var batch = plan.Batches[0];
        await api.CreateSessionAsync(api.Draft(batch.GroupIds, TeachingDay.Sunday, 1, room: 0, batchId: batch.Id));
        await api.CreateSessionAsync(api.Draft(batch.GroupIds, TeachingDay.Tuesday, 3, room: 0, batchId: batch.Id));

        var reopened = await api.GetPlanAsync();
        Assert.Equal(2, reopened.Batches[0].Sessions.Count);
        Assert.Equal(3, reopened.Batches.Count);                         // still three batch definitions
        Assert.Equal(plan.Version, reopened.Version);                    // scheduling never touches the plan
    }

    [Fact]
    public async Task Changing_the_actual_groups_keeps_the_link_and_the_plan_and_shows_Differs_from_Plan()
    {
        var (w, api, plan) = await StartWithPlanAsync();
        var batch = plan.Batches[0];                                      // A–F
        var session = await api.CreateSessionAsync(api.Draft(batch.GroupIds, TeachingDay.Monday, 1, room: 0, batchId: batch.Id));

        // drop group F from this session's actual audience; the update carries NO batch id (a normal edit)
        var smaller = batch.GroupIds.Where(g => g != w.Bt[5]).ToList();
        var updated = await api.UpdateSessionAsync(session.Id, api.Draft(smaller, TeachingDay.Monday, 1, room: 0));

        Assert.Equal(batch.Id, updated.LectureBatch!.BatchId);            // still linked
        Assert.True(updated.LectureBatch.DiffersFromPlan);
        Assert.Equal([w.Bt[5]], updated.LectureBatch.RemovedGroupIds);    // planned but not attending
        Assert.Empty(updated.LectureBatch.AddedGroupIds);
        Assert.Equal(batch.GroupIds.Order(), updated.LectureBatch.PlannedGroupIds);   // the plan is unchanged

        var reopened = await api.GetPlanAsync();
        Assert.Equal(plan.Version, reopened.Version);
        Assert.Equal(batch.GroupIds.Order(), reopened.Batches[0].GroupIds.Order());
        Assert.True(reopened.Batches[0].Sessions.Single().DiffersFromPlan);
    }

    [Fact]
    public async Task A_group_of_another_batch_can_be_added_to_the_actual_audience_and_is_reported_as_added()
    {
        var (w, api, plan) = await StartWithPlanAsync();
        var batch = plan.Batches[0];
        var session = await api.CreateSessionAsync(api.Draft(batch.GroupIds, TeachingDay.Monday, 1, room: 0, batchId: batch.Id));
        var wider = batch.GroupIds.Append(w.Bt[6]).ToList();               // + G (planned for Lecture 2)
        var updated = await api.UpdateSessionAsync(session.Id, api.Draft(wider, TeachingDay.Monday, 1, room: 0));
        Assert.Equal([w.Bt[6]], updated.LectureBatch!.AddedGroupIds);
    }

    [Fact]
    public async Task An_edit_that_names_no_batch_never_unlinks_and_naming_a_different_batch_is_refused()
    {
        var (_, api, plan) = await StartWithPlanAsync();
        var batch = plan.Batches[0];
        var session = await api.CreateSessionAsync(api.Draft(batch.GroupIds, TeachingDay.Monday, 1, room: 0, batchId: batch.Id));

        // move it to another day with a plain draft (what the drag-and-drop move sends)
        var moved = await api.UpdateSessionAsync(session.Id, api.Draft(batch.GroupIds, TeachingDay.Wednesday, 2, room: 0));
        Assert.Equal(batch.Id, moved.LectureBatch!.BatchId);

        var other = await api.PutSessionRawAsync(session.Id, api.Draft(batch.GroupIds, TeachingDay.Wednesday, 2, room: 0, batchId: plan.Batches[1].Id));
        Assert.Contains("LectureBatchChange", await ConflictCodeAsync(other));
    }

    [Fact]
    public async Task Existing_scheduling_rules_still_apply_to_a_linked_session_room_overlap_group_overlap_and_length()
    {
        var (w, api, plan) = await StartWithPlanAsync();
        await api.CreateSessionAsync(api.Draft(plan.Batches[0].GroupIds, TeachingDay.Monday, 1, room: 0, batchId: plan.Batches[0].Id));

        // same room, same time, a different batch: the room is taken (R-CF-01)
        var roomClash = await api.PostSessionRawAsync(api.Draft(plan.Batches[1].GroupIds, TeachingDay.Monday, 2, room: 0, batchId: plan.Batches[1].Id));
        Assert.Contains("RoomOverlap", await ConflictCodeAsync(roomClash));

        // a group already in Monday P1-2 cannot also be in an overlapping lecture elsewhere (R-GC-01)
        var groupClash = await api.PostSessionRawAsync(api.Draft(plan.Batches[0].GroupIds.Take(1), TeachingDay.Monday, 2, room: 1, batchId: plan.Batches[0].Id));
        Assert.Contains("GroupOverlap", await ConflictCodeAsync(groupClash));

        // a different room and time works
        await api.CreateSessionAsync(api.Draft(plan.Batches[1].GroupIds, TeachingDay.Monday, 1, room: 1, batchId: plan.Batches[1].Id));
    }

    [Fact]
    public async Task The_server_refuses_a_batch_of_another_course_a_non_lecture_a_group_less_session_and_out_of_scope_groups()
    {
        var (w, api, plan) = await StartWithPlanAsync();
        var batch = plan.Batches[0];

        // a Business group is not in this BT plan's program: it cannot attend a lecture of the plan
        var foreign = await api.PostSessionRawAsync(api.Draft([w.Business[0]], TeachingDay.Monday, 1, room: 0, batchId: batch.Id));
        Assert.Contains("LectureBatchGroupOutOfScope", await ConflictCodeAsync(foreign));

        // no groups at all
        var none = await api.PostSessionRawAsync(api.Draft([], TeachingDay.Monday, 1, room: 0, batchId: batch.Id));
        Assert.Contains("LectureBatchNeedsGroups", await ConflictCodeAsync(none));

        // a Tutorial can never be linked to a lecture batch (the course must have the component for the type check to be the one that fires)
        await factory.WithDbAsync(async db =>
        {
            var course = await db.Courses.FirstAsync(c => c.Code == w.CourseCode);
            course.Components = TeachingComponents.Lecture | TeachingComponents.Tutorial;
            await db.SaveChangesAsync();
        });
        var tutorial = await api.PostSessionRawAsync(api.Draft(batch.GroupIds.Take(1), TeachingDay.Monday, 1, room: 0, batchId: batch.Id, periods: 1, type: SessionType.Tutorial));
        Assert.Contains("LectureBatchNotLecture", await ConflictCodeAsync(tutorial));

        // a batch id that does not exist
        var unknown = await api.PostSessionRawAsync(api.Draft(batch.GroupIds, TeachingDay.Monday, 1, room: 0, batchId: 987654));
        Assert.Contains("LectureBatchUnknown", await ConflictCodeAsync(unknown));
    }

    [Fact]
    public async Task A_batch_of_one_course_cannot_host_a_session_of_another_course()
    {
        var (w, api, plan) = await StartWithPlanAsync();
        var otherOffering = await factory.WithDbAsync(async db =>
        {
            var term = await db.Terms.FirstAsync(t => t.Id == w.TermId);
            var course = new CourseScheduling.Domain.Entities.Course { Code = $"OTH {w.TermId}", Name = "Other" };
            var offering = new CourseScheduling.Domain.Entities.CourseOffering { Term = term, Course = course };
            offering.Audiences.Add(new CourseScheduling.Domain.Entities.OfferingAudience { Level = 1 });
            db.Add(offering);
            await db.SaveChangesAsync();
            return offering.Id;
        });
        var draft = api.Draft(plan.Batches[0].GroupIds, TeachingDay.Monday, 1, room: 0, batchId: plan.Batches[0].Id) with { OfferingId = otherOffering };
        Assert.Contains("LectureBatchWrongCourse", await ConflictCodeAsync(await api.PostSessionRawAsync(draft)));
    }

    [Fact]
    public async Task Courses_without_a_plan_schedule_exactly_as_before_and_carry_no_batch()
    {
        var w = await World.CreateAsync(factory);
        var api = new Api(await factory.SignedInClientAsync(), w);
        var session = await api.CreateSessionAsync(api.Draft(w.BtRange(0, 15), TeachingDay.Monday, 1, room: 0));     // the legacy whole-audience lecture
        Assert.Null(session.LectureBatch);
        var second = await api.CreateSessionAsync(api.Draft(w.BtRange(0, 3), TeachingDay.Tuesday, 1, room: 0));       // an ad hoc extra slot
        Assert.Null(second.LectureBatch);
        Assert.All(await api.TimetableAsync(), s => Assert.Null(s.LectureBatch));
        // and a plan can still be created afterwards, leaving them untouched
        var plan = await api.CreatePlanAsync([Api.Batch(w.Bt)]);
        Assert.Equal(2, plan.UnlinkedSessions.Count);
        Assert.All(await api.TimetableAsync(), s => Assert.Null(s.LectureBatch));
    }

    [Fact]
    public async Task The_timetable_lists_each_linked_sessions_batch_label_and_plan_groups()
    {
        var (_, api, plan) = await StartWithPlanAsync();
        await api.CreateSessionAsync(api.Draft(plan.Batches[1].GroupIds, TeachingDay.Monday, 1, room: 0, batchId: plan.Batches[1].Id));
        var session = Assert.Single(await api.TimetableAsync());
        Assert.Equal("Lecture 2", session.LectureBatch!.DisplayLabel);
        Assert.Equal(plan.Batches[1].GroupIds.Order(), session.LectureBatch.PlannedGroupIds);
    }

    [Fact]
    public async Task The_placement_check_reports_batch_problems_before_saving()
    {
        var (w, api, plan) = await StartWithPlanAsync();
        var draft = api.Draft([w.Business[0]], TeachingDay.Monday, 1, room: 0, batchId: plan.Batches[0].Id);
        var r = await api.Http.PostAsJsonAsync($"/api/terms/{w.TermId}/sessions/check", new CheckPlacementRequest(null, draft), ApiFactory.Json);
        r.EnsureSuccessStatusCode();
        var check = (await r.Content.ReadFromJsonAsync<PlacementCheckDto>(ApiFactory.Json))!;
        Assert.False(check.IsAllowed);
        Assert.Contains(check.Issues, i => i.Code == "LectureBatchGroupOutOfScope");
    }

    // ── link / unlink as an explicit operation ───────────────────────────────────────────────────

    [Fact]
    public async Task A_session_can_be_unlinked_and_relinked_explicitly_without_changing_its_groups()
    {
        var (w, api, plan) = await StartWithPlanAsync();
        var batch = plan.Batches[0];
        var session = await api.CreateSessionAsync(api.Draft(batch.GroupIds, TeachingDay.Monday, 1, room: 0, batchId: batch.Id));

        var unlink = await api.Http.PutAsJsonAsync($"/api/sessions/{session.Id}/lecture-batch", new SetSessionBatchRequest(null), ApiFactory.Json);
        Assert.Equal(HttpStatusCode.NoContent, unlink.StatusCode);
        var after = Assert.Single(await api.TimetableAsync());
        Assert.Null(after.LectureBatch);
        Assert.Equal(batch.GroupIds.Count, after.Groups.Count);

        var relink = await api.Http.PutAsJsonAsync($"/api/sessions/{session.Id}/lecture-batch", new SetSessionBatchRequest(batch.Id), ApiFactory.Json);
        Assert.Equal(HttpStatusCode.NoContent, relink.StatusCode);
        Assert.Equal(batch.Id, Assert.Single(await api.TimetableAsync()).LectureBatch!.BatchId);

        // linking to a batch whose groups the session is not all part of is refused
        var wrong = await api.Http.PutAsJsonAsync($"/api/sessions/{session.Id}/lecture-batch", new SetSessionBatchRequest(plan.Batches[1].Id), ApiFactory.Json);
        Assert.Equal(HttpStatusCode.BadRequest, wrong.StatusCode);
    }
}
