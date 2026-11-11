using System.Net;
using System.Net.Http.Json;
using CourseScheduling.Api.Features.Planner;
using CourseScheduling.Domain;
using CourseScheduling.Domain.Entities;
using CourseScheduling.Domain.Planning.Chat;
using Microsoft.EntityFrameworkCore;

namespace CourseScheduling.Api.Tests;

/// <summary>The planner chat over real HTTP: the first draft, requests in Egyptian Arabic and English, questions, refusals with an alternative, and the draft never touching the official timetable.</summary>
[Collection("api")]
public class PlannerChatApiTests(ApiFactory factory)
{
    private static int _years = 2140;

    private sealed record Setup(HttpClient Http, int TermId, int BtId, int BizId, Dictionary<string, int> Staff, List<int> BtL1, List<int> BtL4, List<int> BizL4);

    /// <summary>Business Technology and Business, each with Level 1 (two groups) and Level 4 (two groups), a doctor per level and TAs.</summary>
    private async Task<Setup> StartAsync(Action<Dictionary<string, StaffMember>>? tweak = null)
    {
        var http = await factory.SignedInClientAsync();
        var n = Guid.NewGuid().ToString("N")[..6];
        var data = await factory.WithDbAsync(async db =>
        {
            var year = new AcademicYear { StartYear = Interlocked.Increment(ref _years) };
            var term = new Term { AcademicYear = year, Type = TermType.Fall };
            var bt = new AcademicProgram { Name = $"Business Technology {n}" };
            var biz = new AcademicProgram { Name = $"Business {n}" };
            db.AddRange(year, term, bt, biz);
            await db.SaveChangesAsync();

            StudentGroup G(AcademicProgram p, string name, int level) => new() { AcademicYearId = year.Id, Name = name, ProgramId = p.Id, Level = level };
            var btL1 = new[] { G(bt, "A", 1), G(bt, "B", 1) };
            var btL4 = new[] { G(bt, "A", 4), G(bt, "B", 4) };
            var bizL4 = new[] { G(biz, "A", 4), G(biz, "B", 4) };
            db.Groups.AddRange(btL1.Concat(btL4).Concat(bizL4));

            var people = new Dictionary<string, StaffMember>();
            StaffMember P(string key, string name, StaffRole role) => people[key] = new StaffMember { FullName = name, CurrentRole = role };
            P("ahmed", "Dr Ahmed", StaffRole.Doctor); P("reham", "Dr Reham", StaffRole.Doctor); P("saad", "Dr Saad", StaffRole.Doctor); P("wael", "Dr Wael", StaffRole.Doctor);
            P("gamal", "Gamal", StaffRole.TeachingAssistant); P("omar", "Omar", StaffRole.TeachingAssistant); P("paula", "Paula", StaffRole.TeachingAssistant);
            tweak?.Invoke(people);
            db.Staff.AddRange(people.Values);
            await db.SaveChangesAsync();

            async Task Course(string code, AcademicProgram program, int level, TeachingComponents components, string doctor, string? ta1, string? ta2 = null)
            {
                var course = new Course { Code = $"{code} {n}", Name = $"Course {code}", Components = components, LecturePeriods = 2 };
                var offering = new CourseOffering { Term = term, Course = course };
                offering.Audiences.Add(new OfferingAudience { ProgramId = program.Id, Level = level });
                db.Add(offering);
                await db.SaveChangesAsync();
                db.OfferingStaff.Add(new OfferingStaff { OfferingId = offering.Id, StaffMemberId = people[doctor].Id, RoleAtAssignment = StaffRole.Doctor, IsPrimaryDoctor = true, Components = TeachingComponents.Lecture });
                foreach (var ta in new[] { ta1, ta2 }.Where(x => x is not null))
                {
                    db.OfferingStaff.Add(new OfferingStaff { OfferingId = offering.Id, StaffMemberId = people[ta!].Id, RoleAtAssignment = StaffRole.TeachingAssistant, Components = components & (TeachingComponents.Tutorial | TeachingComponents.Lab) });
                }

                await db.SaveChangesAsync();
            }

            var all = TeachingComponents.Lecture | TeachingComponents.Tutorial | TeachingComponents.Lab;
            var lab = TeachingComponents.Lecture | TeachingComponents.Lab;
            await Course("BT1", bt, 1, all, "ahmed", "gamal");
            await Course("BT1B", bt, 1, lab, "reham", "omar");
            await Course("BT4", bt, 4, lab, "saad", "paula");
            await Course("BZ4", biz, 4, lab, "wael", "omar");
            return (term.Id, bt.Id, biz.Id, people.ToDictionary(kv => kv.Key, kv => kv.Value.Id), btL1.Select(g => g.Id).ToList(), btL4.Select(g => g.Id).ToList(), bizL4.Select(g => g.Id).ToList());
        });

        if (!await factory.WithDbAsync(db => db.Rooms.AnyAsync(r => r.Type == RoomType.Lab)))
        {
            await factory.WithDbAsync(async db =>
            {
                db.Rooms.AddRange(new Room { Code = "BL1", Type = RoomType.Lab }, new Room { Code = "BL2", Type = RoomType.Lab });
                await db.SaveChangesAsync();
            });
        }

        return new Setup(http, data.Item1, data.Item2, data.Item3, data.Item4, data.Item5, data.Item6, data.Item7);
    }

