// Domino Spark: ChainReactionEngine.
//
// Two halves that together make a cascade that never stalls:
//
//  1. Deterministic causal-graph propagation (Cascade Rules v1). Every tile is a
//     node; toppling a node schedules hits on the nodes its sides point at, after
//     a fixed delay in ticks. Events run in strict (tick, cell, code) order from
//     an integer priority queue, so the outcome is a pure function of the board.
//     The Python generator implements the same rules, and the tests compare an
//     FNV-1a hash of the event log on all 1,000 levels.
//
//  2. Rigid-body topple kinematics. The visual fall of each domino is the exact
//     solution of a rectangular block pivoting about its leading bottom edge under
//     gravity (RK4-integrated once into a lookup table), applied as a quaternion
//     about that edge. The motion is kinematic: there is no physics-engine contact
//     resolution that could jitter, miss a neighbour, or stop a cascade halfway.
//
// No UnityEngine references: this file compiles and is unit-tested outside Unity.

using System;
using System.Collections.Generic;

namespace DominoSpark.Simulation
{
    public enum CascadeEventKind : byte
    {
        Topple = 0,     // a domino-like tile fell (Dir = travel direction)
        Lit = 1,        // a firecracker's fuse was lit
        Detonate = 2,   // a firecracker exploded
        Shatter = 3,    // a crystal or stone broke (Dir = -1 when blasted)
        Blocked = 4,    // a wave hit a closed laser gate
        DeadEnd = 5,    // a wave hit a tile from a side it does not connect
        StoneBlock = 6, // a wave hit heavy stone
        Fizzle = 7,     // a wave ran onto empty floor, into a chasm or off the board
    }

    public enum FailureReason : byte
    {
        None = 0,
        GateBlocked = 1,
        DeadEnd = 2,
        StoneBlocked = 3,
        Fizzled = 4,
        Unreached = 5,
        TickLimit = 6,
    }

    public struct CascadeEvent
    {
        public int Tick;
        public int Cell;
        public CascadeEventKind Kind;
        public sbyte Dir;
        /// <summary>The cell whose fall caused this event (-1 for ignition and blasts' own shatter).</summary>
        public int Source;

        public bool ClearsTarget =>
            Kind == CascadeEventKind.Topple || Kind == CascadeEventKind.Detonate || Kind == CascadeEventKind.Shatter;

        public bool EndsWave =>
            Kind == CascadeEventKind.Blocked || Kind == CascadeEventKind.DeadEnd ||
            Kind == CascadeEventKind.StoneBlock || Kind == CascadeEventKind.Fizzle;

        public override string ToString() => $"t{Tick} c{Cell} {Kind} d{Dir} <-{Source}";
    }

    /// <summary>The complete, precomputed outcome of one ignition.</summary>
    public sealed class CascadeResult
    {
        public bool Success;
        public FailureReason Reason;
        public int FailCell = -1;
        public int Cleared;
        public int Targets;
        public int LastTick;
        public int CrownTick = -1;
        public bool TickLimit;
        public uint Hash;
        public readonly int[] SwitchTicks = new int[CascadeRules.GateColors];
        public readonly List<CascadeEvent> Events = new List<CascadeEvent>();
        /// <summary>The board's tiles with the placements applied (unfilled slots as empty).</summary>
        public Tile[] EffectiveTiles;

        /// <summary>Tick at which gates of <paramref name="color"/> are open, or CascadeRules.Never.</summary>
        public int GateOpenTick(int color)
        {
            int s = SwitchTicks[color];
            return s >= CascadeRules.Never ? CascadeRules.Never : s + CascadeRules.SwitchLatency;
        }

        public int FinalEventTick => Events.Count == 0 ? 0 : Events[Events.Count - 1].Tick;

        public int FirstTick(int cell, CascadeEventKind kind)
        {
            foreach (var e in Events)
                if (e.Cell == cell && e.Kind == kind) return e.Tick;
            return -1;
        }

        public double ClearRatio => Targets == 0 ? 1.0 : (double)Cleared / Targets;

