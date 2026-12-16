using Orbital.Core;
using Orbital.Simulation;
using TMPro;
using UnityEngine;

namespace Orbital.UI
{
    /// <summary>
    /// Small feed of recent events in the corner of the orbit view. Collisions, dodges and expiries are coalesced per shell over a short
    /// window ("LEO: 3 collisions, 1 satellite lost") so a cascade does not flood the log. Strings are only
    /// built when a line is added, never per frame.
    /// </summary>
    public sealed class EventLogView
    {
        private const int MaxLines = 6;
        private const float FlushInterval = 1.5f;

        private readonly SimulationService _sim;
        private readonly TextMeshProUGUI _text;
        private readonly string[] _lines = new string[MaxLines];
        private int _lineCount;
        private long _cursor;
        private float _flushTimer;
        private bool _dirty;

        // Per-shell pending counters for coalesced events.
        private readonly int[] _satLost, _debrisHits, _dodges, _expired, _deorbited, _failedLaunches, _shieldSaves;

        public EventLogView(RectTransform parent, SimulationService sim)
        {
            _sim = sim;
            int n = sim.ShellCount;
            _satLost = new int[n]; _debrisHits = new int[n]; _dodges = new int[n]; _expired = new int[n]; _deorbited = new int[n]; _failedLaunches = new int[n]; _shieldSaves = new int[n];
            _cursor = sim.Events.ClampCursor(0); // include events from startup (e.g. offline progress)

            _text = UIFactory.Text("Log", parent, 14, UIFactory.DimTextColor, TextAlignmentOptions.BottomLeft);
            UIFactory.Stretch(_text.rectTransform, 12, 8, 12, 8);
            _text.lineSpacing = 12;
            AddLine("Welcome, operator. Launch satellites to earn money - but watch the debris.");
        }

        public void Update(float dt)
        {
            var events = _sim.Events;
            _cursor = events.ClampCursor(_cursor);
            for (; _cursor < events.Head; _cursor++)
            {
                ref readonly var e = ref events.Get(_cursor);
                switch (e.type)
                {
                    case SimEventType.SatelliteDestroyed: _satLost[e.shell]++; break;
                    case SimEventType.DebrisCollision:
                    case SimEventType.Breakup: _debrisHits[e.shell]++; break;
                    case SimEventType.Dodge: _dodges[e.shell]++; break;
                    case SimEventType.SatelliteExpired: _expired[e.shell]++; break;
                    case SimEventType.SatelliteDeorbited: _deorbited[e.shell]++; break;
                    case SimEventType.LaunchLost: _failedLaunches[e.shell]++; break;
                    case SimEventType.ShieldHit: _shieldSaves[e.shell]++; break;
                    case SimEventType.RunawayStarted:
                        AddLine(Stamp(e.time) + "<color=#ff4a3a><b>" + ShellName(e.shell) + " RUNAWAY!</b> Kessler cascade underway.</color>");
                        break;
                    case SimEventType.PressureCritical:
                        AddLine(Stamp(e.time) + "<color=#ffb36b><b>" + ShellName(e.shell) + " cascade pressure " + (int)(e.value * 100) +
                                "%.</b> Hold [C] to sweep, or ride it for the premium.</color>");
                        break;
                    case SimEventType.RunawayEnded:
                        AddLine(Stamp(e.time) + "<color=#5cd97a>" + ShellName(e.shell) + " stabilised.</color>");
                        break;
                    case SimEventType.UpgradeBought:
                        AddLine(Stamp(e.time) + "<color=#7fd4ff>Bought " + _sim.Config.upgrades[(int)e.value].displayName + " Lv " + (int)e.value2 + "</color>");
                        break;
                    case SimEventType.AsteroidCaptured:
                        AddLine(Stamp(e.time) + "<color=#d9c7a8>Asteroid " + e.id + " captured in " + ShellName(e.shell) +
                                ", worth $" + NumberFormatter.Format(e.value) + ". [M] to plan a recovery</color>");
                        break;
                    case SimEventType.AsteroidDeparted:
                        AddLine(Stamp(e.time) + "<color=#a0a0a0>Asteroid " + e.id + " left Earth orbit</color>");
                        break;
                    case SimEventType.RecoveryLaunch:
                        AddLine(Stamp(e.time) + "<color=#ffd24a>Recovery ship launched for asteroid " + e.id2 + "</color>");
                        break;
                    case SimEventType.AsteroidRecovered:
                        AddLine(Stamp(e.time) + "<color=#5cd97a><b>Asteroid " + e.id + " recovered!</b> +$" + NumberFormatter.Format(e.value) +
                                (e.flags > 0 ? ", swept " + e.flags + " debris" : "") +
                                " (passed " + (int)(e.value2 * 6371) + " km away)</color>");
                        break;
                    case SimEventType.RecoveryMissed:
                        AddLine(Stamp(e.time) + "<color=#ff8a5a>Recovery ship missed asteroid " + e.id + " and deorbited</color>");
                        break;
                    case SimEventType.CleanupRevealed:
                        AddLine(Stamp(e.time) + "<color=#ffd24a><b>Debris is becoming a problem in " + ShellName(e.shell) +
                                ".</b> Cleanup upgrades unlocked.</color>");
                        break;
                    case SimEventType.OfflineProgress:
                        AddLine("<color=#ffd24a>Offline for " + FormatDuration(e.value) + ": earned $" + NumberFormatter.Format(e.value2) + "</color>");
                        break;
                }
            }

            _flushTimer += dt;
            if (_flushTimer >= FlushInterval)
            {
                _flushTimer = 0;
                FlushCoalesced();
            }

            if (_dirty)
            {
                _dirty = false;
                _text.text = string.Join("\n", _lines, 0, _lineCount);
            }
        }

