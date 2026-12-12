// Domino Spark: TrayDragController. The bridge pieces live on a 3D shelf just
// south of the board. Drag a piece onto a glowing slot to place it, drag it
// off again to take it back, drop it on an occupied slot to swap, and tap a
// piece (in the tray or on the board) to rotate it. Picking uses physics
// raycasts against the pieces' colliders; drops snap to the nearest slot
// within reach of the finger, measured on the floor plane, so a slightly
// sloppy drop on a small phone still lands where the player meant.

using System;
using System.Collections.Generic;
using DominoSpark.Audio;
using DominoSpark.Meta;
using DominoSpark.Simulation;
using DominoSpark.Visuals;
using UnityEngine;
using UnityEngine.EventSystems;

namespace DominoSpark.Gameplay
{
    [DisallowMultipleComponent]
    public sealed class TrayDragController : MonoBehaviour
    {
        public BoardGridManager Board;
        public Camera Cam;

        public float Spacing = 1.12f;
        public float ShelfGap = 1.45f;
        public float LiftHeight = 0.55f;
        public float SnapRadiusCells = 0.75f;
        [Tooltip("Scale of unplaced dock pieces: clean upright miniatures.")]
        public float DockScale = 0.78f;
        private float spacing = 1.12f, dockScale = 0.78f;

        public bool Interactable { get; set; } = true;
        public event Action PlacementsChanged;

        public Bounds ShelfBounds { get; private set; }
        public IReadOnlyList<TileMechanism> Pieces => pieces;

        private readonly List<TileMechanism> pieces = new List<TileMechanism>();
        private readonly Dictionary<TileMechanism, Vector3> homes = new Dictionary<TileMechanism, Vector3>();
        private readonly Dictionary<TileMechanism, Vector3> targets = new Dictionary<TileMechanism, Vector3>();
        private Transform root;
        private GameObject ghost;
        private GameObject shelf;

        private TileMechanism pressed, dragging, selected;
        private Vector2 pressPos;
        private Vector3 grabOffset;
        private int dragFromSlot = -1;
        private int hoverSlot = -1;
        private Vector3 lastDragPos;
        private Vector3 tiltVel;
        private readonly List<RaycastResult> uiHits = new List<RaycastResult>();

        // ------------------------------------------------------------------
        // Setup
        // ------------------------------------------------------------------
        public void Setup(LevelDefinition level)
        {
            Clear();
            var kit = Board.Builder;
            root = new GameObject("Tray").transform;
            root.SetParent(transform, false);

            int n = level.Tray.Length;
            float shelfZ = -(level.Height * BoardGridManager.CellSize * 0.5f) - ShelfGap;
            // Narrow (tall) boards: when one row of pieces would be wider than the board,
            // the dock uses two rows so the camera does not have to zoom out for it.
            int rows = LookSettings.Compact && n * 0.95f > level.Width + 0.6f ? 2 : 1;
            int perRow = (n + rows - 1) / rows;
            const float rowGap = 1.2f;
            // Larger boards leave room for a bigger dock: pieces grow up to ~1.15 cells so each
            // join's miniature reads clearly, like the mockups.
            // The compact look packs a single row a little tighter before falling back to two rows.
            float minSpacing = LookSettings.Compact ? 0.95f : Spacing;
            spacing = Mathf.Clamp((level.Width - 0.5f) / Mathf.Max(1, perRow), minSpacing, Spacing * 1.4f);
            dockScale = Mathf.Min(1.15f, DockScale * spacing / Spacing);
            float width = Mathf.Max(3f, perRow * spacing + 0.5f);
            float midZ = shelfZ - (rows - 1) * rowGap * 0.5f;
            var shelfCentre = new Vector3(0f, -0.06f, midZ);
            float depth = Mathf.Min(1.6f, 1.25f * dockScale / DockScale) + (rows - 1) * rowGap;
            shelf = kit.BuildShelf(root, shelfCentre, width, depth);
            ShelfBounds = new Bounds(new Vector3(0f, 0.3f, midZ), new Vector3(width, 1.1f, 1.3f * dockScale / DockScale + (rows - 1) * rowGap));

            for (int i = 0; i < n; i++)
            {
                var piece = level.Tray[i];
                int row = i / perRow, col = i % perRow;
                int inRow = row < rows - 1 ? perRow : n - perRow * (rows - 1);
                var home = new Vector3((col - (inRow - 1) * 0.5f) * spacing, -0.06f, shelfZ - row * rowGap);
                var mech = kit.BuildTile(piece.ToTile(), root, home, $"Tray_{i}_{piece}");
                mech.AddBridgeDeck();
                mech.Cell = -1;
                MakeStatic(mech);
                mech.transform.localScale = Vector3.one * dockScale;
                pieces.Add(mech);
                homes[mech] = home;
                targets[mech] = home;
            }
            Interactable = true;
        }

