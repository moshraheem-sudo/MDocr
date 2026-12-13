"""Build a scanned corpus with known ground truth: Arabic, English and mixed pages."""
import json, os
import pymupdf
from reportlab.pdfgen import canvas
from reportlab.pdfbase import pdfmetrics
from reportlab.pdfbase.ttfonts import TTFont
from reportlab.lib.pagesizes import A4
import arabic_reshaper
from bidi.algorithm import get_display

OUT = os.path.join(os.path.dirname(__file__), "corpus")
os.makedirs(OUT, exist_ok=True)
FONT = "C:/Windows/Fonts/arial.ttf"
pdfmetrics.registerFont(TTFont("Ar", FONT))

AR_PAGES = [
    [
        "المواصفات الفنية لنظام التعرف الضوئي على الحروف العربية",
        "يعمل النظام على استخراج النص من الصور والمستندات الممسوحة ضوئيا",
        "ويحافظ على التشكيل والحركات في النص المستخرج دون تغيير",
        "تقارن الأداة بين الاستخراج المباشر للنص المضمن والتعرف عبر الصور",
        "تبلغ دقة التعرف على المستندات المطبوعة نسبة عالية في الاختبارات",
    ],
    [
        "تقرير قياس الأداء لجودة التعرف على النصوص العربية",
        "يقيس الاختبار معدل الخطأ في الحروف ومعدل الخطأ في الكلمات",
        "تستغرق معالجة الصفحة الواحدة أقل من ثانية على المعالج المركزي",
        "يدعم النظام ترتيب الكلمات من اليمين إلى اليسار بشكل صحيح",
        "يحفظ الملف الناتج بترميز يونيكود كامل دون فقدان أي حرف",
    ],
]
EN_PAGES = [
    [
        "Optical Character Recognition Performance Report",
        "The system extracts text from scanned documents and page images",
        "Accuracy is measured as character error rate and word error rate",
        "Processing one page takes less than one second on the CPU",
        "The exported file keeps full Unicode text without loss",
    ],
    [
        "Reading order and paragraph reconstruction",
        "Lines are joined into paragraphs while lists keep their boundaries",
        "Diacritics and punctuation are preserved in the output",
        "Both Arabic and English pages use the same pipeline",
        "Results can be compared engine by engine on the same page",
    ],
]
MIXED_PAGES = [
    [
        "تقرير الأداء Performance Report 2026",
        "Arabic lines read from right to left and English lines from left",
        "بلغ معدل الخطأ في الحروف 2.5 بالمئة على الصفحات المطبوعة",
        "Engine timing is reported in seconds for every page",
        "يدعم النظام المقارنة بين المحركات على نفس الصورة",
    ],
]


def write_pdf(path, pages, arabic):
    c = canvas.Canvas(path, pagesize=A4)
    w, h = A4
    for page in pages:
        c.setFont("Ar", 15)
        y = h - 90
        for line in page:
            if arabic and any("\u0600" <= ch <= "\u06ff" for ch in line):
                shown = get_display(arabic_reshaper.reshape(line))
                c.drawRightString(w - 60, y, shown)
            else:
                c.drawString(60, y, line)
            y -= 34
        c.showPage()
    c.save()


def scanned(src, dst, dpi=300):
    doc = pymupdf.open(src)
    out = pymupdf.open()
    for page in doc:
        pix = page.get_pixmap(dpi=dpi)
        p = out.new_page(width=page.rect.width, height=page.rect.height)
        p.insert_image(p.rect, pixmap=pix)
    out.save(dst)


gt = {}
for name, pages, arabic in (("ar", AR_PAGES, True), ("en", EN_PAGES, False), ("mixed", MIXED_PAGES, True)):
    src = os.path.join(OUT, f"{name}-text.pdf")
    dst = os.path.join(OUT, f"{name}-scan.pdf")
    write_pdf(src, pages, arabic)
    scanned(src, dst)
    gt[name] = pages
    print(name, os.path.getsize(dst), "bytes")

with open(os.path.join(OUT, "ground_truth.json"), "w", encoding="utf-8") as f:
    json.dump(gt, f, ensure_ascii=False, indent=1)
print("files:", sorted(os.listdir(OUT)))
