// Domino Spark: data-driven visual themes. A theme is a JSON document (schema in
// _design_spec/THEME_SCHEMA.md) that recolours the board, tiles, dominoes, joins,
// pedestals, background, lighting, particles, post-processing and the whole UI.
// Built-in themes ship as TextAssets in Resources/Themes; downloaded themes go
// through the same ThemeLibrary.Register(json) path, so new themes need no update.

using System;
using System.Collections.Generic;
using UnityEngine;

namespace DominoSpark.Meta
{
    [Serializable]
    public sealed class ThemePalette
    {
        // Board and backdrop
        public string backgroundTop = "#F4CFA8";
        public string backgroundBottom = "#E6B587";
        public string frame = "#C87A5A";
        public string tileA = "#66B8AA";
        public string tileB = "#4FA194";
        public string tileSide = "#2F6B63";
        public string slot = "#2B4550";
        public string slotGlow = "#FFD15A";
        public string abyss = "#1A1428";
        // Dominoes
        public string dominoBody = "#F7F0DF";
        public string dominoPip = "#C8952E";
        public string dominoPipGlow = "#3F2B05";
        public string dominoEdge = "#D2A443";
        // Joins, emitters and goals
        public string joinMetal = "#E8B545";
        public string joinAccent = "#38D6FF";
        public string emitterA = "#38D6FF";
        public string emitterB = "#FF5E5B";
        public string goal = "#FF4D4D";
        public string polarityCyan = "#38D6FF";
        public string polarityCoral = "#FF5E5B";
        public string polarityMagenta = "#E040FB";
        // UI
        public string uiInk = "#2B2240";
        public string uiInkSoft = "#3D325A";
        public string uiCream = "#FFF3DC";
        public string uiPrimary = "#FF6B4A";
        public string uiGold = "#FFC93C";
        public string uiSuccess = "#5CC8A1";
        public string uiInfo = "#5BA8F5";
        public string uiShop = "#7A5CC8";
        public string uiMuted = "#B9B2A6";
        // FX
        public string spark = "#FFC74D";
        public string confetti = "#FF6B4A";
        // Lighting
        public string sun = "#FFEDCC";
        public string ambientSky = "#9EA8CC";
        public string ambientEquator = "#9E8580";
        public string ambientGround = "#4D3D38";
    }

    [Serializable]
    public sealed class ThemeMaterial
    {
        public float dominoMetallic = 0.05f;
        public float dominoSmoothness = 0.72f;
        public float dominoEmission;
        public float tileSmoothness = 0.35f;
        public float joinMetallic = 1f;
        public float joinSmoothness = 0.86f;
        public float joinEmission = 0.35f;
        /// <summary>0 = opaque, 1 = fully see-through (glass joins and tiles).</summary>
        public float transparency;
        public float rimGlow;
        public float sunIntensity = 1.25f;
        public float sunPitch = 52f;
        public float sunYaw = -38f;
    }

    /// <summary>Choices from the built-in procedural presets.</summary>
    [Serializable]
    public sealed class ThemeStyle
    {
        public string pipStyle = "recessed_gold";   // recessed_gold | neon_dot | etched_glass
        public string tileBevel = "soft";           // soft | sharp | glass
        public string joinLook = "candy_gold";      // candy_gold | neon_tube | chrome_glass
        public string pillShape = "rounded";        // rounded | capsule | squircle
    }

    [Serializable]
    public sealed class ThemePost
    {
        public float bloom = 0.8f;
        public float bloomThreshold = 0.9f;
        public float vignette = 0.18f;
        public float saturation;
        public float contrast;
    }

    [Serializable]
    public sealed class ThemeTexture
    {
        /// <summary>Which procedural texture this replaces, e.g. "domino_face" or "background".</summary>
        public string slot;
        public string url;
        public string sha256;
    }

    [Serializable]
    public sealed class ThemeDefinition
    {
        public const int SchemaVersion = 1;

