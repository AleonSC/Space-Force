using Orbital.Core;
using Orbital.Physics;
using Orbital.Simulation;
using Orbital.View;
using TMPro;
using UnityEngine;

namespace Orbital.UI
{
    /// <summary>
    /// Numbers that pop up where things happen and drift up: "+$1/s" when a satellite starts earning, "-$1/s" when
    /// one is lost, "+$250" for an asteroid, "-12 debris" while sweeping. Spends ("-$10") pop under the money
    /// counter. A fixed pool: when it is full (a cascade at 8x), new popups are dropped rather than queued.
    /// </summary>
    public sealed class FloatingText
    {
        private const int PoolSize = 28;
        private const float Life = 1.5f, Rise = 70f;

        private struct Popup
        {
            public TextMeshProUGUI text;
            public Vector2 start;
            public float born, scale, dir;
            public bool active;
        }

        private readonly RectTransform _root;
        private readonly GameController _controller;
        private readonly Popup[] _pool = new Popup[PoolSize];
        private long _cursor;
        private double _sweptPending;
        private float _sweepTimer;

        /// <summary>Screen point (pixels) spends pop from: just under the money counter. Set by the UI.</summary>
        public System.Func<Vector2> MoneyAnchor;
        /// <summary>Screen point sweep results pop from: above the Clean button. Set by the UI.</summary>
        public System.Func<Vector2> SweepAnchor;

        public FloatingText(RectTransform canvasRoot, GameController controller)
        {
            _controller = controller;
            _root = UIFactory.Rect("FloatingText", canvasRoot);
            UIFactory.Stretch(_root, 0, 0, 0, 0);
            _root.pivot = new Vector2(0.5f, 0.5f);
            for (int i = 0; i < PoolSize; i++)
            {
                var t = UIFactory.Text("Popup", _root, 20, Color.white, TextAlignmentOptions.Center);
                var rt = t.rectTransform;
                rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
                rt.sizeDelta = new Vector2(260, 40);
#if UNITY_6000_0_OR_NEWER
                t.textWrappingMode = TextWrappingModes.NoWrap;
#else
                t.enableWordWrapping = false;
#endif
                t.outlineWidth = 0.18f;
                t.outlineColor = new Color32(0, 0, 0, 200);
                t.gameObject.SetActive(false);
                _pool[i].text = t;
            }
            _cursor = controller.Sim.Events.Head;
        }

        /// <summary>Pops text at a screen point (pixels).</summary>
        public void SpawnScreen(Vector2 screen, string text, Color color, float scale = 1f, bool sink = false)
        {
            int slot = -1;
            for (int i = 0; i < PoolSize; i++)
                if (!_pool[i].active) { slot = i; break; }
            if (slot < 0) return;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(_root, screen, null, out var local)) return;
            ref var p = ref _pool[slot];
            p.active = true;
            p.start = local;
            p.born = Time.unscaledTime;
            p.scale = scale;
            p.dir = sink ? -0.5f : 1f;
            p.text.text = text;
            p.text.color = color;
            p.text.gameObject.SetActive(true);
            p.text.rectTransform.anchoredPosition = local;
        }

        /// <summary>Pops text over a point in the orbital frame (skipped when it is behind the camera).</summary>
        public void SpawnWorld(in SimEvent e, string text, Color color, float scale = 1f, float lift = 18f)
        {
            var cam = Camera.main;
            if (cam == null) return;
            Vector3 world = WorldSpace.ToUnity(new Vec3d(e.x, e.y, e.z));
            Vector3 sp = cam.WorldToScreenPoint(world);
            if (sp.z <= 0) return;
            SpawnScreen(new Vector2(sp.x, sp.y + lift), text, color, scale);
        }

