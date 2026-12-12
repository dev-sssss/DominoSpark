"""Build the three playtest levels (4 / 6+1 decoy / 8+2 decoys).

Uses the real generator for the board, then carves slots our own way:
- slots prefer real joins over plain dominoes
- adjacent slots are allowed (and required in the two bigger levels)
- decoys are look-alikes of pieces that are in the tray
- the exhaustive solver must still find exactly one answer
"""
import sys, json, time, random
sys.path.insert(0, '/home/claude/ds/Tools')
import generate_domino_levels as G
from generate_domino_levels import *  # noqa

SPECS = {
    # n: (title, w, h, slots, decoys, need_adjacent, required joins, splits, fire, gates)
    2001: ("PLAYTEST A", 7, 12, 4, 0, False,
           {"capacitor": 1, "spring": 1, "trifork": 1}, 2, 1, 0),
    2002: ("PLAYTEST B", 9, 14, 6, 1, True,
           {"capacitor": 1, "spring": 1, "trifork": 1, "overpass": 1, "pulse": 1, "overdrive": 1}, 2, 1, 1),
    2003: ("PLAYTEST C", 11, 16, 8, 2, True,
           {"capacitor": 1, "spring": 1, "trifork": 1, "overpass": 1, "pulse": 1,
            "overdrive": 1}, 3, 1, 1),
}

# Tall variants (boards about twice as tall as wide, for bigger tiles on a phone).
for _n, _w, _h in ((2001, 6, 12), (2002, 8, 13), (2003, 9, 15)):
    _s = list(SPECS[_n]); _s[0] = _s[0] + " TALL"; _s[1], _s[2] = _w, _h
    SPECS[_n + 100] = tuple(_s)

SPECIAL = (SPRING, CAPACITOR, OVERPASS, OVERDRIVE, PULSE, TURNTABLE)

# Look-alikes: a decoy that seems to fit the slot of the real piece.
def lookalikes(k, m):
    c = canonical(m) if k == DOMINO else m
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


def params(n, rng):
    title, w, h, slots, decoys, adj, req, splits, fire, gates = SPECS[n]
    p = G.level_params(81, rng)   # big-tier defaults, then override
    p.update(n=n, w=w, h=h, gaps=slots, required=dict(req), extra_mechs=0,
             title=title, decoy=False, spread_gaps=False, boosters=0, min_boosters=0,
             fire_gap=True)
    p["splits"] = max(p["splits"], splits)
    p["min_splits"] = splits
    p["fire"] = p["min_fire"] = fire
    p["gates"] = p["min_gates"] = gates
    p["race"] = False
    return p