        private void FlushCoalesced()
        {
            for (int s = 0; s < _satLost.Length; s++)
            {
                int collisions = _satLost[s] + _debrisHits[s];
                if (collisions > 0)
                {
                    string line = Stamp(_sim.State.simTime) + "<color=#ff8a5a>" + ShellName(s) + ": " + collisions +
                                  (collisions == 1 ? " collision" : " collisions");
                    if (_satLost[s] > 0) line += ", " + _satLost[s] + (_satLost[s] == 1 ? " satellite lost" : " satellites lost");
                    AddLine(line + "</color>");
                }
                if (_dodges[s] > 0)
                    AddLine(Stamp(_sim.State.simTime) + "<color=#7fd4ff>" + ShellName(s) + ": dodged " + _dodges[s] + " conjunction(s)</color>");
                if (_expired[s] + _deorbited[s] > 0)
                {
                    string line = Stamp(_sim.State.simTime) + "<color=#a0a0a0>" + ShellName(s) + ": " + (_expired[s] + _deorbited[s]) + " satellite(s) end of life";
                    if (_deorbited[s] > 0) line += " (" + _deorbited[s] + " deorbited cleanly)";
                    AddLine(line + "</color>");
                }
                if (_failedLaunches[s] > 0)
                    AddLine(Stamp(_sim.State.simTime) + "<color=#ff4a3a>" + ShellName(s) + ": " + (_failedLaunches[s] == 1
                        ? "launch destroyed by debris" : _failedLaunches[s] + " launches destroyed by debris") + "</color>");
                if (_shieldSaves[s] > 0)
                    AddLine(Stamp(_sim.State.simTime) + "<color=#7fd4ff>" + ShellName(s) + ": shields stopped " + _shieldSaves[s] +
                        (_shieldSaves[s] == 1 ? " hit" : " hits") + "</color>");
                _satLost[s] = _debrisHits[s] = _dodges[s] = _expired[s] = _deorbited[s] = _failedLaunches[s] = _shieldSaves[s] = 0;
            }
        }

        private void AddLine(string line)
        {
            if (_lineCount == MaxLines)
            {
                System.Array.Copy(_lines, 1, _lines, 0, MaxLines - 1);
                _lineCount--;
            }
            _lines[_lineCount++] = line;
            _dirty = true;
        }

        private string ShellName(int shell) => _sim.Config.shells[shell].name;

        private static string Stamp(double simTime)
        {
            int total = (int)simTime;
            return "<color=#6a7690>" + (total / 60).ToString("00") + ":" + (total % 60).ToString("00") + "</color> ";
        }

        private static string FormatDuration(double seconds)
        {
            if (seconds >= 3600) return (seconds / 3600).ToString("0.#") + "h";
            if (seconds >= 60) return (seconds / 60).ToString("0") + "m";
            return seconds.ToString("0") + "s";
        }
    }
}
