using System.Net;
using System.Net.Http.Json;
using CourseScheduling.Api.Features.LectureSplitting;
using CourseScheduling.Api.Features.Scheduling;
using CourseScheduling.Domain;
using CourseScheduling.Domain.LectureSplitting;
using Microsoft.EntityFrameworkCore;

namespace CourseScheduling.Api.Tests;

/// <summary>Editing and removing plans that already have scheduled sessions, and adopting imported ones: preview, confirmation, stale hashes, decisions.</summary>
[Collection("api")]
public class LectureSplitEditApiTests(ApiFactory factory)
{
    private async Task<(World World, Api Api, LectureSplitPlanDto Plan)> StartWithPlanAsync()
    {
        var world = await World.CreateAsync(factory);
        var api = new Api(await factory.SignedInClientAsync(), world);
        return (world, api, await api.CreateThreeLecturePlanAsync());
    }

    /// <summary>What a session is, field by field, so "nothing changed" can be asserted exactly.</summary>
    private static string Snapshot(SessionDto s) =>
        $"{s.Id}|{s.Type}|{s.Day}|{s.StartPeriod}|{s.PeriodCount}|{s.RoomId}|{string.Join(',', s.Groups.Select(g => g.GroupId).Order())}|{string.Join(',', s.Staff.Select(x => x.StaffId).Order())}";

    private static async Task<(HttpStatusCode Status, string? Code, JsonElementWrapper Details)> ProblemOf(HttpResponseMessage r)
    {
        var p = await Api.ProblemAsync(r);
        return (p.Status, p.Code, new JsonElementWrapper(p.Details));
    }

    private readonly record struct JsonElementWrapper(System.Text.Json.JsonElement Element)
    {
        public string? Hash => Element.ValueKind == System.Text.Json.JsonValueKind.Object && Element.TryGetProperty("currentImpactHash", out var h) ? h.GetString() : null;
        public string[] Issues => Element.ValueKind == System.Text.Json.JsonValueKind.Object ? Api.IssueCodes(Element).ToArray() : [];
    }

    /// <summary>Lecture 2 (G–K) is scheduled on Monday; the user wants to move K into Lecture 3: G–J | K–P.</summary>
    private static (List<LectureBatchInputDto> Proposed, SessionDraft Draft) MoveKScenario(World w, Api api, LectureSplitPlanDto plan) =>
    (
        [
            Api.Batch(plan.Batches[0].GroupIds, plan.Batches[0].Id),
            Api.Batch(w.BtRange(6, 9), plan.Batches[1].Id),
            Api.Batch(w.BtRange(10, 15), plan.Batches[2].Id),
        ],
        api.Draft(plan.Batches[1].GroupIds, TeachingDay.Monday, 1, room: 0, batchId: plan.Batches[1].Id)
    );

    // ── editing a plan whose lecture is already scheduled ─────────────────────────────────────────

    [Fact]
    public async Task The_preview_lists_the_sessions_that_would_differ_and_those_untouched()
    {
        var (w, api, plan) = await StartWithPlanAsync();
        var (proposed, draft) = MoveKScenario(w, api, plan);
        await api.CreateSessionAsync(draft);                                                                   // Lecture 2, scheduled
        await api.CreateSessionAsync(api.Draft(plan.Batches[0].GroupIds, TeachingDay.Tuesday, 1, 1, plan.Batches[0].Id));   // Lecture 1, unaffected

        var preview = await api.PreviewAsync(proposed);
        Assert.True(preview.IsValid);
        Assert.True(preview.RequiresAcknowledgement);
        Assert.Equal(2, preview.Sessions.Count);
        Assert.Equal(SessionImpactKind.Unaffected, preview.Sessions.Single(s => s.BatchLabel == "Lecture 1").Kind);
        var affected = preview.Sessions.Single(s => s.BatchLabel == "Lecture 2");
        Assert.Equal(SessionImpactKind.NowDiffersFromPlan, affected.Kind);
        Assert.Equal([w.Bt[10]], affected.DriftAfter!.Added);                                                  // K still attends, no longer planned
        Assert.Empty(preview.SessionsNeedingDecision);
        Assert.False(string.IsNullOrEmpty(preview.ImpactHash));
    }

