using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace CourseScheduling.Api.Features.ExcelTimetableImport;

public sealed record CellMerge(int StartRow, int StartCol, int EndRow, int EndCol, string Ref)
{
    public bool Contains(int row, int col) => row >= StartRow && row <= EndRow && col >= StartCol && col <= EndCol;
    public int ColSpan => EndCol - StartCol + 1;
    public int RowSpan => EndRow - StartRow + 1;
}

public sealed record XlsxSheet(
    string Name,
    Dictionary<(int Row, int Col), string> Cells,
    IReadOnlyList<CellMerge> Merges,
    int MaxRow,
    int MaxCol)
{
    public string GetCell(int row, int col) => Cells.GetValueOrDefault((row, col), string.Empty);

    public CellMerge? MergeAt(int row, int col) => Merges.FirstOrDefault(m => m.Contains(row, col));
}

/// <summary>
/// Dependency-free .xlsx reader using ZipArchive + XDocument so we preserve exact sheet names, cell addresses,
/// shared strings, inline strings, and merged-cell ranges (<c>&lt;mergeCells&gt;</c>).
/// </summary>
public static partial class XlsxGridReader
{
    private static readonly XNamespace MainNs = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace RelNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

    public static IReadOnlyList<XlsxSheet> ReadWorkbook(Stream stream)
    {
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);

        var sharedStrings = ReadSharedStrings(zip);
        var rels = ReadWorkbookRels(zip);
        var workbookEntry = zip.GetEntry("xl/workbook.xml")
            ?? throw new InvalidDataException("Invalid .xlsx file: missing xl/workbook.xml.");

        var workbookDoc = LoadXml(workbookEntry);
        var sheets = new List<XlsxSheet>();
        foreach (var sheetEl in workbookDoc.Descendants(MainNs + "sheet"))
        {
            var name = sheetEl.Attribute("name")?.Value?.Trim();
            var rId = sheetEl.Attribute(RelNs + "id")?.Value;
            if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(rId) || !rels.TryGetValue(rId, out var target))
            {
                continue;
            }

            var entry = zip.GetEntry(target);
            if (entry is null)
            {
                continue;
            }

            sheets.Add(ParseSheet(name, LoadXml(entry), sharedStrings));
        }

        return sheets;
    }

    public static (int Row, int Col) ParseAddress(string address)
    {
        var m = AddressRegex().Match(address.Trim().ToUpperInvariant());
        if (!m.Success)
        {
            throw new FormatException($"Invalid cell address '{address}'.");
        }

        var col = 0;
        foreach (var ch in m.Groups[1].Value)
        {
            col = (col * 26) + (ch - 'A' + 1);
        }

        var row = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
        return (row, col);
    }

    public static string ToAddress(int row, int col) => $"{ColumnName(col)}{row}";

    public static string ColumnName(int col)
    {
        var sb = new StringBuilder();
        var n = col;
        while (n > 0)
        {
            n--;
            sb.Insert(0, (char)('A' + (n % 26)));
            n /= 26;
        }

        return sb.ToString();
    }

    private static XlsxSheet ParseSheet(string name, XDocument doc, List<string> sharedStrings)
    {
        var cells = new Dictionary<(int Row, int Col), string>();
        int maxRow = 0, maxCol = 0;

        foreach (var c in doc.Descendants(MainNs + "c"))
        {
            var rAttr = c.Attribute("r")?.Value;
            if (string.IsNullOrEmpty(rAttr))
            {
                continue;
            }

            var (row, col) = ParseAddress(rAttr);
            var text = ReadCellText(c, sharedStrings);
            if (!string.IsNullOrWhiteSpace(text))
            {
                cells[(row, col)] = text;
            }

            if (row > maxRow) maxRow = row;
            if (col > maxCol) maxCol = col;
        }

        var merges = new List<CellMerge>();
        foreach (var m in doc.Descendants(MainNs + "mergeCell"))
        {
            var refAttr = m.Attribute("ref")?.Value;
            if (string.IsNullOrWhiteSpace(refAttr))
            {
                continue;
            }

            var parts = refAttr.Split(':');
            if (parts.Length == 2)
            {
                var start = ParseAddress(parts[0]);
                var end = ParseAddress(parts[1]);
                merges.Add(new CellMerge(
                    Math.Min(start.Row, end.Row),
                    Math.Min(start.Col, end.Col),
                    Math.Max(start.Row, end.Row),
                    Math.Max(start.Col, end.Col),
                    refAttr));
            }
        }

        return new XlsxSheet(name, cells, merges, maxRow, maxCol);
    }

    private static string ReadCellText(XElement cell, List<string> sharedStrings)
    {
        var type = cell.Attribute("t")?.Value;
        if (type == "inlineStr")
        {
            var isEl = cell.Element(MainNs + "is");
            if (isEl is null) return string.Empty;
            var directT = isEl.Element(MainNs + "t");
            if (directT is not null) return directT.Value;
            return string.Concat(isEl.Descendants(MainNs + "t").Select(t => t.Value));
        }

        var value = cell.Element(MainNs + "v")?.Value;
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        if (type == "s" && int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var idx)
            && idx >= 0 && idx < sharedStrings.Count)
        {
            return sharedStrings[idx];
        }

        return value;
    }

    private static List<string> ReadSharedStrings(ZipArchive zip)
    {
        var entry = zip.GetEntry("xl/sharedStrings.xml");
        if (entry is null)
        {
            return [];
        }

        var doc = LoadXml(entry);
        return doc.Descendants(MainNs + "si")
            .Select(si => string.Concat(si.Descendants(MainNs + "t").Select(t => t.Value)))
            .ToList();
    }

    private static Dictionary<string, string> ReadWorkbookRels(ZipArchive zip)
    {
        var entry = zip.GetEntry("xl/_rels/workbook.xml.rels");
        if (entry is null)
        {
            return [];
        }

        var doc = LoadXml(entry);
        var rels = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var el in doc.Descendants().Where(e => e.Name.LocalName == "Relationship"))
        {
            var id = el.Attribute("Id")?.Value;
            var target = el.Attribute("Target")?.Value;
            if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(target))
            {
                continue;
            }

            // Normalize "/xl/worksheets/sheet1.xml" and "worksheets/sheet1.xml" to "xl/worksheets/sheet1.xml".
            var normalized = target.Replace('\\', '/').TrimStart('/');
            if (!normalized.StartsWith("xl/", StringComparison.OrdinalIgnoreCase))
            {
                normalized = "xl/" + normalized;
            }

            rels[id] = normalized;
        }

        return rels;
    }

    private static XDocument LoadXml(ZipArchiveEntry entry)
    {
        using var s = entry.Open();
        return XDocument.Load(s);
    }

    [GeneratedRegex(@"^([A-Z]+)(\d+)$")]
    private static partial Regex AddressRegex();
}
