// Domino Spark: causal-graph tests for ChainReactionEngine and CascadeSolver.
//
// Run in Unity via Window > General > Test Runner > EditMode. The same file
// also builds with plain NUnit outside Unity (see README "Verification"), so CI
// can check engine parity with the Python generator without an editor licence.

using System;
using System.Collections.Generic;
using System.IO;
using DominoSpark.Simulation;
using NUnit.Framework;

namespace DominoSpark.Tests
{
    public class ChainReactionTests
    {
        private const int N = 0, E = 1, S = 2, W = 3;

        private static int Bits(params int[] dirs)
        {
            int m = 0;
            foreach (int d in dirs) m |= 1 << d;
            return m;
        }

        private struct C
        {
            public int X, Y;
            public Tile T;
            public C(int x, int y, TileKind k, int mask = 0, int color = 0)
            {
                X = x;
                Y = y;
                T = new Tile(k, mask, color);
            }
        }

        private static Board MakeBoard(int w, int h, params C[] cells)
        {
            var tiles = new Tile[w * h];
            foreach (var c in cells) tiles[c.Y * w + c.X] = c.T;
            return new Board(w, h, tiles);
        }

        private static CascadeResult Run(Board b, Placement[] p = null) =>
            new ChainReactionEngine().Simulate(b, p ?? new Placement[b.SlotCells.Length]);

        private static Board RaceBoard(int gateDistance, int switchDistance = 2, int switchColor = 0, int gateColor = 0)
        {
            int w = 1 + switchDistance + 1 + gateDistance + 2;
            int tx = switchDistance + 1;
            var cells = new List<C>
            {
                new C(tx, 0, TileKind.Starter, Bits(N)),
                new C(tx, 1, TileKind.Domino, Bits(S, W, E)),
                new C(tx - switchDistance, 1, TileKind.Switch, Bits(E), switchColor),
                new C(tx + gateDistance, 1, TileKind.Gate, Bits(E, W), gateColor),
                new C(tx + gateDistance + 1, 1, TileKind.Crown),
            };
            for (int i = 1; i < switchDistance; i++) cells.Add(new C(tx - i, 1, TileKind.Domino, Bits(E, W)));
            for (int i = 1; i < gateDistance; i++) cells.Add(new C(tx + i, 1, TileKind.Domino, Bits(E, W)));
            return MakeBoard(w, 2, cells.ToArray());
        }

        private static string LevelFilePath()
        {
#if UNITY_5_3_OR_NEWER
            return Path.Combine(UnityEngine.Application.dataPath, "Resources", "Levels", "domino_levels.json");
#else
            string env = Environment.GetEnvironmentVariable("DOMINO_LEVELS_PATH");
            if (!string.IsNullOrEmpty(env)) return env;
            var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
            while (dir != null)
            {
                string p = Path.Combine(dir.FullName, "Assets", "Resources", "Levels", "domino_levels.json");
                if (File.Exists(p)) return p;
                p = Path.Combine(dir.FullName, "DominoSpark", "Assets", "Resources", "Levels", "domino_levels.json");
                if (File.Exists(p)) return p;
                dir = dir.Parent;
            }
            return "domino_levels.json";
#endif
        }

        private static LevelCatalog catalog;

        private static LevelCatalog Catalog
        {
            get
            {
                if (catalog == null) catalog = LevelCatalog.Parse(File.ReadAllText(LevelFilePath()));
                return catalog;
            }
        }

        // ------------------------------------------------------------------
        // Cascade rules
        // ------------------------------------------------------------------

        [Test]
        public void StraightLineToppleInTickOrder()
        {
            var b = MakeBoard(1, 4,
                new C(0, 0, TileKind.Starter, Bits(N)),
                new C(0, 1, TileKind.Domino, Bits(N, S)),
                new C(0, 2, TileKind.Domino, Bits(N, S)),
                new C(0, 3, TileKind.Crown));
            var r = Run(b);
            Assert.IsTrue(r.Success);
            CollectionAssert.AreEqual(new[] { 0, 1, 2, 3 }, r.Events.ConvertAll(e => e.Tick));
            Assert.AreEqual(3, r.CrownTick);
            Assert.AreEqual(3, r.LastTick);
            Assert.AreEqual(b.Cell(0, 2), r.Events[3].Source);
        }

