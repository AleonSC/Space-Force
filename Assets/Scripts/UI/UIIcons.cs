using System.Collections.Generic;
using UnityEngine;

namespace Orbital.UI
{
    public enum Icon
    {
        Rocket, Satellite, Debris, Orbit, Camera, Asteroid, Menu, Coin, Shield, Sweep, Auto, Target, Radar, Warning,
        Lost, Booster, Disposal, Parachute, Rideshare, Clock, Thruster, Formation, List, Laser, Hunter, Tug, Recycle, Gauge, Star, Check, Solar, Chevron,
        Moon, Ice, Pause, Sweeper, Gun
    }

    /// <summary>The interface's line icons, drawn once at runtime from distance fields (no image files).</summary>
    public static class UIIcons
    {
        private const int Size = 80; // pixels; coordinates below run from -1 to 1
        private const float W = 0.085f; // half the line width

        private static readonly Dictionary<Icon, Sprite> Cache = new Dictionary<Icon, Sprite>();

        public static Sprite Get(Icon icon)
        {
            if (Cache.TryGetValue(icon, out var s) && s != null) return s;
            s = UITheme.Draw("Icon" + icon, Size, Size, Vector4.zero, (x, y) =>
                Mathf.Clamp01(0.5f - Shape(icon, new Vector2(x / 20f - 1f, y / 20f - 1f)) * Size * 0.5f));
            return Cache[icon] = s;
        }

