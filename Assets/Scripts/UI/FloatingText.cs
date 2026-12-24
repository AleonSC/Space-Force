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
    /// one is lost, "+$250" for an asteroid, "-12 debris" while sweeping. Spends ("-$10") pop beside the money
    /// counter. A fixed pool: when it is full (a cascade at 8x), new popups are dropped rather than queued.
    /// </summary>
    public sealed class FloatingText
    {
        private const int PoolSize = 28;
        private const float Life = 1.5f, Rise = 70f;

        /// <summary>From the Moon the Earth is so small that they would all pile up in one place.</summary>
        private const float TooFar = 45f;

        private struct Popup
        {
            public TextMeshProUGUI text;
            public Vector2 start;
            public float born, scale, dir;
            public bool active;
        }

        private readonly RectTransform _world, _front; // over the scene but under the panels; over the panels
        private readonly GameController _controller;
        private readonly Popup[] _pool = new Popup[PoolSize];
        private long _cursor;
        private double _sweptPending;
        private float _sweepTimer;
        private int _lastSpend = -1;

        /// <summary>Screen point (pixels) spends pop from: beside the money counter. Set by the UI.</summary>
        public System.Func<Vector2> MoneyAnchor;
        /// <summary>Screen point sweep results pop from: above the Clean button. Set by the UI.</summary>
        public System.Func<Vector2> SweepAnchor;

        public FloatingText(RectTransform canvasRoot, GameController controller)
        {
            _controller = controller;
            _world = Layer("WorldPopups", canvasRoot);
            _world.SetAsFirstSibling();
            _front = Layer("Popups", canvasRoot);
            for (int i = 0; i < PoolSize; i++)
            {
                var t = UIFactory.Display("Popup", _front, 21, Color.white, TextAlignmentOptions.Center);
                var rt = t.rectTransform;
                rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
                rt.sizeDelta = new Vector2(260, 40);
                t.textWrappingMode = TextWrappingModes.NoWrap;
                t.gameObject.SetActive(false);
                _pool[i].text = t;
            }
            _cursor = controller.Sim.Events.Head;
        }

        private static RectTransform Layer(string name, RectTransform root)
        {
            var rt = UIFactory.Rect(name, root);
            UIFactory.Stretch(rt, 0, 0, 0, 0);
            rt.pivot = new Vector2(0.5f, 0.5f);
            return rt;
        }

        /// <summary>Pops text at a screen point (pixels), over the panels or under them. <paramref name="dir"/> scales the rise.</summary>
        public int SpawnScreen(Vector2 screen, string text, Color color, float scale = 1f, float dir = 1f, bool front = true)
        {
            int slot = -1;
            for (int i = 0; i < PoolSize; i++)
                if (!_pool[i].active) { slot = i; break; }
            if (slot < 0) return slot;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(front ? _front : _world, screen, null, out var local)) return -1;
            ref var p = ref _pool[slot];
            p.active = true;
            p.start = local;
            p.born = Time.unscaledTime;
            p.scale = scale;
            p.dir = dir;
            p.text.rectTransform.SetParent(front ? _front : _world, false);
            p.text.text = text;
            p.text.color = color;
            p.text.gameObject.SetActive(true);
            p.text.rectTransform.anchoredPosition = local;
            return slot;
        }

        /// <summary>Pops text over a point in the orbital frame (skipped when it is behind the camera).</summary>
        public void SpawnWorld(in SimEvent e, string text, Color color, float scale = 1f, float lift = 18f)
        {
            var cam = Camera.main;
            if (cam == null) return;
            Vector3 world = WorldSpace.ToUnity(new Vec3d(e.x, e.y, e.z));
            Vector3 sp = cam.WorldToScreenPoint(world);
            if (sp.z <= 0 || sp.z > TooFar) return;
            SpawnScreen(new Vector2(sp.x, sp.y + lift), text, color, scale, 1f, false);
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
                    if (i == _lastSpend) _lastSpend = -1;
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
                        if (Payloads.IsShip(e.payload)) SpawnWorld(e, Payloads.Tag(e.payload) + " READY", UIFactory.Green);
                        else if (sim.TryGetObject(e.id, out var sat))
                            SpawnWorld(e, "+$" + NumberFormatter.Format(PerSatellite(sim, e.shell, sat.family, sat.mods)) + "/s", UIFactory.Green);
                        break;
                    case SimEventType.SatelliteDestroyed:
                        if (Payloads.IsShip(e.payload)) SpawnWorld(e, Payloads.Tag(e.payload) + " LOST", UIFactory.Red, 1.1f);
                        else SpawnWorld(e, "-$" + NumberFormatter.Format(PerSatellite(sim, e.shell, (int)e.value2, e.flags)) + "/s", UIFactory.Red, 1.1f);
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
                        SpawnWorld(e, "SHIP LOST", UIFactory.Red, 1.1f);
                        break;
                    case SimEventType.GunMiss:
                        if (e.id2 == 0) SpawnWorld(e, "MISSED", UIFactory.Amber, 0.75f); // the player's own
                        break;
                    case SimEventType.ManualClean:
                        _sweptPending += e.value;
                        break;
                    case SimEventType.Launch:
                    case SimEventType.AutoLaunch:
                        if (MoneyAnchor != null && e.value2 > 0) Spend(e.value2);
                        break;
                    case SimEventType.RecoveryLaunch:
                    case SimEventType.ModuleFitted:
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

        /// <summary>A new spend replaces the last one: they all pop in the same place.</summary>
        private void Spend(double amount)
        {
            if (_lastSpend >= 0 && _pool[_lastSpend].active)
            {
                _pool[_lastSpend].active = false;
                _pool[_lastSpend].text.gameObject.SetActive(false);
            }
            _lastSpend = SpawnScreen(MoneyAnchor(), "-$" + NumberFormatter.Format(amount), UIFactory.Red, 0.85f, -0.25f);
        }

        /// <summary>What one satellite in the band earns per second right now (after the dirty-sky multiplier).</summary>
        private static double PerSatellite(SimulationService sim, int shell, int family, int mods) =>
            shell >= 0 && shell < sim.ShellCount
                ? sim.Config.shells[shell].incomePerSatellite * sim.IncomeMultiplier * sim.SustainabilityMultiplier * sim.GetIncomeFactor(shell, family, mods)
                : 0;
    }
}
