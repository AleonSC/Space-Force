using Orbital.Core;
using UnityEngine;

namespace Orbital.View
{
    public enum Sfx
    {
        Launch, Thump, Chime, Boom, Crackle, Ping, Zap, Fanfare, Cash, Denied, Alarm, Warning, Heartbeat, Milestone, Click, Gun
    }

    /// <summary>
    /// Sound effects for the whole game (music: <see cref="MusicPlayer"/>). Every clip is synthesised at startup (no imported assets). Listens to the
    /// simulation's event stream like <see cref="EffectsView"/>, and plays UI sounds through <see cref="Play"/>.
    /// Busy events are rate-limited per sound so a cascade or 8x speed stays a texture, not a wall of noise.
    /// Events outside the selected band play quieter. A heartbeat speeds up as the worst band nears runaway.
    /// The sounds are meant to be soothing: slow attacks, little above 2 kHz, a soft echo, and only the notes A, B, D and E,
    /// which all the music tracks share.
    /// [V] mutes, music included (remembered between sessions).
    /// </summary>
    public sealed class GameAudio : MonoBehaviour
    {
        private const int Rate = 44100;
        private const int Voices = 28;
        private const string MutePref = "Orbital.Muted";

        public static GameAudio Instance { get; private set; }

        private GameController _controller;
        private AudioClip[] _clips;
        private AudioSource[] _voices;
        private float[] _lastPlayed;
        private int[] _burstCount;
        private long _cursor;
        private float _heartTimer;
        private readonly System.Random _rng = new System.Random(5);