        private static float Shape(Icon icon, Vector2 p)
        {
            switch (icon)
            {
                case Icon.Rocket:
                {
                    var q = Turn(p, 45f);
                    float hull = Mathf.Max(Disc(q, 0.55f, -0.1f, 0.95f), Disc(q, -0.55f, -0.1f, 0.95f)); // pointed oval
                    hull = Mathf.Max(hull, -0.52f - q.y);
                    float fins = Min(Line(q, -0.34f, -0.15f, -0.58f, -0.62f), Line(q, 0.34f, -0.15f, 0.58f, -0.62f));
                    return Min(Mathf.Max(hull, -Disc(q, 0f, 0.16f, 0.15f)), fins, Line(q, 0f, -0.7f, 0f, -0.88f));
                }
                case Icon.Satellite:
                {
                    var q = Turn(p, 45f);
                    float wings = Min(Box(q, -0.66f, 0f, 0.27f, 0.24f), Box(q, 0.66f, 0f, 0.27f, 0.24f));
                    wings = Mathf.Max(wings, -Min(Box(q, -0.66f, 0f, 0.035f, 0.3f), Box(q, 0.66f, 0f, 0.035f, 0.3f)));
                    return Min(Box(q, 0f, 0f, 0.2f, 0.26f), wings, Line(q, -0.4f, 0f, 0.4f, 0f, 0.05f), Line(q, 0f, 0.26f, 0f, 0.55f, 0.05f), Disc(q, 0f, 0.6f, 0.1f));
                }
                case Icon.Debris:
                    return Min(Poly(p, -0.75f, 0.15f, -0.3f, 0.75f, -0.05f, 0.2f), Poly(p, 0.1f, 0.55f, 0.7f, 0.7f, 0.6f, 0.2f),
                        Min(Poly(p, -0.45f, -0.6f, -0.1f, -0.15f, 0.2f, -0.7f), Poly(p, 0.35f, -0.1f, 0.8f, -0.2f, 0.5f, -0.55f), Disc(p, -0.7f, -0.3f, 0.1f)));
                case Icon.Orbit:
                {
                    var q = Turn(p, 30f);
                    float path = Mathf.Abs((new Vector2(q.x, q.y * 2.3f).magnitude - 0.86f) * 0.62f) - 0.05f;
                    path = Mathf.Max(path, -Mathf.Max(Disc(p, 0f, 0f, 0.46f), -q.y)); // passes behind the planet
                    return Min(Disc(p, 0f, 0f, 0.36f), path, Disc(q, 0.72f, -0.21f, 0.15f));
                }
                case Icon.Camera:
                    return Min(Frame(p, -0.16f, 0f, 0.56f, 0.44f), Poly(p, 0.5f, 0.02f, 0.88f, 0.36f, 0.88f, -0.36f), Disc(p, -0.16f, 0f, 0.15f));
                case Icon.Asteroid:
                {
                    float rock = Poly(p, -0.8f, 0.1f, -0.45f, 0.65f, 0.15f, 0.8f, 0.7f, 0.45f, 0.8f, -0.2f, 0.35f, -0.75f, -0.4f, -0.68f);
                    return Mathf.Max(rock, -Min(Disc(p, -0.22f, 0.2f, 0.2f), Disc(p, 0.36f, -0.12f, 0.15f), Disc(p, -0.2f, -0.35f, 0.11f)));
                }
                case Icon.Chevron: return Min(Line(p, -0.3f, 0.68f, 0.38f, 0f, 0.13f), Line(p, 0.38f, 0f, -0.3f, -0.68f, 0.13f));
                case Icon.Menu: return Min(Line(p, -0.6f, 0.45f, 0.6f, 0.45f), Line(p, -0.6f, 0f, 0.6f, 0f), Line(p, -0.6f, -0.45f, 0.6f, -0.45f));
                case Icon.Pause: return Min(Line(p, -0.34f, 0.5f, -0.34f, -0.5f, 0.17f), Line(p, 0.34f, 0.5f, 0.34f, -0.5f, 0.17f));
                case Icon.Coin:
                    return Min(Circle(p, 0f, 0f, 0.8f), Arc(p, 0f, 0.17f, 0.2f, -20f, 270f), Arc(p, 0f, -0.17f, 0.2f, 160f, 450f), Line(p, 0f, 0.36f, 0f, 0.55f), Line(p, 0f, -0.36f, 0f, -0.55f));
                case Icon.Shield:
                {
                    float s = Poly(p, 0f, 0.88f, 0.7f, 0.6f, 0.66f, -0.1f, 0.42f, -0.55f, 0f, -0.88f, -0.42f, -0.55f, -0.66f, -0.1f, -0.7f, 0.6f);
                    return Min(Mathf.Abs(s + W) - W, Line(p, -0.28f, 0.02f, -0.05f, -0.22f), Line(p, -0.05f, -0.22f, 0.32f, 0.26f));
                }
                case Icon.Sweep: // a broom of light: a beam fanning over debris
                    return Min(Line(p, 0.72f, 0.78f, 0.08f, 0.02f), Mathf.Max(Poly(p, 0.2f, -0.08f, -0.04f, 0.12f, -0.8f, -0.2f, -0.28f, -0.82f), -Min(Line(p, -0.02f, -0.08f, -0.52f, -0.36f, 0.03f), Line(p, 0.04f, -0.16f, -0.3f, -0.6f, 0.03f))),
                        Disc(p, 0.38f, -0.5f, 0.1f), Disc(p, 0.66f, -0.22f, 0.07f), Disc(p, 0.12f, -0.78f, 0.07f));
                case Icon.Auto:
                    return Min(Arc(p, 0f, 0f, 0.66f, 20f, 160f), Arc(p, 0f, 0f, 0.66f, 200f, 340f), Poly(p, 0.4f, 0.2f, 0.88f, 0.2f, 0.64f, -0.12f), Poly(p, -0.4f, -0.2f, -0.88f, -0.2f, -0.64f, 0.12f), Disc(p, 0f, 0f, 0.16f));
                case Icon.Target:
                    return Min(Circle(p, 0f, 0f, 0.56f), Disc(p, 0f, 0f, 0.14f), Min(Line(p, 0f, 0.5f, 0f, 0.86f), Line(p, 0f, -0.5f, 0f, -0.86f), Line(p, 0.5f, 0f, 0.86f, 0f), Line(p, -0.5f, 0f, -0.86f, 0f)));
                case Icon.Radar:
                    return Min(Arc(p, -0.5f, -0.5f, 0.62f, 0f, 90f), Arc(p, -0.5f, -0.5f, 1.08f, 0f, 90f), Disc(p, -0.5f, -0.5f, 0.2f), Line(p, -0.5f, -0.5f, 0.02f, 0.02f, 0.05f));
                case Icon.Warning:
                {
                    float t = Poly(p, 0f, 0.82f, 0.88f, -0.7f, -0.88f, -0.7f);
                    return Min(Mathf.Abs(t + W) - W, Line(p, 0f, 0.28f, 0f, -0.16f), Disc(p, 0f, -0.42f, 0.1f));
                }
                case Icon.Lost: return Min(Circle(p, 0f, 0f, 0.8f), Line(p, -0.3f, 0.3f, 0.3f, -0.3f), Line(p, -0.3f, -0.3f, 0.3f, 0.3f));
                case Icon.Booster: // up, over and back down onto the pad
                    return Min(Arc(p, 0f, 0.2f, 0.5f, 0f, 180f), Line(p, -0.5f, 0.2f, -0.5f, -0.5f), Line(p, 0.5f, 0.2f, 0.5f, -0.1f), Poly(p, 0.2f, -0.1f, 0.8f, -0.1f, 0.5f, -0.52f), Line(p, -0.8f, -0.75f, 0.8f, -0.75f));
                case Icon.Disposal: // down into the atmosphere
                    return Min(Line(p, 0f, 0.85f, 0f, 0.2f), Poly(p, -0.34f, 0.22f, 0.34f, 0.22f, 0f, -0.2f), Arc(p, 0f, -1.3f, 0.95f, 40f, 140f), Arc(p, 0f, -1.3f, 0.62f, 40f, 140f));
                case Icon.Parachute:
                    return Min(Mathf.Max(Disc(p, 0f, 0.12f, 0.72f), 0.12f - p.y), Line(p, -0.62f, 0.12f, 0f, -0.58f, 0.05f), Line(p, 0.62f, 0.12f, 0f, -0.58f, 0.05f), Box(p, 0f, -0.68f, 0.2f, 0.17f));
                case Icon.Rideshare:
                    return Min(Frame(p, -0.42f, 0.36f, 0.32f, 0.32f), Frame(p, 0.42f, 0.36f, 0.32f, 0.32f), Frame(p, 0f, -0.42f, 0.32f, 0.32f));
                case Icon.Clock: return Min(Circle(p, 0f, 0f, 0.76f), Line(p, 0f, 0f, 0f, 0.46f), Line(p, 0f, 0f, 0.32f, -0.16f));
                case Icon.Thruster:
                    return Min(Poly(p, -0.3f, 0.8f, 0.3f, 0.8f, 0.52f, 0.02f, -0.52f, 0.02f), Line(p, -0.36f, -0.25f, -0.44f, -0.6f), Line(p, 0f, -0.25f, 0f, -0.82f), Line(p, 0.36f, -0.25f, 0.44f, -0.6f));
                case Icon.Formation:
                    return Min(Disc(p, 0f, 0.56f, 0.2f), Disc(p, -0.6f, -0.42f, 0.2f), Disc(p, 0.6f, -0.42f, 0.2f), Min(Line(p, 0f, 0.56f, -0.6f, -0.42f, 0.05f), Line(p, 0f, 0.56f, 0.6f, -0.42f, 0.05f), Line(p, -0.6f, -0.42f, 0.6f, -0.42f, 0.05f)));
                case Icon.List:
                    return Min(Min(Disc(p, -0.62f, 0.5f, 0.12f), Disc(p, -0.62f, 0f, 0.12f), Disc(p, -0.62f, -0.5f, 0.12f)), Line(p, -0.24f, 0.5f, 0.7f, 0.5f), Line(p, -0.24f, 0f, 0.7f, 0f), Line(p, -0.24f, -0.5f, 0.4f, -0.5f));
                case Icon.Laser:
                    return Min(Line(p, -0.75f, -0.75f, 0.2f, 0.2f), Disc(p, 0.34f, 0.34f, 0.17f), Min(Line(p, 0.34f, 0.7f, 0.34f, 0.88f), Line(p, 0.7f, 0.34f, 0.88f, 0.34f), Line(p, 0.6f, 0.6f, 0.74f, 0.74f)), Line(p, 0.06f, 0.62f, -0.06f, 0.74f), Line(p, 0.62f, 0.06f, 0.74f, -0.06f));
                case Icon.Hunter: // a swept-wing ship firing ahead
                {
                    var q = Turn(p, 45f);
                    return Min(Poly(q, 0f, 0.32f, 0.62f, -0.78f, 0f, -0.46f, -0.62f, -0.78f), Line(q, 0f, 0.5f, 0f, 0.74f, 0.06f), Disc(q, 0f, 0.96f, 0.12f));
                }
                case Icon.Sweeper: // a ship with an open scoop, and what flies into it
                    return Min(Box(p, -0.6f, 0f, 0.24f, 0.26f), Line(p, -0.4f, 0f, -0.02f, 0f), Arc(p, 0.42f, 0f, 0.46f, 95f, 265f),
                        Min(Disc(p, 0.4f, 0.1f, 0.1f), Disc(p, 0.66f, -0.2f, 0.09f), Disc(p, 0.84f, 0.18f, 0.08f)));
                case Icon.Gun: // a cannon on its mount, and the round it has fired
                {
                    var q = Turn(p, -40f);
                    float barrel = Min(Box(q, -0.36f, 0f, 0.26f, 0.2f), Box(q, 0.12f, 0f, 0.3f, 0.12f), Box(q, 0.4f, 0f, 0.06f, 0.19f));
                    return Min(Mathf.Max(barrel, -Disc(p, -0.3f, -0.26f, 0.09f)), Line(p, -0.3f, -0.42f, -0.62f, -0.82f), Line(p, -0.3f, -0.42f, 0.06f, -0.82f),
                        Min(Line(p, -0.78f, -0.84f, 0.24f, -0.84f), Line(q, 0.7f, 0f, 0.98f, 0f, 0.1f)));
                }
                case Icon.Tug:
                    return Min(Frame(p, -0.4f, 0f, 0.36f, 0.3f), Line(p, 0.04f, 0f, 0.3f, 0f), Arc(p, 0.62f, 0f, 0.32f, 60f, 300f), Line(p, -0.5f, -0.55f, -0.3f, -0.55f, 0.05f));
                case Icon.Recycle:
                    return Min(Arc(p, 0f, 0f, 0.68f, -40f, 60f), Arc(p, 0f, 0f, 0.68f, 80f, 180f), Arc(p, 0f, 0f, 0.68f, 200f, 300f), Line(p, 0f, -0.28f, 0f, 0.16f), Poly(p, -0.24f, 0.08f, 0.24f, 0.08f, 0f, 0.38f));
                case Icon.Gauge:
                    return Min(Arc(p, 0f, -0.2f, 0.74f, 0f, 180f), Line(p, 0f, -0.2f, 0.36f, 0.24f), Disc(p, 0f, -0.2f, 0.15f));
                case Icon.Star:
                {
                    float a = Mathf.Atan2(p.x, p.y), sector = Mathf.PI * 2f / 5f;
                    a = Mathf.Abs(Mathf.Repeat(a + sector * 0.5f, sector) - sector * 0.5f);
                    var q = new Vector2(Mathf.Sin(a), Mathf.Cos(a)) * p.magnitude;
                    Vector2 tip = new Vector2(0f, 0.88f), notch = new Vector2(Mathf.Sin(sector * 0.5f), Mathf.Cos(sector * 0.5f)) * 0.38f, e = notch - tip;
                    return ((q.x - tip.x) * -e.y + (q.y - tip.y) * e.x) / e.magnitude;
                }
                case Icon.Check: return Min(Line(p, -0.6f, 0f, -0.16f, -0.44f, 0.12f), Line(p, -0.16f, -0.44f, 0.62f, 0.48f, 0.12f));
                case Icon.Solar: // a panel of cells under the sun
                {
                    float cells = Min(Line(p, -0.86f, -0.1f, 0.86f, -0.1f, 0.05f), Line(p, -0.29f, 0.3f, -0.29f, -0.5f, 0.05f), Line(p, 0.29f, 0.3f, 0.29f, -0.5f, 0.05f));
                    return Min(Frame(p, 0f, -0.1f, 0.8f, 0.42f), cells, Line(p, 0f, -0.52f, 0f, -0.86f), Disc(p, 0f, 0.74f, 0.14f));
                }
                case Icon.Moon:
                    return Min(Mathf.Max(Disc(p, -0.08f, 0f, 0.82f), -Disc(p, 0.36f, 0.2f, 0.68f)), Disc(p, 0.46f, 0.3f, 0.12f));
                case Icon.Ice: // a snowflake
                {
                    float flake = 1f;
                    for (int i = 0; i < 3; i++)
                    {
                        var q = Turn(p, i * 60f);
                        q.y = Mathf.Abs(q.y);
                        q.x = Mathf.Abs(q.x);
                        flake = Min(flake, Line(q, 0f, 0f, 0f, 0.84f, 0.07f), Line(q, 0f, 0.42f, 0.24f, 0.66f, 0.06f));
                    }
                    return flake;
                }
                default: return Disc(p, 0f, 0f, 0.5f);
            }
        }

