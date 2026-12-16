"""Arabic Presentation Forms-B shaper and Silksong tag-aware RTL line wrapper."""

from __future__ import annotations

import re
import sys

# Map Arabic base letters to (isolated, final, initial, medial) in Presentation Forms-B.
# None means that contextual form does not exist (non-joining or right-joining only).
_ARABIC_FORMS: dict[int, tuple[int, int | None, int | None, int | None]] = {
    0x0621: (0xFE80, None, None, None),        # ء hamza
    0x0622: (0xFE81, 0xFE82, None, None),      # آ alef madda
    0x0623: (0xFE83, 0xFE84, None, None),      # أ alef hamza above
    0x0624: (0xFE85, 0xFE86, None, None),      # ؤ waw hamza
    0x0625: (0xFE87, 0xFE88, None, None),      # إ alef hamza below
    0x0626: (0xFE89, 0xFE8A, 0xFE8B, 0xFE8C),  # ئ yeh hamza
    0x0627: (0xFE8D, 0xFE8E, None, None),      # ا alef
    0x0628: (0xFE8F, 0xFE90, 0xFE91, 0xFE92),  # ب beh
    0x0629: (0xFE93, 0xFE94, None, None),      # ة teh marbuta
    0x062A: (0xFE95, 0xFE96, 0xFE97, 0xFE98),  # ت teh
    0x062B: (0xFE99, 0xFE9A, 0xFE9B, 0xFE9C),  # ث theh
    0x062C: (0xFE9D, 0xFE9E, 0xFE9F, 0xFEA0),  # ج jeem
    0x062D: (0xFEA1, 0xFEA2, 0xFEA3, 0xFEA4),  # ح hah
    0x062E: (0xFEA5, 0xFEA6, 0xFEA7, 0xFEA8),  # خ khah
    0x062F: (0xFEA9, 0xFEAA, None, None),      # د dal
    0x0630: (0xFEAB, 0xFEAC, None, None),      # ذ thal
    0x0631: (0xFEAD, 0xFEAE, None, None),      # ر reh
    0x0632: (0xFEAF, 0xFEB0, None, None),      # ز zain
    0x0633: (0xFEB1, 0xFEB2, 0xFEB3, 0xFEB4),  # س seen
    0x0634: (0xFEB5, 0xFEB6, 0xFEB7, 0xFEB8),  # ش sheen
    0x0635: (0xFEB9, 0xFEBA, 0xFEBB, 0xFEBC),  # ص sad
    0x0636: (0xFEBD, 0xFEBE, 0xFEBF, 0xFEC0),  # ض dad
    0x0637: (0xFEC1, 0xFEC2, 0xFEC3, 0xFEC4),  # ط tah
    0x0638: (0xFEC5, 0xFEC6, 0xFEC7, 0xFEC8),  # ظ zah
    0x0639: (0xFEC9, 0xFECA, 0xFECB, 0xFECC),  # ع ain
    0x063A: (0xFECD, 0xFECE, 0xFECF, 0xFED0),  # غ ghain
    0x0640: (0x0640, 0x0640, 0x0640, 0x0640),  # ـ tatweel
    0x0641: (0xFED1, 0xFED2, 0xFED3, 0xFED4),  # ف feh
    0x0642: (0xFED5, 0xFED6, 0xFED7, 0xFED8),  # ق qaf
    0x0643: (0xFED9, 0xFEDA, 0xFEDB, 0xFEDC),  # ك kaf
    0x0644: (0xFEDD, 0xFEDE, 0xFEDF, 0xFEE0),  # ل lam
    0x0645: (0xFEE1, 0xFEE2, 0xFEE3, 0xFEE4),  # م meem
    0x0646: (0xFEE5, 0xFEE6, 0xFEE7, 0xFEE8),  # ن noon
    0x0647: (0xFEE9, 0xFEEA, 0xFEEB, 0xFEEC),  # ه heh
    0x0648: (0xFEED, 0xFEEE, None, None),      # و waw
    0x0649: (0xFEEF, 0xFEF0, None, None),      # ى alef maksura
    0x064A: (0xFEF1, 0xFEF2, 0xFEF3, 0xFEF4),  # ي yeh
}

