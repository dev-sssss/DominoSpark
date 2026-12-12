// Domino Spark: TileMechanism. The physical model of one board tile or tray
// piece. It lays out its dominoes along the tile's connected sides, then turns
// the simulation's events (topple, light, detonate, shatter, gate open,
// blocked, dead end) into motion. Each domino falls with the rigid-body
// profile and quaternion pivot from ChainReactionEngine.cs, timed by its
// distance along the wave's path through the tile.

using System;
using System.Collections.Generic;
using DominoSpark.Simulation;
using DominoSpark.Visuals;
using UnityEngine;

namespace DominoSpark.Gameplay
{
    /// <summary>Shared cascade clock in seconds since ignition (scaled time).</summary>
    public static class CascadeClock
    {
        public static float Now = -1000f;
        public static float TickSeconds = 0.13f;
    }

    [DisallowMultipleComponent]
    public sealed class TileMechanism : MonoBehaviour
    {
        private const float MidRest = 66f;
        private const float EndRest = 86f;
        private const float WobbleSeconds = 0.4f;

        private sealed class Piece
        {
            public Transform T;
            public Vector3 Base;
            public Quaternion Standing;
            public Vector3 Axis;
            public float HalfThick;
            public float HalfWidth;
            public int Spoke;          // 0..3 side, -1 centre, 4 arc
            public float Radius;       // distance from centre along the spoke
            public int ArcA, ArcB;     // arc end sides
            public float ArcT;         // 0 at side A, 1 at side B
            public float Start = float.MaxValue;
            public Vector3 FallDir;
            public float Rest;
            public float WobbleStart = float.MaxValue;
            public Vector3 WobbleDir;
        }

        public Tile Tile { get; private set; }
        public int RotationSteps { get; private set; }
        public int Cell = -1;
        public bool IsCleared { get; private set; }
        public bool Locked;
        public Transform Content { get; private set; }

        public int CurrentMask => Dirs.RotateCW(Tile.Mask, RotationSteps);
        public TrayPiece AsPiece => new TrayPiece(Tile.Kind, CurrentMask);

        private ProceduralDominoBuilder kit;
        private readonly List<Piece> pieces = new List<Piece>();
        private readonly List<Transform> lasers = new List<Transform>();
        private readonly List<int> laserSides = new List<int>();
        private readonly List<Transform> pylons = new List<Transform>();
        private Transform plate, ring, pad, coil, projectile, barrel, fuseSpark, stone, gem, crownOrnament, failRing, lockBadge;
        private Vector3 projectileBase;
        private float padBaseY = 0.23f;
        private Vector3 gemScale = Vector3.one;
        private Quaternion projectileRot;
        private Vector3 fuseTop, fuseBottom;

        // timeline state
        private float plateAt = float.MaxValue, padAt = float.MaxValue, launchAt = float.MaxValue, landAt = float.MaxValue;
        private Vector3 launchFrom, launchTo;
        private Vector3 launchTravel;
        private float litAt = float.MaxValue, fuseSeconds;
        private float detonateAt = float.MaxValue, shatterAt = float.MaxValue, gateOpenAt = float.MaxValue;
        private float blockedAt = float.MaxValue;
        private int blockedSide = -1;
        private float crownAt = float.MaxValue;
        private bool unreached;

        // tray rotation animation (unscaled)
        private float yawFrom, yawTo, yawStart = -1f;
        private const float YawSeconds = 0.14f;
        private float seed;

        // ------------------------------------------------------------------
        // Construction
        // ------------------------------------------------------------------
        public void Build(ProceduralDominoBuilder builder, Tile tile)
        {
            kit = builder;
            Tile = tile;
            seed = Mathf.Abs(GetInstanceID() % 997) * 0.37f;
            var content = new GameObject("Content").transform;
            content.SetParent(transform, false);
            Content = content;
            switch (tile.Kind)
            {
                case TileKind.Domino: BuildDominoRun(tile.Mask, kit.DominoMat); DecorateRun(tile.Mask); break;
                case TileKind.Starter: BuildStarter(tile.Mask); break;
                case TileKind.Switch: BuildSwitch(tile.Mask, tile.Color); break;
                case TileKind.Gate: BuildGate(tile.Mask, tile.Color); break;
                case TileKind.Booster: BuildBooster(tile.Mask); break;
                case TileKind.Firecracker: BuildFirecracker(); break;
                case TileKind.Stone: BuildStone(); break;
                case TileKind.Crystal: BuildCrystal(); break;
                case TileKind.Crown: BuildCrown(); break;
                case TileKind.Spring: BuildSpring(tile.Mask); break;
                case TileKind.Overpass: BuildOverpass(); break;
                case TileKind.Capacitor: BuildCapacitor(tile.Mask); break;
                case TileKind.Portal: BuildPortal(tile.Mask); break;
                case TileKind.Prism: BuildPrism(tile.Mask, tile.Color); break;
                case TileKind.Overdrive: BuildOverdrive(tile.Mask); break;
                case TileKind.Cracked: BuildCracked(); break;
                case TileKind.Pulse: BuildPulse(tile.Mask); break;
                case TileKind.Turntable: BuildTurntable(tile.Mask); break;
            }
            if (KitLibrary.Active(kit)) ApplyKit(tile);
            // Trigger: used only for touch picking, so cosmetic debris passes through.
            var col = gameObject.AddComponent<BoxCollider>();
            col.isTrigger = true;
            col.center = new Vector3(0, 0.25f, 0);
            col.size = new Vector3(0.96f, 0.6f, 0.96f);
            var fr = kit.Part("FailRing", kit.SlotFrameMesh, kit.FailMat, transform, new Vector3(0, 0.01f, 0), Quaternion.identity, Vector3.one * 1.04f, false);
            failRing = fr.transform;
            failRing.gameObject.SetActive(false);
            ResetState();
        }

        // ------------------------------------------------------------------
        // Juicy kit models (KitLibrary). The procedural parts stay in place, hidden,
        // so every animation reference keeps working; dominoes stay visible.
        // ------------------------------------------------------------------
        private static float YawOf(int side) => side * 90f;

        private void HideProceduralOrnaments()
        {
            foreach (var r in Content.GetComponentsInChildren<MeshRenderer>(true))
            {
                string n = r.gameObject.name;
                if (n == "Domino" || n == "Projectile" || n.StartsWith("Kit_")) continue;
                r.enabled = false;
            }
        }