        internal void Reset()
        {
            Success = false;
            Reason = FailureReason.None;
            FailCell = -1;
            Cleared = Targets = LastTick = 0;
            CrownTick = -1;
            TickLimit = false;
            Hash = 0;
            Events.Clear();
            for (int i = 0; i < SwitchTicks.Length; i++) SwitchTicks[i] = CascadeRules.Never;
            EffectiveTiles = null;
        }

        /// <summary>32-bit FNV-1a over (tick, cell, kind, dir + 1), identical to the generator.</summary>
        public static uint HashEvents(List<CascadeEvent> events)
        {
            unchecked
            {
                uint h = 2166136261u;
                foreach (var e in events)
                {
                    h = (h ^ (uint)e.Tick) * 16777619u;
                    h = (h ^ (uint)e.Cell) * 16777619u;
                    h = (h ^ (uint)e.Kind) * 16777619u;
                    h = (h ^ (uint)(e.Dir + 1)) * 16777619u;
                }
                return h;
            }
        }
    }

    /// <summary>
    /// Deterministic cascade simulator. Instances reuse their buffers, so keep one
    /// around (the solver runs thousands of simulations). Not thread-safe.
    /// </summary>
    public sealed class ChainReactionEngine
    {
        public const int NoSlotNeeded = -1;

        private const int Codes = 128; // low 4 bits: base code; bits 4-6: wave flags
        private const int CodeDetonate = 4;
        private const int CodeIgnite = 5;
        private const int CodeEdge = 8;

        private Tile[] tiles = new Tile[0];
        private byte[] cleared = new byte[0];
        private byte[] lit = new byte[0];
        private byte[] passes = new byte[0];
        private readonly IntMinHeap heap = new IntMinHeap(64);
        private readonly HashSet<int> queued = new HashSet<int>();
        private readonly Dictionary<int, int> sourceOf = new Dictionary<int, int>();

        /// <summary>Full simulation; unfilled slots behave as empty floor.</summary>
        public CascadeResult Simulate(Board board, Placement[] placements)
        {
            var result = new CascadeResult();
            Run(board, placements, false, result);
            return result;
        }

        /// <summary>Full simulation into a reusable result object.</summary>
        public void Simulate(Board board, Placement[] placements, CascadeResult into)
        {
            Run(board, placements, false, into);
        }

        /// <summary>
        /// Lazy simulation for the solver: unfilled slots are kept, and the run
        /// stops at the first hit on one, returning that slot's index. Returns
        /// <see cref="NoSlotNeeded"/> when the cascade completed.
        /// </summary>
        public int SimulateLazy(Board board, Placement[] placements, CascadeResult into)
        {
            return Run(board, placements, true, into);
        }

