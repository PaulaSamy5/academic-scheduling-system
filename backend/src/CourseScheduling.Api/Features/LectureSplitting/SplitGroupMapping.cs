using CourseScheduling.Domain.Entities;
using CourseScheduling.Domain.LectureSplitting;

namespace CourseScheduling.Api.Features.LectureSplitting;

public static class SplitGroupMapping
{
    /// <summary>The group as the shared ordering and audience rules see it. The group's Section must be loaded for the department name.</summary>
    public static SplitGroup ToSplitGroup(this StudentGroup g) =>
        new(g.Id, g.Name, g.Section?.Name, g.AcademicYearId, g.ProgramId, g.Level, g.SectionId, g.SpecializationId, g.IsArchived);

    public static AudienceTarget ToTarget(this OfferingAudience a) => new(a.ProgramId, a.SpecializationId, a.SectionId, a.Level);
}