        private void ApplyKit(Tile tile)
        {
            int m = tile.Mask;
            int axis = Dirs.Has(m, 0) ? 0 : 1;
            string model = null;
            float yaw = 0f, scale = 1f;
            Vector3 at = Vector3.zero;
            switch (tile.Kind)
            {
                case TileKind.Domino:
                {
                    int n = Dirs.PopCount(m);
                    HideProceduralOrnaments();
                    if (n == 3)
                    {
                        model = "Join_Splitter2";
                        int missing = 0;
                        for (int d = 0; d < 4; d++) if (!Dirs.Has(m, d)) missing = d;
                        yaw = YawOf(Dirs.Opp[missing]) + 180f; // Y stem on the side opposite the missing arm
                    }
                    else if (n == 4) model = "Join_TriFork";
                    break;
                }
                case TileKind.Starter:
                {
                    HideProceduralOrnaments();
                    int d = Math.Max(0, Dirs.SingleDir(m));
                    model = "Piece_Start";
                    at = -SideVec(d) * 0.28f + SideVec((d + 1) % 4) * 0.27f;
                    scale = 0.55f;
                    break;
                }
                case TileKind.Crystal: HideProceduralOrnaments(); model = "Piece_Goal"; break;
                case TileKind.Firecracker: HideProceduralOrnaments(); model = "Join_Bomb"; break;
                case TileKind.Spring: HideProceduralOrnaments(); model = "Join_Spring"; yaw = YawOf(Math.Max(0, Dirs.SingleDir(m))); break;
                case TileKind.Overpass: HideProceduralOrnaments(); model = "Join_Overpass"; break;
                case TileKind.Capacitor: HideProceduralOrnaments(); model = "Join_Capacitor"; break;
                case TileKind.Portal: HideProceduralOrnaments(); model = "Join_Portal"; break;
                case TileKind.Overdrive: HideProceduralOrnaments(); model = "Join_Overdrive"; yaw = YawOf(axis); break;
                case TileKind.Pulse: HideProceduralOrnaments(); model = "Join_Pulse"; yaw = YawOf(axis); break;
                case TileKind.Turntable: HideProceduralOrnaments(); model = "Join_Turntable"; yaw = YawOf(axis); break;
            }
            if (model != null) KitLibrary.Spawn(model, Content, at, yaw, scale);
        }

        /// <summary>Tray pieces are bridge pieces: with the kit they ride on a bridge deck that fills the slot gap.</summary>
        public void AddBridgeDeck()
        {
            if (!KitLibrary.Active(kit)) return;
            KitLibrary.Spawn("Bridge_Blue", transform, new Vector3(0f, -KitLibrary.TileH, 0f), 0f);
        }

        private static Vector3 SideVec(int side) => new Vector3(Dirs.DX[side], 0f, Dirs.DY[side]);

        private Piece AddDomino(Vector3 basePos, Vector3 axis, Material mat, Mesh mesh, int spoke, float radius)
        {
            axis.y = 0f;
            axis.Normalize();
            var rot = Quaternion.LookRotation(axis, Vector3.up);
            var go = kit.Part("Domino", mesh, mat, Content, basePos, rot, Vector3.one);
            bool kitDomino = KitLibrary.Active(kit) && mesh != kit.CrownDominoMesh && KitLibrary.MeshOf("Domino") != null;
            if (kitDomino)
            {
                go.GetComponent<MeshFilter>().sharedMesh = KitLibrary.MeshOf("Domino");
                go.GetComponent<MeshRenderer>().sharedMaterials = KitLibrary.MaterialsOf("Domino");
                go.transform.localScale = Vector3.one * KitLibrary.ScaleFix;
            }
            var p = new Piece
            {
                T = go.transform,
                Base = basePos,
                Standing = rot,
                Axis = axis,
                HalfThick = kitDomino ? 0.06f : DominoGeometry.DominoThickness * 0.5f,
                HalfWidth = kitDomino ? 0.22f : DominoGeometry.DominoWidth * 0.5f,
                Spoke = spoke,
                Radius = radius,
            };
            pieces.Add(p);
            return p;
        }

        private Mesh RandomDominoMesh()
        {
            int i = Mathf.Abs((GetInstanceID() * 7 + pieces.Count * 13) % 3);
            return kit.DominoMeshes[i];
        }

        private void BuildDominoRun(int mask, Material mat)
        {
            int count = Dirs.PopCount(mask);
            float r = DominoGeometry.SpokeOffset;
            if (count == 2 && mask != 5 && mask != 10)
            {
                // Corner: three dominoes on a quarter arc around the shared corner.
                int a = -1, b = -1;
                for (int d = 0; d < 4; d++)
                {
                    if (!Dirs.Has(mask, d)) continue;
                    if (a < 0) a = d; else b = d;
                }
                var va = SideVec(a) * 0.5f;
                var vb = SideVec(b) * 0.5f;
                var corner = va + vb;
                float startAng = Mathf.Atan2(va.z - corner.z, va.x - corner.x);
                float endAng = Mathf.Atan2(vb.z - corner.z, vb.x - corner.x);
                float delta = Mathf.DeltaAngle(startAng * Mathf.Rad2Deg, endAng * Mathf.Rad2Deg) * Mathf.Deg2Rad;
                // Two per tile (compact look) sit a quarter of the way in from each end, so the
                // spacing matches across tile edges; three per tile keep the original layout.
                float[] ts = LookSettings.DominoesPerTile == 2 ? new[] { 0.25f, 0.75f } : new[] { 0.2f, 0.5f, 0.8f };
                foreach (float t in ts)
                {
                    float ang = startAng + delta * t;
                    var pos = corner + new Vector3(Mathf.Cos(ang), 0, Mathf.Sin(ang)) * 0.5f;
                    var tangent = new Vector3(-Mathf.Sin(ang), 0, Mathf.Cos(ang)) * Mathf.Sign(delta);
                    var p = AddDomino(pos, tangent, mat, RandomDominoMesh(), 4, 0f);
                    p.ArcA = a;
                    p.ArcB = b;
                    p.ArcT = t;
                }
                return;
            }
            if (count == 2)
            {
                int a = Dirs.Has(mask, 0) ? 0 : 1;
                int b = Dirs.Opp[a];
                if (LookSettings.DominoesPerTile == 2)
                {
                    // Half a tile apart, and half a tile to the next tile's first domino.
                    AddDomino(SideVec(a) * 0.25f, SideVec(a), mat, RandomDominoMesh(), a, 0.25f);
                    AddDomino(SideVec(b) * 0.25f, SideVec(b), mat, RandomDominoMesh(), b, 0.25f);
                    return;
                }
                AddDomino(SideVec(a) * r, SideVec(a), mat, RandomDominoMesh(), a, r);
                AddDomino(Vector3.zero, SideVec(a), mat, RandomDominoMesh(), -1, 0f);
                AddDomino(SideVec(b) * r, SideVec(b), mat, RandomDominoMesh(), b, r);
                return;
            }
            if (count == 1)
            {
                int a = Dirs.SingleDir(mask);
                AddDomino(SideVec(a) * 0.22f, SideVec(a), mat, RandomDominoMesh(), a, 0.22f);
                return;
            }
            // T-split or cross: a hub post feeds every spoke.
            var hubGo = kit.Part("Hub", kit.HubMesh, kit.HubMat, Content, Vector3.zero);
            pieces.Add(new Piece
            {
                T = hubGo.transform, Base = Vector3.zero, Standing = Quaternion.identity, Axis = Vector3.forward,
                HalfThick = 0.08f, HalfWidth = 0.08f, Spoke = -1, Radius = 0f,
            });
            for (int d = 0; d < 4; d++)
                if (Dirs.Has(mask, d)) AddDomino(SideVec(d) * r, SideVec(d), mat, RandomDominoMesh(), d, r);
        }

