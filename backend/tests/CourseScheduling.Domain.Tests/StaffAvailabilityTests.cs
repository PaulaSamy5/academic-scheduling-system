using CourseScheduling.Domain.Scheduling;

namespace CourseScheduling.Domain.Tests;

/// <summary>Teaching-day availability (R-STF-17, amended 2026-11-03; R-CF-11..14).</summary>
public class StaffAvailabilityTests
{
    private const int Year = 1;
    private const int GroupA = 10, GroupB = 11;
    private const int RoomB01 = 1, RoomG03 = 2;

    // Shaped like the real staff: part-time doctors with provisional days from the Fall PDFs, the two part-time TAs with
    // nothing set yet, full-time staff with nothing set, and people with confirmed days.
    private const int Ayat = 14, Hossam = 23, Safaa = 47, SaraRiad = 66, FullTimeDoctor = 300, FullTimeTa = 301;
    private const int ConfirmedDoctor = 400, ConfirmedTa = 401, FullTimeConfirmed = 402;

    private static readonly TeachingDay[] SundayTuesday = [TeachingDay.Sunday, TeachingDay.Tuesday];

    private static TermSchedule Schedule(params ScheduledSession[] sessions) => new()
    {
        TermType = TermType.Fall,
        AcademicYearId = Year,
        Sessions = sessions,
        Groups = new Dictionary<int, GroupFacts>
        {
            [GroupA] = new(GroupA, "Group A", Year, 60, false),
            [GroupB] = new(GroupB, "Group B", Year, 60, false),
        },
        Staff = new Dictionary<int, StaffFacts>
        {
            [Ayat] = new(Ayat, "Ayat", true, EmploymentType.PartTime, AvailabilityStatus.Provisional, [TeachingDay.Wednesday]),
            [Hossam] = new(Hossam, "Hossam Shehata", true, EmploymentType.PartTime, AvailabilityStatus.Provisional, [TeachingDay.Sunday, TeachingDay.Wednesday]),
            [Safaa] = new(Safaa, "Safaa", true, EmploymentType.PartTime),
            [SaraRiad] = new(SaraRiad, "Sara Riad", true, EmploymentType.PartTime),
            [FullTimeDoctor] = new(FullTimeDoctor, "Reham", true),
            [FullTimeTa] = new(FullTimeTa, "Gamal", true),
            [ConfirmedDoctor] = new(ConfirmedDoctor, "Tarek", true, EmploymentType.PartTime, AvailabilityStatus.Confirmed, SundayTuesday),
            [ConfirmedTa] = new(ConfirmedTa, "Sara Riad (confirmed)", true, EmploymentType.PartTime, AvailabilityStatus.Confirmed, SundayTuesday),
            [FullTimeConfirmed] = new(FullTimeConfirmed, "Saad Samir", true, EmploymentType.FullTime, AvailabilityStatus.Confirmed, [TeachingDay.Monday]),
        },
        Rooms = new Dictionary<int, RoomFacts>
        {
            [RoomB01] = new(RoomB01, "B01", RoomType.Lecture, true),
            [RoomG03] = new(RoomG03, "G03", RoomType.Lab, true),
        },
    };

    private static PeriodSpan On(TeachingDay day, int start = 1, int count = 1) => new(day, start, count);

    private static int RoomFor(SessionType type) => type == SessionType.Lab ? RoomG03 : RoomB01;

    private static StaffRole RoleFor(SessionType type) => type == SessionType.Lecture ? StaffRole.Doctor : StaffRole.TeachingAssistant;

    private static PlacementCandidate Candidate(SessionType type, TeachingDay day, int staffId, int? sessionId = null, TeachingDay? savedDay = null, bool staffIsNew = true) => new()
    {
        SessionId = sessionId,
        SessionType = type,
        IsOnline = false,
        Span = On(day),
        RoomId = RoomFor(type),
        Groups = [new CandidateGroup(GroupA, Participation.Whole, null, sessionId is null)],
        Staff = [new CandidateStaff(staffId, RoleFor(type), staffIsNew)],
        SavedDay = savedDay,
    };

