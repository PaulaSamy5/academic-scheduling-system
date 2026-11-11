namespace CourseScheduling.Domain.Entities;

/// <summary>
/// Who teaches a catalogue Course in one academic year (R-STF-18): the default staff for that course's offerings in that year's
/// terms. It is a default only. Each term's <see cref="OfferingStaff"/> stays the authority for sessions (R-STF-10), so
/// changing a year assignment never changes an existing offering by itself. A Doctor covers the Lecture; a TA covers the
/// Tutorial / Section, the Lab, or both. At most one Primary Doctor per course per year.
/// </summary>
public class CourseYearStaff
{
    public int Id { get; set; }
    public int CourseId { get; set; }
    public Course Course { get; set; } = null!;
    public int AcademicYearId { get; set; }
    public AcademicYear AcademicYear { get; set; } = null!;
    public int StaffMemberId { get; set; }
    public StaffMember StaffMember { get; set; } = null!;

    /// <summary>The role that applied when the assignment was made, as for offering staff (R-STF-06).</summary>
    public StaffRole RoleAtAssignment { get; set; }
    public bool IsPrimaryDoctor { get; set; }

    /// <summary>What this assignment covers: Lecture for a Doctor; Tutorial and/or Lab for a TA.</summary>
    public TeachingComponents Components { get; set; }

    /// <summary>The Groups of that year this person is responsible for (R-STF-19). A TA has at most one; a Doctor any number.</summary>
    public List<CourseYearStaffGroup> Groups { get; set; } = [];
}