        /// <summary>Splitters and tri-forks get a glowing cyan Y/trident hub; corners a curved rail with chevrons.</summary>
        private void DecorateRun(int mask)
        {
            int count = Dirs.PopCount(mask);
            if (count >= 3)
            {
                kit.Part("HubPad", kit.DiscMesh, kit.JoinAccentMat, Content, new Vector3(0, 0.002f, 0), Quaternion.identity, new Vector3(0.6f, 1.6f, 0.6f), false);
                for (int d = 0; d < 4; d++)
                    if (Dirs.Has(mask, d))
                        kit.Part("Prong", kit.CubeMesh, kit.JoinGlowMat, Content, SideVec(d) * 0.25f + Vector3.up * 0.05f, Quaternion.LookRotation(SideVec(d), Vector3.up), new Vector3(0.16f, 0.08f, 0.5f), false);
            }
            else if (count == 2 && mask != 5 && mask != 10)
            {
                int a = -1, b = -1;
                for (int d = 0; d < 4; d++) { if (!Dirs.Has(mask, d)) continue; if (a < 0) a = d; else b = d; }
                var corner = (SideVec(a) + SideVec(b)) * 0.5f;
                for (int k = 0; k < 5; k++)
                {
                    float t = (k + 0.5f) / 5f;
                    var from = SideVec(a) * 0.5f - corner;
                    var to = SideVec(b) * 0.5f - corner;
                    var v = Vector3.Slerp(from, to, t);
                    kit.Part("Rail", kit.CubeMesh, kit.JoinMat, Content, corner + v * 0.74f + Vector3.up * 0.04f, Quaternion.LookRotation(Vector3.Cross(Vector3.up, v), Vector3.up), new Vector3(0.07f, 0.08f, 0.18f), false);
                    kit.Part("Rail", kit.CubeMesh, kit.JoinMat, Content, corner + v * 0.26f + Vector3.up * 0.04f, Quaternion.LookRotation(Vector3.Cross(Vector3.up, v), Vector3.up), new Vector3(0.07f, 0.08f, 0.08f), false);
                }
            }
        }

        private void BuildStarter(int mask)
        {
            int d = Math.Max(0, Dirs.SingleDir(mask));
            var dir = SideVec(d);
            kit.Part("StarterBase", kit.PlateMesh, kit.HubMat, Content, -dir * 0.12f);
            AddDomino(-dir * 0.12f + Vector3.up * 0.05f, dir, kit.StarterMat, kit.DominoMeshes[0], d, 0f).Base = -dir * 0.12f + Vector3.up * 0.05f;
            var arrow = kit.Part("Arrow", kit.ChevronMesh, kit.ArrowMat, Content, dir * 0.27f + Vector3.up * 0.002f,
                Quaternion.LookRotation(dir, Vector3.up), Vector3.one, false);
            arrow.name = "IgniteArrow";
            var em = dir * -0.28f + SideVec((d + 1) % 4) * 0.27f;
            kit.Part("EmitterBase", kit.PlateMesh, kit.HubMat, Content, em, Quaternion.identity, new Vector3(0.75f, 2.2f, 0.75f));
            kit.Part("EmitterRing", kit.RingMesh, kit.JoinGlowMat, Content, em + Vector3.up * 0.11f, Quaternion.identity, new Vector3(0.6f, 1f, 0.6f), false);
            kit.Part("Emitter", kit.GemMesh, kit.StarterMat, Content, em + Vector3.up * 0.42f, Quaternion.identity, new Vector3(1.15f, 1.8f, 1.15f));
        }

        private void BuildSwitch(int mask, int color)
        {
            var col = Mathf.Clamp(color, 0, kit.GateMats.Length - 1);
            int count = Dirs.PopCount(mask);
            Vector3 platePos = Vector3.zero;
            if (count == 1)
            {
                int a = Dirs.SingleDir(mask);
                platePos = -SideVec(a) * 0.08f;
                AddDomino(SideVec(a) * 0.3f, SideVec(a), kit.DominoMat, RandomDominoMesh(), a, 0.3f);
            }
            else
            {
                for (int d = 0; d < 4; d++)
                    if (Dirs.Has(mask, d)) AddDomino(SideVec(d) * 0.36f, SideVec(d), kit.DominoMat, RandomDominoMesh(), d, 0.36f);
            }
            plate = kit.Part("SwitchPlate", kit.PlateMesh, kit.GateMats[col], Content, platePos).transform;
            ring = kit.Part("SwitchRing", kit.SlotFrameMesh, kit.LaserMats[col], Content, platePos + Vector3.up * 0.004f,
                Quaternion.identity, Vector3.one * 0.62f, false).transform;
        }

        private void BuildGate(int mask, int color)
        {
            var col = Mathf.Clamp(color, 0, kit.GateMats.Length - 1);
            BuildDominoRun(mask, kit.DominoMat);
            for (int d = 0; d < 4; d++)
            {
                if (!Dirs.Has(mask, d)) continue;
                var side = SideVec(d);
                var across = new Vector3(side.z, 0, -side.x);
                var edge = side * 0.45f;
                for (int s = -1; s <= 1; s += 2)
                {
                    var py = kit.Part("Pylon", kit.PylonMesh, kit.GateMats[col], Content, edge + across * (0.4f * s));
                    pylons.Add(py.transform);
                }
                var beam = kit.Part("Laser", kit.CubeMesh, kit.LaserMats[col], Content, edge + Vector3.up * 0.2f,
                    Quaternion.LookRotation(across, Vector3.up), new Vector3(0.025f, 0.11f, 0.8f), false);
                lasers.Add(beam.transform);
                laserSides.Add(d);
            }
        }

        private void BuildBooster(int mask)
        {
            int d = Math.Max(0, Dirs.SingleDir(mask));
            var dir = SideVec(d);
            kit.Part("BoosterBase", kit.PlateMesh, kit.MetalMat, Content, Vector3.zero);
            coil = kit.Part("Coil", kit.CoilMesh, kit.MetalMat, Content, new Vector3(0, 0.05f, 0)).transform;
            var tilt = Quaternion.AngleAxis(-14f, Vector3.Cross(Vector3.up, dir));
            pad = kit.Part("Pad", kit.PadMesh, kit.PadMat, Content, new Vector3(0, 0.23f, 0), tilt, Vector3.one).transform;
            kit.Part("Arrow", kit.ChevronMesh, kit.ArrowMat, pad, new Vector3(0, 0.026f, 0.02f), Quaternion.LookRotation(dir, Vector3.up), Vector3.one * 0.8f, false);
            // The projectile domino rides the pad; it is not part of the fall list.
            var proj = kit.Part("Projectile", kit.DominoMeshes[1], kit.DominoMat, Content, new Vector3(0, 0.255f, 0) - dir * 0.08f,
                Quaternion.LookRotation(dir, Vector3.up), Vector3.one);
            projectile = proj.transform;
            projectileBase = projectile.localPosition;
            projectileRot = projectile.localRotation;
        }

