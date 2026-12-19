"""Extract all 37 EN_* localization sheets from backup/resources.assets to extracted_en/*.json."""

from __future__ import annotations

import json
import os
import sys
import xml.etree.ElementTree as ET

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from unity_io import SerializedFileV22, decrypt_sheet_b64, parse_text_asset


def main() -> None:
    proj = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
    ra_path = os.path.join(proj, "backup", "resources.assets")
    out_dir = os.path.join(proj, "extracted_en")
    os.makedirs(out_dir, exist_ok=True)

    sf = SerializedFileV22(open(ra_path, "rb").read())
    en_sheets: dict[str, tuple[int, dict[str, str]]] = {}
    ru_pids: dict[str, int] = {}

    for obj in sf.objects:
        if obj.class_id != 49:
            continue
        name, script = parse_text_asset(obj.raw_data)
        if name.startswith("EN_"):
            sheet = name[3:]
            xml_text = decrypt_sheet_b64(script)
            root = ET.fromstring(xml_text)
            entries: dict[str, str] = {}
            for el in root.findall("entry"):
                k = el.attrib["name"]
                v = el.text if el.text is not None else ""
                entries[k] = v
            en_sheets[sheet] = (obj.path_id, entries)
        elif name.startswith("RU_"):
            sheet = name[3:]
            ru_pids[sheet] = obj.path_id

    manifest = {}
    for sheet in sorted(en_sheets):
        en_pid, entries = en_sheets[sheet]
        ru_pid = ru_pids.get(sheet)
        if ru_pid is None:
            raise RuntimeError(f"Missing RU_{sheet} in resources.assets")
        manifest[sheet] = {"en_pid": en_pid, "ru_pid": ru_pid, "count": len(entries)}
        out_file = os.path.join(out_dir, f"{sheet}.json")
        with open(out_file, "w", encoding="utf-8") as f:
            json.dump(entries, f, ensure_ascii=False, indent=2)

    with open(os.path.join(out_dir, "_manifest.json"), "w", encoding="utf-8") as f:
        json.dump(manifest, f, ensure_ascii=False, indent=2)

    print(f"Extracted {len(en_sheets)} EN sheets ({sum(v['count'] for v in manifest.values())} total entries)")


if __name__ == "__main__":
    main()
