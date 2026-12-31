using System.Globalization;
using System.Text.RegularExpressions;
using CourseScheduling.Domain;

namespace CourseScheduling.Api.Features.ExcelTimetableImport;

public sealed record ParsedCourseLine(
    string RawLine,
    string? ExtractedCode,
    string NormalizedCodeKey,
    string RawName,
    SessionType? ExplicitType,
    IReadOnlyList<string> RawGroups);

public sealed record ParsedStaffToken(string RawToken, string NormalizedName, string? RoleHint);

public sealed record ParsedSlotPair(
    string Key,
    string CellAddress,
    int Row,
    int StartCol,
    TeachingDay Day,
    int StartPeriod,
    int PeriodCount,
    bool IsOnline,
    string RoomCode,
    string RawCourseLine,
    string RawStaffLine,
    ParsedCourseLine Course,
    IReadOnlyList<ParsedStaffToken> StaffTokens,
    bool IsLineCountMismatch,
    string? LineMismatchNote);

public sealed record ParsedExcelWorkbook(
    IReadOnlyList<ParsedSlotPair> Slots,
    IReadOnlyList<ExcelMergeMismatchDto> MergeMismatches,
    IReadOnlyList<ExcelSkippedCellDto> ExcludedOrUnreadableCells,
    IReadOnlyList<string> SkippedLabelRows);

public static partial class ExcelTimetableParser
{
    private static readonly HashSet<string> ExcludedRooms = new(StringComparer.OrdinalIgnoreCase) { "206", "212", "213" };

    private static readonly HashSet<string> LabelRowMarkers = new(StringComparer.OrdinalIgnoreCase)
    {
        "labs", "lab", "lecture halls", "classrooms", "rooms", "rooms / labs", "مدرجات", "معامل", "قاعات",
    };

    public static (string? CoursesSheet, string? StaffSheet) SuggestSheets(IReadOnlyList<XlsxSheet> sheets)
    {
        string? courses = null;
        string? staff = null;
        foreach (var s in sheets)
        {
            var n = s.Name.ToLowerInvariant();
            var isStaff = StaffSheetKeywordRegex().IsMatch(n);
            var isCourses = CoursesSheetKeywordRegex().IsMatch(n);

            if (staff is null && isStaff && !isCourses)
            {
                staff = s.Name;
            }
            else if (courses is null && isCourses && !isStaff)
            {
                courses = s.Name;
            }
            else if (staff is null && isStaff)
            {
                staff = s.Name;
            }
            else if (courses is null && isCourses)
            {
                courses = s.Name;
            }
        }

        // Only preselect when sheet names make the roles clear; never guess Sheet1/Sheet2 blindly.
        return (courses, staff);
    }

