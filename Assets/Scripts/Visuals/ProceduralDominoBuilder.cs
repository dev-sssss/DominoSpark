// Domino Spark: ProceduralDominoBuilder. Every mesh, texture and material in the
// game is generated here at runtime: crisp beveled dominoes with pip faces,
// hub posts, switches, laser gates, spring boosters, firecracker barrels,
// stones, crystals, the golden crown, board tiles and the table. Nothing is
// imported, so a theme change (domino set or board environment) is just a
// recolour of a few shared materials.

using System;
using System.Collections.Generic;
using DominoSpark.Gameplay;
using DominoSpark.Meta;
using DominoSpark.Simulation;
using UnityEngine;
using UnityEngine.Rendering;

namespace DominoSpark.Visuals
{
    /// <summary>World-space dimensions (1 unit = one board cell).</summary>
    public static class DominoGeometry
    {
        public const float Cell = 1f;
        public const float DominoHeight = 0.56f;
        public const float DominoWidth = 0.36f;
        public const float DominoThickness = 0.1f;
        public const float TileHeight = 0.24f;
        public const float SpokeOffset = 0.335f;
        public const float TableDepth = -1.25f;
        public const float AbyssDepth = -0.95f;
        /// <summary>Physical scale fed to the rigid-body topple model (1 unit = 10 cm).</summary>
        public const float MetresPerUnit = 0.1f;
    }

    // ------------------------------------------------------------------
    // Meshes
    // ------------------------------------------------------------------
    public static class MeshKit
    {
        private sealed class Builder
        {
            public readonly List<Vector3> V = new List<Vector3>();
            public readonly List<Vector3> Nrm = new List<Vector3>();
            public readonly List<Vector2> UV = new List<Vector2>();
            public readonly List<int> T = new List<int>();

            public int Add(Vector3 v, Vector3 n, Vector2 uv)
            {
                V.Add(v);
                Nrm.Add(n);
                UV.Add(uv);
                return V.Count - 1;
            }

            /// <summary>Adds a triangle, flipping it if needed so it faces <paramref name="outward"/>.</summary>
            public void Tri(int a, int b, int c, Vector3 outward)
            {
                var n = Vector3.Cross(V[b] - V[a], V[c] - V[a]);
                if (Vector3.Dot(n, outward) < 0f) { int t = b; b = c; c = t; }
                T.Add(a); T.Add(b); T.Add(c);
            }

            public void FlatTri(Vector3 a, Vector3 b, Vector3 c, Vector3 outward)
            {
                var n = Vector3.Cross(b - a, c - a).normalized;
                if (Vector3.Dot(n, outward) < 0f) { var t = b; b = c; c = t; n = -n; }
                int i = Add(a, n, new Vector2(0.875f, 0.5f));
                int j = Add(b, n, new Vector2(0.875f, 0.5f));
                int k = Add(c, n, new Vector2(0.875f, 0.5f));
                T.Add(i); T.Add(j); T.Add(k);
            }

            public void FlatQuad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 outward)
            {
                FlatTri(a, b, c, outward);
                FlatTri(a, c, d, outward);
            }

            public Mesh Build(string name)
            {
                var m = new Mesh { name = name };
                if (V.Count > 65000) m.indexFormat = IndexFormat.UInt32;
                m.SetVertices(V);
                m.SetNormals(Nrm);
                m.SetUVs(0, UV);
                m.SetTriangles(T, 0);
                m.RecalculateBounds();
                m.RecalculateTangents();
                return m;
            }
        }

        private static float[] AxisCoords(float half, float bevel, int seg)
        {
            var list = new List<float>();
            for (int k = 0; k <= seg; k++) list.Add(-half + bevel * k / seg);
            for (int k = 0; k <= seg; k++) list.Add(half - bevel + bevel * k / seg);
            return list.ToArray();
        }

        /// <summary>
        /// Rounded-edge box. <paramref name="pivot"/> is added to every vertex
        /// (use (0, size.y/2, 0) to stand it on its base). When
        /// <paramref name="faceVariant"/> is 0..2 the broad +/-Z faces map to that cell
        /// of the domino face atlas and the other faces to its plain cell.
        /// </summary>
        public static Mesh BeveledBox(Vector3 size, float bevel, int seg, Vector3 pivot, int faceVariant = -1, string name = "BeveledBox")
        {
            var b = new Builder();
            var half = size * 0.5f;
            bevel = Mathf.Min(bevel, Mathf.Min(half.x, Mathf.Min(half.y, half.z)) * 0.98f);
            var inner = half - Vector3.one * bevel;
            Vector3[] normals = { Vector3.right, Vector3.left, Vector3.up, Vector3.down, Vector3.forward, Vector3.back };
            Vector3[] uAxes = { Vector3.forward, Vector3.forward, Vector3.right, Vector3.right, Vector3.right, Vector3.right };
            Vector3[] vAxes = { Vector3.up, Vector3.up, Vector3.forward, Vector3.forward, Vector3.up, Vector3.up };
            for (int f = 0; f < 6; f++)
            {
                var n = normals[f];
                var ua = uAxes[f];
                var va = vAxes[f];
                float hn = Mathf.Abs(Vector3.Dot(half, n));
                float hu = Mathf.Abs(Vector3.Dot(half, ua));
                float hv = Mathf.Abs(Vector3.Dot(half, va));
                var cu = AxisCoords(hu, bevel, seg);
                var cv = AxisCoords(hv, bevel, seg);
                int baseIndex = b.V.Count;
                for (int j = 0; j < cv.Length; j++)
                {
                    for (int i = 0; i < cu.Length; i++)
                    {
                        var p = n * hn + ua * cu[i] + va * cv[j];
                        var q = new Vector3(Mathf.Clamp(p.x, -inner.x, inner.x),
                                            Mathf.Clamp(p.y, -inner.y, inner.y),
                                            Mathf.Clamp(p.z, -inner.z, inner.z));
                        var nn = (p - q).normalized;
                        var vert = q + nn * bevel;
                        Vector2 uv;
                        if (faceVariant >= 0)
                        {
                            if (f == 4 || f == 5)
                            {
                                float fu = (vert.x / size.x) + 0.5f;
                                if (f == 5) fu = 1f - fu;
                                uv = new Vector2((faceVariant + Mathf.Clamp01(fu)) * 0.25f, Mathf.Clamp01(vert.y / size.y + 0.5f));
                            }
                            else
                            {
                                uv = new Vector2(0.875f, 0.5f);
                            }
                        }
                        else
                        {
                            uv = new Vector2(cu[i] / (2 * hu) + 0.5f, cv[j] / (2 * hv) + 0.5f);
                        }
                        b.Add(vert + pivot, nn, uv);
                    }
                }
                int stride = cu.Length;
                for (int j = 0; j < cv.Length - 1; j++)
                {
                    for (int i = 0; i < cu.Length - 1; i++)
                    {
                        int a = baseIndex + j * stride + i;
                        int bb = a + 1, c = a + stride + 1, d = a + stride;
                        b.Tri(a, bb, c, n);
                        b.Tri(a, c, d, n);
                    }
                }
            }
            return b.Build(name);
        }

