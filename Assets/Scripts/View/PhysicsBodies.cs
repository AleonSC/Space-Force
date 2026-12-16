using System;
using UnityEngine;

namespace Orbital.View
{
    /// <summary>
    /// Pool of free-flying visual objects (spent stages, fairings, fragments, dead satellites, impactors)
    /// integrated under Earth's gravity with symplectic Euler and sub-steps, so they trace real ellipses.
    /// Bodies inside the atmosphere feel drag, heat up (glow orange, shed sparks) and burn up at the surface.
    /// Purely cosmetic: the simulation's debris counts already include whatever these represent.
    ///
    /// Persistent bodies ("derelicts": spent upper stages, dead satellites) never time out. They stay in orbit,
    /// optionally decaying under drag until they reenter, or until <see cref="RetireOldestDerelict"/> /
    /// <see cref="TryDeorbitDerelict"/> remove them (keeps the visible wreck count in line with the sim).
    /// </summary>
    public sealed class PhysicsBodies : MonoBehaviour
    {
        public const int Capacity = 500;
        private const int SubSteps = 3;

        [Flags]
        public enum BodyFlags
        {
            None = 0,
            /// <summary>Affected by Earth's gravity (otherwise moves in a straight line).</summary>
            Gravity = 1,
            /// <summary>Drag + heating in the atmosphere; destroyed at the surface.</summary>
            BurnsUp = 2,
            /// <summary>Fades out over the last 40% of its lifetime (merges into the debris cloud).</summary>
            Fades = 4,
            /// <summary>Never expires: stays in orbit until it reenters or is retired/deorbited.</summary>
            Persistent = 8
        }

        private struct Body
        {
            public SpriteRenderer renderer;
            public Transform transform;
            public Vector2 pos, vel;
            public float rot, angVel, age, life, fadeStart, heat, decay;
            public Color color;
            public BodyFlags flags;
            public int shell;
            public long serial;
            public bool active;
        }

        private readonly Body[] _bodies = new Body[Capacity];
        private int _next;
        private long _serial;
        private ParticleFx _fx;
        private readonly System.Random _rng = new System.Random(11);
        private static readonly Color HotColor = new Color(1f, 0.55f, 0.15f);

        public static PhysicsBodies Create(Transform parent, ParticleFx fx)
        {
            var go = new GameObject("PhysicsBodies");
            go.transform.SetParent(parent, false);
            var pool = go.AddComponent<PhysicsBodies>();
            pool._fx = fx;
            for (int i = 0; i < Capacity; i++)
            {
                var bgo = new GameObject("Body");
                bgo.transform.SetParent(go.transform, false);
                var sr = bgo.AddComponent<SpriteRenderer>();
                bgo.SetActive(false);
                pool._bodies[i].renderer = sr;
                pool._bodies[i].transform = bgo.transform;
            }
            return pool;
        }

        /// <summary>Spawns a body. When the pool is full the oldest slot in rotation is recycled.</summary>
        public void Spawn(Sprite sprite, Vector2 pos, Vector2 vel, float rotationDeg, float angularVelocityDeg,
            float scale, float life, Color color, BodyFlags flags, int sortingOrder = 4, bool flipX = false,
            int shell = -1, float decay = 0f)
        {
            int slot = -1;
            for (int k = 0; k < Capacity; k++)
            {
                int i = (_next + k) % Capacity;
                if (!_bodies[i].active) { slot = i; break; }
            }
            if (slot < 0)
            {
                // Pool full: recycle the next non-persistent body so derelicts never pop out of existence.
                for (int k = 0; k < Capacity && slot < 0; k++)
                {
                    int i = (_next + k) % Capacity;
                    if ((_bodies[i].flags & BodyFlags.Persistent) == 0) slot = i;
                }
                if (slot < 0) slot = _next;
            }
            _next = (slot + 1) % Capacity;

            ref var b = ref _bodies[slot];
            b.pos = pos;
            b.vel = vel;
            b.rot = rotationDeg;
            b.angVel = angularVelocityDeg;
            b.age = 0;
            b.life = life;
            b.fadeStart = life * 0.6f;
            b.heat = 0;
            b.decay = decay;
            b.shell = shell;
            b.serial = _serial++;
            b.color = color;
            b.flags = flags;
            b.active = true;
            b.renderer.sprite = sprite;
            b.renderer.flipX = flipX;
            b.renderer.color = color;
            b.renderer.sortingOrder = sortingOrder;
            b.transform.localScale = Vector3.one * scale;
            b.transform.SetPositionAndRotation(pos, Quaternion.Euler(0, 0, rotationDeg));
            b.transform.gameObject.SetActive(true);
        }