    public static ParsedExcelWorkbook Parse(XlsxSheet coursesSheet, XlsxSheet staffSheet)
    {
        var dayByCol = ReadDayColumns(coursesSheet);
        var periodByCol = ReadPeriodColumns(coursesSheet, dayByCol);
        var maxRow = Math.Max(coursesSheet.MaxRow, staffSheet.MaxRow);
        var maxCol = Math.Max(coursesSheet.MaxCol, staffSheet.MaxCol);

        var mergeMismatches = DetectMergeMismatches(coursesSheet, staffSheet);
        var slots = new List<ParsedSlotPair>();
        var skipped = new List<ExcelSkippedCellDto>();
        var labelRows = new List<string>();

        for (var row = 3; row <= maxRow; row++)
        {
            var roomRaw = coursesSheet.GetCell(row, 1).Trim();
            if (string.IsNullOrEmpty(roomRaw))
            {
                roomRaw = staffSheet.GetCell(row, 1).Trim();
            }

            if (string.IsNullOrEmpty(roomRaw))
            {
                // Still check for stray non-empty cells in an unlabelled row
                for (var col = 2; col <= maxCol; col++)
                {
                    var ct = coursesSheet.GetCell(row, col).Trim();
                    var st = staffSheet.GetCell(row, col).Trim();
                    if (!string.IsNullOrEmpty(ct) || !string.IsNullOrEmpty(st))
                    {
                        skipped.Add(new ExcelSkippedCellDto(XlsxGridReader.ToAddress(row, col), "(no room)", ct, st, "Row has no room label in column A."));
                    }
                }

                continue;
            }

            var hasGridContent = false;
            for (var col = 2; col <= maxCol; col++)
            {
                if (!string.IsNullOrWhiteSpace(coursesSheet.GetCell(row, col)) || !string.IsNullOrWhiteSpace(staffSheet.GetCell(row, col)))
                {
                    hasGridContent = true;
                    break;
                }
            }

            if (LabelRowMarkers.Contains(roomRaw) || (!hasGridContent && !roomRaw.Equals("Online", StringComparison.OrdinalIgnoreCase) && !RoomLikeRegex().IsMatch(roomRaw)))
            {
                if (!hasGridContent)
                {
                    labelRows.Add($"{XlsxGridReader.ToAddress(row, 1)}: {roomRaw}");
                    continue;
                }

                if (LabelRowMarkers.Contains(roomRaw))
                {
                    labelRows.Add($"{XlsxGridReader.ToAddress(row, 1)}: {roomRaw}");
                    continue;
                }
            }

            var isOnline = roomRaw.Equals("Online", StringComparison.OrdinalIgnoreCase);
            var isExcluded = ExcludedRooms.Contains(roomRaw);

            var colIndex = 2;
            while (colIndex <= maxCol)
            {
                var cMerge = coursesSheet.MergeAt(row, colIndex);
                if (cMerge is not null && (cMerge.StartRow != row || cMerge.StartCol != colIndex))
                {
                    colIndex++;
                    continue;
                }

                var span = cMerge?.ColSpan ?? 1;
                var courseText = coursesSheet.GetCell(row, colIndex).Trim();
                // Collect staff text inside the course cell's horizontal span (in case staff sheet started at colIndex or inside merge)
                var staffText = staffSheet.GetCell(row, colIndex).Trim();
                if (string.IsNullOrEmpty(staffText) && span > 1)
                {
                    var extras = new List<string>();
                    for (var c = colIndex + 1; c < colIndex + span; c++)
                    {
                        var v = staffSheet.GetCell(row, c).Trim();
                        if (!string.IsNullOrEmpty(v)) extras.Add(v);
                    }

                    if (extras.Count > 0) staffText = string.Join("\n", extras);
                }

                var addr = cMerge is not null ? cMerge.Ref : XlsxGridReader.ToAddress(row, colIndex);

                if (string.IsNullOrEmpty(courseText) && string.IsNullOrEmpty(staffText))
                {
                    colIndex += span;
                    continue;
                }

                if (isExcluded)
                {
                    skipped.Add(new ExcelSkippedCellDto(addr, roomRaw, courseText, staffText, $"Room {roomRaw} is excluded by rule R-ROOM-05 and will be skipped."));
                    colIndex += span;
                    continue;
                }

                if (!dayByCol.TryGetValue(colIndex, out var day) || !periodByCol.TryGetValue(colIndex, out var startPeriod))
                {
                    skipped.Add(new ExcelSkippedCellDto(addr, roomRaw, courseText, staffText, "Column is outside the Day / Period header grid."));
                    colIndex += span;
                    continue;
                }

                if (string.IsNullOrEmpty(courseText))
                {
                    skipped.Add(new ExcelSkippedCellDto(addr, roomRaw, courseText, staffText, "Staff name present without a course."));
                    colIndex += span;
                    continue;
                }

                var courseLines = SplitCleanLines(courseText);
                var staffLines = SplitCleanLines(staffText);
                var maxEnd = startPeriod + span - 1;
                if (maxEnd > SchedulingRules.PeriodsPerDay)
                {
                    skipped.Add(new ExcelSkippedCellDto(addr, roomRaw, courseText, staffText, $"Merged span runs past period {SchedulingRules.PeriodsPerDay} ({day} P{startPeriod}–P{maxEnd})."));
                    colIndex += span;
                    continue;
                }

                var mismatch = staffLines.Count > 0 && courseLines.Count != staffLines.Count;
                for (var i = 0; i < courseLines.Count; i++)
                {
                    var cLine = courseLines[i];
                    string sLine;
                    if (!mismatch)
                    {
                        sLine = i < staffLines.Count ? staffLines[i] : string.Empty;
                    }
                    else
                    {
                        // Do not guess line pairing when counts differ; attach raw staff block as note and flag mismatch.
                        sLine = string.Join(" | ", staffLines);
                    }

                    var parsedCourse = ParseCourseLine(cLine);
                    var staffTokens = mismatch ? [] : ParseStaffLine(sLine);
                    var key = $"{addr}#{i}";
                    var mismatchNote = mismatch
                        ? $"Course sheet has {courseLines.Count} line(s) while staff sheet has {staffLines.Count} line(s). Raw staff: {sLine}"
                        : null;

                    slots.Add(new ParsedSlotPair(
                        key, addr, row, colIndex, day, startPeriod, span,
                        isOnline, roomRaw, cLine, sLine, parsedCourse, staffTokens, mismatch, mismatchNote));
                }

                colIndex += span;
            }
        }

        return new ParsedExcelWorkbook(slots, mergeMismatches, skipped, labelRows);
    }

