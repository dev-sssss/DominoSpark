#!/usr/bin/env python3
"""Publish an over-the-air level pack for Domino Spark.

Writes Build/levels_cdn/packs/pack-XXXX.json (same schema as
Assets/Resources/Levels/domino_levels.json, only levels first..last) and
updates Build/levels_cdn/manifest.json with the pack's sha256 and byte count.
Every level is re-verified with the Python simulator before anything is written.
The contract is in _design_spec/LEVEL_SERVICE_CONTRACT.md.

Examples:
  # generate levels 501-600 with the existing generator and publish them as pack-0001
  python3 Tools/publish_level_pack.py --first 501 --last 600 --generate
  # publish levels taken from an existing level file
  python3 Tools/publish_level_pack.py --first 501 --last 600 --source my_levels.json
  # also copy the pack and manifest into LevelPacks/ (committed sample)
  python3 Tools/publish_level_pack.py --first 501 --last 600 --generate --copy-to LevelPacks
"""

import argparse
import datetime
import hashlib
import json
import os
import shutil
import sys
import time
from multiprocessing import Pool

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import generate_domino_levels as gen  # noqa: E402

ROOT = os.path.normpath(os.path.join(HERE, ".."))
DEFAULT_CDN = os.path.join(ROOT, "Build", "levels_cdn")
BUNDLED = gen.default_out()
GAME = "domino-spark"
MANIFEST_SCHEMA = 1
LEVEL_FORMAT_VERSION = 2   # the "version" field of the level file format
DEFAULT_MIN_APP = "1.0.0"


# --------------------------------------------------------------------------
# Manifest helpers (shared with publish_theme.py)
# --------------------------------------------------------------------------
def sha256_file(path):
    h = hashlib.sha256()
    with open(path, "rb") as f:
        for chunk in iter(lambda: f.read(1 << 16), b""):
            h.update(chunk)
    return h.hexdigest()


def now_iso():
    return datetime.datetime.now(datetime.timezone.utc).replace(microsecond=0).strftime("%Y-%m-%dT%H:%M:%SZ")


def load_manifest(cdn):
    path = os.path.join(cdn, "manifest.json")
    if os.path.exists(path):
        with open(path, encoding="utf-8") as f:
            m = json.load(f)
    else:
        m = {}
    m.setdefault("schema", MANIFEST_SCHEMA)
    m.setdefault("game", GAME)
    m.setdefault("updatedAt", now_iso())
    m.setdefault("minAppVersion", DEFAULT_MIN_APP)
    m.setdefault("packs", [])
    m.setdefault("retiredPacks", [])
    m.setdefault("themes", [])
    m.setdefault("retiredThemes", [])
    return m


def write_atomic(path, data):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    tmp = path + ".tmp"
    with open(tmp, "wb") as f:
        f.write(data)
    os.replace(tmp, path)


def save_manifest(cdn, m):
    m["updatedAt"] = now_iso()
    write_atomic(os.path.join(cdn, "manifest.json"),
                 (json.dumps(m, indent=2) + "\n").encode("utf-8"))


# --------------------------------------------------------------------------
# Packs
# --------------------------------------------------------------------------
def _verify(lvl):
    return lvl["id"], gen.verify_level(lvl)


def load_levels(source, first, last):
    with open(source, encoding="utf-8") as f:
        data = json.load(f)
    return [l for l in data["levels"] if first <= l["id"] <= last]


def next_pack_id(manifest):
    used = [int(p["id"].split("-")[1]) for p in manifest["packs"] if p["id"].startswith("pack-")]
    used += [int(r.split("-")[1]) for r in manifest["retiredPacks"] if r.startswith("pack-")]
    return "pack-%04d" % (max(used, default=0) + 1)


