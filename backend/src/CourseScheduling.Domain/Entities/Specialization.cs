namespace CourseScheduling.Domain.Entities;

/// <summary>
/// A specialization that belongs to exactly one Department (Section) of one Academic Year, and so to that
/// Department's Program (R-ACAD-05). It is usable in that Department, and in its linked copies at higher Levels,
/// from MinimumLevel upwards (see SpecializationScope). It may itself be a sub-specialization/track
/// of another Specialization in the same Program (e.g. Marketing → Digital Marketing), representing one
/// continuous academic path that can branch further at a deeper Level. A null Parent means a top-level
/// specialization.
/// </summary>
public class Specialization
{
    public int Id { get; set; }
    public int ProgramId { get; set; }
    public AcademicProgram Program { get; set; } = null!;

    /// <summary>The Department row it was created in (always the same Program as <see cref="ProgramId"/>).</summary>
    public int SectionId { get; set; }
    public StudentGroupSection Section { get; set; } = null!;
    public int? ParentSpecializationId { get; set; }
    public Specialization? Parent { get; set; }
    public List<Specialization> Children { get; set; } = [];
    public required string Name { get; set; }
    public bool IsActive { get; set; } = true;

    /// <summary>The lowest Level where this specialization can be used; it stays available at every higher Level.</summary>
    public int MinimumLevel { get; set; } = SchedulingRules.MinLevel;
}