    private static List<ExcelMergeMismatchDto> DetectMergeMismatches(XlsxSheet courses, XlsxSheet staff)
    {
        var list = new List<ExcelMergeMismatchDto>();
        var courseSet = courses.Merges.Where(m => m.StartRow >= 3).ToDictionary(m => m.Ref, StringComparer.OrdinalIgnoreCase);
        var staffSet = staff.Merges.Where(m => m.StartRow >= 3).ToDictionary(m => m.Ref, StringComparer.OrdinalIgnoreCase);

        foreach (var (refKey, cm) in courseSet.OrderBy(k => k.Value.StartRow).ThenBy(k => k.Value.StartCol))
        {
            if (staffSet.ContainsKey(refKey)) continue;
            var overlap = staff.Merges.FirstOrDefault(sm => sm.StartRow <= cm.EndRow && sm.EndRow >= cm.StartRow && sm.StartCol <= cm.EndCol && sm.EndCol >= cm.StartCol);
            list.Add(new ExcelMergeMismatchDto(
                cm.Ref,
                cm.Ref,
                overlap?.Ref ?? "not merged",
                overlap is null
                    ? $"Courses sheet merges {cm.Ref}, but Staff sheet is not merged there."
                    : $"Courses sheet merges {cm.Ref}, while Staff sheet merges {overlap.Ref}."));
        }

        foreach (var (refKey, sm) in staffSet.OrderBy(k => k.Value.StartRow).ThenBy(k => k.Value.StartCol))
        {
            if (courseSet.ContainsKey(refKey)) continue;
            if (courses.Merges.Any(cm => cm.StartRow <= sm.EndRow && cm.EndRow >= sm.StartRow && cm.StartCol <= sm.EndCol && cm.EndCol >= sm.StartCol))
            {
                continue; // Already reported above
            }

            list.Add(new ExcelMergeMismatchDto(
                sm.Ref,
                "not merged",
                sm.Ref,
                $"Staff sheet merges {sm.Ref}, but Courses sheet is not merged there."));
        }

        return list;
    }

    private static Dictionary<int, TeachingDay> ReadDayColumns(XlsxSheet sheet)
    {
        var map = new Dictionary<int, TeachingDay>();
        TeachingDay? current = null;
        for (var col = 2; col <= Math.Max(sheet.MaxCol, 43); col++)
        {
            var raw = sheet.GetCell(1, col).Trim();
            if (!string.IsNullOrEmpty(raw))
            {
                var parsed = ParseDay(raw);
                if (parsed is not null)
                {
                    current = parsed;
                }
            }

            if (current is { } d)
            {
                map[col] = d;
            }
        }

        return map;
    }

    private static Dictionary<int, int> ReadPeriodColumns(XlsxSheet sheet, Dictionary<int, TeachingDay> dayByCol)
    {
        var map = new Dictionary<int, int>();
        foreach (var col in dayByCol.Keys.Order())
        {
            var raw = sheet.GetCell(2, col).Trim();
            if (int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var p) && p is >= 1 and <= 7)
            {
                map[col] = p;
            }
        }

