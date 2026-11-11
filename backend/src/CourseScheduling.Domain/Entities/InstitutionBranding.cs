namespace CourseScheduling.Domain.Entities;

/// <summary>
/// The university and faculty identity printed at the top of every exported timetable (R-EXP-02): their names and logos. There is exactly
/// one row. The admin sets it once, and every PDF / Word export picks it up, so nobody uploads a logo per export. Logos live in the
/// database (the host disk is not durable) and are PNG or JPEG only.
/// </summary>
public class InstitutionBranding
{
    public int Id { get; set; }
    public string UniversityName { get; set; } = string.Empty;
    public string FacultyName { get; set; } = string.Empty;
    public byte[]? UniversityLogo { get; set; }
    public string? UniversityLogoType { get; set; }
    public byte[]? FacultyLogo { get; set; }
    public string? FacultyLogoType { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
}
