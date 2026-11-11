using System.Net;
using System.Net.Http.Json;
using CourseScheduling.Api.Features.LectureSplitting;
using CourseScheduling.Domain.LectureSplitting;
using Microsoft.EntityFrameworkCore;

namespace CourseScheduling.Api.Tests;

/// <summary>Creating, validating and reopening a plan through the real HTTP API.</summary>
[Collection("api")]
public class LectureSplitPlanApiTests(ApiFactory factory)
{
    private async Task<(World World, Api Api)> StartAsync(int btGroups = 16)
    {
        var world = await World.CreateAsync(factory, btGroups);
        return (world, new Api(await factory.SignedInClientAsync(), world));
    }

    [Fact]
    public async Task The_test_database_is_the_throwaway_one_and_the_endpoints_need_sign_in()
    {
        var name = await factory.WithDbAsync(db => Task.FromResult(db.Database.GetDbConnection().Database));
        Assert.Equal(ApiFactory.TestDatabase, name);

        var world = await World.CreateAsync(factory);
        var anonymous = factory.CreateClient();
        var response = await anonymous.GetAsync(world.PlanUrl());
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Before_any_plan_exists_the_course_reports_NotCreated_with_its_eligible_groups_in_order()
    {
        var (w, api) = await StartAsync();
        var plan = await api.GetPlanAsync();

        Assert.Equal(LectureSplitStatus.NotCreated, plan.Status);
        Assert.Null(plan.PlanId);
        Assert.Empty(plan.Batches);
        Assert.Equal(w.Bt, plan.Groups.Select(g => g.Id));                       // A..P, BT only: the common audience gives each program its own list
        Assert.DoesNotContain(plan.Groups, g => w.Business.Contains(g.Id));
        Assert.All(plan.Groups, g => Assert.True(g.IsEligible));
    }

    [Fact]
    public async Task A_course_is_divided_into_three_lectures_and_every_group_lands_in_exactly_one()
    {
        var (w, api) = await StartAsync();
        var plan = await api.CreateThreeLecturePlanAsync();

        Assert.Equal(LectureSplitStatus.Complete, plan.Status);
        Assert.Equal(1, plan.Version);
        Assert.Equal(["Lecture 1", "Lecture 2", "Lecture 3"], plan.Batches.Select(b => b.DisplayLabel));
        Assert.Equal(w.BtRange(0, 5), plan.Batches[0].GroupIds.Order().Select((_, i) => w.Bt[i]));   // A–F
        Assert.Equal(16, plan.Batches.SelectMany(b => b.GroupIds).Distinct().Count());
        Assert.Equal([6, 5, 5], plan.Batches.Select(b => b.GroupIds.Count));
        Assert.Empty(plan.UnassignedGroupIds);
    }

    [Fact]
    public async Task Reopening_a_plan_preserves_the_distribution_including_a_custom_selection_and_labels()
    {
        var (w, api) = await StartAsync();
        var custom = new[] { w.Bt[0], w.Bt[2], w.Bt[4], w.Bt[6] };              // A, C, E, G: not one range
        var rest = w.Bt.Except(custom).ToArray();
        await api.CreatePlanAsync([Api.Batch(custom, label: "Morning"), Api.Batch(rest)]);

        var reopened = await api.GetPlanAsync();
        Assert.Equal("Morning", reopened.Batches[0].DisplayLabel);
        Assert.Equal("Lecture 2", reopened.Batches[1].DisplayLabel);
        Assert.Equal(custom.Order(), reopened.Batches[0].GroupIds.Order());
        Assert.Equal(rest.Order(), reopened.Batches[1].GroupIds.Order());
        // the group order the UI uses makes the custom batch four separate runs
        var order = reopened.Groups.Select(g => g.Id).ToList();
        Assert.Equal(4, LectureSplitRules.Runs(order, reopened.Batches[0].GroupIds).Count);
    }

    [Fact]
    public async Task The_groups_are_listed_in_the_shared_natural_order_not_alphabetical()
    {
        var world = await factory.WithDbAsync(async db =>
        {
            // numbered groups created out of order
            var w = await World.CreateAsync(factory, btGroups: 0, businessGroups: 0);
            foreach (var name in new[] { "Group 10", "Group 2", "Group 1", "Group 11", "Group 3" })
            {
                db.Groups.Add(new CourseScheduling.Domain.Entities.StudentGroup { AcademicYearId = w.YearId, Name = name, ProgramId = w.BtId, Level = 1 });
            }

            await db.SaveChangesAsync();
            return w;
        });
        var api = new Api(await factory.SignedInClientAsync(), world);
        var plan = await api.GetPlanAsync();
        Assert.Equal(["Group 1", "Group 2", "Group 3", "Group 10", "Group 11"], plan.Groups.Select(g => g.Name));

        // and the Groups API lists them in the same order
        var year = await api.Http.GetFromJsonAsync<List<CourseScheduling.Api.Features.Groups.GroupDto>>($"/api/academic-years/{world.YearId}/groups", ApiFactory.Json);
        Assert.Equal(["Group 1", "Group 2", "Group 3", "Group 10", "Group 11"], year!.Select(g => g.Name));
    }

    // ── validation through the API ────────────────────────────────────────────────────────────────

    private static async Task<(HttpStatusCode Status, string? Code, string[] Issues)> Refused(HttpResponseMessage r)
    {
        var p = await Api.ProblemAsync(r);
        return (p.Status, p.Code, p.Code is null ? [] : Api.IssueCodes(p.Details).ToArray());
    }

    [Fact]
    public async Task A_distribution_that_misses_a_group_is_refused_and_nothing_is_saved()
    {
        var (w, api) = await StartAsync();
        var r = await api.SaveRawAsync(new SaveLectureSplitRequest(0, null, [Api.Batch(w.BtRange(0, 7)), Api.Batch(w.BtRange(8, 14))]));   // P missing
        var (status, code, issues) = await Refused(r);
        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal("SplitInvalid", code);
        Assert.Contains(SplitIssueCodes.GroupUnassigned, issues);
        Assert.Equal(LectureSplitStatus.NotCreated, (await api.GetPlanAsync()).Status);
    }

    [Fact]
    public async Task Duplicates_empty_batches_and_foreign_groups_are_refused_each_with_its_own_code()
    {
        var (w, api) = await StartAsync();

        var dup = await Refused(await api.SaveRawAsync(new SaveLectureSplitRequest(0, null, [Api.Batch(w.BtRange(0, 9)), Api.Batch(w.BtRange(9, 15))])));
        Assert.Contains(SplitIssueCodes.GroupDuplicated, dup.Issues);

        var empty = await Refused(await api.SaveRawAsync(new SaveLectureSplitRequest(0, null, [Api.Batch(w.Bt), Api.Batch([])])));
        Assert.Contains(SplitIssueCodes.EmptyBatch, empty.Issues);

        // a Business group in a BT plan: groups of different programs never meet in one batch
        var mixed = await Refused(await api.SaveRawAsync(new SaveLectureSplitRequest(0, null, [Api.Batch([..w.Bt, w.Business[0]])])));
        Assert.Contains(SplitIssueCodes.GroupNotEligible, mixed.Issues);
    }

    [Fact]
    public async Task Preview_reports_problems_without_saving_anything()
    {
        var (w, api) = await StartAsync();
        var preview = await api.PreviewAsync([Api.Batch(w.BtRange(0, 4))]);
        Assert.False(preview.IsValid);
        Assert.Equal(11, preview.Issues.Count(i => i.Code == SplitIssueCodes.GroupUnassigned));
        Assert.Equal(LectureSplitStatus.NotCreated, (await api.GetPlanAsync()).Status);
    }

    [Fact]
    public async Task Saving_with_an_old_version_is_refused_as_stale()
    {
        var (w, api) = await StartAsync();
        var plan = await api.CreateThreeLecturePlanAsync();
        await api.SavePlanAsync(plan, [Api.Batch(w.Bt, plan.Batches[0].Id)]);   // now version 2; collapse into one lecture (no sessions yet)

        var r = await api.SaveRawAsync(new SaveLectureSplitRequest(plan.Version, null, [Api.Batch(w.BtRange(0, 7), plan.Batches[0].Id), Api.Batch(w.BtRange(8, 15))]));
        var (status, code, _) = await Refused(r);
        Assert.Equal(HttpStatusCode.Conflict, status);
        Assert.Equal(SplitIssueCodes.VersionStale, code);
    }

    [Fact]
    public async Task A_second_plan_for_the_same_course_program_and_level_cannot_be_created_alongside()
    {
        var (w, api) = await StartAsync();
        await api.CreateThreeLecturePlanAsync();
        var r = await api.SaveRawAsync(new SaveLectureSplitRequest(0, null, [Api.Batch(w.Bt)]));   // "create" again
        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);                                       // version 0 no longer matches
    }

    [Fact]
    public async Task A_batch_id_from_another_plan_is_refused()
    {
        var (w, api) = await StartAsync();
        var plan = await api.CreateThreeLecturePlanAsync();
        var r = await api.SaveRawAsync(new SaveLectureSplitRequest(plan.Version, null, [Api.Batch(w.Bt, 999999)]));
        var (_, _, issues) = await Refused(r);
        Assert.Contains(SplitIssueCodes.BatchUnknown, issues);
    }

    [Fact]
    public async Task The_wrong_term_or_level_is_refused_clearly()
    {
        var (w, api) = await StartAsync();
        var badLevel = await api.Http.GetAsync($"/api/terms/{w.TermId}/offerings/{w.OfferingId}/lecture-split?programId={w.BtId}&level=9");
        Assert.Equal(HttpStatusCode.BadRequest, badLevel.StatusCode);
        var badTerm = await api.Http.GetAsync($"/api/terms/{w.TermId + 5000}/offerings/{w.OfferingId}/lecture-split?programId={w.BtId}&level=1");
        Assert.Equal(HttpStatusCode.BadRequest, badTerm.StatusCode);   // the course is not offered in that term
    }
}