        /// <summary>Surface of revolution around Y from (radius, height) profile pairs.</summary>
        public static Mesh Lathe(Vector2[] profile, int sides, bool capBottom, bool capTop, string name)
        {
            var b = new Builder();
            int rings = profile.Length;
            for (int r = 0; r < rings; r++)
            {
                Vector2 prev = profile[Mathf.Max(0, r - 1)], next = profile[Mathf.Min(rings - 1, r + 1)];
                var tangent = (next - prev).normalized;
                var n2 = new Vector2(tangent.y, -tangent.x);
                for (int s = 0; s <= sides; s++)
                {
                    float a = s * Mathf.PI * 2f / sides;
                    float ca = Mathf.Cos(a), sa = Mathf.Sin(a);
                    var pos = new Vector3(profile[r].x * ca, profile[r].y, profile[r].x * sa);
                    var nrm = new Vector3(n2.x * ca, n2.y, n2.x * sa).normalized;
                    b.Add(pos, nrm, new Vector2((float)s / sides, (float)r / (rings - 1)));
                }
            }
            for (int r = 0; r < rings - 1; r++)
            {
                for (int s = 0; s < sides; s++)
                {
                    int a = r * (sides + 1) + s, bb = a + 1, c = a + sides + 2, d = a + sides + 1;
                    var outward = b.Nrm[a] + b.Nrm[c];
                    b.Tri(a, bb, c, outward);
                    b.Tri(a, c, d, outward);
                }
            }
            if (capBottom) Cap(b, profile[0], sides, Vector3.down);
            if (capTop) Cap(b, profile[rings - 1], sides, Vector3.up);
            return b.Build(name);
        }

        private static void Cap(Builder b, Vector2 ring, int sides, Vector3 n)
        {
            int centre = b.Add(new Vector3(0, ring.y, 0), n, new Vector2(0.5f, 0.5f));
            int first = b.V.Count;
            for (int s = 0; s <= sides; s++)
            {
                float a = s * Mathf.PI * 2f / sides;
                b.Add(new Vector3(ring.x * Mathf.Cos(a), ring.y, ring.x * Mathf.Sin(a)), n, new Vector2(0.5f + 0.5f * Mathf.Cos(a), 0.5f + 0.5f * Mathf.Sin(a)));
            }
            for (int s = 0; s < sides; s++) b.Tri(centre, first + s, first + s + 1, n);
        }

        public static Mesh Cylinder(float radius, float height, int sides, string name = "Cylinder")
        {
            return Lathe(new[] { new Vector2(radius, 0f), new Vector2(radius, height) }, sides, true, true, name);
        }

        /// <summary>Faceted crystal: hexagonal bipyramid with a short girdle.</summary>
        public static Mesh Gem(float radius, float height, string name = "Gem")
        {
            var b = new Builder();
            const int sides = 6;
            var top = new Vector3(0, height * 0.5f, 0);
            var bottom = new Vector3(0, -height * 0.5f, 0);
            float girdle = height * 0.08f;
            for (int s = 0; s < sides; s++)
            {
                float a0 = s * Mathf.PI * 2f / sides, a1 = (s + 1) * Mathf.PI * 2f / sides;
                var p0 = new Vector3(Mathf.Cos(a0) * radius, girdle, Mathf.Sin(a0) * radius);
                var p1 = new Vector3(Mathf.Cos(a1) * radius, girdle, Mathf.Sin(a1) * radius);
                var q0 = new Vector3(p0.x, -girdle, p0.z);
                var q1 = new Vector3(p1.x, -girdle, p1.z);
                var mid = (p0 + p1) * 0.5f;
                b.FlatTri(top, p0, p1, mid + Vector3.up * 0.2f);
                b.FlatQuad(p0, p1, q1, q0, new Vector3(mid.x, 0, mid.z));
                b.FlatTri(bottom, q0, q1, new Vector3(mid.x, -0.2f, mid.z));
            }
            return b.Build(name);
        }

