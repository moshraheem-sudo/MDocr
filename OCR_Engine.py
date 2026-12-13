"""Small, dependency-free OCR result normalization and text helpers.

Native UI and the installed OCRia engine remain in C#/Rust. Optional secondary
engine adapters can implement recognize(image, language) and return text/boxes.
"""
from __future__ import annotations

from dataclasses import dataclass
from time import perf_counter
from typing import Any, Callable, Sequence


@dataclass(frozen=True)
class OCRResult:
    text: str
    boxes: tuple[Any, ...]
    elapsed_seconds: float
    engine: str
    error: str | None = None


def normalize_text(value: str | None) -> str:
    """Normalize line endings and Unicode composition without reordering text."""
    import unicodedata
    return unicodedata.normalize("NFC", (value or "").replace("\r\n", "\n").replace("\r", "\n")).strip()


def run_adapter(name: str, recognize: Callable[..., Any], image: Any, language: str = "auto") -> OCRResult:
    """Call one explicitly selected adapter; preserve genuine adapter errors."""
    started = perf_counter()
    try:
        raw = recognize(image, language=language)
        if isinstance(raw, str):
            text, boxes = raw, ()
        else:
            text = raw.get("text", "")
            boxes = tuple(raw.get("boxes") or ())
        return OCRResult(normalize_text(text), boxes, perf_counter() - started, name)
    except Exception as exc:
        return OCRResult("", (), perf_counter() - started, name, f"{type(exc).__name__}: {exc}")


def join_wrapped_lines(lines: Sequence[str]) -> str:
    """Join adjacent nonempty lines with spaces, retaining every source word."""
    return " ".join(part.strip() for part in lines if part and part.strip())
