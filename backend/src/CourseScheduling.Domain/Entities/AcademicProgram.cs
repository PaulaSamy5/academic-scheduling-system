namespace CourseScheduling.Domain.Entities;

/// <summary>A broad academic area such as Business or Business Technology. Managed in-app, never hard-coded (R-ACAD-04).</summary>
public class AcademicProgram
{
    public int Id { get; set; }
    public required string Name { get; set; }
    public bool IsActive { get; set; } = true;

    public List<Specialization> Specializations { get; set; } = [];
}
