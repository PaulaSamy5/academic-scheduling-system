namespace CourseScheduling.Domain.Entities;

/// <summary>
/// A Group attending a Session, either whole or as a temporary split (Part). For a Part,
/// PartStudentCount is how many of this Group's students attend (R-SPL-05, R-SPL-08).
/// </summary>
public class SessionGroup
{
    public int SessionId { get; set; }
    public Session Session { get; set; } = null!;
    public int GroupId { get; set; }
    public StudentGroup Group { get; set; } = null!;
    public Participation Participation { get; set; }
    public int? PartStudentCount { get; set; }
}
