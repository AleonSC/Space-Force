using UnityEngine;

namespace Orbital.View
{
    /// <summary>
    /// Shared, pooled effects: additive sparks, smoke/exhaust puffs (two ParticleSystems fed through
    /// Emit(EmitParams), no allocations) and expanding flash sprites (fixed pool). Every other view calls into this.
    /// </summary>
    public sealed class ParticleFx : MonoBehaviour
    {
        private const int FlashPoolSize = 48;

        private struct FlashState
        {
            public SpriteRenderer renderer;
            public float age, duration, size;
            public Color color;
            public bool active;
        }

        private ParticleSystem _sparks, _smoke;
        private ParticleSystem.EmitParams _ep;
        private readonly FlashState[] _flashes = new FlashState[FlashPoolSize];
        private int _nextFlash;
        private readonly System.Random _rng = new System.Random(5);

        public static ParticleFx Create(Transform parent)
        {
            var go = new GameObject("ParticleFx");
            go.transform.SetParent(parent, false);
            var fx = go.AddComponent<ParticleFx>();
            fx.Build();
            return fx;
        }

        private void Build()
        {
            _sparks = MakeSystem("Sparks", 2500, ProceduralSprites.AdditiveMaterial, 12, shrink: true);
            _smoke = MakeSystem("Smoke", 3000, ProceduralSprites.MaterialWithTexture(ProceduralSprites.Glow.texture, "Smoke"), 1, shrink: false);
            _ep.applyShapeToPosition = false;

            for (int i = 0; i < FlashPoolSize; i++)
            {
                var fgo = new GameObject("Flash");
                fgo.transform.SetParent(transform, false);
                var sr = fgo.AddComponent<SpriteRenderer>();
                sr.sprite = ProceduralSprites.Glow;
                sr.sortingOrder = 11;
                if (ProceduralSprites.AdditiveMaterial.shader.name.Contains("Additive"))
                    sr.sharedMaterial = ProceduralSprites.AdditiveMaterial;
                fgo.SetActive(false);
                _flashes[i].renderer = sr;
            }
        }

        private ParticleSystem MakeSystem(string name, int max, Material material, int order, bool shrink)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.loop = true;
            main.playOnAwake = false;
            main.maxParticles = max;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            var emission = ps.emission;
            emission.enabled = false;
            var shape = ps.shape;
            shape.enabled = false;

            var col = ps.colorOverLifetime;
            col.enabled = true;
            var grad = new Gradient();
            grad.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0.6f, 0.4f), new GradientAlphaKey(0f, 1f) });
            col.color = grad;

            var size = ps.sizeOverLifetime;
            size.enabled = true;
            size.size = shrink
                ? new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0, 1, 1, 0.1f))
                : new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0, 0.4f, 1, 1.6f));

            var psr = go.GetComponent<ParticleSystemRenderer>();
            psr.sharedMaterial = material;
            psr.sortingOrder = order;
            ps.Play();
            return ps;
        }

        private float Rand(float min, float max) => min + (float)_rng.NextDouble() * (max - min);

        /// <summary>Burst of sparks flying out from pos; they inherit baseVelocity (e.g. the orbit of what exploded).</summary>
        public void Sparks(Vector2 pos, Vector2 baseVelocity, int count, float speed, Color color)
        {
            _ep.position = pos;
            for (int i = 0; i < count; i++)
            {
                float a = Rand(0, Mathf.PI * 2);
                _ep.velocity = baseVelocity + OrbitalMechanics.Polar(a, speed * Rand(0.2f, 1f));
                _ep.startColor = Color.Lerp(color, Color.white, Rand(0f, 0.5f));
                _ep.startSize = Rand(0.025f, 0.06f);
                _ep.startLifetime = Rand(0.25f, 0.8f);
                _sparks.Emit(_ep, 1);
            }
        }

        /// <summary>One smoke/exhaust puff that expands and fades.</summary>
        public void Smoke(Vector2 pos, Vector2 velocity, float size, float lifetime, Color color)
        {
            _ep.position = pos;
            _ep.velocity = velocity;
            _ep.startColor = color;
            _ep.startSize = size * Rand(0.8f, 1.2f);
            _ep.startLifetime = lifetime * Rand(0.8f, 1.2f);
            _smoke.Emit(_ep, 1);
        }

        /// <summary>Several smoke puffs scattered around a point (separation events, explosions).</summary>
        public void SmokeBurst(Vector2 pos, Vector2 baseVelocity, int count, float spread, Color color)
        {
            for (int i = 0; i < count; i++)
                Smoke(pos, baseVelocity + OrbitalMechanics.Polar(Rand(0, Mathf.PI * 2), Rand(0.02f, spread)), 0.09f, 1.2f, color);
        }

        /// <summary>Expanding, fading glow.</summary>
        public void Flash(Vector2 pos, Color color, float size, float duration)
        {
            ref var f = ref _flashes[_nextFlash];
            _nextFlash = (_nextFlash + 1) % FlashPoolSize;
            f.active = true;
            f.age = 0;
            f.duration = duration;
            f.size = size;
            f.color = color;
            f.renderer.transform.position = pos;
            f.renderer.gameObject.SetActive(true);
        }

        private void Update()
        {
            float dt = Time.unscaledDeltaTime;
            for (int i = 0; i < FlashPoolSize; i++)
            {
                ref var f = ref _flashes[i];
                if (!f.active) continue;
                f.age += dt;
                float t = f.age / f.duration;
                if (t >= 1f)
                {
                    f.active = false;
                    f.renderer.gameObject.SetActive(false);
                    continue;
                }
                f.renderer.transform.localScale = Vector3.one * (f.size * (0.35f + 0.9f * Mathf.Sqrt(t)));
                var c = f.color;
                c.a = (1f - t) * (1f - t);
                f.renderer.color = c;
            }
        }
    }
}
