// Domino Spark: CascadeCameraTracker. An orthographic, angled camera that frames
// the board exactly between the HUD and the tray, then rides the cascade.
//
// Framing is solved, not guessed: world points are projected into the camera's
// rotation frame, and the orthographic size and offset are computed so the box
// lands inside the part of the screen that is not covered by UI or notches.
// During a cascade the director feeds it the cells that are falling now plus
// the ones that will fall in the next few ticks (known in advance, because the
// whole cascade is simulated before it plays), so the camera leads the action
// instead of chasing it. Shake uses Perlin "trauma", and all smoothing runs on
// unscaled time, so the slow-motion finale never makes the camera sluggish.

using System.Collections.Generic;
using UnityEngine;

namespace DominoSpark.Visuals
{
    [RequireComponent(typeof(Camera))]
    public sealed class CascadeCameraTracker : MonoBehaviour
    {
        public enum Mode { Build, Follow, Celebrate, Focus }

        [Header("Angle")]
        public float Pitch = 50f;
        public float Yaw = 0f;
        public float Distance = 30f;

        [Header("Framing")]
        [Tooltip("Screen fraction covered by the top HUD.")]
        public float TopUiFraction = 0.11f;
        [Tooltip("Screen fraction covered by the bottom button bar.")]
        public float BottomUiFraction = 0.13f;
        public float Margin = 0.06f;
        public float MinFollowSize = 3.2f;
        public float SmoothTime = 0.35f;

        [Header("Shake")]
        public float MaxShake = 0.28f;
        public float TraumaDecay = 1.5f;

        public Mode CurrentMode { get; private set; } = Mode.Build;
        public Camera Cam { get; private set; }

        private Bounds buildBounds, boardBounds;
        private readonly List<Vector3> followPoints = new List<Vector3>();
        private Vector3 focusPoint;
        private float focusSize;

        private Vector2 centre, centreVel;
        private float size = 6f, sizeVel;
        private bool snapped;
        private float trauma, punch, punchVel;
        private float noiseSeed;

        private void Awake()
        {
            Cam = GetComponent<Camera>();
            Cam.orthographic = true;
            Cam.nearClipPlane = 0.3f;
            Cam.farClipPlane = Distance * 2.5f;
            noiseSeed = Random.value * 100f;
        }

        private Quaternion Rotation => Quaternion.Euler(Pitch, Yaw, 0f);

        // ------------------------------------------------------------------
        // Public API
        // ------------------------------------------------------------------

        /// <summary>Frames the board plus tray for the planning phase.</summary>
        public void ShowBuild(Bounds board, Bounds boardAndTray, bool snap)
        {
            boardBounds = board;
            buildBounds = boardAndTray;
            CurrentMode = Mode.Build;
            if (snap) snapped = false;
        }

        /// <summary>Follows a set of points (active and upcoming cells) during a cascade.</summary>
        public void Follow(List<Vector3> points)
        {
            CurrentMode = Mode.Follow;
            followPoints.Clear();
            if (points != null) followPoints.AddRange(points);
        }

        public void Celebrate(Vector3 crown)
        {
            CurrentMode = Mode.Celebrate;
            focusPoint = crown;
            AddPunch(0.12f);
            AddTrauma(0.25f);
        }

        public void Focus(Vector3 point, float orthoSize)
        {
            CurrentMode = Mode.Focus;
            focusPoint = point;
            focusSize = orthoSize;
        }

        public void ShowBoard() => CurrentMode = Mode.Build;

        public void AddTrauma(float amount) => trauma = Mathf.Clamp01(trauma + amount);

        public void AddPunch(float amount) => punch = Mathf.Clamp(punch + amount, 0f, 0.3f);

        // ------------------------------------------------------------------
        // Framing maths
        // ------------------------------------------------------------------
        private void SafeInsets(out float top, out float bottom, out float left, out float right)
        {
            float w = Mathf.Max(1, Screen.width), h = Mathf.Max(1, Screen.height);
            var safe = Screen.safeArea;
            float safeTop = Mathf.Clamp01((h - safe.yMax) / h);
            float safeBottom = Mathf.Clamp01(safe.yMin / h);
            left = Mathf.Clamp01(safe.xMin / w);
            right = Mathf.Clamp01((w - safe.xMax) / w);
            top = safeTop + TopUiFraction;
            bottom = safeBottom + BottomUiFraction;
        }