    private static IReadOnlyList<SchedulingIssue> AvailabilityIssues(PlacementEvaluation e) =>
        e.Issues.Where(i => i.Code is IssueCodes.StaffAvailabilityNotSet or IssueCodes.StaffOutsideProvisionalDays
            or IssueCodes.StaffUnavailableDay or IssueCodes.StaffOutsideConfirmedDays).ToList();

    // ── Provisional days: evidence only, never a block ─────────────────────────────────────────────────────────────

    [Fact]
    public void Adjunct_doctor_on_a_provisional_day_is_allowed_without_a_warning()
    {
        var e = ConflictEngine.Evaluate(Candidate(SessionType.Lecture, TeachingDay.Wednesday, Ayat), Schedule());
        Assert.True(e.IsAllowed);
        Assert.Empty(AvailabilityIssues(e));
    }

    [Fact]
    public void Adjunct_doctor_outside_provisional_days_is_allowed_with_a_warning_that_says_provisional()
    {
        var e = ConflictEngine.Evaluate(Candidate(SessionType.Lecture, TeachingDay.Thursday, Hossam), Schedule());
        Assert.True(e.IsAllowed);
        var issue = Assert.Single(AvailabilityIssues(e));
        Assert.Equal(IssueSeverity.Warning, issue.Severity);
        Assert.Equal(IssueCodes.StaffOutsideProvisionalDays, issue.Code);
        Assert.Contains("provisional", issue.Message);
        Assert.Contains("not confirmed", issue.Message);
        Assert.Contains("Sunday and Wednesday", issue.Message);
        Assert.Contains("Thursday", issue.Message);
        Assert.DoesNotContain("available only", issue.Message);   // never worded as confirmed, exclusive availability
    }

    [Theory]
    [InlineData(SessionType.Tutorial)]
    [InlineData(SessionType.Lab)]
    public void Provisional_days_warn_for_tutorials_and_labs_too(SessionType type)
    {
        var schedule = Schedule();
        var staff = new Dictionary<int, StaffFacts>(schedule.Staff)
        {
            [Safaa] = new(Safaa, "Safaa", true, EmploymentType.PartTime, AvailabilityStatus.Provisional, [TeachingDay.Monday]),
        };
        var withDays = new TermSchedule { TermType = schedule.TermType, AcademicYearId = Year, Sessions = [], Groups = schedule.Groups, Staff = staff, Rooms = schedule.Rooms };

        var inside = ConflictEngine.Evaluate(Candidate(type, TeachingDay.Monday, Safaa), withDays);
        Assert.True(inside.IsAllowed);
        Assert.Empty(AvailabilityIssues(inside));

        var outside = ConflictEngine.Evaluate(Candidate(type, TeachingDay.Saturday, Safaa), withDays);
        Assert.True(outside.IsAllowed);
        Assert.Equal(IssueCodes.StaffOutsideProvisionalDays, Assert.Single(AvailabilityIssues(outside)).Code);
    }

    // ── Nothing set ────────────────────────────────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(Safaa, SessionType.Tutorial)]
    [InlineData(Safaa, SessionType.Lab)]
    [InlineData(SaraRiad, SessionType.Tutorial)]
    [InlineData(SaraRiad, SessionType.Lab)]
    public void Part_time_tas_with_no_days_get_a_not_set_warning_but_are_allowed(int ta, SessionType type)
    {
        var e = ConflictEngine.Evaluate(Candidate(type, TeachingDay.Thursday, ta), Schedule());
        Assert.True(e.IsAllowed);
        var issue = Assert.Single(AvailabilityIssues(e));
        Assert.Equal(IssueSeverity.Warning, issue.Severity);
        Assert.Equal(IssueCodes.StaffAvailabilityNotSet, issue.Code);
        Assert.Contains("no available days set", issue.Message);
    }

