using Orbital.Core;
using Orbital.Physics;
using Orbital.Simulation;
using UnityEngine;
using UnityEngine.Rendering;

namespace Orbital.View
{
    /// <summary>
    /// Draws every tracked object (satellites, dead satellites, stages, fairings, fragments, rockets on their
    /// transfer orbits) with GPU instancing, propagating each one's orbital elements to the render time, plus
    /// the flight phases the simulation does not track: ascents, reusable-booster fly-backs and landings on the Moon.
    /// Meshes are drawn larger than the collision radii (scaled with zoom) so they stay readable. Almost all are a few pixels
    /// wide and use the light version of their model; only what a camera follows gets the detailed one.
    /// </summary>
    public sealed class ObjectsView : MonoBehaviour
    {
        private const int Batch = 1023;
        /// <summary>Pixels per unit of mesh scale: a satellite (panels ~2 units wide) is ~6 px across.</summary>
        private const float PixelsPerUnitScale = 3.2f;
        /// <summary>Pixels per unit from which the detailed model is drawn.</summary>
        private const float DetailPixels = 14f;
        /// <summary>Shield bubble: wide enough for the solar panels in the close-up, never smaller than this on the map.</summary>
        private const float ShieldScale = 2.9f, ShieldMinPixels = 13f;
        /// <summary>Satellite looks: bit 0 = extra solar panels, bit 1 = ion drive.</summary>
        private const int Looks = 4;

        private sealed class Kind
        {
            public Mesh mesh, map;      // detailed, and light for the map
            public Material material;
            public Material glint;      // soft light around it, so it is easy to spot; null = none
            public float glintPixels;
            public float scale;
            public Matrix4x4[] matrices = new Matrix4x4[64], detailed = new Matrix4x4[4];
            public int count, detailedCount;

            public Kind(Mesh mesh) => this.mesh = map = mesh;

            public Kind(string model)
            {
                mesh = ShipModels.Load(model);
                map = ShipModels.Load(model, true);
            }

            public void Clear() => count = detailedCount = 0;

            public void Add(in Matrix4x4 m, bool detail = false)
            {
                if (detail) Append(ref detailed, ref detailedCount, m); else Append(ref matrices, ref count, m);
            }

            private static void Append(ref Matrix4x4[] list, ref int count, in Matrix4x4 m)
            {
                if (count == list.Length) System.Array.Resize(ref list, count * 2);
                list[count++] = m;
            }
        }

        private GameController _controller;
        private OrbitCamera _camera;
        private EffectsView _fx;
        private Kind[] _kinds, _flights;
        private Kind _gunHunter, _deadGunHunter; // what Hunter Ships look like before Laser Weapons
        private Kind _ascent, _stack, _sideBooster, _returning, _gliding, _shield, _lander;
        private Material _shieldMaterial;
        private Mesh _quad;
        private readonly Matrix4x4[] _batch = new Matrix4x4[Batch], _glints = new Matrix4x4[Batch];
        private float _exhaustTimer;

        public static ObjectsView Create(Transform parent, GameController controller, OrbitCamera camera, EffectsView fx)
        {
            var go = new GameObject("Objects");
            go.transform.SetParent(parent, false);
            var v = go.AddComponent<ObjectsView>();
            v._controller = controller;
            v._camera = camera;
            v._fx = fx;
            v.Build();
            return v;
        }

