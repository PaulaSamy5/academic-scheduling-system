namespace CourseScheduling.Domain.Entities;

/// <summary>A Doctor or Teaching Assistant. Email is the external identifier when known, but optional (R-STF-04); never deleted (R-STF-15).</summary>
public class StaffMember
{
    public int Id { get; set; }
    public string? Email { get; set; }
    public required string FullName { get; set; }
    public StaffRole CurrentRole { get; set; }
    public EmploymentType EmploymentType { get; set; } = EmploymentType.FullTime;
    public bool IsActive { get; set; } = true;
}