# Lam (0x0644) + Alef variants -> (isolated_ligature, final_ligature)
_LAM_ALEF: dict[int, tuple[int, int]] = {
    0x0622: (0xFEF5, 0xFEF6),  # لآ
    0x0623: (0xFEF7, 0xFEF8),  # لأ
    0x0625: (0xFEF9, 0xFEFA),  # لإ
    0x0627: (0xFEFB, 0xFEFC),  # لا
}

# Tashkeel / Arabic combining marks to strip so shaping & rendering remain clean
_TASHKEEL = set(range(0x064B, 0x0660)) | {0x0670}

_TAG_SPLIT_RE = re.compile(r"(<(?:h?page(?:=[^>]*)?|br)>|\n)")
_HAS_ARABIC_RE = re.compile(r"[\u0600-\u06FF]")
_LTR_RUN_RE = re.compile(
    r"(\{\d+\}|[A-Za-z0-9][A-Za-z0-9'’._:/-]*(?:\s+[A-Za-z0-9][A-Za-z0-9'’._:/-]*)*)"
)

_MIRROR_PAIRS = {
    "(": ")",
    ")": "(",
    "[": "]",
    "]": "[",
    "«": "»",
    "»": "«",
}


def strip_tashkeel(text: str) -> str:
    """Remove Arabic combining diacritics so glyph joining stays clean."""
    return "".join(ch for ch in text if ord(ch) not in _TASHKEEL)


def _joins_prev(cp: int) -> bool:
    forms = _ARABIC_FORMS.get(cp)
    return forms is not None and forms[1] is not None


def _joins_next(cp: int) -> bool:
    forms = _ARABIC_FORMS.get(cp)
    return forms is not None and forms[2] is not None


def shape_arabic(text: str) -> str:
    """Convert logical Arabic characters into contextual Presentation Forms-B."""
    clean = strip_tashkeel(text)
    # Pre-merge Lam + Alef into virtual sentinel tuples or process via lookahead
    tokens: list[tuple[int, int | None]] = []
    i = 0
    n = len(clean)
    while i < n:
        cp = ord(clean[i])
        if cp == 0x0644 and i + 1 < n and ord(clean[i + 1]) in _LAM_ALEF:
            tokens.append((cp, ord(clean[i + 1])))
            i += 2
        else:
            tokens.append((cp, None))
            i += 1

    out: list[str] = []
    m = len(tokens)
    for idx, (cp, alef_cp) in enumerate(tokens):
        prev_connects = idx > 0 and tokens[idx - 1][1] is None and _joins_next(tokens[idx - 1][0])
        if alef_cp is not None:
            iso_lig, fin_lig = _LAM_ALEF[alef_cp]
            out.append(chr(fin_lig if prev_connects else iso_lig))
            continue

        forms = _ARABIC_FORMS.get(cp)
        if forms is None:
            out.append(chr(cp))
            continue

        next_connects = idx + 1 < m and _joins_prev(tokens[idx + 1][0])
        iso, fin, ini, med = forms
        if prev_connects and next_connects and med is not None:
            out.append(chr(med))
        elif prev_connects and fin is not None:
            out.append(chr(fin))
        elif next_connects and ini is not None:
            out.append(chr(ini))
        else:
            out.append(chr(iso))
    return "".join(out)


