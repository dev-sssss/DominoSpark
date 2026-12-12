#!/usr/bin/env python3
"""
Domino Spark: directed causal-graph level generator, simulator and solver.

This module holds the reference implementation of "Cascade Rules v1"
(documented in DominoSpark/README.md). ChainReactionEngine.cs implements the
same rules in C#. Every generated level stores an FNV-1a hash of its solved
event log, and the C# tests replay all levels and compare hashes, so the two
implementations cannot drift apart without a test failing.

Usage (from DominoSpark/Tools):
    python3 generate_domino_levels.py                  # 1,000 levels
    python3 generate_domino_levels.py --count 40 --out /tmp/levels.json
    python3 generate_domino_levels.py --verify         # re-check an existing file

Only the Python standard library is used.
"""

import argparse
import heapq
import json
import math
import os
import random
import sys
import time
from collections import Counter
from fractions import Fraction
from multiprocessing import Pool

RULES_VERSION = 2
BASE_SEED = 53473

# --------------------------------------------------------------------------
# Grid, directions and tile kinds (numeric values are shared with BoardModel.cs)
# --------------------------------------------------------------------------
N, E, S, W = 0, 1, 2, 3
DX = (0, 1, 0, -1)
DY = (1, 0, -1, 0)
OPP = (2, 3, 0, 1)

(EMPTY, VOID, STARTER, DOMINO, BOOSTER, SWITCH, GATE,
 FIRECRACKER, STONE, CRYSTAL, CROWN, SLOT,
 # Rules v2 joins (level format version 2)
 SPRING, OVERPASS, CAPACITOR, PORTAL, PRISM, OVERDRIVE, CRACKED, PULSE,
 TURNTABLE) = range(21)
KIND_TO_CHAR = "._SDBWGFXCK?JOYPRVQUT"
CHAR_TO_KIND = {ch: i for i, ch in enumerate(KIND_TO_CHAR)}
TARGET_KINDS = frozenset({STARTER, DOMINO, BOOSTER, SWITCH, GATE,
                          FIRECRACKER, STONE, CRYSTAL, CROWN,
                          SPRING, OVERPASS, CAPACITOR, PORTAL, PRISM,
                          OVERDRIVE, CRACKED, PULSE, TURNTABLE})
BLAST_INERT = frozenset({EMPTY, VOID, STONE, CRYSTAL, CRACKED})
# Joins that pass a wave straight through the side mask (like a domino) and
# only differ in what they do to the wave.
MASK_JOINS = frozenset({CAPACITOR, PRISM, OVERDRIVE, PULSE})

# Timing, in ticks. A tick is one tile of travel for a domino wave.
DOMINO_DELAY = 1      # domino, starter, switch, gate: hit -> outputs
BOOSTER_DELAY = 2     # booster: hit -> landing strike two cells away
FUSE_DELAY = 3        # firecracker: lit -> detonation
BLAST_DELAY = 1       # detonation -> orthogonal neighbours pushed
SWITCH_LATENCY = 1    # switch toppled at t -> matching gates open at t + 1
MAX_TICK = 400        # hard safety cap (never reached by valid boards)
SPRING_DELAY = 2      # spring ramp: hit -> landing strike three cells away
SPRING_DIST = 3
CAPACITOR_DELAY = 9   # capacitor: absorbs ~1.2 s (9 ticks) then discharges
WARP_DELAY = 1        # portal: partner portal fires its exit one tick later
NEVER = 1 << 30

# Event log kinds
(EV_TOPPLE, EV_LIT, EV_DETONATE, EV_SHATTER,
 EV_BLOCKED, EV_DEADEND, EV_STONEBLOCK, EV_FIZZLE) = range(8)
CLEAR_EVENTS = (EV_TOPPLE, EV_DETONATE, EV_SHATTER)

# Failure reasons
(R_NONE, R_GATE, R_DEADEND, R_STONE, R_FIZZLE, R_UNREACHED, R_TICKLIMIT) = range(7)
REASON_NAMES = ("none", "gate_blocked", "dead_end", "stone_blocked",
                "fizzled", "unreached", "tick_limit")

# Priority-queue event codes. Key = tick * (cells * CODES) + cell * CODES + code.
# The low 4 bits are the base code; bits 4-6 carry the wave flags: polarity
# (0 neutral, 1 cyan, 2 coral, 3 magenta) and the overdrive charge (bit 6).
# With flags = 0 the ordering is identical to rules v1, so v1 hashes hold.
Q_IGNITE = 5
Q_DETONATE = 4
Q_EDGE = 8            # 8..11: the wave leaves the board from `cell` moving dir
CODES = 128
F_POLARITY = 3
F_OVERDRIVE = 4

GATE_COLORS = 4


# --------------------------------------------------------------------------
# Mask helpers
# --------------------------------------------------------------------------
def rot_cw(mask, times=1):
    for _ in range(times % 4):
        mask = ((mask << 1) | (mask >> 3)) & 0xF
    return mask


def mask_rotations(mask):
    """Distinct rotations, in clockwise order starting from `mask`."""
    out = []
    for r in range(4):
        m = rot_cw(mask, r)
        if m not in out:
            out.append(m)
    return out


def canonical(mask):
    return min(rot_cw(mask, r) for r in range(4))


def single_dir(mask):
    """Index of the lowest set bit (the direction of a one-bit mask)."""
    return (mask & -mask).bit_length() - 1


def popcount(mask):
    return bin(mask).count("1")


def piece_class(kind, mask):
    return (kind, canonical(mask))


# --------------------------------------------------------------------------
# Board
# --------------------------------------------------------------------------
class Board:
    __slots__ = ("w", "h", "kind", "mask", "color", "slots", "slot_of", "starter")

    def __init__(self, w, h, kind, mask, color):
        self.w, self.h = w, h
        self.kind, self.mask, self.color = kind, mask, color
        self.slots = [c for c in range(w * h) if kind[c] == SLOT]
        self.slot_of = {c: i for i, c in enumerate(self.slots)}
        self.starter = kind.index(STARTER)

    def copy(self):
        return Board(self.w, self.h, self.kind[:], self.mask[:], self.color[:])


def encode_rows(b):
    rows = []
    for y in range(b.h):
        cells = []
        for x in range(b.w):
            c = y * b.w + x
            cells.append("%s%X%d" % (KIND_TO_CHAR[b.kind[c]], b.mask[c], b.color[c]))
        rows.append("".join(cells))
    return rows


def decode_rows(w, h, rows):
    kind, mask, color = [], [], []
    if len(rows) != h:
        raise ValueError("expected %d rows, got %d" % (h, len(rows)))
    for row in rows:
        if len(row) != w * 3:
            raise ValueError("bad row length %d" % len(row))
        for x in range(w):
            kind.append(CHAR_TO_KIND[row[3 * x]])
            mask.append(int(row[3 * x + 1], 16))
            color.append(int(row[3 * x + 2]))
    return Board(w, h, kind, mask, color)


# --------------------------------------------------------------------------
# Simulation (Cascade Rules v1)
# --------------------------------------------------------------------------
class Result:
    __slots__ = ("success", "reason", "fail_cell", "cleared", "targets",
                 "last_tick", "crown_tick", "switch_time", "log", "hash",
                 "tick_limit", "kind")


def log_hash(log):
    """32-bit FNV-1a over (tick, cell, kind, dir + 1) integers."""
    h = 2166136261
    for t, c, k, d in log:
        for v in (t, c, k, d + 1):
            h ^= v
            h = (h * 16777619) & 0xFFFFFFFF
    return h