        private void Build()
        {
            _quad = WorldSpace.Quad;
            var count = System.Enum.GetValues(typeof(ObjectKind)).Length;
            // The plain satellites sit at their ObjectKind; the looks with modules follow at the end (see KindOf).
            _lookBase = count;
            _shipBase = count + 2 * (Looks - 1);
            _kinds = new Kind[_shipBase + 2 * (Payloads.Count - 1)];
            Material live = WorldSpace.Lit(Color.white, 0.7f, new Color(0.10f, 0.9f, 1.4f)), dead = WorldSpace.Lit(Color.white, 0.25f);
            Material sparkle = Glint(new Color(0.35f, 0.85f, 1f), 0.95f);
            for (int look = 0; look < Looks; look++)
            {
                _kinds[LookIndex(ObjectKind.Satellite, look)] = new Kind("Satellite" + look) { scale = 1f, material = live, glint = sparkle, glintPixels = 11f };
                _kinds[LookIndex(ObjectKind.DeadSatellite, look)] = new Kind("DeadSatellite" + look) { scale = 1f, material = dead };
            }
            Material ship = WorldSpace.Lit(Color.white, 0.65f, ShipModels.Glow), light = Glint(new Color(0.35f, 1f, 0.6f), 1.05f);
            for (int i = 1; i < Payloads.Count; i++)
            {
                _kinds[ShipIndex((Payload)i, true)] = new Kind(((Payload)i).ToString()) { scale = 1.35f, material = ship, glint = light, glintPixels = 14f };
                _kinds[ShipIndex((Payload)i, false)] = new Kind("Dead" + (Payload)i) { scale = 1.35f, material = dead };
            }
            _gunHunter = new Kind("GunHunterShip") { scale = 1.35f, material = ship, glint = light, glintPixels = 14f };
            _deadGunHunter = new Kind("DeadGunHunterShip") { scale = 1.35f, material = dead };
            _kinds[(int)ObjectKind.Booster] = new Kind("Booster") { scale = 1.1f, material = WorldSpace.Lit(Color.white, 0.4f) };
            _kinds[(int)ObjectKind.UpperStage] = new Kind("UpperStage") { scale = 0.9f, material = WorldSpace.Lit(Color.white, 0.5f) };
            _kinds[(int)ObjectKind.Fairing] = new Kind("Fairing") { scale = 1.2f, material = WorldSpace.Lit(Color.white, 0.35f) };
            _kinds[(int)ObjectKind.Fragment] = new Kind("Fragment") { scale = 1.3f,
                material = WorldSpace.Lit(Color.white, 0.4f, new Color(0.9f, 0.20f, 0.06f)), glint = Glint(new Color(1f, 0.36f, 0.16f), 0.4f), glintPixels = 7f };
            var rocketMat = WorldSpace.Lit(Color.white, 0.6f, new Color(5f, 2f, 0.6f));
            var flame = Glint(new Color(1f, 0.62f, 0.25f), 1.2f);
            // The same rocket before and after it reaches orbit: the same size, so it does not shrink as it gets there.
            _ascent = new Kind("Rocket") { scale = 1.5f, material = rocketMat, glint = flame, glintPixels = 20f };
            _kinds[(int)ObjectKind.Rocket] = new Kind("Rocket") { scale = _ascent.scale, material = rocketMat, glint = flame, glintPixels = _ascent.glintPixels };
            _stack = new Kind("RocketWithBoosters") { scale = 1.5f, material = rocketMat, glint = flame, glintPixels = 26f };
            _sideBooster = new Kind("SideBooster") { scale = 1.5f, material = _kinds[(int)ObjectKind.Booster].material };
            _returning = new Kind("Booster") { scale = 1.1f, material = _kinds[(int)ObjectKind.Booster].material };
            _gliding = new Kind("BoosterWings") { scale = 1.1f, material = _returning.material };
            _lander = new Kind("CargoLander") { scale = 1.25f,
                material = WorldSpace.Lit(Color.white, 0.55f, new Color(0.9f, 1.6f, 2.2f)), glint = Glint(new Color(1f, 0.86f, 0.62f), 0.9f), glintPixels = 17f };
            _flights = new[] { _ascent, _stack, _sideBooster, _returning, _gliding, _lander, _gunHunter, _deadGunHunter };
            _shieldMaterial = WorldSpace.Bubble(ShieldColor, 0.10f, 2.2f);
            _shield = new Kind(WorldSpace.Sphere) { scale = 1f, material = _shieldMaterial };
        }

        private const int SideBoosters = 4;

        /// <summary>Where side booster <paramref name="i"/> sits on the rocket (as in Art/spacecraft.py): around its lower half, between the fins.</summary>
        private static Vector3 SideBoosterPlace(int i) => Quaternion.Euler(0, 45 + 90 * i, 0) * new Vector3(0.18f, -0.26f, 0);

        /// <summary>Half the height of the lander's model: from its middle to its feet.</summary>
        private const float LanderFeet = 0.52f;

        /// <summary>Whether a rocket is a cargo ship on its way to the Moon.</summary>
        private bool GoesToTheMoon(SpaceObject rocket)
        {
            foreach (var l in _controller.State.launches)
                if (l.rocketId == rocket.id) return l.IsLunar;
            return false;
        }

        private int _lookBase, _shipBase;

        private int ShipIndex(Payload payload, bool alive) => _shipBase + ((int)payload - 1) * 2 + (alive ? 0 : 1);

        private int LookIndex(ObjectKind kind, int look) =>
            look == 0 ? (int)kind : _lookBase + (kind == ObjectKind.Satellite ? 0 : Looks - 1) + look - 1;