        /// <summary>
        /// Solves the camera-plane centre and orthographic size that fit the
        /// points inside the uncovered screen region with the given margin.
        /// </summary>
        public void Fit(IList<Vector3> points, float margin, float minSize, out Vector2 fitCentre, out float fitSize)
        {
            var inv = Quaternion.Inverse(Rotation);
            float minX = float.MaxValue, maxX = float.MinValue, minY = float.MaxValue, maxY = float.MinValue;
            for (int i = 0; i < points.Count; i++)
            {
                var q = inv * points[i];
                if (q.x < minX) minX = q.x;
                if (q.x > maxX) maxX = q.x;
                if (q.y < minY) minY = q.y;
                if (q.y > maxY) maxY = q.y;
            }
            if (points.Count == 0) { minX = maxX = minY = maxY = 0f; }

            SafeInsets(out float top, out float bottom, out float left, out float right);
            float availH = Mathf.Max(0.2f, 1f - top - bottom);
            float availW = Mathf.Max(0.2f, 1f - left - right);
            float aspect = Cam != null && Cam.aspect > 0f ? Cam.aspect : 9f / 16f;

            float halfH = (maxY - minY) * 0.5f * (1f + margin);
            float halfW = (maxX - minX) * 0.5f * (1f + margin);
            fitSize = Mathf.Max(minSize, halfH / availH, halfW / (aspect * availW));

            float cx = (minX + maxX) * 0.5f, cy = (minY + maxY) * 0.5f;
            // Shift so the box centre lands in the middle of the uncovered region.
            fitCentre = new Vector2(cx - fitSize * aspect * (left - right), cy - fitSize * (bottom - top));
        }

        private static readonly List<Vector3> scratch = new List<Vector3>(16);

        private static void BoundsCorners(Bounds b, List<Vector3> into)
        {
            into.Clear();
            var mn = b.min;
            var mx = b.max;
            for (int i = 0; i < 8; i++)
                into.Add(new Vector3((i & 1) == 0 ? mn.x : mx.x, (i & 2) == 0 ? mn.y : mx.y, (i & 4) == 0 ? mn.z : mx.z));
        }

        private void Target(out Vector2 c, out float s)
        {
            switch (CurrentMode)
            {
                case Mode.Follow when followPoints.Count > 0:
                {
                    BoundsCorners(boardBounds, scratch);
                    Fit(scratch, Margin, 0f, out var boardC, out float boardS);
                    Fit(followPoints, 0.35f, MinFollowSize, out c, out s);
                    if (s >= boardS * 0.85f)
                    {
                        // The action spans most of the board: show it all, steady.
                        c = boardC;
                        s = boardS;
                    }
                    else
                    {
                        // Lean toward the action but keep the board's context.
                        c = Vector2.Lerp(c, boardC, 0.25f);
                        s = Mathf.Lerp(s, boardS, 0.2f);
                    }
                    return;
                }
                case Mode.Celebrate:
                case Mode.Focus:
                {
                    BoundsCorners(boardBounds, scratch);
                    Fit(scratch, Margin, 0f, out var boardC, out float boardS);
                    var q = Quaternion.Inverse(Rotation) * focusPoint;
                    s = CurrentMode == Mode.Celebrate ? boardS * 0.82f : Mathf.Min(boardS, Mathf.Max(focusSize, MinFollowSize));
                    c = Vector2.Lerp(boardC, new Vector2(q.x, q.y), CurrentMode == Mode.Celebrate ? 0.45f : 0.92f);
                    return;
                }
                default:
                {
                    BoundsCorners(buildBounds, scratch);
                    Fit(scratch, Margin, 0f, out c, out s);
                    return;
                }
            }
        }

        private void LateUpdate()
        {
            // Allow larger steps so slow devices (and the emulator) still finish camera moves on time.
            float dt = Mathf.Min(Time.unscaledDeltaTime, 0.1f);
            Target(out var tc, out float ts);
            if (!snapped)
            {
                centre = tc;
                size = ts;
                centreVel = Vector2.zero;
                sizeVel = 0f;
                snapped = true;
            }
            else
            {
                float smooth = CurrentMode == Mode.Follow ? SmoothTime * 1.3f : SmoothTime;
                centre = Vector2.SmoothDamp(centre, tc, ref centreVel, smooth, Mathf.Infinity, dt);
                size = Mathf.SmoothDamp(size, ts, ref sizeVel, smooth, Mathf.Infinity, dt);
            }

            punch = Mathf.SmoothDamp(punch, 0f, ref punchVel, 0.22f, Mathf.Infinity, dt);
            trauma = Mathf.Max(0f, trauma - TraumaDecay * dt);
            float shake = trauma * trauma * MaxShake;
            float tt = Time.unscaledTime * 22f;
            var offset = new Vector2(
                (Mathf.PerlinNoise(noiseSeed, tt) * 2f - 1f) * shake,
                (Mathf.PerlinNoise(noiseSeed + 31.7f, tt) * 2f - 1f) * shake);
            float roll = (Mathf.PerlinNoise(noiseSeed + 63.1f, tt) * 2f - 1f) * shake * 6f;

            var rot = Rotation;
            Cam.orthographicSize = Mathf.Max(0.5f, size * (1f - punch));
            transform.rotation = rot * Quaternion.Euler(0f, 0f, roll);
            transform.position = rot * new Vector3(centre.x + offset.x, centre.y + offset.y, -Distance);
        }
    }
}