    [Fact]
    public void A_part_time_doctor_with_no_days_gets_a_not_set_warning()
    {
        var schedule = Schedule();
        var staff = new Dictionary<int, StaffFacts>(schedule.Staff) { [Ayat] = new(Ayat, "Ayat", true, EmploymentType.PartTime) };
        var notSet = new TermSchedule { TermType = schedule.TermType, AcademicYearId = Year, Sessions = [], Groups = schedule.Groups, Staff = staff, Rooms = schedule.Rooms };
        var e = ConflictEngine.Evaluate(Candidate(SessionType.Lecture, TeachingDay.Saturday, Ayat), notSet);
        Assert.True(e.IsAllowed);
        Assert.Equal(IssueCodes.StaffAvailabilityNotSet, Assert.Single(AvailabilityIssues(e)).Code);
    }

    [Theory]
    [InlineData(FullTimeDoctor, SessionType.Lecture)]
    [InlineData(FullTimeTa, SessionType.Tutorial)]
    [InlineData(FullTimeTa, SessionType.Lab)]
    public void Full_time_staff_with_no_days_are_unrestricted_and_get_no_warning(int staffId, SessionType type)
    {
        foreach (var day in SchedulingRules.Days)
        {
            var e = ConflictEngine.Evaluate(Candidate(type, day, staffId), Schedule());
            Assert.True(e.IsAllowed);
            Assert.Empty(AvailabilityIssues(e));
        }
    }

    [Fact]
    public void A_session_with_staff_tba_skips_availability()
    {
        var c = Candidate(SessionType.Lecture, TeachingDay.Thursday, Ayat) with { Staff = [] };
        Assert.Empty(AvailabilityIssues(ConflictEngine.Evaluate(c, Schedule())));
    }

    // ── Confirmed days: a new placement outside them is rejected ───────────────────────────────────────────────────

    [Theory]
    [InlineData(SessionType.Lecture, ConfirmedDoctor)]
    [InlineData(SessionType.Tutorial, ConfirmedTa)]
    [InlineData(SessionType.Lab, ConfirmedTa)]
    public void Confirmed_days_reject_a_new_session_on_another_day_for_every_type(SessionType type, int staffId)
    {
        var ok = ConflictEngine.Evaluate(Candidate(type, TeachingDay.Tuesday, staffId), Schedule());
        Assert.True(ok.IsAllowed);
        Assert.Empty(AvailabilityIssues(ok));

        var e = ConflictEngine.Evaluate(Candidate(type, TeachingDay.Thursday, staffId), Schedule());
        Assert.False(e.IsAllowed);
        var issue = Assert.Single(AvailabilityIssues(e));
        Assert.Equal(IssueSeverity.Conflict, issue.Severity);
        Assert.Equal(IssueCodes.StaffUnavailableDay, issue.Code);
        Assert.EndsWith("is available only on Sunday and Tuesday. This session cannot be scheduled on Thursday.", issue.Message);
    }

    [Fact]
    public void A_full_time_person_with_confirmed_days_is_restricted_too()
    {
        var e = ConflictEngine.Evaluate(Candidate(SessionType.Lecture, TeachingDay.Sunday, FullTimeConfirmed), Schedule());
        Assert.False(e.IsAllowed);
        Assert.Equal(IssueCodes.StaffUnavailableDay, Assert.Single(AvailabilityIssues(e)).Code);
    }

    [Fact]
    public void Moving_an_existing_session_onto_an_unavailable_confirmed_day_is_rejected()
    {
        var e = ConflictEngine.Evaluate(Candidate(SessionType.Lecture, TeachingDay.Thursday, ConfirmedDoctor, sessionId: 5, savedDay: TeachingDay.Sunday, staffIsNew: false), Schedule());
        Assert.False(e.IsAllowed);
        Assert.Equal(IssueCodes.StaffUnavailableDay, Assert.Single(AvailabilityIssues(e)).Code);
    }

