using Orbital.Core;
using UnityEngine;

namespace Orbital.View
{
    /// <summary>
    /// Visualises one shell. Satellites are pooled sprites on circular Kepler orbits; debris is a
    /// ParticleSystem driven by SetParticles where every piece follows its own ellipse (angular speed
    /// varies with radius per Kepler's second law). Display counts are capped and scaled from the real counts.
    ///
    /// Continuity with the simulation (which changes counts instantly):
    ///  - Launch: a satellite slot is held hidden ("pending") until the rocket delivers it; the revealed slot is
    ///    re-phased to appear exactly where the payload was released.
    ///  - Loss (collision / expiry / deorbit): the top visible slot vanishes and its orbit is handed to a
    ///    "ghost" (still drawn, waiting for the impactor) or to a free-flying physics body.
    /// </summary>
    public sealed class ShellView : MonoBehaviour
    {
        public const int MaxSatelliteSprites = 400;
        public const int MaxDebrisParticles = 500;
        public const int MaxGhosts = 24;
        private const int LinearDebrisDisplay = 300;
        private const float SatelliteScale = 0.8f;

        private GameController _controller;
        private int _shell;
        private float _radius;

        // Satellite slots: angle(t) = phase + omega * t
        private SpriteRenderer[] _sats;
        private float[] _satPhase, _satRadius, _satOmega;
        private int _visible;   // slots drawn last frame
        private int _cursor;    // top slot not yet detached this frame
        private int _pending;   // launched in the sim but still riding a rocket

        // Ghosts: satellites already destroyed in the sim, still drawn until the impactor arrives.
        private SpriteRenderer[] _ghosts;
        private float[] _ghostPhase, _ghostRadius, _ghostOmega;
        private bool[] _ghostActive;

        // Debris: each piece on its own ellipse (semi-latus rectum p, eccentricity e, periapsis argument w).
        private ParticleSystem _debrisSystem;
        private ParticleSystem.Particle[] _particles;
        private float[] _dTheta, _dP, _dE, _dW;
        private Vector2[] _dPos, _dVel;
        private int _debrisShown;

        private PhysicsBodies _bodies;
        private ParticleFx _fx;
        private readonly System.Random _fxRng = new System.Random(77);

        public int Shell => _shell;
        /// <summary>Visual velocity-drag rate at this ring, scaled from the simulated drag (feeds
        /// PhysicsBodies.SetDragProfile: LEO wrecks spiral in over ~1-2 minutes, MEO over ~30, GEO never).</summary>
        public float DerelictDecay { get; private set; }
        public float Radius => _radius;
        public int VisibleSatellites => _visible;
        public int VisibleDebris => _debrisShown;
        public static float Now => Time.unscaledTime;

        public static ShellView Create(Transform parent, GameController controller, int shell)
        {
            var go = new GameObject("Shell " + controller.Config.shells[shell].name);
            go.transform.SetParent(parent, false);
            var view = go.AddComponent<ShellView>();
            view.Build(controller, shell);
            return view;
        }

        /// <summary>Maps the real debris count to how many particles to draw (linear, then asymptotic to the cap).</summary>
        public static int DisplayedDebris(double real)
        {
            if (real <= LinearDebrisDisplay) return (int)real;
            double extra = (MaxDebrisParticles - LinearDebrisDisplay) * (1 - System.Math.Exp(-(real - LinearDebrisDisplay) / 1500.0));
            return Mathf.Min(MaxDebrisParticles, LinearDebrisDisplay + (int)extra);
        }

        private void Build(GameController controller, int shell)
        {
            _controller = controller;
            _shell = shell;
            _radius = controller.Config.shells[shell].ringRadius;
            DerelictDecay = (float)controller.Config.shells[shell].dragDecayPerSecond * 0.2f;
            var rng = new System.Random(1000 + shell);

            _sats = new SpriteRenderer[MaxSatelliteSprites];
            _satPhase = new float[MaxSatelliteSprites];
            _satRadius = new float[MaxSatelliteSprites];
            _satOmega = new float[MaxSatelliteSprites];
            const float golden = 2.39996323f;
            for (int i = 0; i < MaxSatelliteSprites; i++)
            {
                _sats[i] = NewSatSprite("Sat");
                _satPhase[i] = i * golden;
                SetSlotRadius(i, _radius + (float)(rng.NextDouble() - 0.5) * 0.1f);
            }

            _ghosts = new SpriteRenderer[MaxGhosts];
            _ghostPhase = new float[MaxGhosts];
            _ghostRadius = new float[MaxGhosts];
            _ghostOmega = new float[MaxGhosts];
            _ghostActive = new bool[MaxGhosts];
            for (int i = 0; i < MaxGhosts; i++) _ghosts[i] = NewSatSprite("Ghost");

            BuildDebris(rng);
        }

