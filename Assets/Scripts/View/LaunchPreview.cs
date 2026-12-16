using Orbital.Core;
using UnityEngine;

namespace Orbital.View
{
    /// <summary>
    /// Hold-to-preview trajectory for the next launch into the selected shell (shown while the player holds the
    /// Launch button or Space). It draws exactly the flight <see cref="LaunchView"/> will take: the powered ascent,
    /// the transfer coast to the target ring, where the first stage separates and the orbit it is left on, where
    /// the fairing is jettisoned, and the insertion point. Its colour shows the launch failure risk (green to red).
    /// </summary>
    public sealed class LaunchPreview : MonoBehaviour
    {
        private const int AscentPoints = 24;
        private const int MaxPathPoints = 256;
        private const int MaxStagePoints = 200;
        private const float Step = 1f / 60f;
        private const float FadeSpeed = 6f;

        private GameController _controller;
        private LaunchView _launches;
        private LineRenderer _path, _stageOrbit;
        private SpriteRenderer _stageMarker, _fairingMarker, _insertMarker;
        private readonly Vector3[] _pathBuf = new Vector3[MaxPathPoints];
        private readonly Vector3[] _stageBuf = new Vector3[MaxStagePoints];
        private float _alpha;

        private static readonly Color Safe = new Color(0.35f, 0.95f, 0.55f);
        private static readonly Color Caution = new Color(1f, 0.85f, 0.3f);
        private static readonly Color Danger = new Color(1f, 0.3f, 0.25f);
        private static readonly Color StageColor = new Color(1f, 0.65f, 0.3f);

        public static LaunchPreview Create(Transform parent, GameController controller, LaunchView launches)
        {
            var go = new GameObject("LaunchPreview");
            go.transform.SetParent(parent, false);
            var view = go.AddComponent<LaunchPreview>();
            view._controller = controller;
            view._launches = launches;
            view._path = view.Line("Path", 0.03f);
            view._stageOrbit = view.Line("Stage1Orbit", 0.018f);
            view._stageMarker = view.Marker("StagingPoint", 0.11f);
            view._fairingMarker = view.Marker("FairingPoint", 0.08f);
            view._insertMarker = view.Marker("InsertionPoint", 0.16f);
            view.SetVisible(false);
            return view;
        }

        private LineRenderer Line(string name, float width)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            var lr = go.AddComponent<LineRenderer>();
            lr.useWorldSpace = false;
            lr.widthMultiplier = width;
            lr.sharedMaterial = ProceduralSprites.SpriteMaterial;
            lr.sortingOrder = OrbitRenderer.RingSortingOrder + 10; // a HUD overlay: above the rings, below objects
            lr.numCapVertices = 2;
            lr.positionCount = 0;
            return lr;
        }

