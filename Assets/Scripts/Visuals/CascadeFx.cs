// Domino Spark: particle choreography. Golden spark trails ride every topple
// wave, firecrackers bloom into fire and smoke, crystals burst into shards,
// stones break into tumbling chunks, and switches send an energy arc to their
// gates. All particle systems are created procedurally and fed through
// Emit(), so a whole cascade costs a handful of draw calls.

using System.Collections.Generic;
using UnityEngine;

namespace DominoSpark.Visuals
{
    public sealed class CascadeFx : MonoBehaviour
    {
        private ParticleSystem sparks, trails, glow, smoke, confetti, shards;
        private ProceduralDominoBuilder kit;
        private System.Random rng = new System.Random(1234);

        private sealed class Arc
        {
            public Transform T;
            public TrailRenderer Trail;
            public Vector3 From, To;
            public float Start, Duration, Height;
            public bool Active;
        }

        private sealed class Chunk
        {
            public Rigidbody Body;
            public float Born;
            public bool Active;
        }

        private readonly List<Arc> arcs = new List<Arc>();
        private readonly List<Chunk> chunks = new List<Chunk>();

        private void Awake()
        {
            kit = ProceduralDominoBuilder.Instance != null ? ProceduralDominoBuilder.Instance : GetComponent<ProceduralDominoBuilder>();
            if (kit == null) kit = FindBuilder();
            kit.EnsureInitialised();
            sparks = MakeSystem("Sparks", 1.5f, true, ParticleSystemRenderMode.Stretch);
            trails = MakeSystem("WaveTrails", 0f, true, ParticleSystemRenderMode.Billboard);
            glow = MakeSystem("Glow", 0f, false, ParticleSystemRenderMode.Billboard);
            smoke = MakeSystem("Smoke", -0.05f, false, ParticleSystemRenderMode.Billboard);
            confetti = MakeSystem("Confetti", 0.35f, false, ParticleSystemRenderMode.Billboard);
            shards = MakeSystem("Shards", 1.8f, false, ParticleSystemRenderMode.Stretch);
            var lim = confetti.limitVelocityOverLifetime;
            lim.enabled = true;
            lim.limit = 1.2f;
            lim.dampen = 0.08f;
            var rot = confetti.rotationOverLifetime;
            rot.enabled = true;
            rot.z = new ParticleSystem.MinMaxCurve(-6f, 6f);
            var smokeLim = smoke.limitVelocityOverLifetime;
            smokeLim.enabled = true;
            smokeLim.limit = 0.3f;
            smokeLim.dampen = 0.15f;
        }

        private static ProceduralDominoBuilder FindBuilder()
        {
#if UNITY_2023_1_OR_NEWER
            return Object.FindFirstObjectByType<ProceduralDominoBuilder>();
#else
            return Object.FindObjectOfType<ProceduralDominoBuilder>();
#endif
        }

        private ParticleSystem MakeSystem(string name, float gravity, bool withTrails, ParticleSystemRenderMode mode)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.playOnAwake = false;
            main.loop = true;
            main.duration = 1f;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = 3000;
            main.gravityModifier = gravity;
            main.startSpeed = 0f;
            main.startLifetime = 1f;
            main.startSize = 0.1f;
            main.scalingMode = ParticleSystemScalingMode.Hierarchy;
            var emission = ps.emission;
            emission.enabled = false;
            var shape = ps.shape;
            shape.enabled = false;

