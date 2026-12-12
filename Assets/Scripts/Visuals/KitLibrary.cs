// Domino Spark: KitLibrary. Loads the Blender-made Juicy kit (Resources/Kit/*.fbx and
// T_*.png, see _design_spec/kit/KIT_SPEC.md) and spawns its models with shared materials.
// Kit rules: 1 unit = 1 tile, tiles are 0.30 tall, pieces stand on the tile top, north = +Z.
// Plug and play per theme: every piece is looked up first in Resources/Kit/<themeId>/<name>,
// then in the default kit Resources/Kit/<name>, and a piece missing from both falls back to
// the procedural look. Juicy Toybox always uses the kit; another theme switches to the kit as
// soon as its own Kit/<themeId>/ folder holds at least one model, so replacing one join for one
// theme means dropping one FBX into that folder. Textures follow the same lookup (T_<name>).

using System.Collections.Generic;
using DominoSpark.Meta;
using UnityEngine;
using UnityEngine.Rendering;

namespace DominoSpark.Visuals
{
    public static class KitLibrary
    {
        public const float TileH = 0.30f;

        private struct Model
        {
            public Mesh Mesh;
            public string[] Slots;
        }

        private static readonly Dictionary<string, Model> models = new Dictionary<string, Model>();
        private static readonly Dictionary<string, Model> themed = new Dictionary<string, Model>();   // "<theme>/<name>"
        private static readonly Dictionary<string, bool> themeHasKit = new Dictionary<string, bool>();
        private static readonly Dictionary<string, Material> materials = new Dictionary<string, Material>();
        private static bool loaded, available;
        private static float yawFix;      // added to every kit yaw so the kit's north lines up with +Z
        private static float scaleFix = 1f;
        private static ProceduralDominoBuilder owner;

        private static readonly string[] Names =
        {
            "Tile_Blue", "Tile_Green", "Board_Floor", "Border_Edge", "Border_Corner", "Domino",
            "Join_Splitter2", "Join_TriFork", "Join_Bomb", "Join_Spring", "Join_Overpass", "Join_Capacitor",
            "Join_Portal", "Join_Overdrive", "Join_Pulse", "Join_Turntable", "Bridge_Blue", "Bridge_Green",
            "Piece_Start", "Piece_Goal", "Piece_Slot",
        };

        // name -> (sRGB colour, metallic, roughness, emission colour, emission strength, transparent)
        private static readonly Dictionary<string, (string col, float metal, float rough, string emis, float es, bool glass)> Palette =
            new Dictionary<string, (string, float, float, string, float, bool)>
            {
                { "M_Gold", ("#E5AE47", 1f, 0.22f, null, 0f, false) },
                { "M_Ivory", ("#F7EFDD", 0f, 0.32f, null, 0f, false) },
                { "M_Cream", ("#F3E2C3", 0f, 0.45f, null, 0f, false) },
                { "M_Coral", ("#F26B55", 0f, 0.30f, null, 0f, false) },
                { "M_CyanGlow", ("#38D6FF", 0f, 0.15f, "#38D6FF", 1.6f, false) },
                { "M_CoralGlow", ("#FF5E5B", 0f, 0.08f, "#FF4D4D", 1.2f, false) },
                { "M_Glass", ("#FFFFFF", 0f, 0.04f, null, 0f, true) },
                { "M_BlackGloss", ("#1E2130", 0f, 0.18f, null, 0f, false) },
                { "M_Copper", ("#D07A3A", 1f, 0.30f, null, 0f, false) },
                { "M_Purple", ("#8A4BEA", 0f, 0.25f, null, 0f, false) },
                { "M_Red", ("#E7443B", 0f, 0.30f, null, 0f, false) },
                { "M_Silver", ("#DDE3EE", 1f, 0.15f, null, 0f, false) },
                { "M_OrangeGlow", ("#FFA43A", 0f, 0.30f, "#FF8A1F", 2.2f, false) },
                { "M_Navy", ("#2E3F5E", 0f, 0.40f, null, 0f, false) },
                { "M_TileBlue", ("#5FB8EC", 0f, 0.50f, null, 0f, false) },
                { "M_TileGreen", ("#6BD093", 0f, 0.50f, null, 0f, false) },
                { "M_DominoIvory", ("#F7EFDD", 0f, 0.32f, null, 0f, false) },
                { "M_DominoGold", ("#E3AC45", 1f, 0.25f, null, 0f, false) },
            };

