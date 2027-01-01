using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;

namespace Veylit;

/// <summary>Draws the Living light: the charger ribbon, island halo, and the wake animations.</summary>
static partial class LightArt
{
    const double BaseW = 1536, BaseH = 864;
    static readonly Color Pearl = Rgb(0.96, 0.99, 1.0);
    static readonly Color Mint = Rgb(0.36, 0.98, 0.68);
    static readonly Color Teal = Rgb(0.08, 0.80, 0.86);
    static readonly Color Violet = Rgb(0.36, 0.34, 1.0);
    static readonly Color Sky = Rgb(0.42, 0.70, 1.0);
    static readonly Color Amber = Rgb(1.0, 0.60, 0.20);
    static readonly Color WarmNear = Rgb(1.0, 0.72, 0.34);
    static readonly Color WarmMid = Rgb(1.0, 0.42, 0.14);
    static readonly Color WarmFar = Rgb(0.80, 0.12, 0.16);
    static readonly Dictionary<uint, SolidColorBrush> Brushes = new();

    public static Color Rgb(double r, double g, double b) => Color.FromRgb(
        (byte)Math.Round(Math.Clamp(r, 0, 1) * 255), (byte)Math.Round(Math.Clamp(g, 0, 1) * 255), (byte)Math.Round(Math.Clamp(b, 0, 1) * 255));

    public static Color With(Color c, double alpha) => Color.FromArgb((byte)Math.Round(Math.Clamp(alpha, 0, 1) * 255), c.R, c.G, c.B);

    public static Color Mix(Color a, Color b, double k)
    {
        k = Math.Clamp(k, 0, 1);
        return Color.FromArgb((byte)Math.Round(a.A + (b.A - a.A) * k), (byte)Math.Round(a.R + (b.R - a.R) * k),
            (byte)Math.Round(a.G + (b.G - a.G) * k), (byte)Math.Round(a.B + (b.B - a.B) * k));
    }

    static SolidColorBrush B(Color c)
    {
        uint key = ((uint)c.A << 24) | ((uint)c.R << 16) | ((uint)c.G << 8) | c.B;
        if (!Brushes.TryGetValue(key, out var b))
        {
            if (Brushes.Count > 24000) Brushes.Clear();
            b = new SolidColorBrush(c);
            b.Freeze();
            Brushes[key] = b;
        }
        return b;
    }

    static double Clamp01(double x) => Math.Clamp(x, 0, 1);
    static double Smooth(double a, double b, double x)
    {
        double k = Clamp01((x - a) / (b - a));
        return k * k * (3 - 2 * k);
    }
    static double Hash(double n) { double v = Math.Sin(n) * 43758.5453; return v - Math.Floor(v); }
    static double N1(double x)
    {
        double i = Math.Floor(x), f = x - i;
        f = f * f * (3 - 2 * f);
        return Hash(i) + (Hash(i + 1) - Hash(i)) * f;
    }

    static void Dot(DrawingContext dc, Point p, double radius, Color c)
    {
        if (radius <= 0.05 || c.A == 0) return;
        dc.DrawEllipse(B(c), null, p, radius, radius);
    }