    [Fact]
    public async Task Saving_a_change_that_makes_a_session_differ_needs_the_explicit_confirmation_and_never_touches_the_session()
    {
        var (w, api, plan) = await StartWithPlanAsync();
        var (proposed, draft) = MoveKScenario(w, api, plan);
        var session = await api.CreateSessionAsync(draft);
        var before = Snapshot((await api.TimetableAsync()).Single());

        // without the confirmation it is refused, and the refusal carries the hash to confirm
        var refused = await ProblemOf(await api.SaveRawAsync(new SaveLectureSplitRequest(plan.Version, null, proposed)));
        Assert.Equal(HttpStatusCode.Conflict, refused.Status);
        Assert.Equal(SplitIssueCodes.ImpactNotAcknowledged, refused.Code);
        Assert.False(string.IsNullOrEmpty(refused.Details.Hash));
        Assert.Equal(1, (await api.GetPlanAsync()).Version);                                                   // nothing was saved

        // with the preview's hash it is saved
        var preview = await api.PreviewAsync(proposed);
        var saved = await api.SavePlanAsync(plan, proposed, preview.ImpactHash);
        Assert.Equal(2, saved.Version);
        Assert.Equal(w.BtRange(6, 9).Order(), saved.Batches[1].GroupIds.Order());                              // the plan changed ...
        Assert.Equal(before, Snapshot((await api.TimetableAsync()).Single()));                                  // ... the session did not, in any field
        var linked = saved.Batches[1].Sessions.Single();
        Assert.True(linked.DiffersFromPlan);
        Assert.Equal([w.Bt[10]], linked.AddedGroupIds);
        Assert.Equal(session.Id, linked.SessionId);
    }

    [Fact]
    public async Task A_stale_hash_is_rejected_when_the_timetable_changed_after_the_preview()
    {
        var (w, api, plan) = await StartWithPlanAsync();
        var (proposed, draft) = MoveKScenario(w, api, plan);
        var session = await api.CreateSessionAsync(draft);
        var preview = await api.PreviewAsync(proposed);

        // someone edits the session's groups after the preview was taken
        await api.UpdateSessionAsync(session.Id, api.Draft(w.BtRange(6, 9), TeachingDay.Monday, 1, room: 0));

        var stale = await ProblemOf(await api.SaveRawAsync(new SaveLectureSplitRequest(plan.Version, preview.ImpactHash, proposed)));
        Assert.Equal(HttpStatusCode.Conflict, stale.Status);
        Assert.Equal(SplitIssueCodes.ImpactStale, stale.Code);
        Assert.False(string.IsNullOrEmpty(stale.Details.Hash));
        Assert.NotEqual(preview.ImpactHash, stale.Details.Hash);                                                // the fresh one to review
        Assert.Equal(1, (await api.GetPlanAsync()).Version);
    }

    [Fact]
    public async Task A_change_that_makes_a_session_match_the_plan_again_needs_no_confirmation()
    {
        var (w, api, plan) = await StartWithPlanAsync();
        var (proposed, draft) = MoveKScenario(w, api, plan);
        var session = await api.CreateSessionAsync(draft);
        await api.UpdateSessionAsync(session.Id, api.Draft(w.BtRange(6, 9), TeachingDay.Monday, 1, room: 0));   // adjusted to G–J at scheduling time
        Assert.True((await api.GetPlanAsync()).Batches[1].Sessions.Single().DiffersFromPlan);

        var preview = await api.PreviewAsync(proposed);                                                         // the plan now says G–J too
        Assert.Equal(SessionImpactKind.NowMatchesPlan, preview.Sessions.Single().Kind);
        Assert.False(preview.RequiresAcknowledgement);

        var saved = await api.SavePlanAsync(plan, proposed);                                                    // no hash needed
        Assert.False(saved.Batches[1].Sessions.Single().DiffersFromPlan);
    }