        [Test]
        public void WrongRotationIsDeadEnd()
        {
            var b = MakeBoard(1, 4,
                new C(0, 0, TileKind.Starter, Bits(N)),
                new C(0, 1, TileKind.Domino, Bits(N, S)),
                new C(0, 2, TileKind.Domino, Bits(E, W)),
                new C(0, 3, TileKind.Crown));
            var r = Run(b);
            Assert.IsFalse(r.Success);
            Assert.AreEqual(FailureReason.DeadEnd, r.Reason);
            Assert.AreEqual(b.Cell(0, 2), r.FailCell);
            Assert.AreEqual(2, r.Cleared);
            Assert.AreEqual(4, r.Targets);
        }

        [Test]
        public void TSplitFeedsBothBranchesOnTheSameTick()
        {
            var b = MakeBoard(3, 2,
                new C(1, 0, TileKind.Starter, Bits(N)),
                new C(1, 1, TileKind.Domino, Bits(S, W, E)),
                new C(0, 1, TileKind.Crystal),
                new C(2, 1, TileKind.Crown));
            var r = Run(b);
            Assert.IsTrue(r.Success);
            Assert.AreEqual(r.FirstTick(b.Cell(0, 1), CascadeEventKind.Shatter),
                            r.FirstTick(b.Cell(2, 1), CascadeEventKind.Topple));
        }

        [Test]
        public void SwitchMustToppleBeforeTheWaveReachesItsGate()
        {
            for (int sd = 1; sd <= 4; sd++)
            {
                int switchTick = 1 + sd;
                int openTick = switchTick + CascadeRules.SwitchLatency;
                for (int gd = 1; gd <= 7; gd++)
                {
                    var b = RaceBoard(gd, sd);
                    var r = Run(b);
                    int gateTick = 1 + gd;
                    Assert.AreEqual(switchTick, r.SwitchTicks[0]);
                    Assert.AreEqual(openTick, r.GateOpenTick(0));
                    if (gateTick >= openTick)
                    {
                        Assert.IsTrue(r.Success, $"switch {sd} gate {gd}");
                    }
                    else
                    {
                        Assert.IsFalse(r.Success, $"switch {sd} gate {gd}");
                        Assert.AreEqual(FailureReason.GateBlocked, r.Reason);
                        Assert.AreEqual(b.Cell(sd + 1 + gd, 1), r.FailCell);
                    }
                }
            }
        }

        [Test]
        public void GateBoundaryIsInclusive()
        {
            Assert.IsTrue(Run(RaceBoard(3, 2)).Success);
            Assert.AreEqual(FailureReason.GateBlocked, Run(RaceBoard(2, 2)).Reason);
        }

        [Test]
        public void GateIgnoresSwitchesOfOtherColours()
        {
            var r = Run(RaceBoard(6, 2, switchColor: 1, gateColor: 0));
            Assert.AreEqual(FailureReason.GateBlocked, r.Reason);
        }

        [Test]
        public void ZappedGateCanStillBeToppledLaterFromTheOtherSide()
        {
            var b = MakeBoard(5, 4,
                new C(2, 0, TileKind.Starter, Bits(N)),
                new C(2, 1, TileKind.Domino, Bits(N, E, S, W)),
                new C(1, 1, TileKind.Switch, Bits(E)),
                new C(3, 1, TileKind.Gate, Bits(W, E)),
                new C(2, 2, TileKind.Domino, Bits(S, N)),
                new C(2, 3, TileKind.Domino, Bits(S, E)),
                new C(3, 3, TileKind.Domino, Bits(W, E)),
                new C(4, 3, TileKind.Domino, Bits(W, S)),
                new C(4, 2, TileKind.Domino, Bits(N, S)),
                new C(4, 1, TileKind.Domino, Bits(N, W)));
            var r = Run(b);
            Assert.IsTrue(r.Success);
            var gateEvents = r.Events.FindAll(e => e.Cell == b.Cell(3, 1));
            Assert.AreEqual(2, gateEvents.Count);
            Assert.AreEqual(CascadeEventKind.Blocked, gateEvents[0].Kind);
            Assert.AreEqual(2, gateEvents[0].Tick);
            Assert.AreEqual(CascadeEventKind.Topple, gateEvents[1].Kind);
            Assert.AreEqual(8, gateEvents[1].Tick);
        }

