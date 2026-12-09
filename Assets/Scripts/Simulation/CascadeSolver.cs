// Domino Spark: exhaustive tray-placement solver (port of solve() in
// Tools/generate_domino_levels.py).
//
// A placed piece that the wave never reaches cannot topple, so it breaks the
// 100% clear. The contents of a slot therefore only matter from the first
// moment the wave reaches it. The solver simulates, stops at the first unfilled
// slot that gets hit, and branches over the distinct pieces and rotations still
// in the tray. That is exactly equivalent to enumerating every full placement,
// but it only explores prefixes the cascade can actually reach.

using System;
using System.Collections.Generic;

namespace DominoSpark.Simulation
{
    public sealed class SolverReport
    {
        public readonly List<Placement[]> Solutions = new List<Placement[]>();
        public int Nodes;
        public bool Aborted;
        /// <summary>Failure leaves by reason (index = (int)FailureReason).</summary>
        public readonly int[] FailuresByReason = new int[8];
        /// <summary>Leaves where the cascade ended with some slot never reached.</summary>
        public int SlotUnreached;

        public bool IsUnique => !Aborted && Solutions.Count == 1;
        public int Failures(FailureReason r) => FailuresByReason[(int)r];
    }

    public sealed class CascadeSolver
    {
        private readonly ChainReactionEngine engine = new ChainReactionEngine();
        private readonly CascadeResult scratch = new CascadeResult();

        public int NodeCap = 60000;
        public int MaxSolutions = 2;

        public SolverReport Solve(Board board, IList<TrayPiece> tray)
        {
            var counts = new SortedDictionary<int, int>();
            foreach (var p in tray)
            {
                int key = p.ClassKey;
                counts.TryGetValue(key, out int n);
                counts[key] = n + 1;
            }
            var keys = new List<int>(counts.Keys);
            var options = new Dictionary<int, List<int>>();
            foreach (int key in keys) options[key] = Dirs.Rotations(key & 0xF);

            var report = new SolverReport();
            var assign = new Placement[board.SlotCells.Length];
            Dfs(board, assign, 0, counts, keys, options, report);
            return report;
        }

        private void Dfs(Board board, Placement[] assign, int assigned, SortedDictionary<int, int> counts,
            List<int> keys, Dictionary<int, List<int>> options, SolverReport report)
        {
            if (report.Aborted || report.Solutions.Count >= MaxSolutions) return;
            if (++report.Nodes > NodeCap)
            {
                report.Aborted = true;
                return;
            }
            int need = engine.SimulateLazy(board, assign, scratch);
            if (need != ChainReactionEngine.NoSlotNeeded)
            {
                foreach (int key in keys)
                {
                    if (counts[key] == 0) continue;
                    counts[key]--;
                    var kind = (TileKind)(key >> 4);
                    foreach (int m in options[key])
                    {
                        assign[need] = new Placement(kind, m);
                        Dfs(board, assign, assigned + 1, counts, keys, options, report);
                        if (report.Aborted || report.Solutions.Count >= MaxSolutions) break;
                    }
                    assign[need] = default(Placement);
                    counts[key]++;
                    if (report.Aborted || report.Solutions.Count >= MaxSolutions) return;
                }
                return;
            }
            if (assigned < assign.Length) report.SlotUnreached++;
            else if (scratch.TickLimit) report.FailuresByReason[(int)FailureReason.TickLimit]++;
            else if (scratch.Success) report.Solutions.Add((Placement[])assign.Clone());
            else report.FailuresByReason[(int)scratch.Reason]++;
        }

        /// <summary>
        /// Number of distinct full boards: every slot filled, each piece used at most
        /// as often as it appears in the tray, symmetric rotations counted once.
        /// </summary>
        public static long CountPlacements(int slots, IList<TrayPiece> tray)
        {
            var counts = new SortedDictionary<int, int>();
            foreach (var p in tray)
            {
                counts.TryGetValue(p.ClassKey, out int n);
                counts[p.ClassKey] = n + 1;
            }
            var dp = new long[slots + 1];
            dp[0] = 1;
            foreach (var kv in counts)
            {
                int rots = Dirs.Rotations(kv.Key & 0xF).Count;
                var next = new long[slots + 1];
                for (int k = 0; k <= slots; k++)
                {
                    if (dp[k] == 0) continue;
                    long pow = 1;
                    for (int u = 0; u <= kv.Value && k + u <= slots; u++)
                    {
                        next[k + u] += dp[k] * Binomial(k + u, u) * pow;
                        pow *= rots;
                    }
                }
                dp = next;
            }
            return dp[slots];
        }

        private static long Binomial(int n, int k)
        {
            long r = 1;
            for (int i = 1; i <= k; i++) r = r * (n - k + i) / i;
            return r;
        }
    }
}