        // Baked base-colour textures: material name -> (texture, roughness)
        private static readonly Dictionary<string, (string tex, float rough)> Textured =
            new Dictionary<string, (string, float)>
            {
                { "M_Tile_Blue", ("T_Tile_Blue", 0.5f) },
                { "M_Tile_Green", ("T_Tile_Green", 0.5f) },
                { "M_Board_Floor", ("T_Board_Floor", 0.8f) },
                { "M_Border_Edge", ("T_Border_Edge", 0.42f) },
                { "M_Border_Corner", ("T_Border_Corner", 0.42f) },
            };

        /// <summary>True when the kit is installed and the active theme uses it (Juicy Toybox,
        /// or any theme with its own Kit/&lt;themeId&gt;/ folder).</summary>
        public static bool Active(ProceduralDominoBuilder b)
        {
            if (b == null) return false;
            EnsureLoaded(b);
            owner = b;
            if (!available) return false;
            string id = ThemeId;
            return id == ThemeLibrary.DefaultId || ThemeHasKit(id);
        }

        private static string ThemeId => owner != null && owner.Theme != null && !string.IsNullOrEmpty(owner.Theme.id)
            ? owner.Theme.id : ThemeLibrary.DefaultId;

        private static bool ThemeHasKit(string id)
        {
            if (themeHasKit.TryGetValue(id, out bool has)) return has;
            has = Resources.LoadAll<GameObject>("Kit/" + id).Length > 0;
            themeHasKit[id] = has;
            if (has) Debug.Log("Kit: theme '" + id + "' has its own kit pieces");
            return has;
        }

        /// <summary>The model for a piece in the active theme: theme override, else the default kit.</summary>
        private static bool TryModel(string name, out Model md)
        {
            string key = ThemeId + "/" + name;
            if (!themed.TryGetValue(key, out md))
            {
                md = LoadModel("Kit/" + key);
                themed[key] = md;
            }
            if (md.Mesh != null) return true;
            return models.TryGetValue(name, out md) && md.Mesh != null;
        }

        private static Model LoadModel(string path)
        {
            var go = Resources.Load<GameObject>(path);
            if (go == null) return default;
            var mf = go.GetComponentInChildren<MeshFilter>();
            var mr = go.GetComponentInChildren<MeshRenderer>();
            if (mf == null || mf.sharedMesh == null) return default;
            var slots = new string[mr != null ? mr.sharedMaterials.Length : 1];
            for (int i = 0; i < slots.Length; i++)
                slots[i] = mr != null && mr.sharedMaterials[i] != null ? Clean(mr.sharedMaterials[i].name) : "M_Ivory";
            // Bake the imported child transform (axis conversion) into a copy of the mesh.
            return new Model { Mesh = Bake(mf.sharedMesh, mf.transform), Slots = slots };
        }

        private static void EnsureLoaded(ProceduralDominoBuilder b)
        {
            if (loaded) return;
            loaded = true;
            owner = b;
            foreach (var n in Names)
            {
                var md = LoadModel("Kit/" + n);
                if (md.Mesh == null) { Debug.LogWarning("Kit: missing model " + n); continue; }
                models[n] = md;
            }
            available = models.ContainsKey("Domino") && models.ContainsKey("Tile_Blue") && models.ContainsKey("Border_Edge");
            if (!available) { Debug.LogWarning("Kit: not installed, using procedural visuals"); return; }
            // Calibrate from known shapes: a tile is 0.96 wide; the border edge sits south of its pivot.
            var tb = models["Tile_Blue"].Mesh.bounds;
            if (tb.size.x > 0.01f) scaleFix = 0.96f / tb.size.x;
            var eb = models["Border_Edge"].Mesh.bounds;
            yawFix = eb.center.z > 0f ? 180f : 0f;
            var cb = models.ContainsKey("Border_Corner") ? models["Border_Corner"].Mesh.bounds : default;
            Debug.Log($"Kit: loaded {models.Count} models, scaleFix={scaleFix:0.###}, yawFix={yawFix}, tile={tb.size}, edgeCentre={eb.center}, cornerCentre={cb.center}");
        }

