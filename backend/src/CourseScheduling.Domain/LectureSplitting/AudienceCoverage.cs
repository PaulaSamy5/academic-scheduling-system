namespace CourseScheduling.Domain.LectureSplitting;

/// <summary>One audience row of a course offering (R-ACAD-09). A null part means "any".</summary>
public readonly record struct AudienceTarget(int? ProgramId, int? SpecializationId, int? SectionId, int? Level);

/// <summary>
/// Which groups a course reaches. This is the rule the Timetable has always applied in the browser (<c>audienceCoversGroup</c>),
/// moved here so the server can validate with it: Level, Program, Department and Specialization each narrow the audience,
/// and a null part of the audience means "any".
/// </summary>
public static class AudienceCoverage
{
    public static bool Covers(AudienceTarget audience, SplitGroup group) =>
        (audience.Level is null || audience.Level == group.Level) &&
        (audience.ProgramId is null || audience.ProgramId == group.ProgramId) &&
        (audience.SectionId is null || audience.SectionId == group.SectionId) &&
        (audience.SpecializationId is null || audience.SpecializationId == group.SpecializationId);

    public static bool CoversAny(IEnumerable<AudienceTarget> audiences, SplitGroup group) => audiences.Any(a => Covers(a, group));

    /// <summary>
    /// The groups a lecture split plan for one program and level may use, in the Timetable's group order. A group is eligible
    /// when it is live (not archived), belongs to the term's academic year (R-GRP-13), sits in exactly this program and level,
    /// and is reached by one of the offering's audiences. A common-audience course (no program) therefore yields a separate
    /// eligible list per program: groups of different programs never meet in one plan.
    /// </summary>
    public static List<SplitGroup> EligibleGroups(
        IEnumerable<AudienceTarget> audiences, IEnumerable<SplitGroup> groups, int academicYearId, int programId, int level)
    {
        var scope = audiences.ToList();
        return GroupOrdering.Order(groups.Where(g =>
            !g.IsArchived && g.AcademicYearId == academicYearId && g.ProgramId == programId && g.Level == level && CoversAny(scope, g)));
    }
}
