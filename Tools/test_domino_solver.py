#!/usr/bin/env python3
"""Causal-graph tests for the Domino Spark simulator, solver and level file.

Run from DominoSpark/Tools:
    python3 -m unittest -v test_domino_solver
or simply:
    python3 test_domino_solver.py
"""

import json
import os
import random
import unittest
from collections import Counter

import generate_domino_levels as g
from generate_domino_levels import (
    BOOSTER, CRYSTAL, CROWN, DOMINO, EMPTY, FIRECRACKER, GATE, SLOT, STARTER,
    STONE, SWITCH, VOID, N, E, S, W, Board, simulate, solve)

LEVEL_FILE = g.default_out()


def bits(*dirs):
    m = 0
    for d in dirs:
        m |= 1 << d
    return m


def make_board(w, h, cells):
    """cells: {(x, y): (kind, mask[, color])}. Everything else is empty floor."""
    kind = [EMPTY] * (w * h)
    mask = [0] * (w * h)
    color = [0] * (w * h)
    for (x, y), spec in cells.items():
        c = y * w + x
        kind[c] = spec[0]
        mask[c] = spec[1]
        if len(spec) > 2:
            color[c] = spec[2]
    return Board(w, h, kind, mask, color)


def cell(b, x, y):
    return y * b.w + x


def race_board(gate_distance, switch_distance=2, switch_color=0, gate_color=0):
    """Starter at the bottom feeds a T-split. The west arm runs
    `switch_distance` cells to a switch; the east arm runs `gate_distance`
    cells to a laser gate followed by the crown."""
    w = 1 + switch_distance + 1 + gate_distance + 2
    tx = switch_distance + 1
    cells = {(tx, 0): (STARTER, bits(N)), (tx, 1): (DOMINO, bits(S, W, E))}
    for i in range(1, switch_distance):
        cells[(tx - i, 1)] = (DOMINO, bits(E, W))
    cells[(tx - switch_distance, 1)] = (SWITCH, bits(E), switch_color)
    for i in range(1, gate_distance):
        cells[(tx + i, 1)] = (DOMINO, bits(E, W))
    cells[(tx + gate_distance, 1)] = (GATE, bits(E, W), gate_color)
    cells[(tx + gate_distance + 1, 1)] = (CROWN, 0)
    return make_board(w, 2, cells)


