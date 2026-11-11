namespace CourseScheduling.Domain.Entities;

/// <summary>One teaching day a staff member is available on (R-STF-17). Keyed by (StaffMemberId, Day).</summary>
public class StaffAvailableDay
{
    public int StaffMemberId { get; set; }
    public TeachingDay Day { get; set; }
}
