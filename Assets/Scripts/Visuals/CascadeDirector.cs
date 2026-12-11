// Domino Spark: CascadeDirector. Plays a precomputed CascadeResult.
//
// The simulation has already decided everything, so the director works like a
// film editor with a finished script:
//  * every tile's motion is scheduled up front against CascadeClock, so a long
//    frame can never desynchronise a domino from its neighbour;
//  * sound, particles, haptics and camera cues fire as the clock passes them;
//  * the crown is guaranteed to fall last (generator rule), so slow motion is
//    choreographed exactly on the crown's own fall, with no guessing;
//  * a tap fast-forwards; slow motion uses realtime, so it lasts 0.4 s whatever
//    the speed.

using System;
using System.Collections.Generic;
using DominoSpark.Audio;
using DominoSpark.Gameplay;
using DominoSpark.Meta;
using DominoSpark.Simulation;
using UnityEngine;

namespace DominoSpark.Visuals
{
    [DisallowMultipleComponent]
    public sealed class CascadeDirector : MonoBehaviour
    {
        public const float SlowMoScale = 0.35f;
        public const float SlowMoRealSeconds = 0.4f;

        [Tooltip("Seconds per simulation tick at normal speed.")]
        public float TickSeconds = 0.13f;
        public float FastForwardSpeed = 2f;
        [Tooltip("Ticks of look-ahead given to the camera.")]
        public int CameraLookaheadTicks = 4;

        public BoardGridManager Board;
        public CascadeFx Fx;
        public CascadeCameraTracker CameraTracker;

        public bool IsPlaying { get; private set; }
        public float Speed { get; private set; } = 1f;
        public CascadeResult Result { get; private set; }

        private enum CueKind { Event, Trail, GateOpen, SlowMo, Finish }

        private struct Cue
        {
            public float Time;
            public CueKind Kind;
            public int Index;      // event index, or gate colour
            public int From, To;   // trail cells
            public int Order;
        }

        private readonly List<Cue> cues = new List<Cue>();
        private int cursor;
        private Action<CascadeResult> onComplete;
        private float endTime;
        private int combo = -1, lastClackTick = int.MinValue, clackVoicesTick = int.MinValue, clackVoices;
        private float lastHaptic = -10f;
        private float slowMoUntil = -1f;
        private float baseFixedDelta = 0.02f;
        private readonly List<Vector3> followPoints = new List<Vector3>();
        private readonly Dictionary<int, List<int>> gatesByColor = new Dictionary<int, List<int>>();
        private bool[] clearedCells = new bool[0];

        private void Awake()
        {
            baseFixedDelta = Time.fixedDeltaTime;
            CascadeClock.TickSeconds = TickSeconds;
        }

        private void OnDisable()
        {
            RestoreTime();
        }

        // ------------------------------------------------------------------
        // Playback
        // ------------------------------------------------------------------
        public void Play(CascadeResult result, Action<CascadeResult> done)
        {
            Result = result;
            onComplete = done;
            CascadeClock.TickSeconds = TickSeconds;
            CascadeClock.Now = 0f;
            Speed = 1f;
            combo = -1;
            lastClackTick = int.MinValue;
            clackVoicesTick = int.MinValue;
            cursor = 0;
            cues.Clear();
            Board.ResetVisuals();
            if (Fx != null) Fx.ClearAll();

            var board = Board.Board;
            var tiles = result.EffectiveTiles ?? board.Tiles;
            gatesByColor.Clear();
            for (int c = 0; c < tiles.Length; c++)
            {
                if (tiles[c].Kind != TileKind.Gate) continue;
                if (!gatesByColor.TryGetValue(tiles[c].Color, out var list))
                    gatesByColor[tiles[c].Color] = list = new List<int>();
                list.Add(c);
            }
            if (clearedCells.Length != tiles.Length) clearedCells = new bool[tiles.Length];
            Array.Clear(clearedCells, 0, clearedCells.Length);
            foreach (var e in result.Events)
                if (e.ClearsTarget) clearedCells[e.Cell] = true;

            ScheduleMechanisms(result, board, tiles);
            BuildCues(result, board);
            IsPlaying = true;
        }

        /// <summary>Speeds the rest of the cascade up (tap during playback).</summary>
        public void FastForward()
        {
            if (!IsPlaying) return;
            Speed = FastForwardSpeed;
        }

        /// <summary>Stops playback immediately (used when leaving the level).</summary>
        public void Abort()
        {
            IsPlaying = false;
            RestoreTime();
            CascadeClock.Now = -1000f;
        }