        /// <summary>How an object is drawn: satellites (also dead ones) show the modules fitted to them.</summary>
        private Kind KindOf(SpaceObject o)
        {
            if (o.kind != ObjectKind.Satellite && o.kind != ObjectKind.DeadSatellite) return _kinds[(int)o.kind];
            if (o.payload == Payload.HunterShip && !_controller.Sim.HasLasers) return o.kind == ObjectKind.Satellite ? _gunHunter : _deadGunHunter;
            if (Payloads.IsShip(o.payload)) return _kinds[ShipIndex(o.payload, o.kind == ObjectKind.Satellite)];
            int look = (LaunchMods.Has(o.mods, LaunchMod.SolarPanels) ? 1 : 0) | (LaunchMods.Has(o.mods, LaunchMod.IonDrive) ? 2 : 0);
            return _kinds[LookIndex(o.kind, look)];
        }

        /// <summary>The detailed model of an object.</summary>
        public Mesh ModelOf(SpaceObject o) => KindOf(o).mesh;

        private void AddShield(Vector3 p, float size, float distance) =>
            _shield.Add(Matrix4x4.TRS(p, Quaternion.identity, Vector3.one * Mathf.Max(size * ShieldScale, distance * _camera.PixelAngle * ShieldMinPixels)));

        private static readonly Color ShieldColor = new Color(0.30f, 0.80f, 1f);

        private static Material Glint(Color color, float intensity) => WorldSpace.Sprite(color, intensity, 7f);

        private void LateUpdate()
        {
            var sim = _controller.Sim;
            var state = sim.State;
            var k = sim.Physics;
            double t = _controller.RenderTime;
            // Objects are drawn a few pixels across wherever they are (like a tracking map), so the true
            // spacing between them shows; only the launch cam's target is drawn as a large model.
            float pixel = _camera.PixelAngle * PixelsPerUnitScale;
            Vector3 camPos = _camera.transform.position;
            float hero = _camera.HeroSize;
            int heroId = _controller.FollowedObjectId;
            int heroLaunch = _controller.FollowedObjectId < 0 ? _controller.FollowedLaunchId : -1;
            foreach (var kind in _kinds) kind?.Clear();
            foreach (var kind in _flights) kind.Clear();
            _shield.Clear();

            _exhaustTimer += Time.deltaTime * _controller.EffectSpeed;
            bool emit = _exhaustTimer >= 0.03f;
            if (emit) _exhaustTimer = 0;

            var list = state.objects;
            for (int i = 0; i < list.Count; i++)
            {
                var o = list[i];
                var kind = KindOf(o);
                if (kind == null) continue;
                o.orbit.StateAt(t, k, out Vec3d pd, out Vec3d vd);
                Vector3 p = WorldSpace.ToUnity(pd), v = WorldSpace.ToUnity(vd);
                float distance = (p - camPos).magnitude, size = OrbitCamera.SizeDistance(p, distance) * pixel;
                if (o.id == heroId) size = Mathf.Max(size, hero);
                Quaternion rot;
                switch (o.kind)
                {
                    case ObjectKind.Satellite:
                        rot = Quaternion.LookRotation(v, p); // panels along the orbit normal, dish to nadir
                        if (o.IsHunter) rot = _fx.Aimed(o.id, p, rot);
                        if (o.ShieldOn) AddShield(p, size, distance);
                        break;
                    case ObjectKind.Rocket:
                        if (GoesToTheMoon(o)) { kind = _lander; if (o.id != heroId) size = distance * pixel * LanderSize; }
                        rot = Quaternion.FromToRotation(Vector3.up, v);
                        if (o.ShieldOn) AddShield(p, size, distance);
                        float burnt = (float)(t - o.born) / 0.6f; // the flame of the climb dies away
                        if (emit && burnt < 1f) _fx.Exhaust(p - v.normalized * size * 1.1f, -v.normalized, size * Mathf.Lerp(1.4f, 0.6f, burnt));
                        break;
                    default:
                        float h = WorldSpace.Hash01(o.id);
                        rot = Quaternion.Euler(h * 360f + (float)t * (40f + 90f * h), h * 720f + (float)t * 25f, h * 1080f);
                        break;
                }
                kind.Add(Matrix4x4.TRS(p, rot, Vector3.one * (size * kind.scale)), Detailed(size, distance));
            }

            // Flights the simulation does not track as objects: rockets still climbing, core stages flying home.
            var launches = state.launches;
            for (int i = 0; i < launches.Count; i++)
            {
                var l = launches[i];
                if (l.phase == 0 && t >= l.t0)
                {
                    Vector3 p = Trajectory.Ascent(sim, l, t, out Vector3 dir);
                    float distance = (p - camPos).magnitude, size = distance * pixel;
                    if (l.id == heroLaunch) size = Mathf.Max(size, hero);
                    double climbTime = sim.GetClimbTime(l, t);
                    bool boosters = climbTime < AscentProfile.BoosterTime;
                    // The model is far bigger than a rocket: stand it on the pad, not half in the ground, and let it
                    // settle around its true position on the way up.
                    Vector3 tail = p - dir * size * (float)SimulationService.AscentShare(l, t);
                    p = tail + dir * size;
                    var kind = boosters ? _stack : _ascent;
                    kind.Add(Matrix4x4.TRS(p, Quaternion.FromToRotation(Vector3.up, dir), Vector3.one * (size * kind.scale)), Detailed(size, distance));
                    if (emit && (t < l.ascentEnd - l.coast || t >= l.ascentEnd)) // engines off while coasting
                    {
                        Vector3 wind = new Vector3(-tail.z, 0, tail.x) * (float)k.EarthRotationRate; // the air turns with the Earth
                        _fx.Exhaust(tail - dir * size * 0.1f, -dir, size * (boosters ? 2f : 1.4f), wind);
                        if (climbTime < 30) _fx.PadSmoke(tail, size, wind);
                    }
                    if (LaunchMods.Has(l.mods, LaunchMod.Shield)) AddShield(p, size, distance);
                }
                else if (l.phase == 3 && l.IsLunar && t < l.landTime) AddMoonShip(l, t, pixel, camPos, l.id == heroLaunch ? hero : 0, emit);
                AddSideBoosters(l, t, pixel, camPos, l.id == heroLaunch || (heroId >= 0 && l.rocketId == heroId) ? hero : 0);
            }
            var homebound = state.homebound;
            for (int i = 0; i < homebound.Count; i++)
                if (t >= homebound[i].flight.ascentEnd && t < homebound[i].landTime) AddHomebound(homebound[i], t, pixel, camPos, emit);

            foreach (var kind in _kinds) if (kind != null) Draw(kind);
            foreach (var kind in _flights) Draw(kind);
            DrawShields();
        }