        private void BuildFirecracker()
        {
            var bombRoot = new GameObject("BombRoot").transform;
            bombRoot.SetParent(Content, false);
            bombRoot.localScale = Vector3.one * 1.65f;
            kit.Part("BombBase", kit.PlateMesh, kit.HubMat, Content, Vector3.zero, Quaternion.identity, new Vector3(1.6f, 1f, 1.6f));
            barrel = kit.Part("Barrel", kit.BarrelMesh, kit.BarrelMat, bombRoot, new Vector3(0, 0.05f / 1.65f, 0)).transform;
            kit.Part("BandLow", kit.BandMesh, kit.BandMat, barrel, new Vector3(0, 0.07f, 0));
            kit.Part("BandHigh", kit.BandMesh, kit.BandMat, barrel, new Vector3(0, 0.28f, 0));
            kit.Part("Lid", kit.PlateMesh, kit.BandMat, barrel, new Vector3(0, 0.375f, 0), Quaternion.identity, new Vector3(0.62f, 0.6f, 0.62f));
            kit.Part("Fuse", kit.FuseMesh, kit.FuseMat, barrel, new Vector3(0, 0.38f, 0), Quaternion.Euler(0, 0, 16f), Vector3.one);
            fuseBottom = new Vector3(0, 0.39f, 0);
            fuseTop = fuseBottom + Quaternion.Euler(0, 0, 16f) * new Vector3(0, 0.16f, 0);
            fuseSpark = kit.Part("FuseSpark", kit.SparkMesh, kit.SparkMat, barrel, fuseTop, Quaternion.identity, Vector3.one * 1.6f, false).transform;
            fuseSpark.gameObject.SetActive(false);
        }

        private void BuildStone()
        {
            float yaw = (seed * 57.3f) % 360f;
            stone = kit.Part("Stone", kit.StoneMesh, kit.StoneMat, Content, Vector3.zero, Quaternion.Euler(0, yaw, 0), Vector3.one).transform;
            kit.Part("Crack", kit.CubeMesh, kit.CharredMat, stone, new Vector3(0.05f, 0.4f, 0f), Quaternion.Euler(0, 35f, 0), new Vector3(0.36f, 0.02f, 0.025f), false);
            kit.Part("Crack2", kit.CubeMesh, kit.CharredMat, stone, new Vector3(-0.1f, 0.3f, 0.395f), Quaternion.Euler(0, 0, 60f), new Vector3(0.2f, 0.02f, 0.02f), false);
        }

        private void BuildCrystal()
        {
            kit.Part("Pedestal", kit.PlateMesh, kit.HubMat, Content, Vector3.zero, Quaternion.identity, new Vector3(1.8f, 2.6f, 1.8f));
            kit.Part("PedestalTop", kit.PlateMesh, kit.CrystalMat, Content, new Vector3(0, 0.13f, 0), Quaternion.identity, new Vector3(1.45f, 0.8f, 1.45f));
            kit.Part("GoalRing", kit.RingMesh, kit.GoldMat, Content, new Vector3(0, 0.16f, 0), Quaternion.identity, new Vector3(0.95f, 1.2f, 0.95f));
            var gemMat = Tile.Color > 0 && kit.PolarityMats != null ? kit.PolarityMats[Mathf.Clamp(Tile.Color, 0, 3)] : kit.CrystalMat;
            gem = kit.Part("Crystal", kit.GemMesh, gemMat, Content, new Vector3(0, 0.5f, 0), Quaternion.identity, new Vector3(1.6f, 2.1f, 1.6f)).transform;
            gemScale = gem.localScale;
        }

        // ------------------------------------------------------------------
        // Rules-v2 joins. Each keeps a domino run where the wave passes through, so
        // the shared Topple animation works, and adds its own procedural ornament.
        // ------------------------------------------------------------------
        // Join models fill most of the cell, sit raised on a plinth and read at 11x16.
        private Transform Plinth(Material mat, float size = 0.86f)
        {
            return kit.Part("Plinth", kit.PlateMesh, mat, Content, Vector3.zero, Quaternion.identity, new Vector3(size / 0.46f, 1.4f, size / 0.46f)).transform;
        }

        private void Chevrons(int side, Material mat, float from = 0.12f, int count = 2)
        {
            var dir = SideVec(side);
            for (int i = 0; i < count; i++)
                kit.Part("Chevron", kit.ChevronMesh, mat, Content, dir * (from + i * 0.16f) + Vector3.up * 0.08f,
                    Quaternion.LookRotation(dir, Vector3.up), Vector3.one * 0.7f, false);
        }

        private void BuildSpring(int mask)
        {
            int d = Math.Max(0, Dirs.SingleDir(mask));
            var dir = SideVec(d);
            Plinth(kit.HubMat);
            coil = kit.Part("Spring", kit.CoilMesh, kit.JoinMat, Content, new Vector3(0, 0.07f, 0), Quaternion.identity, new Vector3(2.9f, 3.2f, 2.9f)).transform;
            var tilt = Quaternion.AngleAxis(-22f, Vector3.Cross(Vector3.up, dir));
            pad = kit.Part("Ramp", kit.PadMesh, kit.JoinAccentMat, Content, new Vector3(0, 0.6f, 0), tilt, new Vector3(1.75f, 1.4f, 1.75f)).transform;
            padBaseY = 0.6f;
            kit.Part("Arrow", kit.ChevronMesh, kit.ArrowMat, pad, new Vector3(0, 0.03f, 0.02f), Quaternion.LookRotation(dir, Vector3.up), Vector3.one * 0.9f, false);
            for (int i = 1; i <= 6; i++)
            {
                float u = i / 7f;
                var at = dir * (u * 3f * BoardGridManager.CellSize) + Vector3.up * (0.6f + Mathf.Sin(u * Mathf.PI) * 1.2f);
                kit.Part("ArcDot", kit.SparkMesh, kit.JoinGlowMat, Content, at, Quaternion.identity, Vector3.one * 1.2f, false);
            }
            var proj = kit.Part("Projectile", kit.DominoMeshes[1], kit.DominoMat, Content, new Vector3(0, 0.64f, 0) - dir * 0.08f,
                Quaternion.LookRotation(dir, Vector3.up), Vector3.one * 0.8f);
            projectile = proj.transform;
            projectileBase = projectile.localPosition;
            projectileRot = projectile.localRotation;
        }

