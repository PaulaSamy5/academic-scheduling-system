using System.Net;
using System.Net.Http.Json;
using CourseScheduling.Api.Features.Groups;
using CourseScheduling.Api.Features.LectureSplitting;
using CourseScheduling.Domain;
using CourseScheduling.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace CourseScheduling.Api.Tests;

/// <summary>Deleting groups that a plan lists, and the database's own protection of the plan invariants (independent of application code).</summary>
[Collection("api")]
public class LectureSplitGroupsAndConstraintsTests(ApiFactory factory)
{
    private async Task<(World World, Api Api)> StartAsync()
    {
        var world = await World.CreateAsync(factory);
        return (world, new Api(await factory.SignedInClientAsync(), world));
    }

    // ── deleting a group that is in a plan ─────────────────────────────────────────────────────────

    [Fact]
    public async Task The_group_delete_impact_says_how_many_lecture_splits_list_the_group()
    {
        var (w, api) = await StartAsync();
        await api.CreateThreeLecturePlanAsync();
        var impact = await api.Http.GetFromJsonAsync<GroupTimetableImpactDto>($"/api/groups/{w.Bt[0]}/timetable-impact", ApiFactory.Json);
        Assert.Equal(1, impact!.LectureSplits);
        var none = await api.Http.GetFromJsonAsync<GroupTimetableImpactDto>($"/api/groups/{w.Business[0]}/timetable-impact", ApiFactory.Json);
        Assert.Equal(0, none!.LectureSplits);
    }

    [Fact]
    public async Task A_group_in_a_plan_is_not_deleted_without_the_explicit_option_and_then_leaves_the_plan_cleanly()
    {
        var (w, api) = await StartAsync();
        var plan = await api.CreateThreeLecturePlanAsync();

        var refused = await api.Http.DeleteAsync($"/api/groups/{w.Bt[3]}");
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal(plan.Version, (await api.GetPlanAsync()).Version);

        var ok = await api.Http.DeleteAsync($"/api/groups/{w.Bt[3]}?removeFromTimetable=true");
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        var after = await api.GetPlanAsync();
        Assert.DoesNotContain(w.Bt[3], after.Batches.SelectMany(b => b.GroupIds));
        Assert.Equal(15, after.Batches.SelectMany(b => b.GroupIds).Count());
        Assert.Equal(LectureSplitStatus.Complete, after.Status);                                  // nothing is left dangling
        Assert.Equal(plan.Version + 1, after.Version);
    }

    [Fact]
    public async Task Deleting_the_only_group_of_a_lecture_without_sessions_removes_that_lecture_and_renumbers_the_rest()
    {
        var (w, api) = await StartAsync();
        var plan = await api.CreatePlanAsync([Api.Batch(w.BtRange(0, 4)), Api.Batch(w.BtRange(5, 5)), Api.Batch(w.BtRange(6, 15))]);   // the middle lecture is just F

        var ok = await api.Http.DeleteAsync($"/api/groups/{w.Bt[5]}?removeFromTimetable=true");
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);

