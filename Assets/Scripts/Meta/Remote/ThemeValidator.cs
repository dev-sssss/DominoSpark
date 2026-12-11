// Domino Spark: strict validation of theme documents that did not ship with the app.
// Downloaded themes are data only: colours, numbers in safe ranges and names of
// built-in presets. Anything else rejects the whole theme.

using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace DominoSpark.Meta.Remote
{
    public static class ThemeValidator
    {
        public static readonly string[] PipStyles = { "recessed_gold", "neon_dot", "etched_glass" };
        public static readonly string[] TileBevels = { "soft", "sharp", "glass" };
        public static readonly string[] JoinLooks = { "candy_gold", "neon_tube", "chrome_glass" };
        public static readonly string[] PillShapes = { "rounded", "capsule", "squircle" };
        /// <summary>Texture slots the renderer knows how to use.</summary>
        public static readonly string[] TextureSlots = { "background" };

        /// <summary>Parses and validates a theme document. Returns null with `error` set on failure.</summary>
        public static ThemeDefinition Parse(string json, out string error)
        {
            ThemeDefinition t;
            try { t = ThemeDefinition.FromJson(json); }
            catch (Exception e)
            {
                error = "unparseable theme: " + e.Message;
                return null;
            }
            error = Validate(t);
            return error == null ? t : null;
        }

        /// <summary>Returns null when the theme is safe to use, else the first problem found.</summary>
        public static string Validate(ThemeDefinition t)
        {
            if (t == null) return "no theme";
            if (t.schema != ThemeDefinition.SchemaVersion) return $"unknown theme schema {t.schema}";
            if (!RemoteManifest.IsValidId(t.id)) return $"bad id '{t.id}'";
            if (string.IsNullOrEmpty(t.name) || t.name.Length > 32) return "name must be 1-32 characters";
            if (t.version < 1) return "version must be >= 1";
            if (t.price < 0 || t.price > 100000) return "price out of range";

            foreach (var f in typeof(ThemePalette).GetFields(BindingFlags.Public | BindingFlags.Instance))
            {
                if (f.FieldType != typeof(string)) continue;
                if (!IsColor((string)f.GetValue(t.palette))) return $"palette.{f.Name} is not a colour";
            }
            if (t.particleColors.Length > 16) return "too many particleColors";
            foreach (var c in t.particleColors) if (!IsColor(c)) return $"particle colour '{c}' does not parse";

            var m = t.material;
            string bad =
                Range(m.dominoMetallic, 0, 1, "material.dominoMetallic") ??
                Range(m.dominoSmoothness, 0, 1, "material.dominoSmoothness") ??
                Range(m.dominoEmission, 0, 4, "material.dominoEmission") ??
                Range(m.tileSmoothness, 0, 1, "material.tileSmoothness") ??
                Range(m.joinMetallic, 0, 1, "material.joinMetallic") ??
                Range(m.joinSmoothness, 0, 1, "material.joinSmoothness") ??
                Range(m.joinEmission, 0, 4, "material.joinEmission") ??
                Range(m.transparency, 0, 1, "material.transparency") ??
                Range(m.rimGlow, 0, 4, "material.rimGlow") ??
                Range(m.sunIntensity, 0, 4, "material.sunIntensity") ??
                Range(m.sunPitch, -90, 90, "material.sunPitch") ??
                Range(m.sunYaw, -360, 360, "material.sunYaw") ??
                Range(t.post.bloom, 0, 5, "post.bloom") ??
                Range(t.post.bloomThreshold, 0, 2, "post.bloomThreshold") ??
                Range(t.post.vignette, 0, 1, "post.vignette") ??
                Range(t.post.saturation, -100, 100, "post.saturation") ??
                Range(t.post.contrast, -100, 100, "post.contrast");
            if (bad != null) return bad;

            if (Array.IndexOf(PipStyles, t.style.pipStyle) < 0) return $"unknown style.pipStyle '{t.style.pipStyle}'";
            if (Array.IndexOf(TileBevels, t.style.tileBevel) < 0) return $"unknown style.tileBevel '{t.style.tileBevel}'";
            if (Array.IndexOf(JoinLooks, t.style.joinLook) < 0) return $"unknown style.joinLook '{t.style.joinLook}'";
            if (Array.IndexOf(PillShapes, t.style.pillShape) < 0) return $"unknown style.pillShape '{t.style.pillShape}'";

            if (t.textures.Length > RemoteLevelConfig.MaxTextureCount) return "too many textures";
            var slots = new HashSet<string>();
            foreach (var tex in t.textures)
            {
                if (tex == null || Array.IndexOf(TextureSlots, tex.slot) < 0) return $"unknown texture slot '{tex?.slot}'";
                if (!slots.Add(tex.slot)) return $"texture slot '{tex.slot}' used twice";
                if (RemoteManifest.AssetFileName(tex.url) == null) return $"texture '{tex.url}' is not a .png/.jpg file";
                if (!string.IsNullOrEmpty(tex.sha256) && !RemoteManifest.IsValidSha(tex.sha256.ToLowerInvariant())) return "texture sha256 is malformed";
            }
            return null;
        }

        private static bool IsColor(string hex) =>
            !string.IsNullOrEmpty(hex) && hex.Length <= 9 && hex[0] == '#' && ColorUtility.TryParseHtmlString(hex, out _);

        private static string Range(float v, float lo, float hi, string name) =>
            float.IsNaN(v) || v < lo || v > hi ? $"{name} = {v} is outside {lo}..{hi}" : null;

        /// <summary>
        /// Checks an image's signature and, for PNG, its header size. JPEG sizes are
        /// checked again after decoding. Returns null when acceptable.
        /// </summary>
        public static string CheckImageBytes(byte[] b)
        {
            if (b == null || b.Length < 24) return "image too small";
            if (b.Length > RemoteLevelConfig.MaxTextureBytes) return "image larger than 2 MB";
            bool png = b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47;
            bool jpg = b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF;
            if (!png && !jpg) return "not a PNG or JPEG";
            if (png)
            {
                long w = (b[16] << 24) | (b[17] << 16) | (b[18] << 8) | b[19];
                long h = (b[20] << 24) | (b[21] << 16) | (b[22] << 8) | b[23];
                if (w < 1 || h < 1 || w > RemoteLevelConfig.MaxTexturePixels || h > RemoteLevelConfig.MaxTexturePixels)
                    return $"PNG is {w}x{h}, larger than {RemoteLevelConfig.MaxTexturePixels} px";
            }
            return null;
        }
    }
}
