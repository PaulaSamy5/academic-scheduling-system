using CourseScheduling.Domain;
using CourseScheduling.Domain.Planning;
using CourseScheduling.Domain.Planning.Chat;

namespace CourseScheduling.Api.Features.Planner;

/// <summary>The words of the planner chat in Egyptian Arabic and in English. Names of people, courses and groups are never translated.</summary>
internal sealed class ChatTexts(bool ar)
{
    public bool Arabic => ar;

    private static readonly string[] DaysAr = ["السبت", "الأحد", "الاتنين", "التلات", "الأربع", "الخميس"];

    /// <summary>A name (a person, a group, a program) stays as it is and keeps its own direction inside an Arabic sentence.</summary>
    public string Iso(string? name) => ar && !string.IsNullOrEmpty(name) ? "\u2068" + name + "\u2069" : name ?? "";

    public string Groups(int n) => ar ? n switch { 1 => "مجموعة واحدة", 2 => "مجموعتين", >= 3 and <= 10 => $"{n} مجموعات", _ => $"{n} مجموعة" } : $"{n} group{(n == 1 ? "" : "s")}";

    public string Day(TeachingDay d) => ar ? DaysAr[(int)d] : d.ToString();

    public string Days(IEnumerable<TeachingDay> days) => string.Join(ar ? " و" : ", ", days.OrderBy(d => d).Select(Day));

    public string Level(int level) => ar ? $"سنة {level switch { 1 => "أولى", 2 => "تانية", 3 => "تالتة", _ => "رابعة" }}" : $"Level {level}";

    public string Type(SessionType t) => ar ? t switch { SessionType.Lab => "معامل", SessionType.Tutorial => "سكاشن", _ => "محاضرات" } : t switch { SessionType.Lab => "labs", SessionType.Tutorial => "sections", _ => "lectures" };

    public string Sessions(int n) => ar ? n switch { 0 => "ولا جلسة", 1 => "جلسة واحدة", 2 => "جلستين", >= 3 and <= 10 => $"{n} جلسات", _ => $"{n} جلسة" } : $"{n} session{(n == 1 ? "" : "s")}";

    public string Describe(ChatDirective d)
    {
        var who = Iso(d.StaffName);
        var program = d.ProgramName is { Length: > 0 } p ? $" ({Iso(p)})" : "";
        return d.Kind switch
        {
            DirectiveKinds.StaffDayOff => ar ? $"{who}: أجازته {Day(d.Day!.Value)}" : $"{who}: off on {Day(d.Day!.Value)}",
            DirectiveKinds.StaffOnlyDay => ar ? $"{who}: يومه الوحيد {Day(d.Day!.Value)}" : $"{who}: only comes on {Day(d.Day!.Value)}",
            DirectiveKinds.RoleDayOff => ar ? $"{(d.Role == StaffRole.Doctor ? "الدكاترة" : "المعيدين")}: فاضيين {Day(d.Day!.Value)} قدر الإمكان" : $"{(d.Role == StaffRole.Doctor ? "Doctors" : "TAs")}: free on {Day(d.Day!.Value)} where possible",
            DirectiveKinds.LevelDayOff => ar ? $"{Level(d.Level!.Value)}{program}: أجازتها {Day(d.Day!.Value)}" : $"{Level(d.Level!.Value)}{program}: off on {Day(d.Day!.Value)}",
            DirectiveKinds.GroupWeekend => ar ? $"{Iso(d.GroupName)}: إجازتها {Day(d.Day!.Value)}" : $"{d.GroupName}: weekly holiday {Day(d.Day!.Value)}",
            DirectiveKinds.PreferWeekend => ar ? $"{Day(d.Day!.Value)} أجازة لأكبر عدد من المجموعات" : $"{Day(d.Day!.Value)} off for as many groups as possible",
            DirectiveKinds.MinimizeGaps => ar ? "أقل فترات فاضية بين المحاضرات" : "Fewer empty periods between sessions",
            DirectiveKinds.NoLate => ar ? "من غير محاضرات متأخرة" : "No late sessions",
            DirectiveKinds.StaffMaxDays => ar ? $"{who}: على {(d.Count == 2 ? "يومين" : $"{d.Count} أيام")} بس" : $"{who}: on at most {d.Count} days",
            DirectiveKinds.SpreadSessions => ar ? $"{Type(d.Type!.Value)} {Level(d.Level!.Value)}{program} في أيام مختلفة" : $"{Level(d.Level!.Value)}{program} {Type(d.Type!.Value)} on different days",
            DirectiveKinds.AlignTas => ar ? "معيدين المادة الواحدة في نفس الأيام" : "TAs of one course on the same days",
            DirectiveKinds.FocusGroup => ar ? $"{Iso(d.GroupName)}: توزيع أحسن للأيام" : $"{d.GroupName}: better spread of the days",
            _ => d.Text,
        };
    }

    public string Initial(int sessions, int groups, string holidays, string extra, int unplaced, string? firstUnplaced)
    {
        var tail = unplaced > 0
            ? ar ? $" فضلت {Sessions(unplaced)} من غير ميعاد{(firstUnplaced is null ? "" : $" (مثلاً {firstUnplaced})")}، هقولك ليه لو سألتني." : $" {unplaced} session(s) stayed without a time{(firstUnplaced is null ? "" : $" (for example {firstUnplaced})")}; ask me why."
            : ar ? " مفيش أي تعارض." : " No conflicts.";
        return ar
            ? $"جهزت الجدول المبدئي ✔ {Sessions(sessions)} لـ {Groups(groups)}. كل مجموعة ليها خمس أيام دراسة. {holidays}{(extra.Length > 0 ? " " + extra : "")}{tail} قولّي أي تعديل عايزه هنا في الشات."
            : $"The first timetable is ready ✔ {Sessions(sessions)} for {groups} groups. Every group studies five days. {holidays}{(extra.Length > 0 ? " " + extra : "")}{tail} Tell me any change you want here in the chat.";
    }