        private int Run(Board b, Placement[] placements, bool lazy, CascadeResult r)
        {
            int w = b.Width, h = b.Height, n = w * h;
            if (tiles.Length != n)
            {
                tiles = new Tile[n];
                cleared = new byte[n];
                lit = new byte[n];
                passes = new byte[n];
            }
            Array.Copy(b.Tiles, tiles, n);
            Array.Clear(cleared, 0, n);
            Array.Clear(lit, 0, n);
            Array.Clear(passes, 0, n);
            r.Reset();

            var slots = b.SlotCells;
            if (placements != null)
            {
                for (int si = 0; si < slots.Length && si < placements.Length; si++)
                {
                    if (!placements[si].IsSet) continue;
                    tiles[slots[si]] = new Tile(placements[si].Kind, placements[si].Mask);
                }
            }
            if (!lazy)
            {
                foreach (int c in slots)
                    if (tiles[c].Kind == TileKind.Slot) tiles[c] = new Tile(TileKind.Empty);
            }

            int stride = n * Codes;
            heap.Clear();
            queued.Clear();
            sourceOf.Clear();
            int first = b.StarterCell * Codes + CodeIgnite;
            heap.Push(first);
            queued.Add(first);
            var log = r.Events;

            while (heap.Count > 0)
            {
                int key = heap.Pop();
                int t = key / stride;
                int rem = key - t * stride;
                if (t > CascadeRules.MaxTick)
                {
                    r.TickLimit = true;
                    break;
                }
                int c = rem / Codes;
                int code = rem - c * Codes;
                int f = code >> 4;
                code &= 15;
                int src;
                if (!sourceOf.TryGetValue(key, out src)) src = -1;

                if (code < 4)
                {
                    int d = code;
                    var tile = tiles[c];
                    var k = tile.Kind;
                    // Overpass and turntable track their own passes.
                    if (k != TileKind.Overpass && k != TileKind.Turntable && (cleared[c] != 0 || lit[c] != 0)) continue;
                    if (k == TileKind.Slot)
                        return b.SlotIndexOf(c);
                    if (k == TileKind.Empty || k == TileKind.Void)
                    {
                        Log(log, t, c, CascadeEventKind.Fizzle, d, src);
                        continue;
                    }
                    int entry = Dirs.Opp[d];
                    switch (k)
                    {
                        case TileKind.Domino:
                        case TileKind.Switch:
                        case TileKind.Gate:
                        {
                            int m = tile.Mask;
                            if (((m >> entry) & 1) == 0)
                            {
                                Log(log, t, c, CascadeEventKind.DeadEnd, d, src);
                                break;
                            }
                            if (k == TileKind.Gate && r.SwitchTicks[tile.Color] + CascadeRules.SwitchLatency > t)
                            {
                                Log(log, t, c, CascadeEventKind.Blocked, d, src);
                                break;
                            }
                            cleared[c] = 1;
                            Log(log, t, c, CascadeEventKind.Topple, d, src);
                            if (k == TileKind.Switch && t < r.SwitchTicks[tile.Color])
                                r.SwitchTicks[tile.Color] = t;
                            EmitOuts(b, stride, t + CascadeRules.DominoDelay, c, m & ~(1 << entry), f);
                            break;
                        }
                        case TileKind.Capacitor:
                        case TileKind.Prism:
                        case TileKind.Overdrive:
                        case TileKind.Pulse:
                        {
                            int m = tile.Mask;
                            if (((m >> entry) & 1) == 0)
                            {
                                Log(log, t, c, CascadeEventKind.DeadEnd, d, src);
                                break;
                            }
                            cleared[c] = 1;
                            Log(log, t, c, CascadeEventKind.Topple, d, src);
                            int outs = m & ~(1 << entry);
                            if (k == TileKind.Capacitor)
                                EmitOuts(b, stride, t + CascadeRules.CapacitorDelay, c, outs, f);
                            else if (k == TileKind.Prism)
                                EmitOuts(b, stride, t + CascadeRules.DominoDelay, c, outs, (f & ~CascadeRules.FlagPolarity) | tile.Color);
                            else if (k == TileKind.Overdrive)
                                EmitOuts(b, stride, t + CascadeRules.DominoDelay, c, outs, f | CascadeRules.FlagOverdrive);
                            else
                            {
                                EmitOuts(b, stride, t + CascadeRules.DominoDelay, c, outs, f);
                                // Shockwave: the cells either side are pushed in the wave's direction.
                                int s0 = (d + 3) % 4, s1 = (d + 1) % 4;
                                for (int si = 0; si < 2; si++)
                                {
                                    int nb = b.Neighbor(c, si == 0 ? s0 : s1);
                                    if (nb < 0) continue;
                                    Push((t + CascadeRules.DominoDelay) * stride + nb * Codes + (f << 4) + d, c);
                                }
                            }
                            break;
                        }
                        case TileKind.Overpass:
                        {
                            int bit = 1 << (d & 1);
                            if ((passes[c] & bit) != 0) break;
                            passes[c] |= (byte)bit;
                            cleared[c] = 1;
                            Log(log, t, c, CascadeEventKind.Topple, d, src);
                            Emit(b, stride, t + CascadeRules.DominoDelay, c, d, 1, f);
                            break;
                        }
                        case TileKind.Turntable:
                        {
                            if (passes[c] >= 2) break;
                            int m = tile.Mask;
                            if (((m >> entry) & 1) == 0)
                            {
                                Log(log, t, c, CascadeEventKind.DeadEnd, d, src);
                                break;
                            }
                            passes[c]++;
                            cleared[c] = 1;
                            Log(log, t, c, CascadeEventKind.Topple, d, src);
                            Emit(b, stride, t + CascadeRules.DominoDelay, c, d, 1, f);
                            tiles[c] = new Tile(k, Dirs.RotateCW(m), tile.Color);
                            break;
                        }
                        case TileKind.Portal:
                        {
                            cleared[c] = 1;
                            Log(log, t, c, CascadeEventKind.Topple, d, src);
                            int p = -1;
                            for (int q = 0; q < n; q++)
                                if (q != c && tiles[q].Kind == TileKind.Portal && tiles[q].Color == tile.Color) { p = q; break; }
                            if (p >= 0 && cleared[p] == 0)
                            {
                                cleared[p] = 1;
                                int exit = Dirs.SingleDir(tiles[p].Mask);
                                Log(log, t, p, CascadeEventKind.Topple, exit, c);
                                Emit(b, stride, t + CascadeRules.WarpDelay, p, exit, 1, f);
                            }
                            break;
                        }
                        case TileKind.Cracked:
                            if ((f & CascadeRules.FlagOverdrive) != 0)
                            {
                                cleared[c] = 1;
                                Log(log, t, c, CascadeEventKind.Shatter, d, src);
                                Emit(b, stride, t + CascadeRules.DominoDelay, c, d, 1, f & ~CascadeRules.FlagOverdrive);
                            }
                            else
                            {
                                Log(log, t, c, CascadeEventKind.StoneBlock, d, src);
                            }
                            break;
                        case TileKind.Spring:
                        {
                            int launch = Dirs.SingleDir(tile.Mask);
                            if (d != launch)
                            {
                                Log(log, t, c, CascadeEventKind.DeadEnd, d, src);
                                break;
                            }
                            cleared[c] = 1;
                            Log(log, t, c, CascadeEventKind.Topple, d, src);
                            Emit(b, stride, t + CascadeRules.SpringDelay, c, launch, CascadeRules.SpringDist, f);
                            break;
                        }
                        case TileKind.Booster:
                        {
                            int launch = Dirs.SingleDir(tile.Mask);
                            if (d != launch)
                            {
                                Log(log, t, c, CascadeEventKind.DeadEnd, d, src);
                                break;
                            }
                            cleared[c] = 1;
                            Log(log, t, c, CascadeEventKind.Topple, d, src);
                            Emit(b, stride, t + CascadeRules.BoosterDelay, c, launch, 2, f);
                            break;
                        }
                        case TileKind.Firecracker:
                        {
                            lit[c] = 1;
                            Log(log, t, c, CascadeEventKind.Lit, d, src);
                            int k2 = (t + CascadeRules.FuseDelay) * stride + c * Codes + CodeDetonate;
                            if (queued.Add(k2))
                            {
                                heap.Push(k2);
                                sourceOf[k2] = c;
                            }
                            break;
                        }
                        case TileKind.Stone:
                            Log(log, t, c, CascadeEventKind.StoneBlock, d, src);
                            break;
                        case TileKind.Crystal:
                            if (tile.Color != 0 && tile.Color != (f & CascadeRules.FlagPolarity))
                            {
                                Log(log, t, c, CascadeEventKind.Blocked, d, src);
                                break;
                            }
                            cleared[c] = 1;
                            Log(log, t, c, CascadeEventKind.Shatter, d, src);
                            break;
                        case TileKind.Crown:
                            cleared[c] = 1;
                            Log(log, t, c, CascadeEventKind.Topple, d, src);
                            r.CrownTick = t;
                            break;
                        case TileKind.Starter:
                            cleared[c] = 1;
                            Log(log, t, c, CascadeEventKind.Topple, d, src);
                            break;
                    }
                }
                else if (code == CodeDetonate)
                {
                    cleared[c] = 1;
                    Log(log, t, c, CascadeEventKind.Detonate, -1, c);
                    int x0 = c % w, y0 = c / w;
                    for (int dy = -1; dy <= 1; dy++)
                    {
                        int yy = y0 + dy;
                        if (yy < 0 || yy >= h) continue;
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            if (dx == 0 && dy == 0) continue;
                            int xx = x0 + dx;
                            if (xx < 0 || xx >= w) continue;
                            int nb = yy * w + xx;
                            var nk = tiles[nb].Kind;
                            if ((nk == TileKind.Stone || nk == TileKind.Crystal || nk == TileKind.Cracked) && cleared[nb] == 0)
                            {
                                cleared[nb] = 1;
                                Log(log, t, nb, CascadeEventKind.Shatter, -1, c);
                            }
                        }
                    }
                    for (int o = 0; o < 4; o++)
                    {
                        int xx = x0 + Dirs.DX[o], yy = y0 + Dirs.DY[o];
                        if (xx < 0 || xx >= w || yy < 0 || yy >= h) continue;
                        int nb = yy * w + xx;
                        if (TileKinds.IsBlastInert(tiles[nb].Kind)) continue;
                        int k2 = (t + CascadeRules.BlastDelay) * stride + nb * Codes + o;
                        if (queued.Add(k2))
                        {
                            heap.Push(k2);
                            sourceOf[k2] = c;
                        }
                    }
                }
                else if (code == CodeIgnite)
                {
                    cleared[c] = 1;
                    int m = tiles[c].Mask;
                    Log(log, t, c, CascadeEventKind.Topple, Dirs.SingleDir(m), -1);
                    for (int o = 0; o < 4; o++)
                        if (((m >> o) & 1) != 0) Emit(b, stride, t + CascadeRules.DominoDelay, c, o, 1);
                }
                else
                {
                    Log(log, t, c, CascadeEventKind.Fizzle, code - CodeEdge, c);
                }
            }

