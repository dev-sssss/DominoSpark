#!/usr/bin/env python3
"""Domino Spark level generator v3 (the locked Dec 2026 level plan).

Builds on generate_domino_levels.py (same cascade rules, same solver, same level
format) and changes how levels are planned and carved:

  Grids      levels 1-30 6x12, 31-100 8x13, 101+ 9x15 (tall boards for the compact look)
  Tray       1-3: 1 piece, 4-10: 2, 11-20: 3, 21-40: 4, 41-70: 5, 71-120: 6,
             121-250: 7, 251+: 7-8 (never more than 8 slots)
  Boss       every 10th level: one more slot (max 8) and one more decoy (from 40);
             the level after a boss is a breather with one slot fewer
  Decoys     none before 60; 60-120 sometimes 1; 121-250 usually 1; 251+ 1-2
             (a decoy is a look-alike of a tray piece that cannot replace any of them)
  Bunching   before 60 no two slots touch; from 60 pairs may touch; three or more
             touching slots only on boss levels
  New joins  splitter 6, bomb 11, gates 21, capacitor 31, spring 36, tri-fork 41,
             overpass 48, pulse 56, portal 64, overdrive 72, turntable 85.
             On its intro level the new piece is always one of the slots.
             No prism, no booster.
  Every level has exactly one solution (exhaustive solver), and its recorded
  solution replays to the recorded event hash.

Usage:
  python3 generate_levels_v3.py --first 1 --last 600 --out ../Build/levels_v3 [--jobs N]
  python3 generate_levels_v3.py --assemble --out ../Build/levels_v3
Each level is written to <out>/L0001.json as soon as it is found, so a stopped run
resumes where it left off.
"""
import argparse, glob, json, math, os, random, sys, time
from collections import Counter
from multiprocessing import Pool

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import generate_domino_levels as G
from generate_domino_levels import *  # noqa: F401,F403

SEED = 20261211

INTRO = [("splitter", 6), ("bomb", 11), ("gates", 21), ("capacitor", 31), ("spring", 36),
         ("trifork", 41), ("overpass", 48), ("pulse", 56), ("portal", 64), ("overdrive", 72),
         ("turntable", 85)]
INTRO_AT = {lv: m for m, lv in INTRO}
DECO_MECHS = ("capacitor", "spring", "trifork", "overpass", "pulse", "portal", "overdrive", "turntable")
SPECIAL = (SPRING, CAPACITOR, OVERPASS, OVERDRIVE, PULSE, TURNTABLE)


def unlocked(n, mech):
    return any(m == mech and n >= lv for m, lv in INTRO)


def grid(n):
    return (6, 12) if n <= 30 else (8, 13) if n <= 100 else (9, 15)


def is_boss(n):
    return n >= 10 and n % 10 == 0


def plan(n, rng):
    """Slots, decoys and pieces for level n."""
    if n <= 3:
        slots = 1
    elif n <= 10:
        slots = 2
    elif n <= 20:
        slots = 3
    elif n <= 40:
        slots = 4
    elif n <= 70:
        slots = 5
    elif n <= 120:
        slots = 6
    elif n <= 250:
        slots = 7
    else:
        slots = 8 if rng.random() < 0.5 else 7
    if is_boss(n) and n >= 20:
        slots = min(8, slots + 1)
    elif n > 11 and n % 10 == 1:
        slots = max(1, slots - 1)
    if n < 60:
        decoys = 0
    elif n <= 120:
        decoys = 1 if rng.random() < 0.35 else 0
    elif n <= 250:
        decoys = 1 if rng.random() < 0.7 else 0
    else:
        decoys = 2 if rng.random() < 0.4 else 1
    if is_boss(n) and n >= 40:
        decoys = min(2, decoys + 1)
    return slots, decoys


def lookalikes(k, m):
    c = canonical(m)
    out = []
    if k == DOMINO and c == 5:
        out += [(CAPACITOR, 5), (OVERDRIVE, 5), (PULSE, 5), (DOMINO, 3)]
    elif k == DOMINO and c == 3:
        out += [(DOMINO, 7), (DOMINO, 5)]
    elif k == DOMINO and c == 7:
        out += [(DOMINO, 15), (DOMINO, 3), (FIRECRACKER, 15)]
    elif k == DOMINO and c == 15:
        out += [(FIRECRACKER, 15), (DOMINO, 7), (OVERPASS, 15)]
    elif k in (CAPACITOR, OVERDRIVE, PULSE):
        out += [(DOMINO, 5)] + [(x, 5) for x in (CAPACITOR, OVERDRIVE, PULSE) if x != k]
    elif k == SPRING:
        out += [(DOMINO, 5), (CAPACITOR, 5)]
    elif k == OVERPASS:
        out += [(TURNTABLE, 5), (DOMINO, 15)]
    elif k == TURNTABLE:
        out += [(OVERPASS, 15), (DOMINO, 15)]
    elif k == FIRECRACKER:
        out += [(DOMINO, 15), (DOMINO, 7)]
    return out