    public string HolidaysLine(int saturday, int thursday) => ar
        ? $"{(saturday > 0 ? $"{Groups(saturday)} إجازتها السبت" : "")}{(saturday > 0 && thursday > 0 ? " و" : "")}{(thursday > 0 ? $"{Groups(thursday)} إجازتها الخميس" : "")}."
        : $"{(saturday > 0 ? $"{saturday} group(s) are off on Saturday" : "")}{(saturday > 0 && thursday > 0 ? " and " : "")}{(thursday > 0 ? $"{thursday} group(s) are off on Thursday" : "")}.";

    public string ExtraLine(IEnumerable<(string Program, int Level, TeachingDay Day)> extras)
    {
        var list = extras.ToList();
        if (list.Count == 0) return "";
        var parts = list.Select(e => ar ? $"{Level(e.Level)}{(e.Program.Length > 0 ? $" ({Iso(e.Program)})" : "")} إجازتها الإضافية {Day(e.Day)}" : $"{Level(e.Level)}{(e.Program.Length > 0 ? $" ({e.Program})" : "")} has {Day(e.Day)} as its extra day off");
        return string.Join(ar ? "، " : "; ", parts) + ".";
    }

    public string Applied(ChatDirective d, int moved, string detail)
    {
        var what = ar ? $"تمام ✔ {Describe(d)}." : $"Done ✔ {Describe(d)}.";
        var moves = ar ? (moved == 0 ? " مكانش محتاج أحرك حاجة." : $" حركت {Sessions(moved)} وراجعت كل التعارضات: مفيش تعارض.") : (moved == 0 ? " Nothing needed to move." : $" I moved {Sessions(moved)} and re-checked every rule: no conflicts.");
        return what + moves + (detail.Length > 0 ? " " + detail : "");
    }

    public string Unknown() => ar
        ? "مفهمتش طلبك بالظبط. جرّب تقولي مثلاً: «خلي دكتور أحمد أجازته الاتنين» أو «سنة رابعة أجازتها التلات» أو «قلل الفترات الفاضية». أو اكتب «أقول إيه؟»."
        : "I did not understand that. Try for example: \"make Dr Ahmed's day off Monday\", \"Level 4 day off Tuesday\" or \"reduce the gaps\". Or type \"help\".";

    public string Help() => ar
        ? "تقدر تقولي حاجات زي:\n• خلي دكتور أحمد أجازته يوم الاتنين\n• سنة رابعة أجازتها التلات\n• حاول تفضّي يوم السبت للمعيدين\n• قلل الفترات الفاضية بين المحاضرات\n• خلي يوم الخميس أجازة لأكبر عدد من المجموعات\n• خلي معامل سنة تانية في أيام مختلفة\n• وزّع محاضرات الدكتور ده على يومين\n• المجموعة دي عندها يوم طويل\nولو غيرت رأيك قول «الغي آخر طلب» أو «ابدأ من الأول»."
        : "You can say things like:\n• make Dr Ahmed's day off Monday\n• Level 4 day off Tuesday\n• free Saturday for the TAs\n• reduce the gaps between lectures\n• Thursday off for as many groups as possible\n• Level 2 labs on different days\n• spread this doctor's lectures over two days\n• this group has a long day\nChanged your mind? Say \"undo the last request\" or \"start over\".";

    public string Declined() => ar ? "تمام، سيبتها زي ما هي." : "Okay, I left it as it is.";

    public string Undone(string what) => ar ? $"رجّعت الجدول زي ما كان: شلت «{what}»." : $"Done: I removed \"{what}\" and went back.";

    public string NothingToUndo() => ar ? "مفيش طلبات قبل كده أشيلها." : "There are no earlier requests to remove.";

    public string StartedOver() => ar ? "بدأت من الأول: مسحت كل الطلبات وجهزت جدول جديد." : "Starting over: I cleared every request and prepared a new timetable.";

    public string CannotMove(ChatDirective d, string why, string? alternative)
    {
        var head = ar ? $"مش هينفع أنفّذ «{Describe(d)}». {why}" : $"I cannot do \"{Describe(d)}\". {why}";
        var tail = alternative is null ? (ar ? " الجدول زي ما هو ومتغيرش." : " The timetable is unchanged.") : (ar ? $" {alternative}" : $" {alternative}");
        return head + tail;
    }

    public string Alternative(ChatDirective alt) => ar ? $"لكن ينفع «{Describe(alt)}». أنفّذه؟" : $"But \"{Describe(alt)}\" works. Should I do that?";

    public string Why(string kind, string detail) => (ar, kind) switch
    {
        (true, "nowhere") => $"السبب إن {detail} مفيش ليها ميعاد مناسب بعد الطلب ده (مواعيد الدكتور أو القاعات أو إجازات المجموعة).",
        (true, "unplaced") => $"لما حاولت، فضلت {detail} من غير ميعاد من غير ما أكسر قاعدة.",
        (true, "overload") => $"{detail}",
        (false, "nowhere") => $"The reason: {detail} would have no suitable time after this (teacher availability, rooms or the groups' days off).",
        (false, "unplaced") => $"When I tried, {detail} stayed without a time unless a rule was broken.",
        _ => detail,
    };

    public string Ambiguous() => ar ? "محتاج أعرف بالظبط قصدك إيه." : "I need to know exactly what you mean.";
}
