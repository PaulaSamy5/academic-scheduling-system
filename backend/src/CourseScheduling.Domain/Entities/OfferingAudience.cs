namespace CourseScheduling.Domain.Entities;

/// <summary>
/// Which Program/Specialization/Level takes an offered course this term (R-ACAD-09). Used for organising, not for
/// conflicts. A null ProgramId means the course is common to every Program at the given Level (Level is then
/// required, and SpecializationId/SectionId must be null, since both always belong to one Program).
/// SectionId (2026-10-03 addition) optionally narrows the audience to one specific Department. It is independent
/// of SpecializationId — a Department (StudentGroupSection) has no structural link to a Specialization; the two are
/// only ever related indirectly, through which real Groups happen to carry both. When SectionId is set, Level is
/// always derived from the Section's own Level rather than taken from the request, since a Department is inherently
/// Level-specific.
/// </summary>
public class OfferingAudience
{
    public int Id { get; set; }
    public int OfferingId { get; set; }
    public CourseOffering Offering { get; set; } = null!;
    public int? ProgramId { get; set; }
    public AcademicProgram? Program { get; set; }
    public int? SpecializationId { get; set; }
    public Specialization? Specialization { get; set; }
    public int? SectionId { get; set; }
    public StudentGroupSection? Section { get; set; }
    public int? Level { get; set; }
}
