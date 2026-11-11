using CourseScheduling.Domain.Planning.Chat;

namespace CourseScheduling.Domain.Tests;

/// <summary>The planner chat understands Egyptian Arabic (and English) with plain rules; these are the sentences from the brief.</summary>
public class ChatParserTests
{
    private static readonly ChatLexicon Lex = new(
        [
            new(1, "Dr Ahmed", StaffRole.Doctor), new(2, "Dr Reham", StaffRole.Doctor), new(3, "Dr Saad", StaffRole.Doctor), new(4, "Dr Sayed", StaffRole.Doctor), new(20, "Dr Maged", StaffRole.Doctor), new(14, "Ola", StaffRole.TeachingAssistant),
            new(10, "T.A Gamal", StaffRole.TeachingAssistant), new(11, "Omar Khorshed", StaffRole.TeachingAssistant),
            new(12, "Mariam Tamer", StaffRole.TeachingAssistant), new(13, "Mariam Abdelhamid", StaffRole.TeachingAssistant),
        ],
        [
            new(100, "A", "A · Business Technology · L1", 1, 1), new(101, "B", "B · Business Technology · L1", 1, 1),
            new(102, "A", "A · Business Technology · L4", 1, 4), new(103, "A", "A · Business · L1", 2, 1),
        ],
        [new(1, "Business Technology"), new(2, "Business")]);

    private static readonly ChatContext None = new(null, null);

    private static ChatDirective One(string message, ChatContext? ctx = null, ChatPending? pending = null, string? choice = null)
    {
        var parse = ChatParser.Parse(message, Lex, ctx ?? None, pending, choice);
        return Assert.Single(parse.Add);
    }

    private static ChatPending Pend(ChatQuestion q) => new(q.Kind, q.Data);

    [Theory]
    [InlineData("خلى دكتور ماجد يومه الوحيد الخميس", TeachingDay.Thursday)]
    [InlineData("دكتور ماجد ينزل الخميس بس", TeachingDay.Thursday)]
    [InlineData("Dr Maged only comes on Thursday", TeachingDay.Thursday)]
    [InlineData("make Dr Maged's only day Sunday", TeachingDay.Sunday)]
    [InlineData("دكتور ماجد لازم يبقى يوم الخميس بس مفيش اوبشن تانى ل دا", TeachingDay.Thursday)]
    [InlineData("دكتور ماجد لازم يكون الخميس فقط", TeachingDay.Thursday)]
    [InlineData("Dr Maged must be on Thursday only", TeachingDay.Thursday)]
    [InlineData("دكتور ماجد مش بينزل غير يوم الخميس", TeachingDay.Thursday)]
    [InlineData("Dr Maged does not come except on Thursday", TeachingDay.Thursday)]
    public void A_doctors_only_day(string message, TeachingDay day)
    {
        var d = One(message);
        Assert.Equal((DirectiveKinds.StaffOnlyDay, 20, day), (d.Kind, d.StaffId, d.Day));
        var cfg = ChatConfig.From([d]);
        Assert.Equal(5, cfg.StaffOffDays.Count(o => o.StaffId == 20));
        Assert.DoesNotContain(cfg.StaffOffDays, o => o.StaffId == 20 && o.Day == day);
    }

    [Fact]
    public void A_negated_coming_is_a_day_off_and_an_unclear_wish_is_asked_about()
    {
        var off = One("دكتور ماجد مش بينزل يوم الخميس");
        Assert.Equal((DirectiveKinds.StaffDayOff, 20, TeachingDay.Thursday), (off.Kind, off.StaffId, off.Day));

        var ask = ChatParser.Parse("دكتور ماجد الخميس", Lex, None);
        Assert.Equal("staffDayIntent", ask.Question!.Kind);
        Assert.Equal(DirectiveKinds.StaffOnlyDay, One("x", pending: Pend(ask.Question), choice: "only").Kind);
        Assert.Equal(DirectiveKinds.StaffDayOff, One("x", pending: Pend(ask.Question), choice: "off").Kind);
        Assert.Equal(DirectiveKinds.StaffOnlyDay, One("الخميس بس", pending: Pend(ask.Question)).Kind);
    }

