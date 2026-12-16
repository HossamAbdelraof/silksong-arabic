"""Standalone Setup Wizard for Hollow Knight: Silksong Arabic Patch (Mod-Free)."""

from __future__ import annotations

import hashlib
import json
import os
import re
import shutil
import struct
import sys
import threading
import xml.etree.ElementTree as ET
from xml.sax.saxutils import escape

import numpy as np


def _resource_root() -> str:
    if getattr(sys, "frozen", False) and hasattr(sys, "_MEIPASS"):
        return os.path.join(sys._MEIPASS, "data")
    return os.path.join(os.path.dirname(os.path.abspath(__file__)), "data")


DATA_ROOT = _resource_root()
_REPO_ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
_LIB_DIR = os.path.join(DATA_ROOT, "lib")
if not os.path.isdir(_LIB_DIR):
    _LIB_DIR = os.path.join(_REPO_ROOT, "scripts")
sys.path.insert(0, _LIB_DIR)

from arabic_shaper import process_silksong_text
from unity_io import (
    SerializedFileV22,
    UnityFSBundle,
    build_text_asset,
    decrypt_sheet_b64,
    encrypt_sheet_b64,
    parse_text_asset,
)

PID_RUSSIAN_BODY = 5794433375224441010
PID_RUSSIAN_BODY_FALLBACK = -251764186705980496
PID_RUSSIAN_TITLE = -483862280336074028
PID_RUSSIAN_TITLE_FALLBACK = -432279378924626555

NARROW_SHEETS = {"Quests", "Lore", "Inspect", "Journal"}
_SHOP_MARKERS = ("SHOP", "_ITEM_", "MERCHANT", "FORGE_", "POUCH", "CHARM", "ARCHITECT_SHOP")
_HAS_ARABIC_ANY_RE = re.compile(r"[\u0600-\u06FF\uFE70-\uFEFC]")


def _is_keep_english_key(key: str) -> bool:
    ku = key.upper()
    return ku.endswith(("_NAME", "_TITLE", "_LOC")) or ku.startswith(("NAME_", "INV_NAME_"))


def _get_wrap_config(sheet: str, key: str) -> tuple[int, bool]:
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
    ET.fromstring(xml_str)
    return xml_str


def _patch_tmp_fallback(raw: bytes, fi_arr: np.ndarray, glyphs_arr: np.ndarray) -> bytes:
    p = 28
    nlen = struct.unpack_from("<I", raw, p)[0]
    p += 4 + ((nlen + 3) & ~3) + 4 + 12 + 8
    fnlen = struct.unpack_from("<I", raw, p)[0]
    p += 4 + ((fnlen + 3) & ~3)
    fi_offset = p
    p += 18 * 4
    atlas_pptr = raw[p : p + 12]
    p += 12
    gc = struct.unpack_from("<i", raw, p)[0]
    p += 4 + gc * 36
    kc = struct.unpack_from("<i", raw, p)[0]
    p += 4 + kc * 12
    trailing = raw[p:]

    fi_vals = [float(x) for x in fi_arr]
    fi_vals[2] = int(len(glyphs_arr))

    out = bytearray(raw[:fi_offset])
    out.extend(struct.pack("<ffifffffffffffffff", *fi_vals))
    out.extend(atlas_pptr)
    out.extend(struct.pack("<i", len(glyphs_arr)))
    for row in glyphs_arr:
        cp = int(row[0])
        out.extend(struct.pack("<iffffffff", cp, *(float(v) for v in row[1:])))
    out.extend(struct.pack("<i", 0))
    out.extend(trailing)
    return bytes(out)


def _append_fallback_pptr(raw: bytes, fallback_pid: int) -> bytes:
    p = 28
    nlen = struct.unpack_from("<I", raw, p)[0]
    p += 4 + ((nlen + 3) & ~3) + 4 + 12 + 8
    fnlen = struct.unpack_from("<I", raw, p)[0]
    p += 4 + ((fnlen + 3) & ~3) + 18 * 4 + 12
    gc = struct.unpack_from("<i", raw, p)[0]
    p += 4 + gc * 36
    kc = struct.unpack_from("<i", raw, p)[0]
    p += 4 + kc * 12 + 12
    fb_off = p
    fbc = struct.unpack_from("<i", raw, fb_off)[0]
    p += 4
    existing = [struct.unpack_from("<iq", raw, p + i * 12) for i in range(fbc)]
    if any(pid == fallback_pid for _, pid in existing):
        return raw
    ins = p + fbc * 12
    out = bytearray(raw[:fb_off])
    out.extend(struct.pack("<i", fbc + 1))
    out.extend(raw[p:ins])
    out.extend(struct.pack("<iq", 0, fallback_pid))
    out.extend(raw[ins:])
    return bytes(out)


