using System;
using UnityEngine;

namespace Orbital.View
{
    /// <summary>
    /// Pool of free-flying visual objects (spent stages, fairings, fragments, dead satellites, impactors)
    /// integrated under Earth's gravity with symplectic Euler and sub-steps, so they trace real ellipses.
    /// Bodies inside the atmosphere feel drag, heat up (glow orange, shed sparks) and burn up at the surface.
    ///
    /// Persistent bodies ("derelicts": wrecks and fragments) never time out or fade. They only leave the scene
    /// physically: reentry (orbital decay, deorbit pushes) or destruction in a collision (<see cref="Destroy"/>).
    /// If the pool is ever full, new persistent debris is simply not spawned: nothing existing is removed.
    /// The simulation's debris counts already include what these represent; this is the visible sample.
    ///
    /// Contacts: persistent bodies really collide. A uniform-grid broadphase finds overlapping, approaching
    /// pairs each frame. Fast contacts (relative speed above <see cref="BounceSpeed"/>) are impacts, handed to
    /// <see cref="OnImpact"/> (wrecks break up, fragments shatter or vaporise). Slow contacts bounce with
    /// momentum exchange. Satellites and rockets query the same grid (<see cref="Overlapping"/>).
    /// </summary>
    public sealed class PhysicsBodies : MonoBehaviour
    {
        public const int Capacity = 1500;
        /// <summary>Slots kept free for short-lived bodies (stages, fairings, impactors) so launches always show.</summary>
        private const int TransientReserve = 150;
        private const int SubSteps = 3;
        private const int MaxShells = 8;

        /// <summary>New bodies ignore contacts this long (pieces of one breakup start out overlapping).</summary>
        public const float ContactGrace = 1.0f;
        /// <summary>Contacts slower than this bounce; faster ones are destructive impacts.</summary>
        public const float BounceSpeed = 0.06f;
        private const float Restitution = 0.4f;
        private const int MaxImpactsPerFrame = 24;
        private const float CellSize = 0.15f;
        private const float GridHalfExtent = 9f;
        private const int GridN = 120; // GridN * CellSize >= 2 * GridHalfExtent

        /// <summary>A destructive contact between two bodies (indices); both are still alive when called.</summary>
        public delegate void ImpactHandler(int a, int b);
        public ImpactHandler OnImpact;

        [Flags]
        public enum BodyFlags
        {
            None = 0,
            /// <summary>Affected by Earth's gravity (otherwise moves in a straight line).</summary>
            Gravity = 1,
            /// <summary>Drag + heating in the atmosphere; destroyed at the surface.</summary>
            BurnsUp = 2,
            /// <summary>Fades out over the last 40% of its lifetime (only used for non-debris objects).</summary>
            Fades = 4,
            /// <summary>Never expires: stays in orbit until it reenters or is destroyed.</summary>
            Persistent = 8,
            /// <summary>Sprite points along the velocity (streaking impactors).</summary>
            AlignToVelocity = 16
        }

        /// <summary>Category of a persistent body.</summary>
        public enum DerelictKind
        {
            /// <summary>Spent upper stages and dead satellites: break apart when hit.</summary>
            Wreck,
            /// <summary>Collision fragments: shatter when hit, or vaporise if small enough.</summary>
            Fragment
        }

        private struct Body
        {
            public SpriteRenderer renderer;
            public Transform transform;
            public Vector2 pos, vel;
            public float rot, angVel, age, life, fadeStart, heat, size;
            public Color color;
            public BodyFlags flags;
            public int shell;
            public DerelictKind kind;
            public long serial;
            public bool active;
            /// <summary>Contact radius (world units), from the sprite's size.</summary>
            public float radius;
            public int hitFrame;
        }

        private readonly Body[] _bodies = new Body[Capacity];
        private int _next, _activeCount;
        private long _serial = 1;
        private readonly int[,] _derelicts = new int[MaxShells, 2];
        private ParticleFx _fx;
        private readonly System.Random _rng = new System.Random(11);
        private static readonly Color HotColor = new Color(1f, 0.55f, 0.15f);
        private static readonly Color SparkColor = new Color(1f, 0.8f, 0.5f);

