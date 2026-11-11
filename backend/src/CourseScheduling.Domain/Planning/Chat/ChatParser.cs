namespace CourseScheduling.Domain.Planning.Chat;

/// <summary>
/// Understands the administrator's message (Egyptian Arabic or English) with plain rules, no outside service: it finds the subject (a
/// teacher, a group, a level, a program), the day and the wish, and turns them into a directive. If a message could mean more than one
/// thing, or names a subject that is not there, it asks ONE short question instead of guessing. Nothing is silently ignored: an unknown
/// message gets an answer saying so, with examples.
/// </summary>
public static class ChatParser
{
    private static readonly string[] Off = ["اجازه", "اجازته", "اجازتها", "اجازتهم", "اجازات", "فاضي", "فاضيه", "فاضيين", "يفضي", "تفضي", "تفضيه", "فضي", "فضيله", "ينزلش", "منزلش", "متنزلش", "ينزل", "مجاش", "يجيش", "off", "free", "holiday"];
    private static readonly string[] Yes = ["ايوه", "ايوا", "اه", "آه", "اها", "ايو", "نعم", "تمام", "ماشي", "اوكي", "اوك", "اكيد", "yes", "ok", "okay", "sure", "yep", "y"];
    private static readonly string[] No = ["لا", "لأ", "لاء", "no", "nope", "n", "الغي", "ماتعملش"];

    // ── small readers over the normalized tokens ────────────────────────────

    private static string[] Prepare(string message) =>
        ArabicText.Tokens(ArabicText.Normalize(message.Replace("'s", " ").Replace("’s", " ")))
            .Select(t => t is "ليوم" or "بيوم" or "ويوم" ? "يوم" : t.StartsWith("لل", StringComparison.Ordinal) && t.Length > 4 ? "ال" + t[2..] : t).ToArray();

    private static string Strip(string t) => t.StartsWith("ال", StringComparison.Ordinal) && t.Length > 3 ? t[2..] : t;

    private static bool Has(string[] tokens, params string[] words) => tokens.Any(t => words.Contains(t) || words.Contains(Strip(t)));

    private static bool HasPhrase(string joined, params string[] phrases) => phrases.Any(joined.Contains);

    /// <summary>The weekday named in the message. Bare "تلات", "اتنين" and "اربع" count only after "يوم" or with "ال", because they are also numbers.</summary>
    public static TeachingDay? DayOf(string[] tokens, int? from = null)
    {
        for (var i = from ?? 0; i < tokens.Length; i++)
        {
            var t = tokens[i];
            var definite = t.StartsWith("ال", StringComparison.Ordinal);
            var afterDay = i > 0 && tokens[i - 1] == "يوم";
            var s = Strip(t);
            switch (s)
            {
                case "سبت" or "saturday" or "sat": return TeachingDay.Saturday;
                case "خميس" or "thursday" or "thu" or "thurs": return TeachingDay.Thursday;
                case "ثلاثاء" or "ثلاثا" or "تلاتاء" or "تلاتا" or "tuesday" or "tue" or "tues": return TeachingDay.Tuesday;
                case "اربعاء" or "اربعا" or "wednesday" or "wed": return TeachingDay.Wednesday;
                case "احد" or "sunday" or "sun" when definite || afterDay || !ArabicText.IsArabic(s): return TeachingDay.Sunday;
                case "اثنين" or "اتنين" or "تنين" or "monday" or "mon": if (definite || afterDay || !ArabicText.IsArabic(s)) return TeachingDay.Monday; break;
                case "تلات" when definite || afterDay: return TeachingDay.Tuesday;
                case "اربع" when definite || afterDay: return TeachingDay.Wednesday;
            }
        }

        return null;
    }

    private static int? LevelOf(string[] tokens)
    {
        for (var i = 0; i < tokens.Length; i++)
        {
            var s = Strip(tokens[i]);
            var marker = s is "سنه" or "مستوي" or "ليفل" or "level" or "فرقه" or "year" or "دفعه" or "الفرقه" or "سنين";
            if (!marker) continue;
            for (var j = i + 1; j <= Math.Min(i + 2, tokens.Length - 1); j++)
            {
                if (Ordinal(Strip(tokens[j])) is { } n) return n;
            }

            if (i > 0 && Ordinal(Strip(tokens[i - 1])) is { } before && s is "سنه" or "مستوي" or "فرقه") return before;
        }

        return null;
    }

