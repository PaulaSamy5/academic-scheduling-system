using CourseScheduling.Domain.Scheduling;

namespace CourseScheduling.Domain.Tests;

public class ConflictEngineTests
{
    private const int Year = 1;
    private const int GroupA = 10, GroupB = 11, GroupE = 12, GroupOtherYear = 13, GroupArchived = 14;
    private const int DoctorX = 100, DoctorY = 101, TaX = 200, TaInactive = 201;
    private const int RoomB01 = 1, RoomG03 = 2, RoomG09 = 3, RoomInactive = 4;

    private static TermSchedule Schedule(TermType term = TermType.Fall, params ScheduledSession[] sessions) => new()
    {
        TermType = term,
        AcademicYearId = Year,
        Sessions = sessions,
        Groups = new Dictionary<int, GroupFacts>
        {
            [GroupA] = new(GroupA, "Group A", Year, 60, false),
            [GroupB] = new(GroupB, "Group B", Year, null, false),
            [GroupE] = new(GroupE, "Group E", Year, 40, false),
            [GroupOtherYear] = new(GroupOtherYear, "Group Z", 2, null, false),
            [GroupArchived] = new(GroupArchived, "Group Old", Year, null, true),
        },
        Staff = new Dictionary<int, StaffFacts>
        {
            [DoctorX] = new(DoctorX, "Dr. X", true),
            [DoctorY] = new(DoctorY, "Dr. Y", true),
            [TaX] = new(TaX, "TA X", true),
            [TaInactive] = new(TaInactive, "TA Gone", false),
        },
        Rooms = new Dictionary<int, RoomFacts>
        {
            [RoomB01] = new(RoomB01, "B01", RoomType.Lecture, true),
            [RoomG03] = new(RoomG03, "G03", RoomType.Lab, true),
            [RoomG09] = new(RoomG09, "G09", RoomType.Lab, true),
            [RoomInactive] = new(RoomInactive, "X99", RoomType.Lecture, false),
        },
    };

    private static PeriodSpan Mon(int start, int count = 1) => new(TeachingDay.Monday, start, count);

    private static PlacementCandidate Candidate(
        SessionType type,
        PeriodSpan span,
        int? room,
        CandidateGroup[] groups,
        CandidateStaff[]? staff = null,
        bool online = false,
        int? sessionId = null) => new()
    {
        SessionId = sessionId,
        SessionType = type,
        IsOnline = online,
        Span = span,
        RoomId = room,
        Groups = groups,
        Staff = staff ?? [],
    };

    private static CandidateGroup Whole(int id) => new(id, Participation.Whole, null);
    private static CandidateGroup Part(int id, int? count) => new(id, Participation.Part, count);
    private static GroupAttendance WholeA(int id) => new(id, Participation.Whole, null);
    private static GroupAttendance PartA(int id, int? count, string? label = null) => new(id, Participation.Part, count, label);

    private static ScheduledSession Existing(int id, PeriodSpan span, int? room, GroupAttendance[] groups, int[]? staff = null) =>
        new(id, $"Session {id}", span, room, groups, staff ?? []);

    private static IEnumerable<string> ConflictCodes(PlacementEvaluation e) =>
        e.Issues.Where(i => i.Severity == IssueSeverity.Conflict).Select(i => i.Code);

    // ── Staff permissions (R-STF-07 / R-CF-05) ─────────────────────────────

    [Fact]
    public void Doctor_can_teach_lecture()
    {
        var e = ConflictEngine.Evaluate(Candidate(SessionType.Lecture, Mon(1, 2), RoomB01, [Whole(GroupA)], [new(DoctorX, StaffRole.Doctor)]), Schedule());
        Assert.True(e.IsAllowed);
    }

    [Theory]
    [InlineData(StaffRole.Doctor, SessionType.Lab)]
    [InlineData(StaffRole.Doctor, SessionType.Tutorial)]
    [InlineData(StaffRole.TeachingAssistant, SessionType.Lecture)]
    public void Wrong_role_for_session_type_is_rejected(StaffRole role, SessionType type)
    {
        var staffId = role == StaffRole.Doctor ? DoctorX : TaX;
        var e = ConflictEngine.Evaluate(Candidate(type, Mon(1), RoomG03, [Whole(GroupA)], [new(staffId, role)]), Schedule());
        Assert.Contains(IssueCodes.StaffRoleNotAllowed, ConflictCodes(e));
    }

    // ── Session length (R-CF-07, R-TIME-04) ─────────────────────────────────

    [Fact]
    public void Fall_session_longer_than_three_periods_is_rejected()
    {
        var e = ConflictEngine.Evaluate(Candidate(SessionType.Lecture, Mon(1, 4), RoomB01, [Whole(GroupA)]), Schedule(TermType.Fall));
        Assert.Contains(IssueCodes.SessionTooLong, ConflictCodes(e));
    }

    [Fact]
    public void Summer_session_of_seven_periods_is_allowed()
    {
        var e = ConflictEngine.Evaluate(Candidate(SessionType.Lecture, Mon(1, 7), RoomB01, [Whole(GroupA)]), Schedule(TermType.Summer));
        Assert.True(e.IsAllowed);
    }