        /// <summary>Whether something of this size is seen from close enough for its detailed model.</summary>
        private bool Detailed(float size, float distance) => size > distance * _camera.PixelAngle * DetailPixels;

        /// <summary>Cargo ships are drawn larger than satellites: there are few of them, and they are far away.</summary>
        private const float LanderSize = 1.9f;

        /// <summary>A cargo ship near the Moon: coasting, braking, and coming down on its engine in a cloud of dust.</summary>
        private void AddMoonShip(LaunchRecord l, double t, float pixel, Vector3 camPos, float hero, bool emit)
        {
            var sim = _controller.Sim;
            sim.MoonShipAt(l, t, out Vec3d position, out _, out Vec3d noseDir);
            sim.Moon.StateAt(t, out Vec3d centre, out Vec3d drift);
            Vector3 p = WorldSpace.ToUnity(position), nose = WorldSpace.ToUnity(noseDir), up = (p - WorldSpace.ToUnity(centre)).normalized;
            float distance = (p - camPos).magnitude, size = Mathf.Max(distance * pixel * LanderSize, hero);
            // The model is far bigger than the ship: it stands on its feet when the ship is down.
            var path = sim.GetLunarPath(l);
            float height = (float)path.HeightAt(t), feet = size * _lander.scale * LanderFeet;
            p += up * Mathf.Max(0f, feet - height);
            _lander.Add(Matrix4x4.TRS(p, Quaternion.FromToRotation(Vector3.up, nose), Vector3.one * (size * _lander.scale)), Detailed(size, distance));
            if (!emit || !path.IsBurning(t)) return;
            Vector3 along = WorldSpace.ToUnity(drift) * EffectsView.WorldSpeed(_controller); // the Moon takes its dust along
            _fx.Exhaust(p - nose * (size * 0.45f), -nose, size * 0.55f, along, false);
            if (height < feet * 1.5f) _fx.MoonDust(p - up * feet, up, size, along);
        }