def simulate(b, assign=None, lazy=False):
    """Run the deterministic cascade.

    assign: {slot_index: (kind, mask)} pieces placed into slots.
    lazy:   when True, unfilled slots are kept and the first hit on one stops
            the run and returns that slot's index (an int). The solver uses
            this to branch only on slots the wave actually reaches.
    Returns a Result, or an int slot index when lazy.
    """
    w, h = b.w, b.h
    n = w * h
    kind = b.kind[:]
    mask = b.mask[:]
    if assign:
        slots = b.slots
        for si, (k, m) in assign.items():
            c = slots[si]
            kind[c] = k
            mask[c] = m
    if not lazy:
        for c in b.slots:
            if kind[c] == SLOT:
                kind[c] = EMPTY
    color = b.color
    slot_of = b.slot_of
    cleared = bytearray(n)
    lit = bytearray(n)
    passes = bytearray(n)   # overpass axis bits / turntable pass count
    switch_time = [NEVER] * GATE_COLORS
    stride = n * CODES
    first = b.starter * CODES + Q_IGNITE
    heap = [first]
    queued = {first}
    log = []
    append = log.append
    crown_tick = -1
    tick_limit = False
    push = heapq.heappush
    pop = heapq.heappop

    def emit(t, c, d, dist, f=0):
        x = c % w + DX[d] * dist
        y = c // w + DY[d] * dist
        if 0 <= x < w and 0 <= y < h:
            key = t * stride + (y * w + x) * CODES + (f << 4) + d
        else:
            key = t * stride + c * CODES + (f << 4) + Q_EDGE + d
        if key not in queued:
            queued.add(key)
            push(heap, key)

    def emit_outs(t, c, outs, f):
        for o in range(4):
            if (outs >> o) & 1:
                emit(t, c, o, 1, f)

    while heap:
        key = pop(heap)
        t, rem = divmod(key, stride)
        if t > MAX_TICK:
            tick_limit = True
            break
        c, code = divmod(rem, CODES)
        f = code >> 4
        code &= 15
        if code < 4:
            d = code
            k = kind[c]
            if k == OVERPASS or k == TURNTABLE:
                pass  # multi-pass joins track their own state
            elif cleared[c] or lit[c]:
                continue
            if k == SLOT:
                return slot_of[c]
            if k == EMPTY or k == VOID:
                append((t, c, EV_FIZZLE, d))
                continue
            entry = OPP[d]
            if k == DOMINO or k == SWITCH or k == GATE:
                m = mask[c]
                if not (m >> entry) & 1:
                    append((t, c, EV_DEADEND, d))
                    continue
                if k == GATE and switch_time[color[c]] + SWITCH_LATENCY > t:
                    append((t, c, EV_BLOCKED, d))
                    continue
                cleared[c] = 1
                append((t, c, EV_TOPPLE, d))
                if k == SWITCH and t < switch_time[color[c]]:
                    switch_time[color[c]] = t
                emit_outs(t + DOMINO_DELAY, c, m & ~(1 << entry), f)
            elif k == BOOSTER or k == SPRING:
                launch = single_dir(mask[c])
                if d != launch:
                    append((t, c, EV_DEADEND, d))
                    continue
                cleared[c] = 1
                append((t, c, EV_TOPPLE, d))
                if k == BOOSTER:
                    emit(t + BOOSTER_DELAY, c, launch, 2, f)
                else:
                    emit(t + SPRING_DELAY, c, launch, SPRING_DIST, f)
            elif k in MASK_JOINS:
                m = mask[c]
                if not (m >> entry) & 1:
                    append((t, c, EV_DEADEND, d))
                    continue
                cleared[c] = 1
                append((t, c, EV_TOPPLE, d))
                out = m & ~(1 << entry)
                if k == CAPACITOR:
                    emit_outs(t + CAPACITOR_DELAY, c, out, f)
                elif k == PRISM:
                    emit_outs(t + DOMINO_DELAY, c, out, (f & ~F_POLARITY) | color[c])
                elif k == OVERDRIVE:
                    emit_outs(t + DOMINO_DELAY, c, out, f | F_OVERDRIVE)
                else:  # PULSE: also shoves the parallel lines either side
                    emit_outs(t + DOMINO_DELAY, c, out, f)
                    for side in ((d + 3) % 4, (d + 1) % 4):
                        nb = _neighbor(w, h, c, side)
                        if nb >= 0:
                            key2 = (t + DOMINO_DELAY) * stride + nb * CODES + (f << 4) + d
                            if key2 not in queued:
                                queued.add(key2)
                                push(heap, key2)
            elif k == OVERPASS:
                bit = 1 << (d & 1)
                if passes[c] & bit:
                    continue
                passes[c] |= bit
                cleared[c] = 1
                append((t, c, EV_TOPPLE, d))
                emit(t + DOMINO_DELAY, c, d, 1, f)
            elif k == TURNTABLE:
                if passes[c] >= 2:
                    continue
                m = mask[c]
                if not (m >> entry) & 1:
                    append((t, c, EV_DEADEND, d))
                    continue
                passes[c] += 1
                cleared[c] = 1
                append((t, c, EV_TOPPLE, d))
                emit(t + DOMINO_DELAY, c, d, 1, f)
                mask[c] = rot_cw(m)
            elif k == PORTAL:
                cleared[c] = 1
                append((t, c, EV_TOPPLE, d))
                p = -1
                for q in range(n):
                    if q != c and kind[q] == PORTAL and color[q] == color[c]:
                        p = q
                        break
                if p >= 0 and not cleared[p]:
                    cleared[p] = 1
                    out_dir = single_dir(mask[p])
                    append((t, p, EV_TOPPLE, out_dir))
                    emit(t + WARP_DELAY, p, out_dir, 1, f)
            elif k == CRACKED:
                if f & F_OVERDRIVE:
                    cleared[c] = 1
                    append((t, c, EV_SHATTER, d))
                    emit(t + DOMINO_DELAY, c, d, 1, f & ~F_OVERDRIVE)
                else:
                    append((t, c, EV_STONEBLOCK, d))
            elif k == FIRECRACKER:
                lit[c] = 1
                append((t, c, EV_LIT, d))
                key2 = (t + FUSE_DELAY) * stride + c * CODES + Q_DETONATE
                if key2 not in queued:
                    queued.add(key2)
                    push(heap, key2)
            elif k == STONE:
                append((t, c, EV_STONEBLOCK, d))
            elif k == CRYSTAL:
                if color[c] and color[c] != (f & F_POLARITY):
                    append((t, c, EV_BLOCKED, d))
                    continue
                cleared[c] = 1
                append((t, c, EV_SHATTER, d))
            elif k == CROWN:
                cleared[c] = 1
                append((t, c, EV_TOPPLE, d))
                crown_tick = t
            elif k == STARTER:
                cleared[c] = 1
                append((t, c, EV_TOPPLE, d))
        elif code == Q_DETONATE:
            cleared[c] = 1
            append((t, c, EV_DETONATE, -1))
            x0, y0 = c % w, c // w
            for dy in (-1, 0, 1):
                yy = y0 + dy
                if yy < 0 or yy >= h:
                    continue
                for dx in (-1, 0, 1):
                    if dx == 0 and dy == 0:
                        continue
                    xx = x0 + dx
                    if xx < 0 or xx >= w:
                        continue
                    nb = yy * w + xx
                    if kind[nb] in (STONE, CRYSTAL, CRACKED) and not cleared[nb]:
                        cleared[nb] = 1
                        append((t, nb, EV_SHATTER, -1))
            for o in range(4):
                xx, yy = x0 + DX[o], y0 + DY[o]
                if 0 <= xx < w and 0 <= yy < h:
                    nb = yy * w + xx
                    if kind[nb] not in BLAST_INERT:
                        key2 = (t + BLAST_DELAY) * stride + nb * CODES + o
                        if key2 not in queued:
                            queued.add(key2)
                            push(heap, key2)
        elif code == Q_IGNITE:
            cleared[c] = 1
            m = mask[c]
            append((t, c, EV_TOPPLE, single_dir(m)))
            for o in range(4):
                if (m >> o) & 1:
                    emit(t + DOMINO_DELAY, c, o, 1)
        else:
            append((t, c, EV_FIZZLE, code - Q_EDGE))

    res = Result()
    targets = cleared_count = 0
    first_uncleared = -1
    for c in range(n):
        if kind[c] in TARGET_KINDS:
            targets += 1
            if cleared[c]:
                cleared_count += 1
            elif first_uncleared < 0:
                first_uncleared = c
    res.targets = targets
    res.cleared = cleared_count
    res.tick_limit = tick_limit
    res.success = cleared_count == targets and not tick_limit
    res.last_tick = max((e[0] for e in log if e[2] in CLEAR_EVENTS), default=0)
    res.crown_tick = crown_tick
    res.switch_time = switch_time
    res.log = log
    res.hash = log_hash(log)
    res.kind = kind
    res.reason, res.fail_cell = R_NONE, -1
    if not res.success:
        if tick_limit:
            res.reason, res.fail_cell = R_TICKLIMIT, first_uncleared
        else:
            res.reason, res.fail_cell = R_UNREACHED, first_uncleared
            for (t, c, k, d) in log:
                if k == EV_FIZZLE:
                    res.reason, res.fail_cell = R_FIZZLE, c
                    break
                if k in (EV_BLOCKED, EV_DEADEND, EV_STONEBLOCK) and not cleared[c]:
                    res.reason = {EV_BLOCKED: R_GATE, EV_DEADEND: R_DEADEND,
                                  EV_STONEBLOCK: R_STONE}[k]
                    res.fail_cell = c
                    break
    return res