        /// <summary>Minimum real seconds between two plays of each sound (index = Sfx).</summary>
        private static readonly float[] MinInterval =
        {
            0.4f, 0.15f, 0.15f, 0.25f, 0.15f, 0.15f, 0.14f, 0.5f, 0.1f, 0.15f, 1.5f, 0.6f, 0.3f, 0.5f, 0.03f, 0.12f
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

        /// <summary>
        /// Plays a sound now (no-op before the game is built). Pitch gets a little random spread.
        /// For the ones with notes, pitches of 0.75 and 1.125 stay in key with the music.
        /// </summary>
        public static void Play(Sfx sfx, float volume = 1f, float pitch = 1f) => Instance?.PlayInternal(sfx, volume, pitch, false);

        private void PlayInternal(Sfx sfx, float volume, float pitch, bool limited)
        {
            int i = (int)sfx;
            float now = Time.unscaledTime;
            if (limited && now - _lastPlayed[i] < MinInterval[i]) return;
            _lastPlayed[i] = now;

            // Take a free voice, else the one nearest its end: its sound has faded, so cutting it is not heard.
            AudioSource src = null;
            float furthest = -1f;
            foreach (var v in _voices)
            {
                if (!v.isPlaying) { src = v; break; }
                float played = v.time / v.clip.length;
                if (played > furthest) { furthest = played; src = v; }
            }
            src.clip = _clips[i];
            src.volume = Mathf.Clamp01(volume);
            float spread = IsTuned(sfx) ? 0.004f : 0.05f; // notes stay in tune with the music
            src.pitch = pitch * (1f + spread * (float)(_rng.NextDouble() * 2 - 1));
            src.Play();
        }

        private static bool IsTuned(Sfx sfx)
        {
            switch (sfx)
            {
                case Sfx.Launch: case Sfx.Thump: case Sfx.Boom: case Sfx.Crackle: case Sfx.Zap: case Sfx.Heartbeat: case Sfx.Click: case Sfx.Gun: return false;
                default: return true;
            }
        }

        private void Update()
        {
            if (GameInput.Down(KeyCode.V)) Muted = !Muted;
            var sim = _controller.Sim;
            var events = sim.Events;
            int selected = sim.State.selectedShell;
            var shot = sim.HasLasers ? Sfx.Zap : Sfx.Gun;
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
                    case SimEventType.ManualClean: Limited(shot, 0.35f * vol); break;
                    case SimEventType.GunMiss: Limited(shot, 0.4f * vol, e.id2 > 0 ? 1.2f : 0.75f); break;
                    case SimEventType.GunHit:
                        Limited(shot, 0.4f * vol, e.id2 > 0 ? 1.2f : 0.75f);
                        Limited(Sfx.Crackle, 0.25f * vol, 0.8f);
                        break;
                    case SimEventType.AsteroidCaptured: Limited(Sfx.Ping, 0.35f, 0.75f); break;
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
            if (danger < 0.5f || _controller.TimeScale <= 0f) { _heartTimer = 0f; return; }
            _heartTimer -= Time.unscaledDeltaTime;
            if (_heartTimer > 0f) return;
            float k = Mathf.InverseLerp(0.5f, 1f, danger);
            _heartTimer = Mathf.Lerp(1.3f, 0.55f, k);
            PlayInternal(Sfx.Heartbeat, Mathf.Lerp(0.25f, 0.6f, k), 1f, false);
        }

        // ------------------------------------------------------------------ synthesis

        /// <summary>Small procedural synth: every clip is a few lines of oscillators, noise and envelopes, then a soft echo.</summary>
        private static class Synth
        {
            private const float TwoPi = Mathf.PI * 2f;

            // The notes the music tracks have in common.
            private const float E3 = 164.81f, A3 = 220f, D4 = 293.66f, E4 = 329.63f, A4 = 440f, D5 = 587.33f, E5 = 659.26f, A5 = 880f;

            /// <summary>The last argument of <see cref="Finish"/> is each sound's loudness, so this is the place to balance them.</summary>
            public static AudioClip Make(Sfx sfx)
            {
                float[] d;
                switch (sfx)
                {
                    case Sfx.Launch: d = Finish(Launch(), 0.15f, 0.5f); break;
                    case Sfx.Thump: d = Finish(Thump(), 0.2f, 0.4f); break;
                    case Sfx.Chime: d = Finish(Notes(1.8f, 0.12f, 3.2f, D5, A5), 0.35f, 0.3f); break;
                    case Sfx.Boom: d = Finish(Boom(), 0.25f, 0.5f); break;
                    case Sfx.Crackle: d = Finish(Crackle(), 0.35f, 0.2f); break;
                    case Sfx.Ping: d = Finish(Ping(), 0.35f, 0.3f); break;
                    case Sfx.Zap: d = Finish(Zap(), 0.3f, 0.25f); break;
                    case Sfx.Gun: d = Finish(Gun(), 0.3f, 0.35f); break;
                    case Sfx.Fanfare: d = Finish(Notes(2.6f, 0.15f, 2.4f, A4, D5, E5, A5), 0.4f, 0.4f); break;
                    case Sfx.Milestone: d = Finish(Notes(3.2f, 0.14f, 2f, D4, A4, D5, E5, A5), 0.4f, 0.4f); break;
                    case Sfx.Cash: d = Finish(Notes(0.9f, 0.08f, 7f, E5, A5), 0.25f, 0.3f); break;
                    case Sfx.Denied: d = Finish(Notes(0.8f, 0.13f, 8f, A3, E3), 0.15f, 0.4f); break;
                    case Sfx.Alarm: d = Finish(Alarm(), 0.35f, 0.4f); break;
                    case Sfx.Warning: d = Finish(Notes(1.2f, 0.22f, 6f, E5, D5), 0.3f, 0.35f); break;
                    case Sfx.Heartbeat: d = Finish(Heartbeat(), 0f, 0.5f); break;
                    default: d = Finish(Click(), 0f, 0.3f); break;
                }
                var clip = AudioClip.Create(sfx.ToString(), d.Length, 1, Rate, false);
                clip.SetData(d, 0);
                return clip;
            }

            private static float[] Buffer(float seconds) => new float[Mathf.CeilToInt(seconds * Rate)];

            /// <summary>Adds the echo, fades out the end and scales the loudest sample to <paramref name="peak"/>.</summary>
            private static float[] Finish(float[] d, float echo, float peak)
            {
                if (echo > 0f) Echo(d, echo);
                int fade = d.Length / 4;
                float max = 1e-6f;
                for (int i = 0; i < d.Length; i++)
                {
                    int left = d.Length - 1 - i;
                    if (left < fade) d[i] *= Smooth(left / (float)fade);
                    max = Mathf.Max(max, Mathf.Abs(d[i]));
                }
                for (int i = 0; i < d.Length; i++) d[i] *= peak / max;
                return d;
            }

            /// <summary>A small, dark reverb: four damped feedback delays, then two allpasses that blur them together.</summary>
            private static void Echo(float[] d, float amount)
            {
                var wet = new float[d.Length];
                foreach (int delay in new[] { 1422, 1557, 1693, 1867 })
                {
                    var line = new float[delay];
                    float damped = 0;
                    for (int i = 0, p = 0; i < d.Length; i++)
                    {
                        float y = line[p];
                        damped += 0.45f * (y - damped); // each pass loses treble
                        line[p] = d[i] + 0.8f * damped;
                        wet[i] += y * 0.25f;
                        if (++p == delay) p = 0;
                    }
                }
                foreach (int delay in new[] { 556, 225 })
                {
                    var line = new float[delay];
                    for (int i = 0, p = 0; i < d.Length; i++)
                    {
                        float y = line[p];
                        line[p] = wet[i] + 0.5f * y;
                        wet[i] = y - 0.5f * line[p];
                        if (++p == delay) p = 0;
                    }
                }
                for (int i = 0; i < d.Length; i++) d[i] += amount * wet[i];
            }

            /// <summary>0..1 with a gentle start and end.</summary>
            private static float Smooth(float x) => Mathf.SmoothStep(0f, 1f, x);

            /// <summary>Smooth attack, then exponential decay.</summary>
            private static float Env(float t, float attack, float decay) =>
                t < attack ? Smooth(t / attack) : Mathf.Exp(-(t - attack) * decay);

            /// <summary>A mellow bell added into the buffer: a sine whose faint overtones die away first.</summary>
            private static void Bell(float[] d, float start, float freq, float amp, float decay, float attack = 0.018f)
            {
                int s0 = (int)(start * Rate);
                float step = TwoPi * freq / Rate;
                for (int i = s0; i < d.Length; i++)
                {
                    float t = (i - s0) / (float)Rate;
                    float e = Env(t, attack, decay);
                    if (t > attack && e < 1e-4f) break;
                    float phase = step * (i - s0);
                    d[i] += amp * e * (Mathf.Sin(phase) + e * (0.16f * Mathf.Sin(phase * 2f) + 0.05f * Mathf.Sin(phase * 3f)));
                }
            }

            /// <summary>Bells one after the other, ringing into each other. Higher notes are a little quieter.</summary>
            private static float[] Notes(float seconds, float step, float decay, params float[] notes)
            {
                var d = Buffer(seconds);
                for (int k = 0; k < notes.Length; k++)
                    Bell(d, k * step, notes[k], Mathf.Sqrt(notes[0] / notes[k]), decay);
                return d;
            }

            /// <summary>A far-off rumble that swells and drifts away.</summary>
            private static float[] Launch()
            {
                const float Length = 4f; // about as long as the side boosters burn on screen
                var d = Buffer(Length);
                var rng = new System.Random(1);
                float lp = 0, lp2 = 0, phase = 0;
                for (int i = 0; i < d.Length; i++)
                {
                    float t = i / (float)Rate;
                    float env = Smooth(t / 0.45f) * Smooth((Length - t) / 3.2f);
                    float cutoff = Mathf.Lerp(140f, 420f, t / 0.8f) * Mathf.Lerp(1f, 0.5f, t / Length);
                    float a = 1f - Mathf.Exp(-TwoPi * cutoff / Rate);
                    lp += a * ((float)(rng.NextDouble() * 2 - 1) - lp);
                    lp2 += a * (lp - lp2);
                    phase += TwoPi * (55f + 2f * Mathf.Sin(t * 5f)) / Rate;
                    d[i] = env * (lp2 * 3f + 0.12f * Mathf.Sin(phase));
                }
                return d;
            }

            private static float[] Thump()
            {
                var d = Buffer(0.6f);
                float phase = 0;
                for (int i = 0; i < d.Length; i++)
                {
                    float t = i / (float)Rate;
                    phase += TwoPi * Mathf.Lerp(150f, 65f, Mathf.Sqrt(t / 0.3f)) / Rate;
                    d[i] = Mathf.Sin(phase) * Env(t, 0.015f, 11f);
                }
                return d;
            }

            /// <summary>A muffled, distant boom.</summary>
            private static float[] Boom()
            {
                var d = Buffer(2.2f);
                var rng = new System.Random(3);
                float lp = 0, lp2 = 0, phase = 0;
                for (int i = 0; i < d.Length; i++)
                {
                    float t = i / (float)Rate;
                    float cutoff = Mathf.Lerp(520f, 110f, t / 0.9f);
                    float a = 1f - Mathf.Exp(-TwoPi * cutoff / Rate);
                    lp += a * ((float)(rng.NextDouble() * 2 - 1) - lp);
                    lp2 += a * (lp - lp2);
                    phase += TwoPi * Mathf.Lerp(95f, 45f, t / 0.8f) / Rate;
                    d[i] = lp2 * 3f * Env(t, 0.05f, 2.6f) + 0.5f * Mathf.Sin(phase) * Env(t, 0.03f, 3f);
                }
                return d;
            }

            /// <summary>A patter of soft drops, thinning out.</summary>
            private static float[] Crackle()
            {
                var d = Buffer(0.7f);
                var rng = new System.Random(4);
                for (int k = 0; k < 9; k++)
                {
                    float x = k / 9f;
                    float start = 0.35f * x * (0.7f + 0.6f * (float)rng.NextDouble());
                    Bell(d, start, 320f + 420f * (float)rng.NextDouble(), 1f - 0.8f * x, 38f, 0.006f);
                }
                return d;
            }

            /// <summary>A glassy bell.</summary>
            private static float[] Ping()
            {
                var d = Buffer(1.4f);
                Bell(d, 0f, D5, 1f, 4f);
                Bell(d, 0f, D5 * 2.76f, 0.07f, 8f);
                return d;
            }

            /// <summary>A short, airy sigh downwards.</summary>
            private static float[] Zap()
            {
                var d = Buffer(0.5f);
                float phase = 0;
                for (int i = 0; i < d.Length; i++)
                {
                    float t = i / (float)Rate;
                    phase += TwoPi * Mathf.Lerp(760f, 360f, Mathf.Sqrt(t / 0.3f)) / Rate;
                    d[i] = Mathf.Sin(phase) * Env(t, 0.02f, 13f);
                }
                return d;
            }

            /// <summary>A muffled shot, some way off: a puff and a low knock.</summary>
            private static float[] Gun()
            {
                var d = Buffer(0.5f);
                var rng = new System.Random(6);
                float lp = 0, lp2 = 0, phase = 0;
                for (int i = 0; i < d.Length; i++)
                {
                    float t = i / (float)Rate;
                    float a = 1f - Mathf.Exp(-TwoPi * Mathf.Lerp(1100f, 260f, t / 0.12f) / Rate);
                    lp += a * ((float)(rng.NextDouble() * 2 - 1) - lp);
                    lp2 += a * (lp - lp2);
                    phase += TwoPi * Mathf.Lerp(170f, 70f, Mathf.Sqrt(t / 0.2f)) / Rate;
                    d[i] = lp2 * 2.2f * Env(t, 0.006f, 24f) + 0.7f * Mathf.Sin(phase) * Env(t, 0.008f, 18f);
                }
                return d;
            }

            /// <summary>Two notes in slow turns, each swelling in and out: noticed, but it does not startle.</summary>
            private static float[] Alarm()
            {
                const float Step = 0.42f;
                var d = Buffer(Step * 4 + 0.8f);
                for (int k = 0; k < 4; k++) Bell(d, k * Step, k % 2 == 0 ? E4 : A4, 1f, 4.5f, 0.09f);
                return d;
            }

            private static float[] Heartbeat()
            {
                var d = Buffer(0.7f);
                foreach (var (start, amp) in new[] { (0f, 1f), (0.22f, 0.65f) })
                {
                    int s0 = (int)(start * Rate);
                    float phase = 0;
                    for (int i = s0; i < d.Length; i++)
                    {
                        float t = (i - s0) / (float)Rate;
                        phase += TwoPi * Mathf.Lerp(78f, 48f, t / 0.15f) / Rate;
                        d[i] += amp * Mathf.Sin(phase) * Env(t, 0.02f, 17f);
                    }
                }
                return d;
            }

            /// <summary>A small wooden tap.</summary>
            private static float[] Click()
            {
                var d = Buffer(0.12f);
                Bell(d, 0f, 620f, 1f, 55f, 0.005f);
                return d;
            }
        }
    }
}
