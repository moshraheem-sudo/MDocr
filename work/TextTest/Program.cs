using System.Text.Json;
using Moss.Native;

// Words of the Arabic line as Windows OCR returns them (left to right order).
var words = new[]
{
    new { text = "التعرف", x = 52d }, new { text = "اختبار", x = 361d }, new { text = "-", x = 617d },
    new { text = "بالعالم", x = 689d }, new { text = "مرحبا", x = 940d }
};
var line = JsonSerializer.SerializeToElement(new[]
{
    new { text = "التعرف اختبار - بالعالم مرحبا", words }
});
var ordered = TextTools.OrderWindowsOcrLines(line, out var raw);
Console.WriteLine("ordered: " + ordered);
Console.WriteLine("raw: " + raw);
Console.WriteLine("expected match: " + (ordered == "مرحبا بالعالم - اختبار التعرف"));

var english = JsonSerializer.SerializeToElement(new[]
{
    new { text = "OCR SAMPLE 2026", words = new[] { new { text = "OCR", x = 10d }, new { text = "SAMPLE", x = 90d }, new { text = "2026", x = 190d } } }
});
Console.WriteLine("english: " + TextTools.OrderWindowsOcrLines(english, out _));

var wrapped = "يتناول هذا التقرير أداء محرك التعرف الضوئي\nعلى الحروف عند معالجة المستندات العربية.\n\n1) البند الأول\n2) البند الثاني";
Console.WriteLine("paragraphs:\n" + TextTools.FormatNeatParagraphs(wrapped));
Console.WriteLine("garbled empty: " + TextTools.IsGarbledArabic(""));
Console.WriteLine("garbled good: " + TextTools.IsGarbledArabic("المواصفات الفنية لنظام التعرف الضوئي على الحروف العربية في المستندات"));
Console.WriteLine("garbled disconnected: " + TextTools.IsGarbledArabic("ع م ر ا ن ي ة ت ع ر ف و ت ح ق ق"));
Console.WriteLine("detect: " + TextTools.DetectPrimaryLanguage("OCR SAMPLE 2026") + "/" + TextTools.DetectPrimaryLanguage("مرحبا بالعالم"));
