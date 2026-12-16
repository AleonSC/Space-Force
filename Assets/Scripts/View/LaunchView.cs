using Orbital.Core;
using UnityEngine;

namespace Orbital.View
{
    /// <summary>
    /// Launch feedback: a pooled rocket sprite with a trail flies from Earth's surface to the target ring
    /// along a curved path whenever a Launch/AutoLaunch event appears. Purely cosmetic; the satellite is
    /// already in the simulation state when the rocket departs.
    /// </summary>
    public sealed class LaunchView : MonoBehaviour
    {
        private const int PoolSize = 16;
        private const float FlightTime = 1.1f;

        private struct Rocket
        {
            public Transform transform;
            public TrailRenderer trail;
            public Vector3 p0, p1, p2;
            public float age;
            public bool active;
        }

        private GameController _controller;
        private long _cursor;
        private readonly Rocket[] _rockets = new Rocket[PoolSize];
        private readonly System.Random _rng = new System.Random(3);

        public static LaunchView Create(Transform parent, GameController controller)
        {
            var go = new GameObject("Launches");
            go.transform.SetParent(parent, false);
            var view = go.AddComponent<LaunchView>();
            view.Build(controller);
            return view;
        }

        private void Build(GameController controller)
        {
            _controller = controller;
            _cursor = controller.Sim.Events.Head;
            var trailGradient = new Gradient();
            trailGradient.SetKeys(
                new[] { new GradientColorKey(new Color(1f, 0.85f, 0.5f), 0f), new GradientColorKey(new Color(1f, 0.4f, 0.2f), 1f) },
                new[] { new GradientAlphaKey(0.9f, 0f), new GradientAlphaKey(0f, 1f) });

            for (int i = 0; i < PoolSize; i++)
            {
                var go = new GameObject("Rocket");
                go.transform.SetParent(transform, false);
                go.transform.localScale = Vector3.one * 0.22f;
                var sr = go.AddComponent<SpriteRenderer>();
                sr.sprite = ProceduralSprites.Rocket;
                sr.sortingOrder = 6;
                var trail = go.AddComponent<TrailRenderer>();
                trail.sharedMaterial = ProceduralSprites.SpriteMaterial;
                trail.time = 0.45f;
                trail.widthMultiplier = 0.06f;
                trail.minVertexDistance = 0.03f;
                trail.colorGradient = trailGradient;
                trail.sortingOrder = 5;
                trail.emitting = false;
                go.SetActive(false);
                _rockets[i].transform = go.transform;
                _rockets[i].trail = trail;
            }
        }

        private void Update()
        {
            var events = _controller.Sim.Events;
            _cursor = events.ClampCursor(_cursor);
            for (; _cursor < events.Head; _cursor++)
            {
                ref readonly var e = ref events.Get(_cursor);
                if (e.type == SimEventType.Launch || e.type == SimEventType.AutoLaunch) Fire(e.shell);
            }

            float dt = Time.unscaledDeltaTime;
            for (int i = 0; i < PoolSize; i++)
            {
                ref var r = ref _rockets[i];
                if (!r.active) continue;
                r.age += dt;
                float t = Mathf.Clamp01(r.age / FlightTime);
                // Ease-in (rockets accelerate), quadratic Bezier path.
                float e = t * t * (1.6f - 0.6f * t);
                Vector3 pos = Bezier(r.p0, r.p1, r.p2, e);
                Vector3 ahead = Bezier(r.p0, r.p1, r.p2, Mathf.Min(1f, e + 0.02f));
                Vector3 dir = ahead - pos;
                r.transform.position = pos;
                if (dir.sqrMagnitude > 1e-8f)
                    r.transform.rotation = Quaternion.Euler(0, 0, Mathf.Atan2(dir.y, dir.x) * Mathf.Rad2Deg - 90f);
                if (t >= 1f)
                {
                    r.active = false;
                    r.trail.emitting = false;
                    r.transform.gameObject.SetActive(false);
                }
            }
        }

        private void Fire(int shell)
        {
            int slot = -1;
            for (int i = 0; i < PoolSize; i++)
                if (!_rockets[i].active) { slot = i; break; }
            if (slot < 0) return; // pool exhausted: skip the cosmetic

            float ringR = _controller.Config.shells[shell].ringRadius;
            float a0 = (float)(_rng.NextDouble() * Mathf.PI * 2);
            float a2 = a0 + 0.9f; // rockets arc prograde before reaching orbit
            Vector3 origin = transform.position;
            ref var r = ref _rockets[slot];
            r.p0 = origin + Polar(a0, OrbitRenderer.EarthRadius * 0.95f);
            r.p1 = origin + Polar(a0 + 0.15f, (OrbitRenderer.EarthRadius + ringR) * 0.62f);
            r.p2 = origin + Polar(a2, ringR);
            r.age = 0;
            r.active = true;
            r.transform.position = r.p0;
            r.transform.gameObject.SetActive(true);
            r.trail.Clear();
            r.trail.emitting = true;
        }

        private static Vector3 Polar(float angle, float radius) =>
            new Vector3(Mathf.Cos(angle) * radius, Mathf.Sin(angle) * radius, 0);

        private static Vector3 Bezier(Vector3 a, Vector3 b, Vector3 c, float t)
        {
            float u = 1 - t;
            return u * u * a + 2 * u * t * b + t * t * c;
        }
    }
}
