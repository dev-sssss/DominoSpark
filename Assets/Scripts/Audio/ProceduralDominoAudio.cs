// Domino Spark: procedural audio. Every sound is synthesised at start-up, so the
// game ships no audio files. The domino clack is a tuned, struck-wood tone: each
// consecutive clack in a cascade climbs a major pentatonic scale, so a long
// clean chain plays a rising melody and a branching cascade plays chords.

using System.Collections.Generic;
using UnityEngine;

namespace DominoSpark.Audio
{
    [DisallowMultipleComponent]
    public sealed class ProceduralDominoAudio : MonoBehaviour
    {
        public static ProceduralDominoAudio Instance { get; private set; }

        /// <summary>Major pentatonic degrees in semitones.</summary>
        public static readonly int[] Pentatonic = { 0, 2, 4, 7, 9 };
        private const int Octaves = 3;
        private const float BaseFrequency = 392f; // G4: bright but not shrill

        [Range(0f, 1f)] public float MasterVolume = 0.8f;
        public bool Muted;

        private int sampleRate;
        private AudioClip[] clacks;
        private AudioClip explosion, zap, chime, laser, boing, crystal, fanfare, fail, click, coin, fuse, thud, whoosh, lockClip, star;
        private readonly List<AudioSource> pool = new List<AudioSource>();
        private int next;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(this);
                return;
            }
            Instance = this;
            sampleRate = AudioSettings.outputSampleRate > 0 ? AudioSettings.outputSampleRate : 44100;
            for (int i = 0; i < 16; i++)
            {
                var src = gameObject.AddComponent<AudioSource>();
                src.playOnAwake = false;
                src.spatialBlend = 0f;
                src.loop = false;
                pool.Add(src);
            }
            BuildClips();
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        // ------------------------------------------------------------------
        // Note mapping
        // ------------------------------------------------------------------

        /// <summary>
        /// Semitone offset of the n-th consecutive clack (0-based). The first ten
        /// climb two octaves of the pentatonic scale; after that the melody keeps
        /// cycling the top octave, so long chains stay bright and never run off
        /// the end of the range.
        /// </summary>
        public static int ClackSemitone(int n)
        {
            if (n < 0) n = 0;
            if (n < 10) return 12 * (n / 5) + Pentatonic[n % 5];
            return 24 + Pentatonic[(n - 10) % 5];
        }

        private static int NoteIndex(int semitone)
        {
            int oct = semitone / 12;
            int deg = System.Array.IndexOf(Pentatonic, semitone % 12);
            if (deg < 0) deg = 0;
            return Mathf.Clamp(oct * 5 + deg, 0, Octaves * 5 - 1);
        }

        // ------------------------------------------------------------------
        // Playback
        // ------------------------------------------------------------------
        private void Play(AudioClip clip, float volume, float pitch = 1f)
        {
            if (clip == null || Muted || MasterVolume <= 0f) return;
            AudioSource src = null;
            for (int i = 0; i < pool.Count; i++)
            {
                var s = pool[(next + i) % pool.Count];
                if (!s.isPlaying) { src = s; next = (next + i + 1) % pool.Count; break; }
            }
            if (src == null)
            {
                src = pool[next];
                next = (next + 1) % pool.Count;
            }
            src.clip = clip;
            src.volume = volume * MasterVolume;
            src.pitch = Mathf.Clamp(pitch, 0.25f, 3f);
            src.Play();
        }

        /// <summary>The clack of the n-th consecutive tick; extra voices add a pentatonic chord.</summary>
        public void Clack(int combo, int voices, float pitchScale = 1f)
        {
            int idx = NoteIndex(ClackSemitone(combo));
            float vol = voices > 1 ? 0.55f : 0.7f;
            Play(clacks[idx], vol, pitchScale);
            if (voices > 1) Play(clacks[Mathf.Max(0, idx - 2)], vol * 0.6f, pitchScale);
            if (voices > 2) Play(clacks[Mathf.Max(0, idx - 5)], vol * 0.45f, pitchScale);
        }

        public void Explosion() => Play(explosion, 0.9f, Random.Range(0.92f, 1.06f));
        public void Zap() => Play(zap, 0.6f);
        public void SwitchChime() => Play(chime, 0.7f);
        public void LaserDown() => Play(laser, 0.55f);
        public void Boing() => Play(boing, 0.65f);
        public void Crystal() => Play(crystal, 0.6f, Random.Range(0.95f, 1.1f));
        public void Fanfare() => Play(fanfare, 0.8f);
        public void Fail() => Play(fail, 0.7f);
        public void Click() => Play(click, 0.5f);
        public void Coin() => Play(coin, 0.6f);
        public void Fuse() => Play(fuse, 0.4f);
        public void Thud() => Play(thud, 0.55f, Random.Range(0.9f, 1.1f));
        public void Whoosh() => Play(whoosh, 0.45f);
        public void Lock() => Play(lockClip, 0.6f);
        public void Star(int index) => Play(star, 0.6f, Mathf.Pow(2f, Pentatonic[Mathf.Clamp(index, 0, 4)] / 12f));