    private static int? Ordinal(string s) => s switch
    {
        "1" or "اولي" or "اول" or "اولى" or "first" or "one" => 1,
        "2" or "تانيه" or "تاني" or "ثانيه" or "ثاني" or "second" or "two" => 2,
        "3" or "تالته" or "تالت" or "ثالثه" or "ثالث" or "third" or "three" => 3,
        "4" or "رابعه" or "رابع" or "fourth" or "four" => 4,
        _ => null,
    };

    private static SessionType? TypeOf(string[] tokens)
    {
        foreach (var t in tokens)
        {
            switch (Strip(t))
            {
                case "معمل" or "معامل" or "لاب" or "لابات" or "lab" or "labs" or "laboratory": return SessionType.Lab;
                case "سكشن" or "سكاشن" or "تمارين" or "section" or "sections" or "tutorial" or "tutorials": return SessionType.Tutorial;
                case "محاضره" or "محاضرات" or "lecture" or "lectures": return SessionType.Lecture;
            }
        }

        return null;
    }

    private static int? CountOf(string[] tokens)
    {
        for (var i = 0; i < tokens.Length; i++)
        {
            var s = Strip(tokens[i]);
            if (s is "يومين" or "two" && (s == "يومين" || i + 1 < tokens.Length && tokens[i + 1].StartsWith("day", StringComparison.Ordinal))) return 2;
            if (s == "2" && i + 1 < tokens.Length && (tokens[i + 1].StartsWith("ايام") || tokens[i + 1].StartsWith("day"))) return 2;
            var next = i + 1 < tokens.Length ? tokens[i + 1] : "";
            if (next.StartsWith("ايام", StringComparison.Ordinal) || next.StartsWith("day", StringComparison.Ordinal))
            {
                if (s is "تلات" or "ثلاث" or "ثلاثه" or "تلاته" or "3" or "three") return 3;
                if (s is "اربع" or "اربعه" or "4" or "four") return 4;
                if (s is "خمس" or "خمسه" or "5" or "five") return 5;
            }

            if (s == "يوم" && i + 1 < tokens.Length && tokens[i + 1] is "واحد" or "one") return 1;
        }

        return null;
    }

    // ── resolving names ─────────────────────────────────────────────────────

    private static readonly string[] RoleWords = ["دكتور", "دكتوره", "دكاتره", "دكتورة", "د", "doctor", "dr", "معيد", "معيده", "معيدين", "ta", "tas", "prof", "استاذ", "مس", "مستر"];
    private static readonly string[] StopWords = ["اللي", "الذي", "كل", "بين", "اي", "ايه", "حاول", "تخلي", "ينزلوا", "شغالين", "شغال", "بشكل", "احسن", "وزع", "قلل", "المحاضرات", "محاضرات", "المعيدين", "الدكاتره", "اجازته", "اجازتها", "اجازه", "يوم", "خلي", "خلى", "حاول", "عايز", "عاوز", "في", "علي", "على", "ده", "دي", "الي", "اللي", "هيكون", "يكون", "تكون", "بدل", "هو", "هي", "مع", "off", "on", "to", "day", "make", "has", "his", "her", "a", "the"];

    private static List<string> NameParts(string name) =>
        ArabicText.Normalize(name.Replace('.', ' ')).Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(p => p is not ("dr" or "ta" or "t" or "a" or "prof")).ToList();

