"""Build src/patch_data.zip containing Amiri SDF font pack and all 24 Arabic JSON sheets."""

from __future__ import annotations

import os
import struct
import sys
import zipfile

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from build_arabic_font import DEFAULT_FONT_PATH, generate_sdf_atlas


def _pack_face_info(glyph_count: int, point_size: float, line_height: float) -> bytes:
    vals = (
        point_size,
        1.0,
        float(glyph_count),
        line_height,
        0.0,
        56.0,
        44.0,
        -26.0,
        0.0,
        56.0,
        -14.84033203125,
        0.5,
        -14.84033203125,
        4.9306640625,
        223.125,
        5.0,
        1024.0,
        1024.0,
    )
    return struct.pack("<18f", *vals)


def _pack_glyphs(glyphs: dict[int, tuple[float, float, float, float, float, float, float, float]]) -> bytes:
    out = bytearray(struct.pack("<i", len(glyphs)))
    for cp in sorted(glyphs):
        out.extend(struct.pack("<i8f", cp, *glyphs[cp]))
    return bytes(out)


def main() -> None:
    proj = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
    font_path = DEFAULT_FONT_PATH
    if "--font" in sys.argv:
        idx = sys.argv.index("--font")
        if idx + 1 < len(sys.argv):
            font_path = sys.argv[idx + 1]

    trans_dir = os.path.join(proj, "translations")
    out_dir = os.path.join(proj, "src")
    os.makedirs(out_dir, exist_ok=True)
    zip_path = os.path.join(out_dir, "patch_data.zip")

    render_size = 76 if "amiri" in os.path.basename(font_path).lower() else 90
    body_atlas_td, body_glyphs = generate_sdf_atlas(
        render_size=render_size, bold_dilate_4x=1.2, font_path=font_path
    )
    title_atlas_td, title_glyphs = generate_sdf_atlas(
        render_size=render_size, bold_dilate_4x=2.2, font_path=font_path
    )

    font_bin = bytearray()
    font_bin.extend(_pack_face_info(len(title_glyphs), point_size=58.0, line_height=72.0))
    font_bin.extend(_pack_face_info(len(body_glyphs), point_size=64.0, line_height=76.0))
    font_bin.extend(_pack_glyphs(title_glyphs))
    font_bin.extend(_pack_glyphs(body_glyphs))
    font_bin.extend(np.flipud(title_atlas_td).astype(np.uint8).tobytes())
    font_bin.extend(np.flipud(body_atlas_td).astype(np.uint8).tobytes())

    count = 0
    with zipfile.ZipFile(zip_path, "w", compression=zipfile.ZIP_DEFLATED, compresslevel=9) as zf:
        zf.writestr("font_pack.bin", bytes(font_bin))
        for fn in sorted(os.listdir(trans_dir)):
            if fn.endswith(".json"):
                zf.write(os.path.join(trans_dir, fn), arcname=f"translations_ar/{fn}")
                count += 1

    print(f"Created {zip_path} ({os.path.getsize(zip_path)} bytes, font={os.path.basename(font_path)}, sheets={count})")


if __name__ == "__main__":
    main()
