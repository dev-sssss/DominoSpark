"""Tests for the rules-v2 joins. Every board here is mirrored in
Assets/Tests/EditMode/JoinMechanicsTests.cs with the same expected outcome."""

import unittest

import generate_domino_levels as g
from generate_domino_levels import (
    CAPACITOR, CRACKED, CROWN, CRYSTAL, DOMINO, EV_SHATTER, EV_STONEBLOCK,
    EV_TOPPLE, OVERDRIVE, OVERPASS, PORTAL, PRISM, PULSE, SPRING, STARTER,
    TURNTABLE, VOID, N, E, S, W, simulate)
from test_domino_solver import bits, cell, make_board

NS, EW = bits(N, S), bits(E, W)


def column(h, mid):
    """Starter at (0,0) heading north, `mid` = {y: spec}, crown on top."""
    cells = {(0, 0): (STARTER, bits(N)), (0, h - 1): (CROWN, 0)}
    for y in range(1, h - 1):
        cells[(0, y)] = mid.get(y, (DOMINO, NS))
    return make_board(1, h, cells)


class JoinRules(unittest.TestCase):

    def test_spring_jumps_three_cells(self):
        b = column(6, {1: (SPRING, bits(N)), 2: (VOID, 0), 3: (VOID, 0)})
        r = simulate(b)
        self.assertTrue(r.success)
        self.assertEqual(r.crown_tick, 1 + g.SPRING_DELAY + 1)

    def test_spring_wrong_way_is_dead_end(self):
        b = column(6, {1: (SPRING, bits(S)), 2: (VOID, 0), 3: (VOID, 0)})
        self.assertFalse(simulate(b).success)

    def test_capacitor_delays_discharge(self):
        b = column(4, {1: (CAPACITOR, NS)})
        r = simulate(b)
        self.assertTrue(r.success)
        self.assertEqual(r.crown_tick, 1 + g.CAPACITOR_DELAY + 1)

    def test_overpass_lets_two_waves_cross(self):
        # Starter at bottom centre; a cross splits west/east/north. The east
        # arm loops round and crosses the north arm on the overpass.
        cells = {
            (1, 0): (STARTER, bits(N)),
            (1, 1): (OVERPASS, 0xF),
            (1, 2): (DOMINO, bits(S, E)),
            (2, 2): (DOMINO, bits(W, S)),
            (2, 1): (DOMINO, bits(N, W)),
            (0, 1): (CROWN, 0),
        }
        b = make_board(3, 3, cells)
        r = simulate(b)
        self.assertTrue(r.success, r.log)
        ov = cell(b, 1, 1)
        self.assertEqual(sum(1 for e in r.log if e[1] == ov and e[2] == EV_TOPPLE), 2)

    def test_domino_cross_would_not_allow_second_pass(self):
        cells = {
            (1, 0): (STARTER, bits(N)),
            (1, 1): (DOMINO, NS),
            (1, 2): (DOMINO, bits(S, E)),
            (2, 2): (DOMINO, bits(W, S)),
            (2, 1): (DOMINO, bits(N, W)),
            (0, 1): (CROWN, 0),
        }
        self.assertFalse(simulate(make_board(3, 3, cells)).success)

    def test_portal_pair_teleports_to_partner_exit(self):
        cells = {(0, 0): (STARTER, bits(E)), (1, 0): (PORTAL, bits(E), 1),
                 (2, 0): (VOID, 0), (3, 2): (PORTAL, bits(N), 1),
                 (3, 3): (DOMINO, NS), (3, 4): (CROWN, 0)}
        r = simulate(make_board(4, 5, cells))
        self.assertTrue(r.success, r.log)
        self.assertEqual(r.crown_tick, 1 + g.WARP_DELAY + 1)

    def test_prism_polarity_unlocks_matching_crystal(self):
        ok = column(4, {1: (PRISM, NS, 2)})
        ok.color[3], ok.kind[3] = 2, CRYSTAL
        self.assertTrue(simulate(ok).success)
        bad = column(4, {1: (PRISM, NS, 1)})
        bad.color[3], bad.kind[3] = 2, CRYSTAL
        self.assertFalse(simulate(bad).success)
        plain = column(4, {})
        plain.color[3], plain.kind[3] = 2, CRYSTAL
        self.assertEqual(simulate(plain).reason, g.R_GATE)

    def test_overdrive_smashes_cracked_stone_once(self):
        b = column(5, {1: (OVERDRIVE, NS), 2: (CRACKED, 0)})
        r = simulate(b)
        self.assertTrue(r.success, r.log)
        self.assertIn(EV_SHATTER, [e[2] for e in r.log])
        plain = column(5, {2: (CRACKED, 0)})
        r2 = simulate(plain)
        self.assertFalse(r2.success)
        self.assertIn(EV_STONEBLOCK, [e[2] for e in r2.log])
        # The charge is spent on the first stone.
        two = column(6, {1: (OVERDRIVE, NS), 2: (CRACKED, 0), 3: (CRACKED, 0)})
        self.assertFalse(simulate(two).success)

    def test_pulse_topples_parallel_lines(self):
        cells = {(1, 0): (STARTER, bits(N)), (1, 1): (PULSE, NS), (1, 2): (CROWN, 0),
                 (0, 1): (DOMINO, NS), (0, 2): (DOMINO, bits(S)),
                 (2, 1): (DOMINO, NS), (2, 2): (DOMINO, bits(S))}
        r = simulate(make_board(3, 3, cells))
        self.assertTrue(r.success, r.log)
        # A plain domino in the middle leaves the side lines standing.
        cells[(1, 1)] = (DOMINO, NS)
        self.assertFalse(simulate(make_board(3, 3, cells)).success)

    def test_turntable_allows_two_perpendicular_passes(self):
        # Wave goes north through the turntable, loops east/south/west and
        # comes back across it heading west.
        cells = {(1, 0): (STARTER, bits(N)), (1, 1): (TURNTABLE, NS),
                 (1, 2): (DOMINO, bits(S, E)), (2, 2): (DOMINO, bits(W, S)),
                 (2, 1): (DOMINO, bits(N, W)), (0, 1): (CROWN, 0)}
        b = make_board(3, 3, cells)
        r = simulate(b)
        self.assertTrue(r.success, r.log)
        tt = cell(b, 1, 1)
        self.assertEqual(sum(1 for e in r.log if e[1] == tt and e[2] == EV_TOPPLE), 2)
        # Turned the wrong way at the start, the first wave dead-ends.
        cells[(1, 1)] = (TURNTABLE, EW)
        self.assertFalse(simulate(make_board(3, 3, cells)).success)

    def test_v1_levels_keep_their_hashes_with_flagged_codes(self):
        b = column(5, {})
        self.assertEqual(simulate(b).hash, g.log_hash([(i, i, EV_TOPPLE, N) for i in range(5)]))


if __name__ == "__main__":
    unittest.main()
