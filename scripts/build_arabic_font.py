"""Build Arabic SDF font atlases and patch fonts_assets_russian.bundle."""

from __future__ import annotations

import os
import struct
import sys

import numpy as np
from PIL import Image, ImageDraw, ImageFont
from scipy.ndimage import distance_transform_edt

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from arabic_shaper import _ARABIC_FORMS, process_silksong_text
from unity_io import SerializedFileV22, UnityFSBundle

_PROJ_ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
_OFL_FONT = os.path.join(_PROJ_ROOT, "assets_fonts", "Amiri-Regular.ttf")
DEFAULT_FONT_PATH = _OFL_FONT if os.path.isfile(_OFL_FONT) else r"C:\Windows\Fonts\arabtype.ttf"
ATLAS_SIZE = 1024
PADDING = 5
SUPERSAMPLE = 4

# PathIDs inside fonts_assets_russian.bundle
PID_RUSSIAN_BODY = 5794433375224441010
PID_RUSSIAN_BODY_FALLBACK = -251764186705980496
PID_RUSSIAN_TITLE = -483862280336074028
PID_RUSSIAN_TITLE_FALLBACK = -432279378924626555

# .resS offsets for the fallback atlases (each 1024x1024 Alpha8 = 1,048,576 bytes)
RESS_OFFSET_TITLE_FALLBACK = 0
RESS_OFFSET_BODY_FALLBACK = 1048576

# Map isolated Presentation Forms-B codepoints missing in arabtype.ttf to base U+06xx
_ISOLATED_TO_BASE: dict[int, int] = {
    forms[0]: base for base, forms in _ARABIC_FORMS.items() if base != 0x0640
}


def _collect_glyph_codepoints() -> tuple[list[int], dict[int, int]]:
    """Return sorted unique codepoints and optional alias map (base -> isolated)."""
    cps = set(range(0xFE80, 0xFEFD))  # All 125 Arabic Presentation Forms-B
    cps.update(
        [
            0x0020,  # space
            0x060C,  # ،
            0x061B,  # ؛
            0x061F,  # ؟
            0x0640,  # ـ tatweel
            0x00AB,  # «
            0x00BB,  # »
            0x2026,  # …
            0x2014,  # —
            0x2013,  # –
        ]
    )
    cps.update(range(0x0660, 0x066A))  # Arabic-Indic digits ٠-٩
    # Base U+0621..U+064A share the exact rendered glyph of their isolated Presentation Form
    aliases = {base: forms[0] for base, forms in _ARABIC_FORMS.items() if base != 0x0640}
    return sorted(cps), aliases


