// Domino Spark: board data model shared by the simulation, the solver and the game.
// Engine-free (no UnityEngine references) so it compiles and tests outside Unity.
// Numeric values of the enums match Tools/generate_domino_levels.py exactly.

using System;
using System.Collections.Generic;

namespace DominoSpark.Simulation
{
    /// <summary>Grid directions. North is +y (away from the camera), East is +x.</summary>
    public enum Dir : sbyte { None = -1, N = 0, E = 1, S = 2, W = 3 }

    public static class Dirs
    {
        public static readonly int[] DX = { 0, 1, 0, -1 };
        public static readonly int[] DY = { 1, 0, -1, 0 };
        public static readonly int[] Opp = { 2, 3, 0, 1 };

        public static int Bit(int dir) => 1 << dir;

        /// <summary>Rotates a 4-bit side mask clockwise (N to E to S to W) <paramref name="times"/> quarter turns.</summary>
        public static int RotateCW(int mask, int times = 1)
        {
            times = ((times % 4) + 4) % 4;
            for (int i = 0; i < times; i++)
                mask = ((mask << 1) | (mask >> 3)) & 0xF;
            return mask;
        }

        /// <summary>Distinct rotations of a mask, clockwise, starting with the mask itself.</summary>
        public static List<int> Rotations(int mask)
        {
            var list = new List<int>(4);
            for (int r = 0; r < 4; r++)
            {
                int m = RotateCW(mask, r);
                if (!list.Contains(m)) list.Add(m);
            }
            return list;
        }

        public static int Canonical(int mask)
        {
            int best = mask;
            for (int r = 1; r < 4; r++) best = Math.Min(best, RotateCW(mask, r));
            return best;
        }

        /// <summary>Index of the lowest set bit, the direction of a one-bit mask (-1 for 0).</summary>
        public static int SingleDir(int mask)
        {
            for (int d = 0; d < 4; d++)
                if (((mask >> d) & 1) != 0) return d;
            return -1;
        }

        public static int PopCount(int mask)
        {
            int n = 0;
            for (int d = 0; d < 4; d++) n += (mask >> d) & 1;
            return n;
        }

        public static bool Has(int mask, int dir) => ((mask >> dir) & 1) != 0;
    }

    public enum TileKind : byte
    {
        Empty = 0,
        Void = 1,        // chasm: no floor
        Starter = 2,     // tipped by IGNITE, one output side
        Domino = 3,      // straight / corner / T-split / cross, by mask
        Booster = 4,     // jump booster: launches across a 1-tile chasm
        Switch = 5,      // coloured switch pad: retracts matching gates
        Gate = 6,        // laser gate over a domino run
        Firecracker = 7, // fuse + 3x3 blast, relays the blast to its 4 neighbours
        Stone = 8,       // heavy stone: only a blast clears it
        Crystal = 9,     // objective crystal: shatters when struck
        Crown = 10,      // the golden crown domino: the cascade's finale
        Slot = 11,       // empty bridge slot for a tray piece
        // Rules v2 joins (level format version 2)
        Spring = 12,     // spring ramp: launches the wave 3 cells forward
        Overpass = 13,   // crossover: two perpendicular waves pass independently
        Capacitor = 14,  // delay: absorbs the wave and discharges 9 ticks later
        Portal = 15,     // warp pad: paired by Color, the partner fires its exit side
        Prism = 16,      // sets the wave polarity to Color (1 cyan, 2 coral, 3 magenta)
        Overdrive = 17,  // charges the wave so it smashes one cracked stone
        Cracked = 18,    // cracked stone: only an overdrive wave or a blast clears it
        Pulse = 19,      // shockwave: also shoves the parallel lines left and right
        Turntable = 20,  // dual-phase: passes straight, turns 90 degrees, passes again
    }

    public static class TileKinds
    {
        public const string Codes = "._SDBWGFXCK?JOYPRVQUT";

        public static char ToChar(TileKind k) => Codes[(int)k];

        public static TileKind FromChar(char c)
        {
            int i = Codes.IndexOf(c);
            if (i < 0) throw new FormatException("Unknown tile code '" + c + "'");
            return (TileKind)i;
        }