        [Test]
        public void FirecrackerClearsStoneClusterAndRelaysTheBlast()
        {
            var b = MakeBoard(3, 5,
                new C(1, 0, TileKind.Starter, Bits(N)),
                new C(1, 1, TileKind.Domino, Bits(S, N)),
                new C(1, 2, TileKind.Firecracker, 0xF),
                new C(1, 3, TileKind.Domino, Bits(S, N)),
                new C(1, 4, TileKind.Crown),
                new C(0, 1, TileKind.Stone), new C(0, 2, TileKind.Stone), new C(0, 3, TileKind.Stone),
                new C(2, 1, TileKind.Stone), new C(2, 2, TileKind.Crystal), new C(2, 3, TileKind.Stone));
            var r = Run(b);
            Assert.IsTrue(r.Success, r.Reason.ToString());
            int lit = r.FirstTick(b.Cell(1, 2), CascadeEventKind.Lit);
            Assert.AreEqual(lit + CascadeRules.FuseDelay, r.FirstTick(b.Cell(1, 2), CascadeEventKind.Detonate));
            Assert.AreEqual(lit + CascadeRules.FuseDelay + CascadeRules.BlastDelay,
                            r.FirstTick(b.Cell(1, 3), CascadeEventKind.Topple));
            Assert.AreEqual(6, r.Events.FindAll(e => e.Kind == CascadeEventKind.Shatter && e.Dir == -1).Count);
        }

        [Test]
        public void StoneStopsNormalDominoes()
        {
            var b = MakeBoard(1, 3,
                new C(0, 0, TileKind.Starter, Bits(N)),
                new C(0, 1, TileKind.Domino, Bits(N, S)),
                new C(0, 2, TileKind.Stone));
            Assert.AreEqual(FailureReason.StoneBlocked, Run(b).Reason);
        }

        [Test]
        public void BoosterJumpsAOneTileChasm()
        {
            var b = MakeBoard(1, 5,
                new C(0, 0, TileKind.Starter, Bits(N)),
                new C(0, 1, TileKind.Booster, Bits(N)),
                new C(0, 2, TileKind.Void),
                new C(0, 3, TileKind.Domino, Bits(S, N)),
                new C(0, 4, TileKind.Crown));
            var r = Run(b);
            Assert.IsTrue(r.Success);
            Assert.AreEqual(r.FirstTick(b.Cell(0, 1), CascadeEventKind.Topple) + CascadeRules.BoosterDelay,
                            r.FirstTick(b.Cell(0, 3), CascadeEventKind.Topple));
            Assert.AreEqual(b.Cell(0, 1), r.Events.Find(e => e.Cell == b.Cell(0, 3)).Source);
        }

        [Test]
        public void BoosterFacingTheWrongWayIsADeadEnd()
        {
            var b = MakeBoard(1, 5,
                new C(0, 0, TileKind.Starter, Bits(N)),
                new C(0, 1, TileKind.Booster, Bits(E)),
                new C(0, 2, TileKind.Void),
                new C(0, 3, TileKind.Domino, Bits(S, N)),
                new C(0, 4, TileKind.Crown));
            Assert.AreEqual(FailureReason.DeadEnd, Run(b).Reason);
        }

