namespace CourseScheduling.Domain.Entities;

/// <summary>
/// A Group an offering's staff member is responsible for (R-STF-19). Once the Group is on a Session of the matching type, this person
/// is the Session's staff by default. The offering's staff stay the authority (R-STF-10): a link only ever points at a Group,
/// it never lets someone outside the offering teach a Session.
/// </summary>
public class OfferingStaffGroup
{
    public int OfferingStaffId { get; set; }
    public OfferingStaff OfferingStaff { get; set; } = null!;
    public int GroupId { get; set; }
    public StudentGroup Group { get; set; } = null!;
}

/// <summary>
/// The yearly default of <see cref="OfferingStaffGroup"/> (R-STF-18, R-STF-19): the Groups a course's yearly staff member is
/// responsible for. Groups belong to one academic year, so these links are never copied to another year.
/// </summary>
public class CourseYearStaffGroup
{
    public int CourseYearStaffId { get; set; }
    public CourseYearStaff CourseYearStaff { get; set; } = null!;
    public int GroupId { get; set; }
    public StudentGroup Group { get; set; } = null!;
}
