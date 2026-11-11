using System.Text.Json;
using System.Text.Json.Serialization;
using CourseScheduling.Domain;
using CourseScheduling.Domain.Planning;
using CourseScheduling.Domain.Planning.Chat;
using CourseScheduling.Domain.Scheduling;

namespace CourseScheduling.Api.Features.Planner;

/// <summary>
/// The planner's conversation. It never writes to the official timetable: every message either builds the first draft, changes the DRAFT
/// (keeping as much of it as it can, and re-checking every rule), asks one short question, or explains why a request cannot be done and
/// offers an alternative. The server keeps no conversation: the screen sends the requests so far and the current draft with each message.
/// </summary>
public sealed class PlannerChatService(PlannerService planner)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    private sealed record Repair(bool Ok, PlanCandidate? Plan, IReadOnlyList<PlanDiagnostic> Blockers, int Unplaced, string? FirstUnplaced);

    public async Task<ChatResponseDto> HandleAsync(int termId, ChatRequestDto req, CancellationToken ct)
    {
        var t = new ChatTexts(req.Language != "en");
        var directives = (req.Directives ?? []).ToList();
        var working = (req.Working ?? []).ToList();
        var built = await planner.BuildAsync(termId, req.Scope, ChatConfig.From(directives, ChatConfig.Quick()), null, ct);

        if (req.Initial || (working.Count == 0 && string.IsNullOrWhiteSpace(req.Message)))
        {
            return await GenerateAsync(t, built, directives, null, ct);
        }

        var message = req.Message ?? "";
        var ctx = new ChatContext(req.Context?.SelectedGroupId, req.Context?.SelectedStaffId);
        var pending = req.Pending is null ? null : new ChatPending(req.Pending.Kind, req.Pending.Data);

        // "should I do the alternative?" is answered here, because the alternative travels inside the question
        if (pending is { Kind: "alt" })
        {
            var yes = req.Choice == "yes" || (req.Choice is null && ChatParser.Parse(message, built.Lexicon, ctx, new ChatPending("alignTas", new Dictionary<string, string>())).Add.Count > 0);
            if (yes && pending.Data.TryGetValue("directive", out var json) && JsonSerializer.Deserialize<ChatDirective>(json, Json) is { } alt)
            {
                return await ApplyAsync(t, built, directives, [alt], working, ct);
            }

            if (req.Choice == "no" || ChatParser.Parse(message, built.Lexicon, ctx, new ChatPending("alignTas", new Dictionary<string, string>())).Declined)
            {
                return Info(t, built, directives, t.Declined());
            }
        }

        var parse = ChatParser.Parse(message, built.Lexicon, ctx, pending is { Kind: "alt" } ? null : pending, req.Choice);

        if (parse.Reset)
        {
            return await GenerateAsync(t, built, [], t.StartedOver(), ct);
        }

        if (parse.UndoLast)
        {
            if (directives.Count == 0) return Info(t, built, directives, t.NothingToUndo());
            var remaining = directives.Take(directives.Count - 1).ToList();
            return new ChatResponseDto("undo", t.Undone(t.Describe(directives[^1])), [], null, remaining, Requests(t, remaining), null, []);
        }

        if (parse.Help) return Info(t, built, directives, t.Help());
        if (parse.Declined) return Info(t, built, directives, t.Declined());
        if (parse.Rule is { } rule) return Info(t, built, directives, t.Arabic ? rule.Ar : rule.En);
        if (parse.Question is { } q) return Ask(t, built, directives, q);
        if (parse.Unknown || parse.Add.Count == 0) return Info(t, built, directives, t.Unknown());

        return await ApplyAsync(t, built, directives, parse.Add, working, ct);
    }

    // ── the first draft ─────────────────────────────────────────────────────────

    private async Task<ChatResponseDto> GenerateAsync(ChatTexts t, PlannerService.Built built, List<ChatDirective> directives, string? prefix, CancellationToken ct)
    {
        if (built.Problem.Units.Count == 0)
        {
            return Info(t, built, directives, t.Arabic
                ? "مفيش جلسات أجهزها في النطاق ده. اتأكد إن المواد ليها جمهور ومعيدين في صفحة المواد والتدريس."
                : "There are no sessions to plan in this scope. Check that the courses have an audience and staff under Courses & teaching.");
        }

        var config = ChatConfig.From(directives, new PlannerConfig { Seed = 1, Iterations = 2500, TimeLimitMs = 15000, CandidateCount = 1 });
        var problem = built.Problem.With(config);
        var result = await Task.Run(() => TimetablePlanner.Generate(problem, allowPartial: true, ct), ct);
        var plan = result.Candidates[0];
        var reply = t.Initial(plan.Placements.Count, plan.GroupDays?.Count ?? 0, Holidays(t, plan), Extra(t, built, plan), plan.Unscheduled.Count, plan.Unscheduled.FirstOrDefault()?.Title);
        return new ChatResponseDto("generated", prefix is null ? reply : prefix + " " + reply, [], null, directives, Requests(t, directives), PlanOf(built, plan), []);
    }

    private static string Holidays(ChatTexts t, PlanCandidate plan)
    {
        var groups = plan.GroupDays ?? [];
        return t.HolidaysLine(groups.Count(g => g.Weekend == TeachingDay.Saturday), groups.Count(g => g.Weekend == TeachingDay.Thursday));
    }

    private static string Extra(ChatTexts t, PlannerService.Built built, PlanCandidate plan) =>
        t.ExtraLine((plan.GroupDays ?? []).Where(g => g.ExtraOff is not null).GroupBy(g => (g.ProgramId, g.Level)).Select(g =>
            (built.Lexicon.Programs.FirstOrDefault(p => p.Id == g.Key.ProgramId)?.Name ?? "", g.Key.Level ?? 0, g.First().ExtraOff!.Value)).OrderBy(e => e.Item2));

    private static ChatPlanDto PlanOf(PlannerService.Built built, PlanCandidate plan) =>
        new(built.Units, built.Rooms, plan.Placements.Select(p => new PlacementDto(p.Key, p.Day, p.StartPeriod, p.RoomId)).ToList(), plan.Unscheduled,
            plan.GroupDays ?? [], plan.Metrics.Staff);

    private static IReadOnlyList<RequestNoteDto> Requests(ChatTexts t, IReadOnlyList<ChatDirective> list) => list.Select(d => new RequestNoteDto(d.Id, t.Describe(d))).ToList();

    private static ChatResponseDto Info(ChatTexts t, PlannerService.Built built, List<ChatDirective> directives, string reply) =>
        new("info", reply, [], null, directives, Requests(t, directives), null, []);

    private static ChatResponseDto Ask(ChatTexts t, PlannerService.Built built, List<ChatDirective> directives, ChatQuestion q) =>
        new("question", t.Arabic ? q.Ar : q.En, [], new ChatQuestionDto(q.Kind, t.Arabic ? q.Ar : q.En, q.Options.Select(o => new ChatOptionDto(o.Value, t.Arabic ? o.LabelAr : o.LabelEn)).ToList(), q.Data),
            directives, Requests(t, directives), null, []);

    // ── changing the draft ──────────────────────────────────────────────────────

    private async Task<ChatResponseDto> ApplyAsync(ChatTexts t, PlannerService.Built built, List<ChatDirective> directives, IReadOnlyList<ChatDirective> add,
        List<PlacementDto> working, CancellationToken ct)
    {
        var merged = ChatConfig.Merge(directives, add);
        var oldProblem = built.Problem;
        var newProblem = oldProblem.With(ChatConfig.From(merged, ChatConfig.Quick()));
        var old = working.Select(p => new Placement(p.Key, p.Day, p.StartPeriod, p.RoomId)).ToList();
        var main = add[^1];

        var fix = await Task.Run(() => Fix(newProblem, oldProblem, old, add, 2, ct), ct);
        if (fix.Ok && fix.Plan is { } plan)
        {
            var changes = Diff(built, old, plan.Placements);
            var notes = Satisfaction(t, built, newProblem, oldProblem, old, plan, add);
            return new ChatResponseDto("applied", t.Applied(main, changes.Count, ""), notes, null, merged, Requests(t, merged), PlanOf(built, plan), changes);
        }

        // it cannot be done as asked: say why, keep the draft, and look for a nearby alternative that does work
        var why = Why(t, built, fix);
        ChatDirective? alternative = null;
        foreach (var alt in Alternatives(main, built))
        {
            var altMerged = ChatConfig.Merge(directives, [alt]);
            var altProblem = oldProblem.With(ChatConfig.From(altMerged, ChatConfig.Quick()));
            var tried = await Task.Run(() => Fix(altProblem, oldProblem, old, [alt], 1, ct), ct);
            if (tried.Ok) { alternative = alt; break; }
        }

        var reply = t.CannotMove(main, why, alternative is null ? null : t.Alternative(alternative));
        ChatQuestionDto? question = alternative is null ? null : new ChatQuestionDto("alt", t.Alternative(alternative),
            [new ChatOptionDto("yes", t.Arabic ? "أيوه نفّذه" : "Yes, do it"), new ChatOptionDto("no", t.Arabic ? "لا" : "No")],
            new Dictionary<string, string> { ["directive"] = JsonSerializer.Serialize(alternative, Json) });
        return new ChatResponseDto("rejected", reply, [], question, directives, Requests(t, directives), null, []);
    }

    /// <summary>
    /// Repairs the draft for the new requests with as few moves as possible: first only the sessions the request touches, then also the
    /// sessions that share a group or a teacher with them, and only as a last resort the whole timetable. Every result is checked again.
    /// </summary>
    private static Repair Fix(PlannerProblem problem, PlannerProblem oldProblem, List<Placement> working, IReadOnlyList<ChatDirective> add, int maxLevel, CancellationToken ct)
    {
        var units = problem.Units.ToDictionary(u => u.Key);
        var level0 = Affected(problem, oldProblem, working, add);
        var all = units.Keys.ToHashSet();
        var level1 = Expand(problem, level0);
        var sets = new[] { level0, level1, all }.Take(maxLevel + 1).ToList();
        PlannerResult? last = null;
        PlanCandidate? lastPlan = null;
        foreach (var free in sets)
        {
            ct.ThrowIfCancellationRequested();
            var pinned = working.Where(p => units.ContainsKey(p.Key) && !free.Contains(p.Key)).ToList();
            var attempt = problem.With(problem.Config, pinned);
            last = TimetablePlanner.Generate(attempt, allowPartial: false, ct);
            if (last.Blocked) return new Repair(false, null, last.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Blocker).ToList(), 0, null);
            var plan = last.Candidates.FirstOrDefault();
            if (plan is null) continue;
            lastPlan = plan;
            if (plan.Unscheduled.Count == 0 && TimetablePlanner.Validate(attempt, plan.Placements).Conflicts == 0) return new Repair(true, plan, [], 0, null);
        }

        return new Repair(false, null, [], lastPlan?.Unscheduled.Count ?? 0, lastPlan?.Unscheduled.FirstOrDefault()?.Title);
    }

    private static HashSet<string> Affected(PlannerProblem problem, PlannerProblem oldProblem, List<Placement> working, IReadOnlyList<ChatDirective> add)
    {
        var set = new HashSet<string>();
        var byKey = working.ToDictionary(p => p.Key, p => p, StringComparer.Ordinal);

        // anything that now breaks a rule
        foreach (var u in TimetablePlanner.Validate(problem, working).Units.Where(u => u.Issues.Any(i => i.Severity == IssueSeverity.Conflict))) set.Add(u.Key);

        IEnumerable<PlanUnit> Of(Func<PlanUnit, bool> pick) => problem.Units.Where(pick);

        // groups whose days off really changed (a level asked to be off on the day it already was changes nothing)
        var changedGroups = problem.Policy.Groups.Where(g => !oldProblem.Policy.Groups.TryGetValue(g.Key, out var before) || !before.OffDays.SequenceEqual(g.Value.OffDays)).Select(g => g.Key).ToHashSet();
        foreach (var u in Of(u => u.Groups.Any(g => changedGroups.Contains(g.GroupId)))) set.Add(u.Key);

        foreach (var d in add)
        {
            switch (d.Kind)
            {
                case DirectiveKinds.StaffDayOff:
                    foreach (var u in Of(u => u.Staff.Any(s => s.StaffId == d.StaffId) && byKey.TryGetValue(u.Key, out var p) && p.Day == d.Day)) set.Add(u.Key);
                    break;
                case DirectiveKinds.StaffOnlyDay:
                    foreach (var u in Of(u => u.Staff.Any(s => s.StaffId == d.StaffId) && byKey.TryGetValue(u.Key, out var p) && p.Day != d.Day)) set.Add(u.Key);
                    break;
                case DirectiveKinds.GroupWeekend or DirectiveKinds.LevelDayOff or DirectiveKinds.PreferWeekend:
                    break;   // covered by the groups whose days off changed
                case DirectiveKinds.FocusGroup:
                    foreach (var u in Of(u => u.Groups.Any(g => g.GroupId == d.GroupId))) set.Add(u.Key);
                    break;
                case DirectiveKinds.RoleDayOff:
                    foreach (var u in Of(u => u.Staff.Any(s => problem.StaffRoles.GetValueOrDefault(s.StaffId) == d.Role) && byKey.TryGetValue(u.Key, out var p) && p.Day == d.Day)) set.Add(u.Key);
                    break;
                case DirectiveKinds.StaffMaxDays:
                    foreach (var u in Of(u => u.Staff.Any(s => s.StaffId == d.StaffId))) set.Add(u.Key);
                    break;
                case DirectiveKinds.SpreadSessions:
                    foreach (var u in Of(u => u.Type == d.Type && u.Tags.Any(tag => tag.Level == d.Level))) set.Add(u.Key);
                    break;
                case DirectiveKinds.NoLate:
                    foreach (var u in Of(u => byKey.TryGetValue(u.Key, out var p) && p.StartPeriod + u.PeriodCount - 1 > 5)) set.Add(u.Key);
                    break;
                case DirectiveKinds.AlignTas:
                    var courses = problem.Units.GroupBy(u => u.OfferingId).Where(g => g.SelectMany(u => u.Staff.Select(s => s.StaffId)).Distinct().Count() >= 2).Select(g => g.Key).ToHashSet();
                    foreach (var u in Of(u => courses.Contains(u.OfferingId))) set.Add(u.Key);
                    break;
                case DirectiveKinds.MinimizeGaps:
                    var gappy = problem.Units.SelectMany(u => u.Groups.Select(g => g.GroupId)).Distinct().Where(g => HasGap(problem, working, g)).ToHashSet();
                    foreach (var u in Of(u => u.Groups.Any(g => gappy.Contains(g.GroupId)))) set.Add(u.Key);
                    break;
            }
        }

        return set;
    }

    private static bool HasGap(PlannerProblem problem, List<Placement> working, int groupId)
    {
        var units = problem.Units.ToDictionary(u => u.Key);
        foreach (var day in working.Where(p => units.TryGetValue(p.Key, out var u) && u.Groups.Any(g => g.GroupId == groupId)).GroupBy(p => p.Day))
        {
            var periods = day.SelectMany(p => Enumerable.Range(p.StartPeriod, units[p.Key].PeriodCount)).Distinct().ToList();
            if (periods.Max() - periods.Min() + 1 > periods.Count) return true;
        }

        return false;
    }

    private static HashSet<string> Expand(PlannerProblem problem, HashSet<string> keys)
    {
        var groups = problem.Units.Where(u => keys.Contains(u.Key)).SelectMany(u => u.Groups.Select(g => g.GroupId)).ToHashSet();
        var staff = problem.Units.Where(u => keys.Contains(u.Key)).SelectMany(u => u.Staff.Select(s => s.StaffId)).ToHashSet();
        return problem.Units.Where(u => keys.Contains(u.Key) || u.Groups.Any(g => groups.Contains(g.GroupId)) || u.Staff.Any(s => staff.Contains(s.StaffId))).Select(u => u.Key).ToHashSet();
    }

    private static List<ChatChangeDto> Diff(PlannerService.Built built, List<Placement> before, IReadOnlyList<Placement> after)
    {
        var was = before.ToDictionary(p => p.Key);
        var titles = built.Problem.Units.ToDictionary(u => u.Key, u => u.Title);
        return after.Where(p => !was.TryGetValue(p.Key, out var w) || w.Day != p.Day || w.StartPeriod != p.StartPeriod || w.RoomId != p.RoomId)
            .Select(p => new ChatChangeDto(p.Key, titles.GetValueOrDefault(p.Key, p.Key), was.TryGetValue(p.Key, out var w) ? new PlacementDto(w.Key, w.Day, w.StartPeriod, w.RoomId) : null,
                new PlacementDto(p.Key, p.Day, p.StartPeriod, p.RoomId)))
            .Take(60).ToList();
    }

    // ── saying why not, and what else would work ────────────────────────────────

    private static string Why(ChatTexts t, PlannerService.Built built, Repair fix)
    {
        var titles = built.Problem.Units.ToDictionary(u => u.Key, u => u.Title);
        if (fix.Blockers.Count > 0)
        {
            var b = fix.Blockers[0];
            var title = b.UnitKeys.Select(k => titles.GetValueOrDefault(k)).FirstOrDefault(x => x is not null) ?? "";
            return b.Code switch
            {
                "NoPossibleTime" => t.Why("nowhere", title),
                "StaffOverloaded" or "FreeDayImpossible" => t.Arabic ? "حمل الدكتور أو المعيد أكبر من الأيام اللي هيتاح فيها." : "That teacher has more periods than the days left allow.",
                "GroupOverloaded" => t.Arabic ? "جلسات المجموعة أكتر من أيام دراستها بعد الطلب ده." : "The group has more periods than its working days can hold.",
                "RoomCapacity" => t.Arabic ? "القاعات مش كفاية للمواعيد المتبقية." : "There are not enough rooms for the remaining times.",
                _ => t.Arabic ? "في قاعدة مش هينفع تتكسر." : b.Message,
            };
        }

        return t.Why("unplaced", fix.FirstUnplaced is null ? t.Sessions(fix.Unplaced) : $"{t.Sessions(Math.Max(1, fix.Unplaced))} ({fix.FirstUnplaced})");
    }

    private static IEnumerable<ChatDirective> Alternatives(ChatDirective d, PlannerService.Built built)
    {
        TeachingDay[] midweek = [TeachingDay.Sunday, TeachingDay.Monday, TeachingDay.Tuesday, TeachingDay.Wednesday];
        switch (d.Kind)
        {
            case DirectiveKinds.StaffDayOff:
                foreach (var day in SchedulingRules.Days.Where(x => x != d.Day)) yield return d with { Id = Guid.NewGuid().ToString("N")[..8], Day = day };
                break;
            case DirectiveKinds.LevelDayOff:
                foreach (var day in midweek.Where(x => x != d.Day)) yield return d with { Id = Guid.NewGuid().ToString("N")[..8], Day = day };
                break;
            case DirectiveKinds.GroupWeekend when d.Day is TeachingDay.Saturday or TeachingDay.Thursday:
                yield return d with { Id = Guid.NewGuid().ToString("N")[..8], Day = d.Day == TeachingDay.Saturday ? TeachingDay.Thursday : TeachingDay.Saturday };
                break;
        }
    }

    // ── telling how well a soft request worked ──────────────────────────────────

    private static List<string> Satisfaction(ChatTexts t, PlannerService.Built built, PlannerProblem problem, PlannerProblem oldProblem, List<Placement> before, PlanCandidate plan, IReadOnlyList<ChatDirective> add)
    {
        var notes = new List<string>();
        var units = problem.Units.ToDictionary(u => u.Key);
        var placed = plan.Placements.ToDictionary(p => p.Key);
        var beforeMetrics = TimetablePlanner.Validate(oldProblem, before).Metrics;
        foreach (var d in add)
        {
            switch (d.Kind)
            {
                case DirectiveKinds.RoleDayOff when d.Day is { } day:
                {
                    var busy = plan.Placements.Where(p => p.Day == day && units[p.Key].Staff.Any(s => problem.StaffRoles.GetValueOrDefault(s.StaffId) == d.Role))
                        .SelectMany(p => units[p.Key].Staff.Select(s => problem.Base.Staff.GetValueOrDefault(s.StaffId)?.Name ?? "")).Distinct().OrderBy(n => n).ToList();
                    notes.Add(busy.Count == 0
                        ? (t.Arabic ? $"✔ {(d.Role == StaffRole.Doctor ? "كل الدكاترة" : "كل المعيدين")} فاضيين يوم {t.Day(day)}." : $"✔ Everyone is free on {t.Day(day)}.")
                        : (t.Arabic ? $"مقدرتش أفضّي يوم {t.Day(day)} للكل: لسه {string.Join("، ", busy.Take(5).Select(t.Iso))} عندهم شغل." : $"I could not free {t.Day(day)} for everyone: {string.Join(", ", busy.Take(5))} still teach then."));
                    break;
                }

                case DirectiveKinds.StaffMaxDays when d.StaffId is { } sid && d.Count is { } max:
                {
                    var days = plan.Placements.Where(p => units[p.Key].Staff.Any(s => s.StaffId == sid)).Select(p => p.Day).Distinct().OrderBy(x => x).ToList();
                    notes.Add(days.Count <= max
                        ? (t.Arabic ? $"✔ {t.Iso(d.StaffName)} بقى بيدرّس {t.Days(days)} بس." : $"✔ {d.StaffName} now teaches on {t.Days(days)} only.")
                        : (t.Arabic ? $"قدرت أوصّل {t.Iso(d.StaffName)} لـ {days.Count} أيام ({t.Days(days)}) مش {max}، لأن مواعيده والقاعات مش بتسمح بأكتر من كده." : $"I could only get {d.StaffName} down to {days.Count} days ({t.Days(days)}), not {max}: his times and the rooms do not allow more."));
                    break;
                }

                case DirectiveKinds.NoLate:
                {
                    var late = plan.Placements.Count(p => p.StartPeriod + units[p.Key].PeriodCount - 1 > 5);
                    notes.Add(late == 0 ? (t.Arabic ? "✔ مفيش جلسة بتخلص بعد الفترة الخامسة." : "✔ No session ends after period 5.")
                        : (t.Arabic ? $"لسه {t.Sessions(late)} بتخلص بعد الفترة الخامسة، ملقيتش بديل ليها من غير تعارض." : $"{t.Sessions(late)} still end after period 5; I found no alternative without a conflict."));
                    break;
                }

                case DirectiveKinds.MinimizeGaps:
                    notes.Add(t.Arabic ? $"الفترات الفاضية بين المحاضرات: كانت {beforeMetrics.TotalGaps} وبقت {plan.Metrics.TotalGaps}." : $"Empty periods between sessions: {beforeMetrics.TotalGaps} before, {plan.Metrics.TotalGaps} now.");
                    break;

                case DirectiveKinds.SpreadSessions when d.Level is { } level && d.Type is { } type:
                {
                    var clashes = problem.Units.Where(u => u.Type == type && u.Tags.Any(tag => tag.Level == level) && placed.ContainsKey(u.Key))
                        .SelectMany(u => u.Groups.Select(g => (g.GroupId, placed[u.Key].Day))).GroupBy(x => x).Count(g => g.Count() > 1);
                    notes.Add(clashes == 0 ? (t.Arabic ? $"✔ {t.Type(type)} {t.Level(level)} كلها في أيام مختلفة لكل مجموعة." : $"✔ Every group's {t.Type(type)} are on different days.")
                        : (t.Arabic ? $"لسه {clashes} مجموعة عندها أكتر من {t.Type(type)} في نفس اليوم." : $"{clashes} group(s) still have more than one on the same day."));
                    break;
                }

                case DirectiveKinds.PreferWeekend when d.Day is { } day:
                {
                    var groups = plan.GroupDays ?? [];
                    var on = groups.Count(g => g.Weekend == day);
                    notes.Add(t.Arabic ? $"{on} من {t.Groups(groups.Count)} إجازتها {t.Day(day)}." : $"{on} of {groups.Count} groups are off on {t.Day(day)}.");
                    if (on < groups.Count)
                    {
                        var stuck = groups.Where(g => g.Weekend != day).Select(g => g.Name).Take(4);
                        notes.Add(t.Arabic ? $"الباقي ({string.Join("، ", stuck.Select(t.Iso))}) مواعيد دكاترتهم المؤكدة مش بتسمح." : $"The rest ({string.Join(", ", stuck)}) cannot, because of their teachers' confirmed days.");
                    }

                    break;
                }

                case DirectiveKinds.AlignTas:
                {
                    var extra = 0;
                    foreach (var course in problem.Units.Where(u => placed.ContainsKey(u.Key) && u.Staff.Count > 0).GroupBy(u => u.OfferingId))
                    {
                        var perStaff = course.SelectMany(u => u.Staff.Select(s => (s.StaffId, placed[u.Key].Day))).GroupBy(x => x.StaffId).Select(g => g.Select(x => x.Day).Distinct().Count()).ToList();
                        if (perStaff.Count >= 2) extra += course.Select(u => placed[u.Key].Day).Distinct().Count() - perStaff.Max();
                    }

                    notes.Add(extra == 0 ? (t.Arabic ? "✔ معيدين كل مادة بينزلوا في نفس الأيام." : "✔ The TAs of each course come on the same days.")
                        : (t.Arabic ? $"قربتهم من بعض، بس لسه {extra} يوم زيادة في مواد فيها أكتر من معيد." : $"Closer together, but {extra} extra day(s) remain in courses with several TAs."));
                    break;
                }

                case DirectiveKinds.FocusGroup when d.GroupId is { } gid:
                {
                    var longest = plan.Placements.Where(p => units[p.Key].Groups.Any(g => g.GroupId == gid)).GroupBy(p => p.Day)
                        .Select(g => g.Max(p => p.StartPeriod + units[p.Key].PeriodCount - 1) - g.Min(p => p.StartPeriod) + 1).DefaultIfEmpty(0).Max();
                    notes.Add(t.Arabic ? $"أطول يوم لـ {t.Iso(d.GroupName)} بقى {longest} فترات." : $"{d.GroupName}'s longest day is now {longest} periods.");
                    break;
                }
            }
        }

        return notes;
    }
}