    private async Task<ChatResponseDto> SayAsync(Setup s, string? message, IReadOnlyList<ChatDirective>? directives = null, IReadOnlyList<PlacementDto>? working = null,
        string language = "ar", ChatPendingDto? pending = null, string? choice = null, bool initial = false, ChatContextDto? context = null)
    {
        var r = await s.Http.PostAsJsonAsync($"/api/terms/{s.TermId}/planner/chat",
            new ChatRequestDto(message, language, new PlannerScopeDto(), directives ?? [], working ?? [], context, pending, choice, initial), ApiFactory.Json);
        await Api.Assert200(r);
        return (await r.Content.ReadFromJsonAsync<ChatResponseDto>(ApiFactory.Json))!;
    }

    private Task<ChatResponseDto> StartPlanAsync(Setup s, string language = "ar") => SayAsync(s, null, initial: true, language: language);

    private static ChatPendingDto PendingOf(ChatQuestionDto q) => new(q.Kind, q.Data.ToDictionary(kv => kv.Key, kv => kv.Value));

    private Task<int> OfficialSessionsAsync(Setup s) => factory.WithDbAsync(db => db.Sessions.CountAsync(x => x.TermId == s.TermId));

    private static HashSet<TeachingDay> DaysOfUnits(ChatPlanDto plan, Func<PlannerUnitDto, bool> pick) =>
        plan.Placements.Where(p => pick(plan.Units.Single(u => u.Key == p.Key))).Select(p => p.Day).ToHashSet();

    // 1, 2, 3, 4, 14, 15 ─ the first draft follows the college rules and touches nothing official
    [Fact]
    public async Task The_first_draft_gives_groups_five_days_and_level_4_four_and_changes_nothing_official()
    {
        var s = await StartAsync();
        var r = await StartPlanAsync(s);
        Assert.Equal("generated", r.Outcome);
        Assert.NotNull(r.Plan);
        Assert.Contains("جهزت الجدول المبدئي", r.Reply);
        Assert.Contains("خمس أيام", r.Reply);
        Assert.Empty(r.Plan!.Unscheduled);

        foreach (var info in r.Plan.GroupDays)
        {
            Assert.True(info.Weekend is TeachingDay.Saturday or TeachingDay.Thursday);
            Assert.Equal(info.Level == 4 ? 4 : 5, info.WorkingDays.Count);
            Assert.DoesNotContain(info.Weekend, info.WorkingDays);
            var used = DaysOfUnits(r.Plan, u => u.Groups.Any(g => g.GroupId == info.GroupId));
            Assert.All(used, d => Assert.Contains(d, info.WorkingDays));
            if (info.Level == 4) Assert.NotNull(info.ExtraOff);
        }

        Assert.Equal(0, await OfficialSessionsAsync(s));   // generating never touches the official timetable
    }

