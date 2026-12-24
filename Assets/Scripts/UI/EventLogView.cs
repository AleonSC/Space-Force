using Orbital.Core;
using Orbital.Simulation;
using TMPro;
using UnityEngine;

namespace Orbital.UI
{
    /// <summary>
    /// Small feed of recent events in the corner of the screen. Collisions, dodges and expiries are coalesced per shell over a short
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

            _text = UIFactory.Text("Log", parent, 13, UIFactory.DimTextColor, TextAlignmentOptions.BottomLeft);
            UIFactory.Stretch(_text.rectTransform);
            _text.lineSpacing = 12;
            _text.textWrappingMode = TextWrappingModes.Normal;
            AddLine("Welcome, operator. Launch satellites to earn money - but watch the debris.");
            AddLine("<color=#8AA0C0>Tabs slide panels away. [H] hides them all.</color>");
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
                    case SimEventType.SatelliteDestroyed when Payloads.IsShip(e.payload):
                        AddLine(Stamp(e.time) + "<color=#FF5F5F>" + ShellName(e.shell) + ": debris destroyed a " + Payloads.Name(e.payload) + "</color>");
                        break;
                    case SimEventType.SatelliteDeorbited when Payloads.IsShip(e.payload):
                        AddLine(Stamp(e.time) + "<color=#9AABC4>" + ShellName(e.shell) + ": a " + Payloads.Name(e.payload) + " is worn out and burns up</color>");
                        break;
                    case SimEventType.OrbitInsertion when Payloads.IsShip(e.payload):
                        AddLine(Stamp(e.time) + "<color=#5CF0AE>" + ShellName(e.shell) + ": " + Payloads.Name(e.payload) + " at work</color>");
                        break;
                    case SimEventType.AutoLaunch when Payloads.IsShip(e.payload):
                        AddLine(Stamp(e.time) + "<color=#9AABC4>" + ShellName(e.shell) + ": replacing a " + Payloads.Name(e.payload) + " that is wearing out</color>");
                        break;
                    case SimEventType.SatelliteDestroyed: _satLost[e.shell]++; break;
                    case SimEventType.DebrisCollision:
                    case SimEventType.Breakup: _debrisHits[e.shell]++; break;
                    case SimEventType.Dodge: _dodges[e.shell]++; break;
                    case SimEventType.SatelliteExpired: _expired[e.shell]++; break;
                    case SimEventType.SatelliteDeorbited: _deorbited[e.shell]++; break;
                    case SimEventType.LaunchLost: _failedLaunches[e.shell]++; break;
                    case SimEventType.ShieldHit: _shieldSaves[e.shell]++; break;
                    case SimEventType.RunawayStarted:
                        AddLine(Stamp(e.time) + "<color=#FF5F5F><b>" + ShellName(e.shell) + " RUNAWAY!</b> Kessler cascade underway.</color>");
                        break;
                    case SimEventType.PressureCritical:
                        AddLine(Stamp(e.time) + "<color=#FFB36B><b>" + ShellName(e.shell) + " cascade pressure " + (int)(e.value * 100) +
                                "%.</b> Hold [C] to sweep, or ride it for the premium.</color>");
                        break;
                    case SimEventType.RunawayEnded:
                        AddLine(Stamp(e.time) + "<color=#5CF0AE>" + ShellName(e.shell) + " stabilised.</color>");
                        break;
                    case SimEventType.UpgradeBought:
                        AddLine(Stamp(e.time) + "<color=#4FD8FF>Bought " + _sim.Config.upgrades[(int)e.value].displayName + " Lv " + (int)e.value2 +
                                (UnlocksShip((int)e.value) && (int)e.value2 == 1 ? ": pick one above Launch, or press [L]" :
                                 _sim.Config.upgrades[(int)e.value].effect == UpgradeEffect.LaserWeapons ? ": your guns and Hunter Ships now fire lasers" : "") + "</color>");
                        break;
                    case SimEventType.ModuleFitted:
                        if (e.id == 0) // single fits show on their own row in the tracker
                            AddLine(Stamp(e.time) + "<color=#4FD8FF>Fitted " + LaunchMods.Name((LaunchMod)e.flags) + " to " + (int)e.value2 +
                                    ((int)e.value2 == 1 ? " satellite" : " satellites") + "</color>");
                        break;
                    case SimEventType.AsteroidCaptured:
                        AddLine(Stamp(e.time) + "<color=#E2CDA6>The asteroid is in orbit. Its ore is worth $" + NumberFormatter.Format(e.value) + ": [M] to mine it</color>");
                        break;
                    case SimEventType.AsteroidDeparted:
                        AddLine(Stamp(e.time) + "<color=#9AABC4>The asteroid " + (e.flags != 0 ? "has left, mined out" : "has left with its ore") + "</color>");
                        break;
                    case SimEventType.AsteroidSpotted:
                        AddLine(Stamp(e.time) + "<color=#FFD27A><b>" + Metres(e.value) + " asteroid on its way in</b>" +
                                (e.flags != 0 ? ", and it will pass close to the Earth!" : "") + " [M]</color>");
                        break;
                    case SimEventType.MiningStarted:
                        AddLine(Stamp(e.time) + "<color=#FFD27A>The mining ship has reached the asteroid</color>");
                        break;
                    case SimEventType.RecoveryLaunch:
                        AddLine(Stamp(e.time) + "<color=#FFD27A>Mining ship ordered: it lifts off when its launch window opens</color>");
                        break;
                    case SimEventType.AsteroidRecovered:
                        AddLine(Stamp(e.time) + "<color=#5CF0AE><b>The mining ship landed with its ore!</b> +$" + NumberFormatter.Format(e.value) + "</color>");
                        break;
                    case SimEventType.RecoveryMissed:
                        AddLine(Stamp(e.time) + "<color=#FF9C6B>Debris destroyed the mining ship. You can send another</color>");
                        break;
                    case SimEventType.MoonOpened:
                        AddLine(Stamp(e.time) + "<color=#FFD27A><b>The Moon is within reach.</b> [B] to build a base there</color>");
                        break;
                    case SimEventType.MoonCargoSent:
                        AddLine(Stamp(e.time) + "<color=#FFD27A>" + MoonBuilding((int)e.value2) + " ordered: it lifts off when its launch window opens</color>");
                        break;
                    case SimEventType.MoonReached:
                        AddLine(Stamp(e.time) + "<color=#9AABC4>" + MoonBuilding((int)e.value) + ": the cargo ship has reached the Moon</color>");
                        break;
                    case SimEventType.MoonLanding:
                        AddLine(Stamp(e.time) + "<color=#5CF0AE><b>Touchdown on the Moon!</b> " + MoonBuilding((int)e.value) + " Lv " + (int)e.value2 + "</color>");
                        break;
                    case SimEventType.MoonCargoLost:
                        AddLine(Stamp(e.time) + "<color=#FF5F5F>Debris destroyed the cargo ship with the " + MoonBuilding((int)e.value2) + ". You can send another</color>");
                        break;
                    case SimEventType.CleanupRevealed:
                        AddLine(Stamp(e.time) + "<color=#FFD27A><b>Debris is becoming a problem in " + ShellName(e.shell) +
                                ".</b> Cleanup upgrades unlocked.</color>");
                        break;
                    case SimEventType.OfflineProgress:
                        AddLine("<color=#FFD27A>Offline for " + FormatDuration(e.value) + ": earned $" + NumberFormatter.Format(e.value2) + "</color>");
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
                // As many of the latest lines as fit whole.
                var room = _text.rectTransform.rect;
                string s;
                int first = 0;
                do s = string.Join("\n", _lines, first, _lineCount - first);
                while (++first < _lineCount && _text.GetPreferredValues(s, room.width, 0).y > room.height);
                _text.text = s;
            }
        }

        private bool UnlocksShip(int upgrade)
        {
            var effect = _sim.Config.upgrades[upgrade].effect;
            return effect == UpgradeEffect.HunterShips || effect == UpgradeEffect.SweeperShips;
        }

        private string MoonBuilding(int index) => index >= 0 ? _sim.Config.moonBuildings[index].displayName : "Cargo";

        private static string Metres(double m) => m < 1000 ? (int)m + " m" : (m / 1000).ToString("0.0") + " km";

        private void FlushCoalesced()
        {
            for (int s = 0; s < _satLost.Length; s++)
            {
                int collisions = _satLost[s] + _debrisHits[s];
                if (collisions > 0)
                {
                    string line = Stamp(_sim.State.simTime) + "<color=#FF9C6B>" + ShellName(s) + ": " + collisions +
                                  (collisions == 1 ? " collision" : " collisions");
                    if (_satLost[s] > 0) line += ", " + _satLost[s] + (_satLost[s] == 1 ? " satellite lost" : " satellites lost");
                    AddLine(line + "</color>");
                }
                if (_dodges[s] > 0)
                    AddLine(Stamp(_sim.State.simTime) + "<color=#4FD8FF>" + ShellName(s) + ": dodged " + _dodges[s] + (_dodges[s] == 1 ? " collision" : " collisions") + "</color>");
                if (_expired[s] + _deorbited[s] > 0)
                {
                    string line = Stamp(_sim.State.simTime) + "<color=#9AABC4>" + ShellName(s) + ": " + (_expired[s] + _deorbited[s]) + " satellite(s) end of life";
                    if (_deorbited[s] > 0) line += " (" + _deorbited[s] + " deorbited cleanly)";
                    AddLine(line + "</color>");
                }
                if (_failedLaunches[s] > 0)
                    AddLine(Stamp(_sim.State.simTime) + "<color=#FF5F5F>" + ShellName(s) + ": " + (_failedLaunches[s] == 1
                        ? "launch destroyed by debris" : _failedLaunches[s] + " launches destroyed by debris") + "</color>");
                if (_shieldSaves[s] > 0)
                    AddLine(Stamp(_sim.State.simTime) + "<color=#4FD8FF>" + ShellName(s) + ": shields stopped " + _shieldSaves[s] +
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
            _lines[_lineCount++] = Wording.For(line);
            _dirty = true;
        }

        private string ShellName(int shell) => _sim.Config.shells[shell].name;

        private static string Stamp(double simTime)
        {
            int total = (int)simTime;
            return "<color=#6F84A6>" + (total / 60).ToString("00") + ":" + (total % 60).ToString("00") + "</color> ";
        }

        private static string FormatDuration(double seconds)
        {
            if (seconds >= 3600) return (seconds / 3600).ToString("0.#") + "h";
            if (seconds >= 60) return (seconds / 60).ToString("0") + "m";
            return seconds.ToString("0") + "s";
        }
    }
}