        [Test]
        public void HundredPercentClearIsRequired()
        {
            var b = MakeBoard(3, 3,
                new C(0, 0, TileKind.Starter, Bits(N)),
                new C(0, 1, TileKind.Domino, Bits(N, S)),
                new C(0, 2, TileKind.Crown),
                new C(2, 2, TileKind.Crystal));
            var r = Run(b);
            Assert.IsFalse(r.Success);
            Assert.AreEqual(r.Targets - 1, r.Cleared);
            Assert.AreEqual(FailureReason.Unreached, r.Reason);
            Assert.AreEqual(b.Cell(2, 2), r.FailCell);
        }

        [Test]
        public void UnfilledSlotBreaksTheChain()
        {
            var b = MakeBoard(1, 3,
                new C(0, 0, TileKind.Starter, Bits(N)),
                new C(0, 1, TileKind.Slot),
                new C(0, 2, TileKind.Crown));
            Assert.AreEqual(FailureReason.Fizzled, Run(b).Reason);
            var filled = new[] { new Placement(TileKind.Domino, Bits(N, S)) };
            Assert.IsTrue(Run(b, filled).Success);
        }

        [Test]
        public void SimulationAlwaysTerminatesOnJunkBoards()
        {
            var rng = new Random(7);
            var kinds = new[]
            {
                TileKind.Empty, TileKind.Empty, TileKind.Domino, TileKind.Domino, TileKind.Domino,
                TileKind.Booster, TileKind.Firecracker, TileKind.Stone, TileKind.Crystal,
                TileKind.Gate, TileKind.Switch, TileKind.Void,
            };
            var engine = new ChainReactionEngine();
            for (int i = 0; i < 400; i++)
            {
                int w = rng.Next(3, 10), h = rng.Next(3, 13);
                var tiles = new Tile[w * h];
                for (int c = 0; c < tiles.Length; c++)
                    tiles[c] = new Tile(kinds[rng.Next(kinds.Length)], rng.Next(1, 16), rng.Next(0, 4));
                tiles[rng.Next(w)] = new Tile(TileKind.Starter, Bits(N));
                var r = engine.Simulate(new Board(w, h, tiles), new Placement[0]);
                Assert.IsFalse(r.TickLimit);
                Assert.Less(r.LastTick, CascadeRules.MaxTick);
            }
        }

        // ------------------------------------------------------------------
        // Solver
        // ------------------------------------------------------------------

        [Test]
        public void SolverFindsTheUniquePlacement()
        {
            var b = MakeBoard(2, 4,
                new C(0, 0, TileKind.Starter, Bits(N)),
                new C(0, 1, TileKind.Slot),
                new C(0, 2, TileKind.Slot),
                new C(1, 2, TileKind.Domino, Bits(W, N)),
                new C(1, 3, TileKind.Crown));
            var tray = new[] { new TrayPiece(TileKind.Domino, Bits(E, W)), new TrayPiece(TileKind.Domino, Bits(N, W)) };
            var rep = new CascadeSolver().Solve(b, tray);
            Assert.IsTrue(rep.IsUnique);
            Assert.AreEqual(Bits(N, S), rep.Solutions[0][0].Mask);
            Assert.AreEqual(Bits(S, E), rep.Solutions[0][1].Mask);
        }

        [Test]
        public void SolverDetectsAmbiguity()
        {
            var b = MakeBoard(1, 4,
                new C(0, 0, TileKind.Starter, Bits(N)),
                new C(0, 1, TileKind.Slot),
                new C(0, 2, TileKind.Slot),
                new C(0, 3, TileKind.Crown));
            var tray = new[] { new TrayPiece(TileKind.Firecracker, 0xF), new TrayPiece(TileKind.Domino, Bits(N, S)) };
            var rep = new CascadeSolver().Solve(b, tray);
            Assert.AreEqual(2, rep.Solutions.Count);
        }

