using System.Text;
using Orbital.Core;
using Orbital.Physics;
using Orbital.Simulation;
using Orbital.View;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Orbital.UI
{
    /// <summary>
    /// Hover the mouse over anything in space (satellites, stages, fairings, fragments, rockets, asteroids, the Moon base) to get
    /// a small box saying what it is, with its band, altitude, speed and orbit. Picking is done in screen space:
    /// every object is projected and the nearest one within a few pixels of the cursor wins (objects behind the
    /// Earth or the Moon are skipped). A bracket closes in on the hovered object. On a touch screen a tap picks an object,
    /// and the box stays with it until another tap.
    /// </summary>
    public sealed class HoverInfo : MonoBehaviour
    {
        /// <summary>Pick radius in reference (1080p) pixels.</summary>
        private const float PickRadius = 14f;
        /// <summary>The same for a finger, in canvas units.</summary>
        private const float FingerRadius = 40f;
        private const float BoxWidth = 312f, TextLeft = 48f, PadRight = 12f, PadY = 12f;
        private const float RefreshInterval = 0.1f;

        private enum TargetType { None, Object, Ascent, Booster, Asteroid, MoonShip, MoonSite, Moon, GroundLaser }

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
        private TargetType _held; // picked by a tap
        private int _heldId;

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
            var cam = Camera.main;
            float uiScale = ((RectTransform)transform).lossyScale.x;
            bool touch = TouchInput.Active;
            if (cam == null || _blocked() || !(touch ? PickByTap(cam, FingerRadius * uiScale) : PickByMouse(cam)))
            {
                _type = TargetType.None;
                Show(false);
                return;
            }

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
                _text.text = Wording.For(Describe());
                _icon.sprite = UIIcons.Get(IconFor(out Color tint));
                _icon.color = tint;
                float h = _text.GetPreferredValues(_text.text, BoxWidth - TextLeft - PadRight, 0).y + PadY * 2;
                _box.sizeDelta = new Vector2(BoxWidth, h);
            }
            Show(true);
            if (touch) { PlaceBeside(cam, screen, uiScale); return; }

            // Box beside the cursor, flipped to stay on screen.
            Vector2 mouse = GameInput.MousePosition, size = _box.sizeDelta * uiScale;
            float gap = 18f * uiScale;
            bool left = mouse.x + gap + size.x > Screen.width;
            bool down = mouse.y + gap + size.y > Screen.height;
            _box.pivot = new Vector2(left ? 1 : 0, down ? 1 : 0);
            _box.position = new Vector3(mouse.x + (left ? -gap : gap), mouse.y + (down ? -gap : gap), 0);
        }

        private bool PickByMouse(Camera cam)
        {
            _held = TargetType.None;
            bool overUi = EventSystem.current != null && EventSystem.current.IsPointerOverGameObject();
            return !overUi && Pick(cam, GameInput.MousePosition, PickRadius * Screen.height / 1080f);
        }

        /// <summary>Picks what is tapped, and finds it again in the frames after that.</summary>
        private bool PickByTap(Camera cam, float radius)
        {
            if (TouchInput.Tapped(out Vector2 at))
            {
                bool hit = Pick(cam, at, radius);
                int id = hit ? TargetId() : -1;
                if (_type == _held && id == _heldId) hit = false; // a second tap lets go
                _held = hit ? _type : TargetType.None;
                _heldId = id;
            }
            if (_held == TargetType.None) return false;
            if (Find()) return true;
            _held = TargetType.None; // it is gone
            return false;
        }

        /// <summary>The box beside the object it is about, on the side with more room. Behind the Earth or the Moon the object is not marked.</summary>
        private void PlaceBeside(Camera cam, Vector3 screen, float uiScale)
        {
            Vector3 eye = cam.transform.position, moon = _moon;
            bool seen = screen.z > 0f && !Behind(eye, _targetPos, 0.98f) && (_type == TargetType.Moon || !Behind(eye - moon, _targetPos - moon, _moon.w * _moon.w * 0.98f));
            if (_marker.gameObject.activeSelf != seen) _marker.gameObject.SetActive(seen);
            Vector2 size = _box.sizeDelta * uiScale, half = size * 0.5f, at = screen;
            if (screen.z <= 0f) at = new Vector2(Screen.width, Screen.height) * 0.5f;
            float gap = 34f * uiScale, edge = 6f * uiScale;
            bool left = at.x > Screen.width * 0.5f;
            at.x += (gap + half.x) * (left ? -1f : 1f);
            at.x = Mathf.Clamp(at.x, (ScreenLayout.Left * uiScale) + edge + half.x, Screen.width - (ScreenLayout.Right * uiScale) - edge - half.x);
            at.y = Mathf.Clamp(at.y, (ScreenLayout.Bottom * uiScale) + edge + half.y, Screen.height - (ScreenLayout.Top * uiScale) - edge - half.y);
            _box.pivot = new Vector2(0.5f, 0.5f);
            _box.position = new Vector3(at.x, at.y, 0);
        }

        /// <summary>Finds the held object again, wherever it is now.</summary>
        private bool Find()
        {
            var sim = _controller.Sim;
            var state = sim.State;
            double t = _controller.RenderTime;
            Vector3 moon = WorldSpace.ToUnity(sim.Moon.PositionAt(t));
            _moon = new Vector4(moon.x, moon.y, moon.z, (float)sim.Moon.Radius);
            Vec3d p, v;
            switch (_held)
            {
                case TargetType.Object:
                    for (int i = 0; i < state.objects.Count; i++)
                    {
                        if (state.objects[i].id != _heldId) continue;
                        state.objects[i].orbit.StateAt(t, sim.Physics, out p, out v);
                        return Set(TargetType.Object, i, WorldSpace.ToUnity(p), WorldSpace.ToUnity(v));
                    }
                    return false;
                case TargetType.Ascent:
                case TargetType.MoonShip:
                    for (int i = 0; i < state.launches.Count; i++)
                    {
                        var l = state.launches[i];
                        if (l.id != _heldId) continue;
                        if (l.phase == 0 && t >= l.t0) return Set(TargetType.Ascent, i, Trajectory.Ascent(sim, l, t, out Vector3 dir), dir);
                        if (l.phase != 3 || !l.IsLunar) return false;
                        sim.MoonShipAt(l, t, out p, out v, out _);
                        return Set(TargetType.MoonShip, i, WorldSpace.ToUnity(p), WorldSpace.ToUnity(v));
                    }
                    return false;
                case TargetType.Booster:
                    for (int i = 0; i < state.homebound.Count; i++)
                    {
                        var b = state.homebound[i];
                        if (b.flight.id != _heldId) continue;
                        if (t < b.flight.ascentEnd || t >= b.landTime) return false;
                        sim.BoosterAt(b.flight, t, out p, out v, out _, out _);
                        return Set(TargetType.Booster, i, WorldSpace.ToUnity(p), WorldSpace.ToUnity(v));
                    }
                    return false;
                case TargetType.Asteroid:
                    for (int i = 0; i < state.asteroids.Count; i++)
                        if (state.asteroids[i].id == _heldId)
                            return AsteroidView.Current != null && AsteroidView.Current.TryGet(i, out Vector3 at, out Vector3 speed, out _, out _) && Set(TargetType.Asteroid, i, at, speed);
                    return false;
                case TargetType.MoonSite:
                    return MoonView.Current != null && Set(TargetType.MoonSite, _heldId, MoonView.Current.SitePosition(_heldId), Vector3.zero);
                case TargetType.GroundLaser:
                    return GroundLaserView.Current != null && GroundLaserView.Current.Built && Set(TargetType.GroundLaser, 0, GroundLaserView.Current.Position, Vector3.zero);
                case TargetType.Moon:
                    sim.Moon.StateAt(t, out p, out v);
                    return Set(TargetType.Moon, 0, WorldSpace.ToUnity(p), WorldSpace.ToUnity(v));
                default: return false;
            }
        }

        private int TargetId()
        {
            switch (_type)
            {
                case TargetType.Object: return _controller.Sim.State.objects[_index].id;
                case TargetType.MoonShip:
                case TargetType.Ascent: return _controller.Sim.State.launches[_index].id;
                case TargetType.Booster: return _controller.Sim.State.homebound[_index].flight.id;
                case TargetType.Asteroid: return _controller.Sim.State.asteroids[_index].id;
                default: return _index;
            }
        }

        // ------------------------------------------------------------------ picking

        /// <param name="radius">In screen pixels.</param>
        private bool Pick(Camera cam, Vector2 mouse, float radius)
        {
            float best = radius * radius;
            _type = TargetType.None;
            Vector3 camPos = cam.transform.position;
            var sim = _controller.Sim;
            var state = sim.State;
            var k = sim.Physics;
            double t = _controller.RenderTime;
            Vector3 moon = WorldSpace.ToUnity(sim.Moon.PositionAt(t));
            _moon = new Vector4(moon.x, moon.y, moon.z, (float)sim.Moon.Radius);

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
                else if (l.phase == 3 && l.IsLunar)
                {
                    sim.MoonShipAt(l, t, out Vec3d pd, out Vec3d vd, out _);
                    Vector3 p = WorldSpace.ToUnity(pd);
                    if (Consider(cam, camPos, mouse, p, ref best)) Set(TargetType.MoonShip, i, p, WorldSpace.ToUnity(vd));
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

            if (_type != TargetType.None) return true;
            var laser = GroundLaserView.Current;
            if (laser != null && laser.Built && Consider(cam, camPos, mouse, laser.Position, ref best)) { Set(TargetType.GroundLaser, 0, laser.Position, Vector3.zero); return true; }
            // The Moon base's sites, with a wider reach (they are larger), and last the Moon as a whole while it is small.
            float pixel = 2f * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad) / Screen.height;
            best = Mathf.Pow(Mathf.Max(26f * Screen.height / 1080f, radius), 2);
            if (MoonView.Current != null)
                for (int i = 0; i < _controller.Config.moonBuildings.Length; i++)
                {
                    if (sim.GetMoonLevel(i) == 0 && !_controller.MoonMode) continue;
                    Vector3 p = MoonView.Current.SitePosition(i);
                    if ((p - camPos).magnitude * pixel < 0.02f && Consider(cam, camPos, mouse, p, ref best)) Set(TargetType.MoonSite, i, p, Vector3.zero);
                }
            if (_type != TargetType.None) return true;
            float across = _moon.w / ((moon - camPos).magnitude * pixel);
            best = Mathf.Pow(Mathf.Max(across, radius), 2);
            Vector4 whole = _moon;
            _moon.w = 0; // it does not hide itself
            bool hit = across < 90f * Screen.height / 1080f && Consider(cam, camPos, mouse, moon, ref best);
            _moon = whole;
            if (!hit) return false;
            sim.Moon.StateAt(t, out _, out Vec3d moonSpeed);
            Set(TargetType.Moon, 0, moon, WorldSpace.ToUnity(moonSpeed));
            return true;
        }

        private Vector4 _moon; // centre and radius

        private bool Set(TargetType type, int index, Vector3 pos, Vector3 vel)
        {
            _type = type;
            _index = index;
            _targetPos = pos;
            _targetVel = vel;
            return true;
        }

        /// <summary>True if p is on screen, in front of the Earth and the Moon, and closer to the cursor than the best so far.</summary>
        private bool Consider(Camera cam, Vector3 camPos, Vector2 mouse, Vector3 p, ref float bestSqr)
        {
            Vector3 s = cam.WorldToScreenPoint(p);
            if (s.z <= 0) return false;
            float dx = s.x - mouse.x, dy = s.y - mouse.y;
            float d2 = dx * dx + dy * dy;
            if (d2 >= bestSqr) return false;
            Vector3 m = _moon;
            if (Behind(camPos, p, 0.98f) || Behind(camPos - m, p - m, _moon.w * _moon.w * 0.98f)) return false;
            bestSqr = d2;
            return true;
        }

        /// <summary>Does the line of sight from the camera to p pass through a ball in the origin (radius squared)?</summary>
        internal static bool Behind(Vector3 c, Vector3 p, float radius2)
        {
            Vector3 d = p - c;
            float t = Mathf.Clamp01(-Vector3.Dot(c, d) / Mathf.Max(d.sqrMagnitude, 1e-9f));
            return t < 1f && (c + d * t).sqrMagnitude < radius2;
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
                    _sb.Append("<b>").Append(KindName(o)).Append("</b>  <color=#8AA0C0>#").Append(o.id).Append("</color>\n");
                    if (o.kind == ObjectKind.Rocket && ShipStep(o) is string step) _sb.Append(step).Append('\n');
                    else if (o.kind == ObjectKind.Rocket)
                        _sb.Append("Heading to ").Append(cfg.shells[Mathf.Clamp(LaunchShell(o), 0, cfg.shells.Length - 1)].name).Append(o.launchId > 0 && LaunchPayload(o) != Payload.Satellite ? " with a " + Payloads.Name(LaunchPayload(o)) : " (transfer coast)").Append('\n');
                    AppendPositionLine(BandName(_targetPos.magnitude));
                    _sb.Append("Orbit ").Append(Km(o.orbit.Periapsis)).Append(" × ").Append(Km(o.orbit.Apoapsis))
                        .Append(" km, incl ").Append((o.orbit.i * Mathf.Rad2Deg).ToString("0.0")).Append("°\n");
                    if (o.kind == ObjectKind.Fragment) _sb.Append("Size ").Append(o.size.ToString("0.0")).Append(" m · ");
                    _sb.Append("Mass ").Append(o.mass.ToString("0")).Append(" kg");
                    if (o.IsHunter)
                    {
                        double wait = o.readyAt - _controller.RenderTime;
                        _sb.Append(sim.HasLasers ? "\nLaser reaches " : "\nGun reaches ").Append(((float)sim.GetHunterRange(o.shell) * (float)PhysicsConstants.EarthRadiusKm).ToString("#,0")).Append(" km, ")
                            .Append((sim.HitChance * 100).ToString("0")).Append("% hit, ").Append(wait > 0 ? "ready in " + Mathf.CeilToInt((float)wait) + "s" : "ready");
                    }
                    else if (o.IsShip) _sb.Append("\nCollects ").Append(sim.GetSweeperRate().ToString("0.0")).Append(" small debris/s");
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
                    foreach (var w in sim.Warnings)
                    {
                        if (w.satellite != o && w.threat != o) continue;
                        _sb.Append("\n<color=#FF5F5F><b>Will hit ").Append(w.threat == o ? Payloads.Tag(w.satellite.payload) + " " + w.satellite.id : KindName(w.threat).ToLowerInvariant() + " #" + w.threat.id)
                            .Append(" in ").Append(Mathf.CeilToInt((float)(w.time - _controller.RenderTime))).Append("s</b></color>");
                    }
                    break;
                }
                case TargetType.Ascent:
                {
                    var l = sim.State.launches[_index];
                    _sb.Append("<b>Rocket</b>  <color=#8AA0C0>launch #").Append(l.id).Append("</color>\n");
                    if (l.IsLunar) _sb.Append(MoonCargo(l)).Append(", on its way to the Moon\n");
                    else if (l.IsRecovery) _sb.Append("Mining ship, on its way to the asteroid\n");
                    else _sb.Append(Payloads.IsShip(l.payload) ? Payloads.Name(l.payload) + ", climbing to " : "Climbing to ").Append(cfg.shells[l.shell].name).Append('\n');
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
                case TargetType.MoonShip:
                {
                    var l = sim.State.launches[_index];
                    var path = sim.GetLunarPath(l);
                    double t = _controller.RenderTime;
                    _sb.Append("<b>").Append(MoonCargo(l)).Append("</b>\n");
                    _sb.Append(t < path.CaptureTime ? "Falling towards the Moon\n" : t < path.DropTime ? "In orbit round the Moon\n" : t < path.BrakingTime ? "Coming down\n" : "Landing\n");
                    _sb.Append("Height ").Append((System.Math.Max(0, path.HeightAt(t)) * PhysicsConstants.EarthRadiusKm).ToString("#,0")).Append(" km · ")
                        .Append((_targetVel.magnitude * sim.Physics.kmPerSecondPerUnit).ToString("0.0")).Append(" km/s\n");
                    _sb.Append("Lands in ").Append(Duration(l.landTime - t));
                    break;
                }
                case TargetType.GroundLaser:
                {
                    double rate = sim.GetLaserRate();
                    _sb.Append("<b>Ground Laser</b>\nShoots down small debris of ").Append(cfg.shells[SimulationService.LaserBand].name).Append(" as it passes over\n");
                    if (sim.IsCleanupUnpaid(SimulationService.LaserBand)) _sb.Append("<color=#FFB36B>Out of money</color>");
                    else _sb.Append("<color=#4FD8FF>").Append(rate.ToString("0.0")).Append(" a second</color>, $").Append(sim.GetLaserCostPerPiece().ToString("0.##")).Append(" each");
                    break;
                }
                case TargetType.MoonSite:
                {
                    var d = cfg.moonBuildings[_index];
                    int level = sim.GetMoonLevel(_index);
                    _sb.Append("<b>").Append(d.displayName).Append("</b>  <color=#8AA0C0>").Append(level > 0 ? "level " + level : "not built yet").Append("</color>\n");
                    _sb.Append(d.siteName).Append('\n').Append(d.description).Append(level > 0 ? " per level" : "");
                    break;
                }
                case TargetType.Moon:
                {
                    _sb.Append("<b>The Moon</b>  <color=#8AA0C0>3,475 km across</color>\n");
                    _sb.Append(Km(_targetPos.magnitude)).Append(" km away · ").Append((_targetVel.magnitude * sim.Physics.kmPerSecondPerUnit).ToString("0.0")).Append(" km/s");
                    int built = 0;
                    foreach (var b in sim.State.moonBase) if (b.level > 0) built++;
                    if (!sim.State.moonOpen) _sb.Append("\n<color=#8AA0C0>Out of reach for now</color>");
                    else _sb.Append("\n").Append(built).Append(built == 1 ? " building" : " buildings").Append(" · [B]");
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

        private string MoonCargo(LaunchRecord l)
        {
            int building = _controller.Sim.FindMoonBuilding(l.moonCargo);
            return "Cargo ship" + (building >= 0 ? " with the " + _controller.Config.moonBuildings[building].displayName : "");
        }

        private Icon IconFor(out Color tint)
        {
            tint = UIFactory.Cyan;
            if (_type == TargetType.Asteroid) { tint = UIFactory.Gold; return Icon.Asteroid; }
            if (_type == TargetType.GroundLaser) return Icon.Laser;
            if (_type == TargetType.Moon || _type == TargetType.MoonSite) return Icon.Moon;
            if (_type != TargetType.Object) { tint = UIFactory.Amber; return Icon.Rocket; }
            var o = _controller.Sim.State.objects[_index];
            if (o.kind == ObjectKind.Rocket) { tint = UIFactory.Amber; return Icon.Rocket; }
            if (o.IsShip) { tint = UIFactory.Green; return PayloadPicker.IconFor(o.payload); }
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

        /// <summary>What a mining or cargo ship is doing, or null for other rockets.</summary>
        private string ShipStep(SpaceObject rocket)
        {
            foreach (var l in _controller.Sim.State.launches)
                if (l.id == rocket.launchId && l.IsLunar) return MoonCargo(l) + ", on its way to the Moon";
                else if (l.id == rocket.launchId && l.IsRecovery)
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

        private Payload LaunchPayload(SpaceObject rocket)
        {
            foreach (var l in _controller.Sim.State.launches)
                if (l.id == rocket.launchId) return l.payload;
            return Payload.Satellite;
        }

        private static string Km(double radius) => Orbital.Physics.PhysicsConstants.AltitudeKm(radius).ToString("#,0");

        private static string Duration(double seconds)
        {
            if (seconds <= 0) return "expired";
            int s = (int)seconds;
            return s >= 60 ? (s / 60) + "m " + (s % 60) + "s" : s + "s";
        }

        internal static string KindName(SpaceObject o)
        {
            if (o.IsShip) return Payloads.Name(o.payload);
            return o.kind == ObjectKind.DeadSatellite && Payloads.IsShip(o.payload) ? "Dead " + Payloads.Name(o.payload) : KindName(o.kind);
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