    [Fact]
    public async Task Both_sessions_of_a_batch_with_an_additional_weekly_slot_are_reported()
    {
        var (w, api, plan) = await StartWithPlanAsync();
        var (proposed, draft) = MoveKScenario(w, api, plan);
        await api.CreateSessionAsync(draft);
        await api.CreateSessionAsync(api.Draft(plan.Batches[1].GroupIds, TeachingDay.Wednesday, 1, room: 0, batchId: plan.Batches[1].Id));
        var preview = await api.PreviewAsync(proposed);
        Assert.Equal(2, preview.Sessions.Count(s => s.Kind == SessionImpactKind.NowDiffersFromPlan));
    }

    [Fact]
    public async Task Two_saves_from_the_same_version_cannot_both_win()
    {
        var (w, api, plan) = await StartWithPlanAsync();
        var one = new[] { Api.Batch(plan.Batches[0].GroupIds, plan.Batches[0].Id, "First"), Api.Batch(plan.Batches[1].GroupIds, plan.Batches[1].Id), Api.Batch(plan.Batches[2].GroupIds, plan.Batches[2].Id) };
        var two = new[] { Api.Batch(plan.Batches[0].GroupIds, plan.Batches[0].Id, "Second"), Api.Batch(plan.Batches[1].GroupIds, plan.Batches[1].Id), Api.Batch(plan.Batches[2].GroupIds, plan.Batches[2].Id) };
        var first = await api.SaveRawAsync(new SaveLectureSplitRequest(plan.Version, null, one));
        var second = await api.SaveRawAsync(new SaveLectureSplitRequest(plan.Version, null, two));
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        Assert.Equal("First", (await api.GetPlanAsync()).Batches[0].Label);
    }

    [Fact]
    public async Task Concurrent_saves_through_the_term_lock_leave_exactly_one_winner_and_a_consistent_plan()
    {
        var (w, api, plan) = await StartWithPlanAsync();
        var requests = Enumerable.Range(0, 6).Select(i => new SaveLectureSplitRequest(plan.Version, null,
        [
            Api.Batch(plan.Batches[0].GroupIds, plan.Batches[0].Id, $"Try {i}"),
            Api.Batch(plan.Batches[1].GroupIds, plan.Batches[1].Id),
            Api.Batch(plan.Batches[2].GroupIds, plan.Batches[2].Id),
        ])).ToList();
        var results = await Task.WhenAll(requests.Select(r => api.SaveRawAsync(r)));
        Assert.Equal(1, results.Count(r => r.StatusCode == HttpStatusCode.OK));
        Assert.Equal(5, results.Count(r => r.StatusCode == HttpStatusCode.Conflict));
        var final = await api.GetPlanAsync();
        Assert.Equal(2, final.Version);
        Assert.Equal(16, final.Batches.SelectMany(b => b.GroupIds).Distinct().Count());
    }

    // ── removing a batch ────────────────────────────────────────────────────────────────────────

    private static List<LectureBatchInputDto> FoldThirdIntoSecond(World w, LectureSplitPlanDto plan) =>
    [
        Api.Batch(plan.Batches[0].GroupIds, plan.Batches[0].Id),
        Api.Batch(w.BtRange(6, 15), plan.Batches[1].Id),          // Lecture 3's groups join Lecture 2; Lecture 3 is removed
    ];