        // ------------------------------------------------------------------
        // Synthesis
        // ------------------------------------------------------------------
        private delegate float Voice(float t, ref uint rng);

        private AudioClip Make(string name, float seconds, Voice voice, uint seed = 1u)
        {
            int n = Mathf.Max(1, Mathf.CeilToInt(seconds * sampleRate));
            var data = new float[n];
            uint rng = seed;
            float peak = 0.0001f;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)sampleRate;
                float v = voice(t, ref rng);
                // 3 ms fade-in and 10 ms fade-out to avoid clicks
                float fin = Mathf.Clamp01(t / 0.003f);
                float fout = Mathf.Clamp01((seconds - t) / 0.01f);
                v *= fin * fout;
                data[i] = v;
                peak = Mathf.Max(peak, Mathf.Abs(v));
            }
            float norm = 0.9f / peak;
            for (int i = 0; i < n; i++) data[i] *= norm;
            var clip = AudioClip.Create(name, n, 1, sampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }

        private static float Noise(ref uint s)
        {
            s ^= s << 13;
            s ^= s >> 17;
            s ^= s << 5;
            return (s & 0xFFFFFF) / (float)0x7FFFFF - 1f;
        }

        private static float Sin(float f, float t) => Mathf.Sin(2f * Mathf.PI * f * t);

        private void BuildClips()
        {
            clacks = new AudioClip[Octaves * 5];
            for (int o = 0; o < Octaves; o++)
            {
                for (int d = 0; d < 5; d++)
                {
                    int semi = o * 12 + Pentatonic[d];
                    float f = BaseFrequency * Mathf.Pow(2f, semi / 12f);
                    float lp = 0f;
                    clacks[o * 5 + d] = Make("Clack" + semi, 0.32f, (float t, ref uint r) =>
                    {
                        // struck wood: noisy transient, tuned body, inharmonic overtone
                        float n = Noise(ref r);
                        lp += (n - lp) * 0.35f;
                        float click = (n - lp) * Mathf.Exp(-t * 220f) * 0.9f;
                        float body = Sin(f, t) * Mathf.Exp(-t * 16f);
                        float over = Sin(f * 2.76f, t) * Mathf.Exp(-t * 34f) * 0.35f;
                        float knock = Sin(f * 0.5f, t) * Mathf.Exp(-t * 40f) * 0.4f;
                        return click + body * 0.8f + over + knock;
                    }, (uint)(semi * 7919 + 13));
                }
            }

            float elp = 0f, elp2 = 0f;
            explosion = Make("Explosion", 1.3f, (float t, ref uint r) =>
            {
                float n = Noise(ref r);
                float cut = Mathf.Lerp(0.5f, 0.03f, Mathf.Clamp01(t / 0.9f));
                elp += (n - elp) * cut;
                elp2 += (elp - elp2) * cut;
                float rumble = elp2 * Mathf.Exp(-t * 3.2f) * 2.2f;
                float thump = Sin(55f * (1f + Mathf.Exp(-t * 18f) * 1.5f), t) * Mathf.Exp(-t * 7f) * 1.2f;
                float crack = n * Mathf.Exp(-t * 60f) * 0.6f;
                return rumble + thump + crack;
            }, 991u);

            zap = Make("Zap", 0.35f, (float t, ref uint r) =>
            {
                float f = 900f - t * 1800f;
                float mod = Sin(70f, t) * 6f;
                return (Mathf.Sign(Mathf.Sin(2f * Mathf.PI * f * t + mod)) * 0.4f + Noise(ref r) * 0.3f) * Mathf.Exp(-t * 9f);
            }, 17u);

            chime = Make("Chime", 1.1f, (float t, ref uint r) =>
            {
                float f = 1046.5f;
                return (Sin(f, t) + Sin(f * 2.0f, t) * 0.4f + Sin(f * 3.01f, t) * 0.22f + Sin(f * 4.17f, t) * 0.12f)
                       * Mathf.Exp(-t * 4.2f) + Sin(f * 1.5f, t) * Mathf.Exp(-t * 6f) * 0.3f * Mathf.Clamp01((t - 0.06f) * 50f);
            });

            laser = Make("LaserDown", 0.5f, (float t, ref uint r) =>
            {
                float phase = 2f * Mathf.PI * (1400f * t - 1100f * t * t);
                return (Mathf.Sin(phase) + Mathf.Sin(phase * 1.5f) * 0.3f) * Mathf.Exp(-t * 5f);
            });

            boing = Make("Boing", 0.45f, (float t, ref uint r) =>
            {
                float f = 180f + 520f * (1f - Mathf.Exp(-t * 9f));
                float wob = 1f + Mathf.Sin(t * 70f) * 0.06f * Mathf.Exp(-t * 6f);
                return Sin(f * wob, t) * Mathf.Exp(-t * 6f);
            });

            crystal = Make("Crystal", 0.9f, (float t, ref uint r) =>
            {
                float s = 0f;
                float[] partials = { 2093f, 2637f, 3136f, 4186f, 5274f };
                for (int i = 0; i < partials.Length; i++)
                    s += Sin(partials[i], t) * Mathf.Exp(-t * (5f + i * 2.5f)) / (1f + i * 0.6f);
                return s + Noise(ref r) * Mathf.Exp(-t * 90f) * 0.5f;
            }, 77u);

            fanfare = Make("Fanfare", 1.6f, (float t, ref uint r) =>
            {
                int[] notes = { 0, 4, 7, 12, 16, 19, 24 };
                float s = 0f;
                for (int i = 0; i < notes.Length; i++)
                {
                    float start = i * 0.085f;
                    if (t < start) break;
                    float lt = t - start;
                    float f = 523.25f * Mathf.Pow(2f, notes[i] / 12f);
                    float env = Mathf.Exp(-lt * (i == notes.Length - 1 ? 2.2f : 6f));
                    s += (Sin(f, lt) + Sin(f * 2f, lt) * 0.3f + Sin(f * 3f, lt) * 0.1f) * env;
                }
                return s;
            });

            fail = Make("Fail", 0.9f, (float t, ref uint r) =>
            {
                float f = 330f * Mathf.Pow(2f, -t * 1.1f);
                float trem = 1f + Mathf.Sin(t * 38f) * 0.25f;
                return (Sin(f, t) + Sin(f * 1.19f, t) * 0.6f) * Mathf.Exp(-t * 2.8f) * trem;
            });

            click = Make("Click", 0.06f, (float t, ref uint r) => (Sin(2200f, t) * 0.6f + Noise(ref r) * 0.4f) * Mathf.Exp(-t * 120f), 3u);

            coin = Make("Coin", 0.5f, (float t, ref uint r) =>
            {
                float f = t < 0.07f ? 1318.5f : 1975.5f;
                return (Sin(f, t) + Sin(f * 2f, t) * 0.25f) * Mathf.Exp(-(t < 0.07f ? t : t - 0.07f) * 7f);
            });

            float flp = 0f;
            fuse = Make("Fuse", 0.7f, (float t, ref uint r) =>
            {
                float n = Noise(ref r);
                flp += (n - flp) * 0.6f;
                float crackle = (Noise(ref r) > 0.93f ? 1f : 0f) * 0.8f;
                return ((n - flp) * 0.5f + crackle * Mathf.Exp(-t * 2f)) * Mathf.Clamp01(t * 30f) * Mathf.Exp(-t * 2.4f);
            }, 555u);

            float tlp = 0f;
            thud = Make("Thud", 0.3f, (float t, ref uint r) =>
            {
                float n = Noise(ref r);
                tlp += (n - tlp) * 0.08f;
                return (Sin(95f, t) * 0.9f + tlp * 2f) * Mathf.Exp(-t * 18f);
            }, 31u);

            float wlp = 0f;
            whoosh = Make("Whoosh", 0.3f, (float t, ref uint r) =>
            {
                float n = Noise(ref r);
                float cut = 0.05f + 0.4f * Mathf.Sin(Mathf.Clamp01(t / 0.3f) * Mathf.PI);
                wlp += (n - wlp) * cut;
                return wlp * Mathf.Sin(Mathf.Clamp01(t / 0.3f) * Mathf.PI);
            }, 4242u);

            lockClip = Make("Lock", 0.4f, (float t, ref uint r) =>
            {
                float a = Sin(880f, t) * Mathf.Exp(-t * 12f);
                float b = t > 0.08f ? Sin(1318.5f, t - 0.08f) * Mathf.Exp(-(t - 0.08f) * 8f) : 0f;
                return a + b + Noise(ref r) * Mathf.Exp(-t * 200f) * 0.4f;
            }, 9u);

            star = Make("Star", 0.6f, (float t, ref uint r) =>
                (Sin(1567.98f, t) + Sin(3135.96f, t) * 0.3f + Sin(4703.9f, t) * 0.12f) * Mathf.Exp(-t * 5f));
        }
    }
}
