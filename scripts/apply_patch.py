"""Build build/resources.assets starting cleanly from backup/resources.assets."""

from __future__ import annotations

import json
import os
import re
import sys
import xml.etree.ElementTree as ET
from xml.sax.saxutils import escape

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from arabic_shaper import process_silksong_text
from unity_io import (
    SerializedFileV22,
    build_text_asset,
    decrypt_sheet_b64,
    encrypt_sheet_b64,
    parse_text_asset,
)

# Sheets that use narrower UI boxes get a tighter wrap width
NARROW_SHEETS = {"Quests", "Lore", "Inspect", "Journal"}
_SHOP_MARKERS = ("SHOP", "_ITEM_", "MERCHANT", "FORGE_", "POUCH", "CHARM", "ARCHITECT_SHOP")
_HAS_ARABIC_ANY_RE = re.compile(r"[\u0600-\u06FF\uFE70-\uFEFC]")


def _is_keep_english_key(sheet: str, key: str) -> bool:
    """Keep titles, names, and locations in English to avoid literal translation."""
    ku = key.upper()
    return ku.endswith(("_NAME", "_TITLE", "_LOC")) or ku.startswith(("NAME_", "INV_NAME_"))


def _get_wrap_config(sheet: str, key: str) -> tuple[int, bool]:
    """Return (max_chars, align_right) tailored to the Silksong UI container."""
    ku = key.upper()
    if sheet in {"Tools", "UI"} or (
        "_DESC" in ku and any(m in ku for m in _SHOP_MARKERS)
    ):
        return (24, True)
    if sheet in NARROW_SHEETS or any(m in ku for m in ("_DESC", "_WALL", "_INV")):
        return (30, False)
    return (38, False)


def _serialize_entries_xml(entries: dict[str, str]) -> str:
    lines = ["<entries>"]
    for key, val in entries.items():
        k_esc = escape(key, {'"': "&quot;"})
        v_esc = escape(val)
        lines.append(f'<entry name="{k_esc}">{v_esc}</entry>')
    lines.append("</entries>")
    xml_str = "\n".join(lines)
    # Validate roundtrip XML parsing before encrypting
    ET.fromstring(xml_str)
    return xml_str


def main() -> None:
    proj = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
    backup_ra = os.path.join(proj, "backup", "resources.assets")
    out_ra = os.path.join(proj, "build", "resources.assets")
    manifest = json.load(open(os.path.join(proj, "extracted_en", "_manifest.json"), encoding="utf-8"))

    sf = SerializedFileV22(open(backup_ra, "rb").read())
    replacements: dict[int, bytes] = {}
    translated_sheets: list[str] = []
    copied_en_sheets: list[str] = []

    for sheet, info in manifest.items():
        en_path = os.path.join(proj, "extracted_en", f"{sheet}.json")
        ar_path = os.path.join(proj, "translations_ar", f"{sheet}.json")
        entries = json.load(open(en_path, encoding="utf-8"))

        if os.path.exists(ar_path):
            ar_entries = json.load(open(ar_path, encoding="utf-8"))
            if list(ar_entries.keys()) != list(entries.keys()):
                raise RuntimeError(f"Key mismatch in {sheet}.json")
            processed = {}
            for k, v in ar_entries.items():
                if _is_keep_english_key(sheet, k):
                    processed[k] = entries[k]
                    continue
                max_chars, align_right = _get_wrap_config(sheet, k)
                out_val = process_silksong_text(v, max_chars=max_chars)
                if align_right and out_val and _HAS_ARABIC_ANY_RE.search(out_val):
                    out_val = f"<align=right>{out_val}</align>"
                processed[k] = out_val
            xml_str = _serialize_entries_xml(processed)
            translated_sheets.append(f"{sheet} ({len(processed)})")
        else:
            if sheet == "MainMenu":
                entries["LANG_CURRENT"] = "Arabic (Dialogues)"
            xml_str = _serialize_entries_xml(entries)
            copied_en_sheets.append(sheet)

        enc_b64 = encrypt_sheet_b64(xml_str)
        replacements[info["ru_pid"]] = build_text_asset(f"RU_{sheet}", enc_b64)

    new_ra = sf.rebuild(replacements)
    os.makedirs(os.path.dirname(out_ra), exist_ok=True)
    with open(out_ra, "wb") as f:
        f.write(new_ra)

    print(f"Built {out_ra} ({len(new_ra)} bytes)")
    print(f"  Arabic-translated RU sheets ({len(translated_sheets)}): {', '.join(translated_sheets)}")
    print(f"  English-preserved RU sheets ({len(copied_en_sheets)}): {len(copied_en_sheets)} sheets")

    # Self-verify rebuilt resources.assets
    sf_v = SerializedFileV22(open(out_ra, "rb").read())
    assert len(sf_v.objects) == len(sf.objects) == 504
    by_pid = {o.path_id: o for o in sf_v.objects}
    orig_by_pid = {o.path_id: o for o in sf.objects}

    # Verify EN_Quests untouched bit-for-bit
    en_q_pid = manifest["Quests"]["en_pid"]
    assert by_pid[en_q_pid].raw_data == orig_by_pid[en_q_pid].raw_data, "EN_Quests was modified!"

    # Verify RU_MainMenu has LANG_CURRENT == "Arabic (Dialogues)"
    mm_name, mm_b64 = parse_text_asset(by_pid[manifest["MainMenu"]["ru_pid"]].raw_data)
    assert mm_name == "RU_MainMenu"
    mm_root = ET.fromstring(decrypt_sheet_b64(mm_b64))
    mm_dict = {e.attrib["name"]: (e.text or "") for e in mm_root.findall("entry")}
    assert mm_dict["LANG_CURRENT"] == "Arabic (Dialogues)"

    # Verify EVERY translated sheet present in translations_ar/ decrypts & parses cleanly
    translated_names = [
        s for s in sorted(manifest)
        if os.path.exists(os.path.join(proj, "translations_ar", f"{s}.json"))
    ]
    for s in translated_names:
        rname, rb64 = parse_text_asset(by_pid[manifest[s]["ru_pid"]].raw_data)
        assert rname == f"RU_{s}"
        rroot = ET.fromstring(decrypt_sheet_b64(rb64))
        assert len(rroot.findall("entry")) == manifest[s]["count"], f"Count mismatch in RU_{s}"
        if s == "Bonebottom":
            bb_dict = {e.attrib["name"]: (e.text or "") for e in rroot.findall("entry")}
            shop_desc = bb_dict["BB_SHOPKEEP_ITEM_ROSARY_MAGNET_DESC"]
            assert shop_desc.startswith("<align=right>") and shop_desc.endswith("</align>"), shop_desc
            inner = shop_desc[len("<align=right>") : -len("</align>")]
            for ln in inner.split("<br>"):
                assert len(ln) <= 26, f"Shop line too long ({len(ln)}): {ln!r}"

    print(f"Self-verification of build/resources.assets PASSED ({len(translated_names)} Arabic sheets)")


if __name__ == "__main__":
    main()