    [Fact]
    public async Task Removing_a_batch_that_has_sessions_demands_one_decision_per_session()
    {
        var (w, api, plan) = await StartWithPlanAsync();
        var s1 = await api.CreateSessionAsync(api.Draft(plan.Batches[2].GroupIds, TeachingDay.Monday, 1, room: 0, batchId: plan.Batches[2].Id));
        var s2 = await api.CreateSessionAsync(api.Draft(plan.Batches[2].GroupIds, TeachingDay.Tuesday, 1, room: 0, batchId: plan.Batches[2].Id));   // additional slot
        var proposed = FoldThirdIntoSecond(w, plan);
        var preview = await api.PreviewAsync(proposed);
        Assert.Equal([s1.Id, s2.Id], preview.SessionsNeedingDecision.Order());
        Assert.True(preview.RequiresAcknowledgement);

        // no decisions at all
        var none = await ProblemOf(await api.SaveRawAsync(new SaveLectureSplitRequest(plan.Version, preview.ImpactHash, proposed)));
        Assert.Contains(SplitIssueCodes.RemovalUnresolved, none.Details.Issues);

        // only one of the two
        var partial = await ProblemOf(await api.SaveRawAsync(new SaveLectureSplitRequest(plan.Version, preview.ImpactHash, proposed, [new(s1.Id, RemovalAction.Detach)])));
        Assert.Contains(SplitIssueCodes.RemovalUnresolved, partial.Details.Issues);

        // a decision about a session that is not affected
        var extra = await ProblemOf(await api.SaveRawAsync(new SaveLectureSplitRequest(plan.Version, preview.ImpactHash, proposed,
            [new(s1.Id, RemovalAction.Detach), new(s2.Id, RemovalAction.Detach), new(999999, RemovalAction.Delete)])));
        Assert.Contains(SplitIssueCodes.ResolutionNotNeeded, extra.Details.Issues);

        Assert.Equal(1, (await api.GetPlanAsync()).Version);                                    // every refusal left the plan alone
        Assert.Equal(2, (await api.TimetableAsync()).Count);
    }

    [Fact]
    public async Task Keeping_a_session_of_a_removed_batch_unlinks_it_and_changes_nothing_else_about_it()
    {
        var (w, api, plan) = await StartWithPlanAsync();
        var s1 = await api.CreateSessionAsync(api.Draft(plan.Batches[2].GroupIds, TeachingDay.Monday, 1, room: 0, batchId: plan.Batches[2].Id));
        var s2 = await api.CreateSessionAsync(api.Draft(plan.Batches[2].GroupIds, TeachingDay.Tuesday, 1, room: 0, batchId: plan.Batches[2].Id));
        var before = (await api.TimetableAsync()).Select(Snapshot).Order().ToList();
        var proposed = FoldThirdIntoSecond(w, plan);
        var preview = await api.PreviewAsync(proposed);

        var saved = await api.SavePlanAsync(plan, proposed, preview.ImpactHash, [new(s1.Id, RemovalAction.Detach), new(s2.Id, RemovalAction.Detach)]);

        Assert.Equal(2, saved.Batches.Count);
        var timetable = await api.TimetableAsync();
        Assert.All(timetable, s => Assert.Null(s.LectureBatch));
        Assert.Equal(before, timetable.Select(Snapshot).Order().ToList());                       // identical in every field
        Assert.Equal(2, saved.UnlinkedSessions.Count);                                           // they now show as "not linked"
    }

    [Fact]
    public async Task Deleting_is_only_done_when_the_user_chose_it_for_that_session()
    {
        var (w, api, plan) = await StartWithPlanAsync();
        var s1 = await api.CreateSessionAsync(api.Draft(plan.Batches[2].GroupIds, TeachingDay.Monday, 1, room: 0, batchId: plan.Batches[2].Id));
        var s2 = await api.CreateSessionAsync(api.Draft(plan.Batches[2].GroupIds, TeachingDay.Tuesday, 1, room: 0, batchId: plan.Batches[2].Id));
        var proposed = FoldThirdIntoSecond(w, plan);
        var preview = await api.PreviewAsync(proposed);

        await api.SavePlanAsync(plan, proposed, preview.ImpactHash, [new(s1.Id, RemovalAction.Delete), new(s2.Id, RemovalAction.Detach)]);

        var left = Assert.Single(await api.TimetableAsync());
        Assert.Equal(s2.Id, left.Id);                                                            // s1 was deleted, s2 kept
        Assert.Null(left.LectureBatch);
    }