# --------------------------------------------------------------------------
# Solver: exhaustive, branching lazily on the slot the wave reaches next
# --------------------------------------------------------------------------
def tray_classes(tray):
    counts = {}
    for k, m in tray:
        key = piece_class(k, m)
        counts[key] = counts.get(key, 0) + 1
    return counts


def solve(b, tray, max_solutions=2, node_cap=60000):
    """Find every distinct board (slot -> (kind, mask)) that clears 100%.

    A placed piece that the wave never reaches cannot topple, so it fails
    the clear. That means the contents of a slot only matter from the first
    moment the wave reaches it. The solver therefore simulates, stops at the
    first unfilled slot hit, and branches over the distinct pieces and
    rotations left in the tray. This is exact (identical to enumerating every
    placement) but explores only reachable prefixes.
    """
    counts = tray_classes(tray)
    keys = sorted(counts)
    options = {key: [(key[0], m) for m in mask_rotations(key[1])] for key in keys}
    nslots = len(b.slots)
    st = {"nodes": 0, "aborted": False}
    solutions = []
    fails = Counter()

    def dfs(assign):
        if st["aborted"] or len(solutions) >= max_solutions:
            return
        st["nodes"] += 1
        if st["nodes"] > node_cap:
            st["aborted"] = True
            return
        res = simulate(b, assign, lazy=True)
        if isinstance(res, int):
            si = res
            for key in keys:
                if counts[key] == 0:
                    continue
                counts[key] -= 1
                for opt in options[key]:
                    assign[si] = opt
                    dfs(assign)
                    del assign[si]
                counts[key] += 1
            return
        if len(assign) < nslots:
            fails["slot_unreached"] += 1
        elif res.tick_limit:
            fails["tick_limit"] += 1
        elif res.success:
            solutions.append(dict(assign))
        else:
            fails[REASON_NAMES[res.reason]] += 1

    dfs({})
    return {"solutions": solutions, "nodes": st["nodes"], "fails": fails,
            "aborted": st["aborted"]}


def count_placements(nslots, tray):
    """Number of distinct full boards: every slot filled, pieces used at most
    as often as they appear in the tray, rotations deduplicated by symmetry."""
    counts = tray_classes(tray)
    poly = [Fraction(1)]
    for key, cnt in counts.items():
        r = len(mask_rotations(key[1]))
        term = [Fraction(r ** u, math.factorial(u)) for u in range(cnt + 1)]
        out = [Fraction(0)] * (len(poly) + len(term) - 1)
        for i, a in enumerate(poly):
            for j, bb in enumerate(term):
                out[i + j] += a * bb
        poly = out
    if nslots >= len(poly):
        return 0
    return int(poly[nslots] * math.factorial(nslots))


def brute_force(b, tray):
    """Reference enumeration of every distinct full placement (tests only)."""
    results = []
    counts = tray_classes(tray)
    keys = sorted(counts)
    nslots = len(b.slots)
    assign = {}

    def rec(i):
        if i == nslots:
            results.append((dict(assign), simulate(b, assign)))
            return
        for key in keys:
            if counts[key] == 0:
                continue
            counts[key] -= 1
            for m in mask_rotations(key[1]):
                assign[i] = (key[0], m)
                rec(i + 1)
            del assign[i]
            counts[key] += 1

    rec(0)
    return results


# --------------------------------------------------------------------------
# Level generation
# --------------------------------------------------------------------------
# Grid tiers (owner decision): 1-30 onboarding, then fixed 7x12 / 9x14 / 11x16
# boards with a 3 / 4 / 5 piece dock and a growing number of v2 joins.
TIERS = (
    # first level, w, h, dock size, (min, max) v2 joins
    (31, 7, 12, 3, (2, 3)),
    (56, 9, 14, 4, (3, 4)),
    (81, 11, 16, 5, (4, 5)),
)

# Level from which each v2 mechanic may appear in procedural levels.
MECH_INTRO = {"capacitor": 31, "spring": 35, "trifork": 40, "overpass": 48,
              "pulse": 58, "portal": 64, "prism": 72, "overdrive": 81,
              "turntable": 90}

# The 10 showcase milestones (LEVEL_BLUEPRINTS_31_TO_102.json). Corner,
# splitter and bomb counts map onto corner/T-split dominoes and firecrackers.
SHOWCASE = {
    31: ("THE ELBOW TURN", {"capacitor": 1}, 1, 1),
    35: ("TRIPLE BRANCH SPLIT", {"spring": 1}, 2, 1),
    42: ("CATAPULT CHASM", {"spring": 2, "capacitor": 1}, 1, 0),
    48: ("OVERPASS CROSSROADS", {"overpass": 1, "spring": 1}, 2, 1),
    55: ("SYNCHRONIZED FUSE", {"capacitor": 2}, 2, 1),
    64: ("WARP PORTAL LEAP", {"portal": 2}, 1, 1),
    72: ("COLOR SPECTRUM GATE", {"prism": 2, "overpass": 1}, 2, 1),
    81: ("OVERDRIVE BARRIER", {"overdrive": 2, "spring": 1, "overpass": 1}, 2, 1),
    90: ("TURNTABLE LOOP-BACK", {"turntable": 2, "capacitor": 1, "overpass": 1}, 2, 1),
    102: ("GRAND CASCADE MATRIX", {"trifork": 1, "portal": 1, "overpass": 1,
                                   "overdrive": 1, "prism": 1, "capacitor": 1}, 1, 1),
}


def tier_of(n):
    t = None
    for row in TIERS:
        if n >= row[0]:
            t = row
    return t


