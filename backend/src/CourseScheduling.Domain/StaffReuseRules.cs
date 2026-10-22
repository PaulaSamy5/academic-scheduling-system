namespace CourseScheduling.Domain;

/// <summary>
/// An offering's audience as it can be compared between two terms. A Department (section) belongs to one academic year, so it is
/// compared by its name; Program and Specialization are the same records in every year and are compared by id.
/// </summary>
public readonly record struct AudienceKey(int? ProgramId, int? Level, int? SpecializationId, string? SectionName);

public static class StaffReuseRules
{
    /// <summary>
    /// Whether two offerings of one course are for the same students, so staff can be reused between them. They are when they have exactly
    /// the same audiences (in any order). An offering with no audience yet, or a different Level, Program, Specialization or Department,
    /// is not safe to match, and is reported instead of guessed at.
    /// </summary>
    public static bool SameContext(IEnumerable<AudienceKey> a, IEnumerable<AudienceKey> b) =>
        Normalise(a).SetEquals(Normalise(b));

    /// <summary>How an audience reads in a report, using the names the caller resolved ("Business L1 / Marketing").</summary>
    public static string Describe(IEnumerable<string> audiences) =>
        audiences.OrderBy(x => x, StringComparer.Ordinal).ToList() is { Count: > 0 } list ? string.Join("; ", list) : "no audience yet";

    private static HashSet<AudienceKey> Normalise(IEnumerable<AudienceKey> keys) =>
        keys.Select(k => k with { SectionName = string.IsNullOrWhiteSpace(k.SectionName) ? null : string.Join(' ', k.SectionName.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToLowerInvariant() }).ToHashSet();

    /// <summary>Chronological position of a term: academic years in order, and within a year Fall, Spring, Summer.</summary>
    public static int TermRank(int startYear, TermType type) => (startYear * 10) + (int)type;

    /// <summary>Staff can only be reused from an earlier term, never from the same one or a later one.</summary>
    public static bool IsEarlier(int sourceStartYear, TermType sourceType, int targetStartYear, TermType targetType) =>
        TermRank(sourceStartYear, sourceType) < TermRank(targetStartYear, targetType);

    /// <summary>
    /// A code for exactly what a reuse would add. The preview shows it and the apply must send it back: if the data changed in between,
    /// the code differs and nothing is written, so what is written is what was reviewed. Order does not matter.
    /// </summary>
    public static string PlanCode(IEnumerable<(int OfferingId, int StaffId, StaffRole Role, bool IsPrimary, TeachingComponents Components)> adds)
    {
        var text = string.Join('|', adds.OrderBy(a => a.OfferingId).ThenBy(a => a.StaffId)
            .Select(a => $"{a.OfferingId}:{a.StaffId}:{(int)a.Role}:{(a.IsPrimary ? 1 : 0)}:{(int)a.Components}"));
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text)))[..12].ToLowerInvariant();
    }
}
