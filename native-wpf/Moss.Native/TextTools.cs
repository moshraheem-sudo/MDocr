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

    /// <summary>
    /// Configurable centre-y line-grouping layout reconstruction for box-based OCR
    /// (PaddleOCR lines: {text, score, box:[x0,y0,x1,y1]}). Technique adapted from the
    /// OCR Vision AI reference audit: sort fragments by centre-y, group fragments whose
    /// centre-y is within <see cref="LineGroupingFactor"/> × average box height of the
    /// running row centre, then order each row right-to-left for Arabic-majority rows
    /// and left-to-right otherwise. A large horizontal gap inside a row starts a new
    /// segment so multi-column layouts are not interleaved. Characters are never
    /// altered: only ordering changes, and text stays in logical Unicode order.
    /// Effectiveness on Arabic/mixed documents is pending the controlled test ladder.
    /// </summary>
    public static double LineGroupingFactor { get; set; } = 0.6;

    public static string GroupBoxesToLines(JsonElement lines, double? factor = null)
    {
        if (lines.ValueKind != JsonValueKind.Array) return "";
        var boxes = new List<(string Text, double Cx, double Cy, double H, double X0, double X1)>();
        foreach (var line in lines.EnumerateArray())
        {
            var text = line.TryGetProperty("text", out var tp) && tp.ValueKind == JsonValueKind.String ? tp.GetString() ?? "" : "";
            if (string.IsNullOrWhiteSpace(text)) continue;
            double x0 = 0, y0 = 0, x1 = 0, y1 = 0;
            if (line.TryGetProperty("box", out var b) && b.ValueKind == JsonValueKind.Array && b.GetArrayLength() >= 4)
            {
                x0 = b[0].GetDouble(); y0 = b[1].GetDouble(); x1 = b[2].GetDouble(); y1 = b[3].GetDouble();
            }
            boxes.Add((text.Trim(), (x0 + x1) / 2, (y0 + y1) / 2, Math.Max(1, Math.Abs(y1 - y0)), Math.Min(x0, x1), Math.Max(x0, x1)));
        }
        if (boxes.Count == 0) return "";

        var threshold = Math.Max(2.0, boxes.Average(b => b.H) * (factor ?? LineGroupingFactor));
        var averageHeight = boxes.Average(b => b.H);
        boxes.Sort((a, b) => a.Cy.CompareTo(b.Cy));

        var rows = new List<List<(string Text, double Cx, double Cy, double H, double X0, double X1)>>();
        var current = new List<(string Text, double Cx, double Cy, double H, double X0, double X1)> { boxes[0] };
        var anchorCy = boxes[0].Cy;
        foreach (var box in boxes.Skip(1))
        {
            if (Math.Abs(box.Cy - anchorCy) <= threshold) { current.Add(box); anchorCy = (anchorCy + box.Cy) / 2; }
            else { rows.Add(current); current = new List<(string Text, double Cx, double Cy, double H, double X0, double X1)> { box }; anchorCy = box.Cy; }
        }
        rows.Add(current);

        var result = new List<string>();
        foreach (var row in rows)
        {
            var byX = row.OrderBy(b => b.X0).ToList();
            var segments = new List<List<(string Text, double Cx, double Cy, double H, double X0, double X1)>>
            {
                new List<(string Text, double Cx, double Cy, double H, double X0, double X1)> { byX[0] }
            };
            for (var i = 1; i < byX.Count; i++)
            {
                if (byX[i].X0 - segments[^1][^1].X1 > averageHeight * 4) segments.Add(new List<(string Text, double Cx, double Cy, double H, double X0, double X1)>());
                segments[^1].Add(byX[i]);
            }
            foreach (var segment in segments)
            {
                var arabic = segment.Sum(s => CountArabic(s.Text));
                var latin = segment.Sum(s => CountLatin(s.Text));
                var ordered = arabic > 0 && arabic >= latin ? segment.OrderByDescending(s => s.Cx) : segment.OrderBy(s => s.Cx);
                result.Add(string.Join(" ", ordered.Select(s => s.Text)));
            }
        }
        return string.Join("\n", result.Where(line => line.Length > 0));
    }

    /// <summary>True when the text is mostly Latin and can use the English OCR pack.</summary>
    public static bool LooksEnglish(string? text) => DetectPrimaryLanguage(text) == "en";
}