        // ------------------------------------------------------------------ distance primitives

        private static float Min(params float[] d)
        {
            float m = d[0];
            for (int i = 1; i < d.Length; i++) m = Mathf.Min(m, d[i]);
            return m;
        }

        private static Vector2 Turn(Vector2 p, float degrees)
        {
            float a = degrees * Mathf.Deg2Rad, c = Mathf.Cos(a), s = Mathf.Sin(a);
            return new Vector2(p.x * c - p.y * s, p.x * s + p.y * c);
        }

        private static float Disc(Vector2 p, float x, float y, float r) => (p - new Vector2(x, y)).magnitude - r;
        private static float Circle(Vector2 p, float x, float y, float r) => Mathf.Abs(Disc(p, x, y, r)) - W;

        private static float Box(Vector2 p, float x, float y, float hx, float hy)
        {
            float dx = Mathf.Abs(p.x - x) - hx, dy = Mathf.Abs(p.y - y) - hy;
            return new Vector2(Mathf.Max(dx, 0f), Mathf.Max(dy, 0f)).magnitude + Mathf.Min(Mathf.Max(dx, dy), 0f);
        }

        private static float Frame(Vector2 p, float x, float y, float hx, float hy) => Mathf.Abs(Box(p, x, y, hx, hy)) - W;

