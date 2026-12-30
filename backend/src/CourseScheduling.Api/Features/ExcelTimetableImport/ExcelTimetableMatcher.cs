using System.Text.RegularExpressions;
using CourseScheduling.Domain;
using CourseScheduling.Domain.Entities;

namespace CourseScheduling.Api.Features.ExcelTimetableImport;

public sealed record EntityMatchResult(
    /// <summary>exact | fuzzy | ambiguous | unknown</summary>
    string Status,
    int? MatchedId,
    IReadOnlyList<ExcelMatchCandidateDto> Candidates);

/// <summary>
/// Pure rule-based matcher (zero AI). Auto-accepts ONLY trivial differences (case, spaces, dots, hyphens,
/// Dr/TA prefixes). Any fuzzy/typo/partial-name match is surfaced for explicit user confirmation — never silently
/// merged when two people could differ.
/// </summary>
public static partial class ExcelTimetableMatcher
{
    public static string TrivialKey(string text)
    {
        var s = text.ToLowerInvariant()
            .Replace('.', ' ')
            .Replace('-', ' ')
            .Replace('_', ' ');
        return SpaceRegex().Replace(s, " ").Trim();
    }

    public static string StaffKey(string normalizedName)
    {
        var s = TrivialKey(normalizedName);
        s = PrefixRegex().Replace(s, "").Trim();
        return s;
    }

    public static EntityMatchResult MatchRoom(string rawRoom, IReadOnlyList<Room> rooms)
    {
        var key = TrivialKey(rawRoom).Replace(" ", "");
        var exact = rooms.Where(r => TrivialKey(r.Code).Replace(" ", "") == key).ToList();
        if (exact.Count == 1)
        {
            return new EntityMatchResult("exact", exact[0].Id, []);
        }

        return new EntityMatchResult("unknown", null, []);
    }

    public static EntityMatchResult MatchCourse(ParsedCourseLine course, IReadOnlyList<Course> courses)
    {
        // 1. Exact code match (ignoring spaces, dots, hyphens, case)
        if (!string.IsNullOrEmpty(course.NormalizedCodeKey))
        {
            var codeMatch = courses.Where(c => TrivialKey(c.Code).Replace(" ", "") == course.NormalizedCodeKey.ToLowerInvariant()).ToList();
            if (codeMatch.Count == 1)
            {
                return new EntityMatchResult("exact", codeMatch[0].Id, []);
            }
        }

        // 2. Exact name match (when code is missing/truncated, e.g. "Cost Accounting 1")
        var nameKey = TrivialKey(course.RawName);
        if (!string.IsNullOrEmpty(nameKey))
        {
            var exactName = courses.Where(c => TrivialKey(c.Name) == nameKey).ToList();
            if (exactName.Count == 1)
            {
                return new EntityMatchResult("exact", exactName[0].Id, []);
            }
        }

        // 3. Fuzzy candidates (never auto-accepted)
        var candidates = new List<ExcelMatchCandidateDto>();
        foreach (var c in courses)
        {
            var score = 0.0;
            var reason = string.Empty;

            if (!string.IsNullOrEmpty(course.NormalizedCodeKey))
            {
                var cKey = TrivialKey(c.Code).Replace(" ", "");
                var codeSim = Similarity(course.NormalizedCodeKey.ToLowerInvariant(), cKey);
                if (codeSim >= 0.72)
                {
                    score = Math.Max(score, codeSim);
                    reason = "Similar course code";
                }
            }

            if (!string.IsNullOrEmpty(nameKey))
            {
                var cName = TrivialKey(c.Name);
                var nameSim = Math.Max(Similarity(nameKey, cName), TokenOverlap(nameKey, cName));
                if (nameSim >= 0.68 && nameSim > score)
                {
                    score = nameSim;
                    reason = "Similar course name";
                }
            }

            if (score >= 0.68)
            {
                candidates.Add(new ExcelMatchCandidateDto(c.Id, $"{c.Code} — {c.Name}", reason, Math.Round(score, 2)));
            }
        }

        candidates = candidates.OrderByDescending(c => c.Score).Take(5).ToList();
        return new EntityMatchResult(candidates.Count > 0 ? "fuzzy" : "unknown", null, candidates);
    }

