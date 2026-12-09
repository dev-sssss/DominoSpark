// Domino Spark: unlockable domino sets and board environments (meta progression).

using UnityEngine;

namespace DominoSpark.Meta
{
    public sealed class DominoSet
    {
        public string Id;
        public string Name;
        public int Price;
        public Color Body;
        public Color Pip;
        public Color PipGlow;      // emission on pips (black = none)
        public Color Edge;         // hub posts, starter base
        public Color Accent;       // starter domino, arrows, booster pad
        public Color Spark;        // spark trails and bursts
        public float Metallic;
        public float Smoothness;
        public float BodyGlow;     // emission strength of the body itself

        public static readonly DominoSet IvoryGold = new DominoSet
        {
            Id = "ivory_gold", Name = "Ivory & Gold", Price = 0,
            Body = new Color(0.96f, 0.93f, 0.86f), Pip = new Color(0.78f, 0.58f, 0.18f),
            PipGlow = new Color(0.25f, 0.17f, 0.02f), Edge = new Color(0.82f, 0.64f, 0.26f),
            Accent = new Color(1.0f, 0.42f, 0.29f), Spark = new Color(1.0f, 0.78f, 0.30f),
            Metallic = 0.05f, Smoothness = 0.72f, BodyGlow = 0f,
        };

        public static readonly DominoSet PastelWood = new DominoSet
        {
            Id = "pastel_wood", Name = "Pastel Wood", Price = 400,
            Body = new Color(0.98f, 0.80f, 0.78f), Pip = new Color(0.42f, 0.33f, 0.52f),
            PipGlow = Color.black, Edge = new Color(0.69f, 0.52f, 0.38f),
            Accent = new Color(0.45f, 0.78f, 0.69f), Spark = new Color(1.0f, 0.86f, 0.62f),
            Metallic = 0f, Smoothness = 0.35f, BodyGlow = 0f,
        };

        public static readonly DominoSet CyberpunkNeon = new DominoSet
        {
            Id = "cyber_neon", Name = "Cyberpunk Neon", Price = 1200,
            Body = new Color(0.07f, 0.07f, 0.12f), Pip = new Color(0.10f, 0.95f, 1.0f),
            PipGlow = new Color(0.10f, 2.6f, 3.0f), Edge = new Color(1.0f, 0.15f, 0.75f),
            Accent = new Color(1.0f, 0.18f, 0.72f), Spark = new Color(0.35f, 1.0f, 1.0f),
            Metallic = 0.6f, Smoothness = 0.9f, BodyGlow = 0f,
        };

        public static readonly DominoSet ObsidianLava = new DominoSet
        {
            Id = "obsidian_lava", Name = "Obsidian Lava", Price = 2500,
            Body = new Color(0.09f, 0.07f, 0.07f), Pip = new Color(1.0f, 0.38f, 0.06f),
            PipGlow = new Color(3.2f, 0.95f, 0.12f), Edge = new Color(0.55f, 0.12f, 0.04f),
            Accent = new Color(1.0f, 0.45f, 0.08f), Spark = new Color(1.0f, 0.52f, 0.12f),
            Metallic = 0.25f, Smoothness = 0.82f, BodyGlow = 0.04f,
        };

        public static readonly DominoSet[] All = { IvoryGold, PastelWood, CyberpunkNeon, ObsidianLava };

        public static DominoSet Find(string id)
        {
            foreach (var s in All) if (s.Id == id) return s;
            return IvoryGold;
        }
    }

    public sealed class BoardEnvironment
    {
        public string Id;
        public string Name;
        public int Price;
        public Color TileA;
        public Color TileB;
        public Color TileSide;
        public Color Slot;
        public Color SlotGlow;
        public Color TableCenter;
        public Color TableEdge;
        public Color Abyss;
        public Color Background;
        public Color Sun;
        public float SunIntensity;
        public Vector3 SunEuler;
        public Color AmbientSky;
        public Color AmbientEquator;
        public Color AmbientGround;
        public Color Crystal;
        public float Bloom;

        public static readonly BoardEnvironment GoldenTerrace = new BoardEnvironment
        {
            Id = "golden_terrace", Name = "Golden Terrace", Price = 0,
            TileA = new Color(0.36f, 0.66f, 0.62f), TileB = new Color(0.31f, 0.60f, 0.57f),
            TileSide = new Color(0.20f, 0.39f, 0.40f), Slot = new Color(0.17f, 0.27f, 0.31f),
            SlotGlow = new Color(1.0f, 0.82f, 0.35f),
            TableCenter = new Color(0.99f, 0.86f, 0.66f), TableEdge = new Color(0.86f, 0.52f, 0.42f),
            Abyss = new Color(0.10f, 0.08f, 0.16f), Background = new Color(0.86f, 0.52f, 0.42f),
            Sun = new Color(1.0f, 0.93f, 0.80f), SunIntensity = 1.25f, SunEuler = new Vector3(52f, -38f, 0f),
            AmbientSky = new Color(0.62f, 0.66f, 0.80f), AmbientEquator = new Color(0.62f, 0.52f, 0.50f),
            AmbientGround = new Color(0.30f, 0.24f, 0.22f), Crystal = new Color(0.36f, 0.75f, 1.0f), Bloom = 0.8f,
        };