        private SpriteRenderer Marker(string name, float size)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            go.transform.localScale = Vector3.one * size;
            var sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = ProceduralSprites.Circle;
            sr.sortingOrder = OrbitRenderer.RingSortingOrder + 11;
            return sr;
        }

        private void SetVisible(bool on)
        {
            if (_path.enabled == on) return;
            _path.enabled = _stageOrbit.enabled = on;
            _stageMarker.enabled = _fairingMarker.enabled = _insertMarker.enabled = on;
        }

        private void LateUpdate()
        {
            var sim = _controller.Sim;
            if (sim == null) return;
            float target = _controller.LaunchPreviewHeld ? 1f : 0f;
            _alpha = Mathf.MoveTowards(_alpha, target, FadeSpeed * Time.unscaledDeltaTime);
            SetVisible(_alpha > 0f);
            if (_alpha <= 0f) return;

            int shell = sim.State.selectedShell;
            var plan = _launches.GetPlan(shell);
            float risk = (float)sim.GetLaunchFailureChance(shell);
            float max = Mathf.Max(0.01f, (float)sim.Config.launchFailureMax);
            float t = Mathf.Clamp01(risk / max);
            Color c = t < 0.5f ? Color.Lerp(Safe, Caution, t * 2f) : Color.Lerp(Caution, Danger, (t - 0.5f) * 2f);
            // Pulse faster the riskier the launch.
            float pulse = 0.75f + 0.25f * Mathf.Sin(Time.unscaledTime * Mathf.Lerp(3f, 12f, t));

            BuildPath(plan, out Vector2 fairingPos, out Vector2 insertion);
            // A reusable booster flies home: no first-stage orbit to show.
            if (sim.HasLaunchMod(LaunchMod.ReusableBooster)) _stageOrbit.positionCount = 0;
            else BuildStageOrbit(plan);

            Color pathColor = new Color(c.r, c.g, c.b, 0.85f * _alpha * pulse);
            _path.startColor = new Color(c.r, c.g, c.b, 0.25f * _alpha);
            _path.endColor = pathColor;
            _stageOrbit.startColor = new Color(StageColor.r, StageColor.g, StageColor.b, 0.45f * _alpha);
            _stageOrbit.endColor = new Color(StageColor.r, StageColor.g, StageColor.b, 0.08f * _alpha);

            _stageMarker.transform.localPosition = plan.p3;
            _stageMarker.color = new Color(StageColor.r, StageColor.g, StageColor.b, 0.9f * _alpha);
            _fairingMarker.transform.localPosition = fairingPos;
            _fairingMarker.color = new Color(0.9f, 0.9f, 0.95f, 0.8f * _alpha);
            _insertMarker.transform.localPosition = insertion;
            _insertMarker.color = pathColor;
            _insertMarker.transform.localScale = Vector3.one * (0.14f + 0.05f * pulse);
        }

        /// <summary>Ascent arc + transfer coast up to apogee, integrated exactly as the rocket flies it.</summary>
        private void BuildPath(in LaunchView.Plan plan, out Vector2 fairingPos, out Vector2 insertion)
        {
            int n = 0;
            for (int i = 0; i < AscentPoints; i++)
                _pathBuf[n++] = LaunchView.AscentPoint(plan, i / (float)AscentPoints);

            Vector2 pos = plan.p3, vel = plan.burnoutVelocity;
            fairingPos = pos;
            _pathBuf[n++] = pos;
            int steps = Mathf.CeilToInt(plan.transferTime / Step);
            int stride = Mathf.Max(1, Mathf.CeilToInt(steps / (float)(MaxPathPoints - AscentPoints - 2)));
            float time = 0f;
            bool fairingSet = false;
            for (int i = 1; i <= steps; i++)
            {
                LaunchView.CoastStep(ref pos, ref vel, Step);
                time += Step;
                if (!fairingSet && time >= plan.fairingJettisonTime) { fairingPos = pos; fairingSet = true; }
                if ((i % stride == 0 || i == steps) && n < MaxPathPoints) _pathBuf[n++] = pos;
            }
            insertion = pos;
            _path.positionCount = n;
            for (int i = 0; i < n; i++) _path.SetPosition(i, _pathBuf[i]);
        }

        /// <summary>Where the separated first stage goes: one orbit (or until it reenters).</summary>
        private void BuildStageOrbit(in LaunchView.Plan plan)
        {
            Vector2 pos = plan.p3, vel = plan.burnoutVelocity - plan.burnoutVelocity.normalized * LaunchView.StagePush;
            float a = 1f / (2f / pos.magnitude - vel.sqrMagnitude / OrbitalMechanics.Mu);
            float period = a > 0 ? 2f * Mathf.PI * Mathf.Sqrt(a * a * a / OrbitalMechanics.Mu) : 20f;
            int steps = Mathf.CeilToInt(Mathf.Min(period, 30f) / Step);
            int stride = Mathf.Max(1, Mathf.CeilToInt(steps / (float)(MaxStagePoints - 1)));
            int n = 0;
            _stageBuf[n++] = pos;
            for (int i = 1; i <= steps && n < MaxStagePoints; i++)
            {
                LaunchView.CoastStep(ref pos, ref vel, Step);
                vel *= 1f - PhysicsBodies.DragAt(pos.magnitude) * Step;
                if (i % stride == 0) _stageBuf[n++] = pos;
                if (pos.magnitude < OrbitalMechanics.AtmosphereRadius) break;
            }
            _stageOrbit.positionCount = n;
            for (int i = 0; i < n; i++) _stageOrbit.SetPosition(i, _stageBuf[i]);
        }
    }
}
