namespace CourseScheduling.Domain.Scheduling;

/// <summary>
/// Deterministic, rule-based conflict engine (R-NOAI-01). It is pure: it reads a snapshot of one Term's
/// timetable and never touches the database, so every rule in REQUIREMENTS.md §12 can be unit-tested.
/// </summary>
public static class ConflictEngine
{
    public static PlacementEvaluation Evaluate(
        PlacementCandidate candidate,
        TermSchedule schedule,
        EvaluationMode mode = EvaluationMode.Final)
    {
        var issues = new List<SchedulingIssue>();
        var overlapping = schedule.Sessions
            .Where(s => s.SessionId != candidate.SessionId && s.Span.Overlaps(candidate.Span))
            .ToList();

        CheckSpan(candidate, schedule.TermType, issues);
        CheckComponent(candidate, issues);
        CheckGroups(candidate, schedule, overlapping, issues);
        var availableRooms = FreeRooms(schedule, overlapping);
        CheckRoom(candidate, schedule, overlapping, availableRooms, mode, issues);
        CheckStaff(candidate, schedule, overlapping, issues);

        return new PlacementEvaluation(issues, availableRooms);
    }

    /// <summary>
    /// Rates every possible start period in the week for a Session that has not been placed yet. Used to colour the
    /// timetable as Available / Warning / Conflict while a Card is being dragged.
    /// </summary>
    public static IReadOnlyList<SlotAvailability> EvaluateWeek(PlacementCandidate template, TermSchedule schedule)
    {
        var result = new List<SlotAvailability>();
        var length = Math.Max(1, template.Span.PeriodCount);
        foreach (var day in SchedulingRules.Days)
        {
            for (var start = 1; start + length - 1 <= SchedulingRules.PeriodsPerDay; start++)
            {
                var candidate = template with { Span = new PeriodSpan(day, start, length), RoomId = null };
                var evaluation = Evaluate(candidate, schedule, EvaluationMode.SlotPreview);
                var status = !evaluation.IsAllowed
                    ? SlotStatus.Conflict
                    : evaluation.Issues.Any(i => i.Severity == IssueSeverity.Warning) ? SlotStatus.Warning : SlotStatus.Available;
                result.Add(new SlotAvailability(
                    day,
                    start,
                    status,
                    candidate.IsOnline ? 0 : evaluation.AvailableRooms.Count,
                    evaluation.Issues.Where(i => i.Severity != IssueSeverity.Info).ToList()));
            }
        }

        return result;
    }