        private bool Continues(Tile[] tiles, Board board, int cell, int worldSide)
        {
            int nb = board.Neighbor(cell, worldSide);
            if (nb < 0) return false;
            var k = tiles[nb].Kind;
            if (!clearedCells[nb]) return false;
            return k == TileKind.Domino || k == TileKind.Switch || k == TileKind.Gate || k == TileKind.Booster ||
                   k == TileKind.Crown || k == TileKind.Firecracker || k == TileKind.Crystal ||
                   TileKinds.IsMaskJoin(k) || k == TileKind.Overpass || k == TileKind.Turntable || k == TileKind.Portal;
        }

        private void ScheduleMechanisms(CascadeResult r, Board board, Tile[] tiles)
        {
            float tick = TickSeconds;
            foreach (var e in r.Events)
            {
                float t0 = e.Tick * tick;
                var mech = Board.MechanismAt(e.Cell);
                switch (e.Kind)
                {
                    case CascadeEventKind.Topple:
                        if (mech == null) break;
                        int cell = e.Cell;
                        mech.Topple(t0, e.Dir, side => Continues(tiles, board, cell, side));
                        if (tiles[e.Cell].Kind == TileKind.Booster || tiles[e.Cell].Kind == TileKind.Spring)
                        {
                            int launch = Dirs.SingleDir(tiles[e.Cell].Mask);
                            int dist = tiles[e.Cell].Kind == TileKind.Spring ? CascadeRules.SpringDist : 2;
                            mech.Launch(t0, Board.CellToWorldUnclamped(board.X(e.Cell) + Dirs.DX[launch] * dist, board.Y(e.Cell) + Dirs.DY[launch] * dist), launch);
                        }
                        break;
                    case CascadeEventKind.Lit:
                        if (mech != null) mech.Light(t0, CascadeRules.FuseDelay * tick);
                        break;
                    case CascadeEventKind.Detonate:
                        if (mech != null) mech.Detonate(t0);
                        break;
                    case CascadeEventKind.Shatter:
                        if (mech != null) mech.Shatter(t0);
                        break;
                    case CascadeEventKind.Blocked:
                        if (mech != null) mech.Blocked(t0, e.Dir);
                        break;
                    case CascadeEventKind.DeadEnd:
                    case CascadeEventKind.StoneBlock:
                        if (mech != null) mech.Wobble(t0, e.Dir);
                        break;
                }
            }
            for (int color = 0; color < CascadeRules.GateColors; color++)
            {
                int open = r.GateOpenTick(color);
                if (open >= CascadeRules.Never || !gatesByColor.TryGetValue(color, out var gates)) continue;
                foreach (int g in gates)
                {
                    var mech = Board.MechanismAt(g);
                    if (mech != null) mech.OpenGate(open * tick);
                }
            }
        }

        private void BuildCues(CascadeResult r, Board board)
        {
            float tick = TickSeconds;
            int order = 0;
            float last = 0f;
            for (int i = 0; i < r.Events.Count; i++)
            {
                var e = r.Events[i];
                float t = e.Tick * tick;
                cues.Add(new Cue { Time = t, Kind = CueKind.Event, Index = i, Order = order++ });
                last = Mathf.Max(last, t);
                if (e.Source >= 0 && e.Source != e.Cell && e.Kind != CascadeEventKind.Shatter)
                {
                    int dx = Mathf.Abs(board.X(e.Source) - board.X(e.Cell));
                    int dy = Mathf.Abs(board.Y(e.Source) - board.Y(e.Cell));
                    if (dx + dy == 1)
                        cues.Add(new Cue { Time = t - tick, Kind = CueKind.Trail, From = e.Source, To = e.Cell, Order = order++ });
                }
            }
            for (int color = 0; color < CascadeRules.GateColors; color++)
            {
                int open = r.GateOpenTick(color);
                if (open < CascadeRules.Never && gatesByColor.ContainsKey(color))
                    cues.Add(new Cue { Time = open * tick, Kind = CueKind.GateOpen, Index = color, Order = order++ });
            }
            if (r.Success && r.CrownTick >= 0)
                cues.Add(new Cue { Time = r.CrownTick * tick + tick * 0.4f, Kind = CueKind.SlowMo, Order = order++ });

            // Let the last pieces finish falling before reporting.
            float settle = Board.Builder != null && Board.Builder.Profile != null ? Board.Builder.Profile.Duration : 0.5f;
            endTime = last + tick + settle + (r.Success ? 0.55f : 0.35f);
            cues.Add(new Cue { Time = endTime, Kind = CueKind.Finish, Order = order++ });
            cues.Sort((a, b) => a.Time != b.Time ? a.Time.CompareTo(b.Time) : a.Order.CompareTo(b.Order));
        }