    [Fact]
    public void Session_running_past_period_seven_is_rejected()
    {
        var e = ConflictEngine.Evaluate(Candidate(SessionType.Lecture, Mon(6, 3), RoomB01, [Whole(GroupA)]), Schedule());
        Assert.Contains(IssueCodes.PeriodOutOfDay, ConflictCodes(e));
    }

    // ── Group year (R-GRP-13) and archived groups (R-GRP-11); sessions without groups are tested further down ────

    // ── Durations (R-SES-12): lab 2 periods, tutorial 1, lecture as set on the course ────

    private static PlacementCandidate Timed(SessionType type, int periods, int expected, bool isNew = true) =>
        Candidate(type, Mon(1, periods), type == SessionType.Lab ? RoomG03 : RoomB01, [Whole(GroupA)]) with { ExpectedPeriods = expected, DurationIsNew = isNew };

    [Theory]
    [InlineData(SessionType.Lab, 2, 2)]       // 100 minutes
    [InlineData(SessionType.Tutorial, 1, 1)]  // 50 minutes
    [InlineData(SessionType.Lecture, 1, 1)]   // a 50-minute lecture course
    [InlineData(SessionType.Lecture, 2, 2)]   // 100 minutes
    [InlineData(SessionType.Lecture, 3, 3)]   // 150 minutes
    public void The_required_length_is_accepted(SessionType type, int periods, int expected)
    {
        var e = ConflictEngine.Evaluate(Timed(type, periods, expected), Schedule());
        Assert.DoesNotContain(IssueCodes.WrongDuration, e.Issues.Select(i => i.Code));
        Assert.True(e.IsAllowed);
    }

    [Theory]
    [InlineData(SessionType.Lab, 1, 2)]
    [InlineData(SessionType.Lab, 3, 2)]
    [InlineData(SessionType.Tutorial, 2, 1)]
    [InlineData(SessionType.Lecture, 2, 3)]   // the course says 150 minutes
    [InlineData(SessionType.Lecture, 3, 2)]   // the course says 100 minutes
    public void A_new_session_of_the_wrong_length_is_refused(SessionType type, int periods, int expected)
    {
        var e = ConflictEngine.Evaluate(Timed(type, periods, expected), Schedule());
        Assert.Contains(IssueCodes.WrongDuration, ConflictCodes(e));
        Assert.False(e.IsAllowed);
    }

    [Fact]
    public void The_message_states_the_required_minutes_and_periods()
    {
        var e = ConflictEngine.Evaluate(Timed(SessionType.Lab, 3, 2), Schedule());
        var message = e.Issues.Single(i => i.Code == IssueCodes.WrongDuration).Message;
        Assert.Contains("100 minutes (2 periods)", message);
        Assert.Contains("150 minutes (3)", message);
    }

    [Fact]
    public void An_existing_session_that_predates_the_rule_is_only_reported_never_rejected()
    {
        var e = ConflictEngine.Evaluate(Timed(SessionType.Lab, 3, 2, isNew: false), Schedule());
        Assert.True(e.IsAllowed);
        Assert.Contains(e.Issues, i => i.Code == IssueCodes.WrongDuration && i.Severity == IssueSeverity.Info);
    }

    [Fact]
    public void Without_an_expected_length_the_duration_is_not_checked()
    {
        var e = ConflictEngine.Evaluate(Candidate(SessionType.Lab, Mon(1, 3), RoomG03, [Whole(GroupA)]), Schedule());
        Assert.DoesNotContain(IssueCodes.WrongDuration, e.Issues.Select(i => i.Code));
    }

    [Fact]
    public void A_course_length_longer_than_the_term_allows_is_still_refused_by_the_term_cap()
    {
        // Fall/Spring sessions are at most 3 periods (R-TIME-06): a 4-period lecture setting cannot be placed in Fall.
        var e = ConflictEngine.Evaluate(Timed(SessionType.Lecture, 4, 4), Schedule());
        Assert.Contains(IssueCodes.SessionTooLong, ConflictCodes(e));
    }

    [Theory]
    [InlineData(SessionType.Lab, 4, 2)]
    [InlineData(SessionType.Tutorial, 4, 1)]
    [InlineData(SessionType.Lecture, 4, 4)]
    public void ExpectedPeriods_follows_the_type_and_the_course(SessionType type, int lecturePeriods, int expected) =>
        Assert.Equal(expected, SchedulingRules.ExpectedPeriods(type, lecturePeriods));

    [Fact]
    public void Fifty_minutes_per_period()
    {
        Assert.Equal(50, SchedulingRules.MinutesFor(1));
        Assert.Equal(100, SchedulingRules.MinutesFor(2));
        Assert.Equal(150, SchedulingRules.MinutesFor(3));
    }

    // ── No groups: the level is one undivided cohort (R-SES-11 amended 2026-10-15) ────

    private static readonly AudienceScope BusinessL3 = new(1, 3, null);
    private static readonly AudienceScope BusinessL3Accounting = new(1, 3, 10);
    private static readonly AudienceScope BusinessL3Finance = new(1, 3, 11);
    private static readonly AudienceScope BusinessTechL3 = new(2, 3, null);
    private static readonly AudienceScope CommonL3 = new(null, 3, null);