        /// <summary>
        /// Dock pieces never take part in physics: any rigidbody is kinematic and any
        /// solid collider is off, so unplaced joins cannot topple into each other.
        /// Only the touch-picking trigger stays active.
        /// </summary>
        private static void MakeStatic(TileMechanism piece)
        {
            foreach (var body in piece.GetComponentsInChildren<Rigidbody>(true))
            {
                body.isKinematic = true;
                body.detectCollisions = false;
            }
            foreach (var col in piece.GetComponentsInChildren<Collider>(true))
                if (!col.isTrigger) col.enabled = false;
        }

        public void Clear()
        {
            CancelDrag();
            if (root != null) Destroy(root.gameObject);
            root = null;
            ghost = null;
            shelf = null;
            pieces.Clear();
            homes.Clear();
            targets.Clear();
        }

        public Bounds BoardAndTrayBounds
        {
            get
            {
                var b = Board.WorldBounds;
                b.Encapsulate(ShelfBounds);
                return b;
            }
        }

        // ------------------------------------------------------------------
        // Placement helpers
        // ------------------------------------------------------------------
        private Vector3 SlotPos(int slot)
        {
            var p = Board.SlotWorld(slot);
            return root.InverseTransformPoint(p);
        }

        private void MoveToSlot(TileMechanism piece, int slot)
        {
            Board.Assign(slot, piece);
            targets[piece] = SlotPos(slot);
        }

        private void MoveHome(TileMechanism piece)
        {
            Board.Unassign(piece);
            targets[piece] = homes[piece];
        }

        private void Changed() => PlacementsChanged?.Invoke();

        /// <summary>Sends every unlocked piece back to the shelf.</summary>
        public void ReturnAllToTray()
        {
            CancelDrag();
            bool any = false;
            foreach (var p in pieces)
            {
                if (p.Locked || Board.SlotOf(p) < 0) continue;
                MoveHome(p);
                any = true;
            }
            if (any)
            {
                var a = ProceduralDominoAudio.Instance;
                if (a != null) a.Whoosh();
                Changed();
            }
        }

        /// <summary>
        /// Rewarded "Place 1 Bridge": puts one verified solution piece in its slot,
        /// in the right orientation, and locks it.
        /// </summary>
        public bool AutoPlaceOne(LevelDefinition level)
        {
            CancelDrag();
            foreach (var step in level.Solution)
            {
                var occupant = Board.PieceInSlot(step.Slot);
                var wanted = level.Tray[step.Tray];
                if (occupant != null && occupant.Locked) continue;

                if (occupant != null && occupant.AsPiece.ClassKey == wanted.ClassKey)
                {
                    SetMask(occupant, step.Mask);
                    occupant.SetLocked(true);
                    Celebrate(occupant);
                    Changed();
                    return true;
                }

                TileMechanism pick = null;
                foreach (var p in pieces)
                {
                    if (p.Locked || p.AsPiece.ClassKey != wanted.ClassKey) continue;
                    if (Board.SlotOf(p) < 0) { pick = p; break; }
                    if (pick == null) pick = p;
                }
                if (pick == null) continue;
                if (occupant != null) MoveHome(occupant);
                MoveToSlot(pick, step.Slot);
                SetMask(pick, step.Mask);
                pick.SetLocked(true);
                Celebrate(pick);
                Changed();
                return true;
            }
            return false;
        }

        /// <summary>
        /// Development builds only: turns one placed solution piece a quarter turn so the
        /// cascade breaks there (used to check the fail replay).
        /// </summary>
        public bool DevBreakOne(LevelDefinition level)
        {
            for (int i = level.Solution.Length - 1; i >= 0; i--)
            {
                var step = level.Solution[i];
                var p = Board.PieceInSlot(step.Slot);
                if (p == null) continue;
                int m = Dirs.RotateCW(step.Mask, 1);
                if (m == step.Mask) continue;
                p.SetLocked(false);
                SetMask(p, m);
                Changed();
                return true;
            }
            return false;
        }

        private static void SetMask(TileMechanism piece, int mask)
        {
            for (int r = 0; r < 4; r++)
            {
                if (Dirs.RotateCW(piece.Tile.Mask, r) != mask) continue;
                piece.SetRotation(r, true);
                return;
            }
        }

        private void Celebrate(TileMechanism piece)
        {
            var a = ProceduralDominoAudio.Instance;
            if (a != null) a.Lock();
            HapticsService.Medium();
            var fx = GetComponent<CascadeFx>();
            if (fx == null) fx = Board.GetComponent<CascadeFx>();
            if (fx != null)
                fx.Burst(root.TransformPoint(targets[piece]) + Vector3.up * 0.3f, new Color(1f, 0.85f, 0.35f, 1f), 24, 2.2f, 0.25f, 0.5f);
        }

