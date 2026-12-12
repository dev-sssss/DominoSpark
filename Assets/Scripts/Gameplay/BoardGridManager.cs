// Domino Spark: BoardGridManager. Owns the board's world layout: the cell to
// world mapping (board centred on the origin, y = 0 is the floor top, +z is
// north), the floor and table, one TileMechanism per fixed tile, the bridge
// slots and whatever tray piece currently sits in each of them.

using System.Collections.Generic;
using DominoSpark.Simulation;
using DominoSpark.Visuals;
using UnityEngine;

namespace DominoSpark.Gameplay
{
    [DisallowMultipleComponent]
    public sealed class BoardGridManager : MonoBehaviour
    {
        public const float CellSize = DominoGeometry.Cell;

        public ProceduralDominoBuilder Builder;

        public Board Board { get; private set; }
        public LevelDefinition Level { get; private set; }
        public Bounds WorldBounds { get; private set; }

        private Transform root;
        private TileMechanism[] fixedMechs = new TileMechanism[0];
        private TileMechanism[] slotPieces = new TileMechanism[0];
        private readonly List<Transform> slotMarkers = new List<Transform>();
        private int hoverSlot = -1;
        private bool hoverValid;

        public int SlotCount => Board == null ? 0 : Board.SlotCells.Length;

        private void Awake()
        {
            if (Builder == null) Builder = GetComponent<ProceduralDominoBuilder>();
        }

        // ------------------------------------------------------------------
        // Coordinates
        // ------------------------------------------------------------------
        public Vector3 CellToWorldUnclamped(int x, int y)
        {
            float w = Board != null ? Board.Width : 1, h = Board != null ? Board.Height : 1;
            return new Vector3((x - (w - 1) * 0.5f) * CellSize, 0f, (y - (h - 1) * 0.5f) * CellSize);
        }

        public Vector3 CellToWorld(int cell) => CellToWorldUnclamped(Board.X(cell), Board.Y(cell));

        /// <summary>Cell under a world point on the floor plane, or -1 when off the board.</summary>
        public int WorldToCell(Vector3 p)
        {
            if (Board == null) return -1;
            int x = Mathf.RoundToInt(p.x / CellSize + (Board.Width - 1) * 0.5f);
            int y = Mathf.RoundToInt(p.z / CellSize + (Board.Height - 1) * 0.5f);
            return Board.InBounds(x, y) ? Board.Cell(x, y) : -1;
        }

        public Tile TileAt(int cell) => Board.Tiles[cell];

        public Vector3 SlotWorld(int slot) => CellToWorld(Board.SlotCells[slot]);

        // ------------------------------------------------------------------
        // Construction
        // ------------------------------------------------------------------
        public void Build(LevelDefinition level)
        {
            Clear();
            Level = level;
            Board = level.Board;
            Builder.EnsureInitialised();
            root = new GameObject("Board").transform;
            root.SetParent(transform, false);

            slotMarkers.Clear();
            Builder.BuildFloor(Board, root, CellToWorld, slotMarkers);
            float span = Mathf.Max(Board.Width, Board.Height) * CellSize + 14f;
            Builder.BuildTable(root, Vector3.zero, span);
            Builder.BuildFrame(root, Board.Width * CellSize, Board.Height * CellSize);

            fixedMechs = new TileMechanism[Board.CellCount];
            for (int c = 0; c < Board.CellCount; c++)
            {
                var t = Board.Tiles[c];
                if (t.Kind == TileKind.Empty || t.Kind == TileKind.Void || t.Kind == TileKind.Slot) continue;
                var mech = Builder.BuildTile(t, root, CellToWorld(c), $"{t.Kind}_{Board.X(c)}_{Board.Y(c)}");
                mech.Cell = c;
                fixedMechs[c] = mech;
            }
            slotPieces = new TileMechanism[Board.SlotCells.Length];
            BuildPortalTethers();

            // Invisible ground for cosmetic stone debris (tiles themselves use trigger colliders).
            var ground = new GameObject("DebrisGround").AddComponent<BoxCollider>();
            ground.transform.SetParent(root, false);
            ground.center = new Vector3(0f, -0.05f, 0f);
            ground.size = new Vector3(Board.Width * CellSize + 2f, 0.1f, Board.Height * CellSize + 2f);

            float halfW = Board.Width * CellSize * 0.5f, halfH = Board.Height * CellSize * 0.5f;
            // Include the rounded frame so it never touches the screen edge.
            // The Juicy kit border is wider (0.52 per side) than the procedural frame.
            float frameX = KitLibrary.Active(Builder) ? 1.5f : 0.9f, frameZ = KitLibrary.Active(Builder) ? 1.3f : 0.6f;
            if (KitLibrary.Active(Builder) && LookSettings.Compact) { frameX = 0.95f; frameZ = 0.85f; }
            var b = new Bounds(new Vector3(0f, 0.2f, 0f), new Vector3(halfW * 2f + frameX, 0.9f, halfH * 2f + frameZ));
            WorldBounds = b;
        }