def available_class(n, k, m):
    """Pieces a player of level n has already met (decoys never show an unknown piece)."""
    if k == DOMINO:
        pc = popcount(m)
        if pc == 3:
            return unlocked(n, "splitter")
        if pc == 4:
            return unlocked(n, "trifork")
        return True
    name = {CAPACITOR: "capacitor", SPRING: "spring", OVERPASS: "overpass", PULSE: "pulse",
            OVERDRIVE: "overdrive", TURNTABLE: "turntable", FIRECRACKER: "bomb"}.get(k)
    return name is not None and unlocked(n, name)


def params(n, rng):
    w, h = grid(n)
    slots, decoys = plan(n, rng)
    p = G.level_params(81, rng)
    p.update(n=n, w=w, h=h, gaps=slots, required={}, extra_mechs=0, title=None,
             decoy=False, spread_gaps=n < 60, boosters=0, min_boosters=0, race=False,
             fire_gap=unlocked(n, "bomb"))
    p["tier"] = (n, w, h, slots, (0, 0))
    p["frac"] = (0.34 if n <= 30 else 0.39 if n <= 100 else 0.43) + rng.uniform(-0.03, 0.03)
    if n < 6:
        splits = 0
    elif n <= 10:
        splits = 1
    elif n <= 60:
        splits = rng.randint(1, 2)
    else:
        splits = rng.randint(1, 3)
    p["splits"] = splits
    p["min_splits"] = 1 if 6 <= n <= 10 else 0
    fire = 0
    if unlocked(n, "bomb"):
        fire = 1 if (n == 11 or rng.random() < 0.4) else 0
    p["fire"] = p["min_fire"] = fire
    gates = 0
    if unlocked(n, "gates"):
        gates = 1 if (n == 21 or rng.random() < 0.4) else 0
        if n > 100 and rng.random() < 0.25:
            gates += 1
    p["gates"] = gates
    p["min_gates"] = 1 if n == 21 else 0
    if gates and p["splits"] < 1:
        p["splits"] = 1
    # Decorations: the intro mech is required; extras drawn from what is unlocked.
    pool = [m for m in DECO_MECHS if unlocked(n, m)]
    want = []
    intro = INTRO_AT.get(n)
    if intro in DECO_MECHS:
        want.append((intro, True))
    if pool:
        lo, hi = (1, 2) if n < 60 else (2, 4) if n < 120 else (4, 6)
        for _ in range(rng.randint(lo, hi)):
            want.append((rng.choice(pool), False))
    p["_want"] = want
    p["_decoys"] = decoys
    p["_force"] = intro
    return p


def kind_of_mech(lay, c, mech):
    k, m = lay.kind[c], lay.mask[c]
    return {"splitter": k == DOMINO and popcount(m) == 3, "trifork": k == DOMINO and m == 15,
            "bomb": k == FIRECRACKER, "capacitor": k == CAPACITOR, "spring": k == SPRING,
            "overpass": k == OVERPASS, "pulse": k == PULSE, "overdrive": k == OVERDRIVE,
            "turntable": k == TURNTABLE}.get(mech, False)


