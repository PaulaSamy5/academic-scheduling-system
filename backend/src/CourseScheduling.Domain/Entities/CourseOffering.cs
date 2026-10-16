namespace CourseScheduling.Domain.Entities;

/// <summary>A Course offered in a Term (R-CRS-02). It is the source of the draggable Cards (R-SES-02).</summary>
public class CourseOffering
{
    public int Id { get; set; }
    public int TermId { get; set; }
    public Term Term { get; set; } = null!;
    public int CourseId { get; set; }
    public Course Course { get; set; } = null!;

    public List<OfferingAudience> Audiences { get; set; } = [];
    public List<OfferingStaff> Staff { get; set; } = [];
    public List<Session> Sessions { get; set; } = [];
}