    /// <summary>Active rooms not used by any overlapping Session (R-ROOM-06).</summary>
    public static IReadOnlyList<RoomFacts> FreeRooms(TermSchedule schedule, IReadOnlyCollection<ScheduledSession> overlapping)
    {
        var used = overlapping.Where(s => s.RoomId.HasValue).Select(s => s.RoomId!.Value).ToHashSet();
        return schedule.Rooms.Values
            .Where(r => r.IsActive && !used.Contains(r.RoomId))
            .OrderBy(r => r.Type)
            .ThenBy(r => r.Code, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// R-CRS-08: a new session must be of a type the course has among its teaching components. A saved session of a type the
    /// course has since dropped is kept as it is and only noted (Info); nothing is rejected or rewritten.
    /// </summary>
    private static void CheckComponent(PlacementCandidate candidate, List<SchedulingIssue> issues)
    {
        if (candidate.TypeIsOffered)
        {
            return;
        }

        var plural = CourseComponents.PluralName(candidate.SessionType);
        issues.Add(candidate.TypeIsNew
            ? Conflict(IssueCodes.ComponentNotOffered, "R-CRS-08",
                $"This course has no {plural}. Add {CourseComponents.Label(candidate.SessionType)} to its Teaching components (Courses & teaching → Course catalogue) before scheduling one.")
            : new SchedulingIssue(IssueSeverity.Info, IssueCodes.ComponentNotOffered, "R-CRS-08",
                $"This course no longer has {plural}. This session was scheduled earlier and is kept as it is.", []));
    }

    private static void CheckSpan(PlacementCandidate candidate, TermType termType, List<SchedulingIssue> issues)
    {
        var span = candidate.Span;
        var max = SchedulingRules.MaxPeriodsPerSession(termType);

        if (span.PeriodCount < 1 || span.PeriodCount > max)
        {
            issues.Add(Conflict(IssueCodes.SessionTooLong, "R-CF-07",
                $"A {termType} session can last 1 to {max} periods; this one is {span.PeriodCount}."));
        }

        // R-SES-12: labs are 100 min, tutorials 50 min, lectures as set on the course. A new or changed length that breaks
        // it is refused; an existing session that predates the rule only gets an Info note (and is never rewritten).
        if (candidate.ExpectedPeriods is { } expected && span.PeriodCount != expected)
        {
            var subject = candidate.SessionType switch
            {
                SessionType.Lab => "Labs are always",
                SessionType.Tutorial => "Tutorials are always",
                _ => "Lectures of this course are",
            };
            var message = $"{subject} {SchedulingRules.MinutesFor(expected)} minutes ({expected} period{(expected == 1 ? "" : "s")}); " +
                          $"this one is {SchedulingRules.MinutesFor(span.PeriodCount)} minutes ({span.PeriodCount}).";
            issues.Add(candidate.DurationIsNew
                ? Conflict(IssueCodes.WrongDuration, "R-SES-12", message)
                : new SchedulingIssue(IssueSeverity.Info, IssueCodes.WrongDuration, "R-SES-12", message, []));
        }

        if (span.StartPeriod < 1 || span.EndPeriod > SchedulingRules.PeriodsPerDay)
        {
            issues.Add(Conflict(IssueCodes.PeriodOutOfDay, "R-TIME-04",
                $"The session must fit within periods 1–{SchedulingRules.PeriodsPerDay} of one day."));
        }
    }

    /// <summary>Two cohorts clash when any audience of one overlaps any audience of the other. Unknown (empty) audiences never clash.</summary>
    private static bool CohortsOverlap(IReadOnlyList<AudienceScope> a, IReadOnlyList<AudienceScope>? b) =>
        b is { Count: > 0 } && a.Any(x => b.Any(y => AudienceOverlap.Overlaps(x, y)));

    private static void CheckGroups(
        PlacementCandidate candidate,
        TermSchedule schedule,
        List<ScheduledSession> overlapping,
        List<SchedulingIssue> issues)
    {
        if (candidate.Groups.Count == 0)
        {
            // R-SES-11 (amended 2026-10-15): any session may be placed before groups exist, so a Level that is not divided
            // into groups can be scheduled as one cohort. With no Groups, the course's whole audience is that cohort: it
            // is checked against other sessions that also have no groups for an overlapping audience (same strict
            // overlap rule as course audiences, so two different Departments stay separate). It cannot be checked
            // against individual groups until groups are assigned. Room, doctor and TA rules apply in full as always.
            foreach (var other in overlapping.Where(o => o.Groups.Count == 0 && CohortsOverlap(candidate.Cohorts, o.Cohorts)))
            {
                issues.Add(Conflict(IssueCodes.CohortOverlap, "R-GC-02",
                    $"{other.Title} already meets the same level audience at {other.Span}: one cohort can't attend two sessions at once.",
                    other.SessionId));
            }

            // Info, not Warning: it applies to every slot, so a Warning would paint the whole availability grid amber.
            issues.Add(new SchedulingIssue(IssueSeverity.Info, IssueCodes.GroupsNotAssigned, "R-SES-11",
                candidate.Cohorts.Count == 0
                    ? "No groups and no audience set yet: clashes with other sessions can't be checked. Set the course audience."
                    : "No groups yet: checked as one cohort against other whole-level sessions, not against individual groups.",
                []));
            return;
        }

        foreach (var duplicate in candidate.Groups.GroupBy(g => g.GroupId).Where(g => g.Count() > 1))
        {
            issues.Add(Conflict(IssueCodes.DuplicateGroup, "R-SES-08",
                $"{GroupName(schedule, duplicate.Key)} is listed more than once."));
        }

        foreach (var group in candidate.Groups.DistinctBy(g => g.GroupId))
        {
            if (!schedule.Groups.TryGetValue(group.GroupId, out var facts))
            {
                issues.Add(Conflict(IssueCodes.UnknownGroup, "R-GRP-04", $"Group #{group.GroupId} does not exist."));
                continue;
            }

            if (facts.AcademicYearId != schedule.AcademicYearId)
            {
                issues.Add(Conflict(IssueCodes.GroupWrongYear, "R-GRP-13",
                    $"{facts.DisplayName} belongs to a different academic year than this term."));
            }

            if (facts.Level is { } groupLevel && !SchedulingRules.IsLevelAllowedInTerm(groupLevel, schedule.TermType))
            {
                issues.Add(Conflict(IssueCodes.GroupWrongTerm, "R-ACAD-08",
                    $"{facts.DisplayName} is a Newcomers group and can only be scheduled in the Spring term."));
            }

            if (facts.IsArchived && group.IsNewAssignment)
            {
                issues.Add(Conflict(IssueCodes.GroupArchived, "R-GRP-11", $"{facts.DisplayName} is archived and cannot be scheduled."));
            }

            if (group.Participation == Participation.Part && group.PartStudentCount is <= 0)
            {
                issues.Add(Conflict(IssueCodes.InvalidPartCount, "R-SPL-05",
                    $"The number of students from {facts.DisplayName} must be greater than zero."));
            }

            CheckGroupOverlap(candidate, group, facts, overlapping, issues);
        }
    }

    private static void CheckGroupOverlap(
        PlacementCandidate candidate,
        CandidateGroup group,
        GroupFacts facts,
        List<ScheduledSession> overlapping,
        List<SchedulingIssue> issues)
    {
        var clashes = overlapping
            .SelectMany(s => s.Groups.Where(g => g.GroupId == group.GroupId).Select(g => (Session: s, Attendance: g)))
            .ToList();
        if (clashes.Count == 0)
        {
            if (group.Participation == Participation.Part)
            {
                // A single split can still be larger than its whole group.
                CheckSplitCapacity(candidate, group, facts, [], issues);
            }

            return;
        }

        if (group.Participation == Participation.Whole)
        {
            // R-GC-01 (whole vs whole) and R-GC-02 (whole vs any split of the same group).
            foreach (var (session, attendance) in clashes)
            {
                var rule = attendance.Participation == Participation.Whole ? "R-GC-01" : "R-GC-02";
                var what = attendance.Participation == Participation.Whole
                    ? $"{facts.DisplayName} already has {session.Title} ({session.Span})."
                    : $"Part of {facts.DisplayName}{LabelSuffix(attendance.SplitLabel)} already has {session.Title} ({session.Span}), so the whole group is not free.";
                issues.Add(Conflict(IssueCodes.GroupOverlap, rule, what, session.SessionId));
            }

            return;
        }

        // The candidate is a split (Part) of the group.
        var wholeClashes = clashes.Where(c => c.Attendance.Participation == Participation.Whole).ToList();
        foreach (var (session, _) in wholeClashes)
        {
            issues.Add(Conflict(IssueCodes.GroupOverlap, "R-GC-02",
                $"{facts.DisplayName} attends {session.Title} ({session.Span}) as a whole group, so a split of it cannot be scheduled then.",
                session.SessionId));
        }

        if (wholeClashes.Count == 0)
        {
            // R-GC-03: different splits may overlap, subject to split capacity (R-GC-04).
            CheckSplitCapacity(candidate, group, facts, clashes, issues);
        }
    }

    /// <summary>
    /// R-GC-04 / R-GC-07: overlapping splits of the same parent group must not add up to more students than the
    /// group has. The check runs per period, because two splits can each overlap the candidate without overlapping
    /// each other.
    /// </summary>
    private static void CheckSplitCapacity(
        PlacementCandidate candidate,
        CandidateGroup group,
        GroupFacts facts,
        List<(ScheduledSession Session, GroupAttendance Attendance)> overlappingParts,
        List<SchedulingIssue> issues)
    {
        var related = overlappingParts.Select(p => p.Session.SessionId).Distinct().ToList();
        var countsKnown = facts.StudentCount.HasValue
            && group.PartStudentCount.HasValue
            && overlappingParts.All(p => p.Attendance.PartStudentCount.HasValue);

        if (!countsKnown)
        {
            // Only warn when there is actually something to compare against (R-GC-07).
            if (overlappingParts.Count > 0)
            {
                issues.Add(new SchedulingIssue(IssueSeverity.Warning, IssueCodes.SplitCapacityUnverified, "R-GC-07",
                    $"Student count is missing for {facts.DisplayName} or one of its splits, so the split capacity could not be verified.",
                    related));
            }

            return;
        }

        var worstPeriod = 0;
        var worstTotal = 0;
        for (var period = candidate.Span.StartPeriod; period <= candidate.Span.EndPeriod; period++)
        {
            var total = group.PartStudentCount!.Value + overlappingParts
                .Where(p => p.Session.Span.Covers(period))
                .Sum(p => p.Attendance.PartStudentCount!.Value);
            if (total > worstTotal)
            {
                worstTotal = total;
                worstPeriod = period;
            }
        }

        if (worstTotal > facts.StudentCount!.Value)
        {
            issues.Add(Conflict(IssueCodes.SplitCapacityExceeded, "R-GC-04",
                $"Splits of {facts.DisplayName} at {candidate.Span.Day} P{worstPeriod} would total {worstTotal} students, more than the group's {facts.StudentCount} students.",
                related.ToArray()));
        }
    }

    private static void CheckRoom(
        PlacementCandidate candidate,
        TermSchedule schedule,
        List<ScheduledSession> overlapping,
        IReadOnlyList<RoomFacts> availableRooms,
        EvaluationMode mode,
        List<SchedulingIssue> issues)
    {
        if (candidate.IsOnline)
        {
            if (candidate.RoomId.HasValue)
            {
                issues.Add(Conflict(IssueCodes.OnlineWithRoom, "R-SES-09", "An online session has no room. Remove the room or make the session in-person."));
            }

            return;
        }

        if (candidate.RoomStatus == RoomAssignment.Tba)
        {
            // R-ROOM-07: a session may be saved with its room still to be decided. No room record stands in for it.
            issues.Add(candidate.RoomId.HasValue
                ? Conflict(IssueCodes.RoomTbaWithRoom, "R-ROOM-07", "The room is marked TBA, so no room can be chosen. Clear the room or turn TBA off.")
                : new SchedulingIssue(IssueSeverity.Info, IssueCodes.RoomPending, "R-ROOM-07", "Room not assigned yet (TBA).", []));
            return;
        }

        if (!candidate.RoomId.HasValue)
        {
            if (mode == EvaluationMode.SlotPreview)
            {
                if (availableRooms.Count == 0)
                {
                    issues.Add(Conflict(IssueCodes.NoRoomAvailable, "R-ROOM-06", "Every room is occupied at this time."));
                }
            }
            else
            {
                issues.Add(Conflict(IssueCodes.RoomRequired, "R-ROOM-06", "Choose one of the available rooms, or mark the session as online."));
            }

            return;
        }

        if (!schedule.Rooms.TryGetValue(candidate.RoomId.Value, out var room))
        {
            issues.Add(Conflict(IssueCodes.UnknownRoom, "R-ROOM-01", $"Room #{candidate.RoomId} does not exist."));
            return;
        }

        if (!room.IsActive && candidate.RoomIsNewSelection)
        {
            issues.Add(Conflict(IssueCodes.RoomInactive, "R-ROOM-01", $"Room {room.Code} is inactive and cannot be selected."));
        }

        foreach (var session in overlapping.Where(s => s.RoomId == room.RoomId))
        {
            issues.Add(Conflict(IssueCodes.RoomOverlap, "R-CF-01",
                $"Room {room.Code} is already used by {session.Title} ({session.Span}).", session.SessionId));
        }

        if (candidate.RoomStatus == RoomAssignment.NeedsReview)
        {
            issues.Add(new SchedulingIssue(IssueSeverity.Info, IssueCodes.RoomUnderReview, "R-ROOM-08",
                $"Room {room.Code} is provisional and still needs to be reviewed.", []));
        }
    }

    private static void CheckStaff(
        PlacementCandidate candidate,
        TermSchedule schedule,
        List<ScheduledSession> overlapping,
        List<SchedulingIssue> issues)
    {
        if (candidate.Staff.Count == 0)
        {
            // R-STF-12 / R-CF-08: TBA is allowed; staff checks are skipped.
            issues.Add(new SchedulingIssue(IssueSeverity.Info, IssueCodes.StaffPending, "R-STF-12", "Teaching staff not assigned yet (TBA).", []));
            return;
        }

        foreach (var duplicate in candidate.Staff.GroupBy(s => s.StaffId).Where(g => g.Count() > 1))
        {
            issues.Add(Conflict(IssueCodes.DuplicateStaff, "R-STF-11", $"{StaffName(schedule, duplicate.Key)} is listed more than once."));
        }

        foreach (var staff in candidate.Staff.DistinctBy(s => s.StaffId))
        {
            if (!schedule.Staff.TryGetValue(staff.StaffId, out var facts))
            {
                issues.Add(Conflict(IssueCodes.UnknownStaff, "R-STF-03", $"Staff member #{staff.StaffId} does not exist."));
                continue;
            }

            if (!SchedulingRules.CanTeach(staff.Role, candidate.SessionType))
            {
                var allowed = staff.Role == StaffRole.Doctor ? "Lectures" : "Tutorials and Labs";
                issues.Add(Conflict(IssueCodes.StaffRoleNotAllowed, "R-CF-05",
                    $"{facts.Name} is a {RoleName(staff.Role)} and can only teach {allowed}, not a {candidate.SessionType}."));
            }

            if (!facts.IsActive)
            {
                issues.Add(staff.IsNewAssignment
                    ? Conflict(IssueCodes.StaffInactive, "R-CF-04", $"{facts.Name} is inactive and cannot be assigned.")
                    : new SchedulingIssue(IssueSeverity.Warning, IssueCodes.StaffInactiveAssigned, "R-CF-09",
                        $"{facts.Name} is inactive but still assigned to this session.", []));
            }

            CheckAvailability(candidate, staff, facts, issues);

            foreach (var session in overlapping.Where(s => s.StaffIds.Contains(staff.StaffId)))
            {
                issues.Add(Conflict(IssueCodes.StaffOverlap, "R-CF-02",
                    $"{facts.Name} already teaches {session.Title} ({session.Span}).", session.SessionId));
            }
        }
    }

    /// <summary>
    /// Teaching-day availability (R-STF-17, amended 2026-11-03), the same for Lectures, Tutorials and Labs:
    ///  - Provisional days: outside them is a Warning, never a block, because the days are evidence, not confirmed limits.
    ///  - Confirmed days: outside them is a Conflict for a new session, a moved session or a newly assigned person; a saved
    ///    session that stays where it is only gets a Warning (it is never moved or rejected after the fact).
    ///  - No days: a Warning for part-time (adjunct) staff, so the missing configuration is noticed; nothing for full-time staff.
    /// </summary>
    private static void CheckAvailability(PlacementCandidate candidate, CandidateStaff staff, StaffFacts facts, List<SchedulingIssue> issues)
    {
        var day = candidate.Span.Day;
        var days = facts.AvailableDays ?? [];
        if (facts.Availability == AvailabilityStatus.NotSet || days.Count == 0)
        {
            if (facts.Employment == EmploymentType.PartTime)
            {
                issues.Add(new SchedulingIssue(IssueSeverity.Warning, IssueCodes.StaffAvailabilityNotSet, "R-CF-14",
                    $"{facts.Name} is part-time (adjunct) and has no available days set yet. Set them on the Staff page so sessions can be checked against them.", []));
            }

            return;
        }

        if (days.Contains(day))
        {
            return;
        }

        var list = StaffAvailability.DayList(days);
        if (facts.Availability == AvailabilityStatus.Provisional)
        {
            issues.Add(new SchedulingIssue(IssueSeverity.Warning, IssueCodes.StaffOutsideProvisionalDays, "R-CF-12",
                $"{facts.Name}'s availability is provisional: {list}, taken from the published timetable and not confirmed. This session is on {day}; please confirm {facts.Name} can teach on {day}.", []));
            return;
        }

        var isNewPlacement = candidate.SavedDay != day || staff.IsNewAssignment;
        issues.Add(isNewPlacement
            ? Conflict(IssueCodes.StaffUnavailableDay, "R-CF-11",
                $"{facts.Name} is available only on {list}. This session cannot be scheduled on {day}.")
            : new SchedulingIssue(IssueSeverity.Warning, IssueCodes.StaffOutsideConfirmedDays, "R-CF-13",
                $"{facts.Name} is available only on {list}, but this saved session is on {day}. It is kept as it is; move it or update the availability.", []));
    }

    private static SchedulingIssue Conflict(string code, string ruleId, string message, params int[] related) =>
        new(IssueSeverity.Conflict, code, ruleId, message, related);

    private static string GroupName(TermSchedule schedule, int groupId) =>
        schedule.Groups.TryGetValue(groupId, out var g) ? g.DisplayName : $"Group #{groupId}";

    private static string StaffName(TermSchedule schedule, int staffId) =>
        schedule.Staff.TryGetValue(staffId, out var s) ? s.Name : $"Staff #{staffId}";

    private static string RoleName(StaffRole role) => role == StaffRole.Doctor ? "Doctor" : "Teaching Assistant";

    private static string LabelSuffix(string? label) => string.IsNullOrWhiteSpace(label) ? string.Empty : $" ({label})";
}
