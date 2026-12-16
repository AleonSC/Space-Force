using Orbital.Core;
using UnityEngine;

namespace Orbital.View
{
    /// <summary>
    /// Collision and dodge feedback: pooled flash sprites plus one shared burst ParticleSystem fed with
    /// Emit(EmitParams). Reads <see cref="SimEventBuffer"/> with its own cursor. Effects per frame are
    /// capped so a runaway cascade stays readable and cheap.
    /// </summary>
    public sealed class EffectsPool : MonoBehaviour
    {
        private const int FlashPoolSize = 32;
        private const int MaxEffectsPerFrame = 4;
        private const float FlashDuration = 0.45f;

        private struct Flash
        {
            public SpriteRenderer renderer;
            public float age;
            public float scale;
            public Color color;
            public bool active;
        }

        private GameController _controller;
        private long _cursor;
        private readonly Flash[] _flashes = new Flash[FlashPoolSize];
        private int _nextFlash;
        private ParticleSystem _burst;
        private System.Random _rng = new System.Random(7);

        public static EffectsPool Create(Transform parent, GameController controller)
        {
            var go = new GameObject("Effects");
            go.transform.SetParent(parent, false);
            var pool = go.AddComponent<EffectsPool>();
            pool.Build(controller);
            return pool;
        }

        private void Build(GameController controller)
        {
            _controller = controller;
            _cursor = controller.Sim.Events.Head; // ignore anything that happened before we existed

            for (int i = 0; i < FlashPoolSize; i++)
            {
                var fgo = new GameObject("Flash");
                fgo.transform.SetParent(transform, false);
                var sr = fgo.AddComponent<SpriteRenderer>();
                sr.sprite = ProceduralSprites.Glow;
                sr.sortingOrder = 10;
                fgo.SetActive(false);
                _flashes[i].renderer = sr;
            }

            var bgo = new GameObject("Burst");
            bgo.transform.SetParent(transform, false);
            _burst = bgo.AddComponent<ParticleSystem>();
            _burst.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = _burst.main;
            main.loop = true;
            main.playOnAwake = false;
            main.maxParticles = 1500;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.4f, 0.9f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.3f, 1.4f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.03f, 0.07f);
            var emission = _burst.emission;
            emission.enabled = false;
            var shape = _burst.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Circle;
            shape.radius = 0.01f;
            var col = _burst.colorOverLifetime;
            col.enabled = true;
            var grad = new Gradient();
            grad.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0f, 1f) });
            col.color = grad;
            var psr = bgo.GetComponent<ParticleSystemRenderer>();
            psr.sharedMaterial = ProceduralSprites.MaterialWithTexture(ProceduralSprites.Circle.texture, "Burst");
            psr.sortingOrder = 9;
            _burst.Play();
        }

        private void Update()
        {
            ConsumeEvents();
            AnimateFlashes(Time.unscaledDeltaTime);
        }

        private void ConsumeEvents()
        {
            var sim = _controller.Sim;
            var events = sim.Events;
            _cursor = events.ClampCursor(_cursor);
            int shown = 0;
            for (; _cursor < events.Head; _cursor++)
            {
                ref readonly var e = ref events.Get(_cursor);
                if (shown >= MaxEffectsPerFrame) continue; // drain the rest without drawing
                switch (e.type)
                {
                    case SimEventType.SatelliteDestroyed:
                        Spawn(e.shell, new Color(1f, 0.75f, 0.35f), 0.9f, 28);
                        shown++;
                        break;
                    case SimEventType.DebrisCollision:
                        Spawn(e.shell, new Color(1f, 0.35f, 0.25f), 0.45f, 10);
                        shown++;
                        break;
                    case SimEventType.Dodge:
                        Spawn(e.shell, new Color(0.4f, 0.9f, 1f), 0.35f, 0);
                        shown++;
                        break;
                }
            }
        }

        private void Spawn(int shell, Color color, float scale, int particles)
        {
            var cfg = _controller.Config.shells[shell];
            float a = (float)(_rng.NextDouble() * Mathf.PI * 2);
            float r = cfg.ringRadius + (float)(_rng.NextDouble() - 0.5) * 0.25f;
            var pos = transform.position + new Vector3(Mathf.Cos(a) * r, Mathf.Sin(a) * r, 0);

            ref var f = ref _flashes[_nextFlash];
            _nextFlash = (_nextFlash + 1) % FlashPoolSize;
            f.active = true;
            f.age = 0;
            f.scale = scale;
            f.color = color;
            f.renderer.transform.position = pos;
            f.renderer.gameObject.SetActive(true);

            if (particles > 0)
            {
                var ep = new ParticleSystem.EmitParams
                {
                    position = pos,
                    applyShapeToPosition = true,
                    startColor = color
                };
                _burst.Emit(ep, particles);
            }
        }

        private void AnimateFlashes(float dt)
        {
            for (int i = 0; i < FlashPoolSize; i++)
            {
                ref var f = ref _flashes[i];
                if (!f.active) continue;
                f.age += dt;
                float t = f.age / FlashDuration;
                if (t >= 1f)
                {
                    f.active = false;
                    f.renderer.gameObject.SetActive(false);
                    continue;
                }
                f.renderer.transform.localScale = Vector3.one * (f.scale * (0.3f + t));
                var c = f.color;
                c.a = 1f - t;
                f.renderer.color = c;
            }
        }
    }
}
