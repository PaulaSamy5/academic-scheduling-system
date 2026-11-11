namespace CourseScheduling.Domain;

/// <summary>Teaching days, Saturday through Thursday (R-TIME-01).</summary>
public enum TeachingDay
{
    Saturday = 0,
    Sunday = 1,
    Monday = 2,
    Tuesday = 3,
    Wednesday = 4,
    Thursday = 5,
}

/// <summary>Academic terms (R-TERM-01). Summer belongs to the same academic year as Spring (R-TERM-02).</summary>
public enum TermType
{
    Fall = 0,
    Spring = 1,
    Summer = 2,
}

/// <summary>The only session types (R-SES-06).</summary>
public enum SessionType
{
    Lecture = 0,
    Tutorial = 1,
    Lab = 2,
}

/// <summary>Physical room types (R-ROOM-02). There are no online rooms (R-ROOM-05).</summary>
public enum RoomType
{
    Lecture = 0,
    Lab = 1,
}

/// <summary>
/// Where a Session's room stands (R-ROOM-07, R-ROOM-08). Tba = deliberately not assigned yet: there is no room record, and
/// none is invented. NeedsReview = a provisional room is stored but not confirmed; the UI shows a "Review room assignment" marker.
/// </summary>
public enum RoomAssignment
{
    Confirmed = 0,
    Tba = 1,
    NeedsReview = 2,
}

/// <summary>Staff types (R-STF-01).</summary>
public enum StaffRole
{
    Doctor = 0,
    TeachingAssistant = 1,
}

/// <summary>How a staff member is employed. Part-time covers seconded staff (منتدب).</summary>
public enum EmploymentType
{
    FullTime = 0,
    PartTime = 1,
}

/// <summary>
/// How far a staff member's teaching days are known (R-STF-17, amended 2026-11-03). NotSet = no days recorded. Provisional =
/// days taken from evidence such as the published timetable, not confirmed with the person: a session outside them is only
/// warned about. Confirmed = days agreed with the person: a new session outside them is rejected.
/// </summary>
public enum AvailabilityStatus
{
    NotSet = 0,
    Provisional = 1,
    Confirmed = 2,
}

/// <summary>How a Group attends a Session: the whole Group, or a temporary split (part) of it (R-SPL-01).</summary>
public enum Participation
{
    Whole = 0,
    Part = 1,
}