    [Fact]
    public async Task Removing_the_whole_plan_needs_decisions_too_and_leaves_the_course_on_its_normal_lecture_card()
    {
        var (w, api, plan) = await StartWithPlanAsync();
        var session = await api.CreateSessionAsync(api.Draft(plan.Batches[0].GroupIds, TeachingDay.Monday, 1, room: 0, batchId: plan.Batches[0].Id));

        var preview = await api.Http.PostAsJsonAsync(w.PlanUrl(suffix: "/remove-preview"), new { }, ApiFactory.Json);
        var impact = (await preview.Content.ReadFromJsonAsync<LectureSplitPreviewDto>(ApiFactory.Json))!;
        Assert.Equal([session.Id], impact.SessionsNeedingDecision);

        var refused = await api.Http.PostAsJsonAsync(w.PlanUrl(suffix: "/remove"), new RemoveLectureSplitRequest(plan.Version, impact.ImpactHash), ApiFactory.Json);
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Equal(LectureSplitStatus.Complete, (await api.GetPlanAsync()).Status);

        var ok = await api.Http.PostAsJsonAsync(w.PlanUrl(suffix: "/remove"),
            new RemoveLectureSplitRequest(plan.Version, impact.ImpactHash, [new(session.Id, RemovalAction.Detach)]), ApiFactory.Json);
        Assert.Equal(HttpStatusCode.NoContent, ok.StatusCode);

        Assert.Equal(LectureSplitStatus.NotCreated, (await api.GetPlanAsync()).Status);
        var remaining = Assert.Single(await api.TimetableAsync());
        Assert.Null(remaining.LectureBatch);
        Assert.Equal(plan.Batches[0].GroupIds.Count, remaining.Groups.Count);
    }

    // ── existing (imported) sessions: never linked unless the user chooses ──────────────────────────

    private async Task<(World World, Api Api, Dictionary<string, SessionDto> Sessions)> StartWithImportedSessionsAsync()
    {
        var world = await World.CreateAsync(factory);
        var api = new Api(await factory.SignedInClientAsync(), world);
        var s = new Dictionary<string, SessionDto>
        {
            ["exact"] = await api.CreateSessionAsync(api.Draft(world.BtRange(0, 5), TeachingDay.Saturday, 1, 0)),     // = Lecture 1 (A–F)
            ["partial"] = await api.CreateSessionAsync(api.Draft(world.BtRange(6, 7), TeachingDay.Sunday, 1, 0)),     // G–H, part of Lecture 2
            ["crossing"] = await api.CreateSessionAsync(api.Draft(world.BtRange(8, 12), TeachingDay.Monday, 1, 0)),   // I–M spans Lecture 2 and 3
            ["groupless"] = await api.CreateSessionAsync(api.Draft([], TeachingDay.Tuesday, 1, 0)),
            ["outside"] = await api.CreateSessionAsync(api.Draft([world.Bt[0], world.Business[0]], TeachingDay.Wednesday, 1, 0)),   // a BT group plus a Business group: not wholly inside the plan
        };
        return (world, api, s);
    }

    [Fact]
    public async Task Imported_sessions_are_classified_but_never_linked_automatically()
    {
        var (w, api, s) = await StartWithImportedSessionsAsync();
        var before = (await api.TimetableAsync()).Select(Snapshot).Order().ToList();
        var plan = await api.CreateThreeLecturePlanAsync();

        Assert.Equal(SessionFit.ExactMatch, plan.UnlinkedSessions.Single(x => x.Session.SessionId == s["exact"].Id).Fit);
        Assert.Equal(SessionFit.SubsetOfOneBatch, plan.UnlinkedSessions.Single(x => x.Session.SessionId == s["partial"].Id).Fit);
        Assert.Equal(SessionFit.CrossesBatches, plan.UnlinkedSessions.Single(x => x.Session.SessionId == s["crossing"].Id).Fit);
        Assert.Equal(SessionFit.Groupless, plan.UnlinkedSessions.Single(x => x.Session.SessionId == s["groupless"].Id).Fit);
        Assert.Equal(SessionFit.HasGroupsOutsidePlan, plan.UnlinkedSessions.Single(x => x.Session.SessionId == s["outside"].Id).Fit);
        Assert.Equal([true, true, false, false, false], plan.UnlinkedSessions.OrderBy(x => x.Session.SessionId).Select(x => x.CanBeLinked));

        var after = await api.TimetableAsync();
        Assert.All(after, x => Assert.Null(x.LectureBatch));                                     // nothing linked
        Assert.Equal(before, after.Select(Snapshot).Order().ToList());                           // nothing changed
        Assert.Equal(5, plan.UnlinkedSessions.Count);
    }

