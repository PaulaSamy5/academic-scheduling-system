namespace CourseScheduling.Domain.LectureSplitting;

/// <summary>
/// A student group as lecture splitting needs to see it. It carries only facts that already exist on <c>StudentGroup</c>
/// (plus the Department's name, which is what the Timetable's group selector orders by).
/// </summary>
public sealed record SplitGroup(
    int Id,
    string Name,
    string? SectionName,
    int AcademicYearId,
    int? ProgramId,
    int? Level,
    int? SectionId,
    int? SpecializationId,
    bool IsArchived);

/// <summary>
/// The one deterministic group order (decision 2026-11-04): Department name, then group name, where digits compare by
/// their numeric value ("Group 2" before "Group 10") and everything else compares case-insensitively. It is the order of the
/// Timetable's group selector, and the From/To range of a lecture batch follows it. Plain alphabetical comparison is never used.
/// Ties (two groups the comparison cannot tell apart) fall back to the group id, so the order is always total and stable.
/// The frontend ports this exact algorithm (<c>frontend/src/api/groupOrder.ts</c>) and both are tested against the same vectors.
/// </summary>
public static class GroupOrdering
{
    public static readonly IComparer<SplitGroup> Comparer = Comparer<SplitGroup>.Create(Compare);

    public static int Compare(SplitGroup? a, SplitGroup? b)
    {
        if (ReferenceEquals(a, b)) return 0;
        if (a is null) return -1;
        if (b is null) return 1;
        var byDepartment = CompareNatural(a.SectionName, b.SectionName);
        if (byDepartment != 0) return byDepartment;
        var byName = CompareNatural(a.Name, b.Name);
        return byName != 0 ? byName : a.Id.CompareTo(b.Id);
    }

    public static List<SplitGroup> Order(IEnumerable<SplitGroup> groups)
    {
        var list = groups.ToList();
        list.Sort(Comparer);
        return list;
    }

    /// <summary>
    /// Natural comparison: runs of ASCII digits compare by numeric value (leading zeros ignored), other characters compare
    /// case-insensitively by code point, and a string that is a prefix of the other comes first. Null counts as empty.
    /// </summary>
    public static int CompareNatural(string? left, string? right)
    {
        var a = (left ?? "").Trim();
        var b = (right ?? "").Trim();
        int i = 0, j = 0;
        while (i < a.Length && j < b.Length)
        {
            if (char.IsAsciiDigit(a[i]) && char.IsAsciiDigit(b[j]))
            {
                var startA = i;
                while (i < a.Length && char.IsAsciiDigit(a[i])) i++;
                var startB = j;
                while (j < b.Length && char.IsAsciiDigit(b[j])) j++;
                var numA = a.AsSpan(startA, i - startA).TrimStart('0');
                var numB = b.AsSpan(startB, j - startB).TrimStart('0');
                if (numA.Length != numB.Length) return numA.Length < numB.Length ? -1 : 1;
                var digits = numA.SequenceCompareTo(numB);
                if (digits != 0) return digits < 0 ? -1 : 1;
                continue;
            }

            var ca = char.ToUpperInvariant(a[i]);
            var cb = char.ToUpperInvariant(b[j]);
            if (ca != cb) return ca < cb ? -1 : 1;
            i++;
            j++;
        }

        return (a.Length - i).CompareTo(b.Length - j) switch { < 0 => -1, > 0 => 1, _ => 0 };
    }
}