        // ------------------------------------------------------------------
        // Input
        // ------------------------------------------------------------------
        private bool PointerOverUi(Vector2 pos)
        {
            var es = EventSystem.current;
            if (es == null) return false;
            var data = new PointerEventData(es) { position = pos };
            uiHits.Clear();
            es.RaycastAll(data, uiHits);
            return uiHits.Count > 0;
        }

        private TileMechanism Pick(Vector2 screen)
        {
            if (Cam == null) return null;
            var ray = Cam.ScreenPointToRay(screen);
            var hits = Physics.RaycastAll(ray, 200f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Collide);
            TileMechanism best = null;
            float bestD = float.MaxValue;
            foreach (var h in hits)
            {
                var m = h.collider.GetComponentInParent<TileMechanism>();
                if (m == null || !pieces.Contains(m)) continue;
                if (h.distance < bestD) { bestD = h.distance; best = m; }
            }
            if (best != null) return best;

            // Forgiving fallback: the nearest piece to the floor point under the finger.
            if (!FloorPoint(screen, 0f, out var floor)) return null;
            foreach (var p in pieces)
            {
                float d = Vector2.Distance(new Vector2(p.transform.position.x, p.transform.position.z), new Vector2(floor.x, floor.z));
                if (d < 0.55f && d < bestD) { bestD = d; best = p; }
            }
            return best;
        }

        private bool FloorPoint(Vector2 screen, float height, out Vector3 point)
        {
            point = Vector3.zero;
            if (Cam == null) return false;
            var ray = Cam.ScreenPointToRay(screen);
            var plane = new Plane(Vector3.up, new Vector3(0f, height, 0f));
            if (!plane.Raycast(ray, out float enter)) return false;
            point = ray.GetPoint(enter);
            return true;
        }

        private float DragThresholdPx => Mathf.Max(10f, (Screen.dpi > 0 ? Screen.dpi : 160f) * 0.07f);

        private void Update()
        {
            AnimatePieces();
            if (!Interactable || Cam == null || Board == null || Board.Board == null)
            {
                if (dragging != null || pressed != null) CancelDrag();
                return;
            }

            var input = PointerInput.Read();
            if (input.Down && pressed == null)
            {
                if (PointerOverUi(input.Position)) return;
                var m = Pick(input.Position);
                if (m != null && !m.Locked)
                {
                    pressed = m;
                    pressPos = input.Position;
                }
                else if (m == null && selected != null && FloorPoint(input.Position, 0f, out var floor))
                {
                    // Tap-to-place: the selected dock piece snaps into the tapped slot.
                    int slot = Board.NearestSlot(floor, SnapRadiusCells);
                    var occupant = slot >= 0 ? Board.PieceInSlot(slot) : null;
                    if (slot >= 0 && (occupant == null || !occupant.Locked))
                    {
                        if (occupant != null && occupant != selected) MoveHome(occupant);
                        MoveToSlot(selected, slot);
                        var a = ProceduralDominoAudio.Instance;
                        if (a != null) a.Clack(0, 1);
                        HapticsService.Medium();
                        Select(null);
                        Changed();
                    }
                }
                else if (m != null && m.Locked)
                {
                    // Ad-placed bridges are locked in their verified slot.
                    var a = ProceduralDominoAudio.Instance;
                    if (a != null) a.Thud();
                    HapticsService.Light();
                }
            }

            if (pressed != null && input.Held && dragging == null &&
                (input.Position - pressPos).magnitude > DragThresholdPx)
            {
                BeginDrag(pressed, input.Position);
            }

            if (dragging != null && input.Held) UpdateDrag(input.Position);

            if (input.Up && pressed != null)
            {
                if (dragging != null)
                {
                    Select(null);
                    EndDrag(input.Position);
                }
                else Tap(pressed);
                pressed = null;
            }
        }

        private void Select(TileMechanism piece)
        {
            selected = piece;
            Board.SetHover(-1, false);
        }

        private void Tap(TileMechanism piece)
        {
            // A dock piece is selected by the first tap; a second tap (or a tap on a
            // placed piece) rotates it 90 degrees clockwise.
            if (Board.SlotOf(piece) < 0 && selected != piece)
            {
                Select(piece);
                var sa = ProceduralDominoAudio.Instance;
                if (sa != null) sa.Click();
                HapticsService.Light();
                return;
            }
            if (!piece.AsPiece.IsRotatable) return;
            piece.RotateClockwise();
            var a = ProceduralDominoAudio.Instance;
            if (a != null) a.Click();
            HapticsService.Light();
            if (Board.SlotOf(piece) >= 0) Changed();
        }