def resolve_data_dir(chosen_path: str) -> str:
    """Resolve Hollow Knight Silksong_Data directory from any user-selected root."""
    candidates = [
        chosen_path,
        os.path.join(chosen_path, "Content"),
        os.path.join(chosen_path, "Hollow Knight Silksong_Data"),
        os.path.join(chosen_path, "Content", "Hollow Knight Silksong_Data"),
    ]
    for c in candidates:
        ra = os.path.join(c, "resources.assets")
        fb = os.path.join(c, "StreamingAssets", "aa", "StandaloneWindows64", "fonts_assets_russian.bundle")
        if os.path.isfile(ra) and os.path.isfile(fb):
            return c
    raise FileNotFoundError(
        "لم يتم العثور على ملفات Silksong في هذا المسار.\n"
        "اختر مجلد اللعبة الرئيسي (الذي يحتوي على Hollow Knight Silksong.exe أو Content)."
    )


def detect_game_dir() -> str:
    guesses = [
        r"C:\XboxGames\Hollow Knight- Silksong\Content",
        r"C:\XboxGames\Hollow Knight- Silksong",
        r"C:\Program Files (x86)\Steam\steamapps\common\Hollow Knight Silksong",
        r"D:\SteamLibrary\steamapps\common\Hollow Knight Silksong",
        r"E:\SteamLibrary\steamapps\common\Hollow Knight Silksong",
        r"C:\GOG Games\Hollow Knight Silksong",
    ]
    for g in guesses:
        try:
            return resolve_data_dir(g)
        except FileNotFoundError:
            continue
    return ""


def _sha256(path: str) -> str:
    h = hashlib.sha256()
    with open(path, "rb") as f:
        for chunk in iter(lambda: f.read(65536), b""):
            h.update(chunk)
    return h.hexdigest().upper()


def install_patch(game_root: str, log=print) -> None:
    data_dir = resolve_data_dir(game_root)
    ra_path = os.path.join(data_dir, "resources.assets")
    fb_path = os.path.join(data_dir, "StreamingAssets", "aa", "StandaloneWindows64", "fonts_assets_russian.bundle")
    backup_dir = os.path.join(os.path.dirname(data_dir), "ArabicPatch_Backup")
    os.makedirs(backup_dir, exist_ok=True)
    bk_ra = os.path.join(backup_dir, "resources.assets")
    bk_fb = os.path.join(backup_dir, "fonts_assets_russian.bundle")

    # Save pristine backup ONLY if not already backed up (or use existing backup as source)
    if not (os.path.isfile(bk_ra) and os.path.isfile(bk_fb)):
        log("جاري حفظ نسخة احتياطية من الملفات الأصلية...")
        shutil.copy2(ra_path, bk_ra)
        shutil.copy2(fb_path, bk_fb)
    else:
        log("تم العثور على نسخة احتياطية سابقة — جاري البناء منها بأمان...")

    # 1. Patch resources.assets dynamically from user's own EN_* sheets
    log("جاري قراءة نصوص اللعبة وتطبيق التعريب...")
    sf = SerializedFileV22(open(bk_ra, "rb").read())
    en_sheets: dict[str, dict[str, str]] = {}
    ru_pids: dict[str, int] = {}
    for obj in sf.objects:
        if obj.class_id != 49:
            continue
        name, script = parse_text_asset(obj.raw_data)
        if name.startswith("EN_"):
            root = ET.fromstring(decrypt_sheet_b64(script))
            en_sheets[name[3:]] = {e.attrib["name"]: (e.text or "") for e in root.findall("entry")}
        elif name.startswith("RU_"):
            ru_pids[name[3:]] = obj.path_id

    trans_dir = os.path.join(DATA_ROOT, "translations_ar")
    if not os.path.isdir(trans_dir):
        trans_dir = os.path.join(_REPO_ROOT, "translations_ar")
    replacements: dict[int, bytes] = {}
    ar_count = 0
    for sheet, en_entries in en_sheets.items():
        if sheet not in ru_pids:
            continue
        entries = dict(en_entries)
        ar_file = os.path.join(trans_dir, f"{sheet}.json")
        if os.path.isfile(ar_file):
            ar_entries = json.load(open(ar_file, encoding="utf-8"))
            processed = {}
            for k, ev in entries.items():
                if _is_keep_english_key(k) or k not in ar_entries:
                    processed[k] = ev
                    continue
                max_chars, align_right = _get_wrap_config(sheet, k)
                out_val = process_silksong_text(ar_entries[k], max_chars=max_chars)
                if align_right and out_val and _HAS_ARABIC_ANY_RE.search(out_val):
                    out_val = f"<align=right>{out_val}</align>"
                processed[k] = out_val
            xml_str = _serialize_entries_xml(processed)
            ar_count += 1
        else:
            if sheet == "MainMenu":
                entries["LANG_CURRENT"] = "Arabic (Dialogues)"
            xml_str = _serialize_entries_xml(entries)
        replacements[ru_pids[sheet]] = build_text_asset(f"RU_{sheet}", encrypt_sheet_b64(xml_str))

    new_ra = sf.rebuild(replacements)
    with open(ra_path, "wb") as f:
        f.write(new_ra)
    log(f"تم تحديث resources.assets بنجاح ({ar_count} ملفات معرّبة).")

    # 2. Patch fonts_assets_russian.bundle using pre-baked SDF pack
    log("جاري حقن الخط العربي داخل حزمة الخطوط...")
    pack = np.load(os.path.join(DATA_ROOT, "arabic_sdf_pack.npz"))
    bundle = UnityFSBundle(open(bk_fb, "rb").read())
    cab_name, cab_flags, cab_bytes = bundle.node_blobs[0]
    ress_name, ress_flags, ress_bytes = bundle.node_blobs[1]
    fsf = SerializedFileV22(cab_bytes)
    by_pid = {o.path_id: o for o in fsf.objects}

    font_repl = {
        PID_RUSSIAN_BODY_FALLBACK: _patch_tmp_fallback(
            by_pid[PID_RUSSIAN_BODY_FALLBACK].raw_data, pack["body_fi"], pack["body_glyphs"]
        ),
        PID_RUSSIAN_TITLE_FALLBACK: _patch_tmp_fallback(
            by_pid[PID_RUSSIAN_TITLE_FALLBACK].raw_data, pack["title_fi"], pack["title_glyphs"]
        ),
        PID_RUSSIAN_BODY: _append_fallback_pptr(by_pid[PID_RUSSIAN_BODY].raw_data, PID_RUSSIAN_BODY_FALLBACK),
        PID_RUSSIAN_TITLE: _append_fallback_pptr(by_pid[PID_RUSSIAN_TITLE].raw_data, PID_RUSSIAN_TITLE_FALLBACK),
    }
    ress_arr = bytearray(ress_bytes)
    ress_arr[0:1048576] = pack["title_atlas_bu"].tobytes()
    ress_arr[1048576:2097152] = pack["body_atlas_bu"].tobytes()
    bundle.node_blobs[0] = (cab_name, cab_flags, fsf.rebuild(font_repl))
    bundle.node_blobs[1] = (ress_name, ress_flags, bytes(ress_arr))
    with open(fb_path, "wb") as f:
        f.write(bundle.write())

    log("اكتمل تثبيت التعريب بنجاح! افتح اللعبة واختر: Arabic (Dialogues) من قائمة اللغة.")