        private void BuildOverpass()
        {
            // Recessed channel under a raised glass-and-gold arch.
            kit.Part("Channel", kit.CubeMesh, kit.AbyssMat, Content, new Vector3(0, 0.004f, 0), Quaternion.identity, new Vector3(0.34f, 0.01f, 0.96f), false);
            for (int k = 0; k < 7; k++)
            {
                float a = Mathf.Lerp(-80f, 80f, k / 6f) * Mathf.Deg2Rad;
                var pos = new Vector3(Mathf.Sin(a) * 0.46f, Mathf.Cos(a) * 0.6f, 0f);
                foreach (float z in new[] { -0.32f, 0.32f })
                    kit.Part("Arch", kit.CubeMesh, kit.JoinMat, Content, pos + new Vector3(0, 0, z), Quaternion.Euler(0, 0, -a * Mathf.Rad2Deg), new Vector3(0.16f, 0.09f, 0.09f));
            }
            kit.Part("Deck", kit.CubeMesh, kit.GlassMat, Content, new Vector3(0f, 0.6f, 0f), Quaternion.identity, new Vector3(0.6f, 0.05f, 0.66f), false);
            kit.Part("DeckGlow", kit.CubeMesh, kit.JoinGlowMat, Content, new Vector3(0f, 0.635f, 0f), Quaternion.identity, new Vector3(0.6f, 0.01f, 0.1f), false);
            foreach (float z in new[] { -0.32f, 0.32f })
                kit.Part("Handrail", kit.CubeMesh, kit.JoinMat, Content, new Vector3(0f, 0.74f, z), Quaternion.identity, new Vector3(0.62f, 0.05f, 0.05f));
            for (int s2 = 1; s2 < 4; s2 += 2) Chevrons(s2, kit.ArrowMat, 0.3f, 1);
            for (int s2 = 0; s2 < 4; s2 += 2) Chevrons(s2, kit.JoinGlowMat, 0.3f, 1);
        }

        private void BuildCapacitor(int mask)
        {
            Plinth(kit.HubMat);
            coil = kit.Part("Coil", kit.CoilMesh, kit.JoinMat, Content, new Vector3(0, 0.07f, 0), Quaternion.identity, new Vector3(2.2f, 3.0f, 2.2f)).transform;
            kit.Part("Dome", kit.GemMesh, kit.GlassMat, Content, new Vector3(0, 0.07f, 0), Quaternion.identity, new Vector3(2.4f, 1.8f, 2.4f), false);
            kit.Part("DomeBase", kit.RingMesh, kit.JoinMat, Content, new Vector3(0, 0.06f, 0), Quaternion.identity, new Vector3(1.3f, 1.6f, 1.3f));
            ring = kit.Part("ChargeRing", kit.RingMesh, kit.JoinGlowMat, Content, new Vector3(0, 0.1f, 0), Quaternion.identity, Vector3.one * 1.3f, false).transform;
            for (int d = 0; d < 4; d++) if (Dirs.Has(mask, d)) Chevrons(d, kit.ArrowMat, 0.34f, 1);
        }

        private void BuildPortal(int mask)
        {
            int d = Math.Max(0, Dirs.SingleDir(mask));
            Plinth(kit.HubMat, 0.9f);
            kit.Part("PortalRim", kit.RingMesh, kit.JoinMat, Content, new Vector3(0, 0.06f, 0), Quaternion.identity, new Vector3(1.3f, 1.8f, 1.3f));
            pad = kit.Part("Vortex", kit.DiscMesh, kit.PortalMat, Content, new Vector3(0, 0.06f, 0), Quaternion.identity, new Vector3(1.1f, 1.2f, 1.1f)).transform;
            ring = kit.Part("Swirl", kit.RingMesh, kit.JoinGlowMat, Content, new Vector3(0, 0.15f, 0), Quaternion.identity, Vector3.one * 1.0f, false).transform;
            kit.Part("SwirlInner", kit.RingMesh, kit.JoinGlowMat, ring, new Vector3(0, 0.03f, 0), Quaternion.Euler(0, 40f, 0), Vector3.one * 0.55f, false);
            kit.Part("VortexEye", kit.PlateMesh, kit.AbyssMat, pad, new Vector3(0, 0.06f, 0), Quaternion.Euler(0, 45f, 0), new Vector3(0.38f, 0.3f, 0.38f), false);
            for (int k = 0; k < 6; k++)
            {
                float a = k * 60f * Mathf.Deg2Rad;
                kit.Part("Mote", kit.SparkMesh, kit.JoinGlowMat, ring, new Vector3(Mathf.Cos(a) * 0.28f, 0.06f + k * 0.03f, Mathf.Sin(a) * 0.28f), Quaternion.identity, Vector3.one * 1.4f, false);
            }
            kit.Part("Exit", kit.ChevronMesh, kit.ArrowMat, Content, new Vector3(0, 0.09f, 0) + SideVec(d) * 0.3f, Quaternion.LookRotation(SideVec(d), Vector3.up), Vector3.one * 0.8f, false);
        }

        private void BuildPrism(int mask, int color)
        {
            Plinth(kit.HubMat, 0.7f);
            var mat = kit.PolarityMats[Mathf.Clamp(color, 0, 3)];
            gem = kit.Part("Prism", kit.GemMesh, mat, Content, new Vector3(0, 0.36f, 0), Quaternion.Euler(0, 30f, 0), new Vector3(1.9f, 1.5f, 1.9f)).transform;
            gemScale = gem.localScale;
            for (int d = 0; d < 4; d++) if (Dirs.Has(mask, d)) Chevrons(d, kit.ArrowMat, 0.36f, 1);
        }

        private void BuildOverdrive(int mask)
        {
            int a = Dirs.Has(mask, 0) ? 0 : 1;
            var along = SideVec(a);
            var across = SideVec((a + 1) % 4);
            kit.Part("Bed", kit.CubeMesh, kit.HubMat, Content, new Vector3(0, 0.05f, 0), Quaternion.LookRotation(along, Vector3.up), new Vector3(0.72f, 0.1f, 0.96f));
            for (int side = -1; side <= 1; side += 2)
            {
                kit.Part("Rail", kit.CubeMesh, kit.JoinMat, Content, across * (side * 0.3f) + Vector3.up * 0.2f,
                    Quaternion.LookRotation(along, Vector3.up), new Vector3(0.1f, 0.12f, 0.98f));
                foreach (float e in new[] { -0.4f, 0.4f })
                    kit.Part("Post", kit.CubeMesh, kit.JoinMat, Content, across * (side * 0.3f) + along * e + Vector3.up * 0.15f,
                        Quaternion.identity, new Vector3(0.13f, 0.3f, 0.13f));
            }
            // Lightning zig-zag down the middle.
            for (int i = 0; i < 4; i++)
                kit.Part("Bolt", kit.CubeMesh, kit.JoinAccentMat, Content, along * (-0.3f + i * 0.2f) + across * (i % 2 == 0 ? -0.06f : 0.06f) + Vector3.up * 0.2f,
                    Quaternion.LookRotation(along, Vector3.up) * Quaternion.Euler(0, i % 2 == 0 ? 35f : -35f, 0), new Vector3(0.07f, 0.05f, 0.28f), false);
            Chevrons(a, kit.ArrowMat, 0.2f, 1);
            Chevrons(Dirs.Opp[a], kit.ArrowMat, 0.2f, 1);
        }

        private void BuildCracked()
        {
            BuildStone();
            stone.localScale = new Vector3(0.95f, 0.85f, 0.95f);
            for (int k = 0; k < 3; k++)
                kit.Part("Fissure", kit.CubeMesh, kit.JoinGlowMat, stone, new Vector3(-0.15f + k * 0.15f, 0.57f, 0f), Quaternion.Euler(0, -40f + k * 50f, 0), new Vector3(0.45f, 0.02f, 0.035f), false);
        }