        private void BeginDrag(TileMechanism piece, Vector2 screen)
        {
            dragging = piece;
            dragFromSlot = Board.SlotOf(piece);
            if (FloorPoint(screen, 0f, out var floor))
            {
                var pos = piece.transform.position;
                grabOffset = new Vector3(pos.x - floor.x, 0f, pos.z - floor.z);
                // Keep the piece visible above the finger on touch screens.
                grabOffset += new Vector3(0f, 0f, 0.35f);
            }
            lastDragPos = piece.transform.position;
            var a = ProceduralDominoAudio.Instance;
            if (a != null) a.Whoosh();
            HapticsService.Light();
        }

        private void UpdateDrag(Vector2 screen)
        {
            if (!FloorPoint(screen, 0f, out var floor)) return;
            var world = floor + grabOffset + Vector3.up * LiftHeight;
            targets[dragging] = root.InverseTransformPoint(world);
            int slot = Board.NearestSlot(floor + grabOffset, SnapRadiusCells);
            bool valid = slot >= 0 && (Board.PieceInSlot(slot) == null || !Board.PieceInSlot(slot).Locked);
            if (slot != hoverSlot && slot >= 0 && valid) HapticsService.Light();
            hoverSlot = valid ? slot : -1;
            Board.SetHover(hoverSlot, valid);
            ShowGhost(hoverSlot);
        }

        /// <summary>Translucent footprint where the dragged join would land.</summary>
        private void ShowGhost(int slot)
        {
            if (slot < 0 || root == null)
            {
                if (ghost != null) ghost.SetActive(false);
                return;
            }
            if (ghost == null)
            {
                var kit = Board.Builder;
                ghost = kit.Part("GhostPreview", kit.FloorMesh, kit.GlassMat, root, Vector3.zero, Quaternion.identity, new Vector3(0.92f, 0.4f, 0.92f), false);
            }
            ghost.SetActive(true);
            ghost.transform.localPosition = SlotPos(slot) + Vector3.up * 0.06f;
        }

        private void EndDrag(Vector2 screen)
        {
            ShowGhost(-1);
            var piece = dragging;
            dragging = null;
            Board.SetHover(-1, false);
            int slot = hoverSlot;
            hoverSlot = -1;
            var a = ProceduralDominoAudio.Instance;

            if (slot >= 0)
            {
                var occupant = Board.PieceInSlot(slot);
                if (occupant != null && occupant != piece)
                {
                    if (dragFromSlot >= 0) MoveToSlot(occupant, dragFromSlot);
                    else MoveHome(occupant);
                }
                MoveToSlot(piece, slot);
                if (a != null) a.Clack(0, 1);
                HapticsService.Medium();
            }
            else
            {
                MoveHome(piece);
                if (a != null) a.Whoosh();
            }
            dragFromSlot = -1;
            Changed();
        }

        private void CancelDrag()
        {
            if (dragging != null)
            {
                if (dragFromSlot >= 0) MoveToSlot(dragging, dragFromSlot);
                else MoveHome(dragging);
            }
            if (Board != null) Board.SetHover(-1, false);
            ShowGhost(-1);
            dragging = null;
            pressed = null;
            selected = null;
            hoverSlot = -1;
            dragFromSlot = -1;
        }

        private void AnimatePieces()
        {
            float dt = Mathf.Min(Time.unscaledDeltaTime, 0.05f);
            float k = 1f - Mathf.Exp(-dt * 20f);
            foreach (var p in pieces)
            {
                if (p == null || !targets.TryGetValue(p, out var target)) continue;
                var t = p.transform;
                if (p == selected && p != dragging) target += Vector3.up * (LiftHeight * 0.6f);
                t.localPosition = Vector3.Lerp(t.localPosition, target, k);
                float scale = (p == dragging || Board.SlotOf(p) >= 0) ? 1f : dockScale;
                t.localScale = Vector3.Lerp(t.localScale, Vector3.one * scale, k);
                if (p == dragging)
                {
                    var vel = (t.position - lastDragPos) / Mathf.Max(dt, 0.0001f);
                    lastDragPos = t.position;
                    tiltVel = Vector3.Lerp(tiltVel, vel, k);
                    var tilt = new Vector3(Mathf.Clamp(tiltVel.z * 2.5f, -14f, 14f), 0f, Mathf.Clamp(-tiltVel.x * 2.5f, -14f, 14f));
                    t.localRotation = Quaternion.Euler(tilt);
                }
                else
                {
                    t.localRotation = Quaternion.Slerp(t.localRotation, Quaternion.identity, k);
                }
            }
        }
    }
}
