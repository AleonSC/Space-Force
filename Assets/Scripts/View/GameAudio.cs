using Orbital.Core;
using UnityEngine;

namespace Orbital.View
{
    public enum Sfx
    {
        Launch, Thump, Chime, Boom, Crackle, Ping, Zap, Whoosh, Fanfare, Cash, Denied, Alarm, Warning, Heartbeat, Milestone, Click
    }

    /// <summary>
    /// Sound for the whole game. Every clip is synthesised at startup (no imported assets). Listens to the
    /// simulation's event stream like <see cref="EffectsView"/>, and plays UI sounds through <see cref="Play"/>.
    /// Busy events are rate-limited per sound so a cascade or 8x speed stays a texture, not a wall of noise.
    /// Events outside the selected band play quieter. A heartbeat speeds up as the worst band nears runaway.
    /// [V] mutes (remembered between sessions).
    /// </summary>
    public sealed class GameAudio : MonoBehaviour
    {
        private const int Rate = 44100;
        private const int Voices = 20;
        private const string MutePref = "Orbital.Muted";

        public static GameAudio Instance { get; private set; }

        private GameController _controller;
        private AudioClip[] _clips;
        private AudioSource[] _voices;
        private int _nextVoice;
        private float[] _lastPlayed;
        private int[] _burstCount;
        private long _cursor;
        private float _heartTimer;
        private readonly System.Random _rng = new System.Random(5);

        /// <summary>Minimum real seconds between two plays of each sound (index = Sfx).</summary>
        private static readonly float[] MinInterval =
        {
            0.25f, 0.08f, 0.07f, 0.12f, 0.09f, 0.12f, 0.05f, 0.3f, 0.5f, 0.05f, 0.15f, 1.5f, 0.6f, 0.3f, 0.5f, 0.03f
        };

        public bool Muted
        {
            get => AudioListener.volume <= 0f;
            set
            {
                AudioListener.volume = value ? 0f : 1f;
                PlayerPrefs.SetInt(MutePref, value ? 1 : 0);
            }
        }