    [Fact]
    public void A_doctors_day_off_in_Egyptian_Arabic()
    {
        var d = One("خلي دكتور أحمد أجازته يوم الاتنين.");
        Assert.Equal(DirectiveKinds.StaffDayOff, d.Kind);
        Assert.Equal(1, d.StaffId);
        Assert.Equal(TeachingDay.Monday, d.Day);
    }

    [Fact]
    public void A_levels_day_off_and_changing_it()
    {
        var d = One("عايز سنة رابعة تكون أجازتها يوم التلات.");
        Assert.Equal((DirectiveKinds.LevelDayOff, 4, TeachingDay.Tuesday), (d.Kind, d.Level, d.Day));
        var again = One("غير أجازة سنة رابعة ليوم التلات.");
        Assert.Equal((DirectiveKinds.LevelDayOff, 4, TeachingDay.Tuesday), (again.Kind, again.Level, again.Day));
        Assert.Equal(d.Subject, again.Subject);   // the later request replaces the earlier one
    }

    [Fact]
    public void The_word_for_three_is_not_Tuesday_unless_it_is_the_day()
    {
        Assert.Equal(TeachingDay.Tuesday, One("سنة رابعة اجازتها يوم تلات").Day);
        var count = One("وزع محاضرات دكتور أحمد على تلات ايام");
        Assert.Equal((DirectiveKinds.StaffMaxDays, 3), (count.Kind, count.Count));
    }

    [Fact]
    public void Teaching_assistants_working_together_needs_one_clarifying_question_then_works()
    {
        var parse = ChatParser.Parse("حاول تخلي المعيدين اللي شغالين مع بعض ينزلوا في نفس اليوم.", Lex, None);
        Assert.Empty(parse.Add);
        var q = Assert.IsType<ChatQuestion>(parse.Question);
        Assert.Equal("alignTas", q.Kind);
        Assert.Contains("نفس المادة", q.Ar);
        Assert.Equal(2, q.Options.Count);

        Assert.Equal(DirectiveKinds.AlignTas, One("أيوه", pending: Pend(q)).Kind);
        Assert.True(ChatParser.Parse("لا", Lex, None, Pend(q)).Declined);
        Assert.Equal(DirectiveKinds.AlignTas, One("نعم", pending: Pend(q), choice: "yes").Kind);
    }

    [Fact]
    public void Late_sessions_and_gaps()
    {
        Assert.Equal(DirectiveKinds.NoLate, One("متخليش أي جروب عنده محاضرات متأخرة كل يوم.").Kind);
        Assert.Equal(DirectiveKinds.MinimizeGaps, One("قلل الفترات الفاضية بين المحاضرات.").Kind);
    }

    [Fact]
    public void Thursday_off_for_as_many_groups_as_possible()
    {
        var d = One("خلي يوم الخميس أجازة لأكبر عدد ممكن من الجروبات.");
        Assert.Equal((DirectiveKinds.PreferWeekend, TeachingDay.Thursday), (d.Kind, d.Day));
    }

    [Fact]
    public void This_doctor_means_the_one_on_screen_or_asks_which()
    {
        var withContext = One("وزع محاضرات الدكتور ده على يومين بدل تلاتة.", new ChatContext(null, 2));
        Assert.Equal((DirectiveKinds.StaffMaxDays, 2, 2), (withContext.Kind, withContext.Count, withContext.StaffId));

        var parse = ChatParser.Parse("وزع محاضرات الدكتور ده على يومين بدل تلاتة.", Lex, None);
        var q = Assert.IsType<ChatQuestion>(parse.Question);
        Assert.Equal("whichStaff", q.Kind);
        Assert.Contains("أنهي دكتور", q.Ar);

        var answered = One("دكتور رهام", pending: Pend(q));   // an Arabic name for a person stored as "Dr Reham"
        Assert.Equal((DirectiveKinds.StaffMaxDays, 2, 2), (answered.Kind, answered.Count, answered.StaffId));

        var onScreen = One("خلي الدكتور ده أجازته الأربعاء.", new ChatContext(null, 3));
        Assert.Equal((DirectiveKinds.StaffDayOff, 3, TeachingDay.Wednesday), (onScreen.Kind, onScreen.StaffId, onScreen.Day));
    }