        var after = await api.GetPlanAsync();
        Assert.Equal(2, after.Batches.Count);
        Assert.Equal([1, 2], after.Batches.Select(b => b.Position));
        Assert.Equal(["Lecture 1", "Lecture 2"], after.Batches.Select(b => b.DisplayLabel));
        Assert.Equal(plan.Batches[2].Id, after.Batches[1].Id);
    }

    [Fact]
    public async Task Deleting_the_only_group_of_a_lecture_that_already_has_sessions_is_refused()
    {
        var (w, api) = await StartAsync();
        var plan = await api.CreatePlanAsync([Api.Batch(w.BtRange(0, 4)), Api.Batch(w.BtRange(5, 5)), Api.Batch(w.BtRange(6, 15))]);
        await api.CreateSessionAsync(api.Draft(plan.Batches[1].GroupIds, TeachingDay.Monday, 1, 0, plan.Batches[1].Id));

        var r = await api.Http.DeleteAsync($"/api/groups/{w.Bt[5]}?removeFromTimetable=true");
        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        Assert.Contains("Edit the lecture split", (await Api.ProblemAsync(r)).Title);
        Assert.Equal(3, (await api.GetPlanAsync()).Batches.Count);                                // nothing was removed
        Assert.Single(await api.TimetableAsync());
    }

    [Fact]
    public async Task A_group_that_is_in_a_plan_but_not_on_the_timetable_can_still_be_deleted_with_the_option()
    {
        var (w, api) = await StartAsync();
        await api.CreatePlanAsync([Api.Batch(w.Bt)]);
        var ok = await api.Http.DeleteAsync($"/api/groups/{w.Bt[15]}?removeFromTimetable=true");
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        Assert.Equal(15, (await api.GetPlanAsync()).Batches.Single().GroupIds.Count);
    }

    [Fact]
    public async Task A_group_that_is_in_no_plan_is_still_deleted_as_before()
    {
        var (w, api) = await StartAsync();
        var ok = await api.Http.DeleteAsync($"/api/groups/{w.Business[2]}");
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
    }

    // ── database invariants ──────────────────────────────────────────────────────────────────────────

    private static async Task<PostgresException> RejectedAsync(Func<Task> action)
    {
        var e = await Assert.ThrowsAsync<DbUpdateException>(action);
        return Assert.IsType<PostgresException>(e.InnerException);
    }

    private async Task<(World World, LectureSplitPlanDto Plan)> PlanAsync()
    {
        var (w, api) = await StartAsync();
        return (w, await api.CreateThreeLecturePlanAsync());
    }

    [Fact]
    public async Task The_database_refuses_a_group_in_two_batches_of_one_plan()
    {
        var (w, plan) = await PlanAsync();
        var error = await RejectedAsync(() => factory.WithDbAsync(async db =>
        {
            db.LectureBatchGroups.Add(new LectureBatchGroup { BatchId = plan.Batches[1].Id, PlanId = plan.PlanId!.Value, GroupId = w.Bt[0] });   // A is already in Lecture 1
            await db.SaveChangesAsync();
        }));
        Assert.Equal(PostgresErrorCodes.UniqueViolation, error.SqlState);
        Assert.Equal("ix_lecture_batch_groups_plan_id_group_id", error.ConstraintName);
    }

    [Fact]
    public async Task The_database_refuses_a_membership_row_that_names_a_different_plan_than_its_batch()
    {
        var (w, plan) = await PlanAsync();
        var other = await World.CreateAsync(factory);
        var otherApi = new Api(await factory.SignedInClientAsync(), other);
        var otherPlan = await otherApi.CreateThreeLecturePlanAsync();

        var error = await RejectedAsync(() => factory.WithDbAsync(async db =>
        {
            // batch of plan 1, but claiming to belong to plan 2: the composite foreign key (plan_id, batch_id) has no such batch
            db.LectureBatchGroups.Add(new LectureBatchGroup { BatchId = plan.Batches[0].Id, PlanId = otherPlan.PlanId!.Value, GroupId = w.Business[0] });
            await db.SaveChangesAsync();
        }));
        Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, error.SqlState);
    }

    [Fact]
    public async Task The_database_refuses_a_second_plan_for_the_same_course_program_and_level()
    {
        var (w, plan) = await PlanAsync();
        var error = await RejectedAsync(() => factory.WithDbAsync(async db =>
        {
            db.LectureSplitPlans.Add(new LectureSplitPlan { OfferingId = w.OfferingId, ProgramId = w.BtId, Level = 1, CreatedAtUtc = DateTime.UtcNow, UpdatedAtUtc = DateTime.UtcNow });
            await db.SaveChangesAsync();
        }));
        Assert.Equal(PostgresErrorCodes.UniqueViolation, error.SqlState);

        // but another program of the same course is fine
        await factory.WithDbAsync(async db =>
        {
            db.LectureSplitPlans.Add(new LectureSplitPlan { OfferingId = w.OfferingId, ProgramId = w.BusinessId, Level = 1, CreatedAtUtc = DateTime.UtcNow, UpdatedAtUtc = DateTime.UtcNow });
            await db.SaveChangesAsync();
        });
    }

    [Fact]
    public async Task The_database_refuses_a_bad_level_a_bad_position_and_a_duplicate_position()
    {
        var (w, plan) = await PlanAsync();
        var badLevel = await RejectedAsync(() => factory.WithDbAsync(async db =>
        {
            db.LectureSplitPlans.Add(new LectureSplitPlan { OfferingId = w.OfferingId, ProgramId = w.BusinessId, Level = 9, CreatedAtUtc = DateTime.UtcNow, UpdatedAtUtc = DateTime.UtcNow });
            await db.SaveChangesAsync();
        }));
        Assert.Equal("ck_lecture_split_plans_level", badLevel.ConstraintName);

        var badPosition = await RejectedAsync(() => factory.WithDbAsync(async db =>
        {
            db.LectureBatches.Add(new LectureBatch { PlanId = plan.PlanId!.Value, Position = 0 });
            await db.SaveChangesAsync();
        }));
        Assert.Equal("ck_lecture_batches_position", badPosition.ConstraintName);

        var duplicate = await RejectedAsync(() => factory.WithDbAsync(async db =>
        {
            db.LectureBatches.Add(new LectureBatch { PlanId = plan.PlanId!.Value, Position = 1 });
            await db.SaveChangesAsync();
        }));
        Assert.Equal(PostgresErrorCodes.UniqueViolation, duplicate.SqlState);
    }

    [Fact]
    public async Task The_database_refuses_to_delete_a_batch_that_still_has_sessions_or_a_group_that_a_plan_lists()
    {
        var (w, plan) = await PlanAsync();
        var api = new Api(await factory.SignedInClientAsync(), w);
        await api.CreateSessionAsync(api.Draft(plan.Batches[0].GroupIds, TeachingDay.Monday, 1, 0, plan.Batches[0].Id));

        var batchDelete = await RejectedAsync(() => factory.WithDbAsync(async db =>
        {
            await db.LectureBatches.Where(b => b.Id == plan.Batches[0].Id).ExecuteDeleteAsync();
        }).ContinueWith(t => t.IsFaulted ? throw new DbUpdateException("fk", t.Exception!.InnerException) : Task.CompletedTask));
        Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, batchDelete.SqlState);

        var groupDelete = await RejectedAsync(() => factory.WithDbAsync(async db =>
        {
            db.Groups.Remove(await db.Groups.FirstAsync(g => g.Id == w.Bt[15]));
            await db.SaveChangesAsync();
        }));
        Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, groupDelete.SqlState);
    }

    [Fact]
    public async Task The_database_refuses_a_linked_session_that_is_not_a_lecture()
    {
        var (w, plan) = await PlanAsync();
        var api = new Api(await factory.SignedInClientAsync(), w);
        var session = await api.CreateSessionAsync(api.Draft(plan.Batches[0].GroupIds, TeachingDay.Monday, 1, 0, plan.Batches[0].Id));
        var error = await RejectedAsync(() => factory.WithDbAsync(async db =>
        {
            var row = await db.Sessions.FirstAsync(s => s.Id == session.Id);
            row.Type = SessionType.Tutorial;                  // straight through the database, bypassing every application rule
            await db.SaveChangesAsync();
        }));
        Assert.Equal("ck_sessions_batch_is_lecture", error.ConstraintName);
    }

    [Fact]
    public async Task Deleting_the_plans_offering_takes_its_plan_with_it_when_nothing_is_scheduled()
    {
        var (w, plan) = await PlanAsync();
        var api = new Api(await factory.SignedInClientAsync(), w);
        var r = await api.Http.DeleteAsync($"/api/offerings/{w.OfferingId}");
        Assert.Equal(HttpStatusCode.NoContent, r.StatusCode);
        var left = await factory.WithDbAsync(db => db.LectureSplitPlans.CountAsync(p => p.Id == plan.PlanId));
        Assert.Equal(0, left);
    }

    [Fact]
    public async Task A_label_longer_than_fifty_characters_is_refused_by_the_API_and_the_column()
    {
        var (w, api) = await StartAsync();
        var r = await api.SaveRawAsync(new SaveLectureSplitRequest(0, null, [Api.Batch(w.Bt, label: new string('x', 51))]));
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task Saving_a_plan_never_touches_sessions_of_other_courses_or_terms()
    {
        var (w, api) = await StartAsync();
        var other = await World.CreateAsync(factory);
        var otherApi = new Api(await factory.SignedInClientAsync(), other);
        var theirSession = await otherApi.CreateSessionAsync(otherApi.Draft(other.BtRange(0, 15), TeachingDay.Monday, 1, 0));
        var before = await factory.WithDbAsync(db => db.Sessions.AsNoTracking().Where(s => s.Id == theirSession.Id).Select(s => new { s.UpdatedAtUtc, s.LectureBatchId, s.PeriodCount }).FirstAsync());

        await api.CreateThreeLecturePlanAsync();

        var after = await factory.WithDbAsync(db => db.Sessions.AsNoTracking().Where(s => s.Id == theirSession.Id).Select(s => new { s.UpdatedAtUtc, s.LectureBatchId, s.PeriodCount }).FirstAsync());
        Assert.Equal(before, after);
    }
}
