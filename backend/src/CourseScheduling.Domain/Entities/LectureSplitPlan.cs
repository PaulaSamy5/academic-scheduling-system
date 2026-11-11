namespace CourseScheduling.Domain.Entities;

/// <summary>
/// How the administrator divided one course offering's lecture audience for ONE program and level into lecture batches
/// (Lecture Splitting). The plan is the user's intent; the groups that actually attend a scheduled lecture stay in
/// <see cref="SessionGroup"/>, so the two can differ and the difference is shown, never overwritten. There is at most one plan per
/// offering, program and level, so Business and Business Technology never share a plan even when they share a course.
/// </summary>
public class LectureSplitPlan
{
    public int Id { get; set; }
    public int OfferingId { get; set; }
    public CourseOffering Offering { get; set; } = null!;
    public int ProgramId { get; set; }
    public AcademicProgram Program { get; set; } = null!;
    public int Level { get; set; }

    /// <summary>Starts at 1 and grows with every save. A save that names an older version is refused (concurrency protection).</summary>
    public int Version { get; set; } = 1;

    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }

    public List<LectureBatch> Batches { get; set; } = [];
}

/// <summary>One lecture of a plan ("Lecture 2"). Position is its number; Label is an optional custom name.</summary>
public class LectureBatch
{
    public int Id { get; set; }
    public int PlanId { get; set; }
    public LectureSplitPlan Plan { get; set; } = null!;
    public int Position { get; set; }
    public string? Label { get; set; }

    /// <summary>The planned groups of this lecture (explicit membership, never a stored range).</summary>
    public List<LectureBatchGroup> Groups { get; set; } = [];

    /// <summary>Every weekly session linked to this batch (a batch may have several, e.g. an additional weekly slot).</summary>
    public List<Session> Sessions { get; set; } = [];
}

/// <summary>A planned group of a batch. PlanId repeats the batch's plan so the database itself keeps one group in at most one batch per plan.</summary>
public class LectureBatchGroup
{
    public int BatchId { get; set; }
    public LectureBatch Batch { get; set; } = null!;
    public int PlanId { get; set; }
    public int GroupId { get; set; }
    public StudentGroup Group { get; set; } = null!;
}