        private void BuildPulse(int mask)
        {
            Plinth(kit.HubMat, 0.6f);
            kit.Part("Core", kit.GemMesh, kit.JoinAccentMat, Content, new Vector3(0, 0.07f, 0), Quaternion.identity, new Vector3(1.5f, 1.3f, 1.5f));
            ring = kit.Part("Shockwave", kit.RingMesh, kit.JoinGlowMat, Content, new Vector3(0, 0.06f, 0), Quaternion.identity, Vector3.one * 1.3f, false).transform;
            kit.Part("Shockwave2", kit.RingMesh, kit.JoinGlowMat, Content, new Vector3(0, 0.1f, 0), Quaternion.identity, Vector3.one * 0.85f, false);
            int a = Dirs.Has(mask, 0) ? 0 : 1;
            Chevrons((a + 1) % 4, kit.JoinGlowMat, 0.3f, 1);
            Chevrons((a + 3) % 4, kit.JoinGlowMat, 0.3f, 1);
            Chevrons(a, kit.ArrowMat, 0.3f, 1);
        }

        private void BuildTurntable(int mask)
        {
            plate = kit.Part("Dial", kit.DiscMesh, kit.JoinMat, Content, Vector3.zero, Quaternion.identity, new Vector3(1.2f, 2.6f, 1.2f)).transform;
            for (int k = 0; k < 12; k++)
            {
                float ang = k * 30f;
                var dir = Quaternion.Euler(0, ang, 0) * Vector3.forward;
                kit.Part("Tooth", kit.CubeMesh, kit.JoinMat, plate, dir * 0.47f + Vector3.up * 0.03f, Quaternion.Euler(0, ang, 0), new Vector3(0.1f, 0.05f, 0.1f));
            }
            ring = kit.Part("CyanRing", kit.RingMesh, kit.JoinAccentMat, Content, new Vector3(0, 0.16f, 0), Quaternion.identity, new Vector3(0.9f, 1.5f, 0.9f), false).transform;
            int a = Dirs.Has(mask, 0) ? 0 : 1;
            kit.Part("Bar", kit.CubeMesh, kit.JoinAccentMat, Content, new Vector3(0, 0.2f, 0), Quaternion.LookRotation(SideVec(a), Vector3.up), new Vector3(0.12f, 0.06f, 0.7f), false);
            kit.Part("Knob", kit.GemMesh, kit.JoinMat, Content, new Vector3(0, 0.2f, 0), Quaternion.identity, new Vector3(0.9f, 0.5f, 0.9f));
            Chevrons(a, kit.ArrowMat, 0.36f, 1);
            Chevrons(Dirs.Opp[a], kit.ArrowMat, 0.36f, 1);
        }

        private void BuildCrown()
        {
            var p = AddDomino(Vector3.zero, Vector3.forward, kit.GoldMat, kit.CrownDominoMesh, -1, 0f);
            p.HalfThick = 0.055f;
            p.HalfWidth = 0.18f;
            crownOrnament = kit.Part("Crown", kit.CrownMesh, kit.GoldMat, Content, new Vector3(0, 0.74f, 0)).transform;
        }

        // ------------------------------------------------------------------
        // Rotation (tray pieces)
        // ------------------------------------------------------------------
        public void SetRotation(int steps, bool animate)
        {
            RotationSteps = ((steps % 4) + 4) % 4;
            float target = RotationSteps * 90f;
            if (!animate)
            {
                Content.localRotation = Quaternion.Euler(0, target, 0);
                yawStart = -1f;
                return;
            }
            yawFrom = Content.localEulerAngles.y;
            yawTo = yawFrom + Mathf.DeltaAngle(yawFrom, target);
            yawStart = Time.unscaledTime;
        }

        /// <summary>Shows or hides the gold "locked" frame used for ad-placed bridges.</summary>
        public void SetLocked(bool locked)
        {
            Locked = locked;
            if (locked && lockBadge == null)
                lockBadge = kit.Part("LockFrame", kit.SlotFrameMesh, kit.GoldMat, transform, new Vector3(0, 0.006f, 0),
                    Quaternion.identity, Vector3.one * 1.06f, false).transform;
            if (lockBadge != null) lockBadge.gameObject.SetActive(locked);
        }

        public void RotateClockwise() => SetRotation(RotationSteps + 1, true);

        // ------------------------------------------------------------------
        // Cascade events
        // ------------------------------------------------------------------
        private int LocalSide(int worldSide) => ((worldSide - RotationSteps) % 4 + 4) % 4;
        private Vector3 LocalVec(int worldSide) => SideVec(LocalSide(worldSide));

        // Build-time scales of the animated parts, so resets and animations keep each model's size.
        private Vector3 plateBase = Vector3.one, padBase = Vector3.one, coilBase = Vector3.one, ringBase = Vector3.one;
        private bool basesCaptured;

        public void ResetState()
        {
            if (!basesCaptured)
            {
                basesCaptured = true;
                if (plate != null) plateBase = plate.localScale;
                if (pad != null) padBase = pad.localScale;
                if (coil != null) coilBase = coil.localScale;
                if (ring != null) ringBase = ring.localScale;
            }
            IsCleared = false;
            unreached = false;
            plateAt = padAt = launchAt = landAt = litAt = detonateAt = shatterAt = gateOpenAt = blockedAt = crownAt = float.MaxValue;
            blockedSide = -1;
            foreach (var p in pieces)
            {
                p.Start = float.MaxValue;
                p.WobbleStart = float.MaxValue;
                p.T.localPosition = p.Base;
                p.T.localRotation = p.Standing;
                p.T.gameObject.SetActive(true);
            }
            if (projectile != null)
            {
                projectile.gameObject.SetActive(true);
                projectile.localPosition = projectileBase;
                projectile.localRotation = projectileRot;
                projectile.localScale = Vector3.one;
            }
            if (barrel != null)
            {
                barrel.gameObject.SetActive(true);
                barrel.localScale = Vector3.one;
                barrel.localPosition = Vector3.zero;
                fuseSpark.gameObject.SetActive(false);
            }
            if (stone != null) { stone.gameObject.SetActive(true); stone.localScale = Vector3.one; }
            if (gem != null) { gem.gameObject.SetActive(true); gem.localScale = gemScale; }
            if (crownOrnament != null) { crownOrnament.localPosition = new Vector3(0, 0.74f, 0); crownOrnament.localScale = Vector3.one; }
            for (int i = 0; i < lasers.Count; i++) lasers[i].localScale = new Vector3(0.025f, 0.11f, 0.8f);
            foreach (var py in pylons) py.localPosition = new Vector3(py.localPosition.x, 0f, py.localPosition.z);
            if (plate != null) plate.localScale = plateBase;
            if (pad != null) pad.localScale = padBase;
            if (coil != null) coil.localScale = coilBase;
            if (ring != null) ring.localScale = ringBase;
            if (failRing != null) failRing.gameObject.SetActive(false);
        }

