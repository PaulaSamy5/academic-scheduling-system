namespace CourseScheduling.Domain.Entities;

/// <summary>
/// A student cohort within one academic year (R-GRP-05). Program, Specialization, Level and
/// Student Count are optional and belong to this year's record (R-GRP-06, R-GRP-07, R-GRP-12).
/// </summary>
public class StudentGroup
{
    public int Id { get; set; }
    public int AcademicYearId { get; set; }
    public AcademicYear AcademicYear { get; set; } = null!;
    public required string Name { get; set; }
    public int? ProgramId { get; set; }
    public AcademicProgram? Program { get; set; }
    public int? SpecializationId { get; set; }
    public Specialization? Specialization { get; set; }
    public int? Level { get; set; }
    public int? SectionId { get; set; }
    public StudentGroupSection? Section { get; set; }
    public int? StudentCount { get; set; }
    public bool IsArchived { get; set; }
}