    [Fact]
    public void Adding_a_confirmed_person_to_a_saved_session_on_a_day_they_are_not_available_is_rejected()
    {
        var e = ConflictEngine.Evaluate(Candidate(SessionType.Lecture, TeachingDay.Thursday, ConfirmedDoctor, sessionId: 5, savedDay: TeachingDay.Thursday, staffIsNew: true), Schedule());
        Assert.False(e.IsAllowed);
    }

    // ── Existing sessions: a warning badge only, never moved or rejected ───────────────────────────────────────────

    [Fact]
    public void A_saved_session_outside_confirmed_days_only_gets_a_warning()
    {
        var e = ConflictEngine.Evaluate(Candidate(SessionType.Lecture, TeachingDay.Thursday, ConfirmedDoctor, sessionId: 5, savedDay: TeachingDay.Thursday, staffIsNew: false), Schedule());
        Assert.True(e.IsAllowed);
        var issue = Assert.Single(AvailabilityIssues(e));
        Assert.Equal(IssueSeverity.Warning, issue.Severity);
        Assert.Equal(IssueCodes.StaffOutsideConfirmedDays, issue.Code);
        Assert.Contains("kept as it is", issue.Message);
    }

    [Fact]
    public void A_saved_session_outside_provisional_days_only_gets_a_warning()
    {
        var e = ConflictEngine.Evaluate(Candidate(SessionType.Lecture, TeachingDay.Monday, Ayat, sessionId: 6, savedDay: TeachingDay.Monday, staffIsNew: false), Schedule());
        Assert.True(e.IsAllowed);
        Assert.Equal(IssueCodes.StaffOutsideProvisionalDays, Assert.Single(AvailabilityIssues(e)).Code);
    }

    [Fact]
    public void A_saved_session_of_a_part_time_ta_with_no_days_only_gets_a_warning()
    {
        var e = ConflictEngine.Evaluate(Candidate(SessionType.Lab, TeachingDay.Monday, SaraRiad, sessionId: 7, savedDay: TeachingDay.Monday, staffIsNew: false), Schedule());
        Assert.True(e.IsAllowed);
        Assert.Equal(IssueCodes.StaffAvailabilityNotSet, Assert.Single(AvailabilityIssues(e)).Code);
    }

    // ── Drag-and-drop: the week preview colours unavailable days ───────────────────────────────────────────────────

    [Fact]
    public void Week_preview_marks_days_outside_provisional_days_as_warning_not_conflict()
    {
        var week = ConflictEngine.EvaluateWeek(Candidate(SessionType.Lecture, TeachingDay.Saturday, Ayat) with { RoomId = null }, Schedule());
        Assert.All(week.Where(s => s.Day == TeachingDay.Wednesday), s => Assert.Equal(SlotStatus.Available, s.Status));
        Assert.All(week.Where(s => s.Day != TeachingDay.Wednesday), s =>
        {
            Assert.Equal(SlotStatus.Warning, s.Status);
            Assert.Contains(s.Issues, i => i.Code == IssueCodes.StaffOutsideProvisionalDays);
        });
    }

    [Fact]
    public void Week_preview_marks_days_outside_confirmed_days_as_conflict()
    {
        var week = ConflictEngine.EvaluateWeek(Candidate(SessionType.Lecture, TeachingDay.Saturday, ConfirmedDoctor) with { RoomId = null }, Schedule());
        Assert.All(week.Where(s => s.Day is TeachingDay.Sunday or TeachingDay.Tuesday), s => Assert.Equal(SlotStatus.Available, s.Status));
        Assert.All(week.Where(s => s.Day is not (TeachingDay.Sunday or TeachingDay.Tuesday)), s => Assert.Equal(SlotStatus.Conflict, s.Status));
    }

