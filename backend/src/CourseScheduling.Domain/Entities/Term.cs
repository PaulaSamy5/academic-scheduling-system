namespace CourseScheduling.Domain.Entities;

/// <summary>One term of an academic year. Each Term holds exactly one timetable.</summary>
public class Term
{
    public int Id { get; set; }
    public int AcademicYearId { get; set; }
    public AcademicYear AcademicYear { get; set; } = null!;
    public TermType Type { get; set; }

    public List<CourseOffering> Offerings { get; set; } = [];
}