    private static PlacementCandidate Cohort(SessionType type, PeriodSpan span, int? room, params AudienceScope[] audiences) =>
        Candidate(type, span, room, []) with { Cohorts = audiences };

    private static ScheduledSession CohortSession(int id, PeriodSpan span, int? room, params AudienceScope[] audiences) =>
        Existing(id, span, room, []) with { Cohorts = audiences };

    [Theory]
    [InlineData(SessionType.Lecture)]
    [InlineData(SessionType.Tutorial)]
    [InlineData(SessionType.Lab)]
    public void Any_session_type_may_be_placed_without_groups_with_a_notice(SessionType type)
    {
        var e = ConflictEngine.Evaluate(Cohort(type, Mon(1), type == SessionType.Lab ? RoomG03 : RoomB01, BusinessL3), Schedule());
        Assert.True(e.IsAllowed);
        Assert.Contains(e.Issues, i => i.Code == IssueCodes.GroupsNotAssigned && i.Severity == IssueSeverity.Info);
        // An Info notice must not turn the slot into "free with warning" (that would colour the whole availability grid).
        Assert.DoesNotContain(e.Issues, i => i.Severity == IssueSeverity.Warning);
    }

    [Fact]
    public void Same_audience_without_groups_cannot_meet_twice_at_the_same_time()
    {
        var schedule = Schedule(TermType.Fall, CohortSession(1, Mon(2, 2), RoomB01, BusinessL3));
        var e = ConflictEngine.Evaluate(Cohort(SessionType.Lab, Mon(3), RoomG03, BusinessL3), schedule);
        Assert.Contains(IssueCodes.CohortOverlap, ConflictCodes(e));
        Assert.False(e.IsAllowed);
    }

    [Fact]
    public void A_common_course_and_a_program_course_share_one_cohort()
    {
        var schedule = Schedule(TermType.Fall, CohortSession(1, Mon(1, 2), RoomB01, CommonL3));
        var e = ConflictEngine.Evaluate(Cohort(SessionType.Lecture, Mon(2), RoomG03, BusinessL3), schedule);
        Assert.Contains(IssueCodes.CohortOverlap, ConflictCodes(e));
    }

    [Theory]
    [MemberData(nameof(SeparateCohorts))]
    public void Different_departments_or_programs_are_separate_cohorts(AudienceScope existing, AudienceScope placing)
    {
        var schedule = Schedule(TermType.Fall, CohortSession(1, Mon(1, 2), RoomB01, existing));
        var e = ConflictEngine.Evaluate(Cohort(SessionType.Lecture, Mon(1, 2), RoomG03, placing), schedule);
        Assert.DoesNotContain(IssueCodes.CohortOverlap, ConflictCodes(e));
        Assert.True(e.IsAllowed);
    }

    public static IEnumerable<object[]> SeparateCohorts() =>
    [
        [BusinessL3Accounting, BusinessL3Finance],   // two departments of one program
        [BusinessL3, BusinessTechL3],                // two programs
    ];

    [Fact]
    public void Adjacent_sessions_for_one_cohort_do_not_clash()
    {
        var schedule = Schedule(TermType.Fall, CohortSession(1, Mon(1, 2), RoomB01, BusinessL3));
        var e = ConflictEngine.Evaluate(Cohort(SessionType.Lecture, Mon(3, 2), RoomG03, BusinessL3), schedule);
        Assert.True(e.IsAllowed);
    }

    [Fact]
    public void A_session_does_not_clash_with_itself_when_edited()
    {
        var schedule = Schedule(TermType.Fall, CohortSession(7, Mon(1, 2), RoomB01, BusinessL3));
        var e = ConflictEngine.Evaluate(Cohort(SessionType.Lecture, Mon(1, 2), RoomB01, BusinessL3) with { SessionId = 7 }, schedule);
        Assert.DoesNotContain(IssueCodes.CohortOverlap, ConflictCodes(e));
    }

    [Fact]
    public void A_course_with_no_audience_is_not_compared_and_says_so()
    {
        var schedule = Schedule(TermType.Fall, CohortSession(1, Mon(1, 2), RoomB01, BusinessL3));
        var e = ConflictEngine.Evaluate(Cohort(SessionType.Lecture, Mon(1, 2), RoomG03), schedule);
        Assert.DoesNotContain(IssueCodes.CohortOverlap, ConflictCodes(e));
        Assert.Contains(e.Issues, i => i.Code == IssueCodes.GroupsNotAssigned && i.Message.Contains("no audience"));
    }

    [Fact]
    public void Without_groups_a_room_clash_is_still_a_conflict()
    {
        var schedule = Schedule(TermType.Fall, Existing(1, Mon(2, 2), RoomB01, [WholeA(GroupB)]));
        var e = ConflictEngine.Evaluate(Cohort(SessionType.Lecture, Mon(3), RoomB01, BusinessL3), schedule);
        Assert.Contains(IssueCodes.RoomOverlap, ConflictCodes(e));
        Assert.False(e.IsAllowed);
    }

