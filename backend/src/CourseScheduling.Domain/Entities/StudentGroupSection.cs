namespace CourseScheduling.Domain.Entities;

/// <summary>
/// An optional container directly under a Level ("Department" in the UI): Level → Section → (optional
/// Specialization tag per Group) → Groups. A Section is scoped only to an Academic Year, Program and Level —
/// Specialization is not a Section-level concept, it is an optional attribute of each Group inside the Section
/// (see StudentGroup.SpecializationId). A Level is either Direct-Groups mode (Groups placed straight on it, no
/// Section) or Department mode (one or more Sections), never both — enforced in GroupsController/SectionsController.
/// </summary>
public class StudentGroupSection
{
    public int Id { get; set; }
    public int AcademicYearId { get; set; }
    public AcademicYear AcademicYear { get; set; } = null!;

    public int ProgramId { get; set; }
    public AcademicProgram Program { get; set; } = null!;

    public int Level { get; set; }
    public required string Name { get; set; }

    public List<StudentGroup> Groups { get; set; } = [];
}