    /// <summary>The people the words after "دكتور"/"معيد" (or a bare name) may mean, best matches only.</summary>
    private static List<ChatStaff> FindStaff(string[] tokens, ChatLexicon lex, StaffRole? roleHint)
    {
        var candidates = new List<string>();
        for (var i = 0; i < tokens.Length; i++)
        {
            if (!RoleWords.Contains(Strip(tokens[i]))) continue;
            for (var j = i + 1; j < tokens.Length && j <= i + 2; j++)
            {
                if (StopWords.Contains(tokens[j]) || StopWords.Contains(Strip(tokens[j]))) break;
                candidates.Add(tokens[j]);
            }
        }

        if (candidates.Count == 0)
        {
            // a bare name anywhere in the message
            candidates.AddRange(tokens.Where(t => t.Length >= 3 && !StopWords.Contains(Strip(t)) && !RoleWords.Contains(Strip(t)) && DayOf([t]) is null));
        }

        var best = new List<(ChatStaff Staff, int Score)>();
        foreach (var s in lex.Staff)
        {
            if (roleHint is { } r && s.Role != r) continue;
            var parts = NameParts(s.Name).Select(x => ArabicText.Skeleton(x)).Where(x => x.Length > 0).ToList();
            var rich = NameParts(s.Name).Select(x => ArabicText.RichKey(x)).ToList();
            var score = 0;
            foreach (var c in candidates)
            {
                var sk = ArabicText.Skeleton(c);
                if (sk.Length < 2) continue;
                if (parts.Any(p => ArabicText.SameName(sk, p))) score += rich.Contains(ArabicText.RichKey(c)) ? 2 : 1;
            }

            if (score > 0) best.Add((s, score));
        }

        if (best.Count == 0) return [];
        var top = best.Max(b => b.Score);
        return best.Where(b => b.Score == top).Select(b => b.Staff).ToList();
    }

    private static StaffRole? RoleHintOf(string[] tokens)
    {
        if (tokens.Any(t => Strip(t) is "دكتور" or "دكاتره" or "دكتوره" or "doctor" or "dr" or "doctors" or "prof")) return StaffRole.Doctor;
        if (tokens.Any(t => Strip(t) is "معيد" or "معيدين" or "معيده" or "ta" or "tas")) return StaffRole.TeachingAssistant;
        return null;
    }

    private static string? ArabicLetterName(string t) => t switch { "ا" => "A", "ب" => "B", "ج" => "C", "د" => "D", "ه" => "E", "هـ" => "E", "و" => "F", _ => null };

    private static List<ChatGroup> FindGroups(string[] tokens, ChatLexicon lex, int? level, int? programId)
    {
        string? name = null;
        for (var i = 0; i < tokens.Length - 1; i++)
        {
            if (Strip(tokens[i]) is "مجموعه" or "جروب" or "جروبات" or "group" or "groups" or "مجموعات")
            {
                var raw = tokens[i + 1];
                name = ArabicLetterName(raw) ?? (raw.Length <= 3 ? raw.ToUpperInvariant() : null);
                if (name is not null) break;
            }
        }

        if (name is null) return [];
        var found = lex.Groups.Where(g => string.Equals(g.Name, name, StringComparison.OrdinalIgnoreCase)).ToList();
        if (level is { } l && found.Any(g => g.Level == l)) found = found.Where(g => g.Level == l).ToList();
        if (programId is { } p && found.Any(g => g.ProgramId == p)) found = found.Where(g => g.ProgramId == p).ToList();
        return found;
    }

    private static ChatProgram? ProgramOf(string[] tokens, ChatLexicon lex)
    {
        var joined = string.Join(' ', tokens);
        bool bt = HasPhrase(joined, "بي تي", "bt", "business technology", "تكنولوجيا الاعمال", "بيزنس تكنولوجي", "بزنس تكنولوجي");
        bool biz = !bt && (Has(tokens, "بزنس", "بيزنس", "business", "ادارة") || joined.Contains("إدارة"));
        foreach (var p in lex.Programs)
        {
            var n = ArabicText.Normalize(p.Name);
            var isBt = n.Contains("technology") || n.Contains("تكنولوج");
            if (bt && isBt) return p;
            if (biz && !isBt && n.Contains("business")) return p;
        }

        return null;
    }

    // ── building a directive ────────────────────────────────────────────────

    private static string NewId() => Guid.NewGuid().ToString("N")[..8];

    private static ChatDirective Make(string kind, string text, Func<ChatDirective, ChatDirective>? with = null)
    {
        var d = new ChatDirective { Id = NewId(), Kind = kind, Text = text.Trim() };
        return with is null ? d : with(d);
    }

    private static ChatQuestion PickStaff(List<ChatStaff> options, string intent, IReadOnlyDictionary<string, string> data, string arPrefix, string enPrefix)
    {
        var shown = options.Take(4).ToList();
        var names = string.Join(" ولا ", shown.Select(s => s.Name));
        var enNames = string.Join(" or ", shown.Select(s => s.Name));
        var d = new Dictionary<string, string>(data) { ["intent"] = intent };
        return new ChatQuestion("pickStaff", $"{arPrefix} {names}؟", $"{enPrefix} {enNames}?",
            shown.Select(s => new ChatOption(s.Id.ToString(), s.Name, s.Name)).ToList(), d);
    }