    [Fact]
    public void Without_groups_a_doctor_clash_is_still_a_conflict()
    {
        var schedule = Schedule(TermType.Fall, Existing(1, Mon(2, 2), RoomG03, [WholeA(GroupB)], [DoctorX]));
        var e = ConflictEngine.Evaluate(Cohort(SessionType.Lecture, Mon(3, 2), RoomB01, BusinessL3) with { Staff = [new(DoctorX, StaffRole.Doctor)] }, schedule);
        Assert.Contains(IssueCodes.StaffOverlap, ConflictCodes(e));
        Assert.False(e.IsAllowed);
    }

    [Fact]
    public void Without_groups_a_ta_clash_is_still_a_conflict()
    {
        var schedule = Schedule(TermType.Fall, Existing(1, Mon(1, 2), RoomG03, [WholeA(GroupB)], [TaX]));
        var e = ConflictEngine.Evaluate(Cohort(SessionType.Lab, Mon(1, 2), RoomG09, BusinessL3) with { Staff = [new(TaX, StaffRole.TeachingAssistant)] }, schedule);
        Assert.Contains(IssueCodes.StaffOverlap, ConflictCodes(e));
        Assert.False(e.IsAllowed);
    }

    [Fact]
    public void Assigning_groups_to_a_session_without_groups_checks_group_clashes_normally()
    {
        // The session already exists (id 7) with no groups; GroupA is busy at the same time with another session.
        var schedule = Schedule(TermType.Fall,
            CohortSession(7, Mon(1, 2), RoomB01, BusinessL3),
            Existing(8, Mon(1, 2), RoomG03, [WholeA(GroupA)]));
        var e = ConflictEngine.Evaluate(
            Candidate(SessionType.Lecture, Mon(1, 2), RoomB01, [Whole(GroupA)]) with { SessionId = 7 }, schedule);
        Assert.Contains(IssueCodes.GroupOverlap, ConflictCodes(e));
        Assert.DoesNotContain(IssueCodes.CohortOverlap, ConflictCodes(e));
    }

    [Fact]
    public void Group_from_another_academic_year_is_rejected()
    {
        var e = ConflictEngine.Evaluate(Candidate(SessionType.Lecture, Mon(1), RoomB01, [Whole(GroupOtherYear)]), Schedule());
        Assert.Contains(IssueCodes.GroupWrongYear, ConflictCodes(e));
    }

    [Fact]
    public void Archived_group_cannot_be_newly_scheduled()
    {
        var e = ConflictEngine.Evaluate(Candidate(SessionType.Lecture, Mon(1), RoomB01, [Whole(GroupArchived)]), Schedule());
        Assert.Contains(IssueCodes.GroupArchived, ConflictCodes(e));
    }

    // ── Rooms and online (R-CF-01, R-SES-09, R-ROOM-06) ─────────────────────

    [Fact]
    public void Room_overlap_is_rejected()
    {
        var schedule = Schedule(TermType.Fall, Existing(1, Mon(2, 2), RoomB01, [WholeA(GroupB)]));
        var e = ConflictEngine.Evaluate(Candidate(SessionType.Lecture, Mon(3), RoomB01, [Whole(GroupA)]), schedule);
        Assert.Contains(IssueCodes.RoomOverlap, ConflictCodes(e));
    }

    [Fact]
    public void Adjacent_sessions_in_same_room_do_not_overlap()
    {
        var schedule = Schedule(TermType.Fall, Existing(1, Mon(1, 2), RoomB01, [WholeA(GroupB)]));
        var e = ConflictEngine.Evaluate(Candidate(SessionType.Lecture, Mon(3, 2), RoomB01, [Whole(GroupA)]), schedule);
        Assert.True(e.IsAllowed);
    }

    [Fact]
    public void Online_session_needs_no_room_but_still_checks_groups()
    {
        var schedule = Schedule(TermType.Fall, Existing(1, Mon(3), RoomB01, [WholeA(GroupA)]));
        var free = ConflictEngine.Evaluate(Candidate(SessionType.Lecture, Mon(1), null, [Whole(GroupA)], online: true), schedule);
        var clash = ConflictEngine.Evaluate(Candidate(SessionType.Lecture, Mon(3), null, [Whole(GroupA)], online: true), schedule);
        Assert.True(free.IsAllowed);
        Assert.Contains(IssueCodes.GroupOverlap, ConflictCodes(clash));
    }

    [Fact]
    public void Online_session_with_room_is_rejected()
    {
        var e = ConflictEngine.Evaluate(Candidate(SessionType.Lecture, Mon(1), RoomB01, [Whole(GroupA)], online: true), Schedule());
        Assert.Contains(IssueCodes.OnlineWithRoom, ConflictCodes(e));
    }

    [Fact]
    public void In_person_session_needs_a_room_for_final_placement_but_not_for_preview()
    {
        var candidate = Candidate(SessionType.Lecture, Mon(1), null, [Whole(GroupA)]);
        Assert.Contains(IssueCodes.RoomRequired, ConflictCodes(ConflictEngine.Evaluate(candidate, Schedule())));
        Assert.True(ConflictEngine.Evaluate(candidate, Schedule(), EvaluationMode.SlotPreview).IsAllowed);
    }