    [Fact]
    public void Dragging_a_saved_session_previews_its_own_day_as_allowed_and_other_unavailable_days_as_conflict()
    {
        // The saved session sits on Thursday, outside confirmed Sunday/Tuesday (e.g. kept from before the days were confirmed).
        var template = Candidate(SessionType.Lecture, TeachingDay.Thursday, ConfirmedDoctor, sessionId: 5, savedDay: TeachingDay.Thursday, staffIsNew: false) with { RoomId = null };
        var week = ConflictEngine.EvaluateWeek(template, Schedule());
        Assert.All(week.Where(s => s.Day == TeachingDay.Thursday), s => Assert.Equal(SlotStatus.Warning, s.Status));
        Assert.All(week.Where(s => s.Day is TeachingDay.Monday or TeachingDay.Wednesday or TeachingDay.Saturday), s => Assert.Equal(SlotStatus.Conflict, s.Status));
    }

    // ── Existing rules are unaffected ──────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Staff_overlap_is_still_reported_alongside_availability()
    {
        var busy = new ScheduledSession(9, "COS 421 Lecture", On(TeachingDay.Wednesday), RoomG03, [new GroupAttendance(GroupB, Participation.Whole, null)], [Ayat]);
        var e = ConflictEngine.Evaluate(Candidate(SessionType.Lecture, TeachingDay.Wednesday, Ayat), Schedule(busy));
        Assert.False(e.IsAllowed);
        Assert.Contains(e.Issues, i => i.Code == IssueCodes.StaffOverlap);
        Assert.Empty(AvailabilityIssues(e));
    }

    [Fact]
    public void Each_assigned_person_is_checked_on_their_own()
    {
        var c = Candidate(SessionType.Lecture, TeachingDay.Wednesday, Ayat) with
        {
            Staff = [new CandidateStaff(Ayat, StaffRole.Doctor), new CandidateStaff(Hossam, StaffRole.Doctor), new CandidateStaff(FullTimeDoctor, StaffRole.Doctor)],
        };
        Assert.Empty(AvailabilityIssues(ConflictEngine.Evaluate(c, Schedule())));      // Wednesday suits Ayat and Hossam

        var thursday = c with { Span = On(TeachingDay.Thursday) };
        var issues = AvailabilityIssues(ConflictEngine.Evaluate(thursday, Schedule()));
        Assert.Equal(2, issues.Count);                                                    // Ayat and Hossam, not the full-time doctor
        Assert.All(issues, i => Assert.Equal(IssueCodes.StaffOutsideProvisionalDays, i.Code));
    }

    // ── Saving availability ────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Validate_requires_days_for_provisional_and_confirmed_and_none_for_not_set()
    {
        Assert.Null(StaffAvailability.Validate(AvailabilityStatus.NotSet, []));
        Assert.Null(StaffAvailability.Validate(AvailabilityStatus.Provisional, [TeachingDay.Wednesday]));
        Assert.Null(StaffAvailability.Validate(AvailabilityStatus.Confirmed, SundayTuesday));
        Assert.NotNull(StaffAvailability.Validate(AvailabilityStatus.NotSet, [TeachingDay.Monday]));
        Assert.NotNull(StaffAvailability.Validate(AvailabilityStatus.Provisional, []));
        Assert.NotNull(StaffAvailability.Validate(AvailabilityStatus.Confirmed, []));
        Assert.NotNull(StaffAvailability.Validate((AvailabilityStatus)9, [TeachingDay.Monday]));
        Assert.NotNull(StaffAvailability.Validate(AvailabilityStatus.Provisional, [(TeachingDay)6]));   // Friday is not a teaching day
    }

    [Fact]
    public void Day_lists_read_naturally_and_in_week_order()
    {
        Assert.Equal("Wednesday", StaffAvailability.DayList([TeachingDay.Wednesday]));
        Assert.Equal("Sunday and Tuesday", StaffAvailability.DayList([TeachingDay.Tuesday, TeachingDay.Sunday]));
        Assert.Equal("Saturday, Sunday and Thursday", StaffAvailability.DayList([TeachingDay.Thursday, TeachingDay.Saturday, TeachingDay.Sunday, TeachingDay.Saturday]));
    }
}