        public static GameAudio Create(Transform parent, GameController controller, Camera camera)
        {
#if UNITY_2022_2_OR_NEWER
            bool hasListener = Object.FindAnyObjectByType<AudioListener>() != null;
#else
            bool hasListener = Object.FindObjectOfType<AudioListener>() != null;
#endif
            if (!hasListener) camera.gameObject.AddComponent<AudioListener>();

            var go = new GameObject("Audio");
            go.transform.SetParent(parent, false);
            var a = go.AddComponent<GameAudio>();
            a._controller = controller;
            a._cursor = controller.Sim.Events.Head; // startup/offline events are not replayed
            a.Build();
            a.Muted = PlayerPrefs.GetInt(MutePref, 0) == 1;
            Instance = a;
            return a;
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        private void Build()
        {
            int n = System.Enum.GetValues(typeof(Sfx)).Length;
            _clips = new AudioClip[n];
            _lastPlayed = new float[n];
            _burstCount = new int[n];
            for (int i = 0; i < n; i++)
            {
                _lastPlayed[i] = -10f;
                _clips[i] = Synth.Make((Sfx)i);
            }
            _voices = new AudioSource[Voices];
            for (int i = 0; i < Voices; i++)
            {
                var src = gameObject.AddComponent<AudioSource>();
                src.playOnAwake = false;
                src.spatialBlend = 0f;
                src.ignoreListenerPause = true;
                _voices[i] = src;
            }
        }

        /// <summary>Plays a sound now (no-op before the game is built). Pitch gets a little random spread.</summary>
        public static void Play(Sfx sfx, float volume = 1f, float pitch = 1f) => Instance?.PlayInternal(sfx, volume, pitch, false);

        private void PlayInternal(Sfx sfx, float volume, float pitch, bool limited)
        {
            int i = (int)sfx;
            float now = Time.unscaledTime;
            if (limited && now - _lastPlayed[i] < MinInterval[i]) return;
            _lastPlayed[i] = now;

            // Take a free voice, else steal the oldest in round-robin order.
            AudioSource src = null;
            for (int k = 0; k < Voices; k++)
            {
                var v = _voices[(_nextVoice + k) % Voices];
                if (!v.isPlaying) { src = v; _nextVoice = (_nextVoice + k + 1) % Voices; break; }
            }
            if (src == null)
            {
                src = _voices[_nextVoice];
                _nextVoice = (_nextVoice + 1) % Voices;
            }
            src.clip = _clips[i];
            src.volume = Mathf.Clamp01(volume);
            src.pitch = pitch * (0.95f + 0.1f * (float)_rng.NextDouble());
            src.Play();
        }

        private void Update()
        {
#if ENABLE_LEGACY_INPUT_MANAGER
            if (Input.GetKeyDown(KeyCode.V)) Muted = !Muted;
#endif
            var sim = _controller.Sim;
            var events = sim.Events;
            int selected = sim.State.selectedShell;
            _cursor = events.ClampCursor(_cursor);
            for (; _cursor < events.Head; _cursor++)
            {
                ref readonly var e = ref events.Get(_cursor);
                float vol = e.shell < 0 || e.shell == selected ? 1f : 0.45f;
                switch (e.type)
                {
                    case SimEventType.Launch: Limited(Sfx.Launch, 0.8f * vol); break;
                    case SimEventType.AutoLaunch: Limited(Sfx.Launch, 0.35f * vol); break;
                    case SimEventType.RecoveryLaunch:
                    case SimEventType.MoonCargoSent: Limited(Sfx.Launch, 0.8f); break;
                    case SimEventType.MoonReached: Limited(Sfx.Chime, 0.5f, 0.75f); break;
                    case SimEventType.MoonLanding: Limited(Sfx.Fanfare, 0.9f); break;
                    case SimEventType.StageSeparation: Limited(Sfx.Thump, 0.35f * vol); break;
                    case SimEventType.BoosterLanded: Limited(Sfx.Thump, 0.3f * vol, 0.8f); break;
                    case SimEventType.OrbitInsertion: Limited(Sfx.Chime, 0.55f * vol); break;
                    case SimEventType.SatelliteDestroyed:
                    case SimEventType.LaunchLost:
                    case SimEventType.MoonCargoLost: Limited(Sfx.Boom, 0.9f * vol); break;
                    case SimEventType.Breakup: Limited(Sfx.Boom, 0.55f * vol, 1.25f); break;
                    case SimEventType.DebrisCollision: Limited(Sfx.Crackle, 0.3f * vol); break;
                    case SimEventType.ShieldHit: Limited(Sfx.Ping, 0.45f * vol); break;
                    case SimEventType.CleanupDeorbit: Limited(Sfx.Zap, 0.3f * vol, 0.8f); break;
                    case SimEventType.ManualClean: Limited(Sfx.Zap, 0.3f * vol); break;
                    case SimEventType.Reentry: Limited(Sfx.Whoosh, 0.18f * vol); break;
                    case SimEventType.AsteroidCaptured: Limited(Sfx.Ping, 0.35f, 0.6f); break;
                    case SimEventType.MiningStarted: Limited(Sfx.Chime, 0.5f, 0.75f); break;
                    case SimEventType.AsteroidRecovered: Limited(Sfx.Fanfare, 1f); break;
                    case SimEventType.RecoveryMissed: Limited(Sfx.Boom, 0.9f); break;
                    case SimEventType.RunawayStarted: Limited(Sfx.Alarm, 0.9f); break;
                    case SimEventType.RunawayEnded: Limited(Sfx.Chime, 0.7f, 0.75f); break;
                    case SimEventType.UpgradeBought:
                    case SimEventType.ModuleFitted: Limited(Sfx.Cash, 0.7f); break;
                    case SimEventType.CleanupRevealed: Limited(Sfx.Warning, 0.7f); break;
                }
            }
            Heartbeat(sim);
        }

        private void Limited(Sfx sfx, float volume, float pitch = 1f) => PlayInternal(sfx, volume, pitch, true);

        /// <summary>A heartbeat that starts once the worst band is past half danger and quickens towards runaway.</summary>
        private void Heartbeat(Orbital.Simulation.SimulationService sim)
        {
            float danger = ViewColors.MaxDangerLevel(sim, out _);
            if (danger < 0.5f || _controller.Paused) { _heartTimer = 0f; return; }
            _heartTimer -= Time.unscaledDeltaTime;
            if (_heartTimer > 0f) return;
            float k = Mathf.InverseLerp(0.5f, 1f, danger);
            _heartTimer = Mathf.Lerp(1.3f, 0.55f, k);
            PlayInternal(Sfx.Heartbeat, Mathf.Lerp(0.25f, 0.6f, k), 1f, false);
        }

        // ------------------------------------------------------------------ synthesis

        /// <summary>Small procedural synth: every clip is a few lines of oscillators, noise and envelopes.</summary>
        private static class Synth
        {
            private const float TwoPi = Mathf.PI * 2f;

            public static AudioClip Make(Sfx sfx)
            {
                float[] d;
                switch (sfx)
                {
                    case Sfx.Launch: d = Launch(); break;
                    case Sfx.Thump: d = Thump(); break;
                    case Sfx.Chime: d = Chime(); break;
                    case Sfx.Boom: d = Boom(); break;
                    case Sfx.Crackle: d = Crackle(); break;
                    case Sfx.Ping: d = Ping(); break;
                    case Sfx.Zap: d = Zap(); break;
                    case Sfx.Whoosh: d = Whoosh(); break;
                    case Sfx.Fanfare: d = Arpeggio(new[] { 523.25f, 659.25f, 783.99f, 1046.5f }, 0.09f, 0.9f); break;
                    case Sfx.Milestone: d = Arpeggio(new[] { 392f, 523.25f, 659.25f, 783.99f, 1046.5f, 1318.5f }, 0.07f, 1.3f); break;
                    case Sfx.Cash: d = Cash(); break;
                    case Sfx.Denied: d = Denied(); break;
                    case Sfx.Alarm: d = Alarm(); break;
                    case Sfx.Warning: d = Warning(); break;
                    case Sfx.Heartbeat: d = Heartbeat(); break;
                    default: d = Click(); break;
                }
                Normalize(d, 0.9f);
                var clip = AudioClip.Create(sfx.ToString(), d.Length, 1, Rate, false);
                clip.SetData(d, 0);
                return clip;
            }

            private static float[] Buffer(float seconds) => new float[Mathf.CeilToInt(seconds * Rate)];

            private static void Normalize(float[] d, float peak)
            {
                float max = 1e-6f;
                for (int i = 0; i < d.Length; i++) max = Mathf.Max(max, Mathf.Abs(d[i]));
                float k = peak / max;
                for (int i = 0; i < d.Length; i++) d[i] *= k;
                // 3 ms fade at both ends: no clicks.
                int f = Mathf.Min(d.Length / 2, Rate * 3 / 1000);
                for (int i = 0; i < f; i++)
                {
                    float g = i / (float)f;
                    d[i] *= g;
                    d[d.Length - 1 - i] *= g;
                }
            }

            /// <summary>Attack-then-exponential-decay envelope.</summary>
            private static float Env(float t, float attack, float decay) =>
                t < attack ? t / attack : Mathf.Exp(-(t - attack) * decay);

            /// <summary>Softened square (tanh of a sine): warmer than a hard square.</summary>
            private static float Soft(float phase, float drive = 3f) => (float)System.Math.Tanh(Mathf.Sin(phase) * drive);

            /// <summary>Sine tone with a decaying envelope added into the buffer.</summary>
            private static void Tone(float[] d, float start, float freq, float amp, float decay, float attack = 0.005f, bool soft = false)
            {
                int s0 = (int)(start * Rate);
                float phase = 0;
                for (int i = s0; i < d.Length; i++)
                {
                    float t = (i - s0) / (float)Rate;
                    float e = Env(t, attack, decay);
                    if (t > attack && e < 1e-4f) break;
                    phase += TwoPi * freq / Rate;
                    d[i] += amp * e * (soft ? Soft(phase, 2f) * 0.6f : Mathf.Sin(phase) + 0.25f * Mathf.Sin(phase * 2f));
                }
            }

            private static float[] Launch()
            {
                const float Length = 4f; // about as long as the side boosters burn on screen
                var d = Buffer(Length);
                var rng = new System.Random(1);
                float lp = 0, lp2 = 0, phase = 0;
                for (int i = 0; i < d.Length; i++)
                {
                    float t = i / (float)Rate;
                    float env = Mathf.Clamp01(t / 0.12f) * Mathf.Clamp01((Length - t) / 2.8f);
                    float cutoff = Mathf.Lerp(250f, 1200f, Mathf.Clamp01(t / 0.5f)) * Mathf.Lerp(1f, 0.5f, t / Length);
                    float a = 1f - Mathf.Exp(-TwoPi * cutoff / Rate);
                    float noise = (float)(rng.NextDouble() * 2 - 1);
                    lp += a * (noise - lp);
                    lp2 += a * (lp - lp2);
                    phase += TwoPi * (48f + 6f * Mathf.Sin(t * 23f)) / Rate;
                    d[i] = env * (lp2 * 2.2f + 0.45f * Mathf.Sin(phase));
                }
                return d;
            }

            private static float[] Thump()
            {
                var d = Buffer(0.3f);
                var rng = new System.Random(2);
                float phase = 0;
                for (int i = 0; i < d.Length; i++)
                {
                    float t = i / (float)Rate;
                    phase += TwoPi * Mathf.Lerp(130f, 40f, t / 0.3f) / Rate;
                    d[i] = Mathf.Sin(phase) * Mathf.Exp(-t * 18f) + (float)(rng.NextDouble() * 2 - 1) * 0.3f * Mathf.Exp(-t * 60f);
                }
                return d;
            }

            private static float[] Chime()
            {
                var d = Buffer(0.9f);
                Tone(d, 0f, 1046.5f, 0.6f, 6f);
                Tone(d, 0.07f, 1568f, 0.55f, 5f);
                return d;
            }

            private static float[] Boom()
            {
                var d = Buffer(1.6f);
                var rng = new System.Random(3);
                float lp = 0, phase = 0;
                for (int i = 0; i < d.Length; i++)
                {
                    float t = i / (float)Rate;
                    float cutoff = Mathf.Lerp(2500f, 120f, Mathf.Clamp01(t / 0.6f));
                    float a = 1f - Mathf.Exp(-TwoPi * cutoff / Rate);
                    lp += a * ((float)(rng.NextDouble() * 2 - 1) - lp);
                    phase += TwoPi * Mathf.Lerp(95f, 32f, Mathf.Clamp01(t / 0.8f)) / Rate;
                    d[i] = lp * 2.5f * Env(t, 0.004f, 3.2f) + 0.8f * Mathf.Sin(phase) * Env(t, 0.01f, 3.5f);
                }
                return d;
            }

            private static float[] Crackle()
            {
                var d = Buffer(0.35f);
                var rng = new System.Random(4);
                for (int i = 0; i < d.Length; i++)
                {
                    float t = i / (float)Rate;
                    if (rng.NextDouble() < 0.012) d[i] = (float)(rng.NextDouble() * 2 - 1) * Mathf.Exp(-t * 9f);
                    else if (i > 0) d[i] = d[i - 1] * 0.82f;
                }
                return d;
            }

            private static float[] Ping()
            {
                var d = Buffer(0.7f);
                Tone(d, 0f, 1480f, 0.6f, 7f);
                Tone(d, 0f, 1480f * 2.76f, 0.3f, 11f);
                Tone(d, 0f, 1480f * 5.4f, 0.12f, 16f);
                return d;
            }

            private static float[] Zap()
            {
                var d = Buffer(0.2f);
                float phase = 0;
                for (int i = 0; i < d.Length; i++)
                {
                    float t = i / (float)Rate;
                    phase += TwoPi * Mathf.Lerp(2200f, 380f, Mathf.Sqrt(t / 0.2f)) / Rate;
                    d[i] = Soft(phase, 2.5f) * Env(t, 0.002f, 16f);
                }
                return d;
            }

            private static float[] Whoosh()
            {
                var d = Buffer(0.9f);
                var rng = new System.Random(6);
                float lp = 0, lp2 = 0;
                for (int i = 0; i < d.Length; i++)
                {
                    float t = i / (float)Rate;
                    float a = 1f - Mathf.Exp(-TwoPi * Mathf.Lerp(400f, 2000f, Mathf.Sin(t / 0.9f * Mathf.PI)) / Rate);
                    lp += a * ((float)(rng.NextDouble() * 2 - 1) - lp);
                    lp2 += a * (lp - lp2);
                    d[i] = (lp - lp2) * Mathf.Sin(t / 0.9f * Mathf.PI);
                }
                return d;
            }

            private static float[] Arpeggio(float[] notes, float step, float tail)
            {
                var d = Buffer(step * notes.Length + tail);
                for (int k = 0; k < notes.Length; k++)
                {
                    bool last = k == notes.Length - 1;
                    Tone(d, k * step, notes[k], last ? 0.7f : 0.5f, last ? 3f : 7f, 0.004f, true);
                    Tone(d, k * step, notes[k] * 2f, 0.12f, 9f);
                }
                return d;
            }

            private static float[] Cash()
            {
                var d = Buffer(0.45f);
                Tone(d, 0f, 1318.5f, 0.5f, 14f, 0.003f, true);
                Tone(d, 0.06f, 1975.5f, 0.55f, 8f, 0.003f, true);
                return d;
            }

            private static float[] Denied()
            {
                var d = Buffer(0.32f);
                float phase = 0;
                for (int i = 0; i < d.Length; i++)
                {
                    float t = i / (float)Rate;
                    phase += TwoPi * 150f / Rate;
                    bool on = t < 0.11f || (t > 0.16f && t < 0.28f);
                    d[i] = on ? Soft(phase, 4f) * 0.7f : 0f;
                }
                return d;
            }

            private static float[] Alarm()
            {
                var d = Buffer(1.8f);
                float phase = 0;
                for (int i = 0; i < d.Length; i++)
                {
                    float t = i / (float)Rate;
                    float f = ((int)(t / 0.22f) & 1) == 0 ? 660f : 880f;
                    phase += TwoPi * f / Rate;
                    d[i] = Soft(phase, 3f) * Mathf.Clamp01((1.8f - t) / 0.3f) * 0.8f;
                }
                return d;
            }

            private static float[] Warning()
            {
                var d = Buffer(0.5f);
                Tone(d, 0f, 988f, 0.6f, 18f, 0.004f, true);
                Tone(d, 0.16f, 988f, 0.6f, 18f, 0.004f, true);
                return d;
            }

            private static float[] Heartbeat()
            {
                var d = Buffer(0.55f);
                foreach (var (start, amp) in new[] { (0f, 1f), (0.2f, 0.7f) })
                {
                    int s0 = (int)(start * Rate);
                    float phase = 0;
                    for (int i = s0; i < d.Length; i++)
                    {
                        float t = (i - s0) / (float)Rate;
                        phase += TwoPi * Mathf.Lerp(70f, 38f, Mathf.Clamp01(t / 0.15f)) / Rate;
                        d[i] += amp * Mathf.Sin(phase) * Env(t, 0.006f, 22f);
                    }
                }
                return d;
            }

            private static float[] Click()
            {
                var d = Buffer(0.05f);
                Tone(d, 0f, 2400f, 0.5f, 90f, 0.001f);
                return d;
            }
        }
    }
}