    // R-ROOM-07: the room may be left TBA, with no room record standing in for it.
    [Fact]
    public void Tba_room_is_allowed_without_a_room_and_is_reported_as_pending()
    {
        var candidate = Candidate(SessionType.Lecture, Mon(1), null, [Whole(GroupA)]) with { RoomStatus = RoomAssignment.Tba };
        var e = ConflictEngine.Evaluate(candidate, Schedule());
        Assert.True(e.IsAllowed);
        Assert.Contains(e.Issues, i => i.Code == IssueCodes.RoomPending && i.Severity == IssueSeverity.Info);
    }

    [Fact]
    public void Tba_room_does_not_clash_with_another_tba_session_at_the_same_time()
    {
        var other = Existing(7, Mon(1), null, [WholeA(GroupB)]);
        var candidate = Candidate(SessionType.Lecture, Mon(1), null, [Whole(GroupA)]) with { RoomStatus = RoomAssignment.Tba };
        Assert.True(ConflictEngine.Evaluate(candidate, Schedule(TermType.Fall, other)).IsAllowed);
    }

    [Fact]
    public void Tba_room_cannot_also_carry_a_room()
    {
        var candidate = Candidate(SessionType.Lecture, Mon(1), RoomB01, [Whole(GroupA)]) with { RoomStatus = RoomAssignment.Tba };
        Assert.Contains(IssueCodes.RoomTbaWithRoom, ConflictCodes(ConflictEngine.Evaluate(candidate, Schedule())));
    }

    // R-ROOM-08: a provisional room is a real room (so it is still checked for clashes) that is flagged for review.
    [Fact]
    public void Provisional_room_is_checked_like_any_room_and_flagged_for_review()
    {
        var candidate = Candidate(SessionType.Lecture, Mon(1), RoomB01, [Whole(GroupA)]) with { RoomStatus = RoomAssignment.NeedsReview };
        var e = ConflictEngine.Evaluate(candidate, Schedule());
        Assert.True(e.IsAllowed);
        Assert.Contains(e.Issues, i => i.Code == IssueCodes.RoomUnderReview && i.Severity == IssueSeverity.Info);

        var taken = Existing(7, Mon(1), RoomB01, [WholeA(GroupB)]);
        Assert.Contains(IssueCodes.RoomOverlap, ConflictCodes(ConflictEngine.Evaluate(candidate, Schedule(TermType.Fall, taken))));
    }

    [Fact]
    public void Provisional_room_without_a_room_is_still_rejected()
    {
        var candidate = Candidate(SessionType.Lecture, Mon(1), null, [Whole(GroupA)]) with { RoomStatus = RoomAssignment.NeedsReview };
        Assert.Contains(IssueCodes.RoomRequired, ConflictCodes(ConflictEngine.Evaluate(candidate, Schedule())));
    }

    [Fact]
    public void Available_rooms_exclude_occupied_and_inactive_rooms()
    {
        var schedule = Schedule(TermType.Fall, Existing(1, Mon(1), RoomG03, [WholeA(GroupB)]));
        var e = ConflictEngine.Evaluate(Candidate(SessionType.Lab, Mon(1), null, [Whole(GroupA)]), schedule, EvaluationMode.SlotPreview);
        Assert.Equal(["B01", "G09"], e.AvailableRooms.Select(r => r.Code).OrderBy(c => c));
    }

    [Fact]
    public void Inactive_room_cannot_be_selected()
    {
        var e = ConflictEngine.Evaluate(Candidate(SessionType.Lecture, Mon(1), RoomInactive, [Whole(GroupA)]), Schedule());
        Assert.Contains(IssueCodes.RoomInactive, ConflictCodes(e));
    }

    // ── Staff (R-CF-02, R-CF-04, R-CF-08, R-CF-09) ──────────────────────────

    [Fact]
    public void Doctor_overlap_is_rejected_when_one_period_is_shared()
    {
        var schedule = Schedule(TermType.Fall, Existing(1, Mon(2, 2), RoomG03, [WholeA(GroupB)], [DoctorX]));
        var e = ConflictEngine.Evaluate(Candidate(SessionType.Lecture, Mon(3, 2), RoomB01, [Whole(GroupA)], [new(DoctorX, StaffRole.Doctor)]), schedule);
        Assert.Contains(IssueCodes.StaffOverlap, ConflictCodes(e));
    }

    [Fact]
    public void Every_assigned_staff_member_is_checked()
    {
        var schedule = Schedule(TermType.Fall, Existing(1, Mon(1), RoomG03, [WholeA(GroupB)], [TaX]));
        var e = ConflictEngine.Evaluate(Candidate(SessionType.Lecture, Mon(1), RoomB01, [Whole(GroupA)],
            [new(DoctorX, StaffRole.Doctor), new(DoctorY, StaffRole.Doctor), new(TaX, StaffRole.Doctor)]), schedule);
        Assert.Contains(e.Issues, i => i.Code == IssueCodes.StaffOverlap && i.Message.Contains("TA X"));
    }

