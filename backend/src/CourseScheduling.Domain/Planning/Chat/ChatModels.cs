namespace CourseScheduling.Domain.Planning.Chat;

public static class DirectiveKinds
{
    public const string StaffDayOff = "staffDayOff";
    public const string StaffOnlyDay = "staffOnlyDay";
    public const string RoleDayOff = "roleDayOff";
    public const string LevelDayOff = "levelDayOff";
    public const string GroupWeekend = "groupWeekend";
    public const string PreferWeekend = "preferWeekend";
    public const string MinimizeGaps = "minimizeGaps";
    public const string NoLate = "noLate";
    public const string StaffMaxDays = "staffMaxDays";
    public const string SpreadSessions = "spreadSessions";
    public const string AlignTas = "alignTas";
    public const string FocusGroup = "focusGroup";
}

/// <summary>
/// One thing the administrator asked for in the chat, in a form the engine can use. It is kept (and shown as a small removable note) so a
/// regeneration repeats every earlier request, and so a later request about the same subject replaces the earlier one.
/// </summary>
public sealed record ChatDirective
{
    public required string Id { get; init; }
    public required string Kind { get; init; }

    /// <summary>The administrator's own words, kept for the list of requests.</summary>
    public string Text { get; init; } = "";
    public int? StaffId { get; init; }
    public string? StaffName { get; init; }
    public StaffRole? Role { get; init; }
    public TeachingDay? Day { get; init; }
    public int? Level { get; init; }
    public int? ProgramId { get; init; }
    public string? ProgramName { get; init; }
    public int? GroupId { get; init; }
    public string? GroupName { get; init; }
    public int? Count { get; init; }
    public SessionType? Type { get; init; }

    /// <summary>What a later request replaces: the same kind about the same subject.</summary>
    public string Subject => Kind switch
    {
        DirectiveKinds.StaffDayOff => $"{Kind}:{StaffId}",
        DirectiveKinds.StaffOnlyDay => $"{Kind}:{StaffId}",
        DirectiveKinds.RoleDayOff => $"{Kind}:{Role}:{Day}",
        DirectiveKinds.LevelDayOff => $"{Kind}:{Level}:{ProgramId}",
        DirectiveKinds.GroupWeekend => $"{Kind}:{GroupId}",
        DirectiveKinds.StaffMaxDays => $"{Kind}:{StaffId}",
        DirectiveKinds.SpreadSessions => $"{Kind}:{Level}:{ProgramId}:{Type}",
        DirectiveKinds.FocusGroup => $"{Kind}:{GroupId}",
        _ => Kind,
    };
}

public sealed record ChatStaff(int Id, string Name, StaffRole Role);

public sealed record ChatGroup(int Id, string Name, string DisplayName, int? ProgramId, int? Level);

public sealed record ChatProgram(int Id, string Name);

/// <summary>Who and what exists, so a name in the message can be turned into a person, a group or a program.</summary>
public sealed record ChatLexicon(IReadOnlyList<ChatStaff> Staff, IReadOnlyList<ChatGroup> Groups, IReadOnlyList<ChatProgram> Programs);

/// <summary>What is selected on screen: "this group" and "this doctor" in a message mean these.</summary>
public sealed record ChatContext(int? SelectedGroupId, int? SelectedStaffId);

public sealed record ChatOption(string Value, string LabelAr, string LabelEn);

/// <summary>One short question when a message cannot be acted on safely. It can offer answers to tap; a typed answer works too.</summary>
public sealed record ChatQuestion(string Kind, string Ar, string En, IReadOnlyList<ChatOption> Options, IReadOnlyDictionary<string, string> Data);

/// <summary>The question the last reply asked, sent back with the next message so the answer is understood in its context.</summary>
public sealed record ChatPending(string Kind, IReadOnlyDictionary<string, string> Data);

public sealed record ChatParse
{
    public IReadOnlyList<ChatDirective> Add { get; init; } = [];
    public IReadOnlyList<string> Remove { get; init; } = [];
    public bool Reset { get; init; }
    public bool UndoLast { get; init; }
    public bool Help { get; init; }
    public bool Unknown { get; init; }
    public ChatQuestion? Question { get; init; }

    /// <summary>A request that cannot be done as asked because of a fixed rule (said in both languages), never silently dropped.</summary>
    public (string Ar, string En)? Rule { get; init; }

    /// <summary>The answer was "no" to a proposal: nothing to do.</summary>
    public bool Declined { get; init; }
}