    private static ChatQuestion WhichStaff(string intent, IReadOnlyDictionary<string, string> data, StaffRole? role)
    {
        var d = new Dictionary<string, string>(data) { ["intent"] = intent };
        return new ChatQuestion("whichStaff",
            role == StaffRole.TeachingAssistant ? "تقصد أنهي معيد؟ اكتب اسمه." : "تقصد أنهي دكتور؟ اكتب اسمه.",
            role == StaffRole.TeachingAssistant ? "Which teaching assistant? Type the name." : "Which doctor? Type the name.", [], d);
    }

    private static ChatQuestion WhichGroup(string intent, IReadOnlyDictionary<string, string> data, List<ChatGroup>? options)
    {
        var d = new Dictionary<string, string>(data) { ["intent"] = intent };
        var shown = (options ?? []).Take(5).ToList();
        return new ChatQuestion("whichGroup", "تقصد أنهي مجموعة؟" + (shown.Count > 0 ? "" : " اكتب اسمها، زي: مجموعة A."), "Which group?" + (shown.Count > 0 ? "" : " Type its name, like: group A."),
            shown.Select(g => new ChatOption(g.Id.ToString(), g.DisplayName, g.DisplayName)).ToList(), d);
    }

    // ── the entry point ─────────────────────────────────────────────────────