    // 6, 7 ─ a doctor's day off, in Egyptian Arabic, applied to the draft only
    [Fact]
    public async Task A_doctors_day_off_in_Arabic_changes_the_draft_and_explains_it()
    {
        var s = await StartAsync();
        var first = await StartPlanAsync(s);
        var reply = await SayAsync(s, "خلي دكتور أحمد أجازته يوم الاتنين", first.Directives, first.Plan!.Placements);
        Assert.Equal("applied", reply.Outcome);
        Assert.Contains("تمام", reply.Reply);
        Assert.Contains("أجازته الاتنين", reply.Reply);
        var d = Assert.Single(reply.Directives);
        Assert.Equal((DirectiveKinds.StaffDayOff, s.Staff["ahmed"], TeachingDay.Monday), (d.Kind, d.StaffId, d.Day));
        Assert.Empty(reply.Plan!.Unscheduled);
        Assert.DoesNotContain(TeachingDay.Monday, DaysOfUnits(reply.Plan, u => u.Staff.Any(x => x.StaffId == s.Staff["ahmed"])));
        Assert.Contains(reply.Requests, x => x.Text.Contains("أجازته"));
        Assert.Equal(0, await OfficialSessionsAsync(s));
    }

    [Fact]
    public async Task A_teachers_only_day_in_Arabic_puts_every_session_on_that_day()
    {
        var s = await StartAsync();
        var first = await StartPlanAsync(s);
        var reply = await SayAsync(s, "المعيد جمال لازم يبقى يوم الأربعاء بس", first.Directives, first.Plan!.Placements);
        Assert.Equal("applied", reply.Outcome);
        var d = Assert.Single(reply.Directives);
        Assert.Equal((DirectiveKinds.StaffOnlyDay, s.Staff["gamal"], TeachingDay.Wednesday), (d.Kind, d.StaffId, d.Day));
        Assert.All(DaysOfUnits(reply.Plan!, u => u.Staff.Any(x => x.StaffId == s.Staff["gamal"])), day => Assert.Equal(TeachingDay.Wednesday, day));
        Assert.Contains("يومه الوحيد", reply.Reply);
        Assert.Equal(0, await OfficialSessionsAsync(s));
    }

    [Fact]
    public async Task A_TAs_day_off_in_Arabic_is_applied_when_it_can_be()
    {
        var s = await StartAsync();
        var first = await StartPlanAsync(s);
        var reply = await SayAsync(s, "خلي المعيد جمال أجازته يوم الأربعاء", first.Directives, first.Plan!.Placements);
        Assert.Equal("applied", reply.Outcome);
        Assert.DoesNotContain(TeachingDay.Wednesday, DaysOfUnits(reply.Plan!, u => u.Staff.Any(x => x.StaffId == s.Staff["gamal"])));
    }

    // 3 ─ Level 4 free day, chosen in chat, and Business / BT stay independent
    [Fact]
    public async Task Level_4s_extra_holiday_can_be_chosen_and_programs_stay_independent()
    {
        var s = await StartAsync();
        var first = await StartPlanAsync(s);
        var reply = await SayAsync(s, "سنة رابعة بي تي أجازتها الأربعاء", first.Directives, first.Plan!.Placements);
        Assert.Equal("applied", reply.Outcome);
        var bt = reply.Plan!.GroupDays.Where(g => g.Level == 4 && s.BtL4.Contains(g.GroupId)).ToList();
        var biz = reply.Plan.GroupDays.Where(g => g.Level == 4 && s.BizL4.Contains(g.GroupId)).ToList();
        Assert.All(bt, g => Assert.Equal(TeachingDay.Wednesday, g.ExtraOff));
        Assert.All(biz, g => Assert.NotEqual(TeachingDay.Wednesday, g.ExtraOff));   // the request named BT only
        Assert.DoesNotContain(TeachingDay.Wednesday, DaysOfUnits(reply.Plan, u => u.Groups.Any(g => s.BtL4.Contains(g.GroupId))));

        // changing the same request replaces it
        var changed = await SayAsync(s, "غير أجازة سنة رابعة بي تي ليوم التلات", reply.Directives, reply.Plan.Placements);
        Assert.Equal("applied", changed.Outcome);
        Assert.Single(changed.Directives);
        Assert.All(changed.Plan!.GroupDays.Where(g => s.BtL4.Contains(g.GroupId)), g => Assert.Equal(TeachingDay.Tuesday, g.ExtraOff));
    }