    [Fact]
    public void Tba_session_is_allowed_with_info_indicator()
    {
        var e = ConflictEngine.Evaluate(Candidate(SessionType.Lab, Mon(1), RoomG03, [Whole(GroupA)]), Schedule());
        Assert.True(e.IsAllowed);
        Assert.Contains(e.Issues, i => i.Code == IssueCodes.StaffPending && i.Severity == IssueSeverity.Info);
    }

    [Fact]
    public void Inactive_staff_new_assignment_is_rejected_but_existing_one_only_warns()
    {
        var newAssignment = ConflictEngine.Evaluate(Candidate(SessionType.Lab, Mon(1), RoomG03, [Whole(GroupA)], [new(TaInactive, StaffRole.TeachingAssistant, true)]), Schedule());
        var existing = ConflictEngine.Evaluate(Candidate(SessionType.Lab, Mon(1), RoomG03, [Whole(GroupA)], [new(TaInactive, StaffRole.TeachingAssistant, false)]), Schedule());
        Assert.Contains(IssueCodes.StaffInactive, ConflictCodes(newAssignment));
        Assert.True(existing.IsAllowed);
        Assert.Contains(existing.Issues, i => i.Code == IssueCodes.StaffInactiveAssigned && i.Severity == IssueSeverity.Warning);
    }

    [Fact]
    public void Moving_a_session_does_not_conflict_with_itself()
    {
        var schedule = Schedule(TermType.Fall, Existing(7, Mon(1, 2), RoomB01, [WholeA(GroupA)], [DoctorX]));
        var e = ConflictEngine.Evaluate(Candidate(SessionType.Lecture, Mon(2, 2), RoomB01, [Whole(GroupA)], [new(DoctorX, StaffRole.Doctor)], sessionId: 7), schedule);
        Assert.True(e.IsAllowed);
    }

    // ── Groups and splits (R-GC-01..07) ─────────────────────────────────────

    [Fact]
    public void Same_whole_group_overlap_is_rejected()
    {
        var schedule = Schedule(TermType.Fall, Existing(1, Mon(3), RoomG03, [WholeA(GroupA)]));
        var e = ConflictEngine.Evaluate(Candidate(SessionType.Lecture, Mon(3), RoomB01, [Whole(GroupA)]), schedule);
        Assert.Contains(e.Issues, i => i.Code == IssueCodes.GroupOverlap && i.RuleId == "R-GC-01");
    }

    [Fact]
    public void Different_groups_do_not_conflict()
    {
        var schedule = Schedule(TermType.Fall, Existing(1, Mon(3), RoomG03, [WholeA(GroupB)]));
        var e = ConflictEngine.Evaluate(Candidate(SessionType.Lecture, Mon(3), RoomB01, [Whole(GroupA)]), schedule);
        Assert.True(e.IsAllowed);
    }

    [Fact]
    public void Whole_group_vs_existing_split_is_rejected()
    {
        var schedule = Schedule(TermType.Fall, Existing(1, Mon(3), RoomG03, [PartA(GroupA, 30, "G1")]));
        var e = ConflictEngine.Evaluate(Candidate(SessionType.Lecture, Mon(3), RoomB01, [Whole(GroupA)]), schedule);
        Assert.Contains(e.Issues, i => i.Code == IssueCodes.GroupOverlap && i.RuleId == "R-GC-02");
    }

    [Fact]
    public void Split_vs_existing_whole_group_is_rejected()
    {
        var schedule = Schedule(TermType.Fall, Existing(1, Mon(3), RoomB01, [WholeA(GroupA)]));
        var e = ConflictEngine.Evaluate(Candidate(SessionType.Lab, Mon(3), RoomG03, [Part(GroupA, 30)]), schedule);
        Assert.Contains(e.Issues, i => i.Code == IssueCodes.GroupOverlap && i.RuleId == "R-GC-02");
    }

    [Fact]
    public void Two_splits_within_group_capacity_are_allowed()
    {
        var schedule = Schedule(TermType.Fall, Existing(1, Mon(3), RoomG03, [PartA(GroupA, 30, "G1")]));
        var e = ConflictEngine.Evaluate(Candidate(SessionType.Lab, Mon(3), RoomG09, [Part(GroupA, 30)]), schedule);
        Assert.True(e.IsAllowed);
    }

    [Fact]
    public void Third_split_exceeding_group_capacity_is_rejected()
    {
        var schedule = Schedule(TermType.Fall,
            Existing(1, Mon(3), RoomG03, [PartA(GroupA, 30, "G1")]),
            Existing(2, Mon(3), RoomG09, [PartA(GroupA, 30, "G2")]));
        var e = ConflictEngine.Evaluate(Candidate(SessionType.Lab, Mon(3), RoomB01, [Part(GroupA, 30)]), schedule);
        var issue = Assert.Single(e.Issues, i => i.Code == IssueCodes.SplitCapacityExceeded);
        Assert.Contains("90", issue.Message);
    }