        /// <summary>The tile falls. <paramref name="travelDir"/> is the world direction of the wave
        /// (for the starter, its output). <paramref name="continues"/> reports whether a world
        /// side leads on into more dominoes (decides how flat the last domino lands).</summary>
        public void Topple(float t0, int travelDir, Func<int, bool> continues)
        {
            IsCleared = true;
            float tick = CascadeClock.TickSeconds;
            int entry = Tile.Kind == TileKind.Starter ? -1 : LocalSide(Dirs.Opp[travelDir]);
            int mask = Tile.Mask;
            var travel = LocalVec(travelDir);
            int mainOut = -1;
            if (entry >= 0 && Dirs.Has(mask, Dirs.Opp[entry])) mainOut = Dirs.Opp[entry];
            else
            {
                for (int d = 0; d < 4; d++)
                    if (Dirs.Has(mask, d) && d != entry) { mainOut = d; break; }
            }
            Func<int, bool> cont = localSide => continues == null || continues((localSide + RotationSteps) % 4);

            foreach (var p in pieces)
            {
                float frac;
                Vector3 dir;
                float rest = MidRest;
                if (Tile.Kind == TileKind.Starter)
                {
                    frac = 0f;
                    dir = SideVec(Dirs.SingleDir(mask));
                }
                else if (Tile.Kind == TileKind.Crown)
                {
                    frac = 0.4f;
                    dir = travel;
                    rest = 90f;
                }
                else if (p.Spoke == 4)
                {
                    bool fromA = entry == p.ArcA;
                    frac = fromA ? p.ArcT : 1f - p.ArcT;
                    dir = p.Axis * (fromA ? 1f : -1f);
                    int exit = fromA ? p.ArcB : p.ArcA;
                    if (frac > 0.7f && !cont(exit)) rest = EndRest;
                }
                else if (p.Spoke == -1)
                {
                    frac = 0.5f;
                    dir = mainOut >= 0 ? SideVec(mainOut) : travel;
                }
                else if (p.Spoke == entry)
                {
                    frac = Mathf.Clamp01(0.5f - p.Radius);
                    dir = travel;
                }
                else
                {
                    frac = Mathf.Clamp01(0.5f + p.Radius);
                    dir = SideVec(p.Spoke);
                    if (!cont(p.Spoke)) rest = EndRest;
                }
                p.Start = t0 + frac * tick * 0.92f;
                p.FallDir = dir;
                p.Rest = rest;
            }

            switch (Tile.Kind)
            {
                case TileKind.Switch:
                    plateAt = t0 + tick * 0.6f;
                    break;
                case TileKind.Booster:
                    padAt = t0;
                    break;
                case TileKind.Crown:
                    crownAt = t0 + tick * 0.4f;
                    break;
            }
        }

        /// <summary>Booster flight: the projectile leaves the pad and strikes the landing tile.</summary>
        public void Launch(float t0, Vector3 landingWorld, int travelDir)
        {
            float tick = CascadeClock.TickSeconds;
            launchAt = t0 + tick * 0.3f;
            landAt = t0 + tick * CascadeRules.BoosterDelay - tick * 0.05f;
            launchFrom = projectile.position;
            var tv = new Vector3(Dirs.DX[travelDir], 0, Dirs.DY[travelDir]);
            launchTo = landingWorld - tv * 0.42f + Vector3.up * 0.05f;
            launchTravel = tv;
        }

        public void Light(float t0, float fuse)
        {
            litAt = t0;
            fuseSeconds = fuse;
        }

        public void Detonate(float t0)
        {
            IsCleared = true;
            detonateAt = t0;
        }

        public void Shatter(float t0)
        {
            IsCleared = true;
            shatterAt = t0;
        }

        public void OpenGate(float t0) => gateOpenAt = Mathf.Min(gateOpenAt, t0);

        public void Blocked(float t0, int travelDir)
        {
            blockedAt = t0;
            blockedSide = LocalSide(Dirs.Opp[travelDir]);
            Wobble(t0, travelDir);
        }

        /// <summary>A wave strikes the tile from a side it cannot use: the nearest domino rocks and settles.</summary>
        public void Wobble(float t0, int travelDir)
        {
            var travel = LocalVec(travelDir);
            Piece best = null;
            float bestDot = float.MaxValue;
            foreach (var p in pieces)
            {
                float d = Vector3.Dot(p.Base, travel);
                if (d < bestDot) { bestDot = d; best = p; }
            }
            if (best == null) return;
            best.WobbleStart = t0;
            best.WobbleDir = travel;
        }

        public void SetUnreached(bool on)
        {
            unreached = on;
            if (failRing != null) failRing.gameObject.SetActive(on);
        }

        public Vector3 WorldCentre => transform.position + Vector3.up * 0.25f;

        // ------------------------------------------------------------------
        // Animation
        // ------------------------------------------------------------------
        private void Update()
        {
            if (yawStart >= 0f)
            {
                float u = Mathf.Clamp01((Time.unscaledTime - yawStart) / YawSeconds);
                float e = 1f - (1f - u) * (1f - u);
                Content.localRotation = Quaternion.Euler(0, Mathf.LerpUnclamped(yawFrom, yawTo, e + Mathf.Sin(u * Mathf.PI) * 0.08f), 0);
                if (u >= 1f)
                {
                    Content.localRotation = Quaternion.Euler(0, RotationSteps * 90f, 0);
                    yawStart = -1f;
                }
            }

            float now = CascadeClock.Now;
            var profile = kit != null ? kit.Profile : null;
            foreach (var p in pieces)
            {
                if (now >= p.Start && profile != null)
                {
                    float t = now - p.Start;
                    float baseAngle = profile.AngleAt(t) / profile.RestAngle * p.Rest * Mathf.Deg2Rad;
                    float over = t - profile.Duration;
                    if (over > 0f && over < 0.25f)
                        baseAngle -= Mathf.Sin(over * 38f) * Mathf.Exp(-over * 18f) * 5f * Mathf.Deg2Rad;
                    ApplyPose(p, p.FallDir, baseAngle);
                }
                else if (now >= p.WobbleStart && now < p.WobbleStart + WobbleSeconds)
                {
                    float u = (now - p.WobbleStart) / WobbleSeconds;
                    float ang = Mathf.Sin(u * Mathf.PI * 2.2f) * (1f - u) * 16f * Mathf.Deg2Rad;
                    if (ang >= 0f) ApplyPose(p, p.WobbleDir, ang);
                    else ApplyPose(p, -p.WobbleDir, -ang);
                }
                else if (p.T.localRotation != p.Standing && now < p.Start)
                {
                    p.T.localPosition = p.Base;
                    p.T.localRotation = p.Standing;
                }
            }

            AnimateParts(now);
        }

