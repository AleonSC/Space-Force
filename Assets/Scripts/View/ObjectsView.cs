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
    /// Meshes are drawn larger than the collision radii (scaled with zoom) so they stay readable.
    /// </summary>
    public sealed class ObjectsView : MonoBehaviour
    {
        private const int Batch = 1023;
        /// <summary>Pixels per unit of mesh scale: a satellite (panels ~2 units wide) is ~6 px across.</summary>
        private const float PixelsPerUnitScale = 3.2f;
        /// <summary>Shield bubble: wide enough for the solar panels in the close-up, never smaller than this on the map.</summary>
        private const float ShieldScale = 2.9f, ShieldMinPixels = 13f;
        /// <summary>Satellite looks: bit 0 = extra solar panels, bit 1 = ion drive.</summary>
        private const int Looks = 4;

        private sealed class Kind
        {
            public Mesh mesh;
            public Material material;
            public Material glint;      // soft light around it, so it is easy to spot; null = none
            public float glintPixels;
            public float scale;
            public Matrix4x4[] matrices = new Matrix4x4[64];
            public int count;

            public void Add(in Matrix4x4 m)
            {
                if (count == matrices.Length) System.Array.Resize(ref matrices, count * 2);
                matrices[count++] = m;
            }
        }

        private GameController _controller;
        private OrbitCamera _camera;
        private EffectsView _fx;
        private Kind[] _kinds;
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
            Mesh cube = WorldSpace.Cube, cyl = WorldSpace.Cylinder, sph = WorldSpace.Sphere;
            Color white = new Color(0.92f, 0.94f, 0.97f), grey = new Color(0.55f, 0.58f, 0.62f), dark = new Color(0.16f, 0.17f, 0.2f);
            Color foil = new Color(0.86f, 0.62f, 0.26f), cell = new Color(0.10f, 0.20f, 0.52f), engine = new Color(0.30f, 0.29f, 0.30f);
            Color paint = new Color(0.90f, 0.36f, 0.14f), scorch = new Color(0.36f, 0.33f, 0.31f);

            WorldSpace.Part[] rocketParts =
            {
                Box(cyl, 0, 0, 0, 0.22f, 0.55f, 0.22f, white),
                Box(sph, 0, 0.55f, 0, 0.22f, 0.46f, 0.22f, paint),
                Box(cyl, 0, 0.28f, 0, 0.226f, 0.035f, 0.226f, dark),
                Box(cyl, 0, -0.30f, 0, 0.226f, 0.05f, 0.226f, paint),
                Box(cyl, 0, -0.60f, 0, 0.16f, 0.07f, 0.16f, engine, 1f),
                Box(cube, 0, -0.45f, 0, 0.46f, 0.18f, 0.03f, paint),
                Box(cube, 0, -0.45f, 0, 0.03f, 0.18f, 0.46f, paint)
            };
            Mesh rocket = WorldSpace.Combine("Rocket", rocketParts);
            Mesh strapOn = WorldSpace.Combine("SideBooster", SideBooster(cyl, sph, Vector3.zero, white, paint, engine));
            var stackParts = new System.Collections.Generic.List<WorldSpace.Part>(rocketParts);
            for (int i = 0; i < SideBoosters; i++) stackParts.AddRange(SideBooster(cyl, sph, SideBoosterPlace(i), white, paint, engine));
            Mesh stack = WorldSpace.Combine("RocketWithBoosters", stackParts.ToArray());
            Mesh booster = WorldSpace.Combine("Booster",
                Box(cyl, 0, 0, 0, 0.26f, 0.7f, 0.26f, white),
                Box(cyl, 0, 0.62f, 0, 0.27f, 0.09f, 0.27f, dark),
                Box(cyl, 0, -0.42f, 0, 0.265f, 0.05f, 0.265f, scorch),
                Box(cyl, 0, -0.74f, 0, 0.2f, 0.06f, 0.2f, engine, 1f),
                new WorldSpace.Part(cube, WorldSpace.TRS(new Vector3(0, 0.5f, 0), new Vector3(0, 45, 0), new Vector3(0.56f, 0.12f, 0.03f)), dark),
                new WorldSpace.Part(cube, WorldSpace.TRS(new Vector3(0, 0.5f, 0), new Vector3(0, -45, 0), new Vector3(0.56f, 0.12f, 0.03f)), dark),
                new WorldSpace.Part(cube, WorldSpace.TRS(new Vector3(0, -0.6f, 0), new Vector3(0, 0, 0), new Vector3(0.6f, 0.1f, 0.04f)), grey),
                new WorldSpace.Part(cube, WorldSpace.TRS(new Vector3(0, -0.6f, 0), new Vector3(0, 90, 0), new Vector3(0.6f, 0.1f, 0.04f)), grey));
            Mesh stage = WorldSpace.Combine("UpperStage",
                Box(cyl, 0, 0, 0, 0.24f, 0.32f, 0.24f, white),
                Box(cyl, 0, 0.27f, 0, 0.245f, 0.05f, 0.245f, foil),
                Box(cyl, 0, -0.30f, 0, 0.245f, 0.03f, 0.245f, dark),
                Box(cyl, 0, -0.42f, 0, 0.15f, 0.09f, 0.15f, engine));
            Mesh fairing = WorldSpace.Combine("Fairing",
                Box(cube, 0, 0, 0, 0.24f, 0.6f, 0.05f, white),
                Box(cube, 0, -0.08f, -0.03f, 0.2f, 0.4f, 0.02f, foil),
                new WorldSpace.Part(cube, WorldSpace.TRS(new Vector3(0, 0.36f, 0.03f), new Vector3(30, 0, 0), new Vector3(0.2f, 0.2f, 0.05f)), paint));
            Mesh fragment = WorldSpace.Combine("Fragment",
                new WorldSpace.Part(cube, WorldSpace.TRS(Vector3.zero, new Vector3(20, 35, 10), new Vector3(0.5f, 0.18f, 0.3f)), new Color(0.72f, 0.42f, 0.28f), 0.6f),
                new WorldSpace.Part(cube, WorldSpace.TRS(new Vector3(0.12f, 0.08f, 0), new Vector3(-30, 10, 50), new Vector3(0.28f, 0.1f, 0.22f)), new Color(0.5f, 0.46f, 0.44f)));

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
                bool solar = (look & 1) != 0, ion = (look & 2) != 0;
                _kinds[LookIndex(ObjectKind.Satellite, look)] = new Kind { scale = 1f, material = live, glint = sparkle, glintPixels = 11f,
                    mesh = WorldSpace.Combine("Satellite" + look, SatelliteParts(cube, cyl, sph, foil, white, cell, grey, true, solar, ion)) };
                _kinds[LookIndex(ObjectKind.DeadSatellite, look)] = new Kind { scale = 1f, material = dead,
                    mesh = WorldSpace.Combine("DeadSatellite" + look, SatelliteParts(cube, cyl, sph, scorch, grey, dark, engine, false, solar, ion)) };
            }
            Material ship = WorldSpace.Lit(Color.white, 0.65f, ShipModels.Glow), light = Glint(new Color(0.35f, 1f, 0.6f), 1.05f);
            for (int i = 1; i < Payloads.Count; i++)
            {
                _kinds[ShipIndex((Payload)i, true)] = new Kind { scale = 1.35f, material = ship, glint = light, glintPixels = 14f, mesh = ShipModels.Build((Payload)i, true) };
                _kinds[ShipIndex((Payload)i, false)] = new Kind { scale = 1.35f, material = dead, mesh = ShipModels.Build((Payload)i, false) };
            }
            _kinds[(int)ObjectKind.Booster] = new Kind { mesh = booster, scale = 1.1f, material = WorldSpace.Lit(Color.white, 0.4f) };
            _kinds[(int)ObjectKind.UpperStage] = new Kind { mesh = stage, scale = 0.9f, material = WorldSpace.Lit(Color.white, 0.5f) };
            _kinds[(int)ObjectKind.Fairing] = new Kind { mesh = fairing, scale = 1.2f, material = WorldSpace.Lit(Color.white, 0.35f) };
            _kinds[(int)ObjectKind.Fragment] = new Kind { mesh = fragment, scale = 1.3f,
                material = WorldSpace.Lit(Color.white, 0.4f, new Color(0.9f, 0.20f, 0.06f)), glint = Glint(new Color(1f, 0.36f, 0.16f), 0.4f), glintPixels = 7f };
            var rocketMat = WorldSpace.Lit(Color.white, 0.6f, new Color(5f, 2f, 0.6f));
            var flame = Glint(new Color(1f, 0.62f, 0.25f), 1.2f);
            // The same rocket before and after it reaches orbit: the same size, so it does not shrink as it gets there.
            _ascent = new Kind { mesh = rocket, scale = 1.5f, material = rocketMat, glint = flame, glintPixels = 20f };
            _kinds[(int)ObjectKind.Rocket] = new Kind { mesh = rocket, scale = _ascent.scale, material = rocketMat, glint = flame, glintPixels = _ascent.glintPixels };
            _stack = new Kind { mesh = stack, scale = 1.5f, material = rocketMat, glint = flame, glintPixels = 26f };
            _sideBooster = new Kind { mesh = strapOn, scale = 1.5f, material = _kinds[(int)ObjectKind.Booster].material };
            _returning = new Kind { mesh = booster, scale = 1.1f, material = _kinds[(int)ObjectKind.Booster].material };
            _gliding = new Kind { mesh = WorldSpace.Combine("BoosterWings", GliderParts(cube, cyl, sph, white, dark, paint, engine)), scale = 1.1f, material = _returning.material };
            _lander = new Kind { mesh = WorldSpace.Combine("CargoLander", LanderParts(cube, cyl, sph, foil, white, grey, dark, engine)), scale = 1.25f,
                material = WorldSpace.Lit(Color.white, 0.55f, new Color(0.9f, 1.6f, 2.2f)), glint = Glint(new Color(1f, 0.86f, 0.62f), 0.9f), glintPixels = 17f };
            _shieldMaterial = WorldSpace.Bubble(ShieldColor, 0.10f, 2.2f);
            _shield = new Kind { mesh = sph, scale = 1f, material = _shieldMaterial };
        }

        private const int SideBoosters = 4;

        /// <summary>Where side booster <paramref name="i"/> sits on the rocket: around its lower half, between the fins.</summary>
        private static Vector3 SideBoosterPlace(int i) => Quaternion.Euler(0, 45 + 90 * i, 0) * new Vector3(0.18f, -0.26f, 0);

        private static WorldSpace.Part[] SideBooster(Mesh cyl, Mesh sph, Vector3 at, Color body, Color nose, Color engine) => new[]
        {
            Box(cyl, at.x, at.y, at.z, 0.13f, 0.30f, 0.13f, body),
            Box(sph, at.x, at.y + 0.30f, at.z, 0.13f, 0.30f, 0.13f, nose),
            Box(cyl, at.x, at.y - 0.34f, at.z, 0.10f, 0.05f, 0.10f, engine, 1f)
        };

        /// <summary>The core stage with its wings folded out: nose along +Y, back towards +Z, dark heat shield below.</summary>
        private static WorldSpace.Part[] GliderParts(Mesh cube, Mesh cyl, Mesh sph, Color body, Color shield, Color trim, Color engine)
        {
            var parts = new System.Collections.Generic.List<WorldSpace.Part>
            {
                Box(cyl, 0, 0, 0, 0.26f, 0.62f, 0.26f, body),
                Box(sph, 0, 0.62f, 0, 0.26f, 0.42f, 0.26f, body),
                Box(cube, 0, -0.02f, -0.11f, 0.20f, 1.20f, 0.06f, shield),
                Box(cyl, 0, -0.67f, 0, 0.2f, 0.06f, 0.2f, engine),
                Box(cube, 0, -0.46f, 0.24f, 0.03f, 0.30f, 0.26f, body),
                Box(cube, 0, -0.52f, 0.38f, 0.032f, 0.18f, 0.05f, trim)
            };
            for (int side = -1; side <= 1; side += 2)
            {
                parts.Add(Box(cube, side * 0.24f, -0.24f, -0.09f, 0.26f, 0.66f, 0.03f, body));
                parts.Add(Box(cube, side * 0.24f, -0.24f, -0.115f, 0.25f, 0.65f, 0.02f, shield));
                parts.Add(Box(cube, side * 0.46f, -0.38f, -0.09f, 0.20f, 0.36f, 0.025f, body));
                parts.Add(Box(cube, side * 0.46f, -0.38f, -0.11f, 0.19f, 0.35f, 0.02f, shield));
                parts.Add(Box(cube, side * 0.57f, -0.42f, -0.09f, 0.03f, 0.28f, 0.03f, trim));
            }
            return parts.ToArray();
        }

        /// <summary>Half the height of the lander's model: from its middle to its feet.</summary>
        private const float LanderFeet = 0.52f;

        /// <summary>A cargo ship for the Moon: foil-wrapped tanks and an engine on four legs, the building packed on top.</summary>
        private static WorldSpace.Part[] LanderParts(Mesh cube, Mesh cyl, Mesh sph, Color foil, Color white, Color grey, Color dark, Color engine)
        {
            var parts = new System.Collections.Generic.List<WorldSpace.Part>
            {
                Box(cyl, 0, -0.14f, 0, 0.50f, 0.11f, 0.50f, foil),
                Box(cyl, 0, -0.02f, 0, 0.53f, 0.015f, 0.53f, dark),
                Box(cyl, 0, -0.30f, 0, 0.20f, 0.07f, 0.20f, engine),
                Box(cube, 0, 0.17f, 0, 0.36f, 0.34f, 0.36f, white),
                Box(cube, 0, 0.17f, 0, 0.37f, 0.05f, 0.37f, foil),
                Box(cube, 0, 0.36f, 0, 0.26f, 0.05f, 0.26f, grey),
                Box(cyl, 0.11f, 0.46f, 0.08f, 0.02f, 0.09f, 0.02f, grey),
                Box(sph, 0.11f, 0.56f, 0.08f, 0.06f, 0.06f, 0.06f, white, 1f),
                Box(cube, 0, 0.17f, 0.182f, 0.16f, 0.12f, 0.012f, white, 0.8f)
            };
            for (int i = 0; i < 4; i++)
            {
                var turn = Quaternion.Euler(0, 45 + 90 * i, 0);
                Vector3 hip = turn * new Vector3(0.22f, -0.06f, 0), foot = turn * new Vector3(0.47f, -0.50f, 0), brace = turn * new Vector3(0.20f, -0.24f, 0);
                parts.Add(Strut(cube, hip, foot, 0.035f, grey));
                parts.Add(Strut(cube, brace, Vector3.Lerp(hip, foot, 0.72f), 0.022f, grey));
                parts.Add(Box(cyl, foot.x, foot.y, foot.z, 0.15f, 0.018f, 0.15f, foil));
                Vector3 tank = turn * new Vector3(0, -0.14f, 0.27f);
                parts.Add(Box(sph, tank.x, tank.y, tank.z, 0.19f, 0.21f, 0.19f, white));
            }
            return parts.ToArray();
        }

        private static WorldSpace.Part Strut(Mesh cube, Vector3 from, Vector3 to, float thick, Color color) =>
            new WorldSpace.Part(cube, Matrix4x4.TRS((from + to) * 0.5f, Quaternion.FromToRotation(Vector3.up, to - from), new Vector3(thick, (to - from).magnitude, thick)), color);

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
            if (Payloads.IsShip(o.payload)) return _kinds[ShipIndex(o.payload, o.kind == ObjectKind.Satellite)];
            int look = (LaunchMods.Has(o.mods, LaunchMod.SolarPanels) ? 1 : 0) | (LaunchMods.Has(o.mods, LaunchMod.IonDrive) ? 2 : 0);
            return _kinds[LookIndex(o.kind, look)];
        }

        /// <summary>The model an object is drawn with.</summary>
        public Mesh ModelOf(SpaceObject o) => KindOf(o).mesh;

        private void AddShield(Vector3 p, float size, float distance) =>
            _shield.Add(Matrix4x4.TRS(p, Quaternion.identity, Vector3.one * Mathf.Max(size * ShieldScale, distance * _camera.PixelAngle * ShieldMinPixels)));

        private static readonly Color ShieldColor = new Color(0.30f, 0.80f, 1f);

        private static Material Glint(Color color, float intensity) => WorldSpace.Sprite(color, intensity, 7f);

        private static WorldSpace.Part Box(Mesh mesh, float x, float y, float z, float sx, float sy, float sz, Color color, float glow = 0f) =>
            new WorldSpace.Part(mesh, WorldSpace.TRS(new Vector3(x, y, z), Vector3.zero, new Vector3(sx, sy, sz)), color, glow);

        /// <summary>
        /// Foil-wrapped body, two solar wings with frame and cell gaps, a dish towards the ground, an antenna, a beacon.
        /// <paramref name="solar"/> adds a brighter pair of wings in front of and behind the first; <paramref name="ion"/>
        /// adds fuel tanks and a glowing engine at the back.
        /// </summary>
        private static WorldSpace.Part[] SatelliteParts(Mesh cube, Mesh cyl, Mesh sph, Color body, Color dish, Color cells, Color frame,
            bool alive, bool solar, bool ion)
        {
            var parts = new System.Collections.Generic.List<WorldSpace.Part>
            {
                Box(cube, 0, 0, 0, 0.30f, 0.34f, 0.46f, body),
                Box(cube, 0, 0.18f, 0, 0.24f, 0.03f, 0.38f, frame),
                Box(cyl, 0, -0.24f, 0.05f, 0.30f, 0.025f, 0.30f, dish),
                Box(cyl, 0, -0.32f, 0.05f, 0.03f, 0.07f, 0.03f, frame),
                Box(cube, 0, 0, 0, 1.0f, 0.03f, 0.03f, frame),
                Box(cyl, 0.08f, 0.32f, -0.14f, 0.02f, 0.14f, 0.02f, frame),
                Box(sph, 0.08f, 0.47f, -0.14f, 0.07f, 0.07f, 0.07f, dish, alive ? 1f : 0f),
            };
            for (int side = -1; side <= 1; side += 2)
            {
                parts.Add(Box(cube, side * 0.72f, 0, 0, 0.78f, 0.016f, 0.36f, frame));
                for (int c = 0; c < 4; c++)
                    parts.Add(Box(cube, side * (0.42f + c * 0.19f), 0, 0, 0.165f, 0.026f, 0.33f, cells, alive ? 0.05f : 0f));
                if (!solar) continue;
                Color bright = alive ? new Color(0.16f, 0.38f, 0.86f) : cells, trim = alive ? new Color(0.92f, 0.72f, 0.34f) : frame;
                parts.Add(Box(cube, side * 0.52f, 0, 0, 0.03f, 0.03f, 1.16f, trim));
                parts.Add(Box(cube, side * 0.92f, 0, 0, 0.03f, 0.03f, 1.16f, trim));
                for (int row = -1; row <= 1; row += 2)
                {
                    parts.Add(Box(cube, side * 0.72f, 0, row * 0.42f, 0.78f, 0.016f, 0.36f, trim));
                    for (int c = 0; c < 4; c++)
                        parts.Add(Box(cube, side * (0.42f + c * 0.19f), 0, row * 0.42f, 0.165f, 0.026f, 0.33f, bright, alive ? 0.16f : 0f));
                }
            }
            if (ion)
            {
                var back = new Vector3(90, 0, 0); // cylinders lie along the flight direction
                for (int side = -1; side <= 1; side += 2)
                    parts.Add(Box(sph, side * 0.20f, 0.08f, -0.12f, 0.20f, 0.20f, 0.26f, dish));
                parts.Add(new WorldSpace.Part(cyl, WorldSpace.TRS(new Vector3(0, 0, -0.31f), back, new Vector3(0.26f, 0.09f, 0.26f)), frame));
                parts.Add(new WorldSpace.Part(cyl, WorldSpace.TRS(new Vector3(0, 0, -0.43f), back, new Vector3(0.19f, 0.05f, 0.19f)), dish));
                if (alive)
                {
                    parts.Add(new WorldSpace.Part(cyl, WorldSpace.TRS(new Vector3(0, 0, -0.485f), back, new Vector3(0.15f, 0.01f, 0.15f)), Color.white, 1f));
                    parts.Add(Box(sph, 0, 0, -0.70f, 0.10f, 0.10f, 0.46f, new Color(0.25f, 0.65f, 0.95f), 0.9f));
                }
            }
            return parts.ToArray();
        }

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
            foreach (var kind in _kinds) if (kind != null) kind.count = 0;
            _ascent.count = _stack.count = _sideBooster.count = _returning.count = _gliding.count = _shield.count = _lander.count = 0;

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
                kind.Add(Matrix4x4.TRS(p, rot, Vector3.one * (size * kind.scale)));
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
                    kind.Add(Matrix4x4.TRS(p, Quaternion.FromToRotation(Vector3.up, dir), Vector3.one * (size * kind.scale)));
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
            Draw(_ascent);
            Draw(_stack);
            Draw(_sideBooster);
            Draw(_returning);
            Draw(_gliding);
            Draw(_lander);
            DrawShields();
        }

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
            _lander.Add(Matrix4x4.TRS(p, Quaternion.FromToRotation(Vector3.up, nose), Vector3.one * (size * _lander.scale)));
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
            float size = Mathf.Max((p - camPos).magnitude * pixel, hero), s = (float)since;
            p += dir * size * (1f - (float)SimulationService.AscentShare(l, t)); // as the rocket: see above
            Quaternion along = Quaternion.FromToRotation(Vector3.up, dir);
            float spread = 1f + 4f * Mathf.SmoothStep(0, 1, s / 120f);
            for (int i = 0; i < SideBoosters; i++)
            {
                Vector3 place = SideBoosterPlace(i), outward = new Vector3(place.x, 0, place.z);
                Vector3 at = p + along * (new Vector3(0, place.y, 0) + outward * spread) * (size * _sideBooster.scale);
                Quaternion tumble = along * Quaternion.AngleAxis(s * (0.4f + 0.1f * i), Vector3.Cross(Vector3.up, outward).normalized);
                _sideBooster.Add(Matrix4x4.TRS(at, tumble, Vector3.one * (size * _sideBooster.scale)));
            }
        }

        private void Draw(Kind kind)
        {
            Quaternion face = _camera.transform.rotation;
            Vector3 camPos = _camera.transform.position;
            float glint = _camera.PixelAngle * kind.glintPixels;
            for (int start = 0; start < kind.count; start += Batch)
            {
                int n = Mathf.Min(Batch, kind.count - start);
                System.Array.Copy(kind.matrices, start, _batch, 0, n);
                Graphics.DrawMeshInstanced(kind.mesh, 0, kind.material, _batch, n, null, ShadowCastingMode.Off, false);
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