        private SpriteRenderer NewSatSprite(string name)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            go.transform.localScale = Vector3.one * SatelliteScale;
            var sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = ProceduralSprites.Satellite;
            sr.sortingOrder = 3;
            go.SetActive(false);
            return sr;
        }

        private void SetSlotRadius(int i, float r)
        {
            _satRadius[i] = r;
            _satOmega[i] = OrbitalMechanics.AngularSpeed(r);
        }

        private void BuildDebris(System.Random rng)
        {
            var dgo = new GameObject("Debris");
            dgo.transform.SetParent(transform, false);
            _debrisSystem = dgo.AddComponent<ParticleSystem>();
            _debrisSystem.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = _debrisSystem.main;
            main.loop = true; // stays "playing" forever; emission is off so it never spawns on its own
            main.playOnAwake = false;
            main.maxParticles = MaxDebrisParticles;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startLifetime = 1000f;
            main.startSpeed = 0f;
            var emission = _debrisSystem.emission;
            emission.enabled = false;
            var shape = _debrisSystem.shape;
            shape.enabled = false;
            var psr = dgo.GetComponent<ParticleSystemRenderer>();
            psr.sharedMaterial = ProceduralSprites.MaterialWithTexture(ProceduralSprites.Circle.texture, "Debris");
            psr.sortingOrder = 2;

            _particles = new ParticleSystem.Particle[MaxDebrisParticles];
            _dTheta = new float[MaxDebrisParticles];
            _dP = new float[MaxDebrisParticles];
            _dE = new float[MaxDebrisParticles];
            _dW = new float[MaxDebrisParticles];
            _dPos = new Vector2[MaxDebrisParticles];
            _dVel = new Vector2[MaxDebrisParticles];
            for (int i = 0; i < MaxDebrisParticles; i++)
            {
                // Semi-major axis spread around the ring, small eccentricities: a realistic debris torus.
                float a = _radius + (float)((rng.NextDouble() + rng.NextDouble() - 1.0) * 0.3);
                float e = (float)(rng.NextDouble() * rng.NextDouble()) * 0.12f;
                _dE[i] = e;
                _dP[i] = a * (1 - e * e);
                _dW[i] = (float)(rng.NextDouble() * Mathf.PI * 2);
                _dTheta[i] = (float)(rng.NextDouble() * Mathf.PI * 2);
                _particles[i].startSize = 0.025f + (float)rng.NextDouble() * 0.04f;
                _particles[i].startLifetime = 1000f;
                _particles[i].remainingLifetime = 1000f;
            }
            _debrisSystem.Play();
        }

        /// <summary>Gives the view what it needs to show debris leaving the cloud physically.</summary>
        public void SetEffects(PhysicsBodies bodies, ParticleFx fx)
        {
            _bodies = bodies;
            _fx = fx;
        }

        // ------------------------------------------------------------------ queries for other views

        public Vector2 SlotPosition(int slot, float time)
        {
            float a = _satPhase[slot] + _satOmega[slot] * time;
            return OrbitalMechanics.Polar(a, _satRadius[slot]);
        }

        public Vector2 SlotVelocity(int slot, float time)
        {
            float a = _satPhase[slot] + _satOmega[slot] * time;
            return OrbitalMechanics.Prograde(a) * (_satOmega[slot] * _satRadius[slot]);
        }

        public Vector2 GhostPosition(int ghost, float time) =>
            OrbitalMechanics.Polar(_ghostPhase[ghost] + _ghostOmega[ghost] * time, _ghostRadius[ghost]);