        private static string Clean(string n)
        {
            int i = n.IndexOf(' ');
            if (i > 0) n = n.Substring(0, i);
            i = n.IndexOf('.');
            if (i > 0) n = n.Substring(0, i);
            return n;
        }

        private static Mesh Bake(Mesh src, Transform t)
        {
            var m = Object.Instantiate(src);
            m.name = src.name + "_kit";
            var mat = t.localToWorldMatrix;   // includes the importer's axis conversion on the root
            if (mat.isIdentity) return m;
            var v = m.vertices;
            var nrm = m.normals;
            for (int i = 0; i < v.Length; i++) v[i] = mat.MultiplyPoint3x4(v[i]);
            var nm = mat.inverse.transpose;
            for (int i = 0; i < nrm.Length; i++) nrm[i] = nm.MultiplyVector(nrm[i]).normalized;
            m.vertices = v;
            m.normals = nrm;
            m.RecalculateBounds();
            return m;
        }

        public static Mesh MeshOf(string name) => TryModel(name, out var md) ? md.Mesh : null;

        public static Material[] MaterialsOf(string name)
        {
            if (!TryModel(name, out var md)) return null;
            var arr = new Material[md.Slots.Length];
            for (int i = 0; i < arr.Length; i++) arr[i] = Mat(md.Slots[i]);
            return arr;
        }

        public static float ScaleFix => scaleFix;

        /// <summary>Spawns a kit model. yaw: 0 = model north faces +Z, 90 = faces east (+X).</summary>
        public static GameObject Spawn(string name, Transform parent, Vector3 localPos, float yaw, float scale = 1f, bool castShadows = true)
        {
            if (!TryModel(name, out var md)) return null;
            var go = new GameObject("Kit_" + name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = Quaternion.Euler(0f, yaw + yawFix, 0f);
            go.transform.localScale = Vector3.one * (scale * scaleFix);
            go.AddComponent<MeshFilter>().sharedMesh = md.Mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterials = MaterialsOf(name);
            r.shadowCastingMode = castShadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
            r.receiveShadows = true;
            return go;
        }

        private static Material Mat(string name)
        {
            // Textured materials are cached per theme so a theme can ship its own T_<name>.png.
            string key = Textured.ContainsKey(name) ? ThemeId + "/" + name : name;
            if (materials.TryGetValue(key, out var m)) return m;
            var t = owner != null ? owner.Templates : null;
            if (Textured.TryGetValue(name, out var tx))
            {
                m = MaterialKit.Lit(t != null ? t.Lit : null, false);
                var tex = Resources.Load<Texture2D>("Kit/" + ThemeId + "/" + tx.tex);
                if (tex == null) tex = Resources.Load<Texture2D>("Kit/" + tx.tex);
                MaterialKit.SetLit(m, Color.white, 0f, 1f - tx.rough, Color.black, tex);
            }
            else
            {
                if (!Palette.TryGetValue(name, out var p)) p = Palette["M_Ivory"];
                bool emissive = p.emis != null;
                m = MaterialKit.Lit(t != null ? (p.glass && t.LitTransparent != null ? t.LitTransparent : emissive ? t.LitEmissive : t.Lit) : null, emissive);
                ColorUtility.TryParseHtmlString(p.col, out var c);
                var e = Color.black;
                if (emissive && ColorUtility.TryParseHtmlString(p.emis, out var ec)) e = ec * p.es;
                if (p.glass) c.a = 0.32f;
                MaterialKit.SetLit(m, c, p.metal, 1f - p.rough, e);
                if (p.glass) MaterialKit.SetTransparent(m, true);
            }
            m.name = "Kit_" + name;
            m.enableInstancing = true;
            materials[key] = m;
            return m;
        }
    }
}