    public static ChatParse Parse(string message, ChatLexicon lex, ChatContext ctx, ChatPending? pending = null, string? choice = null)
    {
        var tokens = Prepare(message);
        var joined = string.Join(' ', tokens);
        if (tokens.Length == 0) return new ChatParse { Unknown = true };

        if (pending is not null)
        {
            var answered = Answer(pending, tokens, joined, message, lex, ctx, choice);
            if (answered is not null) return answered;
        }

        // commands
        if (HasPhrase(joined, "ابدا من الاول", "ابدأ من الأول", "من الاول", "امسح كل", "start over", "reset", "clear all")) return new ChatParse { Reset = true };
        if (HasPhrase(joined, "الغي اخر", "شيل اخر", "تراجع", "رجع", "undo", "cancel last", "remove last", "الغاء اخر")) return new ChatParse { UndoLast = true };
        if (HasPhrase(joined, "اقول ايه", "اقدر اقول", "ينفع اطلب", "ايه اللي ينفع", "مساعده", "help", "what can i", "ساعدني", "اعمل ايه")) return new ChatParse { Help = true };

        var level = LevelOf(tokens);
        var program = ProgramOf(tokens, lex);
        var day = DayOf(tokens);
        var type = TypeOf(tokens);
        var roleHint = RoleHintOf(tokens);
        var wantsOff = tokens.Any(t => Off.Contains(t) || Off.Contains(Strip(t)));
        var demonstrative = tokens.Any(t => t is "ده" or "دي" or "دا" or "هذا" or "هذه" or "this");
        var plural = Has(tokens, "المعيدين", "معيدين", "الدكاترة", "دكاتره", "tas", "doctors");

        // TAs who work together on the same day: too vague to act on, so ask what "together" means
        if (Has(tokens, "معيدين", "tas", "assistants") && HasPhrase(joined, "مع بعض", "نفس اليوم", "سوا", "together", "same day"))
        {
            return new ChatParse
            {
                Question = new ChatQuestion("alignTas", "تقصد المعيدين اللي بيدرّسوا نفس المادة ينزلوا في نفس الأيام؟", "Do you mean the teaching assistants of the same course should come on the same days?",
                    [new ChatOption("yes", "أيوه", "Yes"), new ChatOption("no", "لا", "No")], new Dictionary<string, string> { ["text"] = message }),
            };
        }

        // "Dr Maged's only day is Thursday" / "Dr Maged must be on Thursday only": the person comes on that day and no other
        if (day is not null && !tokens.Any(t => t != "ينزل" && (Off.Contains(t) || Off.Contains(Strip(t))))
            && (Has(tokens, "بس", "فقط", "الوحيد", "وحيد", "لازم", "لازما", "غير", "الا", "must", "only", "just", "solely", "except", "unless") || HasPhrase(joined, "other than") || HasPhrase(joined, "يومه الوحيد", "يومها الوحيد", "available only"))
            && !HasPhrase(joined, "مش لازم", "مش عايز", "ملوش", "not only")
            && level is null && (roleHint is not null || demonstrative || FindStaff(tokens, lex, null).Count > 0))
        {
            return ForStaff(tokens, lex, ctx, roleHint, demonstrative, DirectiveKinds.StaffOnlyDay, "staffOnlyDay", message, d => d with { Day = day },
                new Dictionary<string, string> { ["day"] = day.ToString()!, ["text"] = message });
        }

        // "Dr Maged does not come on Thursday": a day off
        if (day is not null && Has(tokens, "مش", "ما", "not", "doesnt", "dont", "never") && Has(tokens, "بينزل", "بيجي", "بيحضر", "ينزل", "يجي", "يحضر", "بيدرس", "يدرس", "come", "comes", "teach", "teaches")
            && level is null && (roleHint is not null || demonstrative || FindStaff(tokens, lex, null).Count > 0))
        {
            return ForStaff(tokens, lex, ctx, roleHint, demonstrative, DirectiveKinds.StaffDayOff, "staffDayOff", message, d => d with { Day = day },
                new Dictionary<string, string> { ["day"] = day.ToString()!, ["text"] = message });
        }

        // a doctor's lectures on fewer days
        if (CountOf(tokens) is { } days && (HasPhrase(joined, "وزع", "خلي", "حاول", "spread", "limit", "make") || wantsOff == false) && (roleHint is not null || demonstrative || FindStaff(tokens, lex, null).Count > 0)
            && Has(tokens, "علي", "على", "on", "in", "over", "across", "into", "within", "to") && type != SessionType.Lab && level is null)
        {
            return ForStaff(tokens, lex, ctx, roleHint, demonstrative, DirectiveKinds.StaffMaxDays, "staffMaxDays", message, d => d with { Count = days },
                new Dictionary<string, string> { ["count"] = days.ToString(), ["text"] = message });
        }

        // the labs (or sections, or lectures) of a level on different days
        if (type is not null && level is not null && HasPhrase(joined, "ايام مختلفه", "يوم مختلف", "ايام متفرقه", "ايام تانيه", "different days", "separate days", "مختلفه"))
        {
            return new ChatParse { Add = [Make(DirectiveKinds.SpreadSessions, message, d => d with { Level = level, Type = type, ProgramId = program?.Id, ProgramName = program?.Name })] };
        }

        // no late sessions
        if (HasPhrase(joined, "متاخره", "متاخر", "اخر النهار", "اخر اليوم", "late sessions", "late lectures", "too late", "late in the day") && !wantsOff)
        {
            return new ChatParse { Add = [Make(DirectiveKinds.NoLate, message)] };
        }

        // fewer empty periods
        if (HasPhrase(joined, "الفترات الفاضيه", "فترات فاضيه", "الفراغات", "فراغات", "الفجوات", "فجوات", "ثغرات", "gaps", "empty periods", "free periods", "الفراغ") && !HasPhrase(joined, "يوم الاجازه"))
        {
            return new ChatParse { Add = [Make(DirectiveKinds.MinimizeGaps, message)] };
        }

        // "this group has a long day": improve that group's distribution
        if (HasPhrase(joined, "يوم طويل", "ايام طويله", "long day", "long days", "طويل") && (demonstrative || FindGroups(tokens, lex, level, program?.Id).Count > 0))
        {
            var groups = FindGroups(tokens, lex, level, program?.Id);
            if (groups.Count == 0 && ctx.SelectedGroupId is { } sel && lex.Groups.FirstOrDefault(g => g.Id == sel) is { } selected) groups = [selected];
            if (groups.Count == 1) return new ChatParse { Add = [Make(DirectiveKinds.FocusGroup, message, d => d with { GroupId = groups[0].Id, GroupName = groups[0].DisplayName })] };
            return new ChatParse { Question = WhichGroup("focusGroup", new Dictionary<string, string> { ["text"] = message }, groups.Count > 1 ? groups : null) };
        }

        // Thursday or Saturday off for as many groups as possible
        if ((day is TeachingDay.Thursday or TeachingDay.Saturday) && wantsOff && HasPhrase(joined, "اكبر عدد", "معظم", "اغلب", "كل الجروبات", "كل المجموعات", "most groups", "as many", "all groups", "every group"))
        {
            return new ChatParse { Add = [Make(DirectiveKinds.PreferWeekend, message, d => d with { Day = day })] };
        }

        // a group's weekly holiday
        var groupHits = FindGroups(tokens, lex, level, program?.Id);
        if (groupHits.Count > 0 && wantsOff)
        {
            if (day is not (TeachingDay.Saturday or TeachingDay.Thursday))
            {
                if (day is null) return new ChatParse { Question = new ChatQuestion("whichDay", "إجازة المجموعة الأسبوعية السبت ولا الخميس؟", "Is the group's weekly holiday Saturday or Thursday?",
                    [new ChatOption("Saturday", "السبت", "Saturday"), new ChatOption("Thursday", "الخميس", "Thursday")], new Dictionary<string, string> { ["intent"] = "groupWeekend", ["groupId"] = groupHits[0].Id.ToString(), ["text"] = message }) };
                return new ChatParse { Rule = ("إجازة المجموعة الأسبوعية بتبقى السبت أو الخميس بس، وكل مجموعة بتدرس خمس أيام. اليوم الإضافي ده بتاع سنة رابعة. تحب أخلي إجازتها السبت ولا الخميس؟",
                    "A group's weekly holiday is Saturday or Thursday, and every group studies five days. The extra day off belongs to Level 4. Should its holiday be Saturday or Thursday?") };
            }

            if (groupHits.Count > 1)
            {
                return new ChatParse { Question = new ChatQuestion("pickGroup", "تقصد أنهي مجموعة؟", "Which group do you mean?",
                    groupHits.Take(5).Select(g => new ChatOption(g.Id.ToString(), g.DisplayName, g.DisplayName)).ToList(),
                    new Dictionary<string, string> { ["intent"] = "groupWeekend", ["day"] = day.ToString()!, ["text"] = message }) };
            }

            return new ChatParse { Add = [Make(DirectiveKinds.GroupWeekend, message, d => d with { GroupId = groupHits[0].Id, GroupName = groupHits[0].DisplayName, Day = day })] };
        }

        // a level's day off
        if (level is not null && wantsOff)
        {
            if (day is null)
            {
                return new ChatParse { Question = new ChatQuestion("whichDay", $"سنة {LevelName(level.Value)} أجازتها أنهي يوم؟", $"Which day should Level {level} be off?",
                    [], new Dictionary<string, string> { ["intent"] = "levelDayOff", ["level"] = level.Value.ToString(), ["text"] = message }) };
            }

            return new ChatParse { Add = [Make(DirectiveKinds.LevelDayOff, message, d => d with { Level = level, Day = day, ProgramId = program?.Id, ProgramName = program?.Name })] };
        }

        // all the TAs (or doctors) free on a day, as far as possible
        if (plural && wantsOff && day is not null)
        {
            return new ChatParse { Add = [Make(DirectiveKinds.RoleDayOff, message, d => d with { Role = roleHint ?? StaffRole.TeachingAssistant, Day = day })] };
        }

        // one person's day off
        if (wantsOff && (roleHint is not null || FindStaff(tokens, lex, null).Count > 0 || demonstrative))
        {
            if (day is null)
            {
                var found = FindStaff(tokens, lex, roleHint);
                if (found.Count == 1) return new ChatParse { Question = new ChatQuestion("whichDay", $"{found[0].Name} أجازته أنهي يوم؟", $"Which day should {found[0].Name} be off?", [],
                    new Dictionary<string, string> { ["intent"] = "staffDayOff", ["staffId"] = found[0].Id.ToString(), ["text"] = message }) };
            }
            else
            {
                return ForStaff(tokens, lex, ctx, roleHint, demonstrative, DirectiveKinds.StaffDayOff, "staffDayOff", message, d => d with { Day = day },
                    new Dictionary<string, string> { ["day"] = day.ToString()!, ["text"] = message });
            }
        }

        // a person and a day, but no wish we recognise: ask what is meant instead of giving up
        if (day is not null && level is null && FindStaff(tokens, lex, roleHint) is { Count: 1 } named)
        {
            var who = named[0];
            return new ChatParse
            {
                Question = new ChatQuestion("staffDayIntent", $"تقصد {who.Name} ينزل {ArDay(day.Value)} بس، ولا أجازته {ArDay(day.Value)}؟", $"Do you mean {who.Name} comes only on {day}, or is off on {day}?",
                    [new ChatOption("only", $"{ArDay(day.Value)} بس", $"Only {day}"), new ChatOption("off", $"أجازته {ArDay(day.Value)}", $"Off on {day}")],
                    new Dictionary<string, string> { ["staffId"] = who.Id.ToString(), ["day"] = day.ToString()!, ["text"] = message }),
            };
        }

        return new ChatParse { Unknown = true };
    }