        /// <summary>A core stage flying home: braking tail first, glowing through the air, gliding to the pad on its wings.</summary>
        private void AddHomebound(HomeboundBooster b, double t, float pixel, Vector3 camPos, bool emit)
        {
            var sim = _controller.Sim;
            sim.BoosterAt(b.flight, t, out Vec3d position, out Vec3d velocity, out Vec3d noseDir, out Vec3d backDir);
            var home = sim.GetReturn(b.flight);
            double time = sim.GetClimbTime(b.flight, t);
            Vector3 p = WorldSpace.ToUnity(position), nose = WorldSpace.ToUnity(noseDir), back = WorldSpace.ToUnity(backDir);
            float size = (p - camPos).magnitude * pixel;
            // The model is far bigger than the stage: keep it above the ground as it comes in.
            float low = Mathf.Clamp01(1f - (float)PhysicsConstants.AltitudeKm(position.Length) / 100f);
            p += p.normalized * (size * 0.25f * low);
            var kind = time < home.BurnTime + ReturnProfile.BurnLength ? _returning : _gliding;
            kind.Add(Matrix4x4.TRS(p, Quaternion.LookRotation(back, nose), Vector3.one * (size * kind.scale)));
            if (!emit) return;
            if (home.IsBraking(time)) _fx.Exhaust(p - nose * size * 0.9f, -nose, size);
            float glow = (float)home.Glow(time);
            if (glow > 0.05f) _fx.Plasma(p, WorldSpace.ToUnity(velocity) / (float)sim.Physics.kmPerSecondPerUnit, size, glow);
        }

        /// <summary>The empty side boosters, once they have let go: peeling away from the rocket and tumbling down to the sea.</summary>
        private void AddSideBoosters(LaunchRecord l, double t, float pixel, Vector3 camPos, float hero)
        {
            if (t < l.t0 || !_controller.Sim.TryGetSideBoosters(l, t, out Vec3d position, out Vec3d direction, out double since)) return;
            Vector3 p = WorldSpace.ToUnity(position), dir = WorldSpace.ToUnity(direction);
            float distance = (p - camPos).magnitude, size = Mathf.Max(distance * pixel, hero), s = (float)since;
            p += dir * size * (1f - (float)SimulationService.AscentShare(l, t)); // as the rocket: see above
            Quaternion along = Quaternion.FromToRotation(Vector3.up, dir);
            float spread = 1f + 4f * Mathf.SmoothStep(0, 1, s / 120f);
            for (int i = 0; i < SideBoosters; i++)
            {
                Vector3 place = SideBoosterPlace(i), outward = new Vector3(place.x, 0, place.z);
                Vector3 at = p + along * (new Vector3(0, place.y, 0) + outward * spread) * (size * _sideBooster.scale);
                Quaternion tumble = along * Quaternion.AngleAxis(s * (0.4f + 0.1f * i), Vector3.Cross(Vector3.up, outward).normalized);
                _sideBooster.Add(Matrix4x4.TRS(at, tumble, Vector3.one * (size * _sideBooster.scale)), Detailed(size, distance));
            }
        }

        private void Draw(Kind kind)
        {
            Draw(kind, kind.map, kind.matrices, kind.count);
            Draw(kind, kind.mesh, kind.detailed, kind.detailedCount);
        }

        private void Draw(Kind kind, Mesh mesh, Matrix4x4[] matrices, int count)
        {
            Quaternion face = _camera.transform.rotation;
            Vector3 camPos = _camera.transform.position;
            float glint = _camera.PixelAngle * kind.glintPixels;
            for (int start = 0; start < count; start += Batch)
            {
                int n = Mathf.Min(Batch, count - start);
                System.Array.Copy(matrices, start, _batch, 0, n);
                Graphics.DrawMeshInstanced(mesh, 0, kind.material, _batch, n, null, ShadowCastingMode.Off, false);
                if (kind.glint == null) continue;
                for (int i = 0; i < n; i++)
                {
                    Vector3 p = _batch[i].GetColumn(3);
                    float distance = (p - camPos).magnitude;
                    _glints[i] = Matrix4x4.TRS(p, face, Vector3.one * ((kind == _lander ? distance : OrbitCamera.SizeDistance(p, distance)) * glint));
                }
                Graphics.DrawMeshInstanced(_quad, 0, kind.glint, _glints, n, null, ShadowCastingMode.Off, false);
            }
        }

        /// <summary>Energy shields: bright rims, gently pulsing.</summary>
        private void DrawShields()
        {
            if (_shield.count == 0) return;
            _shieldMaterial.SetColor("_Color", ShieldColor * (0.8f + 0.25f * Mathf.Sin(Time.unscaledTime * 4f)));
            Draw(_shield);
        }
    }
}
