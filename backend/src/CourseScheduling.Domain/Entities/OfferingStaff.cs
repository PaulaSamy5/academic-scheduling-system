namespace CourseScheduling.Domain.Entities;

/// <summary>
/// A staff member assigned to a Course Offering for its term (R-STF-08). RoleAtAssignment keeps the
/// role that applied at the time (R-STF-06). At most one Primary Doctor per offering (R-STF-09).
/// </summary>
public class OfferingStaff
{
    public int Id { get; set; }
    public int OfferingId { get; set; }
    public CourseOffering Offering { get; set; } = null!;
    public int StaffMemberId { get; set; }
    public StaffMember StaffMember { get; set; } = null!;
    public StaffRole RoleAtAssignment { get; set; }
    public bool IsPrimaryDoctor { get; set; }

    /// <summary>
    /// What this person teaches on the offering (R-STF-18): Lecture for a Doctor; Tutorial / Section and/or Lab for a TA. It decides
    /// whose name a Tutorial or Lab card starts with; it does not stop a TA of the offering being chosen for another session.
    /// </summary>
    public TeachingComponents Components { get; set; }

    /// <summary>The Groups this person is responsible for (R-STF-19). A TA has at most one; a Doctor any number.</summary>
    public List<OfferingStaffGroup> Groups { get; set; } = [];
}