        public static readonly BoardEnvironment ZenGarden = new BoardEnvironment
        {
            Id = "zen_garden", Name = "Zen Garden", Price = 600,
            TileA = new Color(0.86f, 0.83f, 0.74f), TileB = new Color(0.80f, 0.77f, 0.68f),
            TileSide = new Color(0.55f, 0.52f, 0.45f), Slot = new Color(0.36f, 0.42f, 0.33f),
            SlotGlow = new Color(0.55f, 0.95f, 0.55f),
            TableCenter = new Color(0.62f, 0.75f, 0.56f), TableEdge = new Color(0.28f, 0.42f, 0.30f),
            Abyss = new Color(0.07f, 0.10f, 0.08f), Background = new Color(0.28f, 0.42f, 0.30f),
            Sun = new Color(1.0f, 0.98f, 0.92f), SunIntensity = 1.15f, SunEuler = new Vector3(58f, -20f, 0f),
            AmbientSky = new Color(0.70f, 0.78f, 0.74f), AmbientEquator = new Color(0.55f, 0.60f, 0.52f),
            AmbientGround = new Color(0.25f, 0.28f, 0.22f), Crystal = new Color(0.55f, 1.0f, 0.70f), Bloom = 0.6f,
        };

        public static readonly BoardEnvironment NeonArcade = new BoardEnvironment
        {
            Id = "neon_arcade", Name = "Neon Arcade", Price = 1500,
            TileA = new Color(0.14f, 0.12f, 0.26f), TileB = new Color(0.11f, 0.10f, 0.22f),
            TileSide = new Color(0.40f, 0.12f, 0.55f), Slot = new Color(0.05f, 0.05f, 0.10f),
            SlotGlow = new Color(0.20f, 1.0f, 1.0f),
            TableCenter = new Color(0.16f, 0.07f, 0.28f), TableEdge = new Color(0.03f, 0.02f, 0.07f),
            Abyss = new Color(0.0f, 0.0f, 0.02f), Background = new Color(0.03f, 0.02f, 0.07f),
            Sun = new Color(0.75f, 0.70f, 1.0f), SunIntensity = 0.9f, SunEuler = new Vector3(60f, -30f, 0f),
            AmbientSky = new Color(0.30f, 0.20f, 0.55f), AmbientEquator = new Color(0.22f, 0.12f, 0.35f),
            AmbientGround = new Color(0.05f, 0.03f, 0.10f), Crystal = new Color(1.0f, 0.30f, 0.90f), Bloom = 1.4f,
        };

        public static readonly BoardEnvironment VolcanicForge = new BoardEnvironment
        {
            Id = "volcanic_forge", Name = "Volcanic Forge", Price = 3000,
            TileA = new Color(0.25f, 0.21f, 0.20f), TileB = new Color(0.21f, 0.18f, 0.17f),
            TileSide = new Color(0.12f, 0.09f, 0.08f), Slot = new Color(0.08f, 0.05f, 0.04f),
            SlotGlow = new Color(1.0f, 0.45f, 0.10f),
            TableCenter = new Color(0.45f, 0.14f, 0.05f), TableEdge = new Color(0.08f, 0.03f, 0.02f),
            Abyss = new Color(0.9f, 0.25f, 0.03f), Background = new Color(0.08f, 0.03f, 0.02f),
            Sun = new Color(1.0f, 0.70f, 0.50f), SunIntensity = 1.1f, SunEuler = new Vector3(48f, -50f, 0f),
            AmbientSky = new Color(0.45f, 0.25f, 0.20f), AmbientEquator = new Color(0.35f, 0.16f, 0.10f),
            AmbientGround = new Color(0.12f, 0.05f, 0.03f), Crystal = new Color(1.0f, 0.80f, 0.25f), Bloom = 1.1f,
        };

        public static readonly BoardEnvironment[] All = { GoldenTerrace, ZenGarden, NeonArcade, VolcanicForge };

        public static BoardEnvironment Find(string id)
        {
            foreach (var e in All) if (e.Id == id) return e;
            return GoldenTerrace;
        }
    }

    /// <summary>Gate/switch colours, indexed by Tile.Color.</summary>
    public static class GatePalette
    {
        public static readonly Color[] Colors =
        {
            new Color(1.0f, 0.30f, 0.30f),
            new Color(0.25f, 0.70f, 1.0f),
            new Color(0.75f, 1.0f, 0.25f),
            new Color(0.75f, 0.40f, 1.0f),
        };

        public static readonly string[] Names = { "Red", "Blue", "Lime", "Violet" };
    }
}
