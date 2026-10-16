namespace CourseScheduling.Domain.Entities;

/// <summary>An academic year such as 2026/2027. Groups and Terms belong to one year.</summary>
public class AcademicYear
{
    public int Id { get; set; }
    public int StartYear { get; set; }

    public string Label => $"{StartYear}/{StartYear + 1}";

    public List<Term> Terms { get; set; } = [];
    public List<StudentGroup> Groups { get; set; } = [];
}