def level_params(n, rng):
    p = {"n": n}
    p["w"] = min(9, 6 + (n > 30) + (n > 150) + (n > 450))
    p["h"] = min(12, 8 + (n > 30) + (n > 100) + (n > 250) + (n > 600))
    p["frac"] = 0.34 + min(0.10, n / 6000.0) + rng.uniform(-0.03, 0.03)
    tier = tier_of(n)
    p["tier"] = tier
    p["required"] = {}
    p["title"] = None
    p["extra_mechs"] = 0

    if n <= 30:
        gaps = 2
    elif n <= 150:
        gaps = 3 if (n > 45 or rng.random() < 0.5) else 2
    elif n <= 450:
        gaps = rng.choice((3, 4, 4))
    else:
        gaps = rng.choice((4, 5, 5))
    p["gaps"] = gaps

    if n < 6:
        splits = 0
    elif n <= 10:
        splits = 1
    elif n <= 60:
        splits = rng.randint(0, 1)
    elif n <= 300:
        splits = rng.randint(1, 2)
    elif n <= 700:
        splits = rng.randint(1, 3)
    else:
        splits = rng.randint(2, 4)
    p["splits"] = splits

    if n < 11:
        boosters = 0
    elif n <= 20:
        boosters = 1
    elif n <= 60:
        boosters = rng.randint(0, 1)
    else:
        boosters = rng.randint(0, min(3, 1 + n // 350))
    p["boosters"] = boosters
    p["min_boosters"] = 1 if 11 <= n <= 20 else 0

    if n < 21:
        gates = 0
    elif n <= 40:
        gates = 1
    elif n <= 100:
        gates = 1 if (61 <= n <= 70 or rng.random() < 0.6) else 0
    elif n <= 300:
        gates = 1
    elif n <= 700:
        gates = rng.randint(1, 2)
    else:
        gates = rng.randint(1, 3)
    if gates and p["splits"] < 1:
        p["splits"] = 1
    p["gates"] = gates
    p["min_gates"] = 1 if (21 <= n <= 40 or 61 <= n <= 70) else 0

    if n < 41:
        fire = 0
    elif n <= 60:
        fire = 1
    elif n <= 500:
        fire = 1 if rng.random() < 0.45 else 0
    else:
        fire = rng.randint(0, 2)
    p["fire"] = fire
    p["min_fire"] = 1 if 41 <= n <= 60 else 0
    p["fire_gap"] = n >= 120
    # Fuse race: a stone-free firecracker is the only 3-tick delay piece. The
    # gate is placed 1-3 ticks too early to be reached in time, so the race
    # is won only if the fuse sits on the gate branch.
    p["race"] = bool(gates) and n >= 61 and (n <= 70 or rng.random() < 0.6)
    p["min_splits"] = 1 if (6 <= n <= 10 or gates) else 0
    p["decoy"] = n >= 90 and rng.random() < min(0.65, 0.15 + (n - 90) / 700.0)
    p["spread_gaps"] = n < 400
    if tier is not None:
        _, tw, th, dock, (lo, hi) = tier
        p["w"], p["h"] = tw, th
        p["frac"] = 0.36 + rng.uniform(-0.03, 0.03)
        p["gaps"] = dock
        p["splits"] = max(p["splits"], rng.randint(1, 2 + (tw >= 9)))
        p["spread_gaps"] = True
        p["decoy"] = p["decoy"] and dock < 5
        p["extra_mechs"] = rng.randint(lo, hi)
        if n in SHOWCASE:
            title, req, splits, fire = SHOWCASE[n]
            p["title"] = title
            p["required"] = dict(req)
            p["splits"] = max(p["splits"], splits)
            p["min_splits"] = max(p["min_splits"], splits)
            p["fire"] = max(p["fire"], fire)
            p["min_fire"] = max(p["min_fire"], fire)
            p["extra_mechs"] = 0
            p["decoy"] = False
    return p


class Layout:
    pass


def _neighbor(w, h, c, d, dist=1):
    x = c % w + DX[d] * dist
    y = c // w + DY[d] * dist
    if 0 <= x < w and 0 <= y < h:
        return y * w + x
    return -1


def build_layout(rng, p):
    """Grow a branching tree of domino paths from the starter."""
    w, h = p["w"], p["h"]
    n = w * h
    kind = [EMPTY] * n
    mask = [0] * n
    color = [0] * n
    occ = bytearray(n)
    parent = [-1] * n

    def free(cell, allow):
        if cell < 0 or occ[cell]:
            return False
        for d in range(4):
            nb = _neighbor(w, h, cell, d)
            if nb >= 0 and occ[nb] and nb != allow:
                return False
        return True

    s = rng.randrange(1, w - 1)
    kind[s], mask[s], occ[s] = STARTER, 1 << N, 1
    first = s + w
    occ[first] = 1
    parent[first] = s
    ends = [(first, N, 0)]
    target = int(n * p["frac"])
    tiles = 2
    splits_left, boosters_left = p["splits"], p["boosters"]
    splits_done = boosters_done = 0
    terminals = []

    def openness(cell):
        """0..1 share of free cells in the 5x5 window around `cell`."""
        x0, y0 = cell % w, cell // w
        free_n = total = 0
        for yy in range(y0 - 2, y0 + 3):
            for xx in range(x0 - 2, x0 + 3):
                if 0 <= xx < w and 0 <= yy < h:
                    total += 1
                    free_n += not occ[yy * w + xx]
        return free_n / 25.0 if total else 0.0

    while ends:
        c, d, arm = ends.pop(rng.randrange(len(ends)))
        entry = OPP[d]
        left, right = (d + 3) % 4, (d + 1) % 4
        budget = target - tiles
        opts = []
        nx = _neighbor(w, h, c, d)
        if free(nx, c):
            opts.append((3.0 * (0.25 + 1.5 * openness(nx)), "go", (d,)))
        for dd in (left, right):
            nx = _neighbor(w, h, c, dd)
            if free(nx, c):
                opts.append((1.7 * (0.25 + 1.5 * openness(nx)), "go", (dd,)))
        if splits_left > 0 and arm >= 2 and budget > 5:
            for a, bdir in ((left, right), (d, left), (d, right)):
                na, nb = _neighbor(w, h, c, a), _neighbor(w, h, c, bdir)
                if free(na, c) and free(nb, c):
                    room = 0.25 + 0.75 * (openness(na) + openness(nb))
                    opts.append((4.5 * room, "split", (a, bdir)))
        if boosters_left > 0 and arm >= 1 and budget > 3:
            ch, ld = _neighbor(w, h, c, d), _neighbor(w, h, c, d, 2)
            if free(ch, c) and ld >= 0 and not occ[ld]:
                ok = True
                for dd in range(4):
                    nb = _neighbor(w, h, ld, dd)
                    if nb >= 0 and nb != ch and occ[nb]:
                        ok = False
                if ok:
                    opts.append((4.0, "boost", (d,)))
        end_w = 0.0 if arm < 2 else (0.12 if budget > 0 else 6.0)
        if not opts:
            opts.append((1.0, "end", ()))
        elif end_w > 0:
            opts.append((end_w, "end", ()))

        total = sum(o[0] for o in opts)
        r = rng.random() * total
        for wgt, act, arg in opts:
            r -= wgt
            if r <= 0:
                break

        if act == "go":
            dd = arg[0]
            nx = _neighbor(w, h, c, dd)
            kind[c], mask[c] = DOMINO, (1 << entry) | (1 << dd)
            occ[nx], parent[nx] = 1, c
            ends.append((nx, dd, arm + 1))
            tiles += 1
        elif act == "split":
            a, bdir = arg
            kind[c], mask[c] = DOMINO, (1 << entry) | (1 << a) | (1 << bdir)
            for dd in (a, bdir):
                nx = _neighbor(w, h, c, dd)
                occ[nx], parent[nx] = 1, c
                ends.append((nx, dd, 0))
            tiles += 2
            splits_left -= 1
            splits_done += 1
        elif act == "boost":
            dd = arg[0]
            ch, ld = _neighbor(w, h, c, dd), _neighbor(w, h, c, dd, 2)
            kind[c], mask[c] = BOOSTER, 1 << dd
            kind[ch], occ[ch] = VOID, 1
            occ[ld], parent[ld] = 1, c
            ends.append((ld, dd, arm + 1))
            tiles += 1
            boosters_left -= 1
            boosters_done += 1
        else:
            kind[c], mask[c] = CRYSTAL, 0
            terminals.append(c)

    if tiles < max(8, int(target * 0.6)):
        return None
    if splits_done < p["min_splits"] or boosters_done < p["min_boosters"]:
        return None

    lay = Layout()
    lay.w, lay.h = w, h
    lay.kind, lay.mask, lay.color = kind, mask, color
    lay.occ, lay.parent = occ, parent
    lay.terminals = terminals
    lay.splits = splits_done
    lay.boosters = boosters_done
    lay.fire = 0
    lay.gates = []
    lay.race = []
    return lay


def _times(lay):
    b = Board(lay.w, lay.h, lay.kind, lay.mask, lay.color)
    res = simulate(b)
    t_of = {}
    d_of = {}
    for t, c, k, d in res.log:
        if k in (EV_TOPPLE, EV_SHATTER, EV_LIT) and c not in t_of:
            t_of[c] = t
            d_of[c] = d
    return res, t_of, d_of


def _subtree(lay, root):
    children = {}
    for c, p in enumerate(lay.parent):
        if p >= 0:
            children.setdefault(p, []).append(c)
    out, stack = [], [root]
    while stack:
        c = stack.pop()
        out.append(c)
        stack.extend(children.get(c, ()))
    return out


def add_firecrackers(rng, lay, p):
    w, h = lay.w, lay.h
    want = p["fire"]
    if want == 0:
        return True
    cands = []
    for c in range(w * h):
        if lay.kind[c] == DOMINO and lay.mask[c] in (5, 10) and lay.parent[c] >= 0:
            if lay.kind[lay.parent[c]] == STARTER:
                continue
            empties = []
            x0, y0 = c % w, c // w
            for dy in (-1, 0, 1):
                for dx in (-1, 0, 1):
                    xx, yy = x0 + dx, y0 + dy
                    if 0 <= xx < w and 0 <= yy < h:
                        nb = yy * w + xx
                        if not lay.occ[nb] and lay.kind[nb] == EMPTY:
                            empties.append(nb)
            if len(empties) >= 3:
                cands.append((c, empties))
    rng.shuffle(cands)
    used = set()
    for c, empties in cands:
        if lay.fire >= want:
            break
        if any(abs(c % w - u % w) <= 2 and abs(c // w - u // w) <= 2 for u in used):
            continue
        empties = [e for e in empties if not lay.occ[e]]
        if len(empties) < 3:
            continue
        lay.kind[c], lay.mask[c] = FIRECRACKER, 0xF
        rng.shuffle(empties)
        k = min(len(empties), rng.randint(3, 5))
        for i, e in enumerate(empties[:k]):
            encased = i == 0 and p["n"] >= 150 and rng.random() < 0.5
            lay.kind[e] = CRYSTAL if encased else STONE
            lay.occ[e] = 1
        used.add(c)
        lay.fire += 1
    return lay.fire >= p["min_fire"]


def _path_between(lay, top, cell):
    """Cells strictly between ancestor `top` and `cell` on the tree."""
    out = []
    cur = lay.parent[cell]
    while cur >= 0 and cur != top:
        out.append(cur)
        cur = lay.parent[cur]
    return out if cur == top else None


def _race_pairs(lay, used):
    """(slack, T, switch cell, gate cell) candidates across the two subtrees of
    every T-split, with the switch in one subtree and the gate in the other."""
    res, t_of, d_of = _times(lay)
    w, h = lay.w, lay.h
    out = []
    for c in range(w * h):
        if lay.kind[c] != DOMINO or popcount(lay.mask[c]) != 3:
            continue
        kids = [k for k in range(w * h) if lay.parent[k] == c]
        if len(kids) != 2:
            continue
        subs = [_subtree(lay, kids[0]), _subtree(lay, kids[1])]
        for A, B in ((subs[0], subs[1]), (subs[1], subs[0])):
            sw = [x for x in A if x not in used and x in t_of and
                  ((lay.kind[x] == DOMINO and lay.mask[x] in (5, 10)) or
                   (lay.kind[x] == CRYSTAL and x in lay.terminals))]
            gt = [y for y in B if y not in used and y in t_of and
                  lay.kind[y] == DOMINO and lay.mask[y] in (5, 10)]
            for x in sw:
                for y in gt:
                    out.append((t_of[y] - (t_of[x] + SWITCH_LATENCY), c, x, y))
    return out, d_of


def add_gates(rng, lay, p):
    want = p["gates"]
    if want == 0:
        return True
    res, _, _ = _times(lay)
    if not res.success:
        return False
    used = set()
    lay.race = []
    for col in range(want):
        pairs, d_of = _race_pairs(lay, used)
        choice = None
        fuse = -1
        if p["race"] and col == 0:
            race = []
            for slack, t, x, y in pairs:
                if -FUSE_DELAY <= slack <= -1:
                    path = _path_between(lay, t, y)
                    if not path:
                        continue
                    fuses = [f for f in path if f not in used and
                             lay.kind[f] == DOMINO and lay.mask[f] in (5, 10)]
                    if fuses:
                        race.append((slack, x, y, fuses))
            if race:
                slack, x, y, fuses = race[rng.randrange(len(race))]
                choice = (x, y)
                fuse = fuses[rng.randrange(len(fuses))]
        if choice is None:
            ok = [pr for pr in pairs if pr[0] >= 0]
            if not ok:
                break
            ok.sort()
            best = ok[0][0]
            pool = [pr for pr in ok if pr[0] <= best + 2]
            _, _, x, y = pool[rng.randrange(len(pool))]
            choice = (x, y)
        x, y = choice
        saved = (lay.kind[:], lay.mask[:], lay.color[:], list(lay.terminals))
        if lay.kind[x] == CRYSTAL:
            lay.mask[x] = 1 << OPP[d_of[x]]
            lay.terminals.remove(x)
        lay.kind[x], lay.color[x] = SWITCH, col
        lay.kind[y], lay.color[y] = GATE, col
        if fuse >= 0:
            lay.kind[fuse], lay.mask[fuse] = FIRECRACKER, 0xF
        res2, _, _ = _times(lay)
        if not res2.success:
            lay.kind, lay.mask, lay.color, lay.terminals = saved
            break
        used.update((x, y))
        if fuse >= 0:
            used.add(fuse)
            lay.race.append(fuse)
            lay.fire += 1
        lay.gates.append((col, x, y))
    if p["race"] and not lay.race and p["n"] <= 70:
        return False
    return len(lay.gates) >= max(1, p["min_gates"])


def place_crown(lay):
    res, t_of, _ = _times(lay)
    if not res.success:
        return False
    terms = [c for c in lay.terminals if lay.kind[c] == CRYSTAL]
    if not terms:
        return False
    terms.sort(key=lambda c: (-t_of[c], c))
    crown = terms[0]
    tc = t_of[crown]
    for t, c, k, d in res.log:
        if k in CLEAR_EVENTS and c != crown and t >= tc:
            return False
    lay.kind[crown] = CROWN
    lay.mask[crown] = 0
    return True


# --------------------------------------------------------------------------
# Rules-v2 decorations: rewrite parts of a solved tree into the new joins.
# Every rewrite is kept only if the full board still clears 100%.
# --------------------------------------------------------------------------
STRAIGHT = (5, 10)


def _dir_to(w, a, b):
    for d in range(4):
        if _neighbor(w, 10 ** 6, a, d) == b:
            return d
    return -1


def _child(lay, c):
    """The single child of a straight cell (the side that is not its parent)."""
    w, h = lay.w, lay.h
    for d in range(4):
        if (lay.mask[c] >> d) & 1:
            nb = _neighbor(w, h, c, d)
            if nb >= 0 and lay.parent[nb] == c:
                return nb, d
    return -1, -1


def _is_straight(lay, c):
    return c >= 0 and lay.kind[c] == DOMINO and lay.mask[c] in STRAIGHT


def _straight_run(lay, a, length):
    """[a, c1 .. c_length] where each step is the straight child; or None."""
    run = [a]
    cur = a
    for _ in range(length):
        nxt, _d = _child(lay, cur)
        if nxt < 0 or not _is_straight(lay, nxt):
            return None
        run.append(nxt)
        cur = nxt
    return run


def _snapshot(lay):
    return (lay.kind[:], lay.mask[:], lay.color[:], bytearray(lay.occ),
            lay.parent[:], lay.terminals[:])


def _restore(lay, snap):
    (lay.kind, lay.mask, lay.color, lay.occ, lay.parent, lay.terminals) = (
        snap[0], snap[1], snap[2], snap[3], snap[4], snap[5])


def _still_solves(lay):
    return simulate(Board(lay.w, lay.h, lay.kind, lay.mask, lay.color)).success


def _cands(lay, rng, pred):
    cells = [c for c in range(lay.w * lay.h) if pred(c)]
    rng.shuffle(cells)
    return cells


def deco_capacitor(rng, lay, a):
    if not _is_straight(lay, a):
        return False
    lay.kind[a] = CAPACITOR
    return True


def deco_spring(rng, lay, a):
    run = _straight_run(lay, a, 2)
    if run is None:
        return False
    b, d = _child(lay, run[2])
    if b < 0 or lay.kind[b] in (VOID, EMPTY):
        return False
    _, d = _child(lay, a)
    lay.kind[a], lay.mask[a] = SPRING, 1 << d
    for c in run[1:]:
        lay.kind[c], lay.mask[c] = VOID, 0
    return True


def deco_overdrive(rng, lay, a):
    run = _straight_run(lay, a, rng.randint(2, 4))
    if run is None:
        return False
    b = run[-1]
    lay.kind[a] = OVERDRIVE
    lay.kind[b], lay.mask[b] = CRACKED, 0
    return True


def deco_pulse(rng, lay, a):
    if not _is_straight(lay, a):
        return False
    _, d = _child(lay, a)
    if d < 0:
        return False
    w, h = lay.w, lay.h
    added = 0
    for side in ((d + 3) % 4, (d + 1) % 4):
        nb = _neighbor(w, h, a, side)
        if nb >= 0 and lay.kind[nb] == EMPTY and not lay.occ[nb]:
            lay.kind[nb], lay.mask[nb], lay.occ[nb] = DOMINO, 1 << OPP[d], 1
            added += 1
    if added:
        lay.kind[a] = PULSE
    return added > 0


def deco_portal(rng, lay, a, pair):
    run = _straight_run(lay, a, rng.randint(2, 4))
    if run is None:
        return False
    _, d = _child(lay, a)
    b = run[-1]
    nxt, _ = _child(lay, b)
    if nxt < 0:
        return False
    lay.kind[a], lay.mask[a], lay.color[a] = PORTAL, 1 << d, pair
    for c in run[1:-1]:
        lay.kind[c], lay.mask[c] = VOID, 0
    lay.kind[b], lay.mask[b], lay.color[b] = PORTAL, 1 << d, pair
    return True


def deco_trifork(rng, lay, a):
    if lay.kind[a] != DOMINO or popcount(lay.mask[a]) != 3:
        return False
    w, h = lay.w, lay.h
    side = [d for d in range(4) if not (lay.mask[a] >> d) & 1][0]
    nb = _neighbor(w, h, a, side)
    if nb < 0 or lay.kind[nb] != EMPTY or lay.occ[nb]:
        return False
    for d in range(4):
        x = _neighbor(w, h, nb, d)
        if x >= 0 and x != a and lay.occ[x]:
            return False
    lay.mask[a] = 0xF
    lay.kind[nb], lay.occ[nb], lay.parent[nb] = CRYSTAL, 1, a
    lay.terminals.append(nb)
    return True


def deco_crossing(rng, lay, t, join):
    """Extend the branch ending at crystal `t` through free floor until it can
    cross a straight domino at right angles; that domino becomes an overpass
    or a turntable and a new crystal waits on the far side."""
    w, h = lay.w, lay.h
    if lay.kind[t] != CRYSTAL:
        return False
    par = lay.parent[t]
    if par < 0:
        return False
    d_in = _dir_to(w, par, t)
    if d_in < 0 or _neighbor(w, h, par, d_in) != t:
        return False
    prev = {t: -1}
    queue = [t]
    goal = None
    while queue and goal is None:
        cur = queue.pop(0)
        depth = 0
        x = cur
        while prev[x] >= 0:
            depth += 1
            x = prev[x]
        dirs = list(range(4))
        rng.shuffle(dirs)
        for s in dirs:
            c = _neighbor(w, h, cur, s)
            if c < 0:
                continue
            if cur != t and _is_straight(lay, c) and not (lay.mask[c] >> s) & 1 \
                    and not (lay.mask[c] >> OPP[s]) & 1:
                r = _neighbor(w, h, c, s)
                if r >= 0 and lay.kind[r] == EMPTY and not lay.occ[r] and r not in prev:
                    goal = (cur, s, c, r)
                    break
            if depth < 7 and c not in prev and lay.kind[c] == EMPTY and not lay.occ[c]:
                prev[c] = cur
                queue.append(c)
    if goal is None:
        return False
    last, s, c, r = goal
    path = []
    x = last
    while x >= 0:
        path.append(x)
        x = prev[x]
    path.reverse()  # t .. last
    for i, cell in enumerate(path):
        back = par if i == 0 else path[i - 1]
        fwd = c if i == len(path) - 1 else path[i + 1]
        m = (1 << _dir_to(w, cell, back)) | (1 << _dir_to(w, cell, fwd))
        lay.kind[cell], lay.mask[cell], lay.occ[cell] = DOMINO, m, 1
        if i > 0:
            lay.parent[cell] = path[i - 1]
    if join == OVERPASS:
        lay.kind[c], lay.mask[c] = OVERPASS, 0xF
    else:
        lay.kind[c] = TURNTABLE
    lay.kind[r], lay.mask[r], lay.occ[r], lay.parent[r] = CRYSTAL, 0, 1, c
    lay.terminals = [x for x in lay.terminals if x != t] + [r]
    return True


def deco_prism(rng, lay, t, color):
    """Colour-lock a (non-crown) crystal and put a matching prism upstream."""
    if lay.kind[t] != CRYSTAL or lay.color[t]:
        return False
    cur = lay.parent[t]
    while cur >= 0 and lay.kind[cur] == DOMINO and popcount(lay.mask[cur]) <= 2:
        if lay.mask[cur] in STRAIGHT:
            lay.kind[cur], lay.color[cur] = PRISM, color
            lay.color[t] = color
            return True
        cur = lay.parent[cur]
    return False


PRE_CROWN = ("capacitor", "spring", "overdrive", "pulse", "portal", "trifork",
             "overpass", "turntable")


def _apply_mech(rng, lay, mech, state):
    """Try one decoration somewhere on the board; True when kept."""
    w, h = lay.w, lay.h
    if mech in ("overpass", "turntable"):
        cells = _cands(lay, rng, lambda c: lay.kind[c] == CRYSTAL)
    elif mech == "prism":
        crowns = [c for c in range(w * h) if lay.kind[c] == CROWN]
        cells = _cands(lay, rng, lambda c: lay.kind[c] == CRYSTAL and c not in crowns)
    elif mech == "trifork":
        cells = _cands(lay, rng, lambda c: lay.kind[c] == DOMINO and popcount(lay.mask[c]) == 3)
    else:
        cells = _cands(lay, rng, lambda c: _is_straight(lay, c))
    for a in cells[:24]:
        snap = _snapshot(lay)
        if mech == "capacitor":
            ok = deco_capacitor(rng, lay, a)
        elif mech == "spring":
            ok = deco_spring(rng, lay, a)
        elif mech == "overdrive":
            ok = deco_overdrive(rng, lay, a)
        elif mech == "pulse":
            ok = deco_pulse(rng, lay, a)
        elif mech == "portal":
            pair = 1 + sum(1 for c in range(w * h) if lay.kind[c] == PORTAL) // 2
            ok = pair <= 9 and deco_portal(rng, lay, a, pair)
        elif mech == "trifork":
            ok = deco_trifork(rng, lay, a)
        elif mech == "overpass":
            ok = deco_crossing(rng, lay, a, OVERPASS)
        elif mech == "turntable":
            ok = deco_crossing(rng, lay, a, TURNTABLE)
        else:
            state["prism"] = state["prism"] % 3 + 1
            ok = deco_prism(rng, lay, a, state["prism"])
        if ok and _still_solves(lay):
            return True
        _restore(lay, snap)
    return False


def decorate(rng, lay, p, phase):
    """phase 'pre' runs before the crown is chosen (timing-changing joins),
    phase 'post' after it (prisms). Returns False if a required mechanic
    could not be placed."""
    n = p["n"]
    if p["tier"] is None:
        return True
    if not hasattr(lay, "mechs"):
        lay.mechs = Counter()
        lay.deco_state = {"pair": 0, "prism": 0}
        want = []
        for mech, cnt in p["required"].items():
            want += [(mech, True)] * cnt
        if p["extra_mechs"]:
            pool = [m for m, lv in MECH_INTRO.items() if n >= lv]
            for i in range(p["extra_mechs"]):
                # The first extra join is mandatory so every tier level has at least one.
                want.append((rng.choice(pool), i < 2))
        lay.want = want
    for mech, required in lay.want:
        if (mech in PRE_CROWN) != (phase == "pre"):
            continue
        if _apply_mech(rng, lay, mech, lay.deco_state):
            lay.mechs[mech] += 1
        elif required:
            return False
    return True


def trim_layout(lay, min_w=5, min_h=6):
    """Crop the board to the bounding box of its contents (keeps a minimum
    size), remapping every stored cell index."""
    w, h = lay.w, lay.h
    xs = [c % w for c in range(w * h) if lay.kind[c] != EMPTY]
    ys = [c // w for c in range(w * h) if lay.kind[c] != EMPTY]
    x0, x1, y0, y1 = min(xs), max(xs), min(ys), max(ys)
    while x1 - x0 + 1 < min_w:
        if x1 < w - 1:
            x1 += 1
        if x1 - x0 + 1 < min_w and x0 > 0:
            x0 -= 1
    while y1 - y0 + 1 < min_h:
        if y1 < h - 1:
            y1 += 1
        if y1 - y0 + 1 < min_h and y0 > 0:
            y0 -= 1
    nw, nh = x1 - x0 + 1, y1 - y0 + 1
    if (nw, nh) == (w, h):
        return

    def remap(c):
        if c < 0:
            return c
        return (c // w - y0) * nw + (c % w - x0)

    def crop(arr):
        return [arr[(y + y0) * w + (x + x0)] for y in range(nh) for x in range(nw)]

    lay.kind, lay.mask, lay.color = crop(lay.kind), crop(lay.mask), crop(lay.color)
    lay.occ = bytearray(crop(list(lay.occ)))
    lay.parent = [remap(p) for p in crop(lay.parent)]
    lay.terminals = [remap(c) for c in lay.terminals]
    lay.gates = [(col, remap(x), remap(y)) for col, x, y in lay.gates]
    lay.race = [remap(c) for c in lay.race]
    lay.w, lay.h = nw, nh


def erode_edges(rng, lay):
    """Carve decorative chasms into empty board corners."""
    w, h = lay.w, lay.h
    for cx, cy, sx, sy in ((0, 0, 1, 1), (w - 1, 0, -1, 1),
                           (0, h - 1, 1, -1), (w - 1, h - 1, -1, -1)):
        if rng.random() < 0.45:
            for (dx, dy) in ((0, 0), (1, 0), (0, 1))[: rng.randint(1, 3)]:
                x, y = cx + dx * sx, cy + dy * sy
                c = y * w + x
                if lay.kind[c] != EMPTY or lay.occ[c]:
                    continue
                ok = True
                for d in range(4):
                    nb = _neighbor(w, h, c, d)
                    if nb >= 0 and lay.kind[nb] not in (EMPTY, VOID):
                        ok = False
                if ok:
                    lay.kind[c] = VOID


def gap_candidates(lay, p):
    w, h = lay.w, lay.h
    out = []
    for c in range(w * h):
        k, m = lay.kind[c], lay.mask[c]
        if k == DOMINO:
            pc = popcount(m)
            if pc == 3:
                wgt = 3.0
            elif m in (5, 10):
                wgt = 1.0
            else:
                wgt = 2.0
        elif k == BOOSTER:
            wgt = 2.6
        elif k == FIRECRACKER and p["fire_gap"] and c not in getattr(lay, "race", ()):
            wgt = 2.0
        elif k in (SPRING, CAPACITOR, OVERPASS, OVERDRIVE, PULSE, TURNTABLE):
            wgt = 7.0
        else:
            continue
        if k == DOMINO and m == 0xF:
            wgt = 7.0
        out.append([c, wgt])
    # Gaps on the switch side of a gate race make the timing the player's problem.
    for col, x, y in lay.gates:
        cur = lay.parent[x]
        while cur >= 0:
            for item in out:
                if item[0] == cur:
                    item[1] *= 2.0
            if lay.kind[cur] == DOMINO and popcount(lay.mask[cur]) == 3:
                break
            cur = lay.parent[cur]
    return out


def choose_gaps(rng, lay, p):
    cands = gap_candidates(lay, p)
    w = lay.w
    chosen = list(getattr(lay, "race", []))
    for _ in range(p["gaps"] - len(chosen)):
        pool = []
        for c, wgt in cands:
            if c in chosen:
                continue
            if p["spread_gaps"] and any(
                    abs(c % w - g % w) + abs(c // w - g // w) == 1 for g in chosen):
                continue
            pool.append((c, wgt))
        if not pool:
            return None
        total = sum(x[1] for x in pool)
        r = rng.random() * total
        for c, wgt in pool:
            r -= wgt
            if r <= 0:
                break
        chosen.append(c)
    return sorted(chosen)


DECOY_CLASSES = ((DOMINO, 5, 3.0), (DOMINO, 3, 3.0), (DOMINO, 7, 2.0), (BOOSTER, 1, 1.5))


def scramble(rng, kind, m):
    rots = mask_rotations(m)
    if len(rots) == 1:
        return m
    choices = [x for x in rots if x != m]
    return choices[rng.randrange(len(choices))]


def difficulty_rating(p, lay, nodes, gaps, decoy):
    score = (gaps * 1.0 + (1.3 if decoy else 0.0) + lay.splits * 0.7 +
             len(lay.gates) * 1.0 + lay.fire * 0.6 + lay.boosters * 0.4 +
             math.log2(max(1, nodes)) * 0.35)
    # Raw scores run from about 3 (level 1) to about 17 (hardest late levels).
    return max(1, min(10, int(round(1 + (score - 3.0) * 9.0 / 14.0))))


def carve_and_verify(rng, lay, p):
    gaps = choose_gaps(rng, lay, p)
    if gaps is None:
        return None
    w, h = lay.w, lay.h
    full = Board(w, h, lay.kind[:], lay.mask[:], lay.color[:])
    solved = simulate(full)
    if not solved.success:
        return None
    kind, mask, color = lay.kind[:], lay.mask[:], lay.color[:]
    intended = []
    for c in gaps:
        intended.append((kind[c], mask[c]))
        kind[c], mask[c], color[c] = SLOT, 0, 0
    board = Board(w, h, kind, mask, color)
    tray = [(k, scramble(rng, k, m)) for k, m in intended]
    decoy = None
    has_straight = any(k == DOMINO and canonical(m) == 5 for k, m in intended)
    if lay.race and not has_straight:
        # The fuse race needs a fast piece that also fits the fuse slot.
        decoy = (DOMINO, rng.choice((5, 10)))
        tray.append(decoy)
    elif p["decoy"]:
        tot = sum(x[2] for x in DECOY_CLASSES)
        r = rng.random() * tot
        for k, m, wgt in DECOY_CLASSES:
            r -= wgt
            if r <= 0:
                break
        decoy = (k, rot_cw(m, rng.randrange(4)))
        tray.append(decoy)
    order = list(range(len(tray)))
    rng.shuffle(order)
    tray = [tray[i] for i in order]

    sol = solve(board, tray)
    if sol["aborted"] or len(sol["solutions"]) != 1:
        return None
    if lay.race and not sol["fails"].get("gate_blocked"):
        return None
    found = sol["solutions"][0]
    assign = {i: intended[i] for i in range(len(gaps))}
    if found != assign:
        return None
    res = simulate(board, assign)
    if not res.success or res.hash != solved.hash:
        return None

    # Map each slot to a concrete tray index holding an identical piece class.
    used = set()
    solution = []
    for si, (k, m) in enumerate(intended):
        cls = piece_class(k, m)
        for ti, (tk, tm) in enumerate(tray):
            if ti not in used and piece_class(tk, tm) == cls:
                used.add(ti)
                solution.append({"slot": si, "tray": ti, "m": m})
                break
    gates = []
    t_of = {}
    for t, c, k, d in res.log:
        if k == EV_TOPPLE and c not in t_of:
            t_of[c] = t
    for col, x, y in lay.gates:
        gates.append({"c": col, "switchTick": t_of[x], "gateTick": t_of[y],
                      "slack": t_of[y] - t_of[x] - SWITCH_LATENCY})
    fails = sol["fails"]
    level = {
        "id": p["n"],
        "w": w,
        "h": h,
        "difficulty": difficulty_rating(p, lay, sol["nodes"], len(gaps), decoy is not None),
        "rows": encode_rows(board),
        "slots": [{"x": c % w, "y": c // w} for c in gaps],
        "tray": [{"k": KIND_TO_CHAR[k], "m": m} for k, m in tray],
        "solution": solution,
        "branches": lay.splits + 1,
        "boosters": lay.boosters,
        "firecrackers": lay.fire,
        "gates": gates,
        "fuseRace": bool(lay.race),
        "joins": join_counts(board, tray),
        "expect": {"targets": res.targets, "lastTick": res.last_tick,
                   "crownTick": res.crown_tick, "events": len(res.log),
                   "hash": res.hash},
        "analysis": {"placements": count_placements(len(gaps), tray),
                     "nodes": sol["nodes"], "solutions": 1,
                     "traps": {"gate": fails.get("gate_blocked", 0),
                               "dead": fails.get("dead_end", 0),
                               "stone": fails.get("stone_blocked", 0),
                               "fizzle": fails.get("fizzled", 0),
                               "unreached": fails.get("unreached", 0),
                               "slot": fails.get("slot_unreached", 0)}},
    }
    return level


JOIN_NAMES = {SPRING: "spring", OVERPASS: "overpass", CAPACITOR: "capacitor",
              PORTAL: "portal", PRISM: "prism", OVERDRIVE: "overdrive",
              PULSE: "pulse", TURNTABLE: "turntable", FIRECRACKER: "bomb",
              BOOSTER: "booster"}


def join_counts(board, tray):
    """Interactive joins on the solved board (fixed pieces plus the dock)."""
    out = Counter()
    cells = [(board.kind[c], board.mask[c]) for c in range(board.w * board.h)]
    for k, m in cells + list(tray):
        if k in JOIN_NAMES:
            out[JOIN_NAMES[k]] += 1
        elif k == DOMINO:
            pc = popcount(m)
            if pc == 4:
                out["trifork"] += 1
            elif pc == 3:
                out["splitter"] += 1
            elif pc == 2 and m not in STRAIGHT:
                out["corner"] += 1
    if out.get("portal"):
        out["portal"] //= 2  # count linked pairs
    return dict(sorted(out.items()))


OBSTACLE_KINDS = frozenset({VOID, STONE, CRACKED, FIRECRACKER, BOOSTER, GATE, SPRING,
                            OVERPASS, CAPACITOR, PORTAL, PRISM, OVERDRIVE, PULSE,
                            TURNTABLE})


def obstacle_types(lay):
    """Distinct join / obstacle types besides plain dominoes (tri-fork counts)."""
    out = {k for k in lay.kind if k in OBSTACLE_KINDS}
    if any(k == DOMINO and m == 0xF for k, m in zip(lay.kind, lay.mask)):
        out.add("trifork")
    return out


def add_chasms(rng, lay):
    """Carve dark chasm clusters into open floor so big boards read as islands."""
    w, h = lay.w, lay.h

    def lonely(c):
        if lay.kind[c] != EMPTY or lay.occ[c]:
            return False
        for d in range(4):
            nb = _neighbor(w, h, c, d)
            if nb >= 0 and lay.kind[nb] not in (EMPTY, VOID):
                return False
        return True

    cells = [c for c in range(w * h) if lonely(c)]
    rng.shuffle(cells)
    clusters = 0
    for c in cells:
        if clusters >= 2 + (w * h) // 60:
            break
        if not lonely(c):
            continue
        lay.kind[c] = VOID
        size = 1
        for d in rng.sample(range(4), 4):
            nb = _neighbor(w, h, c, d)
            if size < 4 and nb >= 0 and lonely(nb):
                lay.kind[nb] = VOID
                size += 1
        clusters += 1


def generate_level(n):
    rng = random.Random(BASE_SEED * 1000003 + n)
    for attempt in range(600):
        p = level_params(n, rng)
        lay = build_layout(rng, p)
        if lay is None:
            continue
        if not add_firecrackers(rng, lay, p):
            continue
        if not add_gates(rng, lay, p):
            continue
        if not decorate(rng, lay, p, "pre"):
            continue
        if not place_crown(lay):
            continue
        if not decorate(rng, lay, p, "post"):
            continue
        if p["tier"] is None:
            trim_layout(lay)
        erode_edges(rng, lay)
        if p["tier"] is not None:
            add_chasms(rng, lay)
            if len(obstacle_types(lay)) < 3:
                continue
        for _ in range(8):
            lvl = carve_and_verify(rng, lay, p)
            if lvl is not None:
                lvl["analysis"]["attempts"] = attempt + 1
                if p["title"]:
                    lvl["title"] = p["title"]
                if getattr(lay, "mechs", None):
                    lvl["difficulty"] = min(10, lvl["difficulty"] + (sum(lay.mechs.values()) + 1) // 2)
                return lvl
    raise RuntimeError("could not generate level %d" % n)


# --------------------------------------------------------------------------
# Verification of a level dict (used by --verify and by the tests)
# --------------------------------------------------------------------------
def level_board(lvl):
    return decode_rows(lvl["w"], lvl["h"], lvl["rows"])


def level_tray(lvl):
    return [(CHAR_TO_KIND[t["k"]], t["m"]) for t in lvl["tray"]]


def level_solution_assign(lvl):
    tray = level_tray(lvl)
    assign = {}
    for step in lvl["solution"]:
        k = tray[step["tray"]][0]
        assign[step["slot"]] = (k, step["m"])
    return assign


def verify_level(lvl, check_unique=True):
    """Return a list of problems (empty when the level is sound)."""
    problems = []
    b = level_board(lvl)
    tray = level_tray(lvl)
    if not 1 <= len(b.slots) <= 8:
        problems.append("slot count %d outside 1..8" % len(b.slots))
    used = [s["tray"] for s in lvl["solution"]]
    if len(set(used)) != len(used):
        problems.append("tray piece used twice")
    for step in lvl["solution"]:
        tk, tm = tray[step["tray"]]
        if canonical(tm) != canonical(step["m"]):
            problems.append("solution mask is not a rotation of its tray piece")
    res = simulate(b, level_solution_assign(lvl))
    exp = lvl["expect"]
    if not res.success:
        problems.append("solution fails: %s" % REASON_NAMES[res.reason])
    if res.hash != exp["hash"] or len(res.log) != exp["events"]:
        problems.append("event log differs from recorded expectation")
    if res.last_tick != exp["lastTick"] or res.crown_tick != exp["crownTick"]:
        problems.append("timing differs from recorded expectation")
    if res.crown_tick != res.last_tick:
        problems.append("crown is not the final fall")
    for g in lvl["gates"]:
        if g["switchTick"] + SWITCH_LATENCY > g["gateTick"]:
            problems.append("gate %d opens after the wave arrives" % g["c"])
    if check_unique:
        sol = solve(b, tray, node_cap=2000000)
        if sol["aborted"]:
            problems.append("solver aborted")
        elif len(sol["solutions"]) != 1:
            problems.append("%d solutions" % len(sol["solutions"]))
        if sol["fails"].get("tick_limit"):
            problems.append("a trap placement hit the tick limit")
    return problems


# --------------------------------------------------------------------------
# CLI
# --------------------------------------------------------------------------
def default_out():
    here = os.path.dirname(os.path.abspath(__file__))
    return os.path.normpath(os.path.join(here, "..", "Assets", "Resources", "Levels",
                                         "domino_levels.json"))


def rules_dict():
    return {"version": RULES_VERSION, "dominoDelay": DOMINO_DELAY,
            "boosterDelay": BOOSTER_DELAY, "fuseDelay": FUSE_DELAY,
            "blastDelay": BLAST_DELAY, "switchLatency": SWITCH_LATENCY,
            "maxTick": MAX_TICK, "springDelay": SPRING_DELAY,
            "springDist": SPRING_DIST, "capacitorDelay": CAPACITOR_DELAY,
            "warpDelay": WARP_DELAY}


def write_levels(path, levels):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    head = {"format": "domino-spark-levels", "version": 2, "seed": BASE_SEED,
            "count": len(levels), "rules": rules_dict()}
    with open(path, "w", encoding="utf-8", newline="\n") as f:
        f.write("{\n")
        for key, value in head.items():
            f.write("  %s: %s,\n" % (json.dumps(key), json.dumps(value, separators=(",", ":"))))
        f.write('  "levels": [\n')
        f.write(",\n".join("    " + json.dumps(l, separators=(",", ":")) for l in levels))
        f.write("\n  ]\n}\n")


def summarize(levels):
    agg = Counter()
    for l in levels:
        agg["gaps%d" % len(l["slots"])] += 1
        agg["decoy"] += len(l["tray"]) > len(l["slots"])
        agg["multi_branch"] += l["branches"] > 1
        agg["gate_levels"] += bool(l["gates"])
        agg["fuse_race_levels"] += bool(l.get("fuseRace"))
        agg["fire_levels"] += l["firecrackers"] > 0
        agg["booster_levels"] += l["boosters"] > 0
        for k, v in l["analysis"]["traps"].items():
            agg["trap_" + k] += v
    return dict(sorted(agg.items()))


ARROWS = {1: "^", 2: ">", 4: "v", 8: "<"}
LINES = {5: "|", 10: "-", 3: "L", 6: "r", 12: "7", 9: "J",
         7: "}", 14: "T", 13: "{", 11: "^", 15: "+"}


def render_ascii(lvl, solved=False):
    """Plain-text picture of a level (north at the top) for debugging."""
    b = level_board(lvl)
    if solved:
        for si, (k, m) in level_solution_assign(lvl).items():
            c = b.slots[si]
            b.kind[c], b.mask[c] = k, m
    out = []
    for y in range(b.h - 1, -1, -1):
        row = []
        for x in range(b.w):
            c = y * b.w + x
            k, m = b.kind[c], b.mask[c]
            if k == DOMINO:
                ch = LINES.get(m, "?")
            elif k in (STARTER, BOOSTER):
                ch = {STARTER: "S", BOOSTER: "B"}[k] + ARROWS[m]
            elif k in (SWITCH, GATE):
                ch = ("w" if k == SWITCH else "G") + str(b.color[c])
            else:
                ch = {EMPTY: ".", VOID: " ", FIRECRACKER: "F", STONE: "#",
                      CRYSTAL: "*", CROWN: "K", SLOT: "?"}[k]
            row.append(ch.ljust(2))
        out.append(" ".join(row))
    return "\n".join(out)


def main(argv=None):
    ap = argparse.ArgumentParser(description=__doc__.split("\n\n")[0])
    ap.add_argument("--count", type=int, default=500)
    ap.add_argument("--out", default=default_out())
    ap.add_argument("--workers", type=int, default=os.cpu_count() or 1)
    ap.add_argument("--verify", action="store_true",
                    help="re-verify an existing level file instead of generating")
    ap.add_argument("--show", type=int, metavar="ID",
                    help="print one level of an existing file as text")
    args = ap.parse_args(argv)

    if args.show:
        with open(args.out, encoding="utf-8") as f:
            lvl = json.load(f)["levels"][args.show - 1]
        print(render_ascii(lvl))
        print()
        print(render_ascii(lvl, solved=True))
        print("tray:", lvl["tray"])
        return 0

    if args.verify:
        with open(args.out, encoding="utf-8") as f:
            data = json.load(f)
        bad = 0
        t0 = time.time()
        with Pool(args.workers) as pool:
            for lvl, probs in zip(data["levels"], pool.map(verify_level, data["levels"], 8)):
                if probs:
                    bad += 1
                    print("level %d: %s" % (lvl["id"], "; ".join(probs)))
        print("verified %d levels in %.1fs, %d with problems"
              % (len(data["levels"]), time.time() - t0, bad))
        return 1 if bad else 0

    t0 = time.time()
    ids = list(range(1, args.count + 1))
    if args.workers > 1:
        with Pool(args.workers) as pool:
            levels = pool.map(generate_level, ids, 4)
    else:
        levels = [generate_level(i) for i in ids]
    write_levels(args.out, levels)
    print("wrote %d levels to %s in %.1fs" % (len(levels), args.out, time.time() - t0))
    print(json.dumps(summarize(levels)))
    return 0


if __name__ == "__main__":
    sys.exit(main())