    static StreamGeometry Poly(IList<Point> pts, bool closed)
    {
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            if (pts.Count == 0) return g;
            ctx.BeginFigure(pts[0], closed, closed);
            for (int i = 1; i < pts.Count; i++) ctx.LineTo(pts[i], true, false);
        }
        g.Freeze();
        return g;
    }

    static Rect NormalizePill(Rect pill, double W, double H, double sc)
    {
        if (pill.IsEmpty || double.IsNaN(pill.Width) || pill.Width < 4 || pill.Height < 4 ||
            double.IsInfinity(pill.X) || pill.X + pill.Width < 0 || pill.X > W || pill.Y > H)
        {
            double w = 180 * sc, h = 24 * sc;
            return new Rect((W - w) / 2, 0, w, h);
        }
        // Keep the halo anchored on the visible part of the island.
        double y = Math.Clamp(pill.Y, -pill.Height * 0.35, H);
        double w2 = Math.Min(pill.Width, W);
        double x2 = Math.Clamp(pill.X + (pill.Width - w2) / 2, 0, Math.Max(0, W - w2));
        return new Rect(x2, y, w2, pill.Height);
    }

    static double PillRadius(Rect pill) => Math.Max(2, Math.Min(pill.Height / 2, 28));

    // MARK: - Rail geometry

    public static double RailLength(double W, double H, Rect pill, double sc, bool right)
    {
        double r = 26 * sc, a = H - r, arc = Math.PI / 2 * r, s2 = a + arc;
        double edge = right ? pill.Right : pill.Left;
        double topDist = right ? (W - edge) - r : edge - r;
        return s2 + Math.Max(0, topDist);
    }

    static (Point p, Vector n) RailPoint(bool right, double s, double W, double H, double sc)
    {
        double r = 26 * sc, a = H - r, arc = Math.PI / 2 * r, s2 = a + arc;
        double x, y, nx, ny;
        if (s <= a) { x = 0; y = H - s; nx = 1; ny = 0; }
        else if (s <= s2)
        {
            double ang = Math.PI + (s - a) / r;
            double cx = Math.Cos(ang), sy = Math.Sin(ang);
            x = r + r * cx; y = r + r * sy; nx = -cx; ny = -sy;
        }
        else { x = r + (s - s2); y = 0; nx = 0; ny = 1; }
        if (right) { x = W - x; nx = -nx; }
        return (new Point(x, y), new Vector(nx, ny));
    }

    // MARK: - Power and moments

    public static void DrawPowerVector(DrawingContext dc, Size size, Rect rawPill, LightFrame u)
    {
        double W = size.Width, H = size.Height;
        if (W < 10 || H < 10) return;
        double sc = Math.Min(W / BaseW, H / BaseH);
        Rect pill = NormalizePill(rawPill, W, H, sc);
        if (u.Halo > 0.001) DrawHalo(dc, pill, u.Halo, u.Warm, sc);
        if (u.PlugA > 0.001) DrawCurrent(dc, W, H, pill, sc, u, false, u.PlugA, t: u.T);
        if (u.UnplugA > 0.001) DrawCurrent(dc, W, H, pill, sc, u, true, u.UnplugA * 0.9, t: u.T);
        if (u.Warm > 0.001 && u.UnplugA > 0.001)
        {
            // Warm embers left along the edge as the unplugging light leaves.
            double head = Math.Clamp(u.Unplug, 0, Math.Max(W, H));
            for (int i = 0; i < 14; i++)
            {
                double h = Hash(i * 4.1 + 1.0), h2 = Hash(i * 2.7 + 4.0);
                if (h2 < 0.35) continue;
                double b = (i + h) * 34 * sc + (u.T > 0.5 ? (u.T - 0.5) * 900 * sc : 0);
                if (b < 0) continue;
                double s = u.Unplug + b;
                double len = RailLength(W, H, pill, sc, i % 2 == 0);
                if (s > len) continue;
                var (p, n) = RailPoint(i % 2 == 0, s, W, H, sc);
                double inward = (6 + 16 * h + ((u.T * 0.5) % 1) * 20 * h2) * sc;
                Point q = new(p.X + n.X * inward, p.Y + n.Y * inward);
                double fade = Math.Clamp(1 - b / (520 * sc), 0, 1);
                Dot(dc, q, (0.9 + 1.2 * h) * sc, With(Mix(Amber, WarmFar, h * 0.7), u.Warm * fade * (0.6 + 0.4 * Math.Sin(u.T * 25 + i))));
            }
        }
        if (u.HitA > 0.001) DrawHit(dc, pill, u, sc);
        if (u.Halo > 0.001 || u.HitA > 0.001) DrawPillEdgeLight(dc, pill, u, sc);
    }

    static void DrawCurrent(DrawingContext dc, double W, double H, Rect pill, double sc, LightFrame u, bool outward, double alpha, double t)
    {
        if (alpha <= 0.002) return;
        Color near = outward ? WarmNear : Mint;
        Color mid = outward ? WarmMid : Teal;
        Color far = outward ? WarmFar : Violet;
        double tail = Math.Max(20, u.Tail) * sc;

        foreach (bool right in new[] { false, true })
        {
            double len = RailLength(W, H, pill, sc, right);
            if (len < 20 * sc) continue;
            double head = Math.Clamp(outward ? u.Unplug : u.Plug, 0, len);
            double sStart = outward ? Math.Max(0, head - 30 * sc) : Math.Max(0, head - tail * 2.7);
            double sEnd = outward ? Math.Min(len, head + tail * 2.7) : Math.Min(len, head + 26 * sc);
            double step = Math.Max(3.0, 8.5 * sc);

            for (int i = 0; ; i++)
            {
                double s = sStart + i * step;
                if (s > sEnd) break;
                var (p, n) = RailPoint(right, s, W, H, sc);
                double b = outward ? s - head : head - s;
                double behind = Math.Max(b, 0);
                double k = behind / tail;
                double body = Math.Exp(-k);
                double ahead = b < 0 ? Math.Exp(-(b / sc) * (b / sc) / 90.0) : 1.0;
                if (body * ahead < 0.004) continue;
                double open = Smooth(0, 90 * sc, b);
                double flow = 0.55 + 0.9 * N1((s / sc) * 0.021 + t * 6.0) * N1((s / sc) * 0.057 - t * 4.0 + 9.0);
                Color col = Mix(near, mid, Smooth(0.05, 0.7, k));
                col = Mix(col, far, Smooth(0.6, 2.0, k));
                double inten = alpha * body * ahead;

                // Soft outer glow, ribbon body and its hot core.
                Dot(dc, p, 17 * sc, With(col, 0.11 * inten * flow));
                Dot(dc, p, 8.5 * sc, With(col, 0.22 * inten * (0.55 + 0.45 * flow)));
                Dot(dc, p, 3.7 * sc, With(col, (0.62 * flow + 0.28) * inten));
                Dot(dc, p, 1.45 * sc, With(Mix(col, Pearl, 0.65), 0.95 * inten * (0.5 + 0.5 * flow)));

                // Three braided threads trailing behind the head, further in from the edge.
                if ((i & 1) == 0 && open > 0.01)
                {
                    for (int f = 0; f < 3; f++)
                    {
                        double off = 2.5 + f * 5.0 * open + (2.0 + 3.2 * f) * open *
                            Math.Sin((s / sc) * (0.041 - 0.009 * f) - t * (15 + 5 * f) + f * 2.1);
                        Point q = new(p.X + n.X * off * sc, p.Y + n.Y * off * sc);
                        double tw = 0.55 + 0.45 * N1((s / sc) * 0.05 + f * 3.0 + t * 5.0);
                        double ta = alpha * body * ahead * open * (1 - 0.24 * f) * tw * 0.9;
                        Dot(dc, q, (1.05 + 0.15 * f) * sc, With(Mix(col, Pearl, 0.4), ta));
                        Dot(dc, q, 2.8 * sc, With(col, ta * 0.16));
                    }
                }
            }

            // Specks shaken loose as the head passes.
            double spacing = 34 * sc;
            int count = (int)(len / spacing) + 2;
            for (int i = 0; i < count; i++)
            {
                double h = Hash(i * 1.7 + 1.0), h2 = Hash(i * 3.1 + 5.0);
                if (h2 < 0.42) continue;
                double at = (i + h) * spacing;
                double b = outward ? at - head : head - at;
                if (b < 0 || b > 620 * sc) continue;
                double age = b / (620 * sc);
                double s = Math.Clamp(at + age * 40 * sc * (h - 0.3), 0, len);
                var (p, n) = RailPoint(right, s, W, H, sc);
                double inward = (5 + 10 * h + age * (26 + 58 * h2)) * sc;
                Point q = new(p.X + n.X * inward, p.Y + n.Y * inward);
                double flick = 0.6 + 0.4 * Math.Sin(age * 30 + h * 40);
                double sa = alpha * (1 - age) * (1 - age) * flick * 1.25;
                Color speck = Mix(near, Pearl, 0.5);
                if (outward) speck = Mix(Amber, Mix(WarmFar, Pearl, 0.25), age * 0.7);
                Dot(dc, q, (0.8 + 1.1 * h) * sc, With(speck, sa));
                Dot(dc, q, (2.5 + 2 * h) * sc, With(speck, sa * 0.18));
            }

            // Bright head.
            var (hp, _) = RailPoint(right, head, W, H, sc);
            Color hc = Mix(near, Pearl, 0.75);
            Dot(dc, hp, 22 * sc, With(hc, 0.14 * alpha));
            Dot(dc, hp, 9 * sc, With(hc, 0.42 * alpha));
            Dot(dc, hp, 3.6 * sc, With(Mix(hc, Colors.White, 0.55), 0.95 * alpha));
        }
    }

    // MARK: - Halo, splash and edge light

    public static void DrawHalo(DrawingContext dc, Rect pill, double strength, double warm, double sc)
    {
        if (strength <= 0.002 || double.IsNaN(strength)) return;
        double a = Clamp01(strength);
        Color tone = Mix(Mint, Amber, warm);
        Color edge = Mix(tone, Mix(Teal, WarmMid, warm), 0.35);
        double baseR = PillRadius(pill);
        (double thick, double alpha)[] layers =
        {
            (1.8, 0.88), (5.0, 0.44), (12.0, 0.23), (26.0, 0.11), (48.0, 0.05)
        };
        foreach (var (tt, aa) in layers)
        {
            double th = tt * sc;
            Rect rr = pill;
            rr.Inflate(th * 0.55, th * 0.55);
            double rad = baseR + th * 0.55;
            double alphaTop = Clamp01(a) * aa * (tt < 3 ? 0.85 : 0.75);
            Color top = With(Mix(edge, Pearl, tt < 3 ? 0.45 : 0.05), alphaTop);
            var brush = new LinearGradientBrush { StartPoint = new Point(0.5, 0), EndPoint = new Point(0.5, 1) };
            brush.GradientStops.Add(new GradientStop(top, 0));
            brush.GradientStops.Add(new GradientStop(With(top, alphaTop * 0.55), 0.5));
            brush.GradientStops.Add(new GradientStop(With(top, alphaTop * 0.35), 1));
            brush.Freeze();
            var pen = new Pen(B(With(top, alphaTop)), th) { LineJoin = PenLineJoin.Round };
            dc.DrawGeometry(null, pen, new RectangleGeometry(rr, rad, rad));
        }
    }

    static void DrawHit(DrawingContext dc, Rect pill, LightFrame u, double sc)
    {
        double a = Clamp01(u.HitA);
        if (a <= 0.002) return;
        double R = 66 * sc * Math.Max(0, u.Hit);
        Color tone = Mix(Mint, Sky, 0.55);
        double baseR = PillRadius(pill);
        void Ring(double dist, double thick, double alpha)
        {
            if (alpha <= 0.002) return;
            Rect rr = pill;
            rr.Inflate(dist, dist);
            dc.DrawGeometry(null, new Pen(B(With(Pearl, alpha)), thick * sc) { LineJoin = PenLineJoin.Round },
                new RectangleGeometry(rr, baseR + dist, baseR + dist));
        }
        Ring(R, 2.0, 0.80 * a);
        Ring(R, 7.5, 0.24 * a);
        Ring(R * 0.55, 2.8, 0.32 * a);
        for (int i = 0; i < 20; i++)
        {
            double h = Hash(i * 5.1 + 2.0);
            if (h < 0.35) continue;
            double ang = i / 20.0 * Math.PI * 2 + h * 0.3;
            double rx = pill.Width / 2 + R, ry = pill.Height / 2 + R;
            double spread = 0.7 + 0.7 * h;
            Point q = new(pill.X + pill.Width / 2 + Math.Cos(ang) * rx * spread,
                          pill.Y + pill.Height / 2 + Math.Sin(ang) * ry * spread);
            Color sc2 = Mix(tone, Pearl, 0.65);
            Dot(dc, q, (0.9 + 1.2 * h) * sc, With(sc2, a * 0.9));
            Dot(dc, q, (3.0 + 2 * h) * sc, With(sc2, a * 0.16));
        }
    }

    static void DrawPillEdgeLight(DrawingContext dc, Rect pill, LightFrame u, double sc)
    {
        // A crisp, short-lived white edge line catches the light at arrival and on unplug.
        double edge = Math.Max(u.HitA * 0.85, u.Halo * 0.35 * (u.UnplugA > 0.001 ? 1 : 0));
        if (edge <= 0.002) return;
        Rect rr = pill;
        double rad = PillRadius(pill);
        Color top = With(Pearl, 0.9 * edge);
        var brush = new LinearGradientBrush { StartPoint = new Point(0.5, 0), EndPoint = new Point(0.5, 1) };
        brush.GradientStops.Add(new GradientStop(top, 0));
        brush.GradientStops.Add(new GradientStop(With(top, edge * 0.45), 0.55));
        brush.GradientStops.Add(new GradientStop(With(top, edge * 0.2), 1));
        brush.Freeze();
        dc.DrawGeometry(null, new Pen(brush, 1.5 * sc) { LineJoin = PenLineJoin.Round }, new RectangleGeometry(rr, rad, rad));
    }
}