        public int schema = SchemaVersion;
        public string id;
        public string name;
        public int version = 1;
        /// <summary>Price in coins; 0 = free.</summary>
        public int price;
        public ThemePalette palette = new ThemePalette();
        public ThemeMaterial material = new ThemeMaterial();
        public ThemeStyle style = new ThemeStyle();
        public ThemePost post = new ThemePost();
        public string[] particleColors = new string[0];
        public ThemeTexture[] textures = new ThemeTexture[0];

        /// <summary>Optional downloaded backdrop (texture slot "background"); never serialized.</summary>
        [NonSerialized] public Texture2D BackgroundTexture;
        /// <summary>True for themes downloaded over the air.</summary>
        [NonSerialized] public bool IsRemote;

        public bool IsFree => price <= 0;

        public static Color Hex(string hex, Color fallback)
        {
            if (!string.IsNullOrEmpty(hex) && ColorUtility.TryParseHtmlString(hex, out var c)) return c;
            return fallback;
        }

        public Color C(string hex) => Hex(hex, Color.magenta);

        public static ThemeDefinition FromJson(string json)
        {
            var t = JsonUtility.FromJson<ThemeDefinition>(json);
            if (t == null || string.IsNullOrEmpty(t.id)) throw new FormatException("theme has no id");
            if (t.schema > SchemaVersion) throw new FormatException($"theme schema {t.schema} is newer than this app ({SchemaVersion})");
            t.palette ??= new ThemePalette();
            t.material ??= new ThemeMaterial();
            t.style ??= new ThemeStyle();
            t.post ??= new ThemePost();
            t.particleColors ??= new string[0];
            t.textures ??= new ThemeTexture[0];
            if (string.IsNullOrEmpty(t.name)) t.name = t.id;
            return t;
        }

        public string ToJson() => JsonUtility.ToJson(this, true);

        /// <summary>The domino skin described by this theme.</summary>
        public DominoSet ToDominoSet()
        {
            var p = palette;
            var m = material;
            // Pip style preset: neon dots glow hard, etched glass pips are a soft tint of the body.
            var pip = C(p.dominoPip);
            var pipGlow = C(p.dominoPipGlow) * (1f + m.dominoEmission * 3f);
            if (style.pipStyle == "neon_dot") pipGlow = pip * 2.2f;
            else if (style.pipStyle == "etched_glass") { pip = Color.Lerp(C(p.dominoBody), pip, 0.55f); pipGlow = Color.black; }
            return new DominoSet
            {
                Id = id, Name = name, Price = price,
                Body = C(p.dominoBody), Pip = pip, PipGlow = pipGlow,
                Edge = C(p.dominoEdge), Accent = C(p.emitterB), Spark = C(p.spark),
                Metallic = m.dominoMetallic, Smoothness = m.dominoSmoothness, BodyGlow = m.dominoEmission,
            };
        }

        /// <summary>The board environment (tiles, backdrop, lighting) described by this theme.</summary>
        public BoardEnvironment ToEnvironment()
        {
            var p = palette;
            var m = material;
            return new BoardEnvironment
            {
                Id = id, Name = name, Price = price,
                TileA = C(p.tileA), TileB = C(p.tileB), TileSide = C(p.tileSide), Slot = C(p.slot), SlotGlow = C(p.slotGlow),
                TableCenter = C(p.backgroundTop), TableEdge = C(p.backgroundBottom), Abyss = C(p.abyss),
                Background = C(p.backgroundBottom), Sun = C(p.sun), SunIntensity = m.sunIntensity,
                SunEuler = new Vector3(m.sunPitch, m.sunYaw, 0f),
                AmbientSky = C(p.ambientSky), AmbientEquator = C(p.ambientEquator), AmbientGround = C(p.ambientGround),
                Crystal = C(p.goal), Bloom = post.bloom,
            };
        }

        public Color[] PolarityColors => new[] { C(palette.dominoBody), C(palette.polarityCyan), C(palette.polarityCoral), C(palette.polarityMagenta) };
    }

