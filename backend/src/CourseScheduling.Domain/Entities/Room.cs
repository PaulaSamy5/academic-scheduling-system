namespace CourseScheduling.Domain.Entities;

/// <summary>A physical room (R-ROOM-01). Online sessions have no room (R-SES-09).</summary>
public class Room
{
    public int Id { get; set; }
    public required string Code { get; set; }
    public RoomType Type { get; set; }
    public bool IsActive { get; set; } = true;
}
