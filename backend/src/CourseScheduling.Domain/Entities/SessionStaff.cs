namespace CourseScheduling.Domain.Entities;

/// <summary>
/// A staff member teaching a Session. It references the Offering's staff assignment, so Session staff
/// are always Offering staff (R-STF-10). A Session with no rows is TBA (R-STF-12).
/// </summary>
public class SessionStaff
{
    public int SessionId { get; set; }
    public Session Session { get; set; } = null!;
    public int OfferingStaffId { get; set; }
    public OfferingStaff OfferingStaff { get; set; } = null!;
}