    private static string ArDay(TeachingDay d) => d switch { TeachingDay.Saturday => "السبت", TeachingDay.Sunday => "الأحد", TeachingDay.Monday => "الاتنين", TeachingDay.Tuesday => "التلات", TeachingDay.Wednesday => "الأربع", _ => "الخميس" };

    private static string LevelName(int level) => level switch { 1 => "أولى", 2 => "تانية", 3 => "تالتة", _ => "رابعة" };

    /// <summary>A directive about one person: found by name, or "this doctor" from the screen, or asked about when it is unclear.</summary>
    private static ChatParse ForStaff(string[] tokens, ChatLexicon lex, ChatContext ctx, StaffRole? roleHint, bool demonstrative, string kind, string intent, string message,
        Func<ChatDirective, ChatDirective> fill, IReadOnlyDictionary<string, string> data)
    {
        var found = FindStaff(tokens, lex, roleHint);
        if (found.Count == 0 && demonstrative && ctx.SelectedStaffId is { } sel && lex.Staff.FirstOrDefault(s => s.Id == sel) is { } selected) found = [selected];
        if (found.Count == 1)
        {
            var s = found[0];
            return new ChatParse { Add = [Make(kind, message, d => fill(d) with { StaffId = s.Id, StaffName = s.Name, Role = s.Role })] };
        }

        if (found.Count > 1) return new ChatParse { Question = PickStaff(found, intent, data, "تقصد مين:", "Which one do you mean:") };
        return new ChatParse { Question = WhichStaff(intent, data, roleHint) };
    }