        private readonly int[] _cellHead = new int[GridN * GridN];
        private readonly int[] _cellNext = new int[Capacity];
        private readonly int[] _touched = new int[Capacity];
        private int _touchedCount, _frame;
        private readonly int[] _impactA = new int[MaxImpactsPerFrame], _impactB = new int[MaxImpactsPerFrame];

        public static PhysicsBodies Create(Transform parent, ParticleFx fx)
        {
            var go = new GameObject("PhysicsBodies");
            go.transform.SetParent(parent, false);
            var pool = go.AddComponent<PhysicsBodies>();
            pool._fx = fx;
            for (int i = 0; i < pool._cellHead.Length; i++) pool._cellHead[i] = -1;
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

        /// <summary>
        /// Spawns a body and returns its index (or -1). Persistent bodies are only created while free slots
        /// remain beyond the transient reserve; short-lived bodies may recycle another short-lived one.
        /// Persistent bodies are never recycled.
        /// </summary>
        public int Spawn(Sprite sprite, Vector2 pos, Vector2 vel, float rotationDeg, float angularVelocityDeg,
            float scale, float life, Color color, BodyFlags flags, int sortingOrder = 4, bool flipX = false,
            int shell = -1, DerelictKind kind = DerelictKind.Wreck)
        {
            bool persistent = (flags & BodyFlags.Persistent) != 0;
            if (persistent && Capacity - _activeCount <= TransientReserve) return -1;

            int slot = -1;
            for (int k = 0; k < Capacity && slot < 0; k++)
            {
                int i = (_next + k) % Capacity;
                if (!_bodies[i].active) slot = i;
            }
            if (slot < 0)
            {
                if (persistent) return -1;
                for (int k = 0; k < Capacity && slot < 0; k++)
                {
                    int i = (_next + k) % Capacity;
                    if ((_bodies[i].flags & BodyFlags.Persistent) == 0) slot = i;
                }
                if (slot < 0) return -1;
                Kill(ref _bodies[slot]);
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
            b.size = scale;
            b.color = color;
            b.flags = flags;
            b.shell = persistent ? shell : -1;
            b.kind = kind;
            b.serial = _serial++;
            b.active = true;
            _activeCount++;
            if (persistent && b.shell >= 0 && b.shell < MaxShells) _derelicts[b.shell, (int)kind]++;

            b.radius = ContactRadius(sprite, scale);
            b.hitFrame = -1;
            b.renderer.sprite = sprite;
            b.renderer.flipX = flipX;
            b.renderer.color = color;
            b.renderer.sortingOrder = sortingOrder;
            b.transform.localScale = Vector3.one * scale;
            b.transform.SetPositionAndRotation(pos, Quaternion.Euler(0, 0, rotationDeg));
            b.transform.gameObject.SetActive(true);
            return slot;
        }

        // ------------------------------------------------------------------ upper-atmosphere drag profile

        private static float[] _dragRadii = { 1f }, _dragRates = { 0f };

        /// <summary>
        /// Sets the velocity-drag rate at each ring radius (ascending). Drag is interpolated between rings and
        /// held at the innermost value below it and the outermost value above it, so it depends on altitude:
        /// an orbit that dips low decays at its low point, whatever shell it came from.
        /// </summary>
        public static void SetDragProfile(float[] ringRadii, float[] ratesAtRings)
        {
            _dragRadii = ringRadii;
            _dragRates = ratesAtRings;
        }

        public static float DragAt(float r)
        {
            int n = _dragRadii.Length;
            if (r <= _dragRadii[0]) return _dragRates[0];
            for (int i = 1; i < n; i++)
                if (r <= _dragRadii[i])
                    return Mathf.Lerp(_dragRates[i - 1], _dragRates[i], Mathf.InverseLerp(_dragRadii[i - 1], _dragRadii[i], r));
            return _dragRates[n - 1];
        }

        // ------------------------------------------------------------------ queries / commands

        public long SerialOf(int index) => index >= 0 && _bodies[index].active ? _bodies[index].serial : 0;

        public bool IsAlive(int index, long serial) => index >= 0 && _bodies[index].active && _bodies[index].serial == serial;

        public void GetState(int index, out Vector2 pos, out Vector2 vel, out float size, out DerelictKind kind, out Color color)
        {
            ref var b = ref _bodies[index];
            pos = b.pos; vel = b.vel; size = b.size; kind = b.kind; color = b.color;
        }

        public int ShellOf(int index) => _bodies[index].shell;

        public int CountDerelicts(int shell) =>
            shell >= 0 && shell < MaxShells ? _derelicts[shell, 0] + _derelicts[shell, 1] : 0;

        /// <summary>Uniformly random persistent body of a shell, or -1.</summary>
        public int PickDerelict(int shell)
        {
            int pick = -1, seen = 0;
            for (int i = 0; i < Capacity; i++)
            {
                ref var b = ref _bodies[i];
                if (!b.active || b.shell != shell || (b.flags & BodyFlags.Persistent) == 0) continue;
                seen++;
                if (_rng.Next(seen) == 0) pick = i; // reservoir sampling
            }
            return pick;
        }

        /// <summary>Where a body will be after <paramref name="seconds"/> (gravity + upper-atmosphere drag).</summary>
        public Vector2 Predict(int index, float seconds)
        {
            ref var b = ref _bodies[index];
            Vector2 p = b.pos, v = b.vel;
            const int steps = 40;
            float h = seconds / steps;
            for (int s = 0; s < steps; s++)
            {
                if ((b.flags & BodyFlags.Gravity) != 0) v += OrbitalMechanics.Gravity(p) * h;
                if ((b.flags & BodyFlags.Gravity) != 0) v *= 1f - DragAt(p.magnitude) * h;
                p += v * h;
            }
            return p;
        }

        /// <summary>
        /// Integrates backwards under gravity: the start state from which a body reaches (hit, hitVel) after
        /// <paramref name="seconds"/>. Used to launch impactors on real crossing orbits that meet their target.
        /// </summary>
        public static void Backtrack(Vector2 hit, Vector2 hitVel, float seconds, out Vector2 startPos, out Vector2 startVel)
        {
            Vector2 p = hit, v = hitVel;
            const int steps = 60;
            float h = seconds / steps;
            for (int s = 0; s < steps; s++)
            {
                p -= v * h;
                v -= OrbitalMechanics.Gravity(p) * h;
            }
            startPos = p;
            startVel = v;
        }

        /// <summary>Removes a body instantly (it was consumed by a collision; the caller draws the explosion).</summary>
        public void Destroy(int index)
        {
            if (index >= 0 && _bodies[index].active) Kill(ref _bodies[index]);
        }

        /// <summary>Turns a body (e.g. an impactor that missed) into a persistent fragment of a shell.</summary>
        public void MakeFragment(int index, Sprite sprite, float size, int shell)
        {
            if (index < 0 || !_bodies[index].active) return;
            ref var b = ref _bodies[index];
            if ((b.flags & BodyFlags.Persistent) == 0 && shell >= 0 && shell < MaxShells) _derelicts[shell, (int)DerelictKind.Fragment]++;
            b.flags = BodyFlags.Gravity | BodyFlags.BurnsUp | BodyFlags.Persistent;
            b.shell = shell;
            b.kind = DerelictKind.Fragment;
            b.size = size;
            b.color = new Color(0.75f, 0.5f, 0.45f);
            b.angVel = (_rng.NextDouble() < 0.5 ? -1f : 1f) * 300f;
            b.renderer.sprite = sprite;
            b.transform.localScale = Vector3.one * size;
            b.radius = ContactRadius(sprite, size);
            b.age = 0f; // fresh contact grace period
        }

        private static float ContactRadius(Sprite sprite, float scale)
        {
            if (sprite == null) return 0.02f * scale;
            Vector3 e = sprite.bounds.extents;
            return 0.4f * (e.x + e.y) * scale; // between the inscribed and the bounding circle
        }

        /// <summary>
        /// Removal tech hits a derelict: a strong retrograde push drops its periapsis into the atmosphere and it
        /// reenters and burns up. Returns its position (for the beam), or false if the shell has none.
        /// </summary>
        public bool TryDeorbitDerelict(int shell, out Vector2 pos)
        {
            pos = default;
            int pick = PickDerelict(shell);
            if (pick < 0) return false;
            ref var d = ref _bodies[pick];
            ReleaseDerelict(ref d);
            d.vel *= 0.5f;
            d.flags |= BodyFlags.Gravity | BodyFlags.BurnsUp;
            d.life = d.age + 120f;
            d.fadeStart = d.life;
            pos = d.pos;
            return true;
        }

        // ------------------------------------------------------------------ integration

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
                    if (gravity) b.vel *= 1f - DragAt(b.pos.magnitude) * h; // thin upper-atmosphere drag: slow orbital decay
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
                b.rot = (b.flags & BodyFlags.AlignToVelocity) != 0 ? OrbitalMechanics.AngleDeg(b.vel) : b.rot + b.angVel * dt;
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

            _frame++;
            BuildGrid();
            ResolveContacts();
        }

        // ------------------------------------------------------------------ contacts

        private bool Collides(in Body b) =>
            b.active && (b.flags & BodyFlags.Persistent) != 0 && b.age >= ContactGrace;

        private static int CellCoord(float v) => Mathf.FloorToInt((v + GridHalfExtent) / CellSize);

        private void BuildGrid()
        {
            for (int k = 0; k < _touchedCount; k++) _cellHead[_touched[k]] = -1;
            _touchedCount = 0;
            for (int i = 0; i < Capacity; i++)
            {
                ref var b = ref _bodies[i];
                if (!Collides(b)) continue;
                int cx = CellCoord(b.pos.x), cy = CellCoord(b.pos.y);
                if (cx < 0 || cy < 0 || cx >= GridN || cy >= GridN) continue;
                int c = cy * GridN + cx;
                if (_cellHead[c] < 0) _touched[_touchedCount++] = c;
                _cellNext[i] = _cellHead[c];
                _cellHead[c] = i;
            }
        }

        private void ResolveContacts()
        {
            int impacts = 0;
            for (int t = 0; t < _touchedCount; t++)
            {
                int c = _touched[t];
                int cx = c % GridN, cy = c / GridN;
                for (int i = _cellHead[c]; i >= 0; i = _cellNext[i])
                {
                    for (int ny = cy - 1; ny <= cy + 1; ny++)
                    for (int nx = cx - 1; nx <= cx + 1; nx++)
                    {
                        if (nx < 0 || ny < 0 || nx >= GridN || ny >= GridN) continue;
                        for (int j = _cellHead[ny * GridN + nx]; j >= 0; j = _cellNext[j])
                        {
                            if (j <= i) continue;
                            ref var a = ref _bodies[i];
                            ref var b = ref _bodies[j];
                            if (a.hitFrame == _frame || b.hitFrame == _frame) continue;
                            Vector2 dp = b.pos - a.pos;
                            float rr = a.radius + b.radius;
                            if (dp.sqrMagnitude > rr * rr) continue;
                            Vector2 dv = b.vel - a.vel;
                            if (Vector2.Dot(dp, dv) >= 0f) continue; // already separating
                            if (dv.sqrMagnitude < BounceSpeed * BounceSpeed) Bounce(ref a, ref b, dp, dv);
                            else if (impacts < MaxImpactsPerFrame && OnImpact != null)
                            {
                                a.hitFrame = b.hitFrame = _frame;
                                _impactA[impacts] = i;
                                _impactB[impacts] = j;
                                impacts++;
                            }
                        }
                    }
                }
            }
            // Handlers destroy and spawn bodies, so they run after the sweep (pairs are disjoint).
            for (int k = 0; k < impacts; k++) OnImpact(_impactA[k], _impactB[k]);
        }

        private static float Mass(in Body b) => b.size * b.size * (b.kind == DerelictKind.Wreck ? 3f : 1f);

        /// <summary>Slow contact: momentum-conserving bounce, pushed apart, with a small spark.</summary>
        private void Bounce(ref Body a, ref Body b, Vector2 dp, Vector2 dv)
        {
            float dist = dp.magnitude;
            Vector2 n = dist > 1e-6f ? dp / dist : Vector2.right;
            float ma = Mass(a), mb = Mass(b);
            float jn = -(1f + Restitution) * Vector2.Dot(dv, n) / (1f / ma + 1f / mb);
            a.vel -= n * (jn / ma);
            b.vel += n * (jn / mb);
            float overlap = a.radius + b.radius - dist;
            a.pos -= n * (overlap * mb / (ma + mb));
            b.pos += n * (overlap * ma / (ma + mb));
            a.angVel += (float)(_rng.NextDouble() - 0.5) * 200f;
            b.angVel += (float)(_rng.NextDouble() - 0.5) * 200f;
            _fx.Sparks(a.pos + n * a.radius, (a.vel + b.vel) * 0.5f, 3, 0.15f, SparkColor);
        }

        /// <summary>
        /// Collidable bodies overlapping a circle (for satellites and rockets). Returns how many were written.
        /// </summary>
        public int Overlapping(Vector2 pos, float radius, int[] results)
        {
            int n = 0;
            int cx = CellCoord(pos.x), cy = CellCoord(pos.y);
            for (int ny = cy - 1; ny <= cy + 1; ny++)
            for (int nx = cx - 1; nx <= cx + 1; nx++)
            {
                if (nx < 0 || ny < 0 || nx >= GridN || ny >= GridN) continue;
                for (int j = _cellHead[ny * GridN + nx]; j >= 0 && n < results.Length; j = _cellNext[j])
                {
                    ref var b = ref _bodies[j];
                    if (!b.active || b.hitFrame == _frame) continue;
                    float rr = radius + b.radius;
                    if ((b.pos - pos).sqrMagnitude <= rr * rr) results[n++] = j;
                }
            }
            return n;
        }

        /// <summary>
        /// Body contacts a satellite or rocket (heavy, shielded, not destroyed by the view; the simulation decides
        /// losses). Fast small fragments vaporise on the shielding; anything else glances off with sparks.
        /// Returns true if there was a contact.
        /// </summary>
        public bool StrikeHeavy(int index, Vector2 point, float otherRadius, Vector2 otherVel, float vaporiseBelowSize)
        {
            ref var b = ref _bodies[index];
            Vector2 contact = point + (b.pos - point).normalized * otherRadius;
            float speed = Deflect(index, point, otherRadius, otherVel);
            if (speed <= 0f) return false;
            if (speed >= BounceSpeed && b.kind == DerelictKind.Fragment && b.size < vaporiseBelowSize)
            {
                _fx.Flash(contact, new Color(1f, 0.95f, 0.8f), 0.25f, 0.2f);
                _fx.Sparks(contact, otherVel, 10, 0.5f, SparkColor);
                Kill(ref b);
            }
            else
            {
                _fx.Flash(contact, SparkColor, speed >= BounceSpeed ? 0.2f : 0.1f, 0.15f);
                _fx.Sparks(contact, otherVel, speed >= BounceSpeed ? 8 : 3, 0.3f, SparkColor);
            }
            return true;
        }

        /// <summary>
        /// A body strikes something much heavier (a satellite or a rocket) at <paramref name="point"/> moving at
        /// <paramref name="otherVel"/>: it rebounds off it. Returns the impact speed (0 if they were separating).
        /// </summary>
        public float Deflect(int index, Vector2 point, float otherRadius, Vector2 otherVel)
        {
            ref var b = ref _bodies[index];
            Vector2 dp = b.pos - point;
            float dist = dp.magnitude;
            Vector2 n = dist > 1e-6f ? dp / dist : Vector2.right;
            Vector2 dv = b.vel - otherVel;
            float vn = Vector2.Dot(dv, n);
            if (vn >= 0f) return 0f;
            b.vel -= n * ((1f + Restitution) * vn);
            b.pos = point + n * (otherRadius + b.radius);
            b.angVel += (float)(_rng.NextDouble() - 0.5) * 400f;
            b.hitFrame = _frame;
            return dv.magnitude;
        }

        private void ReleaseDerelict(ref Body b)
        {
            if ((b.flags & BodyFlags.Persistent) != 0 && b.shell >= 0 && b.shell < MaxShells)
                _derelicts[b.shell, (int)b.kind]--;
            b.flags &= ~BodyFlags.Persistent;
            b.shell = -1;
        }

        private void Kill(ref Body b)
        {
            if (!b.active) return;
            ReleaseDerelict(ref b);
            b.active = false;
            _activeCount--;
            b.transform.gameObject.SetActive(false);
        }
    }
}