        [Test]
        public void FuseRaceMakesTheFirecrackerSlotUnique()
        {
            var b = MakeBoard(7, 2,
                new C(2, 0, TileKind.Starter, Bits(N)),
                new C(2, 1, TileKind.Domino, Bits(S, W, E)),
                new C(1, 1, TileKind.Slot),
                new C(0, 1, TileKind.Switch, Bits(E)),
                new C(3, 1, TileKind.Slot),
                new C(4, 1, TileKind.Gate, Bits(W, E)),
                new C(5, 1, TileKind.Crown));
            var tray = new[] { new TrayPiece(TileKind.Firecracker, 0xF), new TrayPiece(TileKind.Domino, Bits(E, W)) };
            var solver = new CascadeSolver { MaxSolutions = 5 };
            var rep = solver.Solve(b, tray);
            Assert.IsTrue(rep.IsUnique);
            Assert.AreEqual(TileKind.Firecracker, rep.Solutions[0][1].Kind);
            Assert.Greater(rep.Failures(FailureReason.GateBlocked), 0);
        }

        [Test]
        public void CountPlacementsMatchesCombinatorics()
        {
            var tray = new[]
            {
                new TrayPiece(TileKind.Domino, 5), new TrayPiece(TileKind.Domino, 10),
                new TrayPiece(TileKind.Domino, 3), new TrayPiece(TileKind.Booster, 1),
            };
            Assert.AreEqual(68, CascadeSolver.CountPlacements(2, tray));
        }

        // ------------------------------------------------------------------
        // Generated content: parity with the Python generator
        // ------------------------------------------------------------------

        [Test]
        public void LevelFileUsesTheEngineRules()
        {
            Assert.AreEqual(1000, Catalog.Count);
            Assert.IsTrue(Catalog.RulesMatchEngine(out string bad), "rule mismatch: " + bad);
        }

        [Test]
        public void EverySolutionClearsOneHundredPercentWithIdenticalEventLog()
        {
            var engine = new ChainReactionEngine();
            foreach (var lvl in Catalog.Levels)
            {
                var r = engine.Simulate(lvl.Board, lvl.SolutionPlacements());
                Assert.IsTrue(r.Success, $"level {lvl.Id}: {r.Reason}");
                Assert.AreEqual(r.Targets, r.Cleared, $"level {lvl.Id}");
                Assert.AreEqual(lvl.Expect.Targets, r.Targets, $"level {lvl.Id}");
                Assert.AreEqual(lvl.Expect.Events, r.Events.Count, $"level {lvl.Id}");
                Assert.AreEqual(lvl.Expect.LastTick, r.LastTick, $"level {lvl.Id}");
                Assert.AreEqual(lvl.Expect.CrownTick, r.CrownTick, $"level {lvl.Id}");
                Assert.AreEqual(lvl.Expect.Hash, r.Hash, $"level {lvl.Id}: event log differs from Python");
                Assert.AreEqual(r.LastTick, r.CrownTick, $"level {lvl.Id}: crown must fall last");
            }
        }

        [Test]
        public void EverySwitchBeatsItsGateInTheSolution()
        {
            var engine = new ChainReactionEngine();
            foreach (var lvl in Catalog.Levels)
            {
                var r = engine.Simulate(lvl.Board, lvl.SolutionPlacements());
                Assert.IsFalse(r.Events.Exists(e => e.Kind == CascadeEventKind.Blocked), $"level {lvl.Id}");
                for (int c = 0; c < r.EffectiveTiles.Length; c++)
                {
                    if (r.EffectiveTiles[c].Kind != TileKind.Gate) continue;
                    int color = r.EffectiveTiles[c].Color;
                    Assert.LessOrEqual(r.GateOpenTick(color), r.FirstTick(c, CascadeEventKind.Topple), $"level {lvl.Id}");
                }
                foreach (var g in lvl.Gates)
                    Assert.LessOrEqual(g.SwitchTick + CascadeRules.SwitchLatency, g.GateTick);
            }
        }