    [Fact]
    public void English_limits_on_a_doctors_days_work_too()
    {
        var d = One("spread this doctor's lectures over two days", new ChatContext(null, 2));
        Assert.Equal((DirectiveKinds.StaffMaxDays, 2, 2), (d.Kind, d.Count, d.StaffId));
        Assert.Equal(3, One("limit Dr Saad to three days").Count);
        var ask = ChatParser.Parse("spread this doctor's lectures over two days", Lex, None);
        Assert.Equal("whichStaff", ask.Question!.Kind);
        Assert.StartsWith("Which doctor", ask.Question.En);
    }

    [Fact]
    public void Labs_of_a_level_on_different_days()
    {
        var d = One("خلي معامل المستوى التاني في أيام مختلفة.");
        Assert.Equal((DirectiveKinds.SpreadSessions, 2, SessionType.Lab), (d.Kind, d.Level, d.Type));
    }

    [Fact]
    public void All_the_TAs_free_on_a_day()
    {
        var d = One("حاول تفضي يوم السبت للمعيدين.");
        Assert.Equal((DirectiveKinds.RoleDayOff, StaffRole.TeachingAssistant, TeachingDay.Saturday), (d.Kind, d.Role, d.Day));
    }

    [Fact]
    public void A_long_day_for_this_group()
    {
        var withContext = One("المجموعة دي عندها يوم طويل، وزع المحاضرات بشكل أحسن.", new ChatContext(102, null));
        Assert.Equal((DirectiveKinds.FocusGroup, 102), (withContext.Kind, withContext.GroupId));
        var q = Assert.IsType<ChatQuestion>(ChatParser.Parse("المجموعة دي عندها يوم طويل", Lex, None).Question);
        Assert.Equal("whichGroup", q.Kind);
    }

    [Fact]
    public void A_name_that_fits_two_people_asks_which_and_a_tap_answers()
    {
        var parse = ChatParser.Parse("خلي المعيدة مريم أجازتها الاحد", Lex, None);
        var q = Assert.IsType<ChatQuestion>(parse.Question);
        Assert.Equal("pickStaff", q.Kind);
        Assert.Equal(["12", "13"], q.Options.Select(o => o.Value).Order());
        var d = One("مريم تامر", pending: Pend(q), choice: "12");
        Assert.Equal((DirectiveKinds.StaffDayOff, 12, TeachingDay.Sunday), (d.Kind, d.StaffId, d.Day));
    }

    [Fact]
    public void Names_that_sound_alike_are_told_apart_by_their_letters()
    {
        Assert.Equal(3, One("خلي دكتور سعد أجازته يوم الاتنين").StaffId);    // Saad
        Assert.Equal(4, One("خلي دكتور سيد أجازته يوم الاتنين").StaffId);    // Sayed
        Assert.Equal(3, One("Dr Saad day off Monday").StaffId);
    }

    [Fact]
    public void A_long_new_request_is_not_taken_for_the_answer_to_an_old_question()
    {
        var old = new ChatPending("pickStaff", new Dictionary<string, string> { ["intent"] = "staffDayOff", ["day"] = "Monday", ["text"] = "x" });
        var parse = ChatParser.Parse("حاول تخلي المعيدين اللي شغالين مع بعض ينزلوا في نفس اليوم.", Lex, None, old);
        Assert.Empty(parse.Add);
        Assert.Equal("alignTas", parse.Question!.Kind);

        // and a common word is never taken for a short name ("اللي" is not "Ola")
        var gaps = ChatParser.Parse("قلل الفترات الفاضية اللي بين المحاضرات", Lex, None);
        Assert.Equal(DirectiveKinds.MinimizeGaps, Assert.Single(gaps.Add).Kind);
    }

    [Fact]
    public void A_missing_day_is_asked_for()
    {
        var q = Assert.IsType<ChatQuestion>(ChatParser.Parse("خلي دكتور أحمد أجازته فاضية", Lex, None).Question);
        Assert.Equal("whichDay", q.Kind);
        var d = One("الاتنين", pending: Pend(q));
        Assert.Equal((DirectiveKinds.StaffDayOff, 1, TeachingDay.Monday), (d.Kind, d.StaffId, d.Day));
    }

