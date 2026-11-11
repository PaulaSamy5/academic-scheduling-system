namespace CourseScheduling.Domain.Entities;

/// <summary>
/// One weekly meeting of one Course (R-SES-04, R-CRS-07): a day, a block of whole periods, and either a
/// physical room or online (R-SES-09). TermId mirrors Offering.TermId for fast overlap queries.
/// </summary>
public class Session
{
    public int Id { get; set; }
    public int OfferingId { get; set; }
    public CourseOffering Offering { get; set; } = null!;
    public int TermId { get; set; }
    public SessionType Type { get; set; }
    public bool IsOnline { get; set; }
    public TeachingDay Day { get; set; }
    public int StartPeriod { get; set; }
    public int PeriodCount { get; set; }
    public int? RoomId { get; set; }
    public Room? Room { get; set; }

    /// <summary>Confirmed (the normal case), Tba (RoomId is null on purpose, R-ROOM-07) or NeedsReview (RoomId is provisional, R-ROOM-08).
    /// Always Confirmed for an online session.</summary>
    public RoomAssignment RoomStatus { get; set; } = RoomAssignment.Confirmed;

    /// <summary>Display-only label for a temporary split such as "G1". Never used for identity (R-SPL-04).</summary>
    public string? SplitLabel { get; set; }

    /// <summary>The lecture batch (Lecture Splitting) this session belongs to, or null. Only a Lecture can be linked. The groups that
    /// actually attend stay in <see cref="Groups"/>; the batch's planned groups are separate, and any difference is shown as drift.</summary>
    public int? LectureBatchId { get; set; }
    public LectureBatch? LectureBatch { get; set; }

    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }

    public List<SessionGroup> Groups { get; set; } = [];
    public List<SessionStaff> Staff { get; set; } = [];
}