        public Vector2 GhostVelocity(int ghost, float time) =>
            OrbitalMechanics.Prograde(_ghostPhase[ghost] + _ghostOmega[ghost] * time) * (_ghostOmega[ghost] * _ghostRadius[ghost]);

        /// <summary>Current position/velocity of a displayed debris particle (last frame).</summary>
        public void DebrisState(int index, out Vector2 pos, out Vector2 vel)
        {
            pos = _dPos[index];
            vel = _dVel[index];
        }

        // ------------------------------------------------------------------ continuity hooks

        /// <summary>Called on a launch event (the sim already counts the new satellite). Returns false if the
        /// satellite would not be drawn anyway (display cap), in which case nothing is held back.</summary>
        public bool TryReserveArrival()
        {
            int count = _controller.State.shells[_shell].SatelliteCount;
            if (count > MaxSatelliteSprites) return false;
            _pending++;
            return true;
        }

        /// <summary>The rocket released its payload at pos: reveal the held slot exactly there.</summary>
        public void CompleteArrival(Vector2 pos)
        {
            if (_pending <= 0) return;
            int count = Mathf.Min(_controller.State.shells[_shell].SatelliteCount, MaxSatelliteSprites);
            int idx = count - _pending; // first hidden slot
            _pending--;
            if (idx < 0 || idx >= MaxSatelliteSprites) return;
            SetSlotRadius(idx, pos.magnitude);
            _satPhase[idx] = Mathf.Atan2(pos.y, pos.x) - _satOmega[idx] * Now;
        }

        /// <summary>
        /// A satellite left this shell in the sim this frame. Returns the orbit of the slot that stops being drawn
        /// (the top one), so a ghost or physics body can take over seamlessly. Above the display cap no slot
        /// disappears, so a random slot's orbit is copied instead.
        /// </summary>
        public bool DetachSatellite(System.Random rng, out float phase, out float radius, out float omega)
        {
            phase = radius = omega = 0;
            if (_cursor <= 0) return false;
            int count = _controller.State.shells[_shell].SatelliteCount;
            int stillVisible = Mathf.Clamp(Mathf.Min(count, MaxSatelliteSprites) - _pending, 0, MaxSatelliteSprites);
            int idx;
            if (stillVisible >= _cursor) idx = rng.Next(_cursor);
            else idx = --_cursor;
            phase = _satPhase[idx];
            radius = _satRadius[idx];
            omega = _satOmega[idx];
            return true;
        }

        /// <summary>
        /// The sim just removed one satellite because of a physical contact with the drawn slot
        /// <paramref name="slot"/>: that slot takes over the top slot's orbit, and the top slot stops being drawn.
        /// </summary>
        public void RemoveSlot(int slot)
        {
            if (_cursor <= 0 || slot < 0 || slot >= _cursor) return;
            int top = --_cursor;
            _satPhase[slot] = _satPhase[top];
            _satRadius[slot] = _satRadius[top];
            _satOmega[slot] = _satOmega[top];
        }

        /// <summary>A launch riding a rocket was lost (the sim already removed its satellite).</summary>
        public void CancelArrival()
        {
            if (_pending > 0) _pending--;
        }

        public int AddGhost(float phase, float radius, float omega)
        {
            for (int i = 0; i < MaxGhosts; i++)
            {
                if (_ghostActive[i]) continue;
                _ghostActive[i] = true;
                _ghostPhase[i] = phase;
                _ghostRadius[i] = radius;
                _ghostOmega[i] = omega;
                _ghosts[i].color = Color.white;
                _ghosts[i].gameObject.SetActive(true);
                return i;
            }
            return -1;
        }

        public void RemoveGhost(int ghost)
        {
            if (ghost < 0 || !_ghostActive[ghost]) return;
            _ghostActive[ghost] = false;
            _ghosts[ghost].gameObject.SetActive(false);
        }

        /// <summary>Picks a random drawn satellite slot (for dodge animations).</summary>
        public int RandomVisibleSlot(System.Random rng) => _visible > 0 ? rng.Next(_visible) : -1;

        // ------------------------------------------------------------------ rendering

