using UnityEngine;

namespace Orbital.View
{
    /// <summary>
    /// Debris removal made visible: ground-laser beams from Earth's limb to individual debris pieces, ending
    /// in ablation sparks. Fired in a volley on manual Clean, and continuously (rate scaled by removal/sec)
    /// in shells with cleanup tech. Pooled LineRenderers; no allocations.
    /// </summary>
    public sealed class CleanupBeams : MonoBehaviour
    {
        private const int PoolSize = 16;
        private const float BeamDuration = 0.35f;

        private struct Beam
        {
            public LineRenderer line;
            public float age;
            public bool active;
        }

        private ShellView[] _shells;
        private ParticleFx _fx;
        private PhysicsBodies _bodies;
        private readonly Beam[] _beams = new Beam[PoolSize];
        private float[] _autoTimer;
        private System.Func<int, double> _cleanupRate;
        private readonly System.Random _rng = new System.Random(23);
        private static readonly Color BeamColor = new Color(0.45f, 1f, 0.85f);

        public static CleanupBeams Create(Transform parent, ShellView[] shells, ParticleFx fx, PhysicsBodies bodies, System.Func<int, double> cleanupRate)
        {
            var go = new GameObject("CleanupBeams");
            go.transform.SetParent(parent, false);
            var view = go.AddComponent<CleanupBeams>();
            view._shells = shells;
            view._fx = fx;
            view._bodies = bodies;
            view._cleanupRate = cleanupRate;
            view._autoTimer = new float[shells.Length];
            for (int i = 0; i < PoolSize; i++)
            {
                var lgo = new GameObject("Beam");
                lgo.transform.SetParent(go.transform, false);
                var lr = lgo.AddComponent<LineRenderer>();
                lr.useWorldSpace = true;
                lr.positionCount = 2;
                lr.sharedMaterial = ProceduralSprites.SpriteMaterial;
                lr.sortingOrder = 8;
                lr.numCapVertices = 2;
                lgo.SetActive(false);
                view._beams[i].line = lr;
            }
            return view;
        }

        /// <summary>Manual Clean: a volley of beams into the shell.</summary>
        public void Volley(int shell)
        {
            for (int i = 0; i < 5; i++) Fire(shell);
        }

        private void Fire(int shell)
        {
            var view = _shells[shell];
            int slot = -1;
            for (int i = 0; i < PoolSize; i++)
                if (!_beams[i].active) { slot = i; break; }
            if (slot < 0) return;

            Vector2 target, vel;
            // A third of the shots go after a derelict (spent stage / dead satellite): the hit knocks it
            // out of orbit and it visibly falls and burns up.
            if (_rng.NextDouble() < 0.33 && _bodies.TryDeorbitDerelict(shell, out target))
                vel = OrbitalMechanics.CircularVelocity(target) * 0.5f;
            else if (view.VisibleDebris > 0)
                view.DebrisState(_rng.Next(view.VisibleDebris), out target, out vel);
            else return;
            // Emitter on the limb under the target, so beams rise from the ground station below it.
            float a = Mathf.Atan2(target.y, target.x) + (float)(_rng.NextDouble() - 0.5) * 0.4f;
            Vector2 origin = OrbitalMechanics.Polar(a, OrbitalMechanics.EarthRadius * 1.01f);

            ref var b = ref _beams[slot];
            b.active = true;
            b.age = 0;
            b.line.SetPosition(0, origin);
            b.line.SetPosition(1, target);
            b.line.gameObject.SetActive(true);
            _fx.Sparks(target, vel * 0.5f, 6, 0.35f, BeamColor);
            _fx.Flash(target, BeamColor, 0.18f, 0.25f);
        }

        private void Update()
        {
            float dt = Time.unscaledDeltaTime;
            for (int s = 0; s < _shells.Length; s++)
            {
                double rate = _cleanupRate(s);
                if (rate <= 0) continue;
                // One beam per ~2 debris removed, capped so heavy cleanup still reads as individual shots.
                float interval = Mathf.Max(0.15f, 2f / (float)rate);
                _autoTimer[s] += dt;
                if (_autoTimer[s] >= interval)
                {
                    _autoTimer[s] = 0;
                    Fire(s);
                }
            }

            for (int i = 0; i < PoolSize; i++)
            {
                ref var b = ref _beams[i];
                if (!b.active) continue;
                b.age += dt;
                float t = b.age / BeamDuration;
                if (t >= 1f)
                {
                    b.active = false;
                    b.line.gameObject.SetActive(false);
                    continue;
                }
                var c = BeamColor;
                c.a = 1f - t;
                b.line.startColor = new Color(c.r, c.g, c.b, c.a * 0.3f);
                b.line.endColor = c;
                b.line.widthMultiplier = Mathf.Lerp(0.035f, 0.005f, t);
            }
        }
    }
}