    /// <summary>The answer to the question the last reply asked. Null when the message is not an answer (it is then read as a new request).</summary>
    private static ChatParse? Answer(ChatPending pending, string[] tokens, string joined, string message, ChatLexicon lex, ChatContext ctx, string? choice)
    {
        var data = pending.Data;
        string Get(string key) => data.TryGetValue(key, out var v) ? v : "";
        var short_ = tokens.Length <= 4;

        // a long message is a new request, not the answer to the last question
        if (choice is null && !short_ && pending.Kind is "pickStaff" or "whichStaff" or "whichGroup" or "pickGroup" or "whichDay") return null;

        switch (pending.Kind)
        {
            case "alignTas":
                if (choice == "yes" || short_ && tokens.Any(t => Yes.Contains(t))) return new ChatParse { Add = [Make(DirectiveKinds.AlignTas, Get("text"))] };
                if (choice == "no" || short_ && tokens.Any(t => No.Contains(t))) return new ChatParse { Declined = true };
                return null;

            case "pickStaff" or "whichStaff":
            {
                ChatStaff? staff = null;
                if (choice is not null && lex.Staff.FirstOrDefault(s => s.Id.ToString() == choice) is { } byChoice) staff = byChoice;
                else if (FindStaff(tokens, lex, null) is { Count: 1 } one) staff = one[0];
                else if (FindStaff(tokens, lex, null) is { Count: > 1 } many) return new ChatParse { Question = PickStaff(many, Get("intent"), data, "تقصد مين:", "Which one do you mean:") };
                if (staff is null) return pending.Kind == "whichStaff" && short_ ? new ChatParse { Question = new ChatQuestion("whichStaff", "مش لاقي الاسم ده. اكتب اسم الدكتور أو المعيد تاني.", "I could not find that name. Type the name again.", [], data) } : null;
                return FromStaffIntent(Get("intent"), staff, data);
            }

            case "whichGroup" or "pickGroup":
            {
                ChatGroup? group = null;
                if (choice is not null && lex.Groups.FirstOrDefault(g => g.Id.ToString() == choice) is { } byChoice) group = byChoice;
                else
                {
                    var hits = FindGroups(["مجموعه", .. tokens], lex, LevelOf(tokens), null);
                    if (hits.Count == 1) group = hits[0];
                    else if (hits.Count > 1) return new ChatParse { Question = WhichGroup(Get("intent"), data, hits) };
                }

                if (group is null) return null;
                return Get("intent") switch
                {
                    "focusGroup" => new ChatParse { Add = [Make(DirectiveKinds.FocusGroup, Get("text"), d => d with { GroupId = group.Id, GroupName = group.DisplayName })] },
                    "groupWeekend" when Enum.TryParse<TeachingDay>(Get("day"), out var weekend) =>
                        new ChatParse { Add = [Make(DirectiveKinds.GroupWeekend, Get("text"), d => d with { GroupId = group.Id, GroupName = group.DisplayName, Day = weekend })] },
                    _ => null,
                };
            }

            case "staffDayIntent":
            {
                if (lex.Staff.FirstOrDefault(x => x.Id.ToString() == Get("staffId")) is not { } who || !Enum.TryParse<TeachingDay>(Get("day"), out var dayChosen)) return null;
                var only = choice == "only" || choice is null && short_ && Has(tokens, "بس", "فقط", "الوحيد", "only", "just");
                var off = choice == "off" || choice is null && short_ && Has(tokens, "اجازه", "اجازته", "off", "free", "فاضي");
                if (only == off) return null;
                return new ChatParse { Add = [Make(only ? DirectiveKinds.StaffOnlyDay : DirectiveKinds.StaffDayOff, Get("text"), d => d with { StaffId = who.Id, StaffName = who.Name, Role = who.Role, Day = dayChosen })] };
            }

            case "whichDay":
            {
                var picked = choice is not null && Enum.TryParse<TeachingDay>(choice, out var c) ? c : DayOf(tokens);
                if (picked is null) return null;
                return Get("intent") switch
                {
                    "levelDayOff" => new ChatParse { Add = [Make(DirectiveKinds.LevelDayOff, Get("text"), d => d with { Level = int.Parse(Get("level")), Day = picked })] },
                    "staffDayOff" when lex.Staff.FirstOrDefault(s => s.Id.ToString() == Get("staffId")) is { } s =>
                        new ChatParse { Add = [Make(DirectiveKinds.StaffDayOff, Get("text"), d => d with { StaffId = s.Id, StaffName = s.Name, Role = s.Role, Day = picked })] },
                    "groupWeekend" when picked is TeachingDay.Saturday or TeachingDay.Thursday && lex.Groups.FirstOrDefault(g => g.Id.ToString() == Get("groupId")) is { } g =>
                        new ChatParse { Add = [Make(DirectiveKinds.GroupWeekend, Get("text"), d => d with { GroupId = g.Id, GroupName = g.DisplayName, Day = picked })] },
                    _ => null,
                };
            }
        }

        return null;
    }

