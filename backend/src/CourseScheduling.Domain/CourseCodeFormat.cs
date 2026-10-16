using System.Text.RegularExpressions;

namespace CourseScheduling.Domain;

/// <summary>
/// Normalises and validates Course Codes (R-CRS-03, R-CRS-04).
/// The accepted pattern is configurable; normalisation makes "cos203" and "COS  203" both become "COS 203".
/// </summary>
public sealed partial class CourseCodeFormat
{
    public const string DefaultPattern = @"^[A-Z]{2,6} [0-9]{3}[A-Z]?$";

    private readonly Regex _pattern;

    public CourseCodeFormat(string? pattern = null)
    {
        Pattern = string.IsNullOrWhiteSpace(pattern) ? DefaultPattern : pattern;
        _pattern = new Regex(Pattern, RegexOptions.CultureInvariant);
    }

    public string Pattern { get; }

    public static string Normalize(string code)
    {
        var upper = Whitespace().Replace(code.Trim().ToUpperInvariant(), " ");
        // Insert a single space between the letter prefix and the number when it is missing ("STA302" → "STA 302").
        return LettersThenDigits().Replace(upper, "$1 $2");
    }

    public bool IsValid(string normalizedCode) => _pattern.IsMatch(normalizedCode);

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();

    [GeneratedRegex(@"^([A-Z]+)([0-9])")]
    private static partial Regex LettersThenDigits();
}
