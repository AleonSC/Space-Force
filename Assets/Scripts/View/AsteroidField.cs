using UnityEngine;

namespace Orbital.View
{
    /// <summary>
    /// Random asteroids drift in from beyond the screen edge, fall towards Earth and get captured into orbit.
    /// Entry speed sets how deep they go: each one is aimed so its periapsis is lower the faster it arrives
    /// (slow rocks settle out near GEO, fast ones dive down towards LEO). At periapsis a short capture phase
    /// bleeds off the excess speed (shedding dust) and leaves it on a near-circular orbit at that depth.
    /// Purely cosmetic: does not touch the simulation.
    /// </summary>
    public sealed class AsteroidField : MonoBehaviour
    {
        private const int MaxAsteroids = 24;
        private const int SubSteps = 3;

        /// <summary>Spawn distance from Earth (just outside the framed GEO ring).</summary>
        private const float SpawnRadius = 6.2f;
        /// <summary>Entry-speed range. The minimum is near circular speed at SpawnRadius so even the slowest
        /// rock can be aimed at the highest capture radius.</summary>
        private const float MinSpeed = 0.76f, MaxSpeed = 1.5f;
        /// <summary>Capture radius for the slowest / fastest asteroid.</summary>
        private const float HighestOrbit = 4.6f, LowestOrbit = 1.6f;
        private const float MinSpawnInterval = 1.5f, MaxSpawnInterval = 4.5f;
        private const float CaptureDuration = 1.6f;
        private const float FadeTime = 1.5f;

        private enum Phase { Inactive, Incoming, Capturing, Orbiting, Leaving }

        private struct Rock
        {
            public SpriteRenderer renderer;
            public Transform transform;
            public Vector2 pos, vel;
            public float rot, angVel, age, phaseTime, prevRadialSpeed;
            /// <summary>+1 counter-clockwise, -1 clockwise.</summary>
            public float sense;
            public Color color;
            public Phase phase;
        }

        private readonly Rock[] _rocks = new Rock[MaxAsteroids];
        private readonly System.Random _rng = new System.Random();
        private ParticleFx _fx;
        private float _nextSpawn;

        private static readonly Color DustColor = new Color(0.6f, 0.55f, 0.5f, 0.6f);

        public static AsteroidField Create(Transform parent, ParticleFx fx)
        {
            var go = new GameObject("Asteroids");
            go.transform.SetParent(parent, false);
            var field = go.AddComponent<AsteroidField>();
            field._fx = fx;
            for (int i = 0; i < MaxAsteroids; i++)
            {
                var rgo = new GameObject("Asteroid");
                rgo.transform.SetParent(go.transform, false);
                var sr = rgo.AddComponent<SpriteRenderer>();
                sr.sortingOrder = 4;
                rgo.SetActive(false);
                field._rocks[i].renderer = sr;
                field._rocks[i].transform = rgo.transform;
            }
            field._nextSpawn = 1f;
            return field;
        }

        private float Rand(float a, float b) => a + (float)_rng.NextDouble() * (b - a);

        /// <summary>Faster arrivals are captured deeper in the well.</summary>
        public static float CaptureRadiusForSpeed(float speed)
        {
            float t = Mathf.InverseLerp(MinSpeed, MaxSpeed, speed);
            return Mathf.Lerp(HighestOrbit, LowestOrbit, t);
        }