        private void Update()
        {
            if (!IsPlaying) return;

            if (slowMoUntil > 0f && Time.unscaledTime >= slowMoUntil) RestoreTime();

            CascadeClock.Now += Time.deltaTime * Speed;
            float now = CascadeClock.Now;
            while (cursor < cues.Count && cues[cursor].Time <= now)
            {
                var cue = cues[cursor++];
                Fire(cue);
                if (!IsPlaying) return;
            }
            UpdateCamera(now);
        }

        private void RestoreTime()
        {
            slowMoUntil = -1f;
            Time.timeScale = 1f;
            Time.fixedDeltaTime = baseFixedDelta;
        }

        private void StartSlowMo()
        {
            Time.timeScale = SlowMoScale;
            Time.fixedDeltaTime = baseFixedDelta * SlowMoScale;
            slowMoUntil = Time.unscaledTime + SlowMoRealSeconds;
        }

        // ------------------------------------------------------------------
        // Cues
        // ------------------------------------------------------------------
        private void Fire(Cue cue)
        {
            var audio = ProceduralDominoAudio.Instance;
            switch (cue.Kind)
            {
                case CueKind.Trail:
                    if (Fx != null)
                        Fx.WaveTrail(Board.CellToWorld(cue.From), Board.CellToWorld(cue.To), TickSeconds / Mathf.Max(1f, Speed));
                    break;
                case CueKind.GateOpen:
                    if (audio != null) audio.LaserDown();
                    if (Fx != null && gatesByColor.TryGetValue(cue.Index, out var gates))
                        foreach (int g in gates) Fx.Zap(Board.CellToWorld(g) + Vector3.up * 0.25f, GatePalette.Colors[cue.Index]);
                    break;
                case CueKind.SlowMo:
                    StartSlowMo();
                    if (CameraTracker != null && Result.CrownTick >= 0)
                    {
                        int crownCell = FindCrownCell();
                        if (crownCell >= 0) CameraTracker.Celebrate(Board.CellToWorld(crownCell));
                    }
                    break;
                case CueKind.Finish:
                    Finish();
                    break;
                case CueKind.Event:
                    FireEvent(Result.Events[cue.Index], audio);
                    break;
            }
        }

        private int FindCrownCell()
        {
            foreach (var e in Result.Events)
                if (e.Tick == Result.CrownTick && e.Kind == CascadeEventKind.Topple &&
                    Board.TileAt(e.Cell).Kind == TileKind.Crown)
                    return e.Cell;
            return -1;
        }