        /// <summary>Crown: a band with pointed prongs and a jewel bead on each tip.</summary>
        public static Mesh Crown(float radius, float bandHeight, float prongHeight, int prongs, string name = "Crown")
        {
            var b = new Builder();
            int sides = prongs * 4;
            float thick = radius * 0.16f;
            for (int s = 0; s < sides; s++)
            {
                float a0 = s * Mathf.PI * 2f / sides, a1 = (s + 1) * Mathf.PI * 2f / sides;
                var o0 = new Vector3(Mathf.Cos(a0), 0, Mathf.Sin(a0));
                var o1 = new Vector3(Mathf.Cos(a1), 0, Mathf.Sin(a1));
                var outN = (o0 + o1).normalized;
                Vector3 ob0 = o0 * radius, ob1 = o1 * radius, ib0 = o0 * (radius - thick), ib1 = o1 * (radius - thick);
                var up = Vector3.up * bandHeight;
                b.FlatQuad(ob0, ob1, ob1 + up, ob0 + up, outN);
                b.FlatQuad(ib0, ib1, ib1 + up, ib0 + up, -outN);
                b.FlatQuad(ob0 + up, ob1 + up, ib1 + up, ib0 + up, Vector3.up);
                b.FlatQuad(ob0, ob1, ib1, ib0, Vector3.down);
            }
            for (int p = 0; p < prongs; p++)
            {
                float a = (p + 0.5f) * Mathf.PI * 2f / prongs;
                float w = Mathf.PI / prongs * 0.7f;
                var c0 = new Vector3(Mathf.Cos(a - w), 0, Mathf.Sin(a - w)) * radius;
                var c1 = new Vector3(Mathf.Cos(a + w), 0, Mathf.Sin(a + w)) * radius;
                var dir = new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a));
                var baseY = Vector3.up * bandHeight;
                var tip = dir * (radius * 0.92f) + Vector3.up * (bandHeight + prongHeight);
                var inset = -dir * thick;
                b.FlatTri(c0 + baseY, c1 + baseY, tip, dir);
                b.FlatTri(c0 + baseY + inset, c1 + baseY + inset, tip + inset * 0.5f, -dir);
                b.FlatQuad(c0 + baseY, tip, tip + inset * 0.5f, c0 + baseY + inset, Vector3.Cross(Vector3.up, dir) * -1f);
                b.FlatQuad(c1 + baseY, tip, tip + inset * 0.5f, c1 + baseY + inset, Vector3.Cross(Vector3.up, dir));
            }
            return b.Build(name);
        }

        /// <summary>Helical spring tube.</summary>
        public static Mesh Coil(float radius, float tube, float height, float turns, string name = "Coil")
        {
            var b = new Builder();
            int segs = Mathf.CeilToInt(turns * 18);
            const int tubeSides = 6;
            for (int i = 0; i <= segs; i++)
            {
                float t = (float)i / segs;
                float a = t * turns * Mathf.PI * 2f;
                var centre = new Vector3(Mathf.Cos(a) * radius, t * height, Mathf.Sin(a) * radius);
                var radial = new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a));
                for (int k = 0; k <= tubeSides; k++)
                {
                    float ta = k * Mathf.PI * 2f / tubeSides;
                    var n = radial * Mathf.Cos(ta) + Vector3.up * Mathf.Sin(ta);
                    b.Add(centre + n * tube, n, new Vector2(t, (float)k / tubeSides));
                }
            }
            for (int i = 0; i < segs; i++)
            {
                for (int k = 0; k < tubeSides; k++)
                {
                    int a = i * (tubeSides + 1) + k, bb = a + 1, c = a + tubeSides + 2, d = a + tubeSides + 1;
                    var outward = b.Nrm[a] + b.Nrm[c];
                    b.Tri(a, bb, c, outward);
                    b.Tri(a, c, d, outward);
                }
            }
            return b.Build(name);
        }

        /// <summary>Flat square ring (slot outline), lying on y = 0.</summary>
        public static Mesh SquareFrame(float outer, float inner, float height, string name = "Frame")
        {
            var b = new Builder();
            float o = outer * 0.5f, i = inner * 0.5f;
            Vector3[] oc = { new Vector3(-o, 0, -o), new Vector3(o, 0, -o), new Vector3(o, 0, o), new Vector3(-o, 0, o) };
            Vector3[] ic = { new Vector3(-i, 0, -i), new Vector3(i, 0, -i), new Vector3(i, 0, i), new Vector3(-i, 0, i) };
            var up = Vector3.up * height;
            for (int k = 0; k < 4; k++)
            {
                int n = (k + 1) % 4;
                var side = ((oc[k] + oc[n]) * 0.5f).normalized;
                b.FlatQuad(oc[k] + up, oc[n] + up, ic[n] + up, ic[k] + up, Vector3.up);
                b.FlatQuad(oc[k], oc[n], oc[n] + up, oc[k] + up, side);
                b.FlatQuad(ic[k], ic[n], ic[n] + up, ic[k] + up, -side);
            }
            return b.Build(name);
        }

        /// <summary>Flat chevron arrow pointing +Z, lying on y = 0.</summary>
        public static Mesh Chevron(float length, float width, float thickness, float height, string name = "Chevron")
        {
            var b = new Builder();
            float hw = width * 0.5f;
            var tip = new Vector3(0, 0, length * 0.5f);
            var l = new Vector3(-hw, 0, -length * 0.5f);
            var r = new Vector3(hw, 0, -length * 0.5f);
            var il = l + new Vector3(thickness * 0.8f, 0, 0) + new Vector3(0, 0, thickness);
            var ir = r - new Vector3(thickness * 0.8f, 0, 0) + new Vector3(0, 0, thickness);
            var it = tip - new Vector3(0, 0, thickness * 1.6f);
            var up = Vector3.up * height;
            b.FlatQuad(l + up, tip + up, it + up, il + up, Vector3.up);
            b.FlatQuad(tip + up, r + up, ir + up, it + up, Vector3.up);
            b.FlatQuad(l, tip, tip + up, l + up, new Vector3(-1, 0, 1));
            b.FlatQuad(tip, r, r + up, tip + up, new Vector3(1, 0, 1));
            b.FlatQuad(il, it, it + up, il + up, new Vector3(1, 0, -1));
            b.FlatQuad(it, ir, ir + up, it + up, new Vector3(-1, 0, -1));
            b.FlatQuad(l, il, il + up, l + up, Vector3.back);
            b.FlatQuad(r, ir, ir + up, r + up, Vector3.back);
            return b.Build(name);
        }

        /// <summary>Horizontal quad on y = 0 (size x by z), UVs 0..1.</summary>
        public static Mesh Quad(float sx, float sz, string name = "Quad")
        {
            var b = new Builder();
            int a = b.Add(new Vector3(-sx / 2, 0, -sz / 2), Vector3.up, new Vector2(0, 0));
            int c = b.Add(new Vector3(sx / 2, 0, -sz / 2), Vector3.up, new Vector2(1, 0));
            int d = b.Add(new Vector3(sx / 2, 0, sz / 2), Vector3.up, new Vector2(1, 1));
            int e = b.Add(new Vector3(-sx / 2, 0, sz / 2), Vector3.up, new Vector2(0, 1));
            b.Tri(a, c, d, Vector3.up);
            b.Tri(a, d, e, Vector3.up);
            return b.Build(name);
        }
    }

    // ------------------------------------------------------------------
    // Textures
    // ------------------------------------------------------------------
    public static class TextureKit
    {
        // Pip positions (in a 3x3 grid) for values 0..6.
        private static readonly int[][] PipLayouts =
        {
            new int[0],
            new[] { 4 },
            new[] { 0, 8 },
            new[] { 0, 4, 8 },
            new[] { 0, 2, 6, 8 },
            new[] { 0, 2, 4, 6, 8 },
            new[] { 0, 2, 3, 5, 6, 8 },
        };

        private static readonly int[,] FaceValues = { { 3, 5 }, { 6, 2 }, { 4, 1 } };

        /// <summary>
        /// 256x96 atlas: three domino faces (64x96 each) and a plain body cell,
        /// plus a matching emission mask (pips white).
        /// </summary>
        public static Texture2D DominoAtlas(DominoSet set, out Texture2D emission)
        {
            const int W = 256, H = 96, CW = 64;
            var tex = new Texture2D(W, H, TextureFormat.RGBA32, true) { name = "DominoFaces_" + set.Id, wrapMode = TextureWrapMode.Clamp };
            emission = new Texture2D(W, H, TextureFormat.RGBA32, true) { name = "DominoGlow_" + set.Id, wrapMode = TextureWrapMode.Clamp };
            var px = new Color[W * H];
            var ex = new Color[W * H];
            Color bodyGlow = set.Body * set.BodyGlow;
            for (int y = 0; y < H; y++)
            {
                for (int x = 0; x < W; x++)
                {
                    int cell = x / CW;
                    float lx = x % CW + 0.5f, ly = y + 0.5f;
                    Color c = set.Body;
                    float glow = 0f;
                    if (cell < 3)
                    {
                        // soft edge shading for depth
                        float edge = Mathf.Min(Mathf.Min(lx, CW - lx), Mathf.Min(ly, H - ly));
                        c *= Mathf.Lerp(0.86f, 1f, Mathf.Clamp01(edge / 5f));
                        c.a = 1f;
                        // divider line
                        float line = Mathf.Clamp01(1.4f - Mathf.Abs(ly - H * 0.5f)) * Mathf.Clamp01((Mathf.Min(lx, CW - lx) - 9f) / 2f);
                        c = Color.Lerp(c, set.Pip, line * 0.85f);
                        glow = Mathf.Max(glow, line * 0.6f);
                        // pips: bottom half value [0], top half value [1]
                        for (int halfIndex = 0; halfIndex < 2; halfIndex++)
                        {
                            int value = FaceValues[cell, halfIndex];
                            float oy = halfIndex == 0 ? 0f : H * 0.5f;
                            foreach (int slot in PipLayouts[value])
                            {
                                float gx = 16f + (slot % 3) * 16f;
                                float gy = oy + 10f + (slot / 3) * 14f;
                                float d = Mathf.Sqrt((lx - gx) * (lx - gx) + (ly - gy) * (ly - gy));
                                float a = Mathf.Clamp01(5.6f - d);
                                if (a > 0f)
                                {
                                    var pip = set.Pip * Mathf.Lerp(1.15f, 0.8f, Mathf.Clamp01((ly - gy + 3f) / 8f));
                                    pip.a = 1f;
                                    c = Color.Lerp(c, pip, a);
                                    glow = Mathf.Max(glow, a);
                                }
                            }
                        }
                    }
                    px[y * W + x] = c;
                    var e = Color.Lerp(bodyGlow, Color.white, glow);
                    e.a = 1f;
                    ex[y * W + x] = e;
                }
            }
            tex.SetPixels(px);
            tex.Apply(true);
            emission.SetPixels(ex);
            emission.Apply(true);
            return tex;
        }

        public static Texture2D SoftDot(int size = 64)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, true) { name = "SoftDot", wrapMode = TextureWrapMode.Clamp };
            var px = new Color[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = (x + 0.5f) / size * 2f - 1f, dy = (y + 0.5f) / size * 2f - 1f;
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    float a = Mathf.Clamp01(1f - r);
                    a = a * a * (3f - 2f * a);
                    px[y * size + x] = new Color(1f, 1f, 1f, a);
                }
            }
            tex.SetPixels(px);
            tex.Apply(true);
            return tex;
        }

        public static Texture2D RadialGradient(int size, Color centre, Color edge)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { name = "TableGradient", wrapMode = TextureWrapMode.Clamp };
            var px = new Color[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = (x + 0.5f) / size * 2f - 1f, dy = (y + 0.5f) / size * 2f - 1f;
                    float r = Mathf.Clamp01(Mathf.Sqrt(dx * dx + dy * dy) / 1.1f);
                    float t = r * r * (3f - 2f * r);
                    // subtle dithering hides banding on 8-bit displays
                    float n = (Mathf.Repeat(x * 12.9898f + y * 78.233f, 1f) - 0.5f) / 255f;
                    var c = Color.Lerp(centre, edge, t);
                    px[y * size + x] = new Color(c.r + n, c.g + n, c.b + n, 1f);
                }
            }
            tex.SetPixels(px);
            tex.Apply(false);
            return tex;
        }
    }

    // ------------------------------------------------------------------
    // Materials
    // ------------------------------------------------------------------
    public static class MaterialKit
    {
        public static bool IsSrp => GraphicsSettings.currentRenderPipeline != null;

        private static Shader Find(params string[] names)
        {
            foreach (var n in names)
            {
                var s = Shader.Find(n);
                if (s != null) return s;
            }
            return Shader.Find("Hidden/InternalErrorShader");
        }

        public static Material Lit(Material template, bool emissive)
        {
            if (template != null) return new Material(template);
            var m = new Material(IsSrp ? Find("Universal Render Pipeline/Lit", "Standard") : Find("Standard"));
            if (emissive) m.EnableKeyword("_EMISSION");
            return m;
        }

        public static Material Unlit(Material template)
        {
            if (template != null) return new Material(template);
            return new Material(IsSrp ? Find("Universal Render Pipeline/Unlit", "Unlit/Texture") : Find("Unlit/Texture", "Unlit/Color"));
        }

        public static Material Additive(Material template)
        {
            if (template != null) return new Material(template);
            var m = new Material(IsSrp ? Find("Universal Render Pipeline/Unlit") : Find("Legacy Shaders/Particles/Additive", "Particles/Standard Unlit"));
            ConfigureAdditive(m);
            return m;
        }

        public static Material Particle(Material template)
        {
            if (template != null) return new Material(template);
            var m = new Material(IsSrp ? Find("Universal Render Pipeline/Particles/Unlit") : Find("Legacy Shaders/Particles/Additive", "Particles/Standard Unlit"));
            ConfigureAdditive(m);
            return m;
        }

        /// <summary>Sets a URP Unlit/Particles material to transparent additive blending.</summary>
        public static void ConfigureAdditive(Material m)
        {
            if (m.HasProperty("_Surface")) m.SetFloat("_Surface", 1f);
            if (m.HasProperty("_Blend")) m.SetFloat("_Blend", 2f);
            if (m.HasProperty("_SrcBlend")) m.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            if (m.HasProperty("_DstBlend")) m.SetFloat("_DstBlend", (float)BlendMode.One);
            if (m.HasProperty("_SrcBlendAlpha")) m.SetFloat("_SrcBlendAlpha", (float)BlendMode.One);
            if (m.HasProperty("_DstBlendAlpha")) m.SetFloat("_DstBlendAlpha", (float)BlendMode.One);
            if (m.HasProperty("_ZWrite")) m.SetFloat("_ZWrite", 0f);
            m.SetOverrideTag("RenderType", "Transparent");
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            m.DisableKeyword("_ALPHAPREMULTIPLY_ON");
            m.renderQueue = (int)RenderQueue.Transparent;
        }

        /// <summary>Switches a URP Lit material between opaque and alpha-blended (glass) surfaces.</summary>
        public static void SetTransparent(Material m, bool on)
        {
            if (m.HasProperty("_Surface")) m.SetFloat("_Surface", on ? 1f : 0f);
            if (m.HasProperty("_Blend")) m.SetFloat("_Blend", 0f);
            if (m.HasProperty("_SrcBlend")) m.SetFloat("_SrcBlend", on ? (float)BlendMode.SrcAlpha : (float)BlendMode.One);
            if (m.HasProperty("_DstBlend")) m.SetFloat("_DstBlend", on ? (float)BlendMode.OneMinusSrcAlpha : (float)BlendMode.Zero);
            if (m.HasProperty("_SrcBlendAlpha")) m.SetFloat("_SrcBlendAlpha", 1f);
            if (m.HasProperty("_DstBlendAlpha")) m.SetFloat("_DstBlendAlpha", on ? (float)BlendMode.OneMinusSrcAlpha : (float)BlendMode.Zero);
            if (m.HasProperty("_ZWrite")) m.SetFloat("_ZWrite", 1f);
            m.SetOverrideTag("RenderType", on ? "Transparent" : "Opaque");
            if (on) m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT"); else m.DisableKeyword("_SURFACE_TYPE_TRANSPARENT");
            m.DisableKeyword("_ALPHAPREMULTIPLY_ON");
            m.renderQueue = on ? (int)RenderQueue.Transparent - 10 : -1;
        }

        public static void SetLit(Material m, Color color, float metallic, float smoothness, Color emission,
            Texture baseMap = null, Texture emissionMap = null)
        {
            m.color = color;
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", color);
            if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", metallic);
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", smoothness);
            if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", smoothness);
            if (baseMap != null)
            {
                m.mainTexture = baseMap;
                if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", baseMap);
            }
            if (m.HasProperty("_EmissionColor"))
            {
                bool on = emission.maxColorComponent > 0.001f;
                m.SetColor("_EmissionColor", emission);
                if (emissionMap != null) m.SetTexture("_EmissionMap", emissionMap);
                if (on) m.EnableKeyword("_EMISSION");
                m.globalIlluminationFlags = on ? MaterialGlobalIlluminationFlags.RealtimeEmissive : MaterialGlobalIlluminationFlags.EmissiveIsBlack;
            }
        }

        public static void SetUnlit(Material m, Color color, Texture tex = null)
        {
            m.color = color;
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", color);
            if (m.HasProperty("_TintColor")) m.SetColor("_TintColor", color);
            if (tex != null)
            {
                m.mainTexture = tex;
                if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", tex);
            }
        }
    }

    /// <summary>Material templates saved as assets by the scene builder, so their
    /// shaders and keyword variants are included in player builds.</summary>
    [Serializable]
    public sealed class MaterialTemplates
    {
        public Material Lit;
        public Material LitEmissive;
        public Material Unlit;
        public Material Additive;
        public Material Particle;
        /// <summary>Alpha-blended Lit with emission, so the glass variant ships in builds.</summary>
        public Material LitTransparent;
    }

    // ------------------------------------------------------------------
    // The builder
    // ------------------------------------------------------------------
    [DisallowMultipleComponent]
    public sealed class ProceduralDominoBuilder : MonoBehaviour
    {
        public static ProceduralDominoBuilder Instance { get; private set; }

        public MaterialTemplates Templates = new MaterialTemplates();

        public DominoSet Set { get; private set; } = DominoSet.IvoryGold;
        public BoardEnvironment Environment { get; private set; } = BoardEnvironment.GoldenTerrace;
        public ToppleProfile Profile { get; private set; }

        public event Action ThemeChanged;

        // Shared meshes
        public Mesh[] DominoMeshes { get; private set; }
        public Mesh CrownDominoMesh, HubMesh, FloorMesh, SlotFrameMesh, PlateMesh, PylonMesh, CubeMesh,
            GemMesh, CrownMesh, CoilMesh, BarrelMesh, BandMesh, FuseMesh, StoneMesh, ChunkMesh, ChevronMesh,
            PadMesh, QuadMesh, SparkMesh;

        // Shared materials (recoloured on theme change)
        public Material DominoMat, HubMat, StarterMat, GoldMat, FloorAMat, FloorBMat, SlotFloorMat, SlotGlowMat,
            StoneMat, CrystalMat, BarrelMat, BandMat, FuseMat, MetalMat, PadMat, ArrowMat, AbyssMat, TableMat,
            ShelfMat, ParticleMat, TrailMat, SparkMat, FailMat, CharredMat;
        public Material[] GateMats, LaserMats;
        // Rules-v2 joins, board frame and polarity, all driven by the active ThemeDefinition.
        public Material JoinMat, JoinAccentMat, JoinGlowMat, FrameMat, PortalMat, GlassMat, FloorGlassAMat, FloorGlassBMat, PortalTetherMat;
        public Material[] PolarityMats;
        public ThemeDefinition Theme { get; private set; }
        public Mesh RingMesh, DiscMesh;

        private Texture2D faceTex, faceGlowTex, tableTex, dotTex;

        public Texture2D DotTexture => dotTex;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(this);
                return;
            }
            Instance = this;
            EnsureInitialised();
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        private bool initialised;

        public void EnsureInitialised()
        {
            if (initialised) return;
            initialised = true;
            if (Instance == null) Instance = this;
            Profile = ToppleProfile.Simulate(
                DominoGeometry.DominoHeight * DominoGeometry.MetresPerUnit,
                DominoGeometry.DominoThickness * DominoGeometry.MetresPerUnit,
                80.0, 4.6);
            BuildMeshes();
            BuildMaterials();
            ApplyTheme(Set, Environment);
        }

        private void BuildMeshes()
        {
            var dsize = new Vector3(DominoGeometry.DominoWidth, DominoGeometry.DominoHeight, DominoGeometry.DominoThickness);
            DominoMeshes = new Mesh[3];
            for (int v = 0; v < 3; v++)
                DominoMeshes[v] = MeshKit.BeveledBox(dsize, 0.022f, 2, new Vector3(0, dsize.y * 0.5f, 0), v, "Domino" + v);
            var crownSize = new Vector3(0.36f, 0.58f, 0.11f);
            CrownDominoMesh = MeshKit.BeveledBox(crownSize, 0.03f, 2, new Vector3(0, crownSize.y * 0.5f, 0), 0, "CrownDomino");
            HubMesh = MeshKit.BeveledBox(new Vector3(0.16f, 0.5f, 0.16f), 0.03f, 2, new Vector3(0, 0.25f, 0), -1, "Hub");
            FloorMesh = MeshKit.BeveledBox(new Vector3(0.95f, DominoGeometry.TileHeight, 0.95f), 0.045f, 2, new Vector3(0, -DominoGeometry.TileHeight * 0.5f, 0), -1, "Floor");
            SlotFrameMesh = MeshKit.SquareFrame(0.9f, 0.72f, 0.025f, "SlotFrame");
            PlateMesh = MeshKit.BeveledBox(new Vector3(0.46f, 0.05f, 0.46f), 0.02f, 2, new Vector3(0, 0.025f, 0), -1, "Plate");
            PylonMesh = MeshKit.BeveledBox(new Vector3(0.09f, 0.34f, 0.09f), 0.02f, 2, new Vector3(0, 0.17f, 0), -1, "Pylon");
            CubeMesh = MeshKit.BeveledBox(Vector3.one, 0.0f, 1, Vector3.zero, -1, "Cube");
            PadMesh = MeshKit.BeveledBox(new Vector3(0.42f, 0.05f, 0.42f), 0.02f, 2, Vector3.zero, -1, "Pad");
            GemMesh = MeshKit.Gem(0.17f, 0.42f);
            CrownMesh = MeshKit.Crown(0.13f, 0.07f, 0.09f, 5);
            CoilMesh = MeshKit.Coil(0.12f, 0.018f, 0.16f, 3.5f);
            // Round cartoon bomb body.
            BarrelMesh = MeshKit.Lathe(new[] { new Vector2(0.001f, 0.000f), new Vector2(0.063f, 0.010f), new Vector2(0.119f, 0.038f), new Vector2(0.163f, 0.082f), new Vector2(0.191f, 0.138f), new Vector2(0.201f, 0.200f), new Vector2(0.191f, 0.262f), new Vector2(0.163f, 0.318f), new Vector2(0.119f, 0.362f), new Vector2(0.063f, 0.390f), new Vector2(0.001f, 0.400f) }, 20, false, false, "Bomb");
            BandMesh = MeshKit.Lathe(new[] { new Vector2(0.188f, 0f), new Vector2(0.188f, 0.03f) }, 18, false, false, "Band");
            FuseMesh = MeshKit.Cylinder(0.014f, 0.16f, 6, "Fuse");
            StoneMesh = MeshKit.BeveledBox(new Vector3(0.8f, 0.56f, 0.8f), 0.2f, 3, new Vector3(0, 0.26f, 0), -1, "Stone");
            ChunkMesh = MeshKit.BeveledBox(new Vector3(0.2f, 0.16f, 0.18f), 0.04f, 1, Vector3.zero, -1, "Chunk");
            ChevronMesh = MeshKit.Chevron(0.3f, 0.34f, 0.07f, 0.02f);
            QuadMesh = MeshKit.Quad(1f, 1f);
            RingMesh = MeshKit.Lathe(new[] { new Vector2(0.30f, 0f), new Vector2(0.36f, 0.02f), new Vector2(0.36f, 0.05f), new Vector2(0.30f, 0.07f) }, 28, false, false, "Ring");
            // Profile runs outside-in so the lathe normals (and front faces) point up and out.
            DiscMesh = MeshKit.Lathe(new[] { new Vector2(0.38f, 0f), new Vector2(0.38f, 0.03f), new Vector2(0.34f, 0.06f), new Vector2(0.001f, 0.06f) }, 28, false, false, "Disc");
            SparkMesh = MeshKit.Gem(0.05f, 0.1f, "Spark");
        }

        private void BuildMaterials()
        {
            var t = Templates;
            DominoMat = MaterialKit.Lit(t.LitEmissive, true);
            HubMat = MaterialKit.Lit(t.Lit, false);
            StarterMat = MaterialKit.Lit(t.LitEmissive, true);
            GoldMat = MaterialKit.Lit(t.LitEmissive, true);
            FloorAMat = MaterialKit.Lit(t.Lit, false);
            FloorBMat = MaterialKit.Lit(t.Lit, false);
            SlotFloorMat = MaterialKit.Lit(t.Lit, false);
            SlotGlowMat = MaterialKit.Additive(t.Additive);
            StoneMat = MaterialKit.Lit(t.Lit, false);
            CrystalMat = MaterialKit.Lit(t.LitEmissive, true);
            BarrelMat = MaterialKit.Lit(t.Lit, false);
            BandMat = MaterialKit.Lit(t.Lit, false);
            FuseMat = MaterialKit.Lit(t.Lit, false);
            MetalMat = MaterialKit.Lit(t.Lit, false);
            PadMat = MaterialKit.Lit(t.LitEmissive, true);
            ArrowMat = MaterialKit.Unlit(t.Unlit);
            AbyssMat = MaterialKit.Unlit(t.Unlit);
            TableMat = MaterialKit.Unlit(t.Unlit);
            ShelfMat = MaterialKit.Lit(t.Lit, false);
            ParticleMat = MaterialKit.Particle(t.Particle);
            TrailMat = MaterialKit.Particle(t.Particle);
            SparkMat = MaterialKit.Additive(t.Additive);
            FailMat = MaterialKit.Additive(t.Additive);
            CharredMat = MaterialKit.Lit(t.Lit, false);
            GateMats = new Material[CascadeRules.GateColors];
            LaserMats = new Material[CascadeRules.GateColors];
            for (int i = 0; i < GateMats.Length; i++)
            {
                GateMats[i] = MaterialKit.Lit(t.LitEmissive, true);
                LaserMats[i] = MaterialKit.Additive(t.Additive);
            }
            JoinMat = MaterialKit.Lit(t.LitEmissive, true);
            JoinAccentMat = MaterialKit.Lit(t.LitEmissive, true);
            JoinGlowMat = MaterialKit.Additive(t.Additive);
            FrameMat = MaterialKit.Lit(t.Lit, false);
            PortalMat = MaterialKit.Lit(t.LitEmissive, true);
            GlassMat = MaterialKit.Additive(t.Additive);
            PortalTetherMat = MaterialKit.Additive(t.Additive);
            FloorGlassAMat = MaterialKit.Additive(t.Additive);
            FloorGlassBMat = MaterialKit.Additive(t.Additive);
            PolarityMats = new Material[4];
            for (int i = 0; i < PolarityMats.Length; i++) PolarityMats[i] = MaterialKit.Lit(t.LitEmissive, true);
            dotTex = TextureKit.SoftDot();
            MaterialKit.SetUnlit(ParticleMat, Color.white, dotTex);
            MaterialKit.SetUnlit(TrailMat, Color.white, dotTex);
            MaterialKit.SetUnlit(SparkMat, new Color(1f, 0.85f, 0.4f, 1f), dotTex);
            MaterialKit.SetUnlit(FailMat, new Color(1f, 0.2f, 0.25f, 0.9f));
        }

        /// <summary>Recolours every shared material for a domino set and environment.</summary>
        public void ApplyTheme(DominoSet set, BoardEnvironment env)
        {
            Set = set ?? DominoSet.IvoryGold;
            Environment = env ?? BoardEnvironment.GoldenTerrace;
            if (!initialised)
            {
                EnsureInitialised();
                return;
            }
            if (faceTex != null) Destroy(faceTex);
            if (faceGlowTex != null) Destroy(faceGlowTex);
            if (tableTex != null) Destroy(tableTex);
            faceTex = TextureKit.DominoAtlas(Set, out faceGlowTex);
            tableTex = TextureKit.RadialGradient(256, Environment.TableCenter, Environment.TableEdge);

            var hasGlow = Set.PipGlow.maxColorComponent > 0.001f || Set.BodyGlow > 0f;
            MaterialKit.SetLit(DominoMat, Color.white, Set.Metallic, Set.Smoothness,
                hasGlow ? (Set.PipGlow.maxColorComponent > 0.001f ? Set.PipGlow : Set.Body * Set.BodyGlow) : Color.black,
                faceTex, faceGlowTex);
            MaterialKit.SetLit(HubMat, Set.Edge, Mathf.Max(0.3f, Set.Metallic), 0.75f, Color.black);
            MaterialKit.SetLit(StarterMat, Set.Accent, 0.1f, 0.7f, Set.Accent * 0.35f);
            MaterialKit.SetLit(GoldMat, new Color(1f, 0.78f, 0.28f), 1f, 0.86f, new Color(0.35f, 0.22f, 0.03f));
            MaterialKit.SetLit(FloorAMat, Environment.TileA, 0f, 0.35f, Color.black);
            MaterialKit.SetLit(FloorBMat, Environment.TileB, 0f, 0.35f, Color.black);
            MaterialKit.SetLit(SlotFloorMat, Environment.Slot, 0f, 0.6f, Color.black);
            MaterialKit.SetUnlit(SlotGlowMat, Environment.SlotGlow * 0.9f);
            MaterialKit.SetLit(StoneMat, new Color(0.47f, 0.45f, 0.48f), 0f, 0.15f, Color.black);
            MaterialKit.SetLit(CrystalMat, Environment.Crystal, 0.2f, 0.95f, Environment.Crystal * 0.9f);
            MaterialKit.SetLit(BarrelMat, new Color(0.10f, 0.10f, 0.13f), 0.3f, 0.8f, Color.black);
            MaterialKit.SetLit(BandMat, new Color(1f, 0.78f, 0.3f), 0.9f, 0.8f, Color.black);
            MaterialKit.SetLit(FuseMat, new Color(0.22f, 0.18f, 0.16f), 0f, 0.2f, Color.black);
            MaterialKit.SetLit(MetalMat, new Color(0.78f, 0.80f, 0.84f), 0.9f, 0.7f, Color.black);
            MaterialKit.SetLit(PadMat, Set.Accent, 0.2f, 0.6f, Set.Accent * 0.25f);
            MaterialKit.SetUnlit(ArrowMat, Color.Lerp(Set.Accent, Color.white, 0.25f));
            MaterialKit.SetUnlit(AbyssMat, Environment.Abyss);
            MaterialKit.SetUnlit(TableMat, Color.white, tableTex);
            MaterialKit.SetLit(ShelfMat, Environment.TileSide, 0f, 0.4f, Color.black);
            MaterialKit.SetLit(CharredMat, new Color(0.12f, 0.1f, 0.1f), 0f, 0.1f, Color.black);
            for (int i = 0; i < GateMats.Length; i++)
            {
                var c = GatePalette.Colors[i];
                MaterialKit.SetLit(GateMats[i], c, 0.2f, 0.7f, c * 1.4f);
                MaterialKit.SetUnlit(LaserMats[i], new Color(c.r, c.g, c.b, 0.85f) * 1.6f);
            }
            ThemeChanged?.Invoke();
        }

        /// <summary>Applies a domino set and board, then the theme's join, frame, polarity and glass colours.</summary>
        public void ApplyTheme(DominoSet set, BoardEnvironment env, ThemeDefinition theme)
        {
            Theme = theme;
            ApplyTheme(set, env);
            // Downloaded themes may replace the procedural table gradient with a verified image.
            if (theme != null && theme.BackgroundTexture != null && TableMat != null)
                MaterialKit.SetUnlit(TableMat, Color.white, theme.BackgroundTexture);
            if (theme == null || JoinMat == null) return;
            var p = theme.palette;
            var m = theme.material;
            var metal = theme.C(p.joinMetal);
            var accent = theme.C(p.joinAccent);
            // Join look preset: neon tubes glow, chrome glass is a mirror finish, candy gold is warm metal.
            float joinGlow = theme.style.joinLook == "neon_tube" ? 0.9f : theme.style.joinLook == "chrome_glass" ? 0.05f : 0.25f;
            float joinSmooth = theme.style.joinLook == "chrome_glass" ? Mathf.Max(0.95f, m.joinSmoothness) : m.joinSmoothness;
            MaterialKit.SetLit(JoinMat, metal, m.joinMetallic, joinSmooth, metal * (joinGlow * m.joinEmission));
            MaterialKit.SetLit(JoinAccentMat, accent, 0.2f, 0.9f, accent * (0.6f + m.joinEmission));
            MaterialKit.SetUnlit(JoinGlowMat, new Color(accent.r, accent.g, accent.b, 0.55f + m.rimGlow * 0.4f));
            // The frame shows through the hairline gaps between tiles, so a glowing frame
            // (neon) draws grid lines; a matte one (toybox) reads as the wooden tray.
            var frame = theme.C(p.frame);
            MaterialKit.SetLit(FrameMat, frame, m.joinMetallic * 0.2f, m.tileSmoothness, frame * (m.rimGlow * 1.6f));
            var ta = theme.C(p.tileA);
            var tb = theme.C(p.tileB);
            MaterialKit.SetUnlit(FloorGlassAMat, new Color(ta.r, ta.g, ta.b, 0.5f));
            MaterialKit.SetUnlit(FloorGlassBMat, new Color(tb.r, tb.g, tb.b, 0.42f));
            var portal = theme.C(p.polarityMagenta);
            MaterialKit.SetLit(PortalMat, portal, 0.3f, 0.9f, portal * 1.2f);
            MaterialKit.SetUnlit(PortalTetherMat, new Color(portal.r, portal.g, portal.b, 0.85f));
            // Glass preset: frosted see-through dominoes with an iridescent pastel sheen.
            bool glass = theme.style.joinLook == "chrome_glass";
            MaterialKit.SetTransparent(DominoMat, glass);
            if (glass)
            {
                var body = theme.C(p.dominoBody);
                var sheen = Color.Lerp(theme.C(p.polarityCyan), theme.C(p.polarityMagenta), 0.5f);
                // Low metallic keeps the glass bright without reflection probes; the pastel
                // emission sheen gives the iridescent tint.
                MaterialKit.SetLit(DominoMat, new Color(body.r, body.g, body.b, Mathf.Lerp(1f, 0.45f, m.transparency * 1.4f)),
                    0.1f, 0.96f, sheen * 0.38f);
            }
            MaterialKit.SetUnlit(GlassMat, new Color(1f, 1f, 1f, 0.18f + m.transparency * 0.3f));
            var pol = theme.PolarityColors;
            for (int i = 0; i < PolarityMats.Length; i++)
                MaterialKit.SetLit(PolarityMats[i], pol[i], 0.2f, 0.95f, pol[i] * (i == 0 ? 0.1f : 1.1f));
            var goal = theme.C(p.goal);
            MaterialKit.SetLit(CrystalMat, goal, 0.2f, 0.95f, goal * 0.9f);
            var emitter = theme.C(p.emitterA);
            MaterialKit.SetLit(StarterMat, emitter, 0.1f, 0.8f, emitter * 0.6f);
            MaterialKit.SetLit(FloorAMat, theme.C(p.tileA), 0f, m.tileSmoothness, Color.black);
            MaterialKit.SetLit(FloorBMat, theme.C(p.tileB), 0f, m.tileSmoothness, Color.black);
            ThemeChanged?.Invoke();
        }

        /// <summary>Rounded tray frame under the whole board.</summary>
        public GameObject BuildFrame(Transform root, float width, float depth)
        {
            if (KitLibrary.Active(this)) return BuildKitFrame(root, width, depth);
            var mesh = MeshKit.BeveledBox(new Vector3(width + 0.5f, 0.3f, depth + 0.5f), 0.2f, 3, new Vector3(0, -0.15f - DominoGeometry.TileHeight, 0), -1, "Frame");
            return Part("BoardFrame", mesh, FrameMat, root, Vector3.zero, Quaternion.identity, Vector3.one, true);
        }

        /// <summary>Juicy kit border: one edge piece per cell along each side, rounded corners.
        /// Pivots sit on the grid boundary at the kit tile base (0.30 below the tile top).</summary>
        private GameObject BuildKitFrame(Transform root, float width, float depth)
        {
            var frame = new GameObject("KitFrame");
            frame.transform.SetParent(root, false);
            float y = -KitLibrary.TileH, hx = width * 0.5f, hz = depth * 0.5f;
            int cols = Mathf.RoundToInt(width), rows = Mathf.RoundToInt(depth);
            float bs = LookSettings.BorderScale;
            for (int c = 0; c < cols; c++)
            {
                float x = c - hx + 0.5f;
                KitLibrary.Spawn("Border_Edge", frame.transform, new Vector3(x, y, -hz), 0f);
                KitLibrary.Spawn("Border_Edge", frame.transform, new Vector3(x, y, hz), 180f);
            }
            for (int r = 0; r < rows; r++)
            {
                float z = r - hz + 0.5f;
                KitLibrary.Spawn("Border_Edge", frame.transform, new Vector3(-hx, y, z), 90f);
                KitLibrary.Spawn("Border_Edge", frame.transform, new Vector3(hx, y, z), 270f);
            }
            KitLibrary.Spawn("Border_Corner", frame.transform, new Vector3(-hx, y, -hz), 0f);
            KitLibrary.Spawn("Border_Corner", frame.transform, new Vector3(hx, y, -hz), 270f);
            KitLibrary.Spawn("Border_Corner", frame.transform, new Vector3(hx, y, hz), 180f);
            KitLibrary.Spawn("Border_Corner", frame.transform, new Vector3(-hx, y, hz), 90f);
            if (bs < 0.999f)
            {
                // Slimmer border: squash each piece across its thickness (model z), corners in both directions.
                foreach (Transform t in frame.transform)
                {
                    var s = t.localScale;
                    bool corner = t.name.Contains("Corner");
                    t.localScale = new Vector3(corner ? s.x * bs : s.x, s.y, s.z * bs);
                }
            }
            return frame;
        }

        public Color SparkColor => Theme != null ? Theme.C(Theme.palette.spark) : Set.Spark;

        public Material MaterialForFloor(int x, int y) => ((x + y) & 1) == 0 ? FloorAMat : FloorBMat;

        // ------------------------------------------------------------------
        // Object helpers
        // ------------------------------------------------------------------
        public GameObject Part(string name, Mesh mesh, Material mat, Transform parent, Vector3 localPos,
            Quaternion localRot, Vector3 localScale, bool castShadows = true)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = localRot;
            go.transform.localScale = localScale;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = castShadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
            r.receiveShadows = true;
            return go;
        }

        public GameObject Part(string name, Mesh mesh, Material mat, Transform parent, Vector3 localPos)
            => Part(name, mesh, mat, parent, localPos, Quaternion.identity, Vector3.one);

        /// <summary>Builds the visual for a tile and returns its mechanism.</summary>
        public TileMechanism BuildTile(Tile tile, Transform parent, Vector3 position, string name)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = position;
            var mech = go.AddComponent<TileMechanism>();
            mech.Build(this, tile);
            return mech;
        }

        /// <summary>Board floor: one beveled tile per non-chasm cell, abyss under chasms, the table below.</summary>
        public void BuildFloor(Board board, Transform root, Func<int, Vector3> cellToWorld, List<Transform> slotMarkers)
        {
            for (int c = 0; c < board.CellCount; c++)
            {
                var t = board.Tiles[c];
                var pos = cellToWorld(c);
                int x = board.X(c), y = board.Y(c);
                if (t.Kind == TileKind.Void)
                {
                    float abyssY = KitLibrary.Active(this) ? -KitLibrary.TileH - 0.44f : 0.01f - DominoGeometry.TileHeight;
                    Part("Abyss", QuadMesh, AbyssMat, root, pos + Vector3.up * abyssY, Quaternion.identity, Vector3.one * 0.98f, false);
                    continue;
                }
                if (KitLibrary.Active(this))
                {
                    // Slots are gaps in the board: a placed tray piece brings its own bridge deck.
                    if (t.Kind == TileKind.Slot)
                    {
                        Part("Abyss", QuadMesh, AbyssMat, root, pos + Vector3.up * (-KitLibrary.TileH - 0.4f), Quaternion.identity, Vector3.one * 0.98f, false);
                        var km = Part("SlotGlow", SlotFrameMesh, SlotGlowMat, root, pos + Vector3.up * 0.003f, Quaternion.identity, Vector3.one, false);
                        slotMarkers?.Add(km.transform);
                        continue;
                    }
                    var basePos = pos + Vector3.up * -KitLibrary.TileH;
                    KitLibrary.Spawn("Board_Floor", root, basePos, 0f, 1f, false);
                    KitLibrary.Spawn(((x + y) & 1) == 0 ? "Tile_Blue" : "Tile_Green", root, basePos, 0f, 1f, false);
                    continue;
                }
                var mat = t.Kind == TileKind.Slot ? SlotFloorMat : MaterialForFloor(x, y);
                if (t.Kind != TileKind.Slot && Theme != null && Theme.style.tileBevel == "glass")
                    mat = ((x + y) & 1) == 0 ? FloorGlassAMat : FloorGlassBMat;
                Part("Floor", FloorMeshFor(t.Kind == TileKind.Slot), mat, root, pos, Quaternion.identity, Vector3.one, false);
                if (t.Kind == TileKind.Slot)
                {
                    var marker = Part("SlotGlow", SlotFrameMesh, SlotGlowMat, root, pos + Vector3.up * 0.003f, Quaternion.identity, Vector3.one, false);
                    slotMarkers?.Add(marker.transform);
                }
            }
            if (Theme != null && Theme.style.tileBevel == "sharp" && !KitLibrary.Active(this)) BuildGridLines(board, root, cellToWorld);
        }

        // Tile bevel preset: soft = plump candy pillows with visible gaps, sharp = crisp
        // near-flush slabs (neon draws glowing grid lines on the seams), glass = default slab.
        private Mesh floorSoftMesh, floorSharpMesh;

        private Mesh FloorMeshFor(bool slot)
        {
            string bevel = Theme != null ? Theme.style.tileBevel : "soft";
            if (slot || bevel == "glass") return FloorMesh;
            float h = DominoGeometry.TileHeight;
            if (bevel == "sharp")
                return floorSharpMesh != null ? floorSharpMesh : floorSharpMesh = MeshKit.BeveledBox(new Vector3(0.97f, h, 0.97f), 0.012f, 1, new Vector3(0, -h * 0.5f, 0), -1, "FloorSharp");
            return floorSoftMesh != null ? floorSoftMesh : floorSoftMesh = MeshKit.BeveledBox(new Vector3(0.92f, h, 0.92f), 0.1f, 3, new Vector3(0, -h * 0.5f, 0), -1, "FloorSoft");
        }

        /// <summary>Glowing seams between tiles, in both directions, for the neon look.</summary>
        private void BuildGridLines(Board board, Transform root, Func<int, Vector3> cellToWorld)
        {
            var origin = cellToWorld(board.Cell(0, 0)) - new Vector3(0.5f, 0f, 0.5f);
            float w = board.Width, d = board.Height;
            for (int x = 0; x <= board.Width; x++)
                Part("GridLine", CubeMesh, JoinGlowMat, root, origin + new Vector3(x, 0.004f, d * 0.5f), Quaternion.identity, new Vector3(0.035f, 0.004f, d), false);
            for (int y = 0; y <= board.Height; y++)
                Part("GridLine", CubeMesh, JoinGlowMat, root, origin + new Vector3(w * 0.5f, 0.004f, y), Quaternion.identity, new Vector3(w, 0.004f, 0.035f), false);
        }

        public GameObject BuildTable(Transform root, Vector3 centre, float size)
        {
            var table = Part("Table", QuadMesh, TableMat, root, new Vector3(centre.x, DominoGeometry.TableDepth, centre.z),
                Quaternion.identity, new Vector3(size, 1f, size), false);
            return table;
        }

        public GameObject BuildShelf(Transform root, Vector3 centre, float width, float depth = 1.25f)
        {
            var mesh = MeshKit.BeveledBox(new Vector3(width, 0.18f, depth), 0.08f, 3, new Vector3(0, -0.09f, 0), -1, "Shelf");
            return Part("TrayShelf", mesh, ShelfMat, root, centre, Quaternion.identity, Vector3.one, false);
        }
    }
}