    [Fact]
    public async Task A_session_of_only_another_programs_groups_is_not_part_of_this_programs_plan_at_all()
    {
        var w = await World.CreateAsync(factory);
        var api = new Api(await factory.SignedInClientAsync(), w);
        var businessOnly = await api.CreateSessionAsync(api.Draft(w.Business.Take(2), TeachingDay.Monday, 1, 0));
        var plan = await api.CreateThreeLecturePlanAsync();
        Assert.DoesNotContain(plan.UnlinkedSessions, x => x.Session.SessionId == businessOnly.Id);
        Assert.Null((await api.TimetableAsync()).Single().LectureBatch);
    }

    [Fact]
    public async Task Linking_an_exact_or_partial_match_happens_only_for_the_sessions_the_user_selects()
    {
        var (w, api, s) = await StartWithImportedSessionsAsync();
        var plan = await api.CreateThreeLecturePlanAsync();
        var same = plan.Batches.Select(b => Api.Batch(b.GroupIds, b.Id)).ToList();

        // select the exact match only
        var linkedExact = await api.SavePlanAsync(plan, same, links: [new(s["exact"].Id, 0)]);
        Assert.Equal(s["exact"].Id, Assert.Single(linkedExact.Batches[0].Sessions).SessionId);
        Assert.False(linkedExact.Batches[0].Sessions.Single().DiffersFromPlan);                  // Matches Plan
        Assert.Equal(4, linkedExact.UnlinkedSessions.Count);                                     // the others are still unlinked

        // later, select the partial match: it links and shows Differs from Plan, keeping its own groups
        var linkedPartial = await api.SavePlanAsync(linkedExact, linkedExact.Batches.Select(b => Api.Batch(b.GroupIds, b.Id)).ToList(), links: [new(s["partial"].Id, 1)]);
        var partial = Assert.Single(linkedPartial.Batches[1].Sessions);
        Assert.True(partial.DiffersFromPlan);
        Assert.Equal(w.BtRange(6, 7).Order(), partial.GroupIds.Order());
        Assert.Equal(3, partial.RemovedGroupIds.Count);                                          // I, J, K are planned but do not attend

        var timetable = await api.TimetableAsync();
        Assert.Equal(2, timetable.Count(x => x.LectureBatch is not null));
        Assert.Equal(w.BtRange(6, 7).Order(), timetable.Single(x => x.Id == s["partial"].Id).Groups.Select(g => g.GroupId).Order());
    }

    [Fact]
    public async Task A_session_spanning_batches_groupless_or_outside_the_plan_can_never_be_linked()
    {
        var (w, api, s) = await StartWithImportedSessionsAsync();
        var plan = await api.CreateThreeLecturePlanAsync();
        var same = plan.Batches.Select(b => Api.Batch(b.GroupIds, b.Id)).ToList();

        foreach (var (name, batchIndex) in new[] { ("crossing", 1), ("crossing", 2), ("groupless", 0), ("outside", 0), ("exact", 1) })   // "exact" linked to the wrong batch too
        {
            var r = await api.SaveRawAsync(new SaveLectureSplitRequest(plan.Version, null, same, null, [new(s[name].Id, batchIndex)]));
            var p = await ProblemOf(r);
            Assert.Equal(HttpStatusCode.BadRequest, p.Status);
            Assert.Contains(SplitIssueCodes.LinkNotAllowed, p.Details.Issues);
        }

        Assert.All(await api.TimetableAsync(), x => Assert.Null(x.LectureBatch));
        Assert.Equal(1, (await api.GetPlanAsync()).Version);                                      // all refused: plan untouched
    }