def pick_slots(rng, lay, n):
    _, w, h, slots, decoys, adj, *_ = SPECS[n]
    cands = []
    for c in range(lay.w * lay.h):
        k, m = lay.kind[c], lay.mask[c]
        if k in SPECIAL:
            wgt = 8.0
        elif k == FIRECRACKER:
            wgt = 5.0
        elif k == DOMINO:
            pc = popcount(m)
            wgt = 6.0 if m == 0xF else 3.0 if pc == 3 else 1.2 if m not in (5, 10) else 0.4
        else:
            continue
        cands.append((c, wgt))
    W = lay.w
    chosen = []
    for _ in range(slots):
        pool = [(c, wg) for c, wg in cands if c not in chosen]
        # Encourage a neighbour of an existing slot now and then.
        if adj and chosen and rng.random() < 0.35:
            near = [(c, wg) for c, wg in pool
                    if any(abs(c % W - g % W) + abs(c // W - g // W) == 1 for g in chosen)]
            if near:
                pool = near
        if not pool:
            return None
        tot = sum(x[1] for x in pool)
        r = rng.random() * tot
        for c, wg in pool:
            r -= wg
            if r <= 0:
                break
        chosen.append(c)
    if adj and not any(abs(a % W - b % W) + abs(a // W - b // W) == 1
                       for a in chosen for b in chosen if a < b):
        return None
    # Three or more touching slots only on boss levels (C); elsewhere at most pairs.
    if n in (2101, 2102):
        def touching(c):
            return [g for g in chosen if abs(c % W - g % W) + abs(c // W - g // W) == 1]
        if any(len(touching(c)) >= 2 for c in chosen):
            return None
    joins = sum(1 for c in chosen if lay.kind[c] != DOMINO or popcount(lay.mask[c]) >= 3)
    if joins < slots - 1:
        return None
    return sorted(chosen)


def carve(rng, lay, p):
    n = p["n"]
    _, w, h, slots, ndecoy, *_ = SPECS[n]
    gaps = pick_slots(rng, lay, n)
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
    # The slots alone must already have one answer, or no decoy can fix it.
    s0 = solve(board, base, node_cap=300000)
    if s0["aborted"] or len(s0["solutions"]) != 1:
        print("   slots ambiguous: solutions=%d aborted=%s" % (len(s0["solutions"]), s0["aborted"]), flush=True)
        return None
    # A decoy is only usable if it cannot stand in for any intended piece on its own.
    ALL = [(DOMINO, 5), (DOMINO, 3), (DOMINO, 7), (DOMINO, 15), (CAPACITOR, 5), (OVERDRIVE, 5),
           (PULSE, 5), (SPRING, 1), (FIRECRACKER, 15), (OVERPASS, 15), (TURNTABLE, 5)]
    def substitutes(k, m):
        for i in range(len(gaps)):
            for mm in mask_rotations(m):
                asg = {j: intended[j] for j in range(len(gaps))}
                asg[i] = (k, mm)
                if simulate(board, asg).success:
                    return True
        return False
    usable = [x for x in ALL if not substitutes(*x)]
    look = []
    for k, m in intended:
        look += [x for x in lookalikes(k, m) if (x[0], canonical(x[1])) in [(a, canonical(b)) for a, b in usable]]
    pool = list(dict.fromkeys(look)) or usable
    if ndecoy and len(pool) < ndecoy:
        pool = list(dict.fromkeys(pool + usable))
    sol = None
    for trial in range(8 if ndecoy else 1):
        rng.shuffle(pool)
        decoys = []
        for k, m in pool:
            if len(decoys) >= ndecoy:
                break
            if (k, canonical(m)) in [(a, canonical(b)) for a, b in decoys]:
                continue
            decoys.append((k, rot_cw(m, rng.randrange(4))))
        if len(decoys) < ndecoy:
            return None
        tray = base + decoys
        rng.shuffle(tray)
        t0 = time.time()
        sol = solve(board, tray, node_cap=900000)
        dt = time.time() - t0
        if not sol["aborted"] and len(sol["solutions"]) == 1:
            break
        print("   decoy reject: solutions=%d aborted=%s nodes=%d %.1fs" %
              (len(sol["solutions"]), sol["aborted"], sol["nodes"], dt), flush=True)
        sol = None
    if sol is None:
        return None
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
    fails = sol["fails"]
    return {
        "id": n, "title": p["title"], "w": lay.w, "h": lay.h,
        "difficulty": 6 + slots // 3,
        "rows": encode_rows(board),
        "slots": [{"x": c % lay.w, "y": c // lay.w} for c in gaps],
        "tray": [{"k": KIND_TO_CHAR[k], "m": m} for k, m in tray],
        "solution": solution,
        "decoys": [ti for ti in range(len(tray)) if ti not in used],
        "branches": lay.splits + 1, "boosters": lay.boosters, "firecrackers": lay.fire,
        "gates": [], "fuseRace": False,
        "joins": join_counts(board, tray),
        "expect": {"targets": res.targets, "lastTick": res.last_tick,
                   "crownTick": res.crown_tick, "events": len(res.log), "hash": res.hash},
        "analysis": {"placements": count_placements(len(gaps), tray),
                     "nodes": sol["nodes"], "solutions": 1, "solveSeconds": round(dt, 1),
                     "traps": dict(fails)},
        "_gaps": gaps, "_gates": lay.gates,
    }


def gen(n, seed):
    rng = random.Random(seed * 7919 + n)
    for attempt in range(400):
        p = params(n, rng)
        lay = build_layout(rng, p)
        if lay is not None and n in (2003, 2103):
            from collections import Counter as _C
            lay.mechs = _C(); lay.deco_state = {"pair": 0, "prism": 0}
            lay.want = [(m, True) for m, c in p["required"].items() for _ in range(c)] + \
                       [("turntable", False), ("portal", False)]
        if lay is None or not add_firecrackers(rng, lay, p) or not add_gates(rng, lay, p):
            continue
        if not decorate(rng, lay, p, "pre") or not place_crown(lay) or not decorate(rng, lay, p, "post"):
            continue
        erode_edges(rng, lay)
        add_chasms(rng, lay)
        for _ in range(30):
            lvl = carve(rng, lay, p)
            if lvl is not None:
                # gate ticks for the level file
                res = simulate(Board(lay.w, lay.h, lay.kind[:], lay.mask[:], lay.color[:]))
                t_of = {}
                for t, c, k, d in res.log:
                    if k == EV_TOPPLE and c not in t_of:
                        t_of[c] = t
                lvl["gates"] = [{"c": col, "switchTick": t_of[x], "gateTick": t_of[y],
                                 "slack": t_of[y] - t_of[x] - SWITCH_LATENCY} for col, x, y in lay.gates]
                lvl["analysis"]["attempts"] = attempt + 1
                return lvl
    return None


if __name__ == "__main__":
    n = int(sys.argv[1]); seed = int(sys.argv[2]) if len(sys.argv) > 2 else 1
    t = time.time()
    lvl = gen(n, seed)
    if lvl is None:
        print("FAIL", n, seed); sys.exit(1)
    gaps = lvl.pop("_gaps"); lvl.pop("_gates")
    print("OK", n, seed, "%.1fs" % (time.time() - t), lvl["w"], lvl["h"], lvl["joins"],
          "tray", lvl["tray"], "decoys", lvl["decoys"], lvl["analysis"])
    print("problems:", G.verify_level(lvl))
    json.dump(lvl, open("/home/claude/ds/playtest_%d_s%d.json" % (n, seed), "w"))
