namespace CourseScheduling.Domain.Entities;

/// <summary>Permanent catalogue course (R-CRS-01). The Code can change; the Id never does (R-CRS-05).</summary>
public class Course
{
    public int Id { get; set; }
    public required string Code { get; set; }
    public required string Name { get; set; }
    public bool IsActive { get; set; } = true;

    /// <summary>How many periods one lecture of this course lasts (R-SES-12): 1 = 50 min, 2 = 100 min, 3 = 150 min…</summary>
    public int LecturePeriods { get; set; } = SchedulingRules.DefaultLecturePeriods;

    /// <summary>
    /// Which teaching components the course has (R-CRS-08): Lecture always, plus Tutorial / Section and/or Lab. This is the
    /// single source of truth for the To-Schedule cards and for which new sessions may be placed.
    /// </summary>
    public TeachingComponents Components { get; set; } = CourseComponents.Default;
}