            Finish(b, r);
            return NoSlotNeeded;
        }

        private void Emit(Board b, int stride, int t, int c, int d, int dist, int f = 0)
        {
            int w = b.Width;
            int x = c % w + Dirs.DX[d] * dist;
            int y = c / w + Dirs.DY[d] * dist;
            int key = (x >= 0 && x < w && y >= 0 && y < b.Height)
                ? t * stride + (y * w + x) * Codes + (f << 4) + d
                : t * stride + c * Codes + (f << 4) + CodeEdge + d;
            Push(key, c);
        }

        private void EmitOuts(Board b, int stride, int t, int c, int outs, int f)
        {
            for (int o = 0; o < 4; o++)
                if (((outs >> o) & 1) != 0) Emit(b, stride, t, c, o, 1, f);
        }

        private void Push(int key, int source)
        {
            if (queued.Add(key))
            {
                heap.Push(key);
                sourceOf[key] = source;
            }
        }

        private static void Log(List<CascadeEvent> log, int t, int c, CascadeEventKind kind, int d, int src)
        {
            log.Add(new CascadeEvent { Tick = t, Cell = c, Kind = kind, Dir = (sbyte)d, Source = src });
        }

        private void Finish(Board b, CascadeResult r)
        {
            int n = tiles.Length;
            int targets = 0, clearedCount = 0, firstUncleared = -1;
            for (int c = 0; c < n; c++)
            {
                if (!TileKinds.IsTarget(tiles[c].Kind)) continue;
                targets++;
                if (cleared[c] != 0) clearedCount++;
                else if (firstUncleared < 0) firstUncleared = c;
            }
            r.Targets = targets;
            r.Cleared = clearedCount;
            r.Success = clearedCount == targets && !r.TickLimit;
            int last = 0;
            foreach (var e in r.Events)
                if (e.ClearsTarget && e.Tick > last) last = e.Tick;
            r.LastTick = last;
            r.Hash = CascadeResult.HashEvents(r.Events);
            r.EffectiveTiles = (Tile[])tiles.Clone();

            if (r.Success) return;
            if (r.TickLimit)
            {
                r.Reason = FailureReason.TickLimit;
                r.FailCell = firstUncleared;
                return;
            }
            r.Reason = FailureReason.Unreached;
            r.FailCell = firstUncleared;
            foreach (var e in r.Events)
            {
                if (e.Kind == CascadeEventKind.Fizzle)
                {
                    r.Reason = FailureReason.Fizzled;
                    r.FailCell = e.Cell;
                    return;
                }
                if ((e.Kind == CascadeEventKind.Blocked || e.Kind == CascadeEventKind.DeadEnd ||
                     e.Kind == CascadeEventKind.StoneBlock) && cleared[e.Cell] == 0)
                {
                    r.Reason = e.Kind == CascadeEventKind.Blocked ? FailureReason.GateBlocked
                        : e.Kind == CascadeEventKind.DeadEnd ? FailureReason.DeadEnd
                        : FailureReason.StoneBlocked;
                    r.FailCell = e.Cell;
                    return;
                }
            }
        }

