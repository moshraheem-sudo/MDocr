"""Extend the verified Arabic corpus from 2 to 25 pages for ladder levels L3-L5.

Additive only: existing ar-p1.png/ar-p2.png and the first two GT pages are
untouched. Generates ar-p3..ar-p25.png (200 dpi, same A4 rendering as the
existing pages), ar-ladder-scan.pdf (25 scanned pages, 300 dpi images like
ar-scan.pdf), a two-column Arabic sample (ar-2col-scan.pdf) for line-grouping
checks, and extends ground_truth.json (original backed up first).

Deterministic fixture generation only (pymupdf/reportlab): no models, no
network, no application code is executed.
"""
import json
import os
import shutil

import pymupdf
from reportlab.pdfgen import canvas
from reportlab.pdfbase import pdfmetrics
from reportlab.pdfbase.ttfonts import TTFont
from reportlab.lib.pagesizes import A4
import arabic_reshaper
from bidi.algorithm import get_display

HERE = os.path.dirname(__file__)
OUT = os.path.join(HERE, "corpus")
FONT = "C:/Windows/Fonts/arial.ttf"
pdfmetrics.registerFont(TTFont("Ar", FONT))

TOTAL_PAGES = 25


def ladder_page(n: int):
    """Deterministic ground-truth lines for Arabic page n (logical order)."""
    if n % 5 == 0:
        last = f"Engine comparison keeps the number 100{n} in reading order"
    else:
        last = "يبقى النص الأصلي محفوظا كما هو دون أي تغيير أو حذف"
    return [
        f"صفحة الاختبار رقم {n} لقياس دقة التعرف على النص العربي",
        "يتم قياس معدل الخطأ في الحروف والكلمات لكل محرك على حدة",
        f"زمن المعالجة المستهدف أقل من ثانية واحدة للصفحة رقم {n}",
        "تُحفظ ترتيبات الأسطر العربية من اليمين إلى اليسار دون تغيير",
        last,
    ]


def is_arabic_line(line: str) -> bool:
    return any("\u0600" <= ch <= "\u06ff" for ch in line)


def draw_line(c, line: str, x_right: float, y: float, x_left: float):
    if is_arabic_line(line):
        c.drawRightString(x_right, y, get_display(arabic_reshaper.reshape(line)))
    else:
        c.drawString(x_left, y, line)


def write_text_pdf(path, pages):
    """pages: list of pages; each page is a list of (line, x_right, x_left, y)."""
    c = canvas.Canvas(path, pagesize=A4)
    for page in pages:
        c.setFont("Ar", 15)
        for line, x_right, x_left, y in page:
            draw_line(c, line, x_right, y, x_left)
        c.showPage()
    c.save()


def main():
    gt_path = os.path.join(OUT, "ground_truth.json")
    backup = gt_path + ".pre-ladder.bak"
    if not os.path.exists(backup):
        shutil.copyfile(gt_path, backup)
        print("backed up ground_truth.json ->", os.path.basename(backup))
    gt = json.load(open(gt_path, encoding="utf-8"))
    existing_ar = gt["ar"]
    assert len(existing_ar) == 2, f"expected 2 existing Arabic GT pages, got {len(existing_ar)}"

    new_pages = {n: ladder_page(n) for n in range(3, TOTAL_PAGES + 1)}
    w, h = A4

    # 1) ar-p3..ar-p25.png at 200 dpi (match existing ar-p1/p2 rendering).
    for n, lines in sorted(new_pages.items()):
        tmp_pdf = os.path.join(OUT, f"_ladder_tmp_p{n}.pdf")
        write_text_pdf(tmp_pdf, [[(line, w - 60, 60, h - 90 - 34 * i) for i, line in enumerate(lines)]])
        doc = pymupdf.open(tmp_pdf)
        doc[0].get_pixmap(dpi=200).save(os.path.join(OUT, f"ar-p{n}.png"))
        doc.close()
        os.remove(tmp_pdf)
    print("generated ar-p3.png .. ar-p25.png")

    # 2) ar-ladder-scan.pdf: 25 scanned pages (300 dpi images), pages 1-2 use
    #    the untouched existing GT lines, 3-25 the ladder lines.
    all_ar = existing_ar + [new_pages[n] for n in range(3, TOTAL_PAGES + 1)]
    tmp_text = os.path.join(OUT, "_ladder_text.pdf")
    write_text_pdf(tmp_text, [[(line, w - 60, 60, h - 90 - 34 * i) for i, line in enumerate(page)] for page in all_ar])
    src = pymupdf.open(tmp_text)
    out = pymupdf.open()
    for page in src:
        pix = page.get_pixmap(dpi=300)
        p = out.new_page(width=page.rect.width, height=page.rect.height)
        # JPEG q90 embedding keeps a 25-page fixture at a few MB instead of ~650 MB raw.
        p.insert_image(p.rect, stream=pix.tobytes("jpeg", jpg_quality=90))
    out.save(os.path.join(OUT, "ar-ladder-scan.pdf"))
    out.close(); src.close()
    os.remove(tmp_text)
    print("generated ar-ladder-scan.pdf with", len(all_ar), "pages")

    # 3) Two-column Arabic sample (grouping check): reading order = right
    #    column top-to-bottom, then left column top-to-bottom.
    right_col = [
        "العمود الأيمن يبدأ من الأعلى في القراءة العربية",
        "تتابع الأسطر في العمود الأيمن من الأعلى إلى الأسفل",
        "يبقى هذا العمود مستقلا عن العمود الأيسر تماما",
    ]
    left_col = [
        "العمود الأيسر يأتي بعد العمود الأيمن في الترتيب",
        "لا تختلط أسطر العمود الأيسر مع أسطر العمود الأيمن",
        "ينتهي النص عند آخر سطر في العمود الأيسر",
    ]
    col_page = []
    for i, line in enumerate(right_col):
        col_page.append((line, w - 60, 295, h - 90 - 34 * i))
    for i, line in enumerate(left_col):
        col_page.append((line, 290, 60, h - 90 - 34 * i))
    tmp_text = os.path.join(OUT, "_ladder_2col.pdf")
    write_text_pdf(tmp_text, [col_page])
    src = pymupdf.open(tmp_text)
    out = pymupdf.open()
    page = src[0]
    pix = page.get_pixmap(dpi=300)
    p = out.new_page(width=page.rect.width, height=page.rect.height)
    p.insert_image(p.rect, stream=pix.tobytes("jpeg", jpg_quality=90))
    out.save(os.path.join(OUT, "ar-2col-scan.pdf"))
    out.close(); src.close()
    os.remove(tmp_text)
    print("generated ar-2col-scan.pdf")

    # 4) Extend ground truth (existing entries untouched).
    gt["ar"] = all_ar
    gt["ar2col"] = [right_col + left_col]
    with open(gt_path, "w", encoding="utf-8") as f:
        json.dump(gt, f, ensure_ascii=False, indent=1)
    print("ground_truth.json extended:", {k: len(v) for k, v in gt.items()})


if __name__ == "__main__":
    main()