        private void Update()
        {
            float dt = Mathf.Min(Time.unscaledDeltaTime, 0.05f);
            float h = dt / SubSteps;
            for (int i = 0; i < Capacity; i++)
            {
                ref var b = ref _bodies[i];
                if (!b.active) continue;

                bool gravity = (b.flags & BodyFlags.Gravity) != 0;
                bool burns = (b.flags & BodyFlags.BurnsUp) != 0;
                for (int s = 0; s < SubSteps; s++)
                {
                    if (gravity) b.vel += OrbitalMechanics.Gravity(b.pos) * h;
                    if (b.decay > 0) b.vel *= 1f - b.decay * h; // thin upper-atmosphere drag: slow orbital decay
                    if (burns)
                    {
                        float r = b.pos.magnitude;
                        if (r < OrbitalMechanics.AtmosphereRadius)
                        {
                            // Denser air lower down: drag and heating grow towards the surface.
                            float depth = Mathf.InverseLerp(OrbitalMechanics.AtmosphereRadius, OrbitalMechanics.EarthRadius, r);
                            b.vel *= 1f - (0.4f + 2.5f * depth) * h;
                            b.heat = Mathf.Min(1f, b.heat + (0.8f + 3f * depth) * h);
                        }
                    }
                    b.pos += b.vel * h;
                }
                b.rot += b.angVel * dt;
                b.age += dt;

                if (burns && b.pos.sqrMagnitude < OrbitalMechanics.EarthRadius * OrbitalMechanics.EarthRadius)
                {
                    _fx.Flash(b.pos, HotColor, 0.18f, 0.3f);
                    Kill(ref b);
                    continue;
                }
                if (b.age >= b.life && (b.flags & BodyFlags.Persistent) == 0)
                {
                    Kill(ref b);
                    continue;
                }

                Color c = b.heat > 0 ? Color.Lerp(b.color, HotColor, b.heat) : b.color;
                if ((b.flags & BodyFlags.Fades) != 0)
                    c.a *= 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(b.fadeStart, b.life, b.age));
                b.renderer.color = c;
                b.transform.SetPositionAndRotation(b.pos, Quaternion.Euler(0, 0, b.rot));

                // Reentry plasma trail.
                if (b.heat > 0.25f && _rng.NextDouble() < b.heat * 0.8)
                    _fx.Sparks(b.pos, b.vel * 0.3f, 1, 0.15f, HotColor);
            }
        }

        /// <summary>Number of persistent derelicts currently orbiting in a shell.</summary>
        public int CountDerelicts(int shell)
        {
            int n = 0;
            for (int i = 0; i < Capacity; i++)
                if (_bodies[i].active && _bodies[i].shell == shell && (_bodies[i].flags & BodyFlags.Persistent) != 0) n++;
            return n;
        }

        /// <summary>Lets the oldest derelict of a shell dissolve into the debris cloud over a couple of seconds.</summary>
        public void RetireOldestDerelict(int shell)
        {
            int oldest = -1;
            for (int i = 0; i < Capacity; i++)
            {
                ref var b = ref _bodies[i];
                if (!b.active || b.shell != shell || (b.flags & BodyFlags.Persistent) == 0) continue;
                if (oldest < 0 || b.serial < _bodies[oldest].serial) oldest = i;
            }
            if (oldest < 0) return;
            ref var o = ref _bodies[oldest];
            o.flags = (o.flags & ~BodyFlags.Persistent) | BodyFlags.Fades;
            o.fadeStart = o.age;
            o.life = o.age + 2.5f;
            o.shell = -1;
        }

        /// <summary>
        /// Removal tech hits a derelict: a strong retrograde push drops its periapsis into the atmosphere
        /// and it reenters. Returns its position (for the beam), or false if the shell has none.
        /// </summary>
        public bool TryDeorbitDerelict(int shell, out Vector2 pos)
        {
            pos = default;
            int pick = -1, seen = 0;
            for (int i = 0; i < Capacity; i++)
            {
                ref var b = ref _bodies[i];
                if (!b.active || b.shell != shell || (b.flags & BodyFlags.Persistent) == 0) continue;
                seen++;
                if (_rng.Next(seen) == 0) pick = i; // reservoir sampling: uniform random pick
            }
            if (pick < 0) return false;
            ref var d = ref _bodies[pick];
            d.vel *= 0.5f;
            d.flags = (d.flags & ~BodyFlags.Persistent) | BodyFlags.Gravity | BodyFlags.BurnsUp;
            d.life = d.age + 60f;
            d.fadeStart = d.life;
            d.shell = -1;
            pos = d.pos;
            return true;
        }

        private static void Kill(ref Body b)
        {
            b.active = false;
            b.transform.gameObject.SetActive(false);
        }
    }
}