    /// <summary>
    /// Every theme the app knows: built-ins from Resources/Themes plus any registered
    /// at runtime (downloaded themes, phase 2). Lookups never fail: unknown ids fall
    /// back to the default Juicy Toybox theme.
    /// </summary>
    public static class ThemeLibrary
    {
        public const string DefaultId = "juicy_toybox";

        /// <summary>
        /// Juicy Toybox only (Dec 2026): the other built-in themes and downloaded themes are not
        /// offered until their kit models are ready. Saved progress that points at another theme
        /// falls back to Juicy Toybox. Set to false to bring every theme back.
        /// </summary>
        public const bool JuicyOnly = true;
        public const string ResourceFolder = "Themes";

        private static readonly List<ThemeDefinition> themes = new List<ThemeDefinition>();
        private static readonly HashSet<string> builtIn = new HashSet<string>();
        private static bool loaded;

        public static ThemeDefinition Active { get; private set; }
        public static event Action<ThemeDefinition> ActiveChanged;

        public static IReadOnlyList<ThemeDefinition> All
        {
            get { EnsureLoaded(); return themes; }
        }

        public static void EnsureLoaded()
        {
            if (loaded) return;
            loaded = true;
            foreach (var asset in Resources.LoadAll<TextAsset>(ResourceFolder))
            {
                if (JuicyOnly && asset.name != DefaultId) continue;
                try { Register(asset.text); }
                catch (Exception e) { Debug.LogWarning($"Domino Spark: skipping theme '{asset.name}': {e.Message}"); }
            }
            if (Find(DefaultId) == null) themes.Insert(0, new ThemeDefinition { id = DefaultId, name = "Juicy Toybox" });
            foreach (var t in themes) builtIn.Add(t.id);
            SortThemes();
        }

        // Juicy Toybox first, then the other built-ins, then downloaded themes.
        private static void SortThemes() =>
            themes.Sort((a, b) => a.id == DefaultId ? -1 : b.id == DefaultId ? 1 :
                a.IsRemote != b.IsRemote ? (a.IsRemote ? 1 : -1) : string.CompareOrdinal(a.id, b.id));

        public static bool IsBuiltIn(string id)
        {
            EnsureLoaded();
            return builtIn.Contains(id);
        }

        /// <summary>Adds a validated downloaded theme (never replaces a built-in one).</summary>
        public static bool RegisterRemote(ThemeDefinition t)
        {
            EnsureLoaded();
            if (JuicyOnly) return false;
            if (t == null || builtIn.Contains(t.id)) return false;
            t.IsRemote = true;
            int i = themes.FindIndex(x => x.id == t.id);
            if (i < 0) themes.Add(t);
            else if (t.version >= themes[i].version) themes[i] = t;
            else return false;
            SortThemes();
            return true;
        }

        /// <summary>Removes a downloaded theme (retired); built-ins cannot be removed.</summary>
        public static bool Unregister(string id)
        {
            EnsureLoaded();
            if (builtIn.Contains(id)) return false;
            return themes.RemoveAll(x => x.id == id) > 0;
        }

        /// <summary>Adds or replaces (when newer) a theme from its JSON document.</summary>
        public static ThemeDefinition Register(string json)
        {
            var t = ThemeDefinition.FromJson(json);
            int i = themes.FindIndex(x => x.id == t.id);
            if (i < 0) themes.Add(t);
            else if (t.version >= themes[i].version) themes[i] = t;
            return t;
        }

        public static ThemeDefinition Find(string id)
        {
            foreach (var t in themes) if (t.id == id) return t;
            return null;
        }

        public static ThemeDefinition Resolve(string id)
        {
            EnsureLoaded();
            return Find(id) ?? Find(DefaultId) ?? themes[0];
        }

        public static void SetActive(ThemeDefinition theme)
        {
            Active = theme;
            ActiveChanged?.Invoke(theme);
        }
    }
}
