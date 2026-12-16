using System;
using UnityEngine;

namespace Orbital.View
{
    /// <summary>
    /// Pool of free-flying visual objects (spent stages, fairings, fragments, dead satellites, impactors)
    /// integrated under Earth's gravity with symplectic Euler and sub-steps, so they trace real ellipses.
    /// Bodies inside the atmosphere feel drag, heat up (glow orange, shed sparks) and burn up at the surface.
    /// Purely cosmetic: the simulation's debris counts already include whatever these represent.
    /// </summary>
    public sealed class PhysicsBodies : MonoBehaviour
    {
        public const int Capacity = 400;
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
            Fades = 4
        }

        private struct Body
        {
            public SpriteRenderer renderer;
            public Transform transform;
            public Vector2 pos, vel;
            public float rot, angVel, age, life, heat;
            public Color color;
            public BodyFlags flags;
            public bool active;
        }

        private readonly Body[] _bodies = new Body[Capacity];
        private int _next;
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
            float scale, float life, Color color, BodyFlags flags, int sortingOrder = 4, bool flipX = false)
        {
            int slot = -1;
            for (int k = 0; k < Capacity; k++)
            {
                int i = (_next + k) % Capacity;
                if (!_bodies[i].active) { slot = i; break; }
            }
            if (slot < 0) slot = _next;
            _next = (slot + 1) % Capacity;

            ref var b = ref _bodies[slot];
            b.pos = pos;
            b.vel = vel;
            b.rot = rotationDeg;
            b.angVel = angularVelocityDeg;
            b.age = 0;
            b.life = life;
            b.heat = 0;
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
                if (b.age >= b.life)
                {
                    Kill(ref b);
                    continue;
                }

                Color c = b.heat > 0 ? Color.Lerp(b.color, HotColor, b.heat) : b.color;
                if ((b.flags & BodyFlags.Fades) != 0)
                    c.a *= 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(b.life * 0.6f, b.life, b.age));
                b.renderer.color = c;
                b.transform.SetPositionAndRotation(b.pos, Quaternion.Euler(0, 0, b.rot));

                // Reentry plasma trail.
                if (b.heat > 0.25f && _rng.NextDouble() < b.heat * 0.8)
                    _fx.Sparks(b.pos, b.vel * 0.3f, 1, 0.15f, HotColor);
            }
        }

        private static void Kill(ref Body b)
        {
            b.active = false;
            b.transform.gameObject.SetActive(false);
        }
    }
}
