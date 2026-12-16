using Orbital.Core;
using UnityEngine;

namespace Orbital.View
{
    /// <summary>
    /// Visualises one shell: pooled satellite sprites and a debris cloud drawn through a ParticleSystem
    /// via SetParticles (no emission, no per-frame allocation). Display counts are capped
    /// (<see cref="MaxSatelliteSprites"/>, <see cref="MaxDebrisParticles"/>) and scaled from the real counts.
    /// Untracked debris is drawn dim grey, tracked debris red.
    /// </summary>
    public sealed class ShellView : MonoBehaviour
    {
        public const int MaxSatelliteSprites = 80;
        public const int MaxDebrisParticles = 500;
        /// <summary>Real debris up to this count is drawn 1:1; above it the display compresses towards the cap.</summary>
        private const int LinearDebrisDisplay = 300;

        private GameController _controller;
        private int _shell;
        private float _radius;
        private float _angularSpeed;

        private SpriteRenderer[] _satSprites;
        private float[] _satAngle0, _satRadius;
        private int _activeSats;

        private ParticleSystem _debrisSystem;
        private ParticleSystem.Particle[] _particles;
        private float[] _debrisAngle0, _debrisRadius, _debrisSpeed;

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
            var cfg = controller.Config.shells[shell];
            _radius = cfg.ringRadius;
            _angularSpeed = Mathf.PI * 2f / Mathf.Max(1f, cfg.visualOrbitPeriod);
            // Deterministic per-shell randomness so layouts are stable between sessions.
            var rng = new System.Random(1000 + shell);

            // Satellites
            _satSprites = new SpriteRenderer[MaxSatelliteSprites];
            _satAngle0 = new float[MaxSatelliteSprites];
            _satRadius = new float[MaxSatelliteSprites];
            const float golden = 2.39996323f;
            for (int i = 0; i < MaxSatelliteSprites; i++)
            {
                var sgo = new GameObject("Sat");
                sgo.transform.SetParent(transform, false);
                sgo.transform.localScale = Vector3.one * 0.1f;
                var sr = sgo.AddComponent<SpriteRenderer>();
                sr.sprite = ProceduralSprites.Circle;
                sr.color = ViewColors.Satellite;
                sr.sortingOrder = 3;
                sgo.SetActive(false);
                _satSprites[i] = sr;
                _satAngle0[i] = i * golden;
                _satRadius[i] = _radius + (float)(rng.NextDouble() - 0.5) * 0.12f;
            }

            // Debris particle system (driven entirely by SetParticles).
            var dgo = new GameObject("Debris");
            dgo.transform.SetParent(transform, false);
            _debrisSystem = dgo.AddComponent<ParticleSystem>();
            _debrisSystem.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = _debrisSystem.main;
            main.loop = true; // keep the system 'playing' forever; emission is off so it never spawns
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
            psr.renderMode = ParticleSystemRenderMode.Billboard;

            _particles = new ParticleSystem.Particle[MaxDebrisParticles];
            _debrisAngle0 = new float[MaxDebrisParticles];
            _debrisRadius = new float[MaxDebrisParticles];
            _debrisSpeed = new float[MaxDebrisParticles];
            for (int i = 0; i < MaxDebrisParticles; i++)
            {
                _debrisAngle0[i] = (float)(rng.NextDouble() * Mathf.PI * 2);
                // Debris spreads wider than the satellite band; inclined/eccentric pieces drift at different rates.
                _debrisRadius[i] = _radius + (float)((rng.NextDouble() + rng.NextDouble() - 1.0) * 0.28);
                _debrisSpeed[i] = _angularSpeed * (float)(0.6 + rng.NextDouble() * 0.8);
                _particles[i].startSize = 0.03f + (float)rng.NextDouble() * 0.04f;
                _particles[i].startLifetime = 1000f;
                _particles[i].remainingLifetime = 1000f;
            }
            _debrisSystem.Play();
        }

        private void LateUpdate()
        {
            var sim = _controller.Sim;
            var state = sim.State.shells[_shell];
            float time = Time.unscaledTime;

            // ---- Satellites (pooled sprites; SetActive only when the visible count changes)
            int wantSats = Mathf.Min(state.SatelliteCount, MaxSatelliteSprites);
            if (wantSats != _activeSats)
            {
                for (int i = Mathf.Min(wantSats, _activeSats); i < Mathf.Max(wantSats, _activeSats); i++)
                    _satSprites[i].gameObject.SetActive(i < wantSats);
                _activeSats = wantSats;
            }
            float baseAngle = time * _angularSpeed;
            for (int i = 0; i < _activeSats; i++)
            {
                float a = _satAngle0[i] + baseAngle;
                _satSprites[i].transform.localPosition = new Vector3(Mathf.Cos(a) * _satRadius[i], Mathf.Sin(a) * _satRadius[i], 0);
            }

            // ---- Debris
            int count = DisplayedDebris(state.debris);
            int tracked = Mathf.RoundToInt(count * (float)sim.Mods.trackedFraction);
            Color32 trackedColor = ViewColors.DebrisTracked;
            Color32 untrackedColor = ViewColors.DebrisUntracked;
            Vector3 origin = transform.position;
            for (int i = 0; i < count; i++)
            {
                float a = _debrisAngle0[i] + time * _debrisSpeed[i];
                float r = _debrisRadius[i];
                _particles[i].position = origin + new Vector3(Mathf.Cos(a) * r, Mathf.Sin(a) * r, 0);
                _particles[i].startColor = i < tracked ? trackedColor : untrackedColor;
                _particles[i].remainingLifetime = 1000f;
            }
            _debrisSystem.SetParticles(_particles, count);
        }
    }
}
