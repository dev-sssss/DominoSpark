#!/usr/bin/env python3
"""Publish an over-the-air theme for Domino Spark.

Takes a theme source folder (theme.json plus optional PNG/JPG textures whose
`url` in theme.json is a file name next to it), validates it the way the game
does, writes Build/levels_cdn/themes/<id>-v<version>.json and
Build/levels_cdn/themes/<id>-v<version>/<file>, rewrites the texture urls and
sha256 values, and adds or replaces the theme's entry in manifest.json.
Contract: _design_spec/LEVEL_SERVICE_CONTRACT.md.

Examples:
  python3 Tools/publish_theme.py LevelPacks/theme_sources/sunset-arcade
  python3 Tools/publish_theme.py LevelPacks/theme_sources/sunset-arcade --copy-to LevelPacks
  python3 Tools/publish_theme.py --retire sunset-arcade
  python3 Tools/publish_theme.py --make-sample-background LevelPacks/theme_sources/sunset-arcade/bg.png
"""

import argparse
import json
import os
import re
import shutil
import struct
import sys
import zlib

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
from publish_level_pack import DEFAULT_CDN, ROOT, load_manifest, save_manifest, sha256_file, write_atomic  # noqa: E402

THEME_SCHEMA = 1
ID_RE = re.compile(r"^[a-z0-9][a-z0-9_-]{0,47}$")
FILE_RE = re.compile(r"^[A-Za-z0-9][A-Za-z0-9_.-]{0,63}\.(png|jpg|jpeg)$", re.I)
COLOR_RE = re.compile(r"^#([0-9A-Fa-f]{3}|[0-9A-Fa-f]{4}|[0-9A-Fa-f]{6}|[0-9A-Fa-f]{8})$")
PRESETS = {
    "pipStyle": ("recessed_gold", "neon_dot", "etched_glass"),
    "tileBevel": ("soft", "sharp", "glass"),
    "joinLook": ("candy_gold", "neon_tube", "chrome_glass"),
    "pillShape": ("rounded", "capsule", "squircle"),
}
RANGES = {
    "material": {"dominoMetallic": (0, 1), "dominoSmoothness": (0, 1), "dominoEmission": (0, 4),
                 "tileSmoothness": (0, 1), "joinMetallic": (0, 1), "joinSmoothness": (0, 1),
                 "joinEmission": (0, 4), "transparency": (0, 1), "rimGlow": (0, 4),
                 "sunIntensity": (0, 4), "sunPitch": (-90, 90), "sunYaw": (-360, 360)},
    "post": {"bloom": (0, 5), "bloomThreshold": (0, 2), "vignette": (0, 1),
             "saturation": (-100, 100), "contrast": (-100, 100)},
}
BUILT_IN = {"juicy_toybox", "neon_electro_pop", "glassmorphic_chrome"}
MAX_TEXTURE_BYTES = 2 * 1024 * 1024
MAX_PIXELS = 2048
MAX_THEME_BYTES = 64 * 1024


def image_size(path):
    with open(path, "rb") as f:
        data = f.read()
    if data[:4] == b"\x89PNG":
        return struct.unpack(">II", data[16:24])
    if data[:3] == b"\xff\xd8\xff":
        i = 2
        while i < len(data):
            if data[i] != 0xFF:
                i += 1
                continue
            marker = data[i + 1]
            if marker in (0xC0, 0xC1, 0xC2):
                h, w = struct.unpack(">HH", data[i + 5:i + 9])
                return w, h
            i += 2 + struct.unpack(">H", data[i + 2:i + 4])[0]
    raise ValueError("%s is not a PNG or JPEG" % path)


def validate(theme):
    """Mirror of ThemeValidator.Validate in the game. Returns a list of problems."""
    p = []
    if theme.get("schema", 1) != THEME_SCHEMA:
        p.append("unknown schema %r" % theme.get("schema"))
    tid = theme.get("id", "")
    if not ID_RE.match(tid):
        p.append("bad id %r" % tid)
    if tid in BUILT_IN:
        p.append("id %r is a built-in theme" % tid)
    if not 1 <= len(theme.get("name", "")) <= 32:
        p.append("name must be 1-32 characters")
    if int(theme.get("version", 0)) < 1:
        p.append("version must be >= 1")
    if not 0 <= int(theme.get("price", 0)) <= 100000:
        p.append("price out of range")
    for k, v in theme.get("palette", {}).items():
        if not isinstance(v, str) or not COLOR_RE.match(v):
            p.append("palette.%s=%r is not a colour" % (k, v))
    pc = theme.get("particleColors", [])
    if len(pc) > 16 or any(not COLOR_RE.match(c) for c in pc):
        p.append("bad particleColors")
    for group, fields in RANGES.items():
        for k, v in theme.get(group, {}).items():
            if k in fields and not fields[k][0] <= v <= fields[k][1]:
                p.append("%s.%s=%r outside %r" % (group, k, v, fields[k]))
    for k, v in theme.get("style", {}).items():
        if k in PRESETS and v not in PRESETS[k]:
            p.append("style.%s=%r is not a preset" % (k, v))
    tex = theme.get("textures", [])
    if len(tex) > 4:
        p.append("too many textures")
    slots = [t.get("slot") for t in tex]
    if any(s != "background" for s in slots) or len(set(slots)) != len(slots):
        p.append("texture slots must be unique and one of: background")
    return p