        [Test]
        public void EveryLevelHasExactlyOneValidPlacement()
        {
            var solver = new CascadeSolver();
            foreach (var lvl in Catalog.Levels)
            {
                var rep = solver.Solve(lvl.Board, lvl.Tray);
                Assert.IsFalse(rep.Aborted, $"level {lvl.Id}");
                Assert.AreEqual(1, rep.Solutions.Count, $"level {lvl.Id}");
                Assert.AreEqual(0, rep.Failures(FailureReason.TickLimit), $"level {lvl.Id}");
                var expected = lvl.SolutionPlacements();
                for (int i = 0; i < expected.Length; i++)
                {
                    Assert.AreEqual(expected[i].Kind, rep.Solutions[0][i].Kind, $"level {lvl.Id}");
                    Assert.AreEqual(expected[i].Mask, rep.Solutions[0][i].Mask, $"level {lvl.Id}");
                }
                Assert.AreEqual(lvl.Placements, CascadeSolver.CountPlacements(lvl.SlotCount, lvl.Tray), $"level {lvl.Id}");
            }
        }

        [Test]
        public void FuseRaceLevelsContainRealGateTraps()
        {
            var solver = new CascadeSolver();
            int races = 0;
            foreach (var lvl in Catalog.Levels)
            {
                if (!lvl.FuseRace) continue;
                races++;
                Assert.Greater(solver.Solve(lvl.Board, lvl.Tray).Failures(FailureReason.GateBlocked), 0, $"level {lvl.Id}");
            }
            Assert.Greater(races, 200);
        }

        [Test]
        public void EventLogIsTickOrderedAndDeterministic()
        {
            var a = new ChainReactionEngine();
            var b = new ChainReactionEngine();
            for (int i = 0; i < Catalog.Count; i += 37)
            {
                var lvl = Catalog.Levels[i];
                var r1 = a.Simulate(lvl.Board, lvl.SolutionPlacements());
                var r2 = b.Simulate(lvl.Board, lvl.SolutionPlacements());
                Assert.AreEqual(r1.Hash, r2.Hash);
                for (int k = 1; k < r1.Events.Count; k++)
                    Assert.LessOrEqual(r1.Events[k - 1].Tick, r1.Events[k].Tick);
            }
        }

        [Test]
        public void RowsRoundTrip()
        {
            foreach (var lvl in Catalog.Levels)
            {
                var again = Board.FromRows(lvl.Width, lvl.Height, lvl.Board.ToRows());
                CollectionAssert.AreEqual(lvl.Board.Tiles, again.Tiles);
            }
        }

        // ------------------------------------------------------------------
        // Topple kinematics
        // ------------------------------------------------------------------

        [Test]
        public void ToppleProfileIsMonotonicAndLandsOnTime()
        {
            var p = ToppleProfile.Simulate(0.046, 0.009, 80, 6.0);
            Assert.That(p.Duration, Is.InRange(0.05f, 0.6f));
            float prev = -1f;
            for (float t = 0; t <= p.Duration + 0.05f; t += 0.005f)
            {
                float a = p.AngleAt(t);
                Assert.GreaterOrEqual(a, prev);
                prev = a;
            }
            Assert.AreEqual(80.0 * Math.PI / 180.0, p.AngleAt(p.Duration + 1f), 1e-4);
        }

        [Test]
        public void ToppleKinematicsPivotsAboutTheLeadingEdge()
        {
            var basePos = new Float3(2, 0, 3);
            var fall = new Float3(0, 0, 1);
            var centre = new Float3(0, 0.23f, 0);
            ToppleKinematics.Evaluate(basePos, Quat.Identity, fall, 0.045f, 0f, out var p0, out var q0, centre);
            Assert.AreEqual(2f, p0.X, 1e-5);
            Assert.AreEqual(0.23f, p0.Y, 1e-5);
            Assert.AreEqual(3f, p0.Z, 1e-5);

            ToppleKinematics.Evaluate(basePos, Quat.Identity, fall, 0.045f, (float)(Math.PI / 2), out var p1, out var q1, centre);
            // Lying flat toward +Z: centre ends at pivot + height/2 forward, half thickness up.
            Assert.AreEqual(3f + 0.045f + 0.23f, p1.Z, 1e-4);
            Assert.AreEqual(0.045f, p1.Y, 1e-4);
            var up = q1.Rotate(Float3.Up);
            Assert.AreEqual(1f, up.Z, 1e-4);
        }
    }
}
