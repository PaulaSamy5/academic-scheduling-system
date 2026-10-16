using System.Text.RegularExpressions;
using CourseScheduling.Domain;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.DocumentLayoutAnalysis.WordExtractor;

namespace CourseScheduling.Api.Features.TimetableImport;

/// <summary>
/// Reads a timetable PDF laid out as one table per student group: days down the side, the seven teaching
/// periods across the top, and one cell per class.
///
/// It works from the page geometry rather than from the text order, because a cell's column span IS the
/// session's period count — the single piece of information that cannot be recovered from text alone.
/// Three details of this layout drive the implementation:
/// a merged cell has no internal rule, so cell edges come from the vertical rules that actually cross each
/// row; one page can hold the end of one table and the start of the next, so a row is governed by the last
/// header above it; and one cell sometimes stacks two classes that run side by side for different halves
/// of a group.
///
/// It is deterministic (R-NOAI-01): no AI, no network, no guessing beyond the rules written here.
/// </summary>
public sealed class PdfTimetableParser
{
    private static readonly string[] DayNames = Enum.GetNames<TeachingDay>();
    private static readonly Regex CourseCode = new(@"\b([A-Z]{2,4})\s*[- ]?\s*(\d{3})\b", RegexOptions.Compiled);
    private static readonly Regex CohortTitle = new(@"^Level\s*([1-4])\s*[-–—]?\s*\(?\s*([A-Za-z]{1,3})\s*\)?$", RegexOptions.Compiled);
    private static readonly Regex StaffLine = new(@"^\(?\s*(Dr|T\.?\s*A|TA)\b\s*[./:]?\s*(.*)$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex NameTail = new(@"^[A-Za-z][A-Za-z\s.'-]*$", RegexOptions.Compiled);
    private static readonly Regex RoomToken = new(@"\b[A-Za-z]?\d{2,3}\b", RegexOptions.Compiled);
    private static readonly Regex LabMarker = new(@"\(\s*LAB\s*\)", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex SectionMarker = new(@"\(\s*Sec\.?[^)]*\)", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex GroupMarker = new(@"\(\s*Group\s+([A-Za-z0-9]+)\s*\)", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex SplitDoctors = new(@"/\s*(?:Dr|T\.?\s*A)\.?\s*", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <param name="knownRoomCodes">Room codes from the database, so a room is recognised rather than guessed.</param>
    public ParseResult Parse(Stream pdf, IReadOnlySet<string> knownRoomCodes)
    {
        var cells = new List<ParsedCell>();
        var notes = new List<string>();

        using var document = PdfDocument.Open(pdf);
        var extractor = NearestNeighbourWordExtractor.Instance;

        string? documentTitle = null;
        HeaderGeometry? carriedGeometry = null;
        var carriedTitles = new List<string>();
        string? cohort = null;

        for (var pageNumber = 1; pageNumber <= document.NumberOfPages; pageNumber++)
        {
            var page = document.GetPage(pageNumber);
            var words = ReadWords(page, extractor);
            if (words.Count == 0)
            {
                continue;
            }

            // The heading of the first page names what the timetable is for, e.g. "Business Technology
            // Department — Fall Timetable". It seeds the programme name, which the scheduler can override.
            documentTitle ??= words.GroupBy(w => Math.Round(w.Baseline / 3)).OrderBy(g => g.Key)
                .Select(g => string.Join(" ", g.OrderBy(w => w.X0).Select(w => w.Text)).Trim())
                .FirstOrDefault(t => t.Length > 8);

            var rectangles = ReadFilledRectangles(page);
            var headers = ReadHeaders(page, rectangles, words);

            // A title printed at the foot of a page belongs to the table that starts below it, which may be on
            // the next page, so unconsumed titles carry forward.
            var pending = carriedTitles.Select(name => (Y: double.MinValue, Name: name))
                .Concat(ReadCohortTitles(words))
                .ToList();
            carriedTitles.Clear();

            foreach (var row in ReadDayRows(rectangles, words, headers, carriedGeometry))
            {
                while (pending.Count > 0 && pending[0].Y < row.Top)
                {
                    cohort = pending[0].Name;
                    pending.RemoveAt(0);
                }

                var boundaries = CellBoundaries(page, row);
                for (var i = 0; i + 1 < boundaries.Count; i++)
                {
                    var (left, right) = (boundaries[i], boundaries[i + 1]);
                    var inCell = words
                        .Where(w => w.Top > row.Top && w.Top < row.Bottom
                                    && (w.X0 + w.X1) / 2 >= left && (w.X0 + w.X1) / 2 <= right)
                        .ToList();
                    if (inCell.Count == 0)
                    {
                        continue;
                    }

                    var startPeriod = Array.FindIndex(row.Columns, x => Math.Abs(x - left) < 0.5) + 1;
                    var periodCount = row.Columns
                        .Where((_, index) => index > 0 && index < row.Columns.Length - 1)
                        .Count(x => x > left + 2 && x < right - 2) + 1;
                    if (startPeriod < 1 || periodCount < 1)
                    {
                        continue;
                    }

                    foreach (var block in SplitStackedClasses(TextLines(inCell)))
                    {
                        var cell = ReadCell(block, knownRoomCodes);
                        if (cell is null)
                        {
                            continue;
                        }

                        cells.Add(cell with
                        {
                            Page = pageNumber,
                            Cohort = cohort,
                            Day = row.Day,
                            StartPeriod = startPeriod,
                            PeriodCount = periodCount,
                        });
                    }
                }
            }

            carriedTitles.AddRange(pending.Select(t => t.Name));
            if (headers.Count > 0)
            {
                carriedGeometry = headers[^1];
            }
        }

        if (cells.Count == 0)
        {
            notes.Add("No timetable rows were found. The file does not look like a timetable with days down the side and periods across the top.");
        }

        return new ParseResult(cells, notes, documentTitle);
    }

    // ---------------------------------------------------------------- text

    /// <summary>
    /// Words carry their baseline, not their glyph top: a glyph's top varies with the character ('T' sits
    /// higher than 'u'), so grouping by top shreds a line into pieces.
    /// </summary>
    private static List<Word> ReadWords(Page page, NearestNeighbourWordExtractor extractor) =>
        extractor.GetWords(page.Letters)
            .Where(w => !string.IsNullOrWhiteSpace(w.Text) && w.Letters.Count > 0)
            .Select(w => new Word(
                w.Text,
                w.BoundingBox.Left,
                w.BoundingBox.Right,
                page.Height - w.BoundingBox.Top,
                page.Height - w.Letters[0].StartBaseLine.Y))
            .ToList();

    private static List<string> TextLines(IEnumerable<Word> words) =>
        words
            .GroupBy(w => Math.Round(w.Baseline / 4))
            .OrderBy(g => g.Key)
            .Select(g => string.Join(" ", g.OrderBy(w => w.X0).Select(w => w.Text)))
            .ToList();

    private static List<(double Y, string Name)> ReadCohortTitles(List<Word> words)
    {
        var titles = new List<(double Y, string Name)>();
        foreach (var line in words.GroupBy(w => Math.Round(w.Baseline / 3)))
        {
            var text = string.Join(" ", line.OrderBy(w => w.X0).Select(w => w.Text)).Trim();
            var match = CohortTitle.Match(Regex.Replace(text, @"\s+", " "));
            if (match.Success)
            {
                titles.Add((line.Min(w => w.Top), $"Level {match.Groups[1].Value} ({match.Groups[2].Value.ToUpperInvariant()})"));
            }
        }

        titles.Sort((a, b) => a.Y.CompareTo(b.Y));
        return titles;
    }

    // ---------------------------------------------------------------- geometry

    private static List<Rect> ReadFilledRectangles(Page page)
    {
        var rectangles = new List<Rect>();
        foreach (var path in page.Paths)
        {
            foreach (var subpath in path)
            {
                if (!subpath.IsDrawnAsRectangle || !path.IsFilled)
                {
                    continue;
                }

                var box = Bounds(subpath);
                if (box is not { } r || r.Width <= 2 || r.Height <= 2 || r.Width > page.Width * 0.95)
                {
                    continue;
                }

                rectangles.Add(new Rect(r.Left, r.Right, page.Height - r.Top, page.Height - r.Bottom));
            }
        }

        return rectangles;
    }

    /// <summary>
    /// The header row is the one whose first cell reads "Day / Time". Its column edges come from that row's
    /// own rectangles, never from the page as a whole: two tables of different widths can share a page.
    /// </summary>
    private static List<HeaderGeometry> ReadHeaders(Page page, List<Rect> rectangles, List<Word> words)
    {
        var headers = new List<HeaderGeometry>();
        foreach (var rect in rectangles)
        {
            var text = string.Join(" ", words
                .Where(w => w.X0 >= rect.X0 - 1 && w.X1 <= rect.X1 + 1 && w.Top > rect.Top && w.Top < rect.Bottom)
                .OrderBy(w => w.X0)
                .Select(w => w.Text));
            if (!text.Contains("Day", StringComparison.OrdinalIgnoreCase) ||
                !text.Contains("Time", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var rest = rectangles
                .Where(q => Math.Abs(q.Top - rect.Top) < 4 && q.X0 > rect.X1 - 3)
                .OrderBy(q => q.X0)
                .ToList();
            if (rest.Count < 5)
            {
                continue;
            }

            var columns = new List<double> { rest[0].X0 };
            columns.AddRange(rest.Select(q => q.X1));
            headers.Add(new HeaderGeometry(columns.ToArray(), rect.X0, rect.X1, rect.Bottom));
        }

        headers.Sort((a, b) => a.HeaderBottom.CompareTo(b.HeaderBottom));
        return headers;
    }

    /// <summary>Each day is a rectangle in the day-name column, governed by the last header above it.</summary>
    private static List<DayRow> ReadDayRows(
        List<Rect> rectangles, List<Word> words, List<HeaderGeometry> headers, HeaderGeometry? carried)
    {
        var rows = new List<DayRow>();
        foreach (var rect in rectangles)
        {
            var governing = headers.LastOrDefault(h => h.HeaderBottom <= rect.Top + 2) ?? carried;
            if (governing is null ||
                Math.Abs(rect.X0 - governing.DayX0) > 3 ||
                Math.Abs(rect.X1 - governing.DayX1) > 3)
            {
                continue;
            }

            var label = string.Join(" ", words
                .Where(w => w.Top > rect.Top && w.Top < rect.Bottom && w.X0 >= rect.X0 - 1 && w.X1 <= rect.X1 + 1)
                .Select(w => w.Text));
            var day = DayNames.FirstOrDefault(d => label.Contains(d, StringComparison.OrdinalIgnoreCase));
            if (day is not null)
            {
                rows.Add(new DayRow(rect.Top, rect.Bottom, Enum.Parse<TeachingDay>(day), governing.Columns, governing.DayX1));
            }
        }

        rows.Sort((a, b) => a.Top.CompareTo(b.Top));
        return rows;
    }

    /// <summary>
    /// Cell edges for one row: the vertical rules that cross it, snapped to the column grid. A merged cell
    /// simply has no rule inside it, which is what makes the span measurable.
    /// </summary>
    private static List<double> CellBoundaries(Page page, DayRow row)
    {
        var edges = new List<double> { row.Columns[0], row.Columns[^1] };
        foreach (var path in page.Paths)
        {
            foreach (var subpath in path)
            {
                var box = Bounds(subpath);
                if (box is not { } r || r.Width >= 1.0)
                {
                    continue;
                }

                var top = page.Height - r.Top;
                var bottom = page.Height - r.Bottom;
                if (top >= row.Bottom - 2 || bottom <= row.Top + 2 || r.Left <= row.DayX1 - 3)
                {
                    continue;
                }

                var nearest = row.Columns.MinBy(c => Math.Abs(c - r.Left));
                if (Math.Abs(nearest - r.Left) <= 4)
                {
                    edges.Add(nearest);
                }
            }
        }

        return Dedupe(edges);
    }

    private static PdfRectangle? Bounds(PdfSubpath subpath)
    {
        try
        {
            return subpath.GetBoundingRectangle();
        }
        catch
        {
            return null;
        }
    }

    private static List<double> Dedupe(IEnumerable<double> values)
    {
        var result = new List<double>();
        foreach (var value in values.OrderBy(v => v))
        {
            if (result.Count == 0 || value - result[^1] > 3)
            {
                result.Add(value);
            }
        }

        return result;
    }

    // ---------------------------------------------------------------- cell contents

    /// <summary>
    /// One cell can hold two classes running at the same time for different halves of a group. Where a cell
    /// carries more than one course code, it is cut after the room line, which always closes a class.
    /// </summary>
    private static List<List<string>> SplitStackedClasses(List<string> lines)
    {
        var codeLines = lines.Index().Where(x => CourseCode.IsMatch(x.Item)).Select(x => x.Index).ToList();
        if (codeLines.Count < 2)
        {
            return [lines];
        }

        var cuts = new List<int>();
        for (var i = 0; i + 1 < codeLines.Count; i++)
        {
            var (from, to) = (codeLines[i], codeLines[i + 1]);
            var lastRoom = -1;
            for (var j = from; j < to; j++)
            {
                if (RoomToken.IsMatch(lines[j].Trim()) && lines[j].Trim().Length <= 4)
                {
                    lastRoom = j;
                }
            }

            cuts.Add(lastRoom >= 0 ? lastRoom + 1 : to);
        }

        var blocks = new List<List<string>>();
        var start = 0;
        foreach (var cut in cuts.Distinct().Order().Append(lines.Count))
        {
            if (cut > start)
            {
                blocks.Add(lines[start..cut]);
            }

            start = cut;
        }

        return blocks.Count > 0 ? blocks : [lines];
    }

    private static ParsedCell? ReadCell(List<string> lines, IReadOnlySet<string> knownRoomCodes)
    {
        var raw = Regex.Replace(string.Join(" ", lines), @"\s+", " ").Trim();
        if (raw.Length == 0 || raw.Replace(".", "").Equals("BREAK", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var code = CourseCode.Match(raw);
        var courseCode = code.Success ? $"{code.Groups[1].Value.ToUpperInvariant()} {code.Groups[2].Value}" : null;
        var courseName = code.Success ? raw[..code.Index].Trim(' ', '-', '–', '—') : null;

        var staff = ReadStaff(lines, knownRoomCodes);

        // Find the room with the course code cut out by position, so a course held in a room that repeats its
        // own number (ECO 101 in room 101) still finds it.
        var scan = code.Success ? raw[..code.Index] + "  " + raw[(code.Index + code.Length)..] : raw;
        string? room = null;
        foreach (Match m in RoomToken.Matches(scan))
        {
            if (knownRoomCodes.Contains(m.Value.ToUpperInvariant()))
            {
                room = m.Value.ToUpperInvariant();
            }
        }

        string? unmatchedRoom = null;
        if (room is null)
        {
            var leftovers = Regex.Matches(scan, @"(?<![A-Za-z])\d{1,3}\b").Select(m => m.Value).ToList();
            unmatchedRoom = leftovers.Count > 0 ? leftovers[^1] : null;
        }

        var groupMarker = GroupMarker.Match(raw);
        var sectionMarker = SectionMarker.Match(raw);

        return new ParsedCell(
            Page: 0,
            Cohort: null,
            Day: TeachingDay.Saturday,
            StartPeriod: 0,
            PeriodCount: 0,
            RawText: raw,
            CourseCode: courseCode,
            CourseName: string.IsNullOrWhiteSpace(courseName) ? null : courseName,
            Staff: staff,
            RoomCode: room,
            UnmatchedRoomToken: unmatchedRoom,
            IsLabMarker: LabMarker.IsMatch(raw),
            SectionMarker: sectionMarker.Success ? sectionMarker.Value : null,
            GroupMarker: groupMarker.Success ? groupMarker.Groups[1].Value.ToUpperInvariant() : null);
    }

    private static List<ParsedStaff> ReadStaff(List<string> lines, IReadOnlySet<string> knownRoomCodes)
    {
        var staff = new List<ParsedStaff>();
        (bool IsDoctor, string Name)? pending = null;

        void Flush()
        {
            if (pending is { } p && !string.IsNullOrWhiteSpace(p.Name))
            {
                // "Dr.ghada/Dr.Reham" is two doctors sharing a line (R-STF-11 allows several staff).
                foreach (var part in SplitDoctors.Split(p.Name))
                {
                    var name = part.Trim(' ', '/', '.', ':', ')', '-');
                    if (name.Length > 0)
                    {
                        staff.Add(new ParsedStaff(p.IsDoctor, name));
                    }
                }
            }

            pending = null;
        }

        foreach (var rawLine in lines)
        {
            var line = rawLine.Trim();
            if (line.Length == 0)
            {
                continue;
            }

            var match = StaffLine.Match(line);
            if (match.Success)
            {
                Flush();
                var name = Regex.Replace(match.Groups[2].Value, @"\(.*?\)", "").Trim();
                name = Regex.Replace(name, @"\s+[A-Za-z]?\d{2,3}$", "").Trim();
                pending = (match.Groups[1].Value.StartsWith("Dr", StringComparison.OrdinalIgnoreCase), name);
                continue;
            }

            // Only a single word continues a wrapped surname ("T.A Omar" / "khorshed"). Anything longer is the
            // course title, which some cells print below the teacher rather than above.
            if (pending is not null
                && line.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length == 1
                && NameTail.IsMatch(line)
                && !knownRoomCodes.Contains(line.ToUpperInvariant())
                && !CourseCode.IsMatch(line))
            {
                pending = (pending.Value.IsDoctor, $"{pending.Value.Name} {line}".Trim());
                continue;
            }

            Flush();
        }

        Flush();
        return staff;
    }

    private sealed record Word(string Text, double X0, double X1, double Top, double Baseline);

    private sealed record Rect(double X0, double X1, double Top, double Bottom);

    private sealed record HeaderGeometry(double[] Columns, double DayX0, double DayX1, double HeaderBottom);

    private sealed record DayRow(double Top, double Bottom, TeachingDay Day, double[] Columns, double DayX1);
}

public sealed record ParsedStaff(bool IsDoctor, string Name);

public sealed record ParsedCell(
    int Page,
    string? Cohort,
    TeachingDay Day,
    int StartPeriod,
    int PeriodCount,
    string RawText,
    string? CourseCode,
    string? CourseName,
    IReadOnlyList<ParsedStaff> Staff,
    string? RoomCode,
    string? UnmatchedRoomToken,
    bool IsLabMarker,
    string? SectionMarker,
    string? GroupMarker);

public sealed record ParseResult(IReadOnlyList<ParsedCell> Cells, IReadOnlyList<string> Notes, string? DocumentTitle);