def png_bytes(w, h, pixel):
    raw = bytearray()
    for y in range(h):
        raw.append(0)
        for x in range(w):
            raw.extend(pixel(x, y))

    def chunk(tag, data):
        c = struct.pack(">I", len(data)) + tag + data
        return c + struct.pack(">I", zlib.crc32(tag + data) & 0xFFFFFFFF)
    return (b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", w, h, 8, 2, 0, 0, 0))
            + chunk(b"IDAT", zlib.compress(bytes(raw), 9)) + chunk(b"IEND", b""))


def make_sample_background(path, w=512, h=512):
    """Original sunset-arcade backdrop: warm radial glow, horizon bands and a soft grid."""
    top, mid, low = (255, 170, 102), (232, 84, 128), (40, 18, 66)

    def mix(a, b, t):
        return tuple(int(a[i] + (b[i] - a[i]) * t) for i in range(3))

    def pixel(x, y):
        u, v = x / (w - 1), y / (h - 1)
        d = min(1.0, ((u - 0.5) ** 2 + (v - 0.45) ** 2) ** 0.5 * 1.6)
        c = mix(top, mid, d / 0.55) if d < 0.55 else mix(mid, low, (d - 0.55) / 0.45)
        if (x % 64 < 2 or y % 64 < 2) and d > 0.35:
            c = mix(c, (255, 120, 180), 0.35)
        return bytes(c)
    write_atomic(path, png_bytes(w, h, pixel))
    print("wrote", path)


def retire(cdn, theme_id):
    m = load_manifest(cdn)
    m["themes"] = [t for t in m["themes"] if t["id"] != theme_id]
    if theme_id not in m["retiredThemes"]:
        m["retiredThemes"].append(theme_id)
    save_manifest(cdn, m)
    print("retired", theme_id)


def publish(src, cdn, min_app, copy_to):
    with open(os.path.join(src, "theme.json"), encoding="utf-8") as f:
        theme = json.load(f)
    problems = validate(theme)
    tid, ver = theme.get("id", ""), int(theme.get("version", 1))
    stem = "%s-v%d" % (tid, ver)
    assets = []
    for t in theme.get("textures", []):
        name = os.path.basename(t["url"])
        path = os.path.join(src, name)
        if not FILE_RE.match(name) or not os.path.exists(path):
            problems.append("texture %r missing or not a .png/.jpg" % t["url"])
            continue
        size = os.path.getsize(path)
        w, h = image_size(path)
        if size > MAX_TEXTURE_BYTES or w > MAX_PIXELS or h > MAX_PIXELS:
            problems.append("texture %s is %d bytes, %dx%d (max 2 MB, 2048 px)" % (name, size, w, h))
            continue
        url = "themes/%s/%s" % (stem, name)
        sha = sha256_file(path)
        t["url"], t["sha256"] = url, sha
        assets.append((path, {"url": url, "sha256": sha, "bytes": size}))
    if problems:
        print("refusing to publish:\n  " + "\n  ".join(problems))
        return 1

    m = load_manifest(cdn)
    old = [t for t in m["themes"] if t["id"] == tid]
    if old and old[0]["version"] >= ver:
        print("manifest already has %s v%d; bump the version" % (tid, old[0]["version"]))
        return 1
    for path, a in assets:
        dst = os.path.join(cdn, a["url"])
        os.makedirs(os.path.dirname(dst), exist_ok=True)
        shutil.copyfile(path, dst)
    doc = (json.dumps(theme, indent=2) + "\n").encode("utf-8")
    if len(doc) > MAX_THEME_BYTES:
        print("theme document is larger than 64 KB")
        return 1
    rel = "themes/%s.json" % stem
    write_atomic(os.path.join(cdn, rel), doc)
    m["themes"] = [t for t in m["themes"] if t["id"] != tid] + [{
        "id": tid, "version": ver, "themeSchema": THEME_SCHEMA, "minAppVersion": min_app,
        "url": rel, "sha256": sha256_file(os.path.join(cdn, rel)), "bytes": len(doc),
        "assets": [a for _, a in assets]}]
    m["retiredThemes"] = [r for r in m["retiredThemes"] if r != tid]
    save_manifest(cdn, m)
    print("published %s (%d bytes, %d assets) and updated manifest.json" % (rel, len(doc), len(assets)))

    if copy_to:
        dst = copy_to if os.path.isabs(copy_to) else os.path.join(ROOT, copy_to)
        os.makedirs(os.path.join(dst, "themes", stem), exist_ok=True)
        shutil.copyfile(os.path.join(cdn, rel), os.path.join(dst, rel))
        for _, a in assets:
            shutil.copyfile(os.path.join(cdn, a["url"]), os.path.join(dst, a["url"]))
        shutil.copyfile(os.path.join(cdn, "manifest.json"), os.path.join(dst, "manifest.json"))
        print("copied theme and manifest to", dst)
    return 0


def main(argv=None):
    ap = argparse.ArgumentParser(description=__doc__.split("\n\n")[0])
    ap.add_argument("source", nargs="?", help="theme source folder containing theme.json")
    ap.add_argument("--cdn", default=DEFAULT_CDN)
    ap.add_argument("--min-app", default="1.0.0")
    ap.add_argument("--copy-to", help="also copy the published files and manifest into this folder")
    ap.add_argument("--retire", metavar="ID", help="move a theme to retiredThemes")
    ap.add_argument("--make-sample-background", metavar="PNG", help="write the sample sunset-arcade backdrop")
    args = ap.parse_args(argv)
    if args.make_sample_background:
        make_sample_background(args.make_sample_background)
        return 0
    if args.retire:
        retire(args.cdn, args.retire)
        return 0
    if not args.source:
        ap.error("give a theme source folder")
    return publish(args.source, args.cdn, args.min_app, args.copy_to)


if __name__ == "__main__":
    sys.exit(main())