        /// <summary>Tiles that must topple, shatter or detonate for a 100% clear.</summary>
        public static bool IsTarget(TileKind k)
        {
            switch (k)
            {
                case TileKind.Starter:
                case TileKind.Domino:
                case TileKind.Booster:
                case TileKind.Switch:
                case TileKind.Gate:
                case TileKind.Firecracker:
                case TileKind.Stone:
                case TileKind.Crystal:
                case TileKind.Crown:
                case TileKind.Spring:
                case TileKind.Overpass:
                case TileKind.Capacitor:
                case TileKind.Portal:
                case TileKind.Prism:
                case TileKind.Overdrive:
                case TileKind.Cracked:
                case TileKind.Pulse:
                case TileKind.Turntable:
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>Kinds that ignore a firecracker's relay push.</summary>
        public static bool IsBlastInert(TileKind k) =>
            k == TileKind.Empty || k == TileKind.Void || k == TileKind.Stone || k == TileKind.Crystal ||
            k == TileKind.Cracked;

        /// <summary>Joins that pass the wave through their side mask like a domino.</summary>
        public static bool IsMaskJoin(TileKind k) =>
            k == TileKind.Capacitor || k == TileKind.Prism || k == TileKind.Overdrive || k == TileKind.Pulse;
    }

    [Serializable]
    public struct Tile : IEquatable<Tile>
    {
        public TileKind Kind;
        public byte Mask;
        public byte Color;

        public Tile(TileKind kind, int mask = 0, int color = 0)
        {
            Kind = kind;
            Mask = (byte)mask;
            Color = (byte)color;
        }

        public bool Equals(Tile o) => Kind == o.Kind && Mask == o.Mask && Color == o.Color;
        public override bool Equals(object obj) => obj is Tile t && Equals(t);
        public override int GetHashCode() => ((int)Kind << 16) | (Mask << 8) | Color;
        public override string ToString() => TileKinds.ToChar(Kind) + Mask.ToString("X") + Color;
    }

    public enum PieceShape { Cap, Straight, Corner, TSplit, Cross, Booster, Firecracker }

    /// <summary>A bridge piece in the tray (or placed into a slot).</summary>
    [Serializable]
    public struct TrayPiece : IEquatable<TrayPiece>
    {
        public TileKind Kind;
        public byte Mask;

        public TrayPiece(TileKind kind, int mask)
        {
            Kind = kind;
            Mask = (byte)mask;
        }

        public PieceShape Shape
        {
            get
            {
                if (Kind == TileKind.Booster) return PieceShape.Booster;
                if (Kind == TileKind.Firecracker) return PieceShape.Firecracker;
                switch (Dirs.PopCount(Mask))
                {
                    case 1: return PieceShape.Cap;
                    case 2: return (Mask == 5 || Mask == 10) ? PieceShape.Straight : PieceShape.Corner;
                    case 3: return PieceShape.TSplit;
                    default: return PieceShape.Cross;
                }
            }
        }

        /// <summary>Pieces with equal class keys are interchangeable up to rotation.</summary>
        public int ClassKey => ((int)Kind << 4) | Dirs.Canonical(Mask);

        public bool IsRotatable => Dirs.Rotations(Mask).Count > 1;

        public TrayPiece Rotated(int times = 1) => new TrayPiece(Kind, Dirs.RotateCW(Mask, times));

        public Tile ToTile() => new Tile(Kind, Mask);

        public bool Equals(TrayPiece o) => Kind == o.Kind && Mask == o.Mask;
        public override bool Equals(object obj) => obj is TrayPiece p && Equals(p);
        public override int GetHashCode() => ((int)Kind << 8) | Mask;
        public override string ToString() => TileKinds.ToChar(Kind) + Mask.ToString("X");
    }

    [Serializable]
    public struct SolutionStep
    {
        public int Slot;
        public int Tray;
        public int Mask;
    }

    [Serializable]
    public struct GateInfo
    {
        public int Color;
        public int SwitchTick;
        public int GateTick;
        public int Slack;
    }

    [Serializable]
    public sealed class LevelExpectation
    {
        public int Targets;
        public int LastTick;
        public int CrownTick;
        public int Events;
        public uint Hash;
    }

    /// <summary>Timing constants of Cascade Rules v1. Must match the generator.</summary>
    public static class CascadeRules
    {
        public const int Version = 2;
        public const int DominoDelay = 1;
        public const int BoosterDelay = 2;
        public const int FuseDelay = 3;
        public const int BlastDelay = 1;
        public const int SwitchLatency = 1;
        public const int MaxTick = 400;
        public const int SpringDelay = 2;
        public const int SpringDist = 3;
        public const int CapacitorDelay = 9;
        public const int WarpDelay = 1;
        public const int FlagPolarity = 3;
        public const int FlagOverdrive = 4;
        public const int GateColors = 4;
        public const int Never = 1 << 30;
    }

    /// <summary>A static board: tiles (with empty slots) plus derived lookups.</summary>
    public sealed class Board
    {
        public readonly int Width;
        public readonly int Height;
        public readonly Tile[] Tiles;
        public readonly int[] SlotCells;
        public readonly int StarterCell;
        private readonly int[] slotIndexOfCell;

        public Board(int width, int height, Tile[] tiles)
        {
            if (tiles == null || tiles.Length != width * height)
                throw new ArgumentException("tile array does not match board size");
            Width = width;
            Height = height;
            Tiles = tiles;
            slotIndexOfCell = new int[tiles.Length];
            var slots = new List<int>();
            int starter = -1;
            for (int c = 0; c < tiles.Length; c++)
            {
                slotIndexOfCell[c] = -1;
                if (tiles[c].Kind == TileKind.Slot)
                {
                    slotIndexOfCell[c] = slots.Count;
                    slots.Add(c);
                }
                else if (tiles[c].Kind == TileKind.Starter && starter < 0)
                {
                    starter = c;
                }
            }
            if (starter < 0) throw new ArgumentException("board has no starter domino");
            SlotCells = slots.ToArray();
            StarterCell = starter;
        }

        public int CellCount => Tiles.Length;
        public int Cell(int x, int y) => y * Width + x;
        public int X(int cell) => cell % Width;
        public int Y(int cell) => cell / Width;
        public bool InBounds(int x, int y) => x >= 0 && x < Width && y >= 0 && y < Height;
        public int SlotIndexOf(int cell) => slotIndexOfCell[cell];

        /// <summary>The cell <paramref name="dist"/> steps from <paramref name="cell"/> in <paramref name="dir"/>, or -1 off-board.</summary>
        public int Neighbor(int cell, int dir, int dist = 1)
        {
            int x = cell % Width + Dirs.DX[dir] * dist;
            int y = cell / Width + Dirs.DY[dir] * dist;
            return InBounds(x, y) ? y * Width + x : -1;
        }

        public static Board FromRows(int width, int height, IList<string> rows)
        {
            if (rows.Count != height) throw new FormatException("expected " + height + " rows");
            var tiles = new Tile[width * height];
            for (int y = 0; y < height; y++)
            {
                string row = rows[y];
                if (row.Length != width * 3) throw new FormatException("row " + y + " has bad length");
                for (int x = 0; x < width; x++)
                {
                    var kind = TileKinds.FromChar(row[3 * x]);
                    int mask = Convert.ToInt32(row[3 * x + 1].ToString(), 16);
                    int color = row[3 * x + 2] - '0';
                    tiles[y * width + x] = new Tile(kind, mask, color);
                }
            }
            return new Board(width, height, tiles);
        }

        public string[] ToRows()
        {
            var rows = new string[Height];
            var sb = new System.Text.StringBuilder(Width * 3);
            for (int y = 0; y < Height; y++)
            {
                sb.Length = 0;
                for (int x = 0; x < Width; x++) sb.Append(Tiles[y * Width + x].ToString());
                rows[y] = sb.ToString();
            }
            return rows;
        }
    }

    /// <summary>One puzzle from domino_levels.json.</summary>
    public sealed class LevelDefinition
    {
        public int Id;
        public int Difficulty;
        public Board Board;
        public TrayPiece[] Tray;
        public SolutionStep[] Solution;
        public int Branches;
        public int Boosters;
        public int Firecrackers;
        public GateInfo[] Gates;
        public bool FuseRace;
        public LevelExpectation Expect;
        public long Placements;
        public int SolverNodes;

        public int Width => Board.Width;
        public int Height => Board.Height;
        public int SlotCount => Board.SlotCells.Length;
        public bool IsMultiBranch => Branches > 1;

        /// <summary>The verified placement as a per-slot array.</summary>
        public Placement[] SolutionPlacements()
        {
            var p = new Placement[SlotCount];
            foreach (var step in Solution)
                p[step.Slot] = new Placement(Tray[step.Tray].Kind, step.Mask);
            return p;
        }
    }

    /// <summary>The contents of one slot. Default value = empty.</summary>
    public struct Placement
    {
        public TileKind Kind;
        public byte Mask;
        public bool IsSet;

        public Placement(TileKind kind, int mask)
        {
            Kind = kind;
            Mask = (byte)mask;
            IsSet = true;
        }

        public static Placement From(TrayPiece piece) => new Placement(piece.Kind, piece.Mask);
        public override string ToString() => IsSet ? TileKinds.ToChar(Kind) + Mask.ToString("X") : "--";
    }
}
