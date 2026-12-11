// Domino Spark: rules-v2 join tests. Every board mirrors a case in
// Tools/test_domino_joins.py so the runtime and the generator agree.

using System.Linq;
using DominoSpark.Simulation;
using NUnit.Framework;

namespace DominoSpark.Tests
{
    public class JoinMechanicsTests
    {
        private const int N = 0, E = 1, S = 2, W = 3;
        private const int NS = 5, EW = 10;
        private static int Bits(params int[] dirs) => dirs.Aggregate(0, (m, d) => m | (1 << d));

        private static Board Make(int w, int h, params (int x, int y, TileKind k, int m, int c)[] cells)
        {
            var tiles = new Tile[w * h];
            foreach (var c in cells) tiles[c.y * w + c.x] = new Tile(c.k, c.m, c.c);
            return new Board(w, h, tiles);
        }

        /// <summary>Starter at (0,0) heading north, crown at the top, dominoes elsewhere.</summary>
        private static Board Column(int h, params (int y, TileKind k, int m, int c)[] mid)
        {
            var tiles = new Tile[h];
            tiles[0] = new Tile(TileKind.Starter, Bits(N));
            tiles[h - 1] = new Tile(TileKind.Crown);
            for (int y = 1; y < h - 1; y++) tiles[y] = new Tile(TileKind.Domino, NS);
            foreach (var m in mid) tiles[m.y] = new Tile(m.k, m.m, m.c);
            return new Board(1, h, tiles);
        }

        private static CascadeResult Run(Board b) => new ChainReactionEngine().Simulate(b, null);

        private static int Topples(CascadeResult r, int cell) =>
            r.Events.Count(e => e.Cell == cell && e.Kind == CascadeEventKind.Topple);

        [Test]
        public void SpringJumpsThreeCells()
        {
            var r = Run(Column(6, (1, TileKind.Spring, Bits(N), 0), (2, TileKind.Void, 0, 0), (3, TileKind.Void, 0, 0)));
            Assert.IsTrue(r.Success);
            Assert.AreEqual(1 + CascadeRules.SpringDelay + 1, r.CrownTick);
            Assert.IsFalse(Run(Column(6, (1, TileKind.Spring, Bits(S), 0), (2, TileKind.Void, 0, 0), (3, TileKind.Void, 0, 0))).Success);
        }

        [Test]
        public void CapacitorDelaysTheDischarge()
        {
            var r = Run(Column(4, (1, TileKind.Capacitor, NS, 0)));
            Assert.IsTrue(r.Success);
            Assert.AreEqual(1 + CascadeRules.CapacitorDelay + 1, r.CrownTick);
        }

        private static Board Loop(TileKind centre, int mask) => Make(3, 3,
            (1, 0, TileKind.Starter, Bits(N), 0), (1, 1, centre, mask, 0),
            (1, 2, TileKind.Domino, Bits(S, E), 0), (2, 2, TileKind.Domino, Bits(W, S), 0),
            (2, 1, TileKind.Domino, Bits(N, W), 0), (0, 1, TileKind.Crown, 0, 0));

        [Test]
        public void OverpassLetsTwoWavesCross()
        {
            var r = Run(Loop(TileKind.Overpass, 0xF));
            Assert.IsTrue(r.Success);
            Assert.AreEqual(2, Topples(r, 4));
            Assert.IsFalse(Run(Loop(TileKind.Domino, NS)).Success);
        }

        [Test]
        public void TurntableAllowsTwoPerpendicularPasses()
        {
            var r = Run(Loop(TileKind.Turntable, NS));
            Assert.IsTrue(r.Success);
            Assert.AreEqual(2, Topples(r, 4));
            Assert.IsFalse(Run(Loop(TileKind.Turntable, EW)).Success);
        }

        [Test]
        public void PortalPairTeleportsToThePartnerExit()
        {
            var b = Make(4, 5, (0, 0, TileKind.Starter, Bits(E), 0), (1, 0, TileKind.Portal, Bits(E), 1),
                (2, 0, TileKind.Void, 0, 0), (3, 2, TileKind.Portal, Bits(N), 1),
                (3, 3, TileKind.Domino, NS, 0), (3, 4, TileKind.Crown, 0, 0));
            var r = Run(b);
            Assert.IsTrue(r.Success);
            Assert.AreEqual(1 + CascadeRules.WarpDelay + 1, r.CrownTick);
        }

        [Test]
        public void PrismPolarityUnlocksTheMatchingCrystal()
        {
            Assert.IsTrue(Run(Column(4, (1, TileKind.Prism, NS, 2), (3, TileKind.Crystal, 0, 2))).Success);
            Assert.IsFalse(Run(Column(4, (1, TileKind.Prism, NS, 1), (3, TileKind.Crystal, 0, 2))).Success);
            Assert.AreEqual(FailureReason.GateBlocked, Run(Column(4, (3, TileKind.Crystal, 0, 2))).Reason);
        }

        [Test]
        public void OverdriveSmashesOneCrackedStone()
        {
            Assert.IsTrue(Run(Column(5, (1, TileKind.Overdrive, NS, 0), (2, TileKind.Cracked, 0, 0))).Success);
            Assert.IsFalse(Run(Column(5, (2, TileKind.Cracked, 0, 0))).Success);
            Assert.IsFalse(Run(Column(6, (1, TileKind.Overdrive, NS, 0), (2, TileKind.Cracked, 0, 0), (3, TileKind.Cracked, 0, 0))).Success);
        }

        [Test]
        public void PulseTopplesTheParallelLines()
        {
            (int, int, TileKind, int, int)[] Cells(TileKind centre) => new[]
            {
                (1, 0, TileKind.Starter, Bits(N), 0), (1, 1, centre, NS, 0), (1, 2, TileKind.Crown, 0, 0),
                (0, 1, TileKind.Domino, NS, 0), (0, 2, TileKind.Domino, Bits(S), 0),
                (2, 1, TileKind.Domino, NS, 0), (2, 2, TileKind.Domino, Bits(S), 0),
            };
            Assert.IsTrue(Run(Make(3, 3, Cells(TileKind.Pulse))).Success);
            Assert.IsFalse(Run(Make(3, 3, Cells(TileKind.Domino))).Success);
        }

        [Test]
        public void VersionOneLevelFilesStillLoad()
        {
            const string v1 = "{\"format\":\"domino-spark-levels\",\"version\":1,\"seed\":1,\"rules\":{\"version\":1,\"dominoDelay\":1," +
                              "\"boosterDelay\":2,\"fuseDelay\":3,\"blastDelay\":1,\"switchLatency\":1,\"maxTick\":400},\"levels\":[]}";
            var cat = LevelCatalog.Parse(v1);
            Assert.IsTrue(cat.RulesMatchEngine(out string mismatch), mismatch);
        }

        [Test]
        public void NewTileCodesRoundTrip()
        {
            foreach (TileKind k in new[] { TileKind.Spring, TileKind.Overpass, TileKind.Capacitor, TileKind.Portal,
                         TileKind.Prism, TileKind.Overdrive, TileKind.Cracked, TileKind.Pulse, TileKind.Turntable })
                Assert.AreEqual(k, TileKinds.FromChar(TileKinds.ToChar(k)));
        }
    }
}