class CascadeRules(unittest.TestCase):

    def test_straight_line_topples_in_tick_order(self):
        b = make_board(1, 4, {(0, 0): (STARTER, bits(N)),
                              (0, 1): (DOMINO, bits(N, S)),
                              (0, 2): (DOMINO, bits(N, S)),
                              (0, 3): (CROWN, 0)})
        r = simulate(b)
        self.assertTrue(r.success)
        self.assertEqual([e[0] for e in r.log], [0, 1, 2, 3])
        self.assertEqual(r.crown_tick, 3)
        self.assertEqual(r.last_tick, 3)

    def test_wrong_rotation_is_a_dead_end(self):
        b = make_board(1, 4, {(0, 0): (STARTER, bits(N)),
                              (0, 1): (DOMINO, bits(N, S)),
                              (0, 2): (DOMINO, bits(E, W)),
                              (0, 3): (CROWN, 0)})
        r = simulate(b)
        self.assertFalse(r.success)
        self.assertEqual(r.reason, g.R_DEADEND)
        self.assertEqual(r.fail_cell, cell(b, 0, 2))
        self.assertEqual(r.cleared, 2)
        self.assertEqual(r.targets, 4)

    def test_dominoes_topple_from_either_end(self):
        b = make_board(1, 3, {(0, 2): (STARTER, bits(S)),
                              (0, 1): (DOMINO, bits(N, S)),
                              (0, 0): (CRYSTAL, 0)})
        self.assertTrue(simulate(b).success)

    def test_t_split_feeds_both_branches_simultaneously(self):
        b = make_board(3, 2, {(1, 0): (STARTER, bits(N)),
                              (1, 1): (DOMINO, bits(S, W, E)),
                              (0, 1): (CRYSTAL, 0),
                              (2, 1): (CROWN, 0)})
        r = simulate(b)
        self.assertTrue(r.success)
        ticks = {c: t for t, c, k, d in r.log}
        self.assertEqual(ticks[cell(b, 0, 1)], ticks[cell(b, 2, 1)])

    def test_switch_before_gate_timing_dependency(self):
        """The gate opens SWITCH_LATENCY ticks after its switch topples. The
        east wave passes only if it reaches the gate at or after that tick."""
        for switch_distance in (1, 2, 3, 4):
            switch_tick = 1 + switch_distance
            open_tick = switch_tick + g.SWITCH_LATENCY
            for gate_distance in range(1, 8):
                b = race_board(gate_distance, switch_distance)
                r = simulate(b)
                gate_tick = 1 + gate_distance
                self.assertEqual(r.switch_time[0], switch_tick)
                with self.subTest(switch=switch_distance, gate=gate_distance):
                    if gate_tick >= open_tick:
                        self.assertTrue(r.success)
                    else:
                        self.assertFalse(r.success)
                        self.assertEqual(r.reason, g.R_GATE)
                        self.assertEqual(r.fail_cell,
                                         cell(b, switch_distance + 1 + gate_distance, 1))

    def test_gate_boundary_is_inclusive(self):
        # switch topples at tick 3, gate opens at 4, wave arrives at 4: passes.
        self.assertTrue(simulate(race_board(gate_distance=3, switch_distance=2)).success)
        # wave arrives at 3, one tick early: zapped.
        r = simulate(race_board(gate_distance=2, switch_distance=2))
        self.assertEqual(r.reason, g.R_GATE)

    def test_gate_ignores_switches_of_other_colours(self):
        r = simulate(race_board(gate_distance=6, switch_color=1, gate_color=0))
        self.assertFalse(r.success)
        self.assertEqual(r.reason, g.R_GATE)

    def test_blocked_gate_can_still_be_toppled_later(self):
        """A zapped wave leaves the gate domino standing, so a later wave from
        the other side can still clear it once the laser is down."""
        cells = {
            (2, 0): (STARTER, bits(N)),
            (2, 1): (DOMINO, bits(N, E, S, W)),  # cross: feeds W, E and N
            (1, 1): (SWITCH, bits(E), 0),        # tick 2, gate opens at 3
            (3, 1): (GATE, bits(W, E), 0),       # east wave arrives at 2: zapped
            (2, 2): (DOMINO, bits(S, N)),        # loop back round to the gate
            (2, 3): (DOMINO, bits(S, E)),
            (3, 3): (DOMINO, bits(W, E)),
            (4, 3): (DOMINO, bits(W, S)),
            (4, 2): (DOMINO, bits(N, S)),
            (4, 1): (DOMINO, bits(N, W)),        # strikes the gate at tick 8
        }
        b = make_board(5, 4, cells)
        r = simulate(b)
        self.assertTrue(r.success)
        events = [(t, k) for t, c, k, d in r.log if c == cell(b, 3, 1)]
        self.assertEqual(events, [(2, g.EV_BLOCKED), (8, g.EV_TOPPLE)])

    def test_firecracker_clears_stone_cluster_and_relays_blast(self):
        cells = {(1, 0): (STARTER, bits(N)),
                 (1, 1): (DOMINO, bits(S, N)),
                 (1, 2): (FIRECRACKER, 0xF),
                 (1, 3): (DOMINO, bits(S, N)),
                 (1, 4): (CROWN, 0),
                 (0, 1): (STONE, 0), (0, 2): (STONE, 0), (0, 3): (STONE, 0),
                 (2, 1): (STONE, 0), (2, 2): (CRYSTAL, 0), (2, 3): (STONE, 0)}
        b = make_board(3, 5, cells)
        r = simulate(b)
        self.assertTrue(r.success, g.REASON_NAMES[r.reason])
        ev = {(c, k): t for t, c, k, d in r.log}
        lit = ev[(cell(b, 1, 2), g.EV_LIT)]
        self.assertEqual(ev[(cell(b, 1, 2), g.EV_DETONATE)], lit + g.FUSE_DELAY)
        self.assertEqual(ev[(cell(b, 1, 3), g.EV_TOPPLE)],
                         lit + g.FUSE_DELAY + g.BLAST_DELAY)
        for xy in ((0, 1), (0, 2), (0, 3), (2, 1), (2, 2), (2, 3)):
            self.assertIn((cell(b, *xy), g.EV_SHATTER), ev)

    def test_stone_stops_normal_dominoes(self):
        b = make_board(1, 3, {(0, 0): (STARTER, bits(N)),
                              (0, 1): (DOMINO, bits(N, S)),
                              (0, 2): (STONE, 0)})
        r = simulate(b)
        self.assertFalse(r.success)
        self.assertEqual(r.reason, g.R_STONE)

    def test_booster_jumps_one_tile_chasm(self):
        b = make_board(1, 5, {(0, 0): (STARTER, bits(N)),
                              (0, 1): (BOOSTER, bits(N)),
                              (0, 2): (VOID, 0),
                              (0, 3): (DOMINO, bits(S, N)),
                              (0, 4): (CROWN, 0)})
        r = simulate(b)
        self.assertTrue(r.success)
        ticks = {c: t for t, c, k, d in r.log}
        self.assertEqual(ticks[cell(b, 0, 3)], ticks[cell(b, 0, 1)] + g.BOOSTER_DELAY)

    def test_booster_facing_the_wrong_way_is_a_dead_end(self):
        b = make_board(1, 5, {(0, 0): (STARTER, bits(N)),
                              (0, 1): (BOOSTER, bits(E)),
                              (0, 2): (VOID, 0),
                              (0, 3): (DOMINO, bits(S, N)),
                              (0, 4): (CROWN, 0)})
        r = simulate(b)
        self.assertEqual(r.reason, g.R_DEADEND)

    def test_wave_into_a_chasm_fizzles(self):
        b = make_board(1, 3, {(0, 0): (STARTER, bits(N)),
                              (0, 1): (DOMINO, bits(N, S)),
                              (0, 2): (VOID, 0)})
        r = simulate(b)
        self.assertTrue(r.success)  # nothing was left standing
        self.assertEqual(r.log[-1][2], g.EV_FIZZLE)

    def test_hundred_percent_clear_is_required(self):
        b = make_board(3, 3, {(0, 0): (STARTER, bits(N)),
                              (0, 1): (DOMINO, bits(N, S)),
                              (0, 2): (CROWN, 0),
                              (2, 2): (CRYSTAL, 0)})
        r = simulate(b)
        self.assertFalse(r.success)
        self.assertEqual(r.cleared, r.targets - 1)
        self.assertEqual(r.reason, g.R_UNREACHED)
        self.assertEqual(r.fail_cell, cell(b, 2, 2))

    def test_unfilled_slot_breaks_the_chain(self):
        b = make_board(1, 3, {(0, 0): (STARTER, bits(N)),
                              (0, 1): (SLOT, 0),
                              (0, 2): (CROWN, 0)})
        r = simulate(b)
        self.assertFalse(r.success)
        self.assertEqual(r.reason, g.R_FIZZLE)

    def test_log_is_tick_ordered_and_deterministic(self):
        with open(LEVEL_FILE, encoding="utf-8") as f:
            levels = json.load(f)["levels"]
        for lvl in levels[::97]:
            b = g.level_board(lvl)
            a = g.level_solution_assign(lvl)
            r1, r2 = simulate(b, a), simulate(b, a)
            self.assertEqual(r1.log, r2.log)
            self.assertEqual(r1.hash, r2.hash)
            ticks = [e[0] for e in r1.log]
            self.assertEqual(ticks, sorted(ticks))

    def test_simulation_always_terminates(self):
        """Random junk boards must finish well inside the tick cap."""
        rng = random.Random(7)
        kinds = (EMPTY, EMPTY, DOMINO, DOMINO, DOMINO, BOOSTER, FIRECRACKER,
                 STONE, CRYSTAL, GATE, SWITCH, VOID)
        for _ in range(300):
            w, h = rng.randint(3, 9), rng.randint(3, 12)
            cells = {}
            for y in range(h):
                for x in range(w):
                    k = rng.choice(kinds)
                    if k != EMPTY:
                        cells[(x, y)] = (k, rng.randint(1, 15), rng.randint(0, 3))
            cells[(rng.randrange(w), 0)] = (STARTER, bits(N))
            r = simulate(make_board(w, h, cells))
            self.assertFalse(r.tick_limit)
            self.assertLess(r.last_tick, g.MAX_TICK)