def uninstall_patch(game_root: str, log=print) -> None:
    data_dir = resolve_data_dir(game_root)
    ra_path = os.path.join(data_dir, "resources.assets")
    fb_path = os.path.join(data_dir, "StreamingAssets", "aa", "StandaloneWindows64", "fonts_assets_russian.bundle")
    backup_dir = os.path.join(os.path.dirname(data_dir), "ArabicPatch_Backup")
    bk_ra = os.path.join(backup_dir, "resources.assets")
    bk_fb = os.path.join(backup_dir, "fonts_assets_russian.bundle")
    if not (os.path.isfile(bk_ra) and os.path.isfile(bk_fb)):
        raise FileNotFoundError("لم يتم العثور على مجلد النسخة الاحتياطية ArabicPatch_Backup.")
    shutil.copy2(bk_ra, ra_path)
    shutil.copy2(bk_fb, fb_path)
    log("تمت استعادة ملفات اللعبة الأصلية 100% بنجاح.")


def _cli_test(temp_dir: str) -> None:
    os.makedirs(temp_dir, exist_ok=True)
    ra_dst = os.path.join(temp_dir, "resources.assets")
    fb_dst = os.path.join(temp_dir, "StreamingAssets", "aa", "StandaloneWindows64", "fonts_assets_russian.bundle")
    os.makedirs(os.path.dirname(fb_dst), exist_ok=True)
    proj = _REPO_ROOT
    shutil.copy2(os.path.join(proj, "backup", "resources.assets"), ra_dst)
    shutil.copy2(os.path.join(proj, "backup", "fonts_assets_russian.bundle"), fb_dst)
    orig_ra_hash = _sha256(ra_dst)
    orig_fb_hash = _sha256(fb_dst)

    install_patch(temp_dir)
    assert _sha256(ra_dst) != orig_ra_hash
    assert _sha256(fb_dst) != orig_fb_hash

    sf = SerializedFileV22(open(ra_dst, "rb").read())
    ru_mm = next(
        parse_text_asset(o.raw_data)[1]
        for o in sf.objects
        if o.class_id == 49 and parse_text_asset(o.raw_data)[0] == "RU_MainMenu"
    )
    assert "Arabic (Dialogues)" in decrypt_sheet_b64(ru_mm)

    uninstall_patch(temp_dir)
    assert _sha256(ra_dst) == orig_ra_hash
    assert _sha256(fb_dst) == orig_fb_hash
    print("SilksongArabicSetup CLI roundtrip test PASSED (install + uninstall hashes exact)")