    [Fact]
    public void Split_capacity_is_evaluated_per_period()
    {
        // G1 on P2, G2 on P3: they never run together, so a 30-student split over P2–P3 is fine (max 60 per period).
        var schedule = Schedule(TermType.Fall,
            Existing(1, Mon(2), RoomG03, [PartA(GroupA, 30)]),
            Existing(2, Mon(3), RoomG09, [PartA(GroupA, 30)]));
        var e = ConflictEngine.Evaluate(Candidate(SessionType.Lab, Mon(2, 2), RoomB01, [Part(GroupA, 30)]), schedule);
        Assert.True(e.IsAllowed);
    }

    [Fact]
    public void Single_split_larger_than_group_is_rejected()
    {
        var e = ConflictEngine.Evaluate(Candidate(SessionType.Lab, Mon(1), RoomG03, [Part(GroupA, 70)]), Schedule());
        Assert.Contains(IssueCodes.SplitCapacityExceeded, ConflictCodes(e));
    }

    [Fact]
    public void Unknown_student_count_allows_overlapping_splits_with_warning()
    {
        var schedule = Schedule(TermType.Fall, Existing(1, Mon(3), RoomG03, [PartA(GroupB, 30)]));
        var e = ConflictEngine.Evaluate(Candidate(SessionType.Lab, Mon(3), RoomG09, [Part(GroupB, 30)]), schedule);
        Assert.True(e.IsAllowed);
        Assert.Contains(e.Issues, i => i.Code == IssueCodes.SplitCapacityUnverified && i.Severity == IssueSeverity.Warning);
    }

    [Fact]
    public void Multi_parent_split_uses_per_parent_counts()
    {
        // Existing G1 = 25 from A + 15 from E. New split takes 30 from A (25+30 = 55 ≤ 60) and 30 from E (15+30 = 45 > 40).
        var schedule = Schedule(TermType.Fall, Existing(1, Mon(3), RoomG03, [PartA(GroupA, 25, "G1"), PartA(GroupE, 15, "G1")]));
        var e = ConflictEngine.Evaluate(Candidate(SessionType.Lab, Mon(3), RoomG09, [Part(GroupA, 30), Part(GroupE, 30)]), schedule);
        var issue = Assert.Single(e.Issues, i => i.Code == IssueCodes.SplitCapacityExceeded);
        Assert.Contains("Group E", issue.Message);
    }

    [Fact]
    public void Multi_group_session_is_rejected_if_any_group_conflicts()
    {
        var schedule = Schedule(TermType.Fall, Existing(1, Mon(3), RoomG03, [WholeA(GroupE)]));
        var e = ConflictEngine.Evaluate(Candidate(SessionType.Lecture, Mon(3), RoomB01, [Whole(GroupA), Whole(GroupB), Whole(GroupE)]), schedule);
        Assert.Contains(e.Issues, i => i.Code == IssueCodes.GroupOverlap && i.Message.Contains("Group E"));
    }

    // ── Week preview ────────────────────────────────────────────────────────

    [Fact]
    public void Week_preview_marks_busy_slots_as_conflict_and_respects_duration()
    {
        var schedule = Schedule(TermType.Fall, Existing(1, Mon(3), RoomG03, [WholeA(GroupA)]));
        var template = Candidate(SessionType.Lecture, new PeriodSpan(TeachingDay.Saturday, 1, 2), null, [Whole(GroupA)]);
        var week = ConflictEngine.EvaluateWeek(template, schedule);

        Assert.Equal(6 * 6, week.Count); // 6 days × 6 possible starts for a 2-period session
        Assert.Equal(SlotStatus.Conflict, week.Single(s => s.Day == TeachingDay.Monday && s.StartPeriod == 2).Status);
        Assert.Equal(SlotStatus.Conflict, week.Single(s => s.Day == TeachingDay.Monday && s.StartPeriod == 3).Status);
        Assert.Equal(SlotStatus.Available, week.Single(s => s.Day == TeachingDay.Monday && s.StartPeriod == 4).Status);
        Assert.Equal(3, week.Single(s => s.Day == TeachingDay.Monday && s.StartPeriod == 4).FreeRoomCount);
    }

    // ── Moving a session into a range that overlaps its own current one ─────
    // The session being moved is never compared with its own old position (Candidate.SessionId), so a move of one period
    // forward or back is judged only against every OTHER session, room, staff member and group.

    private static PlacementCandidate Moving(int sessionId, PeriodSpan span, int? room = RoomB01) =>
        Candidate(SessionType.Lecture, span, room, [new CandidateGroup(GroupA, Participation.Whole, null, false)],
            [new CandidateStaff(DoctorX, StaffRole.Doctor, false)], sessionId: sessionId) with { RoomIsNewSelection = false };

    private static ScheduledSession Own(int id, PeriodSpan span) => Existing(id, span, RoomB01, [WholeA(GroupA)], [DoctorX]);

