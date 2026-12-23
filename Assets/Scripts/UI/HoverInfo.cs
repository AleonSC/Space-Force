using System.Text;
using Orbital.Core;
using Orbital.Physics;
using Orbital.View;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Orbital.UI
{
    /// <summary>
    /// Hover the mouse over anything in space (satellites, stages, fairings, fragments, rockets, asteroids) to get
    /// a small box saying what it is, with its band, altitude, speed and orbit. Picking is done in screen space:
    /// every object is projected and the nearest one within a few pixels of the cursor wins (objects behind the
    /// Earth are skipped). A bracket closes in on the hovered object.
    /// </summary>
    public sealed class HoverInfo : MonoBehaviour
    {
        /// <summary>Pick radius in reference (1080p) pixels.</summary>
        private const float PickRadius = 14f;
        private const float BoxWidth = 312f, TextLeft = 48f, PadRight = 12f, PadY = 12f;
        private const float RefreshInterval = 0.1f;

        private enum TargetType { None, Object, Ascent, Booster, Asteroid }

        private GameController _controller;
        private System.Func<bool> _blocked;
        private RectTransform _box, _marker;
        private TextMeshProUGUI _text;
        private Image _icon;
        private readonly StringBuilder _sb = new StringBuilder(256);
        private TargetType _type, _shownType;
        private int _index, _shownId = -1;
        private Vector3 _targetPos, _targetVel;
        private float _refresh, _lock;

        public static HoverInfo Create(RectTransform root, GameController controller, System.Func<bool> blocked)
        {
            var go = new GameObject("HoverInfo", typeof(RectTransform));
            go.transform.SetParent(root, false);
            var h = go.AddComponent<HoverInfo>();
            h._controller = controller;
            h._blocked = blocked;
            h.Build((RectTransform)go.transform);
            return h;
        }

        private void Build(RectTransform rt)
        {
            UIFactory.Stretch(rt, 0, 0, 0, 0);

            _marker = UIFactory.Panel("Marker", rt, UIFactory.Cyan, UITheme.Bracket).rectTransform;
            UIFactory.Pin(_marker, new Vector2(0.5f, 0.5f), 0, 0, 24, 24);

            var glass = UIFactory.Glass("Box", rt, UITheme.Cut.Large, false);
            _box = UIFactory.Pin(glass.rectTransform, Vector2.zero, 0, 0, BoxWidth, 60);
            _icon = UIFactory.Glyph("Icon", _box, Icon.Satellite, UIFactory.Cyan);
            UIFactory.Place(_icon.rectTransform, 14, 13, 24, 24);
            _text = UIFactory.Text("Text", _box, 14.5f, UIFactory.TextColor);
            UIFactory.Stretch(_text.rectTransform, TextLeft, PadY, PadRight, PadY);

            Show(false);
        }

        private void Show(bool on)
        {
            if (_box.gameObject.activeSelf != on) _box.gameObject.SetActive(on);
            if (_marker.gameObject.activeSelf != on) _marker.gameObject.SetActive(on);
        }

        private void LateUpdate()
        {
            Vector2 mouse = GameInput.MousePosition;
            bool overUi = EventSystem.current != null && EventSystem.current.IsPointerOverGameObject();
            var cam = Camera.main;
            if (cam == null || _blocked() || overUi || !Pick(cam, mouse))
            {
                _type = TargetType.None;
                Show(false);
                return;
            }

            float uiScale = ((RectTransform)transform).lossyScale.x;
            Vector3 screen = cam.WorldToScreenPoint(_targetPos);
            _marker.position = new Vector3(screen.x, screen.y, 0);

            // Refresh the text at 10 Hz, or at once when the target changes.
            _refresh -= Time.unscaledDeltaTime;
            int id = TargetId();
            // The bracket closes in on a new target.
            _lock = id != _shownId || _type != _shownType || !_marker.gameObject.activeSelf ? 1f : Mathf.MoveTowards(_lock, 0f, Time.unscaledDeltaTime * 6f);
            _marker.sizeDelta = Vector2.one * (24f + 26f * _lock * _lock);
            if (_refresh <= 0 || id != _shownId || _type != _shownType)
            {
                _refresh = RefreshInterval;
                _shownId = id;
                _shownType = _type;
                _text.text = Describe();
                _icon.sprite = UIIcons.Get(IconFor(out Color tint));
                _icon.color = tint;
                float h = _text.GetPreferredValues(_text.text, BoxWidth - TextLeft - PadRight, 0).y + PadY * 2;
                _box.sizeDelta = new Vector2(BoxWidth, h);
            }
            Show(true);

            // Box beside the cursor, flipped to stay on screen.
            Vector2 size = _box.sizeDelta * uiScale;
            float gap = 18f * uiScale;
            bool left = mouse.x + gap + size.x > Screen.width;
            bool down = mouse.y + gap + size.y > Screen.height;
            _box.pivot = new Vector2(left ? 1 : 0, down ? 1 : 0);
            _box.position = new Vector3(mouse.x + (left ? -gap : gap), mouse.y + (down ? -gap : gap), 0);
        }

        private int TargetId()
        {
            switch (_type)
            {
                case TargetType.Object: return _controller.Sim.State.objects[_index].id;
                case TargetType.Ascent: return _controller.Sim.State.launches[_index].id;
                case TargetType.Booster: return _controller.Sim.State.homebound[_index].flight.id;
                default: return _index;
            }
        }

        // ------------------------------------------------------------------ picking

        private bool Pick(Camera cam, Vector2 mouse)
        {
            float best = PickRadius * Screen.height / 1080f;
            best *= best;
            _type = TargetType.None;
            Vector3 camPos = cam.transform.position;
            var sim = _controller.Sim;
            var state = sim.State;
            var k = sim.Physics;
            double t = _controller.RenderTime;

            var list = state.objects;
            for (int i = 0; i < list.Count; i++)
            {
                list[i].orbit.StateAt(t, k, out Vec3d pd, out Vec3d vd);
                Vector3 p = WorldSpace.ToUnity(pd);
                if (Consider(cam, camPos, mouse, p, ref best)) Set(TargetType.Object, i, p, WorldSpace.ToUnity(vd));
            }

            var launches = state.launches;
            for (int i = 0; i < launches.Count; i++)
            {
                var l = launches[i];
                if (l.phase == 0 && t >= l.t0)
                {
                    Vector3 p = Trajectory.Ascent(sim, l, t, out Vector3 dir);
                    if (Consider(cam, camPos, mouse, p, ref best)) Set(TargetType.Ascent, i, p, dir);
                }
            }
            for (int i = 0; i < state.homebound.Count; i++)
            {
                var b = state.homebound[i];
                if (t < b.flight.ascentEnd || t >= b.landTime) continue;
                sim.BoosterAt(b.flight, t, out Vec3d pd, out Vec3d vd, out _, out _);
                Vector3 p = WorldSpace.ToUnity(pd);
                if (Consider(cam, camPos, mouse, p, ref best)) Set(TargetType.Booster, i, p, WorldSpace.ToUnity(vd));
            }

            var rocks = AsteroidView.Current;
            if (rocks != null)
                for (int i = 0; i < rocks.Capacity; i++)
                    if (rocks.TryGet(i, out Vector3 p, out Vector3 v, out _, out _) && Consider(cam, camPos, mouse, p, ref best))
                        Set(TargetType.Asteroid, i, p, v);

            return _type != TargetType.None;
        }

        private void Set(TargetType type, int index, Vector3 pos, Vector3 vel)
        {
            _type = type;
            _index = index;
            _targetPos = pos;
            _targetVel = vel;
        }

        /// <summary>True if p is on screen, in front of the Earth, and closer to the cursor than the best so far.</summary>
        private static bool Consider(Camera cam, Vector3 camPos, Vector2 mouse, Vector3 p, ref float bestSqr)
        {
            Vector3 s = cam.WorldToScreenPoint(p);
            if (s.z <= 0) return false;
            float dx = s.x - mouse.x, dy = s.y - mouse.y;
            float d2 = dx * dx + dy * dy;
            if (d2 >= bestSqr) return false;
            if (BehindEarth(camPos, p)) return false;
            bestSqr = d2;
            return true;
        }

        /// <summary>Does the line of sight from the camera to p pass through the Earth (radius 1)?</summary>
        private static bool BehindEarth(Vector3 c, Vector3 p)
        {
            Vector3 d = p - c;
            float t = Mathf.Clamp01(-Vector3.Dot(c, d) / Mathf.Max(d.sqrMagnitude, 1e-9f));
            return t < 1f && (c + d * t).sqrMagnitude < 0.98f;
        }

        // ------------------------------------------------------------------ text

        private string Describe()
        {
            var sim = _controller.Sim;
            var cfg = _controller.Config;
            _sb.Length = 0;
            switch (_type)
            {
                case TargetType.Object:
                {
                    var o = sim.State.objects[_index];
                    _sb.Append("<b>").Append(KindName(o.kind)).Append("</b>  <color=#8AA0C0>#").Append(o.id).Append("</color>\n");
                    if (o.kind == ObjectKind.Rocket && MiningStep(o) is string step) _sb.Append(step).Append('\n');
                    else if (o.kind == ObjectKind.Rocket)
                        _sb.Append("Heading to ").Append(cfg.shells[Mathf.Clamp(LaunchShell(o), 0, cfg.shells.Length - 1)].name).Append(" (transfer coast)\n");
                    AppendPositionLine(BandName(_targetPos.magnitude));
                    _sb.Append("Orbit ").Append(Km(o.orbit.Periapsis)).Append(" × ").Append(Km(o.orbit.Apoapsis))
                        .Append(" km, incl ").Append((o.orbit.i * Mathf.Rad2Deg).ToString("0.0")).Append("°\n");
                    if (o.kind == ObjectKind.Fragment) _sb.Append("Size ").Append(o.size.ToString("0.0")).Append(" m · ");
                    _sb.Append("Mass ").Append(o.mass.ToString("0")).Append(" kg");
                    if (o.kind == ObjectKind.Satellite)
                    {
                        _sb.Append("\nLife left ").Append(Duration(sim.GetLifeLeft(o)));
                        for (int m = 0; m < LaunchMods.Count; m++)
                            if (LaunchMods.Has(o.mods, LaunchMods.At(m)))
                            {
                                _sb.Append(" · ").Append(LaunchMods.Name(LaunchMods.At(m)));
                                if (LaunchMods.At(m) == LaunchMod.Shield && !o.ShieldOn) _sb.Append(" (off)");
                            }
                    }
                    if (o.IsDebris) _sb.Append("\n<color=#FF8A7A>Debris: a collision hazard</color>");
                    break;
                }
                case TargetType.Ascent:
                {
                    var l = sim.State.launches[_index];
                    _sb.Append("<b>Rocket</b>  <color=#8AA0C0>launch #").Append(l.id).Append("</color>\n");
                    if (l.IsRecovery) _sb.Append("Mining ship, on its way to the asteroid\n");
                    else _sb.Append("Climbing to ").Append(cfg.shells[l.shell].name).Append('\n');
                    _sb.Append("Altitude ").Append(Km(_targetPos.magnitude)).Append(" km");
                    break;
                }
                case TargetType.Booster:
                {
                    var b = sim.State.homebound[_index];
                    var home = sim.GetReturn(b.flight);
                    double t = _controller.RenderTime, time = sim.GetClimbTime(b.flight, t);
                    sim.BoosterAt(b.flight, t, out Vec3d p, out Vec3d v, out _, out _);
                    double altitude = PhysicsConstants.AltitudeKm(p.Length), speed = AscentProfile.GroundSpeed(p, v);
                    _sb.Append("<b>Reusable booster</b>  <color=#8AA0C0>launch #").Append(b.flight.id).Append("</color>\n");
                    _sb.Append(time < home.BurnTime ? "Circling until the launch site is in reach\n" : home.IsBraking(time) ? "Braking out of orbit\n"
                        : altitude > 120 ? "Falling back to Earth\n" : home.Glow(time) > 0.2 ? "Reentry\n" : "Gliding to the launch site\n");
                    _sb.Append("Altitude ").Append(altitude.ToString("0")).Append(" km · ").Append(speed.ToString("0.0")).Append(" km/s\n");
                    _sb.Append("Lands in ").Append(Duration(b.landTime - t));
                    break;
                }
                case TargetType.Asteroid:
                {
                    var rocks = AsteroidView.Current;
                    if (rocks == null || !rocks.TryGet(_index, out _, out _, out float diameter, out string status)) break;
                    _sb.Append("<b>Asteroid</b>  <color=#8AA0C0>~").Append(diameter < 1000 ? diameter.ToString("0") + " m" : (diameter / 1000).ToString("0.0") + " km").Append(" across</color>\n");
                    _sb.Append(status).Append('\n');
                    AppendPositionLine(BandName(_targetPos.magnitude));
                    break;
                }
            }
            return _sb.ToString();
        }

        private Icon IconFor(out Color tint)
        {
            tint = UIFactory.Cyan;
            if (_type == TargetType.Asteroid) { tint = UIFactory.Gold; return Icon.Asteroid; }
            if (_type != TargetType.Object) { tint = UIFactory.Amber; return Icon.Rocket; }
            var o = _controller.Sim.State.objects[_index];
            if (o.kind == ObjectKind.Rocket) { tint = UIFactory.Amber; return Icon.Rocket; }
            if (!o.IsDebris) return Icon.Satellite;
            tint = UIFactory.Red;
            return Icon.Debris;
        }

        private void AppendPositionLine(string band)
        {
            _sb.Append(band).Append(" · alt ").Append(Km(_targetPos.magnitude)).Append(" km · ")
                .Append((_targetVel.magnitude * _controller.Sim.Physics.kmPerSecondPerUnit).ToString("0.0")).Append(" km/s\n");
        }

        private string BandName(float r)
        {
            var shells = _controller.Config.shells;
            for (int i = 0; i < shells.Length; i++)
                if (r < shells[i].outerRadius) return r < shells[i].innerRadius && i == 0 ? "Low orbit" : shells[i].name;
            return "Beyond " + shells[shells.Length - 1].name;
        }

        /// <summary>What a mining ship is doing, or null for other rockets.</summary>
        private string MiningStep(SpaceObject rocket)
        {
            foreach (var l in _controller.Sim.State.launches)
                if (l.id == rocket.launchId && l.IsRecovery)
                    return l.phase < 3 ? "Mining ship, on its way to the asteroid" : l.phase == 3 ? "Mining ship, loading ore" : "Mining ship, bringing its ore home";
            return null;
        }

        private int LaunchShell(SpaceObject rocket)
        {
            var launches = _controller.Sim.State.launches;
            for (int i = 0; i < launches.Count; i++)
                if (launches[i].id == rocket.launchId) return launches[i].shell;
            return rocket.shell;
        }

        private static string Km(double radius) => Orbital.Physics.PhysicsConstants.AltitudeKm(radius).ToString("#,0");

        private static string Duration(double seconds)
        {
            if (seconds <= 0) return "expired";
            int s = (int)seconds;
            return s >= 60 ? (s / 60) + "m " + (s % 60) + "s" : s + "s";
        }

        private static string KindName(ObjectKind kind)
        {
            switch (kind)
            {
                case ObjectKind.Satellite: return "Satellite";
                case ObjectKind.DeadSatellite: return "Dead satellite";
                case ObjectKind.Booster: return "Spent first stage";
                case ObjectKind.UpperStage: return "Spent upper stage";
                case ObjectKind.Fairing: return "Payload fairing";
                case ObjectKind.Fragment: return "Debris fragment";
                case ObjectKind.Rocket: return "Rocket";
                default: return kind.ToString();
            }
        }
    }
}