    // 9 ─ an unclear request gets one short question in Egyptian Arabic, and the answer is understood
    [Fact]
    public async Task An_unclear_request_asks_one_short_question_and_the_answer_completes_it()
    {
        var s = await StartAsync();
        var first = await StartPlanAsync(s);
        var ask = await SayAsync(s, "وزع محاضرات الدكتور ده على يومين", first.Directives, first.Plan!.Placements);
        Assert.Equal("question", ask.Outcome);
        Assert.Contains("تقصد أنهي دكتور", ask.Reply);
        Assert.Null(ask.Plan);

        var done = await SayAsync(s, "دكتور أحمد", ask.Directives, first.Plan.Placements, pending: PendingOf(ask.Question!));
        Assert.Equal("applied", done.Outcome);
        Assert.Equal(DirectiveKinds.StaffMaxDays, Assert.Single(done.Directives).Kind);

        // or "this doctor" is the one selected on screen, so nothing needs to be asked
        var selected = await SayAsync(s, "خلي الدكتور ده أجازته الأربعاء", first.Directives, first.Plan.Placements, context: new ChatContextDto(null, s.Staff["reham"]));
        Assert.Equal("applied", selected.Outcome);
        Assert.Equal(s.Staff["reham"], selected.Directives.Single().StaffId);
    }

    [Fact]
    public async Task A_message_that_is_not_understood_is_answered_not_ignored()
    {
        var s = await StartAsync();
        var first = await StartPlanAsync(s);
        var reply = await SayAsync(s, "ايه الاخبار النهارده", first.Directives, first.Plan!.Placements);
        Assert.Equal("info", reply.Outcome);
        Assert.Contains("مفهمتش", reply.Reply);
        var help = await SayAsync(s, "اقول ايه؟", first.Directives, first.Plan.Placements);
        Assert.Contains("خلي دكتور أحمد", help.Reply);
    }

    // 10 ─ a request that cannot be done is refused with the reason, the draft stays, and an alternative is offered when there is one
    [Fact]
    public async Task A_request_that_cannot_be_done_is_refused_and_an_alternative_is_offered()
    {
        // Dr Saad (Level 4 BT) comes only on Tuesday (confirmed): "Level 4 off on Tuesday" would leave him no day
        var s = await StartAsync(people =>
        {
            people["saad"].AvailabilityStatus = AvailabilityStatus.Confirmed;
            people["saad"].AvailableDays = [new StaffAvailableDay { Day = TeachingDay.Tuesday }];
        });
        var first = await StartPlanAsync(s);
        Assert.Empty(first.Plan!.Unscheduled);
        var refused = await SayAsync(s, "سنة رابعة بي تي أجازتها التلات", first.Directives, first.Plan.Placements);
        Assert.Equal("rejected", refused.Outcome);
        Assert.Contains("مش هينفع", refused.Reply);
        Assert.Null(refused.Plan);                       // the draft is unchanged
        Assert.Empty(refused.Directives);                // and the request was not kept
        Assert.NotNull(refused.Question);
        Assert.Equal("alt", refused.Question!.Kind);
        Assert.Contains("ينفع", refused.Question.Text);

        var accepted = await SayAsync(s, "أيوه", refused.Directives, first.Plan.Placements, pending: PendingOf(refused.Question), choice: "yes");
        Assert.Equal("applied", accepted.Outcome);
        Assert.Empty(accepted.Plan!.Unscheduled);
        var extra = accepted.Plan.GroupDays.Where(g => s.BtL4.Contains(g.GroupId)).Select(g => g.ExtraOff).Distinct().Single();
        Assert.NotEqual(TeachingDay.Tuesday, extra);     // Dr Saad keeps his only day
        Assert.Equal(0, await OfficialSessionsAsync(s));
    }

    [Fact]
    public async Task A_teachers_impossible_day_off_is_refused_with_another_day_offered()
    {
        // Dr Ahmed comes only on Monday (confirmed), so he cannot be off on Monday; any other day is already free for him
        var s = await StartAsync(people =>
        {
            people["ahmed"].AvailabilityStatus = AvailabilityStatus.Confirmed;
            people["ahmed"].AvailableDays = [new StaffAvailableDay { Day = TeachingDay.Monday }];
        });
        var first = await StartPlanAsync(s);
        var refused = await SayAsync(s, "خلي دكتور أحمد أجازته يوم الاتنين", first.Directives, first.Plan!.Placements);
        Assert.Equal("rejected", refused.Outcome);
        Assert.Contains("مش هينفع", refused.Reply);
        Assert.Contains("ينفع", refused.Question!.Text);
        Assert.Null(refused.Plan);
        Assert.Empty(refused.Directives);
        Assert.Equal(0, await OfficialSessionsAsync(s));

        var accepted = await SayAsync(s, "لا", refused.Directives, first.Plan.Placements, pending: PendingOf(refused.Question), choice: "no");
        Assert.Equal("info", accepted.Outcome);
        Assert.Contains("سيبتها زي ما هي", accepted.Reply);
    }