    [Fact]
    public async Task A_link_request_for_a_session_that_is_not_part_of_this_course_or_is_already_linked_is_refused()
    {
        var (w, api, s) = await StartWithImportedSessionsAsync();
        var plan = await api.CreateThreeLecturePlanAsync();
        var same = plan.Batches.Select(b => Api.Batch(b.GroupIds, b.Id)).ToList();
        var r = await api.SaveRawAsync(new SaveLectureSplitRequest(plan.Version, null, same, null, [new(424242, 0)]));
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);

        var linked = await api.SavePlanAsync(plan, same, links: [new(s["exact"].Id, 0)]);
        var again = await api.SaveRawAsync(new SaveLectureSplitRequest(linked.Version, null, same.Select(x => x).ToList(), null, [new(s["exact"].Id, 0)]));
        Assert.Equal(HttpStatusCode.BadRequest, again.StatusCode);                               // it is no longer an unlinked session
    }

    // ── groups added later / ineligible members ─────────────────────────────────────────────────

    [Fact]
    public async Task A_group_added_later_makes_the_plan_Need_Attention_without_being_placed_in_any_batch()
    {
        var (w, api, plan) = await StartWithPlanAsync();
        var newId = await factory.WithDbAsync(async db =>
        {
            var group = new CourseScheduling.Domain.Entities.StudentGroup { AcademicYearId = w.YearId, Name = "Q", ProgramId = w.BtId, Level = 1 };
            db.Groups.Add(group);
            await db.SaveChangesAsync();
            return group.Id;
        });

        var reopened = await api.GetPlanAsync();
        Assert.Equal(LectureSplitStatus.NeedsAttention, reopened.Status);
        Assert.Equal([newId], reopened.UnassignedGroupIds);
        Assert.Equal(plan.Version, reopened.Version);
        Assert.DoesNotContain(newId, reopened.Batches.SelectMany(b => b.GroupIds));              // never silently assigned
        Assert.Contains(reopened.Groups, g => g.Id == newId && g.IsEligible);

        var summary = (await api.Http.GetFromJsonAsync<List<LectureSplitSummaryDto>>($"/api/terms/{w.TermId}/lecture-splits", ApiFactory.Json))!.Single();
        Assert.Equal(LectureSplitStatus.NeedsAttention, summary.Status);
        Assert.Equal([newId], summary.UnassignedGroupIds);

        // the user fixes it by editing the distribution: adding Q to Lecture 3
        var fixedPlan = await api.SavePlanAsync(reopened, reopened.Batches.Select((b, i) => Api.Batch(i == 2 ? b.GroupIds.Append(newId) : b.GroupIds, b.Id)).ToList());
        Assert.Equal(LectureSplitStatus.Complete, fixedPlan.Status);
    }

    [Fact]
    public async Task An_archived_member_is_reported_as_ineligible_and_the_plan_is_not_silently_repaired()
    {
        var (w, api, plan) = await StartWithPlanAsync();
        await factory.WithDbAsync(async db =>
        {
            var group = await db.Groups.FirstAsync(g => g.Id == w.Bt[7]);
            group.IsArchived = true;
            await db.SaveChangesAsync();
        });

        var reopened = await api.GetPlanAsync();
        Assert.Equal(LectureSplitStatus.NeedsAttention, reopened.Status);
        Assert.Equal([w.Bt[7]], reopened.IneligibleGroupIds);
        Assert.Contains(w.Bt[7], reopened.Batches[1].GroupIds);                                  // still in its batch
        Assert.Contains(reopened.Groups, g => g.Id == w.Bt[7] && !g.IsEligible && g.IsArchived);
        Assert.Equal(plan.Version, reopened.Version);

        // and it cannot be saved back in: the group is no longer eligible
        var r = await api.SaveRawAsync(new SaveLectureSplitRequest(plan.Version, null, plan.Batches.Select(b => Api.Batch(b.GroupIds, b.Id)).ToList()));
        Assert.Contains(SplitIssueCodes.GroupNotEligible, (await ProblemOf(r)).Details.Issues);
    }

    // ── independence of programs ─────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Business_and_BT_keep_completely_independent_plans_for_the_same_shared_course()
    {
        var w = await World.CreateAsync(factory);
        var api = new Api(await factory.SignedInClientAsync(), w);
        var bt = await api.CreatePlanAsync([Api.Batch(w.BtRange(0, 7)), Api.Batch(w.BtRange(8, 15))], w.BtId);
        var biz = await api.CreatePlanAsync([Api.Batch(w.Business.Take(1)), Api.Batch(w.Business.Skip(1))], w.BusinessId);

        Assert.NotEqual(bt.PlanId, biz.PlanId);
        Assert.Equal(w.Business.Order(), biz.Batches.SelectMany(b => b.GroupIds).Order());
        Assert.Empty(biz.Batches.SelectMany(b => b.GroupIds).Intersect(w.Bt));
        Assert.Empty(bt.Batches.SelectMany(b => b.GroupIds).Intersect(w.Business));

        // editing BT never moves Business
        var bizBefore = (await api.GetPlanAsync(w.BusinessId)).Version;
        await api.SavePlanAsync(bt, [Api.Batch(w.Bt, bt.Batches[0].Id)]);
        var bizAfter = await api.GetPlanAsync(w.BusinessId);
        Assert.Equal(bizBefore, bizAfter.Version);
        Assert.Equal(2, bizAfter.Batches.Count);

        // each plan lists only its own program's groups
        Assert.All((await api.GetPlanAsync(w.BtId)).Groups, g => Assert.Contains(g.Id, w.Bt));
        Assert.All(bizAfter.Groups, g => Assert.Contains(g.Id, w.Business));

        // one summary per plan
        var summaries = await api.Http.GetFromJsonAsync<List<LectureSplitSummaryDto>>($"/api/terms/{w.TermId}/lecture-splits", ApiFactory.Json);
        Assert.Equal(new[] { w.BtId, w.BusinessId }.Order(), summaries!.Select(x => x.ProgramId).Order());
    }

    [Fact]
    public async Task A_course_offered_only_to_BT_gives_Business_nothing_to_split()
    {
        var w = await World.CreateAsync(factory, commonAudience: false);
        var api = new Api(await factory.SignedInClientAsync(), w);
        var biz = await api.GetPlanAsync(w.BusinessId);
        Assert.Empty(biz.Groups);                                                                 // the audience does not reach Business
        var r = await api.SaveRawAsync(new SaveLectureSplitRequest(0, null, [Api.Batch(w.Business)]), w.BusinessId);
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    // ── preview is read-only ────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Preview_and_refused_saves_change_neither_the_plan_nor_any_session()
    {
        var (w, api, plan) = await StartWithPlanAsync();
        var (proposed, draft) = MoveKScenario(w, api, plan);
        await api.CreateSessionAsync(draft);
        var before = (await api.TimetableAsync()).Select(Snapshot).Order().ToList();

        await api.PreviewAsync(proposed);
        await api.SaveRawAsync(new SaveLectureSplitRequest(plan.Version, null, proposed));                       // refused: no confirmation
        await api.SaveRawAsync(new SaveLectureSplitRequest(plan.Version, "deadbeef", proposed));                  // refused: stale hash

        var after = await api.GetPlanAsync();
        Assert.Equal(plan.Version, after.Version);
        Assert.Equal(plan.Batches[1].GroupIds.Order(), after.Batches[1].GroupIds.Order());
        Assert.Equal(before, (await api.TimetableAsync()).Select(Snapshot).Order().ToList());
    }
}