        /// <summary>Minimal binary min-heap of int keys.</summary>
        private sealed class IntMinHeap
        {
            private int[] data;
            public int Count { get; private set; }

            public IntMinHeap(int capacity) { data = new int[Math.Max(4, capacity)]; }

            public void Clear() { Count = 0; }

            public void Push(int v)
            {
                if (Count == data.Length) Array.Resize(ref data, data.Length * 2);
                int i = Count++;
                while (i > 0)
                {
                    int p = (i - 1) >> 1;
                    if (data[p] <= v) break;
                    data[i] = data[p];
                    i = p;
                }
                data[i] = v;
            }

            public int Pop()
            {
                int top = data[0];
                int last = data[--Count];
                int i = 0;
                while (true)
                {
                    int l = 2 * i + 1;
                    if (l >= Count) break;
                    int r = l + 1;
                    int m = (r < Count && data[r] < data[l]) ? r : l;
                    if (data[m] >= last) break;
                    data[i] = data[m];
                    i = m;
                }
                if (Count > 0) data[i] = last;
                return top;
            }
        }
    }

    // ------------------------------------------------------------------
    // Rigid-body topple kinematics
    // ------------------------------------------------------------------

    /// <summary>
    /// Angle-versus-time profile of a rigid rectangular domino toppling about its
    /// leading bottom edge: I_pivot * theta'' = m g (H/2 sin(theta) - T/2 cos(theta)),
    /// with I_pivot = m (H^2 + T^2) / 3, integrated with RK4 from the impact's
    /// angular velocity until it reaches the resting angle.
    /// </summary>
    public sealed class ToppleProfile
    {
        public readonly float Duration;
        public readonly float RestAngle;      // radians
        private readonly float[] samples;     // angle at uniform steps
        private readonly float step;

        private ToppleProfile(float[] samples, float step, float restAngle)
        {
            this.samples = samples;
            this.step = step;
            RestAngle = restAngle;
            Duration = (samples.Length - 1) * step;
        }

        /// <param name="heightM">Domino height in metres.</param>
        /// <param name="thicknessM">Domino thickness (along the fall) in metres.</param>
        /// <param name="restAngleDeg">Angle at which it lands on its neighbour or the floor.</param>
        /// <param name="impactOmega">Angular velocity imparted by the strike, rad/s.</param>
        /// <param name="timeScale">Stretches the physical time (1 = real scale).</param>
        public static ToppleProfile Simulate(double heightM, double thicknessM, double restAngleDeg,
            double impactOmega, double timeScale = 1.0, double gravity = 9.81)
        {
            const double dt = 1.0 / 4000.0;
            double hh = heightM, tt = thicknessM;
            double k = 3.0 * gravity / (2.0 * (hh * hh + tt * tt));
            double rest = restAngleDeg * Math.PI / 180.0;
            Func<double, double> accel = th => k * (hh * Math.Sin(th) - tt * Math.Cos(th));

            var list = new List<float> { 0f };
            double theta = 0, omega = Math.Max(impactOmega, 0.5);
            int guard = 0;
            while (theta < rest && guard++ < 40000)
            {
                double k1t = omega, k1w = accel(theta);
                double k2t = omega + 0.5 * dt * k1w, k2w = accel(theta + 0.5 * dt * k1t);
                double k3t = omega + 0.5 * dt * k2w, k3w = accel(theta + 0.5 * dt * k2t);
                double k4t = omega + dt * k3w, k4w = accel(theta + dt * k3t);
                theta += dt / 6.0 * (k1t + 2 * k2t + 2 * k3t + k4t);
                omega += dt / 6.0 * (k1w + 2 * k2w + 2 * k3w + k4w);
                if (omega < 0.5) omega = 0.5; // a struck domino never rocks back
                list.Add((float)Math.Min(theta, rest));
            }
            // Resample to ~240 entries for a compact table.
            int stride = Math.Max(1, list.Count / 240);
            var table = new List<float>();
            for (int i = 0; i < list.Count; i += stride) table.Add(list[i]);
            if (table[table.Count - 1] < (float)rest) table.Add((float)rest);
            return new ToppleProfile(table.ToArray(), (float)(dt * stride * timeScale), (float)rest);
        }

        /// <summary>Tilt angle in radians at time <paramref name="t"/> seconds after the strike.</summary>
        public float AngleAt(float t)
        {
            if (t <= 0f) return 0f;
            float f = t / step;
            int i = (int)f;
            if (i >= samples.Length - 1) return RestAngle;
            float a = samples[i], b = samples[i + 1];
            return a + (b - a) * (f - i);
        }
    }

    /// <summary>Engine-free 3-vector for kinematics.</summary>
    public struct Float3
    {
        public float X, Y, Z;
        public Float3(float x, float y, float z) { X = x; Y = y; Z = z; }
        public static readonly Float3 Up = new Float3(0, 1, 0);
        public static Float3 operator +(Float3 a, Float3 b) => new Float3(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static Float3 operator -(Float3 a, Float3 b) => new Float3(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static Float3 operator *(Float3 a, float s) => new Float3(a.X * s, a.Y * s, a.Z * s);
        public static float Dot(Float3 a, Float3 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
        public static Float3 Cross(Float3 a, Float3 b) =>
            new Float3(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);
        public float Length => (float)Math.Sqrt(X * X + Y * Y + Z * Z);
        public Float3 Normalized { get { float l = Length; return l > 1e-6f ? this * (1f / l) : this; } }
    }

    /// <summary>Engine-free unit quaternion (x, y, z, w) using Unity's conventions.</summary>
    public struct Quat
    {
        public float X, Y, Z, W;
        public Quat(float x, float y, float z, float w) { X = x; Y = y; Z = z; W = w; }
        public static readonly Quat Identity = new Quat(0, 0, 0, 1);

        public static Quat AxisAngle(Float3 axis, float radians)
        {
            var a = axis.Normalized;
            float s = (float)Math.Sin(radians * 0.5f);
            return new Quat(a.X * s, a.Y * s, a.Z * s, (float)Math.Cos(radians * 0.5f));
        }

        public static Quat operator *(Quat a, Quat b) => new Quat(
            a.W * b.X + a.X * b.W + a.Y * b.Z - a.Z * b.Y,
            a.W * b.Y - a.X * b.Z + a.Y * b.W + a.Z * b.X,
            a.W * b.Z + a.X * b.Y - a.Y * b.X + a.Z * b.W,
            a.W * b.W - a.X * b.X - a.Y * b.Y - a.Z * b.Z);

        public Float3 Rotate(Float3 v)
        {
            var u = new Float3(X, Y, Z);
            var t = Float3.Cross(u, v) * 2f;
            return v + t * W + Float3.Cross(u, t);
        }
    }

    /// <summary>
    /// Pose of a toppling domino: rotation by the profile angle about the leading
    /// bottom edge, expressed as a quaternion applied on top of the standing pose.
    /// </summary>
    public static class ToppleKinematics
    {
        /// <param name="basePos">Centre of the domino's footprint on the floor while standing.</param>
        /// <param name="standing">Standing rotation.</param>
        /// <param name="fallDir">Horizontal unit direction of the fall.</param>
        /// <param name="halfThickness">Half the domino's thickness along <paramref name="fallDir"/>.</param>
        /// <param name="angle">Tilt in radians (0 = upright).</param>
        public static void Evaluate(Float3 basePos, Quat standing, Float3 fallDir, float halfThickness,
            float angle, out Float3 position, out Quat rotation, Float3 centreOffset)
        {
            var pivot = basePos + fallDir * halfThickness;
            var axis = Float3.Cross(Float3.Up, fallDir);
            var q = Quat.AxisAngle(axis, angle);
            var centre = basePos + centreOffset;
            position = pivot + q.Rotate(centre - pivot);
            rotation = q * standing;
        }
    }
}