        public void Update(float dt)
        {
            ReadEvents();

            // Sweep results are batched: one "-N debris" every half second while sweeping.
            _sweepTimer += dt;
            if (_sweepTimer >= 0.5f)
            {
                _sweepTimer = 0f;
                if (_sweptPending >= 1 && SweepAnchor != null)
                    SpawnScreen(SweepAnchor(), "-" + NumberFormatter.Format(System.Math.Floor(_sweptPending)) + " debris", UIFactory.Green, 0.9f);
                _sweptPending = 0;
            }

            float now = Time.unscaledTime;
            for (int i = 0; i < PoolSize; i++)
            {
                ref var p = ref _pool[i];
                if (!p.active) continue;
                float t = (now - p.born) / Life;
                if (t >= 1f)
                {
                    p.active = false;
                    p.text.gameObject.SetActive(false);
                    continue;
                }
                float rise = 1f - (1f - t) * (1f - t);
                var rt = p.text.rectTransform;
                rt.anchoredPosition = p.start + new Vector2(0, Rise * rise * p.dir);
                float pop = t < 0.12f ? Mathf.Lerp(1.5f, 1f, t / 0.12f) : 1f; // punch in
                rt.localScale = Vector3.one * (p.scale * pop);
                var c = p.text.color;
                c.a = t < 0.6f ? 1f : 1f - (t - 0.6f) / 0.4f;
                p.text.color = c;
            }
        }

        private void ReadEvents()
        {
            var sim = _controller.Sim;
            var events = sim.Events;
            _cursor = events.ClampCursor(_cursor);
            for (; _cursor < events.Head; _cursor++)
            {
                ref readonly var e = ref events.Get(_cursor);
                switch (e.type)
                {
                    case SimEventType.OrbitInsertion:
                        SpawnWorld(e, "+$" + NumberFormatter.Format(PerSatellite(sim, e.shell)) + "/s", UIFactory.Green);
                        break;
                    case SimEventType.SatelliteDestroyed:
                        SpawnWorld(e, "-$" + NumberFormatter.Format(PerSatellite(sim, e.shell)) + "/s", UIFactory.Red, 1.1f);
                        break;
                    case SimEventType.LaunchLost:
                        SpawnWorld(e, "LAUNCH LOST", UIFactory.Red, 1.1f);
                        break;
                    case SimEventType.ShieldHit:
                        SpawnWorld(e, "BLOCKED", UIFactory.Cyan, 0.75f);
                        break;
                    case SimEventType.AsteroidRecovered:
                        SpawnWorld(e, "<b>+$" + NumberFormatter.Format(e.value) + "</b>", UIFactory.Gold, 1.6f);
                        break;
                    case SimEventType.RecoveryMissed:
                        SpawnWorld(e, "MISSED", UIFactory.Red);
                        break;
                    case SimEventType.ManualClean:
                        // Sweeps carry no position; an asteroid's clean-up pass does.
                        if (e.x == 0 && e.y == 0 && e.z == 0) _sweptPending += e.value;
                        else if (e.value >= 1)
                            SpawnWorld(e, "-" + NumberFormatter.Format(System.Math.Floor(e.value)) + " debris", UIFactory.Green, 0.9f, -22f);
                        break;
                    case SimEventType.Launch:
                    case SimEventType.AutoLaunch:
                        if (MoneyAnchor != null && e.value2 > 0) Spend(e.value2);
                        break;
                    case SimEventType.RecoveryLaunch:
                        if (MoneyAnchor != null && e.value > 0) Spend(e.value);
                        break;
                    case SimEventType.UpgradeBought:
                    {
                        int index = (int)e.value, level = (int)e.value2;
                        if (MoneyAnchor != null && index >= 0 && index < sim.Config.upgrades.Length)
                            Spend(sim.Config.upgrades[index].CostForLevel(level - 1));
                        break;
                    }
                }
            }
        }

        private void Spend(double amount) =>
            SpawnScreen(MoneyAnchor(), "-$" + NumberFormatter.Format(amount), UIFactory.Red, 0.85f, true);

        /// <summary>What one satellite in the band earns per second right now (after the dirty-sky multiplier).</summary>
        private static double PerSatellite(SimulationService sim, int shell) =>
            shell >= 0 && shell < sim.ShellCount
                ? sim.Config.shells[shell].incomePerSatellite * sim.Mods.incomeMultiplier * sim.SustainabilityMultiplier
                : 0;
    }
}
