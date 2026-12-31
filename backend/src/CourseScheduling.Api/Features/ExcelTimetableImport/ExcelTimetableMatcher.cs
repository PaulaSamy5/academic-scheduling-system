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

        // Also detect trailing truncated code / department prefix (e.g. "Money and Banking ECO 20" or "FINANCIAL ACCOUNTING 1 ACC").
        var rawClean = TrivialKey(course.RawName);
        var strippedNameKey = rawClean;
        string? trailingCodeLetters = null;
        string? trailingCodeDigits = null;
        var partialMatch = PartialCodeTailRegex().Match(rawClean);
        if (partialMatch.Success)
        {
            trailingCodeLetters = partialMatch.Groups[1].Value;
            trailingCodeDigits = partialMatch.Groups[2].Value;
            strippedNameKey = rawClean[..partialMatch.Index].Trim();
        }
        else
        {
            var deptMatch = DeptTailRegex().Match(rawClean);
            if (deptMatch.Success && rawClean[..deptMatch.Index].Trim().Length >= 4)
            {
                trailingCodeLetters = deptMatch.Groups[1].Value;
                strippedNameKey = rawClean[..deptMatch.Index].Trim();
            }
        }

        // 3. Fuzzy / partial-code candidates (never auto-accepted silently; ranked clearly with reason & score)
        var candidates = new List<ExcelMatchCandidateDto>();
        foreach (var c in courses)
        {
            var cCodeKey = TrivialKey(c.Code).Replace(" ", "");
            var cCodeLetters = new string(cCodeKey.TakeWhile(char.IsLetter).ToArray());
            var cCodeDigits = new string(cCodeKey.SkipWhile(char.IsLetter).TakeWhile(char.IsDigit).ToArray());
            var cName = TrivialKey(c.Name);

            var score = 0.0;
            var reason = string.Empty;

            if (!string.IsNullOrEmpty(course.NormalizedCodeKey))
            {
                var codeSim = Similarity(course.NormalizedCodeKey.ToLowerInvariant(), cCodeKey);
                if (codeSim >= 0.72)
                {
                    score = codeSim;
                    reason = "Similar course code";
                }
            }

            var hasPartialCode = trailingCodeLetters is not null && cCodeLetters == trailingCodeLetters
                && !string.IsNullOrEmpty(trailingCodeDigits) && cCodeDigits.StartsWith(trailingCodeDigits, StringComparison.Ordinal);
            var hasCodePrefix = trailingCodeLetters is not null && cCodeLetters == trailingCodeLetters && string.IsNullOrEmpty(trailingCodeDigits);

            var exactStrippedName = !string.IsNullOrEmpty(strippedNameKey) && cName == strippedNameKey;
            if (exactStrippedName && hasPartialCode)
            {
                score = Math.Max(score, 0.97);
                reason = "Name match + partial code";
            }
            else if (exactStrippedName && hasCodePrefix)
            {
                score = Math.Max(score, 0.95);
                reason = "Name match + code prefix";
            }
            else if (exactStrippedName)
            {
                score = Math.Max(score, 0.90);
                reason = "Name match";
            }
            else if (hasPartialCode && !string.IsNullOrEmpty(strippedNameKey))
            {
                var sSim = Math.Max(Similarity(strippedNameKey, cName), TokenOverlap(strippedNameKey, cName));
                if (sSim >= 0.55)
                {
                    var combined = Math.Min(0.92, (sSim * 0.6) + 0.35);
                    if (combined > score)
                    {
                        score = combined;
                        reason = "Partial code + similar name";
                    }
                }
            }

            if (!exactStrippedName && !string.IsNullOrEmpty(nameKey))
            {
                var nameSim = Math.Max(Similarity(nameKey, cName), TokenOverlap(nameKey, cName));
                if (!string.IsNullOrEmpty(strippedNameKey) && strippedNameKey != nameKey)
                {
                    nameSim = Math.Max(nameSim, Similarity(strippedNameKey, cName));
                }

                // Slightly prefer matching code prefix when two names look similar (e.g. ACC 101 vs ACC 201)
                if (hasCodePrefix && nameSim >= 0.68)
                {
                    nameSim = Math.Min(0.89, nameSim + 0.03);
                }

                if (nameSim >= 0.68 && nameSim > score)
                {
                    score = nameSim;
                    reason = hasCodePrefix ? "Similar name + code prefix" : "Similar course name";
                }
            }

            if (score >= 0.68)
            {
                candidates.Add(new ExcelMatchCandidateDto(c.Id, $"{c.Code} — {c.Name}", reason, Math.Round(score, 2)));
            }
        }

        candidates = candidates.OrderByDescending(c => c.Score).ThenBy(c => c.Label).Take(5).ToList();
        return new EntityMatchResult(candidates.Count > 0 ? "fuzzy" : "unknown", null, candidates);
    }

    public static EntityMatchResult MatchStaff(ParsedStaffToken token, IReadOnlyList<StaffMember> staff)
    {
        var key = StaffKey(token.NormalizedName);
        if (string.IsNullOrEmpty(key))
        {
            return new EntityMatchResult("unknown", null, []);
        }

        var queryTokens = key.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var isSingleName = queryTokens.Length == 1;

        static string RoleTag(StaffRole role) => role == StaffRole.Doctor ? "Dr" : "TA";

        // 1. Exact normalized full-name match.
        //    For a single-name query (e.g. "Omar"), never auto-accept if other staff share that first name.
        var exact = staff.Where(s => StaffKey(s.FullName) == key).ToList();
        if (exact.Count == 1)
        {
            if (isSingleName)
            {
                var sharedFirst = staff
                    .Where(s => s.Id != exact[0].Id)
                    .Where(s =>
                    {
                        var sTokens = StaffKey(s.FullName).Split(' ', StringSplitOptions.RemoveEmptyEntries);
                        return sTokens.Length >= 1 && Similarity(queryTokens[0], sTokens[0]) >= 0.85;
                    })
                    .ToList();

                if (sharedFirst.Count > 0)
                {
                    var all = exact.Concat(sharedFirst)
                        .Select(s => new ExcelMatchCandidateDto(
                            s.Id,
                            $"{s.FullName} ({RoleTag(s.CurrentRole)})",
                            s.Id == exact[0].Id ? "Exact single name (others share first name)" : "First name match",
                            s.Id == exact[0].Id ? 1.0 : 0.8))
                        .OrderByDescending(c => c.Score)
                        .ThenBy(c => c.Label)
                        .ToList();
                    return new EntityMatchResult("ambiguous", null, all);
                }
            }

            return new EntityMatchResult("exact", exact[0].Id, []);
        }

        if (exact.Count > 1)
        {
            return new EntityMatchResult(
                "ambiguous",
                null,
                exact.Select(s => new ExcelMatchCandidateDto(s.Id, $"{s.FullName} ({RoleTag(s.CurrentRole)})", "Multiple exact matches", 1.0)).ToList());
        }

        // 2. Non-exact matching:
        //    - Full-name query (2+ tokens): compare the FULL name (first + second/family name).
        //      Never match two different people who only share a first name (e.g. "Omar Khorshed" vs "Omar Hammam").
        //    - Single-name query (1 token): match by first name and always ask, listing full names.
        var candidates = new List<ExcelMatchCandidateDto>();
        foreach (var s in staff)
        {
            var sKey = StaffKey(s.FullName);
            var sTokens = sKey.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (sTokens.Length == 0) continue;

            if (isSingleName)
            {
                var firstSim = Similarity(queryTokens[0], sTokens[0]);
                if (sTokens.Length == 1)
                {
                    if (firstSim >= 0.75)
                    {
                        candidates.Add(new ExcelMatchCandidateDto(
                            s.Id,
                            $"{s.FullName} ({RoleTag(s.CurrentRole)})",
                            "Possible typo / variant",
                            Math.Round(firstSim, 2)));
                    }
                }
                else if (firstSim >= 0.82)
                {
                    var isExactFirst = queryTokens[0] == sTokens[0];
                    candidates.Add(new ExcelMatchCandidateDto(
                        s.Id,
                        $"{s.FullName} ({RoleTag(s.CurrentRole)})",
                        isExactFirst ? "First name match" : "Possible typo in first name",
                        Math.Round(isExactFirst ? 0.85 : Math.Min(0.84, firstSim), 2)));
                }
            }
            else
            {
                if (sTokens.Length < 2) continue;

                var fullSim = Similarity(key, sKey);
                var firstSim = Similarity(queryTokens[0], sTokens[0]);
                var restQ = string.Join(' ', queryTokens.Skip(1));
                var restS = string.Join(' ', sTokens.Skip(1));
                var restSim = Similarity(restQ, restS);

                // Require the family/second name to match closely as well — never first name alone.
                if ((firstSim >= 0.80 && restSim >= 0.72) || (fullSim >= 0.80 && restSim >= 0.65))
                {
                    var score = Math.Max(fullSim, (firstSim * 0.4) + (restSim * 0.6));
                    candidates.Add(new ExcelMatchCandidateDto(
                        s.Id,
                        $"{s.FullName} ({RoleTag(s.CurrentRole)})",
                        "Possible typo in full name",
                        Math.Round(score, 2)));
                }
            }
        }

        candidates = candidates.OrderByDescending(c => c.Score).ThenBy(c => c.Label).Take(6).ToList();
        var status = candidates.Count == 0
            ? "unknown"
            : candidates.Count > 1 ? "ambiguous" : "fuzzy";
        return new EntityMatchResult(status, null, candidates);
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

    [GeneratedRegex(@"\s+([a-z]{2,6})\s+(\d{1,2})$")]
    private static partial Regex PartialCodeTailRegex();

    [GeneratedRegex(@"\s+([a-z]{2,5})$")]
    private static partial Regex DeptTailRegex();
}
