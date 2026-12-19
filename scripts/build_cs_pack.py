"""Convert arabic_sdf_pack.npz + 24 translations_ar/*.json into installer_cs/patch_data.zip."""

from __future__ import annotations

import os
import struct
import zipfile

import numpy as np


def main() -> None:
    proj = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
    npz_path = os.path.join(proj, "installer", "data", "arabic_sdf_pack.npz")
    trans_dir = os.path.join(proj, "translations_ar")
    out_dir = os.path.join(proj, "installer_cs")
    os.makedirs(out_dir, exist_ok=True)
    zip_path = os.path.join(out_dir, "patch_data.zip")

    pack = np.load(npz_path)

    font_bin = bytearray()
    for key in ("title_fi", "body_fi"):
        vals = [float(x) for x in pack[key]]
        assert len(vals) == 18
        font_bin.extend(struct.pack("<18f", *vals))

    for key in ("title_glyphs", "body_glyphs"):
        rows = pack[key]
        font_bin.extend(struct.pack("<i", len(rows)))
        for row in rows:
            cp = int(round(float(row[0])))
            floats = [float(v) for v in row[1:]]
            assert len(floats) == 8
            font_bin.extend(struct.pack("<i8f", cp, *floats))

    title_atlas = pack["title_atlas_bu"].astype(np.uint8).tobytes()
    body_atlas = pack["body_atlas_bu"].astype(np.uint8).tobytes()
    assert len(title_atlas) == 1048576 and len(body_atlas) == 1048576
    font_bin.extend(title_atlas)
    font_bin.extend(body_atlas)

    count = 0
    with zipfile.ZipFile(zip_path, "w", compression=zipfile.ZIP_DEFLATED, compresslevel=9) as zf:
        zf.writestr("font_pack.bin", bytes(font_bin))
        for fn in sorted(os.listdir(trans_dir)):
            if fn.endswith(".json"):
                zf.write(os.path.join(trans_dir, fn), arcname=f"translations_ar/{fn}")
                count += 1

    print(f"Created {zip_path} ({os.path.getsize(zip_path)} bytes, font_pack={len(font_bin)} bytes, sheets={count})")


if __name__ == "__main__":
    main()