def main(argv=None):
    ap = argparse.ArgumentParser(description=__doc__.split("\n\n")[0])
    ap.add_argument("--first", type=int, required=True)
    ap.add_argument("--last", type=int, required=True)
    ap.add_argument("--generate", action="store_true",
                    help="generate the levels with Tools/generate_domino_levels.py")
    ap.add_argument("--source", help="level file to take the levels from (default: the bundled file)")
    ap.add_argument("--cdn", default=DEFAULT_CDN)
    ap.add_argument("--id", help="pack id (default: next free pack-XXXX)")
    ap.add_argument("--min-app", default=DEFAULT_MIN_APP)
    ap.add_argument("--workers", type=int, default=os.cpu_count() or 1)
    ap.add_argument("--no-unique-check", action="store_true",
                    help="skip the (slow) unique-solution check during verification")
    ap.add_argument("--copy-to", help="also copy the pack and manifest into this folder")
    args = ap.parse_args(argv)

    with open(BUNDLED, encoding="utf-8") as f:
        bundled_last = max(l["id"] for l in json.load(f)["levels"])
    if args.first <= bundled_last:
        ap.error("level %d is already bundled (bundle ends at %d)" % (args.first, bundled_last))
    if args.last < args.first:
        ap.error("--last must be >= --first")

    manifest = load_manifest(args.cdn)
    for p in manifest["packs"]:
        if not (args.last < p["firstLevel"] or args.first > p["lastLevel"]):
            ap.error("range overlaps %s (%d-%d)" % (p["id"], p["firstLevel"], p["lastLevel"]))

    ids = list(range(args.first, args.last + 1))
    t0 = time.time()
    if args.generate:
        with Pool(args.workers) as pool:
            levels = pool.map(gen.generate_level, ids, 1)
        print("generated %d levels in %.1fs" % (len(levels), time.time() - t0))
    else:
        levels = load_levels(args.source or BUNDLED, args.first, args.last)
    if [l["id"] for l in levels] != ids:
        ap.error("source does not contain exactly levels %d-%d" % (args.first, args.last))

    t0 = time.time()
    check = (lambda l: (l["id"], gen.verify_level(l, check_unique=False))) if args.no_unique_check else _verify
    with Pool(args.workers) as pool:
        results = pool.map(check, levels, 1) if not args.no_unique_check else [check(l) for l in levels]
    bad = [(i, p) for i, p in results if p]
    for i, p in bad:
        print("level %d: %s" % (i, "; ".join(p)))
    if bad:
        print("refusing to publish: %d levels failed verification" % len(bad))
        return 1
    print("verified %d levels in %.1fs" % (len(levels), time.time() - t0))

    pack_id = args.id or next_pack_id(manifest)
    rel = "packs/%s.json" % pack_id
    path = os.path.join(args.cdn, rel)
    if os.path.exists(path):
        ap.error("%s already exists; packs are immutable, publish a new id" % rel)
    tmp = path + ".tmp"
    gen.write_levels(tmp, levels)
    os.replace(tmp, path)

    manifest["packs"].append({
        "id": pack_id,
        "firstLevel": args.first,
        "lastLevel": args.last,
        "levelFormatVersion": LEVEL_FORMAT_VERSION,
        "minAppVersion": args.min_app,
        "url": rel,
        "sha256": sha256_file(path),
        "bytes": os.path.getsize(path),
    })
    manifest["packs"].sort(key=lambda p: p["firstLevel"])
    save_manifest(args.cdn, manifest)
    print("wrote %s (%d bytes) and manifest.json" % (path, os.path.getsize(path)))
    print(json.dumps(gen.summarize(levels)))

    if args.copy_to:
        dst = os.path.join(ROOT, args.copy_to) if not os.path.isabs(args.copy_to) else args.copy_to
        os.makedirs(os.path.join(dst, "packs"), exist_ok=True)
        shutil.copyfile(path, os.path.join(dst, rel))
        shutil.copyfile(os.path.join(args.cdn, "manifest.json"), os.path.join(dst, "manifest.json"))
        print("copied pack and manifest to", dst)
    return 0


if __name__ == "__main__":
    sys.exit(main())
