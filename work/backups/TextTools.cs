using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Moss.Native;

/// <summary>
/// Arabic-aware text layout helpers ported from the reference application
/// (Ocr Md: app/utils/arabic_layout.py and app/utils/post_processor.py).
/// They only reorder, clean and join existing characters; no word is invented or removed.
/// </summary>
public static class TextTools
{
    static readonly Regex ArabicChars = new(@"[\u0600-\u06FF]", RegexOptions.Compiled);
    static readonly Regex LatinChars = new("[a-zA-Z]", RegexOptions.Compiled);

    static int CountArabic(string text) => ArabicChars.Matches(text).Count;
    static int CountLatin(string text) => LatinChars.Matches(text).Count;

    /// <summary>True when extracted PDF text is unusable (missing ToUnicode table or a scan).</summary>
    public static bool IsGarbledArabic(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return true;
        if (text.Count(c => c == '\uFFFD') > 2) return true;

        // Disconnected single Arabic letters, for example "ع م ر ا ن ي ة".
        if (Regex.Matches(text, @"(?:[\u0621-\u064A]\s){3,}").Count >= 2) return true;

        var arabicWords = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Where(w => ArabicChars.IsMatch(w)).ToList();
        if (arabicWords.Count > 10)
        {
            var average = arabicWords.Average(w => w.Length);
            if (average < 2.0) return true;
        }
        return false;
    }

    /// <summary>Removes tatweel and Arabic diacritics and unifies alef/yaa forms.</summary>
    public static string NormalizeArabic(string text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var value = Regex.Replace(text, "\u0640", "");
        value = Regex.Replace(value, "[\u064B-\u0652]", "");
        value = Regex.Replace(value, "[إأآٱ]", "ا");
        value = Regex.Replace(value, "ى", "ي");
        return value;
    }

    /// <summary>Repairs common OCR word splits without changing word order.</summary>
    public static string FixArabicWordBreaks(string text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var value = Regex.Replace(text, "[\u200B-\u200D\uFEFF\uFFFD]", "");
        value = Regex.Replace(value, @"\.([ء-ي])", "$1");
        var joins = new (string Old, string New)[]
        {
            ("التكنو لوجية", "التكنولوجية"), ("التكنو لوجيا", "التكنولوجيا"),
            ("المعـ مارية", "المعمارية"), ("الـ عمارة", "العمارة"),
            ("جـ مهورية", "جمهورية"), ("العـ راق", "العراق"),
            ("المو اصفات", "المواصفات"), ("الموا صفات", "المواصفات"), ("المواصفا ت", "المواصفات"),
            ("المو اصفة", "المواصفة"), ("الموا صفة", "المواصفة"),
            ("المواد الدا خليه", "المواد الداخلية"), ("المواد الدا خلية", "المواد الداخلية"),
            ("الدا خليه", "الداخلية"), ("الدا خلية", "الداخلية")
        };
        foreach (var (oldValue, newValue) in joins) value = value.Replace(oldValue, newValue);
        return value;
    }

    /// <summary>
    /// Rebuilds line order from Windows OCR words. Windows OCR returns the words of an
    /// Arabic line in left-to-right order, so Arabic words are sorted by descending X.
    /// </summary>
    public static string OrderWindowsOcrLines(JsonElement lines, out string rawText)
    {
        var plain = new StringBuilder();
        var composed = new List<string>();
        if (lines.ValueKind != JsonValueKind.Array) { rawText = ""; return ""; }
        foreach (var line in lines.EnumerateArray())
        {
            var lineText = line.TryGetProperty("text", out var t) ? t.GetString() ?? "" : "";
            if (plain.Length > 0) plain.Append('\n');
            plain.Append(lineText);
            if (!line.TryGetProperty("words", out var words) || words.ValueKind != JsonValueKind.Array) continue;

            var compiled = new List<(double X, string Text)>();
            foreach (var word in words.EnumerateArray())
            {
                var text = word.TryGetProperty("text", out var wt) ? wt.GetString() ?? "" : "";
                if (text.Length == 0) continue;
                var x = word.TryGetProperty("x", out var xv) && xv.TryGetDouble(out var xd) ? xd : 0;
                compiled.Add((x, text));
            }
            if (compiled.Count == 0) continue;

            var arabic = CountArabic(lineText);
            var latin = CountLatin(lineText);
            var isArabic = arabic > latin || (arabic >= 3 && latin == 0);
            var ordered = isArabic
                ? compiled.OrderByDescending(word => word.X).Select(word => word.Text)
                : compiled.OrderBy(word => word.X).Select(word => word.Text);
            var joined = string.Join(" ", ordered).Trim();
            if (isArabic)
            {
                joined = FixArabicWordBreaks(joined);
            }
            else
            {
                joined = Regex.Replace(joined, @"(?<=\s)[\u0600-\u06FF](?=\s|$)", "");
                joined = Regex.Replace(joined, @"^[\u0600-\u06FF](?=\s)", "").Trim();
            }
            if (joined.Length > 0) composed.Add(joined);
        }
        rawText = plain.ToString();
        return string.Join("\n", composed);
    }

    /// <summary>
    /// Joins wrapped lines into paragraphs. Blank lines, list markers and heading-like
    /// lines end a paragraph; every original word is kept in its original order.
    /// </summary>
    public static string FormatNeatParagraphs(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        var paragraphs = new List<string>();
        var current = new List<string>();
        void Flush()
        {
            if (current.Count == 0) return;
            paragraphs.Add(string.Join(" ", current));
            current.Clear();
        }
        foreach (var rawLine in lines)
        {
            var line = Regex.Replace(rawLine.Replace('\u00A0', ' '), @"[ \t]+", " ").Trim();
            if (line.Length == 0) { Flush(); continue; }
            var isBullet = Regex.IsMatch(line, @"^(?:[•\-*▪◦]|\d+[.)]|[٠-٩]+[.)])\s+");
            var isHeading = line.Length < 55 && (line.EndsWith(':') || line.EndsWith('：'));
            if (isBullet || isHeading)
            {
                Flush();
                paragraphs.Add(line);
                continue;
            }
            if (current.Count > 0 && current[^1].EndsWith('-') && current[^1].Length > 1)
                current[^1] = current[^1][..^1] + line;
            else
                current.Add(line);
        }
        Flush();
        return string.Join("\n\n", paragraphs.Where(p => p.Trim().Length > 0));
    }

    /// <summary>Primary language of a text: "ar" or "en".</summary>
    public static string DetectPrimaryLanguage(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "ar";
        var arabic = CountArabic(text);
        var latin = CountLatin(text);
        if (latin > arabic && arabic <= 2) return "en";
        if (arabic > 0) return "ar";
        return latin > 0 ? "en" : "ar";
    }

    /// <summary>True when the text is mostly Latin and can use the English OCR pack.</summary>
    public static bool LooksEnglish(string? text) => DetectPrimaryLanguage(text) == "en";
}