class Solver(unittest.TestCase):

    def test_unique_solution_found(self):
        b = make_board(2, 4, {(0, 0): (STARTER, bits(N)),
                              (0, 1): (SLOT, 0),
                              (0, 2): (SLOT, 0),
                              (1, 2): (DOMINO, bits(W, N)),
                              (1, 3): (CROWN, 0)})
        tray = [(DOMINO, bits(E, W)), (DOMINO, bits(N, W))]
        sol = solve(b, tray)
        self.assertEqual(len(sol["solutions"]), 1)
        self.assertEqual(sol["solutions"][0],
                         {0: (DOMINO, bits(N, S)), 1: (DOMINO, bits(S, E))})

    def test_identical_pieces_count_once(self):
        b = make_board(1, 4, {(0, 0): (STARTER, bits(N)),
                              (0, 1): (SLOT, 0),
                              (0, 2): (SLOT, 0),
                              (0, 3): (CROWN, 0)})
        sol = solve(b, [(DOMINO, bits(E, W)), (DOMINO, bits(N, S))])
        self.assertEqual(len(sol["solutions"]), 1)

    def test_ambiguity_is_detected(self):
        # A stone-free firecracker relays like a slow straight, so with no
        # gate to race it can sit in either slot.
        b = make_board(1, 4, {(0, 0): (STARTER, bits(N)),
                              (0, 1): (SLOT, 0),
                              (0, 2): (SLOT, 0),
                              (0, 3): (CROWN, 0)})
        sol = solve(b, [(FIRECRACKER, 0xF), (DOMINO, bits(N, S))])
        self.assertEqual(len(sol["solutions"]), 2)

    def test_fuse_race_makes_ambiguity_unique(self):
        """Same two slots, but the east arm now races a gate: the fuse must
        delay the gate branch, so only one placement wins."""
        w = 7
        cells = {(2, 0): (STARTER, bits(N)), (2, 1): (DOMINO, bits(S, W, E)),
                 (1, 1): (SLOT, 0), (0, 1): (SWITCH, bits(E), 0),
                 (3, 1): (SLOT, 0), (4, 1): (GATE, bits(W, E), 0),
                 (5, 1): (CROWN, 0)}
        b = make_board(w, 2, cells)
        tray = [(FIRECRACKER, 0xF), (DOMINO, bits(E, W))]
        sol = solve(b, tray, max_solutions=5)
        self.assertEqual(len(sol["solutions"]), 1)
        self.assertEqual(sol["solutions"][0][1][0], FIRECRACKER)
        self.assertGreater(sol["fails"]["gate_blocked"], 0)

    def test_lazy_solver_matches_brute_force(self):
        with open(LEVEL_FILE, encoding="utf-8") as f:
            levels = json.load(f)["levels"]
        checked = 0
        for lvl in levels:
            tray = g.level_tray(lvl)
            if g.count_placements(len(lvl["slots"]), tray) > 1500:
                continue
            b = g.level_board(lvl)
            brute = g.brute_force(b, tray)
            self.assertEqual(len(brute), g.count_placements(len(b.slots), tray))
            wins = [a for a, r in brute if r.success]
            self.assertEqual(wins, [g.level_solution_assign(lvl)], "level %d" % lvl["id"])
            for a, r in brute:
                if not r.success:
                    # traps fail safely: a clean stop with a named cause
                    self.assertNotEqual(r.reason, g.R_NONE)
                    self.assertFalse(r.tick_limit)
                    self.assertLess(r.cleared, r.targets)
            checked += 1
            if checked >= 40:
                break
        self.assertGreaterEqual(checked, 25)

    def test_count_placements(self):
        tray = [(DOMINO, 5), (DOMINO, 10), (DOMINO, 3), (BOOSTER, 1)]
        # 2 slots: choose ordered pairs of classes with multiplicities.
        # classes: straight x2 (2 rots), corner x1 (4), booster x1 (4)
        # ss:2*2 sc:2*4*2 sb:2*4*2 cb:4*4*2 = 4+16+16+32 = 68
        self.assertEqual(g.count_placements(2, tray), 68)