        private void LateUpdate()
        {
            var sim = _controller.Sim;
            var state = sim.State.shells[_shell];
            float time = Now;
            float dt = Mathf.Min(Time.unscaledDeltaTime, 0.05f);

            // Satellites
            int want = Mathf.Clamp(Mathf.Min(state.SatelliteCount, MaxSatelliteSprites) - _pending, 0, MaxSatelliteSprites);
            if (want != _visible)
            {
                for (int i = Mathf.Min(want, _visible); i < Mathf.Max(want, _visible); i++)
                    _sats[i].gameObject.SetActive(i < want);
                _visible = want;
            }
            _cursor = _visible;
            for (int i = 0; i < _visible; i++)
                PlaceSat(_sats[i].transform, _satPhase[i] + _satOmega[i] * time, _satRadius[i]);
            for (int i = 0; i < MaxGhosts; i++)
                if (_ghostActive[i]) PlaceSat(_ghosts[i].transform, _ghostPhase[i] + _ghostOmega[i] * time, _ghostRadius[i]);

            // Debris on Kepler ellipses: r = p / (1 + e cos(theta - w)), dtheta/dt = sqrt(mu p) / r^2.
            int count = DisplayedDebris(state.debris);
            if (count < _debrisShown) ShowRemoved(count, _debrisShown);
            _debrisShown = count;
            int tracked = Mathf.RoundToInt(count * (float)sim.Mods.trackedFraction);
            Color32 trackedColor = ViewColors.DebrisTracked;
            Color32 untrackedColor = ViewColors.DebrisUntracked;
            for (int i = 0; i < count; i++)
            {
                float p = _dP[i], e = _dE[i];
                float cos = Mathf.Cos(_dTheta[i] - _dW[i]);
                float r = p / (1f + e * cos);
                float h = Mathf.Sqrt(OrbitalMechanics.Mu * p);
                float thetaDot = h / (r * r);
                _dTheta[i] += thetaDot * dt;
                float th = _dTheta[i];
                float c = Mathf.Cos(th), s = Mathf.Sin(th);
                var pos = new Vector2(c * r, s * r);
                // Velocity: radial component mu/h * e sin(nu), tangential h / r.
                float vr = OrbitalMechanics.Mu / h * e * Mathf.Sin(th - _dW[i]);
                float vt = h / r;
                _dPos[i] = pos;
                _dVel[i] = new Vector2(c * vr - s * vt, s * vr + c * vt);
                _particles[i].position = pos;
                _particles[i].startColor = i < tracked ? trackedColor : untrackedColor;
                _particles[i].remainingLifetime = 1000f;
            }
            _debrisSystem.SetParticles(_particles, count);
        }

        /// <summary>
        /// Debris left the cloud in the sim (drag, cleanup, consumed in collisions). Nothing just blinks out:
        /// where there is drag the pieces visibly drop out of orbit and burn up; elsewhere they are vaporised
        /// with a small flash (cleanup/collision). Capped per frame; the rest get the flash only.
        /// </summary>
        private void ShowRemoved(int from, int to)
        {
            if (_bodies == null) return;
            int fallers = 0;
            bool drag = DerelictDecay > 0;
            for (int i = from; i < to; i++)
            {
                Vector2 p = _dPos[i];
                if (drag && fallers < 4)
                {
                    fallers++;
                    // Retrograde: periapsis drops into the atmosphere -> reentry streak and burn-up.
                    _bodies.Spawn(ProceduralSprites.Fragments[i % ProceduralSprites.Fragments.Length], p, _dVel[i] * 0.6f,
                        (float)_fxRng.NextDouble() * 360f, 400f, 0.5f, 60f, new Color(0.7f, 0.5f, 0.45f),
                        PhysicsBodies.BodyFlags.Gravity | PhysicsBodies.BodyFlags.BurnsUp, 4);
                }
                else if (i - from < 12)
                {
                    _fx.Sparks(p, _dVel[i], 3, 0.25f, new Color(1f, 0.8f, 0.5f));
                }
            }
        }

        private static void PlaceSat(Transform t, float angle, float radius)
        {
            t.SetPositionAndRotation(
                new Vector3(Mathf.Cos(angle) * radius, Mathf.Sin(angle) * radius, 0),
                Quaternion.Euler(0, 0, angle * Mathf.Rad2Deg)); // panels along the radius (gravity-gradient attitude)
        }
    }
}
