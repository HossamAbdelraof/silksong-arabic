"""Export open-source SDF atlases + glyph tables and translations into installer/data/."""

from __future__ import annotations

import os
import shutil
import sys

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from build_arabic_font import DEFAULT_FONT_PATH, generate_sdf_atlas, render_preview


def _make_face_info(glyph_count: int, point_size: float, line_height: float) -> np.ndarray:
    # Matches FaceInfo 18-field layout used by _patch_tmp_fallback in SilksongArabicSetup.py
    return np.array(
        [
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
        ],
        dtype=np.float64,
    )


def _glyphs_to_array(glyphs: dict[int, tuple[float, float, float, float, float, float, float, float]]) -> np.ndarray:
    rows = [[float(cp), *glyphs[cp]] for cp in sorted(glyphs)]
    return np.array(rows, dtype=np.float64)


def main() -> None:
    proj = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
    font_path = DEFAULT_FONT_PATH
    if "--font" in sys.argv:
        idx = sys.argv.index("--font")
        if idx + 1 < len(sys.argv):
            font_path = sys.argv[idx + 1]

    out_data = os.path.join(proj, "installer", "data")
    out_trans = os.path.join(out_data, "translations_ar")
    os.makedirs(out_trans, exist_ok=True)
    os.makedirs(os.path.join(proj, "build"), exist_ok=True)

    # Generate SDF atlases directly from font_path without touching the user's game folder
    render_size = 76 if "amiri" in os.path.basename(font_path).lower() else 90
    body_atlas_td, body_glyphs = generate_sdf_atlas(
        render_size=render_size, bold_dilate_4x=1.2, font_path=font_path
    )
    title_atlas_td, title_glyphs = generate_sdf_atlas(
        render_size=render_size, bold_dilate_4x=2.2, font_path=font_path
    )

    render_preview(body_atlas_td, body_glyphs, os.path.join(proj, "build", "preview_ofl_font.png"))

    body_fi = _make_face_info(len(body_glyphs), point_size=64.0, line_height=76.0)
    title_fi = _make_face_info(len(title_glyphs), point_size=58.0, line_height=72.0)

    npz_path = os.path.join(out_data, "arabic_sdf_pack.npz")
    np.savez_compressed(
        npz_path,
        title_fi=title_fi,
        body_fi=body_fi,
        title_glyphs=_glyphs_to_array(title_glyphs),
        body_glyphs=_glyphs_to_array(body_glyphs),
        title_atlas_bu=np.flipud(title_atlas_td).reshape(-1),
        body_atlas_bu=np.flipud(body_atlas_td).reshape(-1),
    )

    for fn in os.listdir(out_trans):
        if fn.endswith(".json"):
            os.remove(os.path.join(out_trans, fn))
    src_trans = os.path.join(proj, "translations_ar")
    copied = 0
    for fn in sorted(os.listdir(src_trans)):
        if fn.endswith(".json"):
            shutil.copy2(os.path.join(src_trans, fn), os.path.join(out_trans, fn))
            copied += 1

    out_lib = os.path.join(out_data, "lib")
    os.makedirs(out_lib, exist_ok=True)
    for mod in ("unity_io.py", "arabic_shaper.py"):
        shutil.copy2(os.path.join(proj, "scripts", mod), os.path.join(out_lib, mod))

    print(f"Exported {npz_path} ({os.path.getsize(npz_path)} bytes) using {os.path.basename(font_path)} + {copied} translation sheets")


if __name__ == "__main__":
    main()