        private void FireEvent(CascadeEvent e, ProceduralDominoAudio audio)
        {
            var pos = Board.CellToWorld(e.Cell);
            var tile = (Result.EffectiveTiles != null) ? Result.EffectiveTiles[e.Cell] : Board.TileAt(e.Cell);
            var travel = e.Dir >= 0 ? new Vector3(Dirs.DX[e.Dir], 0f, Dirs.DY[e.Dir]) : Vector3.zero;
            switch (e.Kind)
            {
                case CascadeEventKind.Topple:
                {
                    if (e.Tick != lastClackTick)
                    {
                        combo++;
                        lastClackTick = e.Tick;
                        clackVoices = CountToppleVoices(e.Tick);
                        if (audio != null) audio.Clack(combo, clackVoices, Time.timeScale < 0.99f ? 0.8f : 1f);
                        if (Time.unscaledTime - lastHaptic > 0.07f)
                        {
                            HapticsService.Light();
                            lastHaptic = Time.unscaledTime;
                        }
                    }
                    if (Fx != null) Fx.ToppleSparks(pos, travel, clackVoices > 2 ? 3 : 6);
                    switch (tile.Kind)
                    {
                        case TileKind.Switch:
                            if (audio != null) audio.SwitchChime();
                            if (Fx != null && gatesByColor.TryGetValue(tile.Color, out var gates))
                            {
                                float beam = (Result.GateOpenTick(tile.Color) - e.Tick) * TickSeconds;
                                foreach (int g in gates)
                                    Fx.SwitchBeam(pos, Board.CellToWorld(g), beam, GatePalette.Colors[tile.Color]);
                            }
                            break;
                        case TileKind.Booster:
                        case TileKind.Spring:
                            if (audio != null) audio.Boing();
                            break;
                        case TileKind.Portal:
                        case TileKind.Prism:
                        case TileKind.Overdrive:
                        case TileKind.Pulse:
                            if (audio != null) audio.SwitchChime();
                            if (Fx != null) Fx.Burst(pos + Vector3.up * 0.4f, Board.Builder != null ? Board.Builder.SparkColor : Color.white, 14, 2.2f, 0.2f, 0.45f);
                            break;
                        case TileKind.Crown:
                            if (audio != null) audio.Fanfare();
                            if (Fx != null)
                            {
                                Fx.Burst(pos + Vector3.up * 0.6f, new Color(1f, 0.85f, 0.35f, 1f), 30, 3.5f, 0.35f, 0.7f);
                                Fx.Confetti(Board.WorldBounds.center, Mathf.Max(Board.WorldBounds.extents.x, Board.WorldBounds.extents.z));
                            }
                            HapticsService.Heavy();
                            break;
                    }
                    break;
                }
                case CascadeEventKind.Lit:
                    if (audio != null) audio.Fuse();
                    if (Fx != null) Fx.Zap(pos + Vector3.up * 0.55f, new Color(1f, 0.7f, 0.2f));
                    break;
                case CascadeEventKind.Detonate:
                    if (audio != null) audio.Explosion();
                    if (Fx != null) Fx.Explosion(pos);
                    if (CameraTracker != null)
                    {
                        CameraTracker.AddTrauma(0.55f);
                        CameraTracker.AddPunch(0.05f);
                    }
                    HapticsService.Heavy();
                    break;
                case CascadeEventKind.Shatter:
                    if (tile.Kind == TileKind.Crystal)
                    {
                        if (audio != null) audio.Crystal();
                        if (Fx != null) Fx.CrystalBurst(pos, Board.Builder != null ? Board.Builder.Environment.Crystal : Color.cyan);
                    }
                    else
                    {
                        if (audio != null) audio.Thud();
                        if (Fx != null) Fx.Rubble(pos, e.Cell * 7919 + e.Tick);
                    }
                    HapticsService.Medium();
                    break;
                case CascadeEventKind.Blocked:
                    if (audio != null) audio.Zap();
                    if (Fx != null) Fx.Zap(pos - travel * 0.42f + Vector3.up * 0.25f, GatePalette.Colors[tile.Color]);
                    if (CameraTracker != null) CameraTracker.AddTrauma(0.3f);
                    HapticsService.Medium();
                    break;
                case CascadeEventKind.DeadEnd:
                case CascadeEventKind.StoneBlock:
                    if (audio != null) audio.Thud();
                    if (Fx != null) Fx.Dust(pos - travel * 0.45f);
                    break;
                case CascadeEventKind.Fizzle:
                {
                    // Fizzle cell is the empty cell, or the source tile when the wave left the board.
                    var at = e.Source == e.Cell ? pos + travel * 0.6f : pos - travel * 0.4f;
                    if (audio != null) audio.Thud();
                    if (Fx != null) Fx.Dust(at);
                    break;
                }
            }
        }

        private int CountToppleVoices(int tick)
        {
            if (clackVoicesTick == tick) return clackVoices;
            clackVoicesTick = tick;
            int n = 0;
            foreach (var e in Result.Events)
            {
                if (e.Tick > tick) break;
                if (e.Tick == tick && e.Kind == CascadeEventKind.Topple) n++;
            }
            return Mathf.Max(1, n);
        }

        private void UpdateCamera(float now)
        {
            if (CameraTracker == null || CameraTracker.CurrentMode == CascadeCameraTracker.Mode.Celebrate) return;
            followPoints.Clear();
            float tick = TickSeconds;
            float from = now - tick * 1.5f, to = now + tick * CameraLookaheadTicks;
            foreach (var e in Result.Events)
            {
                float t = e.Tick * tick;
                if (t < from) continue;
                if (t > to) break;
                followPoints.Add(Board.CellToWorld(e.Cell));
                followPoints.Add(Board.CellToWorld(e.Cell) + Vector3.up * 0.6f);
            }
            if (followPoints.Count > 0) CameraTracker.Follow(followPoints);
        }

        private void Finish()
        {
            IsPlaying = false;
            RestoreTime();
            if (!Result.Success)
            {
                var audio = ProceduralDominoAudio.Instance;
                if (audio != null) audio.Fail();
                HapticsService.Medium();
                var tiles = Result.EffectiveTiles ?? Board.Board.Tiles;
                for (int c = 0; c < tiles.Length; c++)
                {
                    if (!TileKinds.IsTarget(tiles[c].Kind) || clearedCells[c]) continue;
                    var mech = Board.MechanismAt(c);
                    if (mech != null) mech.SetUnreached(true);
                }
                if (CameraTracker != null && Result.FailCell >= 0)
                    CameraTracker.Focus(Board.CellToWorld(Result.FailCell), 3.5f);
            }
            var done = onComplete;
            onComplete = null;
            done?.Invoke(Result);
        }
    }
}