    [Fact]
    public void A_group_holiday_is_saturday_or_thursday_only_and_a_shared_name_asks_which()
    {
        var shared = ChatParser.Parse("المجموعة A إجازتها الخميس", Lex, None);
        var q = Assert.IsType<ChatQuestion>(shared.Question);
        Assert.Equal(3, q.Options.Count);   // "A" exists in three places

        var exact = One("مجموعة A سنة اولى بي تي إجازتها الخميس");
        Assert.Equal((DirectiveKinds.GroupWeekend, 100, TeachingDay.Thursday), (exact.Kind, exact.GroupId, exact.Day));

        var rule = ChatParser.Parse("مجموعة A سنة اولى بي تي إجازتها الاتنين", Lex, None);
        Assert.Empty(rule.Add);
        Assert.Contains("السبت أو الخميس", rule.Rule!.Value.Ar);
    }

    [Fact]
    public void Business_and_Business_Technology_are_told_apart()
    {
        var bt = One("سنة رابعة بي تي أجازتها الاتنين");
        var biz = One("سنة رابعة بيزنس أجازتها الاربعاء");
        Assert.Equal(1, bt.ProgramId);
        Assert.Equal(2, biz.ProgramId);
        Assert.NotEqual(bt.Subject, biz.Subject);
    }

    [Fact]
    public void Commands_and_unknown_messages_are_never_silently_ignored()
    {
        Assert.True(ChatParser.Parse("الغي آخر طلب", Lex, None).UndoLast);
        Assert.True(ChatParser.Parse("ابدأ من الأول", Lex, None).Reset);
        Assert.True(ChatParser.Parse("اقول ايه؟", Lex, None).Help);
        Assert.True(ChatParser.Parse("ايه الاخبار النهارده", Lex, None).Unknown);
    }

    [Fact]
    public void English_works_too()
    {
        Assert.Equal((DirectiveKinds.StaffDayOff, 1, TeachingDay.Monday), (One("make Dr Ahmed's day off Monday").Kind, One("make Dr Ahmed's day off Monday").StaffId, One("make Dr Ahmed's day off Monday").Day));
        var level = One("Level 4 day off Tuesday");
        Assert.Equal((DirectiveKinds.LevelDayOff, 4, TeachingDay.Tuesday), (level.Kind, level.Level, level.Day));
        Assert.Equal(DirectiveKinds.MinimizeGaps, One("reduce the gaps between lectures").Kind);
        Assert.Equal(DirectiveKinds.NoLate, One("no late lectures please").Kind);
        Assert.Equal(DirectiveKinds.RoleDayOff, One("free Saturday for the TAs").Kind);
    }

    [Theory]
    [InlineData("أحمد", "Ahmed")]
    [InlineData("محمد", "Mohamed")]
    [InlineData("رهام", "Reham")]
    [InlineData("جمال", "Gamal")]
    [InlineData("عمر", "Omar")]
    [InlineData("مريم", "Mariam")]
    [InlineData("سعد", "Saad")]
    [InlineData("شروق", "Shrouk")]
    [InlineData("يوسف", "Youssef")]
    [InlineData("وائل", "Wael")]
    [InlineData("رويدا", "Rowaida")]
    [InlineData("هند", "Hend")]
    [InlineData("نوران", "Nouran")]
    [InlineData("سارة", "Sara")]
    [InlineData("بولا", "Paula")]
    public void An_Arabic_name_matches_its_Latin_spelling(string arabic, string latin) =>
        Assert.True(ArabicText.SameName(ArabicText.Skeleton(arabic), ArabicText.Skeleton(latin)), $"{ArabicText.Skeleton(arabic)} vs {ArabicText.Skeleton(latin)}");

    [Fact]
    public void Different_names_do_not_match()
    {
        Assert.False(ArabicText.SameName(ArabicText.Skeleton("أحمد"), ArabicText.Skeleton("Reham")));
        Assert.False(ArabicText.SameName(ArabicText.Skeleton("مريم"), ArabicText.Skeleton("Omar")));
    }

    [Fact]
    public void Spelling_variants_and_digits_are_normalised()
    {
        Assert.Equal(ArabicText.Normalize("الأربعاء"), ArabicText.Normalize("الاربعاء"));
        Assert.Equal("سنه 4", ArabicText.Normalize("سنة ٤"));
        Assert.Equal("اجازه", ArabicText.Normalize("أجَازة"));
    }
}