    [Theory]
    [InlineData(2, 3, 4)]   // 2 periods: P3-4 -> P4-5 (one forward, overlaps P4)
    [InlineData(2, 3, 2)]   // 2 periods: P3-4 -> P2-3 (one back, overlaps P3)
    [InlineData(3, 2, 3)]   // 3 periods: P2-4 -> P3-5
    [InlineData(3, 2, 1)]   // 3 periods: P2-4 -> P1-3
    [InlineData(3, 2, 4)]   // 3 periods: P2-4 -> P4-6 (shares only P4)
    [InlineData(2, 3, 3)]   // the original start: nothing changes
    public void Moving_into_a_range_that_overlaps_its_own_is_allowed(int count, int from, int to)
    {
        var schedule = Schedule(TermType.Fall, Own(1, Mon(from, count)));
        var e = ConflictEngine.Evaluate(Moving(1, Mon(to, count)), schedule);
        Assert.True(e.IsAllowed, string.Join("; ", e.Issues.Select(i => i.Message)));
        Assert.Empty(ConflictCodes(e));
    }

    [Theory]
    [InlineData(2, 3, 4)]
    [InlineData(3, 2, 3)]
    public void The_same_move_is_a_conflict_when_the_old_position_is_not_excluded(int count, int from, int to)
    {
        // Control: without the session's own id the old position is another session in the same room, group and with the same doctor.
        var schedule = Schedule(TermType.Fall, Own(1, Mon(from, count)));
        var e = ConflictEngine.Evaluate(Moving(1, Mon(to, count)) with { SessionId = null }, schedule);
        var codes = ConflictCodes(e).ToList();
        Assert.Contains(IssueCodes.RoomOverlap, codes);
        Assert.Contains(IssueCodes.GroupOverlap, codes);
        Assert.Contains(IssueCodes.StaffOverlap, codes);
    }

    [Fact]
    public void A_move_that_overlaps_its_own_range_is_still_rejected_by_another_session()
    {
        // Session 1 occupies P3-4; session 2 holds the same room, group and doctor at P5. Moving 1 to P4-5 is free of its
        // own old position but collides with session 2, and only with session 2.
        var schedule = Schedule(TermType.Fall, Own(1, Mon(3, 2)), Own(2, Mon(5)));
        var e = ConflictEngine.Evaluate(Moving(1, Mon(4, 2)), schedule);
        var codes = ConflictCodes(e).ToList();
        Assert.Contains(IssueCodes.RoomOverlap, codes);
        Assert.Contains(IssueCodes.GroupOverlap, codes);
        Assert.Contains(IssueCodes.StaffOverlap, codes);
        Assert.All(e.Issues.Where(i => i.Severity == IssueSeverity.Conflict), i => Assert.Equal([2], i.RelatedSessionIds));
    }

    [Fact]
    public void A_whole_level_session_moving_one_period_is_checked_against_other_cohort_sessions_only()
    {
        var own = CohortSession(1, Mon(3, 2), RoomB01, BusinessL3);
        var moving = Cohort(SessionType.Lecture, Mon(4, 2), RoomB01, BusinessL3) with { SessionId = 1, RoomIsNewSelection = false };

        Assert.True(ConflictEngine.Evaluate(moving, Schedule(TermType.Fall, own)).IsAllowed);

        var other = CohortSession(2, Mon(5, 2), RoomG03, BusinessL3);     // same cohort at P5-6: overlaps the new P4-5 at P5
        var e = ConflictEngine.Evaluate(moving, Schedule(TermType.Fall, own, other));
        Assert.Contains(IssueCodes.CohortOverlap, ConflictCodes(e));
        Assert.All(e.Issues.Where(i => i.Code == IssueCodes.CohortOverlap), i => Assert.Equal([2], i.RelatedSessionIds));
    }

    [Fact]
    public void A_session_cannot_be_moved_to_start_where_it_would_run_past_the_last_period()
    {
        var schedule = Schedule(TermType.Fall, Own(1, Mon(5, 2)));
        Assert.Contains(IssueCodes.PeriodOutOfDay, ConflictCodes(ConflictEngine.Evaluate(Moving(1, Mon(7, 2)), schedule)));
        Assert.Empty(ConflictCodes(ConflictEngine.Evaluate(Moving(1, Mon(6, 2)), schedule)));   // the last start that fits
    }

    [Fact]
    public void Week_preview_for_a_moving_session_offers_every_start_that_overlaps_its_own_range()
    {
        // 2-period session at P3-4, and another session in the same room, group and with the same doctor at P6.
        var schedule = Schedule(TermType.Fall, Own(1, Mon(3, 2)), Own(2, Mon(6)));
        var week = ConflictEngine.EvaluateWeek(Moving(1, Mon(3, 2)), schedule);

        SlotAvailability At(int start) => week.Single(s => s.Day == TeachingDay.Monday && s.StartPeriod == start);
        Assert.Equal(SlotStatus.Available, At(2).Status);    // overlaps P3
        Assert.Equal(SlotStatus.Available, At(3).Status);    // its own start
        Assert.Equal(SlotStatus.Available, At(4).Status);    // overlaps P4
        Assert.Equal(3, At(4).FreeRoomCount);                // its own room counts as free for it
        Assert.Equal(SlotStatus.Conflict, At(5).Status);     // P5-6 meets the other session at P6
        Assert.Equal(SlotStatus.Conflict, At(6).Status);
        Assert.DoesNotContain(week, s => s.Day == TeachingDay.Monday && s.StartPeriod == 7);   // a 2-period session cannot start at P7
        Assert.Equal(6 * 6, week.Count);
    }
}
