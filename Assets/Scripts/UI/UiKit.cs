// Domino Spark: tiny runtime uGUI toolkit. Rounded-rect, circle, star and glow
// sprites are rasterised at start-up (no texture assets), text uses Unity's
// built-in font, and every element is anchored for a width-matched canvas so
// the layout holds from small phones to tablets.

using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace DominoSpark.UI
{
    /// <summary>
    /// The UI colours of the active theme. Values change when a theme is applied;
    /// UiTheming.Remap recolours graphics that were built with the previous values.
    /// </summary>
    public static class UiPalette
    {
        public static Color Ink = new Color32(0x2B, 0x22, 0x40, 0xFF);
        public static Color InkSoft = new Color32(0x3D, 0x32, 0x5A, 0xFF);
        public static Color Cream = new Color32(0xFF, 0xF3, 0xDC, 0xFF);
        public static Color Coral = new Color32(0xFF, 0x6B, 0x4A, 0xFF);
        public static Color Sun = new Color32(0xFF, 0xC9, 0x3C, 0xFF);
        public static Color Mint = new Color32(0x5C, 0xC8, 0xA1, 0xFF);
        public static Color Sky = new Color32(0x5B, 0xA8, 0xF5, 0xFF);
        public static Color Plum = new Color32(0x7A, 0x5C, 0xC8, 0xFF);
        public static Color Grey = new Color32(0xB9, 0xB2, 0xA6, 0xFF);
        public static Color Dim = new Color(0.08f, 0.06f, 0.12f, 0.72f);

        public static Color[] Snapshot() => new[] { Ink, InkSoft, Cream, Coral, Sun, Mint, Sky, Plum, Grey };

        public static void Apply(DominoSpark.Meta.ThemeDefinition theme)
        {
            var p = theme.palette;
            Ink = theme.C(p.uiInk);
            InkSoft = theme.C(p.uiInkSoft);
            Cream = theme.C(p.uiCream);
            Coral = theme.C(p.uiPrimary);
            Sun = theme.C(p.uiGold);
            Mint = theme.C(p.uiSuccess);
            Sky = theme.C(p.uiInfo);
            Plum = theme.C(p.uiShop);
            Grey = theme.C(p.uiMuted);
            Dim = new Color(Ink.r * 0.35f, Ink.g * 0.35f, Ink.b * 0.35f, 0.72f);
        }
    }

    /// <summary>Remembers which palette role a graphic was built with.</summary>
    public sealed class UiThemeRole : MonoBehaviour
    {
        public int Role = -1;
    }

    /// <summary>Remembers a panel's opaque alpha so glass styling can be undone.</summary>
    public sealed class UiGlassMark : MonoBehaviour { public float Alpha = 1f; }

    public static class UiTheming
    {
        /// <summary>
        /// Recolours every graphic under root from the old palette to the new one,
        /// keeping each graphic's own alpha. Graphics are tagged with their role the
        /// first time they are matched, so later switches stay exact.
        /// </summary>
        public static void Remap(Transform root, Color[] from, Color[] to)
        {
            foreach (var g in root.GetComponentsInChildren<Graphic>(true))
            {
                var tag = g.GetComponent<UiThemeRole>();
                int role = tag != null ? tag.Role : Match(g.color, from);
                if (role < 0) continue;
                if (tag == null) g.gameObject.AddComponent<UiThemeRole>().Role = role;
                var c = to[role];
                g.color = new Color(c.r, c.g, c.b, g.color.a);
            }
        }

        /// <summary>
        /// Applies the theme's UI style presets to every rounded panel and button under root:
        /// swaps the pill shape sprite, and for glass themes makes panels frosted (translucent
        /// with a bright hairline edge) or for neon themes gives them a glowing outline.
        /// </summary>
        public static void ApplyStyle(Transform root, string pillShape, bool glass, bool neon, Color edge)
        {
            UiKit.PillShape = pillShape;
            var sprite = UiKit.RoundedFor(pillShape);
            foreach (var img in root.GetComponentsInChildren<Image>(true))
            {
                if (!UiKit.IsRounded(img.sprite)) continue;
                img.sprite = sprite;
                var mark = img.GetComponent<UiGlassMark>();
                if (mark == null)
                {
                    if (img.color.a < 0.9f || img.rectTransform.rect.width < 24f) continue;
                    mark = img.gameObject.AddComponent<UiGlassMark>();
                    mark.Alpha = img.color.a;
                }
                var outline = img.GetComponent<Outline>();
                if (outline == null) outline = img.gameObject.AddComponent<Outline>();
                outline.enabled = glass || neon;
                outline.effectColor = glass ? new Color(1f, 1f, 1f, 0.75f) : new Color(edge.r, edge.g, edge.b, 0.85f);
                outline.effectDistance = glass ? new Vector2(2f, -2f) : new Vector2(3f, -3f);
                var c = img.color;
                img.color = new Color(c.r, c.g, c.b, glass ? mark.Alpha * 0.78f : mark.Alpha);
            }
        }

        private static int Match(Color c, Color[] palette)
        {
            for (int i = 0; i < palette.Length; i++)
            {
                var p = palette[i];
                if (Mathf.Abs(p.r - c.r) < 0.006f && Mathf.Abs(p.g - c.g) < 0.006f && Mathf.Abs(p.b - c.b) < 0.006f) return i;
            }
            return -1;
        }
    }

    public static class UiKit
    {
        private static Font font;
        private static Sprite rounded, circle, star, glow, gear;

        public static Font Font
        {
            get
            {
                if (font == null)
                {
#if UNITY_2022_2_OR_NEWER
                    font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
#else
                    font = Resources.GetBuiltinResource<Font>("Arial.ttf");
#endif
                }
                return font;
            }
        }

        // ------------------------------------------------------------------
        // Sprites
        // ------------------------------------------------------------------
        private static Texture2D NewTex(int w, int h)
        {
            var t = new Texture2D(w, h, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            return t;
        }

        /// <summary>Active UI pill shape preset from the theme: rounded | capsule | squircle.</summary>
        public static string PillShape = "rounded";
        private static readonly Dictionary<string, Sprite> roundedByShape = new Dictionary<string, Sprite>();

        public static bool IsRounded(Sprite s) => s != null && roundedByShape.ContainsValue(s);

        /// <summary>Nine-sliced rounded rectangle in the active pill shape.</summary>
        public static Sprite Rounded => RoundedFor(PillShape);

        public static Sprite RoundedFor(string shape)
        {
            shape = shape == "capsule" || shape == "squircle" ? shape : "rounded";
            if (roundedByShape.TryGetValue(shape, out rounded) && rounded != null) return rounded;
            // Capsule: fully round ends; squircle: tighter corners with a superellipse falloff.
            int radius = shape == "capsule" ? 47 : shape == "squircle" ? 30 : 40;
            float power = shape == "squircle" ? 4f : 2f;
            const int size = 96;
            var tex = NewTex(size, size);
            var px = new Color32[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float cx = Mathf.Clamp(x + 0.5f, radius, size - radius);
                    float cy = Mathf.Clamp(y + 0.5f, radius, size - radius);
                    float dx = Mathf.Abs(x + 0.5f - cx), dy = Mathf.Abs(y + 0.5f - cy);
                    float d = Mathf.Pow(Mathf.Pow(dx, power) + Mathf.Pow(dy, power), 1f / power);
                    byte a = (byte)(Mathf.Clamp01(radius - d + 0.5f) * 255f);
                    px[y * size + x] = new Color32(255, 255, 255, a);
                }
            tex.SetPixels32(px);
            tex.Apply(false, true);
            rounded = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f, 0,
                SpriteMeshType.FullRect, new Vector4(radius, radius, radius, radius));
            roundedByShape[shape] = rounded;
            return rounded;
        }

        public static Sprite Circle
        {
            get
            {
                if (circle != null) return circle;
                const int size = 128;
                var tex = NewTex(size, size);
                var px = new Color32[size * size];
                float r = size * 0.5f - 1f;
                for (int y = 0; y < size; y++)
                    for (int x = 0; x < size; x++)
                    {
                        float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(size * 0.5f, size * 0.5f));
                        px[y * size + x] = new Color32(255, 255, 255, (byte)(Mathf.Clamp01(r - d + 0.5f) * 255f));
                    }
                tex.SetPixels32(px);
                tex.Apply(false, true);
                circle = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f));
                return circle;
            }
        }

        public static Sprite Glow
        {
            get
            {
                if (glow != null) return glow;
                const int size = 128;
                var tex = NewTex(size, size);
                var px = new Color32[size * size];
                for (int y = 0; y < size; y++)
                    for (int x = 0; x < size; x++)
                    {
                        float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(size * 0.5f, size * 0.5f)) / (size * 0.5f);
                        float a = Mathf.Clamp01(1f - d);
                        px[y * size + x] = new Color32(255, 255, 255, (byte)(a * a * 255f));
                    }
                tex.SetPixels32(px);
                tex.Apply(false, true);
                glow = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f));
                return glow;
            }
        }

        /// <summary>Five-pointed star, anti-aliased by 4x4 supersampling.</summary>
        public static Sprite Star
        {
            get
            {
                if (star != null) return star;
                const int size = 128;
                var poly = new Vector2[10];
                for (int i = 0; i < 10; i++)
                {
                    float ang = Mathf.PI * 0.5f + i * Mathf.PI / 5f;
                    float rr = (i % 2 == 0 ? 0.48f : 0.2f) * size;
                    poly[i] = new Vector2(size * 0.5f + Mathf.Cos(ang) * rr, size * 0.52f + Mathf.Sin(ang) * rr);
                }
                star = Sprite.Create(RasterPolygon(size, poly), new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f));
                return star;
            }
        }

        public static Sprite Gear
        {
            get
            {
                if (gear != null) return gear;
                const int size = 128;
                const int teeth = 8;
                var poly = new Vector2[teeth * 4];
                for (int i = 0; i < teeth; i++)
                {
                    float a0 = i * Mathf.PI * 2f / teeth;
                    float step = Mathf.PI * 2f / teeth;
                    float[] angles = { a0 - step * 0.22f, a0 - step * 0.12f, a0 + step * 0.12f, a0 + step * 0.22f };
                    float[] radii = { 0.36f, 0.48f, 0.48f, 0.36f };
                    for (int k = 0; k < 4; k++)
                        poly[i * 4 + k] = new Vector2(size * 0.5f + Mathf.Cos(angles[k]) * radii[k] * size, size * 0.5f + Mathf.Sin(angles[k]) * radii[k] * size);
                }
                var tex = RasterPolygon(size, poly);
                var px = tex.GetPixels32();
                for (int y = 0; y < size; y++)
                    for (int x = 0; x < size; x++)
                    {
                        float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(size * 0.5f, size * 0.5f));
                        if (d < size * 0.15f) px[y * size + x].a = (byte)(Mathf.Clamp01(d - size * 0.15f + 1f) * px[y * size + x].a);
                    }
                tex.SetPixels32(px);
                tex.Apply(false, false);
                gear = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f));
                return gear;
            }
        }

        private static Texture2D RasterPolygon(int size, Vector2[] poly)
        {
            var tex = NewTex(size, size);
            var px = new Color32[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    int inside = 0;
                    for (int sy = 0; sy < 4; sy++)
                        for (int sx = 0; sx < 4; sx++)
                            if (PointInPolygon(new Vector2(x + (sx + 0.5f) / 4f, y + (sy + 0.5f) / 4f), poly)) inside++;
                    px[y * size + x] = new Color32(255, 255, 255, (byte)(inside * 255 / 16));
                }
            tex.SetPixels32(px);
            tex.Apply(false, false);
            return tex;
        }

        private static bool PointInPolygon(Vector2 p, Vector2[] poly)
        {
            bool inside = false;
            for (int i = 0, j = poly.Length - 1; i < poly.Length; j = i++)
            {
                if ((poly[i].y > p.y) != (poly[j].y > p.y) &&
                    p.x < (poly[j].x - poly[i].x) * (p.y - poly[i].y) / (poly[j].y - poly[i].y) + poly[i].x)
                    inside = !inside;
            }
            return inside;
        }

        // ------------------------------------------------------------------
        // Elements
        // ------------------------------------------------------------------
        public static RectTransform Rect(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.layer = 5; // UI
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            return rt;
        }

        public static RectTransform Anchor(this RectTransform rt, Vector2 min, Vector2 max, Vector2 pivot, Vector2 pos, Vector2 size)
        {
            rt.anchorMin = min;
            rt.anchorMax = max;
            rt.pivot = pivot;
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            return rt;
        }

        public static RectTransform Stretch(this RectTransform rt, float left = 0, float right = 0, float top = 0, float bottom = 0)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.offsetMin = new Vector2(left, bottom);
            rt.offsetMax = new Vector2(-right, -top);
            return rt;
        }

        public static Image Image(string name, Transform parent, Sprite sprite, Color color, bool raycast = false)
        {
            var rt = Rect(name, parent);
            var img = rt.gameObject.AddComponent<Image>();
            img.sprite = sprite;
            img.color = color;
            img.raycastTarget = raycast;
            if (sprite != null && sprite.border != Vector4.zero) img.type = UnityEngine.UI.Image.Type.Sliced;
            return img;
        }

        public static Text Text(string name, Transform parent, string text, int size, Color color,
            TextAnchor align = TextAnchor.MiddleCenter, FontStyle style = FontStyle.Bold)
        {
            var rt = Rect(name, parent);
            var t = rt.gameObject.AddComponent<Text>();
            t.font = Font;
            t.text = text;
            t.fontSize = size;
            t.color = color;
            t.alignment = align;
            t.fontStyle = style;
            t.raycastTarget = false;
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            t.resizeTextForBestFit = true;
            t.resizeTextMinSize = Mathf.Max(10, size / 2);
            t.resizeTextMaxSize = size;
            return t;
        }

        public sealed class ButtonRefs
        {
            public Button Button;
            public Image Background;
            public Text Label;
            public RectTransform Rect;
        }

        public static ButtonRefs Button(string name, Transform parent, string label, int fontSize, Color bg, Color fg, UnityAction onClick)
        {
            var img = Image(name, parent, Rounded, bg, true);
            var btn = img.gameObject.AddComponent<Button>();
            var colors = btn.colors;
            colors.highlightedColor = new Color(1f, 1f, 1f, 1f);
            colors.pressedColor = new Color(0.82f, 0.82f, 0.82f, 1f);
            colors.disabledColor = new Color(0.6f, 0.6f, 0.6f, 0.55f);
            colors.fadeDuration = 0.06f;
            btn.colors = colors;
            btn.targetGraphic = img;
            if (onClick != null) btn.onClick.AddListener(onClick);
            img.gameObject.AddComponent<ButtonPress>();
            Text lbl = null;
            if (!string.IsNullOrEmpty(label))
            {
                lbl = Text("Label", img.transform, label, fontSize, fg);
                lbl.rectTransform.Stretch(12, 12, 6, 6);
            }
            return new ButtonRefs { Button = btn, Background = img, Label = lbl, Rect = img.rectTransform };
        }

        public static void Clear(Transform t)
        {
            for (int i = t.childCount - 1; i >= 0; i--) UnityEngine.Object.Destroy(t.GetChild(i).gameObject);
        }
    }

    /// <summary>Squash feedback on press, in unscaled time.</summary>
    public sealed class ButtonPress : MonoBehaviour, UnityEngine.EventSystems.IPointerDownHandler, UnityEngine.EventSystems.IPointerUpHandler
    {
        /// <summary>Extra scale applied on top of the press squash (used for idle pulses).</summary>
        public float Pulse = 1f;
        private float target = 1f, current = 1f;

        public void OnPointerDown(UnityEngine.EventSystems.PointerEventData e)
        {
            var b = GetComponent<Button>();
            if (b != null && !b.interactable) return;
            target = 0.92f;
            var a = Audio.ProceduralDominoAudio.Instance;
            if (a != null) a.Click();
        }

        public void OnPointerUp(UnityEngine.EventSystems.PointerEventData e) => target = 1f;

        private void Update()
        {
            current = Mathf.Lerp(current, target, 1f - Mathf.Exp(-Time.unscaledDeltaTime * 30f));
            transform.localScale = Vector3.one * (current * Pulse);
        }
    }

    /// <summary>Keeps a RectTransform inside Screen.safeArea (notches, home indicator).</summary>
    public sealed class SafeAreaFitter : MonoBehaviour
    {
        private Rect last;
        private Vector2Int lastSize;

        private void Update()
        {
            var safe = Screen.safeArea;
            var size = new Vector2Int(Screen.width, Screen.height);
            if (safe == last && size == lastSize) return;
            last = safe;
            lastSize = size;
            var rt = (RectTransform)transform;
            if (Screen.width <= 0 || Screen.height <= 0) return;
            rt.anchorMin = new Vector2(safe.xMin / Screen.width, safe.yMin / Screen.height);
            rt.anchorMax = new Vector2(safe.xMax / Screen.width, safe.yMax / Screen.height);
            rt.offsetMin = rt.offsetMax = Vector2.zero;
        }
    }

    /// <summary>
    /// Uniformly scales a fixed-size card down so it always fits its parent
    /// (short tablet screens on a width-matched canvas), keeping its layout intact.
    /// </summary>
    public sealed class FitScale : MonoBehaviour
    {
        public float Margin = 60f;

        private void LateUpdate()
        {
            var rt = (RectTransform)transform;
            var parent = rt.parent as RectTransform;
            if (parent == null) return;
            var ps = parent.rect.size;
            var size = rt.sizeDelta;
            if (size.x <= 0f || size.y <= 0f) return;
            float s = Mathf.Min(1f, (ps.y - Margin) / size.y, (ps.x - Margin * 0.5f) / size.x);
            rt.localScale = Vector3.one * Mathf.Max(0.3f, s);
        }
    }
}
