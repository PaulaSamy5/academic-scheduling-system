using System.Text;

namespace CourseScheduling.Domain.Planning.Chat;

/// <summary>
/// Text helpers for the planner chat: spelling-insensitive Arabic (alef forms, ya/alef-maqsura, ta-marbuta, diacritics, digits) and a
/// sound-based "skeleton" so an Arabic name typed by the administrator (أحمد) matches the Latin name stored for the person (Ahmed).
/// </summary>
public static class ArabicText
{
    public static string Normalize(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (var raw in text.ToLowerInvariant())
        {
            var c = raw;
            if (c is >= 'ً' and <= 'ْ' or 'ٰ' or 'ـ') continue;   // diacritics and tatweel
            if (c is >= '٠' and <= '٩') c = (char)('0' + (c - '٠'));
            else if (c is >= '۰' and <= '۹') c = (char)('0' + (c - '۰'));
            c = c switch
            {
                'أ' or 'إ' or 'آ' or 'ٱ' => 'ا',
                'ى' => 'ي',
                'ة' => 'ه',
                'ئ' or 'ؤ' => 'ء',
                _ => c,
            };
            sb.Append(char.IsLetterOrDigit(c) || c == '\'' ? c : ' ');
        }

        return string.Join(' ', sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    public static string[] Tokens(string normalized) => normalized.Length == 0 ? [] : normalized.Split(' ');

    public static bool IsArabic(string s) => s.Any(c => c is >= '؀' and <= 'ۿ');

    /// <summary>The consonant skeleton of a name, the same for the Arabic and the Latin spelling of it ("أحمد" and "Ahmed" both give "hmd").</summary>
    public static string Skeleton(string word, bool rich = false)
    {
        var w = Normalize(word);
        if (rich) w = w.Replace("aa", "ع");
        var sb = new StringBuilder();
        void Put(char c)
        {
            if (sb.Length == 0 || sb[^1] != c) sb.Append(c);
        }

        for (var i = 0; i < w.Length; i++)
        {
            var c = w[i];
            var first = sb.Length == 0 && i == 0;
            switch (c)
            {
                case 'ا' or 'ء' or 'a' or 'e' or 'i' or 'o' or 'u': break;
                case 'ع': if (rich) Put('3'); break;
                case 'ب' or 'b' or 'p': Put('b'); break;
                case 'ت' or 'ط' or 't': Put('t'); break;
                case 'ث' or 'س' or 'ص' or 's': Put('s'); break;
                case 'ج' or 'g' or 'j': Put('g'); break;
                case 'ح' or 'ه' or 'h': Put('h'); break;
                case 'خ': Put('x'); break;
                case 'د' or 'ض' or 'd': Put('d'); break;
                case 'ذ' or 'ز' or 'ظ' or 'z': Put('z'); break;
                case 'ر' or 'r': Put('r'); break;
                case 'ش': Put('S'); break;
                case 'غ': Put('G'); break;
                case 'ف' or 'f' or 'v': Put('f'); break;
                case 'ق' or 'ك' or 'k' or 'q' or 'c': Put('k'); break;
                case 'ل' or 'l': Put('l'); break;
                case 'م' or 'm': Put('m'); break;
                case 'ن' or 'n': Put('n'); break;
                case 'x': Put('x'); break;
                case 'و' or 'w': if (first || rich) Put('w'); break;
                case 'ي' or 'y': if (first || rich) Put('y'); break;
            }

            // digraphs of the Latin spelling
            if (c == 's' && i + 1 < w.Length && w[i + 1] == 'h') { sb.Length--; Put('S'); i++; }
            else if (c == 'k' && i + 1 < w.Length && w[i + 1] == 'h') { sb.Length--; Put('x'); i++; }
            else if (c == 'g' && i + 1 < w.Length && w[i + 1] == 'h') { sb.Length--; Put('G'); i++; }
            else if (c == 'c' && i + 1 < w.Length && w[i + 1] == 'h') { sb.Length--; Put('S'); i++; }
            else if (c == 't' && i + 1 < w.Length && w[i + 1] == 'h') { i++; }
        }

        // a final ta-marbuta / ha is only a spelling ending ("سارة", "هبة")
        if (sb.Length > 2 && w.Length > 0 && w[^1] == 'ه' && sb[^1] == 'h') sb.Length--;
        return sb.ToString();
    }

    /// <summary>A finer key than the skeleton: it also keeps ayn / double aa (3), ya (y) and waw (w), so Arabic Saad is Saad and Sayed is Sayed. Used only to choose between names whose skeletons are the same.</summary>
    public static string RichKey(string word) => Skeleton(word, true);

    /// <summary>Two skeletons are the same name when equal (two letters or more), or one letter apart for names long enough to allow it.</summary>
    public static bool SameName(string a, string b)
    {
        if (a.Length < 2 || b.Length < 2) return false;
        if (a == b) return true;
        return Math.Min(a.Length, b.Length) >= 4 && Distance(a, b) <= 1;
    }

    private static int Distance(string a, string b)
    {
        var d = new int[a.Length + 1, b.Length + 1];
        for (var i = 0; i <= a.Length; i++) d[i, 0] = i;
        for (var j = 0; j <= b.Length; j++) d[0, j] = j;
        for (var i = 1; i <= a.Length; i++)
        {
            for (var j = 1; j <= b.Length; j++)
            {
                d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
            }
        }

        return d[a.Length, b.Length];
    }
}