def launch_gui() -> None:
    import tkinter as tk
    from tkinter import filedialog, messagebox, scrolledtext

    root = tk.Tk()
    root.title("Silksong Arabic Setup | مثبّت تعريب سيلك سونغ النظيف")
    root.geometry("640x430")
    root.configure(bg="#14161c")
    root.resizable(False, False)

    fg = "#eeeae0"
    accent = "#c94b4b"
    card = "#1e222b"

    tk.Label(
        root,
        text="تعريب Hollow Knight: Silksong (بدون مودات)",
        font=("Tahoma", 14, "bold"),
        fg=fg,
        bg="#14161c",
    ).pack(pady=(16, 4))
    tk.Label(
        root,
        text="يعرّب المحادثات والمهمات والألواح ومذكرات الصياد مع بقاء القوائم والأسماء بالإنجليزية",
        font=("Tahoma", 9),
        fg="#a9b0bf",
        bg="#14161c",
    ).pack(pady=(0, 12))

    path_frame = tk.Frame(root, bg=card, padx=12, pady=10)
    path_frame.pack(fill="x", padx=18)
    tk.Label(path_frame, text="مجلد اللعبة (Game Folder):", font=("Tahoma", 9, "bold"), fg=fg, bg=card).pack(
        anchor="w"
    )

    row = tk.Frame(path_frame, bg=card)
    row.pack(fill="x", pady=(6, 0))
    path_var = tk.StringVar(value=detect_game_dir())
    entry = tk.Entry(row, textvariable=path_var, font=("Consolas", 9), bg="#101217", fg=fg, insertbackground=fg)
    entry.pack(side="left", fill="x", expand=True, ipady=4)

    def browse() -> None:
        d = filedialog.askdirectory(title="اختر مجلد Hollow Knight: Silksong")
        if d:
            path_var.set(d)

    tk.Button(row, text="تصفح...", command=browse, font=("Tahoma", 9), bg="#2d3340", fg=fg, padx=10).pack(
        side="left", padx=(8, 0)
    )

    log_box = scrolledtext.ScrolledText(
        root, height=11, font=("Tahoma", 9), bg="#0f1116", fg="#d6dbe6", state="disabled"
    )
    log_box.pack(fill="both", expand=True, padx=18, pady=12)

    def append_log(msg: str) -> None:
        def _do() -> None:
            log_box.configure(state="normal")
            log_box.insert("end", msg + "\n")
            log_box.see("end")
            log_box.configure(state="disabled")

        root.after(0, _do)

    btn_frame = tk.Frame(root, bg="#14161c")
    btn_frame.pack(fill="x", padx=18, pady=(0, 16))

    def run_action(fn, done_title: str) -> None:
        target = path_var.get().strip()
        if not target:
            messagebox.showwarning("تنبيه", "من فضلك اختر مجلد اللعبة أولاً.")
            return
        btn_install.configure(state="disabled")
        btn_restore.configure(state="disabled")

        def worker() -> None:
            try:
                fn(target, log=append_log)
                root.after(0, lambda: messagebox.showinfo(done_title, "تمت العملية بنجاح!"))
            except Exception as exc:
                append_log(f"خطأ: {exc}")
                root.after(0, lambda e=exc: messagebox.showerror("خطأ", str(e)))
            finally:
                root.after(0, lambda: (btn_install.configure(state="normal"), btn_restore.configure(state="normal")))

        threading.Thread(target=worker, daemon=True).start()

    btn_install = tk.Button(
        btn_frame,
        text="تثبيت التعريب (Install)",
        command=lambda: run_action(install_patch, "تم التثبيت"),
        font=("Tahoma", 10, "bold"),
        bg=accent,
        fg="#ffffff",
        padx=18,
        pady=6,
    )
    btn_install.pack(side="right")

    btn_restore = tk.Button(
        btn_frame,
        text="استعادة الأصل (Uninstall)",
        command=lambda: run_action(uninstall_patch, "تمت الاستعادة"),
        font=("Tahoma", 10),
        bg="#2d3340",
        fg=fg,
        padx=14,
        pady=6,
    )
    btn_restore.pack(side="left")

    append_log("جاهز. اختر مجلد اللعبة واضغط على (تثبيت التعريب).")
    root.mainloop()


if __name__ == "__main__":
    if len(sys.argv) >= 3 and sys.argv[1] == "--cli-test":
        _cli_test(sys.argv[2])
    else:
        launch_gui()