def _render_sdf_glyph(
    font_4x: ImageFont.FreeTypeFont,
    render_char: str,
    render_size: int,
    bold_dilate_4x: float = 0.0,
) -> tuple[np.ndarray, float, float, float, float, float] | None:
    """Render a glyph at 4x, compute exact Euclidean SDF, and downsample to 1x tile."""
    ss = SUPERSAMPLE
    pad_4x = PADDING * ss
    px_size_4x = render_size * ss

    canvas_w = px_size_4x * 2
    canvas_h = px_size_4x * 2
    baseline_y = int(px_size_4x * 1.25)
    origin_x = int(px_size_4x * 0.6)

    im = Image.new("L", (canvas_w, canvas_h), 0)
    draw = ImageDraw.Draw(im)
    draw.text((origin_x, baseline_y), render_char, fill=255, font=font_4x, anchor="ls")
    arr = np.asarray(im, dtype=np.uint8)
    mask = arr >= 128

    advance_1x = float(font_4x.getlength(render_char)) / ss
    ys, xs = np.where(mask)
    if len(xs) == 0:
        return None

    # Snap tight ink bbox outward to multiples of SUPERSAMPLE so downsampling is exact
    min_x = (int(xs.min()) // ss) * ss
    min_y = (int(ys.min()) // ss) * ss
    max_x = ((int(xs.max()) + ss) // ss) * ss
    max_y = ((int(ys.max()) + ss) // ss) * ss

    crop_x0 = max(0, min_x - pad_4x)
    crop_y0 = max(0, min_y - pad_4x)
    crop_x1 = min(canvas_w, max_x + pad_4x)
    crop_y1 = min(canvas_h, max_y + pad_4x)

    # Ensure crop dimensions are exact multiples of ss
    w4 = ((crop_x1 - crop_x0) // ss) * ss
    h4 = ((crop_y1 - crop_y0) // ss) * ss
    sub_mask = mask[crop_y0 : crop_y0 + h4, crop_x0 : crop_x0 + w4]

    dist_in = distance_transform_edt(sub_mask)
    dist_out = distance_transform_edt(~sub_mask)
    signed_dist = dist_in - dist_out + bold_dilate_4x

    spread_4x = float(PADDING * ss)
    sdf_4x = np.clip(128.0 + (signed_dist / spread_4x) * 127.0, 0.0, 255.0)
    tile_1x = sdf_4x.reshape(h4 // ss, ss, w4 // ss, ss).mean(axis=(1, 3))
    tile_u8 = np.clip(np.rint(tile_1x), 0, 255).astype(np.uint8)

    ink_w = (max_x - min_x) / ss
    ink_h = (max_y - min_y) / ss
    x_offset = (min_x - origin_x) / ss
    y_offset = (baseline_y - min_y) / ss  # positive upward from baseline
    return tile_u8, ink_w, ink_h, x_offset, y_offset, advance_1x


def generate_sdf_atlas(
    render_size: int = 86,
    bold_dilate_4x: float = 0.0,
    font_path: str = DEFAULT_FONT_PATH,
) -> tuple[np.ndarray, dict[int, tuple[float, float, float, float, float, float, float, float]]]:
    """Generate a 1024x1024 top-down SDF atlas and TMP_Glyph table."""
    font_4x = ImageFont.truetype(font_path, render_size * SUPERSAMPLE)

    # Verify .notdef bitmap so we catch any genuinely missing glyphs
    def _raw_bmp(ch: str) -> bytes:
        im = Image.new("L", (220, 220), 0)
        ImageDraw.Draw(im).text((80, 140), ch, fill=255, font=font_4x, anchor="ls")
        return im.tobytes()

    notdef_bmp = _raw_bmp("\u0378")

    codepoints, aliases = _collect_glyph_codepoints()
    atlas = np.zeros((ATLAS_SIZE, ATLAS_SIZE), dtype=np.uint8)
    glyphs: dict[int, tuple[float, float, float, float, float, float, float, float]] = {}

    # Shelf packer inside 1024x1024 (top-down coordinates: y=0 is top of image)
    shelf_x = 1
    shelf_y = 1
    shelf_h = 0

    for cp in codepoints:
        if cp == 0x0020:
            adv = max(14.0, round(font_4x.getlength(" ") / SUPERSAMPLE, 2))
            if adv < 14.0:
                adv = round(render_size * 0.25, 2)
            glyphs[cp] = (0.0, 0.0, 0.0, 0.0, 0.0, 0.0, adv, 1.0)
            continue

        render_cp = _ISOLATED_TO_BASE.get(cp, cp)
        render_ch = chr(render_cp)
        if _raw_bmp(render_ch) == notdef_bmp:
            raise RuntimeError(f"Missing glyph in {font_path}: U+{cp:04X} (via U+{render_cp:04X})")

        res = _render_sdf_glyph(font_4x, render_ch, render_size, bold_dilate_4x=bold_dilate_4x)
        if res is None:
            glyphs[cp] = (0.0, 0.0, 0.0, 0.0, 0.0, 0.0, round(render_size * 0.25, 2), 1.0)
            continue

        tile, ink_w, ink_h, x_off, y_off, adv = res
        th, tw = tile.shape
        if shelf_x + tw + 1 > ATLAS_SIZE:
            shelf_x = 1
            shelf_y += shelf_h + 1
            shelf_h = 0
        if shelf_y + th + 1 > ATLAS_SIZE:
            raise RuntimeError(
                f"Atlas overflow at U+{cp:04X}! Reduce render_size (currently {render_size})."
            )

        atlas[shelf_y : shelf_y + th, shelf_x : shelf_x + tw] = tile
        # Verified against original russian_body_fallback: TMP_Glyph.y is TOP-DOWN
        # (0 = top of the upright atlas texture), while raw .resS bytes are bottom-up.
        gx = float(shelf_x + PADDING)
        gy_top_down = float(shelf_y + PADDING)
        glyphs[cp] = (gx, gy_top_down, float(ink_w), float(ink_h), float(x_off), float(y_off), float(adv), 1.0)

        shelf_x += tw + 1
        shelf_h = max(shelf_h, th)

    for base_cp, iso_cp in aliases.items():
        if iso_cp in glyphs and base_cp not in glyphs:
            glyphs[base_cp] = glyphs[iso_cp]

    print(
        f"Generated SDF atlas (render_size={render_size}, bold={bold_dilate_4x}): "
        f"{len(glyphs)} glyphs, packed height={shelf_y + shelf_h}/{ATLAS_SIZE}"
    )
    return atlas, glyphs


def _patch_tmp_fallback_asset(
    raw: bytes,
    glyphs: dict[int, tuple[float, float, float, float, float, float, float, float]],
    point_size: float,
    line_height: float,
    ascender: float,
    cap_height: float,
    descender: float,
) -> bytes:
    """Replace FaceInfo + m_glyphInfoList + kerning inside a TMP_FontAsset MonoBehaviour."""
    p = 28
    nlen = struct.unpack_from("<I", raw, p)[0]
    p += 4 + ((nlen + 3) & ~3)
    p += 4 + 12 + 8  # hashCode + material PPtr + materialHashCode + fontAssetType
    fnlen = struct.unpack_from("<I", raw, p)[0]
    p += 4 + ((fnlen + 3) & ~3)

    fi_offset = p
    orig_fi = list(struct.unpack_from("<ffifffffffffffffff", raw, fi_offset))
    p += 18 * 4
    atlas_pptr = raw[p : p + 12]
    p += 12

    gc = struct.unpack_from("<i", raw, p)[0]
    p += 4 + gc * 36
    kc = struct.unpack_from("<i", raw, p)[0]
    p += 4 + kc * 12
    trailing_kerning_and_rest = raw[p:]  # single m_kerningPair (12) + fallbackFontAssets + trailer

    # Update FaceInfo metrics cleanly while keeping AtlasWidth/Height/Padding
    orig_fi[0] = point_size
    orig_fi[1] = 1.0
    orig_fi[2] = len(glyphs)
    orig_fi[3] = line_height
    orig_fi[4] = 0.0
    orig_fi[5] = ascender
    orig_fi[6] = cap_height
    orig_fi[7] = descender
    orig_fi[15] = float(PADDING)
    orig_fi[16] = float(ATLAS_SIZE)
    orig_fi[17] = float(ATLAS_SIZE)

    out = bytearray(raw[:fi_offset])
    out.extend(struct.pack("<ffifffffffffffffff", *orig_fi))
    out.extend(atlas_pptr)
    out.extend(struct.pack("<i", len(glyphs)))
    for cp in sorted(glyphs):
        x, y, w, h, xo, yo, xa, sc = glyphs[cp]
        out.extend(struct.pack("<iffffffff", cp, x, y, w, h, xo, yo, xa, sc))
    out.extend(struct.pack("<i", 0))  # 0 kerningPairs
    out.extend(trailing_kerning_and_rest)
    return bytes(out)


def _append_fallback_pptr(raw: bytes, fallback_pid: int) -> bytes:
    """Append (m_FileID=0, m_PathID=fallback_pid) to TMP_FontAsset.fallbackFontAssets."""
    p = 28
    nlen = struct.unpack_from("<I", raw, p)[0]
    p += 4 + ((nlen + 3) & ~3)
    p += 4 + 12 + 8
    fnlen = struct.unpack_from("<I", raw, p)[0]
    p += 4 + ((fnlen + 3) & ~3)
    p += 18 * 4 + 12
    gc = struct.unpack_from("<i", raw, p)[0]
    p += 4 + gc * 36
    kc = struct.unpack_from("<i", raw, p)[0]
    p += 4 + kc * 12 + 12
    fb_count_off = p
    fbc = struct.unpack_from("<i", raw, fb_count_off)[0]
    p += 4
    existing = [struct.unpack_from("<iq", raw, p + i * 12) for i in range(fbc)]
    if any(pid == fallback_pid for _, pid in existing):
        return raw
    insert_at = p + fbc * 12
    out = bytearray(raw[:fb_count_off])
    out.extend(struct.pack("<i", fbc + 1))
    out.extend(raw[p:insert_at])
    out.extend(struct.pack("<iq", 0, fallback_pid))
    out.extend(raw[insert_at:])
    return bytes(out)


def render_preview(
    atlas_topdown: np.ndarray,
    glyphs: dict[int, tuple[float, float, float, float, float, float, float, float]],
    out_path: str,
) -> None:
    """Simulate Unity TMP SDF rendering using exact TMP_Glyph coordinates & .resS flip."""
    # Convert top-down atlas -> bottom-up .resS -> flip back as Unity GPU texture sampling does
    ress_bottom_up = np.flipud(atlas_topdown)
    gpu_top_down = np.flipud(ress_bottom_up)  # row 0 = top, row H-1 = bottom

    samples = [
        "أهلاً بكِ يا هورنت في مملكة فارلوم المنسية.",
        "اذهبي إلى قاع العظام وابحثي عن الضريح القديم والمسبحة!",
        "<hpage>أحضري {0} حبة توت إلى Pharloom<page=S>لا تخافي من الظلام!",
    ]
    img_w, img_h = 1100, 340
    canvas = np.zeros((img_h, img_w, 3), dtype=np.uint8)
    canvas[:, :] = (20, 22, 28)  # Hollow Knight dark background

    scale = 0.55
    line_y = 65.0
    for sample in samples:
        shaped = process_silksong_text(sample, max_chars=48)
        for line in shaped.split("<br>"):
            # Measure total advance so we can right-align like dialogue
            total_w = sum(glyphs.get(ord(ch), glyphs[0x0020])[6] * scale for ch in line)
            pen_x = img_w - 40.0 - total_w
            for ch in line:
                g = glyphs.get(ord(ch))
                if g is None:
                    g = glyphs[0x0020]
                gx, gy_td, gw, gh, xo, yo, xa, _ = g
                if gw > 0 and gh > 0:
                    y_top = int(round(gy_td))
                    y_bot = int(round(gy_td + gh))
                    x0 = int(round(gx))
                    x1 = int(round(gx + gw))
                    patch = gpu_top_down[y_top:y_bot, x0:x1]
                    dst_x = int(round(pen_x + xo * scale))
                    dst_y = int(round(line_y - yo * scale))
                    dst_w = max(1, int(round(gw * scale)))
                    dst_h = max(1, int(round(gh * scale)))
                    p_img = Image.fromarray(patch, mode="L").resize((dst_w, dst_h), Image.BILINEAR)
                    p_arr = np.asarray(p_img, dtype=np.float32)
                    # Smoothstep SDF alpha around 128
                    alpha = np.clip((p_arr - 116.0) / 24.0, 0.0, 1.0)[:, :, None]
                    y_end = min(img_h, dst_y + dst_h)
                    x_end = min(img_w, dst_x + dst_w)
                    if dst_x >= 0 and dst_y >= 0 and y_end > dst_y and x_end > dst_x:
                        a_crop = alpha[: y_end - dst_y, : x_end - dst_x]
                        fg = np.array([238.0, 234.0, 224.0])
                        bg = canvas[dst_y:y_end, dst_x:x_end].astype(np.float32)
                        canvas[dst_y:y_end, dst_x:x_end] = np.clip(
                            bg * (1.0 - a_crop) + fg * a_crop, 0, 255
                        ).astype(np.uint8)
                pen_x += xa * scale
            line_y += 42.0
        line_y += 16.0

    Image.fromarray(canvas, mode="RGB").save(out_path)


def main() -> None:
    font_path = DEFAULT_FONT_PATH
    if "--font" in sys.argv:
        idx = sys.argv.index("--font")
        if idx + 1 < len(sys.argv):
            font_path = sys.argv[idx + 1]

    proj = _PROJ_ROOT
    in_bundle = os.path.join(proj, "backup", "fonts_assets_russian.bundle")
    out_bundle = os.path.join(proj, "build", "fonts_assets_russian.bundle")

    # 1. Generate SDF atlases (use render_size=90; check fit inside 1024x1024)
    body_atlas, body_glyphs = generate_sdf_atlas(render_size=90, bold_dilate_4x=1.4, font_path=font_path)
    title_atlas, title_glyphs = generate_sdf_atlas(render_size=90, bold_dilate_4x=2.4, font_path=font_path)

    # Save visual verification images
    Image.fromarray(body_atlas, mode="L").save(os.path.join(proj, "build", "preview_atlas.png"))
    render_preview(body_atlas, body_glyphs, os.path.join(proj, "build", "preview_sample_text.png"))

    # 2. Patch bundle
    bundle = UnityFSBundle(open(in_bundle, "rb").read())
    cab_name, cab_flags, cab_bytes = bundle.node_blobs[0]
    ress_name, ress_flags, ress_bytes = bundle.node_blobs[1]

    sf = SerializedFileV22(cab_bytes)
    by_pid = {o.path_id: o for o in sf.objects}

    replacements = {
        PID_RUSSIAN_BODY_FALLBACK: _patch_tmp_fallback_asset(
            by_pid[PID_RUSSIAN_BODY_FALLBACK].raw_data,
            body_glyphs,
            point_size=64.0,
            line_height=76.0,
            ascender=56.0,
            cap_height=44.0,
            descender=-26.0,
        ),
        PID_RUSSIAN_TITLE_FALLBACK: _patch_tmp_fallback_asset(
            by_pid[PID_RUSSIAN_TITLE_FALLBACK].raw_data,
            title_glyphs,
            point_size=58.0,
            line_height=72.0,
            ascender=56.0,
            cap_height=44.0,
            descender=-26.0,
        ),
        PID_RUSSIAN_BODY: _append_fallback_pptr(by_pid[PID_RUSSIAN_BODY].raw_data, PID_RUSSIAN_BODY_FALLBACK),
        PID_RUSSIAN_TITLE: _append_fallback_pptr(
            by_pid[PID_RUSSIAN_TITLE].raw_data, PID_RUSSIAN_TITLE_FALLBACK
        ),
    }
    new_cab = sf.rebuild(replacements)

    ress_arr = bytearray(ress_bytes)
    title_bu = np.flipud(title_atlas).tobytes()
    body_bu = np.flipud(body_atlas).tobytes()
    assert len(title_bu) == 1048576 and len(body_bu) == 1048576
    ress_arr[RESS_OFFSET_TITLE_FALLBACK : RESS_OFFSET_TITLE_FALLBACK + 1048576] = title_bu
    ress_arr[RESS_OFFSET_BODY_FALLBACK : RESS_OFFSET_BODY_FALLBACK + 1048576] = body_bu

    bundle.node_blobs[0] = (cab_name, cab_flags, new_cab)
    bundle.node_blobs[1] = (ress_name, ress_flags, bytes(ress_arr))
    out_bytes = bundle.write()
    with open(out_bundle, "wb") as f:
        f.write(out_bytes)
    print(f"Wrote {out_bundle} ({len(out_bytes)} bytes)")

    # Post-build verification against original Silksong TOP-DOWN TMP_Glyph.y convention
    vb = UnityFSBundle(open(out_bundle, "rb").read())
    vsf = SerializedFileV22(vb.node_blobs[0][2])
    vress = vb.node_blobs[1][2]
    vatlas_bu = np.frombuffer(vress[RESS_OFFSET_BODY_FALLBACK : RESS_OFFSET_BODY_FALLBACK + 1048576], dtype=np.uint8).reshape((1024, 1024))
    vatlas_td = np.flipud(vatlas_bu)
    vobj = next(o.raw_data for o in vsf.objects if o.path_id == PID_RUSSIAN_BODY_FALLBACK)
    vp = 28
    vn = struct.unpack_from("<I", vobj, vp)[0]; vp += 4 + ((vn + 3) & ~3) + 4 + 12 + 8
    vfn = struct.unpack_from("<I", vobj, vp)[0]; vp += 4 + ((vfn + 3) & ~3) + 18 * 4 + 12
    vgc = struct.unpack_from("<i", vobj, vp)[0]; vp += 4
    vglyphs = {}
    for i in range(vgc):
        gid, gx, gy, gw, gh, _, _, _, _ = struct.unpack_from("<iffffffff", vobj, vp + i * 36)
        vglyphs[gid] = (gx, gy, gw, gh)
    for test_cp in (0xFE8D, 0xFE91, 0xFEFB, 0x061F):
        gx, gy, gw, gh = vglyphs[test_cp]
        m = float(vatlas_td[int(gy) : int(gy + gh), int(gx) : int(gx + gw)].mean())
        assert m > 40.0, f"Glyph U+{test_cp:04X} top-down mean too low: {m:.1f}"
        print(f"  Verified U+{test_cp:04X} top-down mean={m:.1f}")


if __name__ == "__main__":
    main()