        return map;
    }

    public static TeachingDay? ParseDay(string raw)
    {
        var t = NormalizeArabic(raw);
        return t switch
        {
            var s when s.Contains("سبت") || s.Contains("saturday") || s == "sat" => TeachingDay.Saturday,
            var s when s.Contains("احد") || s.Contains("sunday") || s == "sun" => TeachingDay.Sunday,
            var s when s.Contains("اثنين") || s.Contains("monday") || s == "mon" => TeachingDay.Monday,
            var s when s.Contains("ثلاثاء") || s.Contains("tuesday") || s == "tue" => TeachingDay.Tuesday,
            var s when s.Contains("اربعاء") || s.Contains("wednesday") || s == "wed" => TeachingDay.Wednesday,
            var s when s.Contains("خميس") || s.Contains("thursday") || s == "thu" => TeachingDay.Thursday,
            _ => null,
        };
    }

    public static ParsedCourseLine ParseCourseLine(string line)
    {
        var working = line.Trim();
        SessionType? explicitType = null;
        var groups = new List<string>();

        // Inspect parenthesized tokens for (LAB), (Sec.), (Sec. G2), (Groups A, B, C), (Group G1)
        working = ParenRegex().Replace(working, m =>
        {
            var inner = m.Groups[1].Value.Trim();
            if (LabTagRegex().IsMatch(inner))
            {
                explicitType = SessionType.Lab;
                return " ";
            }

            var secMatch = SecTagRegex().Match(inner);
            if (secMatch.Success)
            {
                explicitType = SessionType.Tutorial;
                var rest = secMatch.Groups[1].Value.Trim();
                if (!string.IsNullOrEmpty(rest))
                {
                    groups.AddRange(SplitGroupTokens(rest));
                }

                return " ";
            }

            var groupMatch = GroupTagRegex().Match(inner);
            if (groupMatch.Success)
            {
                groups.AddRange(SplitGroupTokens(groupMatch.Groups[1].Value));
                return " ";
            }

            return m.Value;
        });

        working = WhitespaceRegex().Replace(working, " ").Trim().Trim('-', '–', ',');

        string? code = null;
        var codeKey = string.Empty;
        var codeMatch = CourseCodeRegex().Match(working);
        if (codeMatch.Success)
        {
            var letters = codeMatch.Groups[1].Value.ToUpperInvariant();
            var digits = codeMatch.Groups[2].Value;
            var suffix = codeMatch.Groups[3].Value.ToUpperInvariant();
            code = $"{letters} {digits}{suffix}";
            codeKey = $"{letters}{digits}{suffix}";
            working = (working[..codeMatch.Index] + " " + working[(codeMatch.Index + codeMatch.Length)..]).Trim();
        }

        working = WhitespaceRegex().Replace(working, " ").Trim().Trim('-', '–', ',');

        return new ParsedCourseLine(
            line.Trim(),
            code,
            codeKey,
            working,
            explicitType,
            groups.Distinct(StringComparer.OrdinalIgnoreCase).ToList());
    }

    public static IReadOnlyList<ParsedStaffToken> ParseStaffLine(string rawLine)
    {
        if (string.IsNullOrWhiteSpace(rawLine))
        {
            return [];
        }

        // Split slash-separated co-teachers (except "Dr/ Name" where slash is after the prefix).
        var protectedLine = DrSlashPrefixRegex().Replace(rawLine.Trim(), "Dr. ");
        var parts = protectedLine.Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        var result = new List<ParsedStaffToken>();
        foreach (var rawPart in parts)
        {
            var trimmed = WhitespaceRegex().Replace(rawPart, " ").Trim();
            if (string.IsNullOrEmpty(trimmed)) continue;

            // Insert a space when Dr/TA is glued to the first name (e.g. "drwael", "drengy", "drnermen").
            var separated = GluedPrefixRegex().Replace(trimmed, "$1 $2");

            string? roleHint = null;
            var stripped = separated;
            if (DoctorPrefixRegex().IsMatch(stripped))
            {
                roleHint = "Doctor";
                stripped = DoctorPrefixRegex().Replace(stripped, "").Trim();
            }
            else if (TaPrefixRegex().IsMatch(stripped))
            {
                roleHint = "TeachingAssistant";
                stripped = TaPrefixRegex().Replace(stripped, "").Trim();
            }

            stripped = stripped.Replace('.', ' ').Replace('_', ' ');
            stripped = WhitespaceRegex().Replace(stripped, " ").Trim();
            if (string.IsNullOrEmpty(stripped)) continue;

            result.Add(new ParsedStaffToken(trimmed, stripped.ToLowerInvariant(), roleHint));
        }

        return result;
    }

    private static IEnumerable<string> SplitGroupTokens(string text) =>
        text.Split([',', '&', '/'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(g => WhitespaceRegex().Replace(g, " ").Trim())
            .Select(g => GroupPrefixStripRegex().Replace(g, "").Trim())
            .Where(g => !string.IsNullOrEmpty(g));

    private static List<string> SplitCleanLines(string text) =>
        text.Replace("\r\n", "\n").Replace('\r', '\n')
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(l => WhitespaceRegex().Replace(l, " ").Trim())
            .Where(l => !string.IsNullOrEmpty(l))
            .ToList();

    private static string NormalizeArabic(string s) =>
        s.Trim().ToLowerInvariant()
            .Replace('أ', 'ا')
            .Replace('إ', 'ا')
            .Replace('آ', 'ا')
            .Replace('ة', 'ه')
            .Replace(" ", "");

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhitespaceRegex();

    [GeneratedRegex(@"\(([^)]*)\)")]
    private static partial Regex ParenRegex();

    [GeneratedRegex(@"^(lab|laboratory)$", RegexOptions.IgnoreCase)]
    private static partial Regex LabTagRegex();

    [GeneratedRegex(@"^(?:sec(?:tion)?|tut(?:orial)?)\.?\s*(.*)$", RegexOptions.IgnoreCase)]
    private static partial Regex SecTagRegex();

    [GeneratedRegex(@"^groups?\s+(.+)$", RegexOptions.IgnoreCase)]
    private static partial Regex GroupTagRegex();

    [GeneratedRegex(@"^groups?\s+", RegexOptions.IgnoreCase)]
    private static partial Regex GroupPrefixStripRegex();

    [GeneratedRegex(@"(?<![A-Za-z0-9])([A-Za-z]{2,6})[\s.\-]*(\d{3})([A-Za-z]?)(?![A-Za-z0-9])")]
    private static partial Regex CourseCodeRegex();

    [GeneratedRegex(@"^[A-Za-z0-9]{2,6}$")]
    private static partial Regex RoomLikeRegex();

    [GeneratedRegex(@"\b(dr|prof)\s*/\s*", RegexOptions.IgnoreCase)]
    private static partial Regex DrSlashPrefixRegex();

    [GeneratedRegex(@"^(dr|ta)([a-z]{3,})$", RegexOptions.IgnoreCase)]
    private static partial Regex GluedPrefixRegex();

    [GeneratedRegex(@"^(?:dr|prof)\.?\s+", RegexOptions.IgnoreCase)]
    private static partial Regex DoctorPrefixRegex();

    [GeneratedRegex(@"^(?:t\.?\s*a\.?|eng)\.?\s+", RegexOptions.IgnoreCase)]
    private static partial Regex TaPrefixRegex();

    [GeneratedRegex(@"(?:^|[^a-z])(?:dr|drs|ta|tas|staff|doctor|doctors|instructor|instructors)(?:[^a-z]|$)|دكتور|دكاتره|معيد|معيدين", RegexOptions.IgnoreCase)]
    private static partial Regex StaffSheetKeywordRegex();

    [GeneratedRegex(@"(?:^|[^a-z])(?:lec|lecs|lecture|lectures|sec|secs|section|sections|lab|labs|course|courses|schedule|timetable|subject|subjects)(?:[^a-z]|$)|مواد|جدول|محاضرات", RegexOptions.IgnoreCase)]
    private static partial Regex CoursesSheetKeywordRegex();
}