def _reverse_line_rtl(line: str) -> str:
    """Shape Arabic text and reorder a single wrapped line for visual RTL display."""
    if not _HAS_ARABIC_RE.search(line):
        return line

    shaped = shape_arabic(line)
    # Tokenize into atomic LTR chunks vs single Arabic/neutral characters
    visual_units: list[str] = []
    pos = 0
    for match in _LTR_RUN_RE.finditer(shaped):
        start, end = match.span()
        for ch in shaped[pos:start]:
            visual_units.append(_MIRROR_PAIRS.get(ch, ch))
        visual_units.append(match.group(0))
        pos = end
    for ch in shaped[pos:]:
        visual_units.append(_MIRROR_PAIRS.get(ch, ch))

    visual_units.reverse()
    return "".join(visual_units)


def _wrap_logical_words(segment: str, max_chars: int) -> list[str]:
    """Word-wrap logical text into lines of at most max_chars characters."""
    words = segment.strip().split(" ")
    lines: list[str] = []
    cur: list[str] = []
    cur_len = 0
    for word in words:
        if not word:
            continue
        add_len = len(word) if not cur else len(word) + 1
        if cur and cur_len + add_len > max_chars:
            lines.append(" ".join(cur))
            cur = [word]
            cur_len = len(word)
        else:
            cur.append(word)
            cur_len += add_len
    if cur:
        lines.append(" ".join(cur))
    return lines if lines else [""]


def process_silksong_text(text: str, max_chars: int = 44) -> str:
    """Wrap, shape, and visually reverse Arabic text while preserving Silksong tags."""
    if not text:
        return text
    if not _HAS_ARABIC_RE.search(text):
        return text

    parts = _TAG_SPLIT_RE.split(text)
    out_parts: list[str] = []
    for part in parts:
        if not part:
            continue
        if _TAG_SPLIT_RE.fullmatch(part):
            out_parts.append(part)
            continue
        wrapped = _wrap_logical_words(part, max_chars=max_chars)
        rtl_lines = [_reverse_line_rtl(line) for line in wrapped]
        out_parts.append("<br>".join(rtl_lines))
    return "".join(out_parts)


def _self_test() -> None:
    # 1. Simple phrase + Lam-Alef ligature
    s1 = process_silksong_text("لا سلام في فارلوم!")
    assert "\uFEFB" in s1, f"Expected isolated Lam-Alef in {s1!r}"
    assert s1.startswith("!"), f"Expected visual RTL punctuation at left start: {s1!r}"

    # 2. Connected Lam-Alef (بلا)
    s2 = shape_arabic("بلا")
    assert s2 == "\uFE91\uFEFC", f"Expected beh_init + lam_alef_final, got {[hex(ord(c)) for c in s2]}"

    # 3. Multi-line wrapping: line 1 must be start of sentence, line 2 end of sentence
    long_text = "اذهبي إلى الأرصفة العميقة وابحثي عن الجرس الغامض هناك"
    wrapped = process_silksong_text(long_text, max_chars=26)
    lines = wrapped.split("<br>")
    assert len(lines) >= 2, f"Expected wrap into >=2 lines: {wrapped!r}"
    # First logical word "اذهبي" reversed is at the right end of lines[0]
    assert lines[0].endswith("\uFE8D"), f"Line 1 should start logically with Alef on the right: {lines[0]!r}"

    # 4. Tags and placeholders preserved untouched
    tagged = "<hpage>أحضري {0} حبة توت إلى Pharloom<page=S>شكراً لك!"
    res = process_silksong_text(tagged, max_chars=44)
    assert res.startswith("<hpage>"), res
    assert "<page=S>" in res, res
    assert "{0}" in res, res
    assert "Pharloom" in res, res

    # 5. Multi-word English proper names keep forward LTR order inside RTL lines
    en_multi = process_silksong_text("اذهبي إلى Bone Bottom وابحثي عن Magnetite Brooch!", max_chars=60)
    assert "Bone Bottom" in en_multi, f"Multi-word name broken: {en_multi!r}"
    assert "Magnetite Brooch" in en_multi, f"Multi-word name broken: {en_multi!r}"
    print("arabic_shaper self-test PASSED")


if __name__ == "__main__":
    if "--test" in sys.argv:
        _self_test()
    else:
        _self_test()