    public static EntityMatchResult MatchStaff(ParsedStaffToken token, IReadOnlyList<StaffMember> staff)
    {
        var key = StaffKey(token.NormalizedName);
        if (string.IsNullOrEmpty(key))
        {
            return new EntityMatchResult("unknown", null, []);
        }

        // 1. Exact full-name match after trivial normalization
        var exact = staff.Where(s => StaffKey(s.FullName) == key).ToList();
        if (exact.Count == 1)
        {
            return new EntityMatchResult("exact", exact[0].Id, []);
        }

        if (exact.Count > 1)
        {
            return new EntityMatchResult(
                "ambiguous",
                null,
                exact.Select(s => new ExcelMatchCandidateDto(s.Id, $"{s.FullName} ({s.CurrentRole})", "Multiple exact matches", 1.0)).ToList());
        }

        // 2. First-name-only or fuzzy typo match -> ALWAYS ask, never auto-merge two possibly different people!
        var queryTokens = key.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var candidates = new List<ExcelMatchCandidateDto>();
        foreach (var s in staff)
        {
            var sKey = StaffKey(s.FullName);
            var sTokens = sKey.Split(' ', StringSplitOptions.RemoveEmptyEntries);

            var sim = Similarity(key, sKey);
            var firstNameMatch = queryTokens.Length == 1 && sTokens.Length >= 1 && Similarity(queryTokens[0], sTokens[0]) >= 0.85;
            var overlap = TokenOverlap(key, sKey);

            if (firstNameMatch || sim >= 0.72 || overlap >= 0.5)
            {
                var best = Math.Max(sim, Math.Max(overlap, firstNameMatch ? 0.8 : 0));
                var reason = firstNameMatch
                    ? (queryTokens[0] == sTokens[0] ? "First name match" : "Possible typo in first name")
                    : sim >= 0.72 ? "Possible typo / variant" : "Shared name part";
                candidates.Add(new ExcelMatchCandidateDto(s.Id, $"{s.FullName} ({(s.CurrentRole == StaffRole.Doctor ? "Dr" : "TA")})", reason, Math.Round(best, 2)));
            }
        }

        candidates = candidates.OrderByDescending(c => c.Score).Take(6).ToList();
        return new EntityMatchResult(candidates.Count > 0 ? "fuzzy" : "unknown", null, candidates);
    }

    public static EntityMatchResult MatchGroup(string rawGroup, IReadOnlyList<StudentGroup> groups)
    {
        var key = TrivialKey(rawGroup).Replace("group ", "").Trim();
        var exact = groups
            .Where(g => !g.IsArchived && TrivialKey(g.Name).Replace("group ", "").Trim() == key)
            .ToList();

        if (exact.Count == 1)
        {
            return new EntityMatchResult("exact", exact[0].Id, []);
        }

        if (exact.Count > 1)
        {
            return new EntityMatchResult(
                "ambiguous",
                null,
                exact.Select(g => new ExcelMatchCandidateDto(g.Id, $"{g.Name} ({g.Program?.Name ?? "Unassigned"} L{g.Level})", "Same group name in multiple programs/levels", 1.0)).ToList());
        }

        return new EntityMatchResult("unknown", null, []);
    }

    public static double Similarity(string a, string b)
    {
        if (a.Length == 0 && b.Length == 0) return 1.0;
        if (a.Length == 0 || b.Length == 0) return 0.0;
        if (a == b) return 1.0;
        var dist = Levenshtein(a, b);
        return 1.0 - ((double)dist / Math.Max(a.Length, b.Length));
    }

    public static double TokenOverlap(string a, string b)
    {
        var ta = a.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
        var tb = b.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
        if (ta.Count == 0 || tb.Count == 0) return 0.0;
        var shared = ta.Intersect(tb).Count();
        return (double)shared / Math.Max(ta.Count, tb.Count);
    }

    private static int Levenshtein(string a, string b)
    {
        var d = new int[a.Length + 1, b.Length + 1];
        for (var i = 0; i <= a.Length; i++) d[i, 0] = i;
        for (var j = 0; j <= b.Length; j++) d[0, j] = j;
        for (var i = 1; i <= a.Length; i++)
        {
            for (var j = 1; j <= b.Length; j++)
            {
                var cost = a[i - 1] == b[j - 1] ? 0 : 1;
                d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + cost);
            }
        }

        return d[a.Length, b.Length];
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex SpaceRegex();

    [GeneratedRegex(@"^(?:dr|prof|t\s*a|eng)\s+")]
    private static partial Regex PrefixRegex();
}