        private void Spawn()
        {
            int slot = -1;
            for (int i = 0; i < MaxAsteroids; i++)
                if (_rocks[i].phase == Phase.Inactive) { slot = i; break; }
            if (slot < 0)
            {
                // Full: retire the oldest orbiting rock and try again next time.
                int oldest = -1;
                for (int i = 0; i < MaxAsteroids; i++)
                    if (_rocks[i].phase == Phase.Orbiting && (oldest < 0 || _rocks[i].age > _rocks[oldest].age)) oldest = i;
                if (oldest >= 0) { _rocks[oldest].phase = Phase.Leaving; _rocks[oldest].phaseTime = 0; }
                return;
            }

            float speed = Rand(MinSpeed, MaxSpeed);
            float rp = CaptureRadiusForSpeed(speed) * Rand(0.95f, 1.05f);
            float r0 = SpawnRadius;

            // Aim: pick the tangential speed whose angular momentum gives periapsis rp.
            // Energy: vp^2 = v0^2 + 2 mu (1/rp - 1/r0); momentum: r0 * vt = rp * vp.
            float vp = Mathf.Sqrt(speed * speed + 2f * OrbitalMechanics.Mu * (1f / rp - 1f / r0));
            float vt = Mathf.Min(rp * vp / r0, speed);
            float vr = Mathf.Sqrt(Mathf.Max(0f, speed * speed - vt * vt));

            float angle = Rand(0f, Mathf.PI * 2f);
            float sense = _rng.NextDouble() < 0.8 ? 1f : -1f; // most go with the traffic, some against it
            Vector2 radial = OrbitalMechanics.Polar(angle, 1f);
            Vector2 tangential = OrbitalMechanics.Prograde(angle) * sense;

            ref var r = ref _rocks[slot];
            r.pos = radial * r0;
            r.vel = -radial * vr + tangential * vt;
            r.prevRadialSpeed = -vr;
            r.sense = sense;
            r.rot = Rand(0f, 360f);
            r.angVel = Rand(-90f, 90f);
            r.age = 0;
            r.phaseTime = 0;
            r.phase = Phase.Incoming;
            float shade = Rand(0.75f, 1.1f);
            r.color = new Color(shade, shade * Rand(0.92f, 1f), shade * Rand(0.85f, 1f));
            var sprites = ProceduralSprites.Asteroids;
            r.renderer.sprite = sprites[_rng.Next(sprites.Length)];
            r.renderer.flipX = _rng.NextDouble() < 0.5;
            r.transform.localScale = Vector3.one * Rand(0.05f, 0.17f);
            r.transform.gameObject.SetActive(true);
        }

        private void Update()
        {
            float dt = Mathf.Min(Time.unscaledDeltaTime, 0.05f);

            _nextSpawn -= dt;
            if (_nextSpawn <= 0)
            {
                Spawn();
                _nextSpawn = Rand(MinSpawnInterval, MaxSpawnInterval);
            }

            float h = dt / SubSteps;
            for (int i = 0; i < MaxAsteroids; i++)
            {
                ref var r = ref _rocks[i];
                if (r.phase == Phase.Inactive) continue;

                for (int s = 0; s < SubSteps; s++)
                {
                    r.vel += OrbitalMechanics.Gravity(r.pos) * h;
                    if (r.phase == Phase.Capturing)
                    {
                        // Bleed velocity towards a circular orbit at the current radius (same direction of travel).
                        Vector2 circ = OrbitalMechanics.CircularVelocity(r.pos) * r.sense;
                        r.vel = Vector2.Lerp(r.vel, circ, 1f - Mathf.Exp(-3f * h));
                    }
                    r.pos += r.vel * h;
                }
                r.age += dt;
                r.phaseTime += dt;
                r.rot += r.angVel * dt;

                float radialSpeed = Vector2.Dot(r.vel, r.pos.normalized);
                switch (r.phase)
                {
                    case Phase.Incoming:
                        // Periapsis reached (radial speed turns outward): start the capture.
                        if (r.prevRadialSpeed < 0 && radialSpeed >= 0)
                        {
                            r.phase = Phase.Capturing;
                            r.phaseTime = 0;
                            _fx.Flash(r.pos, DustColor, 0.12f, 0.3f);
                        }
                        else if (r.age > 40f) { r.phase = Phase.Leaving; r.phaseTime = 0; }
                        break;
                    case Phase.Capturing:
                        if (_rng.NextDouble() < 0.5)
                            _fx.Smoke(r.pos, r.vel * 0.2f, 0.05f, 0.8f, DustColor);
                        if (r.phaseTime >= CaptureDuration) { r.phase = Phase.Orbiting; r.phaseTime = 0; }
                        break;
                }
                r.prevRadialSpeed = radialSpeed;

                Color c = r.color;
                if (r.phase == Phase.Incoming) c.a = Mathf.Clamp01(r.age / FadeTime);
                else if (r.phase == Phase.Leaving)
                {
                    c.a = 1f - r.phaseTime / FadeTime;
                    if (c.a <= 0) { Kill(ref r); continue; }
                }
                r.renderer.color = c;
                r.transform.SetPositionAndRotation(r.pos, Quaternion.Euler(0, 0, r.rot));
            }
        }

        private static void Kill(ref Rock r)
        {
            r.phase = Phase.Inactive;
            r.transform.gameObject.SetActive(false);
        }
    }
}