        /// <summary>Paired portals (same colour) get an arcing dotted particle tether between them.</summary>
        private void BuildPortalTethers()
        {
            for (int a = 0; a < Board.CellCount; a++)
            {
                if (Board.Tiles[a].Kind != TileKind.Portal) continue;
                for (int b = a + 1; b < Board.CellCount; b++)
                {
                    if (Board.Tiles[b].Kind != TileKind.Portal || Board.Tiles[b].Color != Board.Tiles[a].Color) continue;
                    Vector3 pa = CellToWorld(a), pb = CellToWorld(b);
                    float len = Vector3.Distance(pa, pb);
                    int dots = Mathf.Max(3, Mathf.RoundToInt(len / (0.32f * CellSize)));
                    for (int i = 1; i < dots; i++)
                    {
                        float u = i / (float)dots;
                        var at = Vector3.Lerp(pa, pb, u) + Vector3.up * (0.25f + Mathf.Sin(u * Mathf.PI) * Mathf.Min(1.2f, len * 0.18f));
                        Builder.Part("PortalTether", Builder.SparkMesh, Builder.PortalTetherMat, root, at, Quaternion.identity,
                            Vector3.one * (1.1f + 0.5f * Mathf.Sin(u * Mathf.PI)), false);
                    }
                    break;
                }
            }
        }

        public void Clear()
        {
            if (root != null) Destroy(root.gameObject);
            root = null;
            fixedMechs = new TileMechanism[0];
            slotPieces = new TileMechanism[0];
            slotMarkers.Clear();
            Board = null;
            Level = null;
        }

        // ------------------------------------------------------------------
        // Slots and placements
        // ------------------------------------------------------------------
        public TileMechanism PieceInSlot(int slot) => slot >= 0 && slot < slotPieces.Length ? slotPieces[slot] : null;

        public int SlotOf(TileMechanism piece)
        {
            for (int i = 0; i < slotPieces.Length; i++)
                if (slotPieces[i] == piece) return i;
            return -1;
        }

        public bool AllSlotsFilled
        {
            get
            {
                for (int i = 0; i < slotPieces.Length; i++)
                    if (slotPieces[i] == null) return false;
                return slotPieces.Length > 0;
            }
        }

        public int FilledCount
        {
            get
            {
                int n = 0;
                for (int i = 0; i < slotPieces.Length; i++) if (slotPieces[i] != null) n++;
                return n;
            }
        }

        /// <summary>Puts a piece into a slot (the caller moves the transform).</summary>
        public void Assign(int slot, TileMechanism piece)
        {
            for (int i = 0; i < slotPieces.Length; i++)
                if (slotPieces[i] == piece) slotPieces[i] = null;
            if (slot < 0) return;
            slotPieces[slot] = piece;
            if (piece != null) piece.Cell = Board.SlotCells[slot];
        }

        public void Unassign(TileMechanism piece)
        {
            for (int i = 0; i < slotPieces.Length; i++)
                if (slotPieces[i] == piece) slotPieces[i] = null;
            if (piece != null) piece.Cell = -1;
        }

        /// <summary>Nearest slot within <paramref name="radius"/> cells of a floor point, or -1.</summary>
        public int NearestSlot(Vector3 p, float radius)
        {
            if (Board == null) return -1;
            int best = -1;
            float bestD = radius * CellSize;
            for (int i = 0; i < Board.SlotCells.Length; i++)
            {
                var s = SlotWorld(i);
                float d = Vector2.Distance(new Vector2(p.x, p.z), new Vector2(s.x, s.z));
                if (d < bestD) { bestD = d; best = i; }
            }
            return best;
        }

        public Placement[] CurrentPlacements()
        {
            var arr = new Placement[slotPieces.Length];
            for (int i = 0; i < slotPieces.Length; i++)
                if (slotPieces[i] != null) arr[i] = Placement.From(slotPieces[i].AsPiece);
            return arr;
        }

        public TileMechanism MechanismAt(int cell)
        {
            if (Board == null || cell < 0 || cell >= Board.CellCount) return null;
            int s = Board.SlotIndexOf(cell);
            if (s >= 0) return slotPieces[s];
            return fixedMechs[cell];
        }

        public void ResetVisuals()
        {
            foreach (var m in fixedMechs)
                if (m != null) { m.ResetState(); m.SetUnreached(false); }
            foreach (var m in slotPieces)
                if (m != null) { m.ResetState(); m.SetUnreached(false); }
        }

        public void SetHover(int slot, bool valid)
        {
            hoverSlot = slot;
            hoverValid = valid;
        }

        private void Update()
        {
            if (Board == null) return;
            float t = Time.unscaledTime;
            for (int i = 0; i < slotMarkers.Count && i < slotPieces.Length; i++)
            {
                var m = slotMarkers[i];
                if (m == null) continue;
                bool filled = slotPieces[i] != null;
                bool hover = i == hoverSlot;
                float pulse = hover ? 1.12f + Mathf.Sin(t * 14f) * 0.04f : filled ? 0.98f : 1f + Mathf.Sin(t * 4f + i) * 0.035f;
                m.localScale = new Vector3(pulse, hover && hoverValid ? 2.2f : 1f, pulse);
                m.gameObject.SetActive(!filled || hover);
            }
        }
    }
}