        private void ApplyPose(Piece p, Vector3 fallDir, float angle)
        {
            var axisPerp = Vector3.Cross(Vector3.up, p.Axis);
            float half = Mathf.Abs(Vector3.Dot(fallDir, p.Axis)) * p.HalfThick + Mathf.Abs(Vector3.Dot(fallDir, axisPerp)) * p.HalfWidth;
            ToppleKinematics.Evaluate(
                new Float3(p.Base.x, p.Base.y, p.Base.z),
                new Quat(p.Standing.x, p.Standing.y, p.Standing.z, p.Standing.w),
                new Float3(fallDir.x, 0f, fallDir.z), half, angle,
                out var pos, out var rot, new Float3(0, 0, 0));
            p.T.localPosition = new Vector3(pos.X, pos.Y, pos.Z);
            p.T.localRotation = new Quaternion(rot.X, rot.Y, rot.Z, rot.W);
        }

        private void AnimateParts(float now)
        {
            float tick = CascadeClock.TickSeconds;
            if (gem != null && gem.gameObject.activeSelf)
            {
                gem.localPosition = new Vector3(0, 0.36f + Mathf.Sin(Time.time * 2.2f + seed) * 0.03f, 0);
                gem.localRotation = Quaternion.Euler(0, Time.time * 50f + seed * 30f, 0);
                if (now >= shatterAt)
                {
                    float u = (now - shatterAt) / 0.08f;
                    gem.localScale = gemScale * Mathf.Max(0f, 1f + u * 0.4f - u * u * 1.4f);
                    if (u >= 1f) gem.gameObject.SetActive(false);
                }
            }
            if (stone != null && stone.gameObject.activeSelf && now >= shatterAt)
            {
                float u = (now - shatterAt) / 0.06f;
                stone.localScale = Vector3.one * Mathf.Max(0f, 1f - u);
                if (u >= 1f) stone.gameObject.SetActive(false);
            }
            if (crownOrnament != null)
            {
                if (now >= crownAt)
                {
                    float u = now - crownAt;
                    float h = 0.74f + Mathf.Min(u, 0.6f) * 1.4f - Mathf.Max(0f, u - 0.6f) * 0.2f;
                    crownOrnament.localPosition = new Vector3(0, h, 0);
                    crownOrnament.localRotation = Quaternion.Euler(0, u * 540f, 0);
                    crownOrnament.localScale = Vector3.one * (1f + Mathf.Min(u, 0.5f) * 0.8f);
                }
                else
                {
                    crownOrnament.localRotation = Quaternion.Euler(0, Time.time * 40f, 0);
                    crownOrnament.localPosition = new Vector3(0, 0.74f + Mathf.Sin(Time.time * 2f) * 0.025f, 0);
                }
            }
            if (plate != null)
            {
                float press = now >= plateAt ? Mathf.Clamp01((now - plateAt) / (tick * 0.5f)) : 0f;
                plate.localScale = Vector3.Scale(plateBase, new Vector3(1f, 1f - 0.6f * press, 1f));
                if (ring != null)
                    ring.localScale = ringBase * (1f + (press > 0f ? Mathf.Sin(Mathf.Clamp01((now - plateAt) / 0.35f) * Mathf.PI) * 0.56f : 0f));
            }
            if (lasers.Count > 0)
            {
                float open = now >= gateOpenAt ? Mathf.Clamp01((now - gateOpenAt) / 0.18f) : 0f;
                for (int i = 0; i < lasers.Count; i++)
                {
                    float flicker = 1f + Mathf.Sin(Time.time * 40f + i * 2f) * 0.08f;
                    float zap = (blockedSide == laserSides[i] && now >= blockedAt && now < blockedAt + 0.3f)
                        ? 1f + Mathf.Sin((now - blockedAt) / 0.3f * Mathf.PI) * 2.5f : 1f;
                    float len = 0.8f * (1f - open);
                    lasers[i].localScale = new Vector3(0.025f * flicker * zap, 0.11f * (1f - open * 0.5f), Mathf.Max(0.0001f, len));
                }
                foreach (var py in pylons)
                    py.localPosition = new Vector3(py.localPosition.x, -0.16f * open, py.localPosition.z);
            }
            if (pad != null && coil != null && projectile != null)
            {
                float u = now >= padAt ? (now - padAt) / tick : -1f;
                float squash = u < 0f ? 0f : u < 0.3f ? u / 0.3f : Mathf.Max(0f, 1f - (u - 0.3f) * 3f);
                float snap = u >= 0.3f && u < 0.7f ? Mathf.Sin((u - 0.3f) / 0.4f * Mathf.PI) : 0f;
                coil.localScale = Vector3.Scale(coilBase, new Vector3(1f, 1f - 0.5f * squash + 0.4f * snap, 1f));
                pad.localPosition = new Vector3(0, padBaseY - 0.08f * squash + 0.07f * snap, 0);
            }
            else if (pad != null && ring != null)
            {
                // Portal vortex: a slow swirl.
                ring.localRotation = Quaternion.Euler(0f, Time.time * 90f + seed * 40f, 0f);
            }
            if (projectile != null && now >= launchAt)
            {
                float flight = Mathf.Max(0.05f, landAt - launchAt);
                float u = (now - launchAt) / flight;
                if (u <= 1f)
                {
                    var pos = Vector3.Lerp(launchFrom, launchTo, u) + Vector3.up * (4f * u * (1f - u) * 1.1f);
                    projectile.position = pos;
                    var spinAxis = Vector3.Cross(Vector3.up, launchTravel);
                    projectile.rotation = Quaternion.AngleAxis(u * 300f, spinAxis) * Quaternion.LookRotation(launchTravel, Vector3.up);
                }
                else
                {
                    float v = (now - landAt) / 0.25f;
                    projectile.position = launchTo;
                    projectile.rotation = Quaternion.AngleAxis(84f, Vector3.Cross(Vector3.up, launchTravel)) * Quaternion.LookRotation(launchTravel, Vector3.up);
                    projectile.localScale = Vector3.one * Mathf.Clamp01(1f - v);
                    if (v >= 1f) projectile.gameObject.SetActive(false);
                }
            }
            if (barrel != null && barrel.gameObject.activeSelf)
            {
                if (now >= litAt && now < detonateAt)
                {
                    float u = Mathf.Clamp01((now - litAt) / Mathf.Max(0.05f, fuseSeconds));
                    fuseSpark.gameObject.SetActive(true);
                    fuseSpark.localPosition = Vector3.Lerp(fuseTop, fuseBottom, u);
                    fuseSpark.localScale = Vector3.one * (1.4f + Mathf.Sin(Time.time * 60f) * 0.5f);
                    float shake = u * u * 0.025f;
                    barrel.localPosition = new Vector3(Mathf.Sin(Time.time * 73f) * shake, 0, Mathf.Cos(Time.time * 61f) * shake);
                    barrel.localScale = Vector3.one * (1f + u * u * 0.12f);
                }
                if (now >= detonateAt)
                {
                    float u = (now - detonateAt) / 0.06f;
                    barrel.localScale = Vector3.one * (1.15f + u * 0.4f);
                    if (u >= 1f) barrel.gameObject.SetActive(false);
                }
            }
            if (unreached && failRing != null)
            {
                failRing.localScale = Vector3.one * (1.0f + Mathf.Sin(Time.unscaledTime * 6f) * 0.06f);
            }
        }
    }
}