        private static float Line(Vector2 p, float ax, float ay, float bx, float by, float w = W)
        {
            Vector2 a = new Vector2(ax, ay), d = new Vector2(bx, by) - a;
            return (p - a - d * Mathf.Clamp01(Vector2.Dot(p - a, d) / d.sqrMagnitude)).magnitude - w;
        }

        /// <summary>Arc of a circle between two angles, degrees anticlockwise from +x.</summary>
        private static float Arc(Vector2 p, float x, float y, float r, float from, float to)
        {
            var q = p - new Vector2(x, y);
            float a = Mathf.Repeat(Mathf.Atan2(q.y, q.x) * Mathf.Rad2Deg - from, 360f), span = to - from;
            if (a <= span) return Mathf.Abs(q.magnitude - r) - W;
            float end = (a - span < 360f - a ? to : from) * Mathf.Deg2Rad;
            return (q - new Vector2(Mathf.Cos(end), Mathf.Sin(end)) * r).magnitude - W;
        }

        private static float Poly(Vector2 p, params float[] xy)
        {
            var v = new Vector2[xy.Length / 2];
            for (int i = 0; i < v.Length; i++) v[i] = new Vector2(xy[i * 2], xy[i * 2 + 1]);
            return UITheme.Polygon(v, p);
        }
    }
}