    private static ChatParse FromStaffIntent(string intent, ChatStaff staff, IReadOnlyDictionary<string, string> data)
    {
        string text = data.TryGetValue("text", out var t) ? t : "";
        switch (intent)
        {
            case "staffMaxDays" when data.TryGetValue("count", out var c) && int.TryParse(c, out var count):
                return new ChatParse { Add = [Make(DirectiveKinds.StaffMaxDays, text, d => d with { StaffId = staff.Id, StaffName = staff.Name, Role = staff.Role, Count = count })] };
            case "staffOnlyDay" when data.TryGetValue("day", out var onlyText) && Enum.TryParse<TeachingDay>(onlyText, out var onlyDay):
                return new ChatParse { Add = [Make(DirectiveKinds.StaffOnlyDay, text, d => d with { StaffId = staff.Id, StaffName = staff.Name, Role = staff.Role, Day = onlyDay })] };
            case "staffDayOff" when data.TryGetValue("day", out var dayText) && Enum.TryParse<TeachingDay>(dayText, out var day):
                return new ChatParse { Add = [Make(DirectiveKinds.StaffDayOff, text, d => d with { StaffId = staff.Id, StaffName = staff.Name, Role = staff.Role, Day = day })] };
            case "staffDayOff":
                return new ChatParse { Question = new ChatQuestion("whichDay", $"{staff.Name} أجازته أنهي يوم؟", $"Which day should {staff.Name} be off?", [],
                    new Dictionary<string, string> { ["intent"] = "staffDayOff", ["staffId"] = staff.Id.ToString(), ["text"] = text }) };
            default:
                return new ChatParse { Unknown = true };
        }
    }
}