def pick_slots(rng, lay, p):
    n, slots = p["n"], p["gaps"]
    W = lay.w
    cands = []
    for c in range(lay.w * lay.h):
        k, m = lay.kind[c], lay.mask[c]
        if k in SPECIAL:
            wgt = 12.0
        elif k == FIRECRACKER and p["fire_gap"]:
            wgt = 5.0
        elif k == DOMINO:
            pc = popcount(m)
            wgt = 7.0 if m == 0xF else 3.0 if pc == 3 else 1.2 if m not in (5, 10) else 0.4
        else:
            continue
        cands.append((c, wgt))
    near = lambda a, b: abs(a % W - b % W) + abs(a // W - b // W) == 1
    chosen = []
    force = p["_force"]
    if force and force not in ("gates", "portal"):
        fc = [c for c, _ in cands if kind_of_mech(lay, c, force)]
        if not fc:
            return None
        chosen.append(rng.choice(fc))
    boss = is_boss(n)
    while len(chosen) < slots:
        pool = [(c, wg) for c, wg in cands if c not in chosen]
        if p["spread_gaps"]:
            pool = [(c, wg) for c, wg in pool if not any(near(c, g) for g in chosen)]
        elif chosen and rng.random() < (0.45 if boss else 0.25):
            nb = [(c, wg) for c, wg in pool if any(near(c, g) for g in chosen)]
            if nb:
                pool = nb
        if not pool:
            return None
        tot = sum(x[1] for x in pool)
        r = rng.random() * tot
        for c, wg in pool:
            r -= wg
            if r <= 0:
                break
        chosen.append(c)
    # Three or more touching slots only on boss levels.
    if not boss and any(sum(near(c, g) for g in chosen) >= 2 for c in chosen):
        return None
    if n >= 31:
        joins = sum(1 for c in chosen if lay.kind[c] != DOMINO or popcount(lay.mask[c]) >= 3)
        if joins < slots - (1 if slots >= 3 else 0) - (1 if slots >= 7 else 0):
            return None
    return sorted(chosen)


def carve(rng, lay, p):
    n, ndecoy = p["n"], p["_decoys"]
    gaps = pick_slots(rng, lay, p)
    if gaps is None:
        return None
    full = Board(lay.w, lay.h, lay.kind[:], lay.mask[:], lay.color[:])
    solved = simulate(full)
    if not solved.success:
        return None
    kind, mask, color = lay.kind[:], lay.mask[:], lay.color[:]
    intended = [(kind[c], mask[c]) for c in gaps]
    for c in gaps:
        kind[c], mask[c], color[c] = SLOT, 0, 0
    board = Board(lay.w, lay.h, kind, mask, color)
    base = [(k, scramble(rng, k, m)) for k, m in intended]
    big = len(gaps) >= 6
    s0 = solve(board, base, node_cap=400000 if big else 120000)
    if s0["aborted"] or len(s0["solutions"]) != 1:
        return None
    tray, sol = base, s0
    if ndecoy:
        ALL = [(DOMINO, 5), (DOMINO, 3), (DOMINO, 7), (DOMINO, 15), (CAPACITOR, 5), (OVERDRIVE, 5),
               (PULSE, 5), (SPRING, 1), (FIRECRACKER, 15), (OVERPASS, 15), (TURNTABLE, 5)]
        ALL = [x for x in ALL if available_class(n, *x)]

        def substitutes(k, m):
            for i in range(len(gaps)):
                for mm in mask_rotations(m):
                    asg = {j: intended[j] for j in range(len(gaps))}
                    asg[i] = (k, mm)
                    if simulate(board, asg).success:
                        return True
            return False
        usable = [x for x in ALL if not substitutes(*x)]
        ucls = {(a, canonical(b)) for a, b in usable}
        look = []
        for k, m in intended:
            look += [x for x in lookalikes(k, m) if (x[0], canonical(x[1])) in ucls]
        pool = list(dict.fromkeys(look)) or usable
        if len(pool) < ndecoy:
            pool = list(dict.fromkeys(pool + usable))
        sol = None
        for _ in range(6):
            rng.shuffle(pool)
            decoys, seen = [], set()
            for k, m in pool:
                if len(decoys) >= ndecoy:
                    break
                if (k, canonical(m)) in seen:
                    continue
                seen.add((k, canonical(m)))
                decoys.append((k, rot_cw(m, rng.randrange(4))))
            if len(decoys) < ndecoy:
                return None
            tray = base + decoys
            rng.shuffle(tray)
            s1 = solve(board, tray, node_cap=1200000 if big else 300000)
            if not s1["aborted"] and len(s1["solutions"]) == 1:
                sol = s1
                break
        if sol is None:
            return None
    else:
        tray = base[:]
        rng.shuffle(tray)
    assign = {i: intended[i] for i in range(len(gaps))}
    if sol["solutions"][0] != assign:
        return None
    res = simulate(board, assign)
    if not res.success or res.hash != solved.hash:
        return None
    used, solution = set(), []
    for si, (k, m) in enumerate(intended):
        cls = piece_class(k, m)
        for ti, (tk, tm) in enumerate(tray):
            if ti not in used and piece_class(tk, tm) == cls:
                used.add(ti)
                solution.append({"slot": si, "tray": ti, "m": m})
                break
    t_of = {}
    for t, c, k, d in res.log:
        if k == EV_TOPPLE and c not in t_of:
            t_of[c] = t
    gates = [{"c": col, "switchTick": t_of[x], "gateTick": t_of[y],
              "slack": t_of[y] - t_of[x] - SWITCH_LATENCY} for col, x, y in lay.gates]
    nodes = sol["nodes"]
    score = len(gaps) * 1.0 + len(used ^ set(range(len(tray)))) * 1.2 + lay.splits * 0.5 + \
        len(lay.gates) * 0.8 + math.log2(max(1, nodes)) * 0.45
    return {
        "id": n,
        "w": lay.w, "h": lay.h,
        "difficulty": max(1, min(10, int(round(score * 10.0 / 22.0)))),
        "rows": encode_rows(board),
        "slots": [{"x": c % lay.w, "y": c // lay.w} for c in gaps],
        "tray": [{"k": KIND_TO_CHAR[k], "m": m} for k, m in tray],
        "solution": solution,
        "branches": lay.splits + 1,
        "boosters": 0,
        "firecrackers": lay.fire,
        "gates": gates,
        "fuseRace": False,
        "joins": join_counts(board, tray),
        "expect": {"targets": res.targets, "lastTick": res.last_tick,
                   "crownTick": res.crown_tick, "events": len(res.log), "hash": res.hash},
        "analysis": {"placements": count_placements(len(gaps), tray), "nodes": nodes,
                     "solutions": 1, "decoys": len(tray) - len(gaps),
                     "boss": is_boss(n), "traps": dict(sol["fails"])},
    }


def generate(n):
    rng = random.Random(SEED * 1000003 + n)
    t0 = time.time()
    for attempt in range(600):
        p = params(n, rng)
        lay = build_layout(rng, p)
        if lay is None:
            continue
        lay.mechs = Counter()
        lay.deco_state = {"pair": 0, "prism": 0}
        lay.want = list(p["_want"])
        if not add_firecrackers(rng, lay, p) or not add_gates(rng, lay, p):
            continue
        if not decorate(rng, lay, p, "pre") or not place_crown(lay) or not decorate(rng, lay, p, "post"):
            continue
        erode_edges(rng, lay)
        if n > 10:
            add_chasms(rng, lay)
        for _ in range(20):
            lvl = carve(rng, lay, p)
            if lvl is not None:
                if is_boss(n):
                    lvl["title"] = "BOSS"
                lvl["analysis"]["attempts"] = attempt + 1
                lvl["analysis"]["seconds"] = round(time.time() - t0, 1)
                return lvl
    return None


def work(args):
    n, out = args
    path = os.path.join(out, "L%04d.json" % n)
    if os.path.exists(path):
        return n, "skip", 0.0
    t = time.time()
    lvl = generate(n)
    if lvl is None:
        return n, "FAILED", time.time() - t
    probs = [x for x in verify_level(lvl, check_unique=False)]
    if probs:
        return n, "BAD " + "; ".join(probs), time.time() - t
    tmp = path + ".tmp"
    with open(tmp, "w") as f:
        json.dump(lvl, f, separators=(",", ":"))
    os.replace(tmp, path)
    return n, "ok %d slots, %d decoys" % (len(lvl["slots"]), lvl["analysis"]["decoys"]), time.time() - t


def assemble(out, first, last, dest):
    levels = []
    for n in range(first, last + 1):
        with open(os.path.join(out, "L%04d.json" % n)) as f:
            levels.append(json.load(f))
    G.write_levels(dest, levels)
    print("wrote", dest, len(levels), "levels")


if __name__ == "__main__":
    ap = argparse.ArgumentParser()
    ap.add_argument("--first", type=int, default=1)
    ap.add_argument("--last", type=int, default=600)
    ap.add_argument("--out", default=os.path.join(HERE, "..", "Build", "levels_v3"))
    ap.add_argument("--jobs", type=int, default=max(1, (os.cpu_count() or 2) - 1))
    ap.add_argument("--assemble", metavar="DEST")
    a = ap.parse_args()
    os.makedirs(a.out, exist_ok=True)
    if a.assemble:
        assemble(a.out, a.first, a.last, a.assemble)
        sys.exit(0)
    # Biggest levels first so the long ones are not left for the end.
    todo = [(n, a.out) for n in sorted(range(a.first, a.last + 1), key=lambda n: -n)]
    t0 = time.time()
    done = 0
    with Pool(a.jobs) as pool:
        for n, status, dt in pool.imap_unordered(work, todo):
            done += 1
            print("L%04d %-28s %6.1fs   [%d/%d, %.0f min]" % (n, status, dt, done, len(todo), (time.time() - t0) / 60), flush=True)