class GeneratedLevels(unittest.TestCase):

    @classmethod
    def setUpClass(cls):
        with open(LEVEL_FILE, encoding="utf-8") as f:
            cls.data = json.load(f)
        cls.levels = cls.data["levels"]

    def test_header(self):
        self.assertEqual(self.data["format"], "domino-spark-levels")
        self.assertEqual(self.data["count"], 1000)
        self.assertEqual(len(self.levels), 1000)
        self.assertEqual(self.data["rules"], g.rules_dict())
        self.assertEqual([l["id"] for l in self.levels], list(range(1, 1001)))

    def test_every_solution_clears_one_hundred_percent(self):
        for lvl in self.levels:
            b = g.level_board(lvl)
            r = simulate(b, g.level_solution_assign(lvl))
            with self.subTest(level=lvl["id"]):
                self.assertTrue(r.success)
                self.assertEqual(r.cleared, r.targets)
                self.assertEqual(r.targets, lvl["expect"]["targets"])
                self.assertEqual(r.hash, lvl["expect"]["hash"])
                self.assertEqual(r.crown_tick, r.last_tick)

    def test_every_level_has_exactly_one_solution(self):
        from multiprocessing import Pool
        with Pool() as pool:
            problems = pool.map(g.verify_level, self.levels, 8)
        bad = [(l["id"], p) for l, p in zip(self.levels, problems) if p]
        self.assertEqual(bad, [])

    def test_switches_always_beat_their_gates(self):
        for lvl in self.levels:
            b = g.level_board(lvl)
            r = simulate(b, g.level_solution_assign(lvl))
            topple = {}
            for t, c, k, d in r.log:
                if k == g.EV_TOPPLE:
                    topple.setdefault(c, t)
            for c, k in enumerate(r.kind):
                if k == GATE:
                    col = b.color[c]
                    self.assertLessEqual(r.switch_time[col] + g.SWITCH_LATENCY, topple[c])
            self.assertFalse(any(e[2] == g.EV_BLOCKED for e in r.log))

    def test_fuse_races_contain_real_gate_traps(self):
        races = [l for l in self.levels if l["fuseRace"]]
        self.assertGreater(len(races), 200)
        for lvl in races[:80]:
            sol = solve(g.level_board(lvl), g.level_tray(lvl))
            self.assertGreater(sol["fails"]["gate_blocked"], 0, lvl["id"])

    def test_tray_matches_slots(self):
        for lvl in self.levels:
            slots, tray = len(lvl["slots"]), len(lvl["tray"])
            self.assertIn(slots, range(2, 6))
            self.assertIn(tray, (slots, slots + 1))
            self.assertEqual(sorted(s["slot"] for s in lvl["solution"]), list(range(slots)))

    def test_difficulty_curve_introduces_mechanics_in_order(self):
        by = {l["id"]: l for l in self.levels}
        for i in range(1, 6):
            self.assertEqual(by[i]["branches"], 1)
            self.assertFalse(by[i]["gates"])
        for i in range(6, 11):
            self.assertGreaterEqual(by[i]["branches"], 2)
        for i in range(11, 21):
            self.assertGreaterEqual(by[i]["boosters"], 1)
        for i in range(21, 41):
            self.assertTrue(by[i]["gates"])
        for i in range(41, 61):
            self.assertGreaterEqual(by[i]["firecrackers"], 1)
        for i in range(61, 71):
            self.assertTrue(by[i]["fuseRace"])
        early = sum(l["difficulty"] for l in self.levels[:100]) / 100
        late = sum(l["difficulty"] for l in self.levels[-100:]) / 100
        self.assertLess(early + 3, late)

    def test_rows_round_trip(self):
        for lvl in self.levels[::50]:
            b = g.level_board(lvl)
            self.assertEqual(g.encode_rows(b), lvl["rows"])


if __name__ == "__main__":
    unittest.main(verbosity=2)