            var col = ps.colorOverLifetime;
            col.enabled = true;
            var grad = new Gradient();
            grad.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0.9f, 0.55f), new GradientAlphaKey(0f, 1f) });
            col.color = grad;
            var size = ps.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0f, 1f, 1f, 0.15f));

            var r = go.GetComponent<ParticleSystemRenderer>();
            r.sharedMaterial = kit.ParticleMat;
            r.renderMode = mode;
            if (mode == ParticleSystemRenderMode.Stretch)
            {
                r.velocityScale = 0.06f;
                r.lengthScale = 1.2f;
            }
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            if (withTrails)
            {
                var tr = ps.trails;
                tr.enabled = true;
                tr.ratio = 1f;
                tr.lifetime = 0.22f;
                tr.dieWithParticles = true;
                tr.inheritParticleColor = true;
                tr.widthOverTrail = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 1f, 1f, 0f));
                tr.minVertexDistance = 0.03f;
                r.trailMaterial = kit.TrailMat;
            }
            ps.Play();
            return ps;
        }

        private float Rand(float a, float b) => a + (float)rng.NextDouble() * (b - a);
        private Vector3 RandDir() => new Vector3(Rand(-1f, 1f), Rand(-1f, 1f), Rand(-1f, 1f));

        private static void Emit(ParticleSystem ps, Vector3 pos, Vector3 vel, Color color, float size, float life)
        {
            var p = new ParticleSystem.EmitParams
            {
                position = pos,
                velocity = vel,
                startColor = color,
                startSize = size,
                startLifetime = life,
                applyShapeToPosition = false,
            };
            ps.Emit(p, 1);
        }

        // ------------------------------------------------------------------
        // Effects
        // ------------------------------------------------------------------

        /// <summary>Golden sparks thrown forward from a falling domino.</summary>
        public void ToppleSparks(Vector3 pos, Vector3 travel, int count = 6)
        {
            var c = kit.SparkColor;
            for (int i = 0; i < count; i++)
            {
                var v = travel * Rand(0.8f, 2.2f) + Vector3.up * Rand(1.2f, 2.6f) + RandDir() * 0.7f;
                Emit(sparks, pos + Vector3.up * 0.2f, v, Color.Lerp(c, Color.white, Rand(0f, 0.4f)), Rand(0.035f, 0.07f), Rand(0.35f, 0.7f));
            }
            Emit(glow, pos + Vector3.up * 0.15f, Vector3.zero, new Color(c.r, c.g, c.b, 0.55f), 0.55f, 0.25f);
        }

        /// <summary>Spark trail that rides the wave from one tile to the next.</summary>
        public void WaveTrail(Vector3 from, Vector3 to, float duration)
        {
            var c = kit.SparkColor;
            duration = Mathf.Max(0.04f, duration);
            for (int i = 0; i < 3; i++)
            {
                var start = from + Vector3.up * Rand(0.15f, 0.35f) + new Vector3(Rand(-0.08f, 0.08f), 0, Rand(-0.08f, 0.08f));
                var end = to + Vector3.up * Rand(0.15f, 0.35f);
                Emit(trails, start, (end - start) / duration, Color.Lerp(c, Color.white, 0.3f), Rand(0.05f, 0.09f), duration);
            }
        }

        public void Burst(Vector3 pos, Color color, int count, float speed, float size, float life)
        {
            for (int i = 0; i < count; i++)
                Emit(glow, pos, RandDir().normalized * Rand(speed * 0.4f, speed), color, Rand(size * 0.6f, size), Rand(life * 0.6f, life));
        }

        public void Explosion(Vector3 pos)
        {
            var hot = new Color(1f, 0.75f, 0.25f);
            var fire = new Color(1f, 0.35f, 0.08f);
            Emit(glow, pos + Vector3.up * 0.3f, Vector3.zero, new Color(1f, 0.95f, 0.8f, 1f), 3.2f, 0.18f);
            for (int i = 0; i < 26; i++)
            {
                var d = RandDir();
                d.y = Mathf.Abs(d.y) + 0.3f;
                Emit(glow, pos + Vector3.up * 0.25f, d.normalized * Rand(1.5f, 4.2f), Color.Lerp(hot, fire, Rand(0f, 1f)), Rand(0.25f, 0.6f), Rand(0.25f, 0.5f));
            }
            for (int i = 0; i < 14; i++)
            {
                var d = RandDir();
                d.y = Mathf.Abs(d.y);
                Emit(smoke, pos + Vector3.up * 0.3f + d * 0.2f, d * Rand(0.4f, 1.2f) + Vector3.up * 0.6f,
                    new Color(0.35f, 0.32f, 0.33f, 0.55f), Rand(0.5f, 0.95f), Rand(0.9f, 1.6f));
            }
            for (int i = 0; i < 30; i++)
            {
                var d = RandDir();
                d.y = Mathf.Abs(d.y) + 0.2f;
                Emit(sparks, pos + Vector3.up * 0.3f, d.normalized * Rand(3f, 6.5f), Color.Lerp(hot, Color.white, Rand(0f, 0.5f)), Rand(0.04f, 0.08f), Rand(0.4f, 0.9f));
            }
        }

        public void CrystalBurst(Vector3 pos, Color color)
        {
            for (int i = 0; i < 18; i++)
            {
                var d = RandDir();
                d.y = Mathf.Abs(d.y) + 0.4f;
                Emit(shards, pos + Vector3.up * 0.35f, d.normalized * Rand(1.5f, 3.5f), Color.Lerp(color, Color.white, Rand(0f, 0.5f)), Rand(0.05f, 0.1f), Rand(0.5f, 0.9f));
            }
            Burst(pos + Vector3.up * 0.35f, new Color(color.r, color.g, color.b, 0.8f), 6, 0.8f, 0.5f, 0.35f);
        }

        public void Zap(Vector3 pos, Color color)
        {
            Emit(glow, pos, Vector3.zero, Color.white, 1.4f, 0.12f);
            for (int i = 0; i < 16; i++)
                Emit(sparks, pos, RandDir().normalized * Rand(1.5f, 3.5f) + Vector3.up, Color.Lerp(color, Color.white, Rand(0f, 0.6f)), Rand(0.03f, 0.06f), Rand(0.2f, 0.45f));
        }

        public void Dust(Vector3 pos)
        {
            for (int i = 0; i < 7; i++)
            {
                var d = new Vector3(Rand(-1f, 1f), Rand(0.1f, 0.5f), Rand(-1f, 1f));
                Emit(smoke, pos + Vector3.up * 0.05f, d * 0.6f, new Color(0.85f, 0.8f, 0.72f, 0.45f), Rand(0.2f, 0.4f), Rand(0.5f, 0.9f));
            }
        }

        public void Confetti(Vector3 centre, float radius)
        {
            Color[] palette =
            {
                new Color(1f, 0.42f, 0.29f), new Color(1f, 0.79f, 0.24f), new Color(0.36f, 0.78f, 0.63f),
                new Color(0.36f, 0.66f, 0.96f), new Color(0.48f, 0.36f, 0.78f), Color.white,
            };
            for (int i = 0; i < 160; i++)
            {
                var pos = centre + new Vector3(Rand(-radius, radius), Rand(1.5f, 3.5f), Rand(-radius, radius));
                var vel = new Vector3(Rand(-0.6f, 0.6f), Rand(0.5f, 2.5f), Rand(-0.6f, 0.6f));
                Emit(confetti, pos, vel, palette[i % palette.Length], Rand(0.07f, 0.13f), Rand(2.2f, 3.4f));
            }
        }

        /// <summary>Energy arc from a switch to one of its gates.</summary>
        public void SwitchBeam(Vector3 from, Vector3 to, float duration, Color color)
        {
            Arc arc = null;
            foreach (var a in arcs) if (!a.Active) { arc = a; break; }
            if (arc == null)
            {
                var go = kit.Part("SwitchArc", kit.SparkMesh, kit.SparkMat, transform, Vector3.zero, Quaternion.identity, Vector3.one * 2.2f, false);
                var trail = go.AddComponent<TrailRenderer>();
                trail.time = 0.25f;
                trail.minVertexDistance = 0.04f;
                trail.widthMultiplier = 0.12f;
                trail.widthCurve = AnimationCurve.Linear(0f, 1f, 1f, 0f);
                trail.sharedMaterial = kit.TrailMat;
                trail.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                arc = new Arc { T = go.transform, Trail = trail };
                arcs.Add(arc);
            }
            arc.From = from + Vector3.up * 0.4f;
            arc.To = to + Vector3.up * 0.3f;
            arc.Start = Time.time;
            arc.Duration = Mathf.Max(0.08f, duration);
            arc.Height = 0.8f + Vector3.Distance(from, to) * 0.18f;
            arc.Active = true;
            arc.T.position = arc.From;
            arc.Trail.Clear();
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(color, 0f), new GradientColorKey(Color.white, 1f) },
                      new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0f, 1f) });
            arc.Trail.colorGradient = g;
            arc.T.gameObject.SetActive(true);
        }

        /// <summary>Stone breaks into tumbling physical chunks (purely cosmetic).</summary>
        public void Rubble(Vector3 pos, int seed)
        {
            var local = new System.Random(seed);
            for (int i = 0; i < 6; i++)
            {
                Chunk ch = null;
                foreach (var c in chunks) if (!c.Active) { ch = c; break; }
                if (ch == null)
                {
                    var go = kit.Part("Chunk", kit.ChunkMesh, kit.StoneMat, transform, Vector3.zero);
                    var body = go.AddComponent<Rigidbody>();
                    body.mass = 0.2f;
                    go.AddComponent<BoxCollider>().size = new Vector3(0.2f, 0.16f, 0.18f);
                    ch = new Chunk { Body = body };
                    chunks.Add(ch);
                }
                float a = (float)local.NextDouble() * Mathf.PI * 2f;
                var outward = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                var t = ch.Body.transform;
                t.gameObject.SetActive(true);
                t.position = pos + Vector3.up * 0.3f + outward * 0.15f;
                t.rotation = Quaternion.Euler((float)local.NextDouble() * 360f, (float)local.NextDouble() * 360f, 0f);
                t.localScale = Vector3.one * (0.7f + (float)local.NextDouble() * 0.6f);
                ch.Body.isKinematic = false;
                ch.Body.AddForce(outward * (1.2f + (float)local.NextDouble()) + Vector3.up * (2.2f + (float)local.NextDouble() * 1.5f), ForceMode.VelocityChange);
                ch.Body.AddTorque(new Vector3((float)local.NextDouble() * 10f, (float)local.NextDouble() * 10f, 0f), ForceMode.VelocityChange);
                ch.Born = Time.time;
                ch.Active = true;
            }
            for (int i = 0; i < 8; i++)
                Emit(smoke, pos + Vector3.up * 0.25f, new Vector3(Rand(-1f, 1f), Rand(0.2f, 1f), Rand(-1f, 1f)) * 0.7f,
                    new Color(0.6f, 0.58f, 0.6f, 0.6f), Rand(0.3f, 0.6f), Rand(0.6f, 1.1f));
        }

        public void ClearAll()
        {
            foreach (var ps in new[] { sparks, trails, glow, smoke, confetti, shards })
                if (ps != null) ps.Clear();
            foreach (var a in arcs) { a.Active = false; a.T.gameObject.SetActive(false); }
            foreach (var c in chunks) { c.Active = false; c.Body.gameObject.SetActive(false); }
        }

        private void Update()
        {
            foreach (var a in arcs)
            {
                if (!a.Active) continue;
                float u = (Time.time - a.Start) / a.Duration;
                if (u >= 1.4f)
                {
                    a.Active = false;
                    a.T.gameObject.SetActive(false);
                    continue;
                }
                float k = Mathf.Clamp01(u);
                var mid = (a.From + a.To) * 0.5f + Vector3.up * a.Height;
                var p = (1 - k) * (1 - k) * a.From + 2 * (1 - k) * k * mid + k * k * a.To;
                a.T.position = p;
            }
            foreach (var c in chunks)
            {
                if (!c.Active) continue;
                float age = Time.time - c.Born;
                if (age > 1.2f)
                {
                    float s = Mathf.Clamp01(1f - (age - 1.2f) / 0.4f);
                    c.Body.transform.localScale = Vector3.one * s * 0.9f;
                    if (s <= 0f)
                    {
                        c.Active = false;
                        c.Body.isKinematic = true;
                        c.Body.gameObject.SetActive(false);
                    }
                }
            }
        }
    }
}