    // 8 ─ English works the same way
    [Fact]
    public async Task English_requests_get_English_answers()
    {
        var s = await StartAsync();
        var first = await StartPlanAsync(s, "en");
        Assert.StartsWith("The first timetable is ready", first.Reply);
        var reply = await SayAsync(s, "Level 4 day off Tuesday", first.Directives, first.Plan!.Placements, language: "en");
        Assert.Equal("applied", reply.Outcome);
        Assert.StartsWith("Done", reply.Reply);
        Assert.DoesNotContain(TeachingDay.Tuesday, DaysOfUnits(reply.Plan!, u => u.Groups.Any(g => s.BtL4.Contains(g.GroupId) || s.BizL4.Contains(g.GroupId))));
        Assert.Contains(reply.Requests, x => x.Text.Contains("off on Tuesday"));
    }

    [Fact]
    public async Task Undo_and_start_over_work()
    {
        var s = await StartAsync();
        var first = await StartPlanAsync(s);
        var one = await SayAsync(s, "قلل الفترات الفاضية بين المحاضرات", first.Directives, first.Plan!.Placements);
        Assert.Equal("applied", one.Outcome);
        Assert.Equal(DirectiveKinds.MinimizeGaps, Assert.Single(one.Directives).Kind);
        var undo = await SayAsync(s, "الغي آخر طلب", one.Directives, one.Plan!.Placements);
        Assert.Equal("undo", undo.Outcome);
        Assert.Empty(undo.Directives);
        var over = await SayAsync(s, "ابدأ من الأول", one.Directives, one.Plan.Placements);
        Assert.Equal("generated", over.Outcome);
        Assert.Empty(over.Directives);
        Assert.Contains("بدأت من الأول", over.Reply);
    }

    // 12 ─ applying needs the explicit confirmation and the server's own validation, college day rules included
    [Fact]
    public async Task Applying_needs_confirmation_and_refuses_a_breach_of_the_day_rules()
    {
        var s = await StartAsync();
        var first = await StartPlanAsync(s);
        var placements = first.Plan!.Placements.ToList();
        Task<HttpResponseMessage> Apply(IReadOnlyList<PlacementDto> p, bool confirm) =>
            s.Http.PostAsJsonAsync($"/api/terms/{s.TermId}/planner/apply", new PlannerApplyRequest(new PlannerScopeDto(), null, p, confirm, first.Directives), ApiFactory.Json);

        Assert.Equal(HttpStatusCode.BadRequest, (await Apply(placements, false)).StatusCode);
        Assert.Equal(0, await OfficialSessionsAsync(s));

        // a lab of a Level 4 group moved onto that group's holiday is a breach: refused, nothing changed
        var lab = first.Plan.Units.First(u => u.Type == SessionType.Lab && u.Groups.Any(g => s.BtL4.Contains(g.GroupId)));
        var info = first.Plan.GroupDays.First(g => g.GroupId == lab.Groups[0].GroupId);
        var broken = placements.Select(p => p.Key == lab.Key ? p with { Day = info.ExtraOff!.Value } : p).ToList();
        var refused = await Apply(broken, true);
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal(0, await OfficialSessionsAsync(s));

        var ok = await Apply(placements, true);
        await Api.Assert200(ok);
        Assert.Equal(first.Plan.Units.Count, await OfficialSessionsAsync(s));
    }

    // 11 ─ the official timetable stays untouched through any number of chat requests
    [Fact]
    public async Task Chat_requests_never_change_the_official_timetable()
    {
        var s = await StartAsync();
        var plan = await StartPlanAsync(s);
        var directives = plan.Directives;
        var working = plan.Plan!.Placements;
        foreach (var message in new[] { "قلل الفترات الفاضية", "سنة رابعة أجازتها التلات", "خلي دكتور أحمد أجازته يوم الاتنين", "حاول تفضي يوم السبت للمعيدين" })
        {
            var r = await SayAsync(s, message, directives, working);
            if (r.Outcome == "applied") { directives = r.Directives; working = r.Plan!.Placements; }
            Assert.Equal(0, await OfficialSessionsAsync(s));
        }
    }
}
