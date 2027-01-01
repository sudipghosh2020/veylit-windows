using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;

namespace Veylit;

// The notch pets, drawn in code so they stay sharp at any size and weigh nothing.
// Ported from upstream/src/PetArt.swift: every pet is a small skeleton posed by
// PetPose; behaviour (Pets.cs) only changes those numbers.
public enum PetKind { Cat, Dog, Wolf, Parrot, Bunny, Penguin }

public sealed class PetPose
{
    public double phase;   // how far through a stride, in strides. Never blended
    public double step;    // size of the stride: 0 standing, 1 walking
    public double bound;   // 0 legs take turns, 1 front pair and back pair together
    public double lift;    // off the ground
    public double pitch;   // whole body, radians, + nose up
    public double roll;    // leaning side to side
    public double squash;  // + flatter, - taller
    public double sit, lie, curl, bow, look, drop, reach, shut, mouth, tongue, paw, tail, wag, ears, wing, flap, slide;

    // Moves towards goal the way a body does: limbs settle, small quick things snap.
    public void Ease(PetPose g, double dt)
    {
        double a = 1 - Math.Exp(-dt * 9), b = 1 - Math.Exp(-dt * 34);
        step += (g.step - step) * a; bound += (g.bound - bound) * a; sit += (g.sit - sit) * a;
        lie += (g.lie - lie) * a; curl += (g.curl - curl) * a; bow += (g.bow - bow) * a;
        look += (g.look - look) * a; drop += (g.drop - drop) * a; reach += (g.reach - reach) * a;
        tail += (g.tail - tail) * a; paw += (g.paw - paw) * a; ears += (g.ears - ears) * a;
        wing += (g.wing - wing) * a; slide += (g.slide - slide) * a; tongue += (g.tongue - tongue) * a;
        lift += (g.lift - lift) * b; pitch += (g.pitch - pitch) * b; roll += (g.roll - roll) * b;
        squash += (g.squash - squash) * b; shut += (g.shut - shut) * b; mouth += (g.mouth - mouth) * b;
        wag += (g.wag - wag) * b; flap += (g.flap - flap) * b;
        phase = g.phase;
    }
}

// A tiny WPF drawing wrapper with the same user-space transforms as PetArt's CGContext
// (pet coordinates: origin at its feet, faces right, y goes up).
public sealed class PetPaint
{
    readonly DrawingContext dc;
    Matrix m;
    struct Frame { public Matrix M; public int Clips; }
    readonly List<Frame> stack = new();

    public PetPaint(DrawingContext dc, Matrix initial) { this.dc = dc; m = initial; }

    public void Save() => stack.Add(new Frame { M = m });
    public void Restore()
    {
        if (stack.Count == 0) return;
        var f = stack[^1]; stack.RemoveAt(stack.Count - 1);
        for (int i = 0; i < f.Clips; i++) dc.Pop();
        m = f.M;
    }
    public void Translate(double x, double y)
    {
        var t = Matrix.Identity; t.Translate(x, y); m = Matrix.Multiply(t, m);
    }
    public void Rotate(double radians)
    {
        var t = Matrix.Identity; t.Rotate(radians * 180 / Math.PI); m = Matrix.Multiply(t, m);
    }
    public void Scale(double sx, double sy)
    {
        var t = Matrix.Identity; t.Scale(sx, sy); m = Matrix.Multiply(t, m);
    }
    public void Clip(Geometry local)
    {
        dc.PushTransform(new MatrixTransform(m));
        dc.PushClip(local);
        if (stack.Count > 0)
        {
            var f = stack[^1]; f.Clips += 2; stack[^1] = f;
        }
        else { dc.Pop(); dc.Pop(); }
    }

    public void Fill(Geometry g, Color top, Color bottom)
    {
        var b = g.Bounds;
        if (b.IsEmpty || b.Width <= 0 || b.Height <= 0) return;
        Brush brush;
        if (top == bottom) brush = new SolidColorBrush(top);
        else
        {
            var lg = new LinearGradientBrush
            {
                MappingMode = BrushMappingMode.Absolute,
                StartPoint = new Point(b.Left + b.Width / 2, b.Bottom),
                EndPoint = new Point(b.Left + b.Width / 2, b.Top),
                GradientStops = { new GradientStop(top, 0), new GradientStop(bottom, 1) }
            };
            lg.Freeze();
            brush = lg;
        }
        dc.PushTransform(new MatrixTransform(m));
        dc.DrawGeometry(brush, null, g);
        dc.Pop();
    }

    public void Fill(Geometry g, Color c) => Fill(g, c, c);

    public void Stroke(Geometry g, Color c, double width)
    {
        var pen = new Pen(new SolidColorBrush(c), Math.Max(0.25, width))
        {
            StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round
        };
        pen.Freeze();
        dc.PushTransform(new MatrixTransform(m));
        dc.DrawGeometry(null, pen, g);
        dc.Pop();
    }

    public void Dot(double x, double y, double rx, double ry, Color c) =>
        Fill(new EllipseGeometry(new Point(x, y), Math.Max(0, rx), Math.Max(0, ry)), c);

    public void Dot(double x, double y, double r, Color c) => Dot(x, y, r, r, c);
}

public static class PetArt
{
    public const double BoxMinX = -23, BoxMinY = -3, BoxWidth = 46, BoxHeight = 36;

    public static Color Rgb(uint hex, double a = 1) => Color.FromArgb(
        (byte)Math.Round(Math.Clamp(a, 0, 1) * 255), (byte)(hex >> 16 & 255), (byte)(hex >> 8 & 255), (byte)(hex & 255));

    static double Mix(double a, double b, double t) => a + (b - a) * t;
    static Point Mix(Point a, Point b, double t) => new(Mix(a.X, b.X, t), Mix(a.Y, b.Y, t));
    static Point V(double x, double y) => new(x, y);

    // Small path builder in local pet coordinates.
    sealed class PB
    {
        public readonly PathGeometry G = new() { FillRule = FillRule.Nonzero };
        PathFigure? cur;
        public PB Move(double x, double y) { cur = new PathFigure { StartPoint = V(x, y), IsFilled = true }; G.Figures.Add(cur); return this; }
        public PB Line(double x, double y) { cur!.Segments.Add(new LineSegment(V(x, y), true)); return this; }
        public PB Quad(double cx, double cy, double x, double y) { cur!.Segments.Add(new QuadraticBezierSegment(V(cx, cy), V(x, y), true)); return this; }
        public PB Curve(double c1x, double c1y, double c2x, double c2y, double x, double y)
        { cur!.Segments.Add(new BezierSegment(V(c1x, c1y), V(c2x, c2y), V(x, y), true)); return this; }
        public PB Close() { cur!.IsClosed = true; return this; }
        public Geometry Done() { G.Freeze(); return G; }
    }

    static Geometry Shape(Action<PB> build) { var p = new PB(); build(p); return p.Done(); }

    // A soft limb: circles along a line, joined by straight sides, so it can change thickness.
    static Geometry Chain(IReadOnlyList<Point> pts, IReadOnlyList<double> radii)
    {
        var g = new PathGeometry { FillRule = FillRule.Nonzero };
        for (int i = 0; i < pts.Count - 1; i++)
        {
            var a = pts[i]; var b = pts[i + 1];
            double ra = radii[i], rb = radii[i + 1];
            double dx = b.X - a.X, dy = b.Y - a.Y, d = Math.Sqrt(dx * dx + dy * dy);
            if (d <= Math.Abs(ra - rb) + 0.001)
            {
                Point o = ra > rb ? a : b; double r = Math.Max(ra, rb);
                AddBlob(g, o, r);
                continue;
            }
            double way = Math.Atan2(dy, dx);
            double side = Math.Acos(Math.Clamp((ra - rb) / d, -1, 1));
            var fig = new PathFigure { StartPoint = PointOn(a, ra, way + side), IsClosed = true, IsFilled = true };
            var poly = new List<Point>();
            const int n = 14;
            for (int k = 1; k <= n; k++)
                poly.Add(PointOn(a, ra, Mix(way + side, way - side + 2 * Math.PI, k / (double)n)));
            for (int k = 0; k <= n; k++)
                poly.Add(PointOn(b, rb, Mix(way - side, way + side, k / (double)n)));
            fig.Segments.Add(new PolyLineSegment(poly, true));
            g.Figures.Add(fig);
        }
        g.Freeze();
        return g;
    }

    static Point PointOn(Point c, double r, double angle) => V(c.X + Math.Cos(angle) * r, c.Y + Math.Sin(angle) * r);

    static void AddBlob(PathGeometry g, Point c, double r, int n = 28)
    {
        var fig = new PathFigure { StartPoint = V(c.X + r, c.Y), IsClosed = true, IsFilled = true };
        var poly = new List<Point>();
        for (int k = 1; k < n; k++) poly.Add(PointOn(c, r, k * 2 * Math.PI / n));
        fig.Segments.Add(new PolyLineSegment(poly, true));
        g.Figures.Add(fig);
    }

    static Geometry Circle(double x, double y, double rx, double ry) => new EllipseGeometry(V(x, y), rx, ry);

    // A tail: each joint turns a little more than the last, so it swings like a whip.
    static (Geometry path, Geometry tip) TailPath(Point a, double angle, double bend, double wag, double length, double r0, double r1)
    {
        var pts = new List<Point> { a };
        double heading = angle; const int n = 8;
        for (int i = 1; i <= n; i++)
        {
            double f = i / (double)n;
            heading += bend / n + wag * f * 0.42;
            var l = pts[i - 1];
            pts.Add(V(l.X + Math.Cos(heading) * length / n, l.Y + Math.Sin(heading) * length / n));
        }
        var radii = new double[n + 1];
        for (int i = 0; i <= n; i++)
        {
            double f = i / (double)n;
            radii[i] = Mix(r0, r1, Math.Sin(Math.Min(1, f * 1.25) * Math.PI / 2)) * (f > 0.82 ? 1 - (f - 0.82) * 2.4 : 1);
        }
        return (Chain(pts, radii), Chain(pts.GetRange(6, 3), radii[6..]));
    }

    static void Eye(PetPaint c, double x, double y, double r, double shut, Color? ink = null, Color? lid = null)
    {
        Color i = ink ?? Rgb(0x1B1518), l = lid ?? Rgb(0x1B1518);
        if (shut > 0.6)
        {
            var path = Shape(p => p.Move(x - r, y + 0.15).Quad(x, y - r * 0.9, x + r, y + 0.15));
            c.Stroke(path, l, 0.75);
        }
        else
        {
            double h = r * 1.18 * (1 - shut);
            c.Dot(x, y, r, h, i);
            if (h > 0.6) c.Dot(x + r * 0.32, y + h * 0.42, r * 0.36, r * 0.36, Rgb(0xFFFFFF, 0.95));
        }
    }

    // Where a foot is in its stride: planted and moving back, then lifted and brought forward.
    static Point Foot(double phase, double reach, double lift, double planted = 0.58)
    {
        double f = phase - Math.Floor(phase);
        if (f < planted) return V(Mix(reach, -reach, f / planted), 0);
        double s = (f - planted) / (1 - planted), e = s * s * (3 - 2 * s);
        return V(Mix(-reach, reach, e), Math.Sin(s * Math.PI) * lift);
    }

    // MARK: cat, dog, wolf

    sealed class Quad
    {
        public double length, leg, hip, chest, legWidth, head;
        public Point neck;
        public Color coatTop, coatBottom, far, pale, sock;
        public double stride = 3;
        public static readonly Quad Cat = new() {
            length = 8.4, leg = 3.7, hip = 3.1, chest = 2.8, legWidth = 1.9, head = 4.3, neck = V(2.5, 3.7),
            coatTop = Rgb(0xFFB45C), coatBottom = Rgb(0xEE8A2F), far = Rgb(0xC96C1F), pale = Rgb(0xFFF1DF), sock = Rgb(0xFFF1DF), stride = 2.7
        };
        public static readonly Quad Dog = new() {
            length = 9.0, leg = 3.5, hip = 3.2, chest = 3.4, legWidth = 2.2, head = 4.4, neck = V(2.7, 4.1),
            coatTop = Rgb(0xFFFDF8), coatBottom = Rgb(0xE6DCCF), far = Rgb(0xBFB2A4), pale = Rgb(0xFFFFFF), sock = Rgb(0xFFFFFF), stride = 3.3
        };
        public static readonly Quad Wolf = new() {
            length = 10.2, leg = 4.6, hip = 3.1, chest = 3.7, legWidth = 2.0, head = 4.1, neck = V(3.3, 3.5),
            coatTop = Rgb(0x9FB0C6), coatBottom = Rgb(0x6B7D96), far = Rgb(0x4C5B71), pale = Rgb(0xEEF3F9), sock = Rgb(0xD5DEE9), stride = 3.6
        };
    }

    public static void Draw(PetPaint c, PetKind kind, PetPose p)
    {
        c.Save();
        c.Translate(0, p.lift);
        if (kind != PetKind.Penguin) c.Rotate(p.roll * 0.6);
        c.Scale(1 + p.squash * 0.5, 1 - p.squash);
        switch (kind)
        {
            case PetKind.Cat: QuadDraw(Quad.Cat, p, c); break;
            case PetKind.Dog: QuadDraw(Quad.Dog, p, c); break;
            case PetKind.Wolf: QuadDraw(Quad.Wolf, p, c); break;
            case PetKind.Bunny: Bunny(p, c); break;
            case PetKind.Parrot: Parrot(p, c); break;
            case PetKind.Penguin: Penguin(p, c); break;
        }
        c.Restore();
    }

    static void QuadDraw(Quad q, PetPose p, PetPaint c)
    {
        bool isCat = q.length == 8.4, isDog = q.length == 9.0;
        var hip = V(-q.length / 2, q.leg + q.hip * 0.62);
        var chest = V(q.length / 2, q.leg + q.chest * 0.62);
        double sway = p.step * Math.Sin(p.phase * 4 * Math.PI) * 0.32;
        hip.Y += sway; chest.Y -= sway;
        double s = p.sit, l = Math.Max(p.lie, p.curl);
        hip = Mix(hip, V(-q.length * 0.30, q.hip * 0.98), s);
        chest = Mix(chest, V(q.length * 0.17, q.leg + q.chest * 1.28), s);
        hip = Mix(hip, V(-q.length * 0.44, q.hip * 0.95), l);
        chest = Mix(chest, V(q.length * 0.42, q.chest * 0.92), l);
        hip = Mix(hip, V(-q.length * 0.26, q.hip * 1.12), p.curl);
        chest = Mix(chest, V(q.length * 0.20, q.chest * 1.0), p.curl);
        chest.Y = Mix(chest.Y, q.chest * 0.98, p.bow); chest.X += p.bow * 1.4;
        hip.Y += p.bow * 0.7;
        if (p.pitch != 0)
        {
            var m = Mix(hip, chest, 0.35);
            double cs = Math.Cos(p.pitch), sn = Math.Sin(p.pitch);
            Point Turn(Point a) => V(m.X + (a.X - m.X) * cs - (a.Y - m.Y) * sn, m.Y + (a.X - m.X) * sn + (a.Y - m.Y) * cs);
            hip = Turn(hip); chest = Turn(chest);
        }

        // Tail, behind everything.
        var root = V(hip.X - q.hip * 0.72, hip.Y + q.hip * 0.42);
        if (p.curl < 0.5)
        {
            (Geometry path, Geometry tip) t;
            if (isCat) t = TailPath(root, 2.75 - p.tail * 1.0 + s * 0.35, -1.5 - p.tail * 0.5, p.wag, 11.5, 1.15, 0.95);
            else if (isDog) t = TailPath(root, 2.35 - p.tail * 0.6, -1.0, p.wag, 7.4, 1.35, 1.15);
            else t = TailPath(root, 3.75 - p.tail * 1.15, -0.35, p.wag, 9.6, 1.3, 2.25);
            c.Fill(t.path, isDog ? Rgb(0xA9673A) : q.coatTop, isDog ? Rgb(0x8E512B) : q.coatBottom);
            var tipTop = isCat ? Rgb(0xD9741F) : q.pale; var tipBot = isCat ? Rgb(0xC9641A) : q.pale;
            c.Fill(t.tip, tipTop, tipBot);
        }

        void Leg(bool front, int side)
        {
            bool near = side == 1; double turn = near ? 0.0 : 0.5;
            var own = front ? chest : hip;
            double phase = p.phase + Mix(front ? turn + 0.25 : turn, front ? 0.42 + turn * 0.16 : turn * 0.16, p.bound);
            var g = Foot(phase, q.stride * p.step * Mix(1, 1.5, p.bound), 2.1 * p.step);
            double dx = (front ? 0.7 : -0.5) + (near ? 0.55 : -0.75);
            var top = V(own.X + dx, own.Y - (front ? q.chest : q.hip) * 0.30);
            var toe = V(own.X + dx + (front ? 0.2 : -0.1) + g.X, 0.85 + g.Y);
            if (p.lift > 0.4) { toe.X += (front ? 1 : -1) * Math.Min(2.6, p.lift * 0.5); toe.Y += Math.Min(1.6, p.lift * 0.3); }
            if (front)
            {
                toe.X = Mix(toe.X, chest.X + (near ? 1.5 : 0.5), s);
                toe.X = Mix(toe.X, chest.X + 3.4 + (near ? 0.5 : -0.4), Math.Max(l, p.bow));
                if (near && p.paw > 0) toe = Mix(toe, V(chest.X + q.neck.X + 2.2, chest.Y + 1.4), p.paw);
            }
            else
            {
                toe.X = Mix(toe.X, hip.X + 3.5 + (near ? 0.3 : -0.5), Math.Max(s, l));
                top = Mix(top, V(hip.X + 0.4, hip.Y * 0.8), Math.Max(s, l));
            }
            double bend = (front ? 0.35 : -0.75) * (1 - Math.Max(s, l)) + g.Y * (front ? 0.55 : -0.25);
            var knee = V((top.X + toe.X) / 2 + bend, (top.Y + toe.Y) / 2 + 0.15);
            double w = q.legWidth / 2;
            var limb = Chain(new[] { top, knee, toe }, new[] { w * 1.25, w * 1.02, w * 0.92 });
            if (near) c.Fill(limb, q.coatBottom, q.coatBottom); else c.Fill(limb, q.far, q.far);
            var sock = near ? q.sock : q.far;
            c.Fill(Chain(new[] { Mix(knee, toe, 0.72), toe }, new[] { w * 0.98, w * 0.98 }), sock, sock);
            c.Dot(toe.X + 0.45, toe.Y - 0.12, w * 1.22, w * 0.86, sock);
        }

        Leg(false, 0); Leg(true, 0);

        // Body.
        var mid = V((hip.X + chest.X) / 2, (hip.Y + chest.Y) / 2 + 0.15 + p.curl * 0.7);
        var body = Chain(new[] { hip, mid, chest }, new[] { q.hip, (q.hip + q.chest) / 2 * (isCat ? 0.93 : 0.95) + p.curl * 0.5, q.chest });
        if (s < 0.5 && l < 0.5) Leg(false, 1);
        c.Fill(body, q.coatTop, q.coatBottom);
        c.Save(); c.Clip(body);
        if (isCat)
        {
            var stripes = new PB();
            for (int i = 0; i < 3; i++)
            {
                var a = Mix(hip, chest, 0.12 + i * 0.27);
                double nx = -(chest.Y - hip.Y), ny = chest.X - hip.X, n = Math.Max(0.01, Math.Sqrt(nx * nx + ny * ny));
                stripes.Move(a.X + nx / n * 4, a.Y + ny / n * 4).Line(a.X + nx / n * 0.9 - 0.3, a.Y + ny / n * 0.9);
            }
            c.Stroke(stripes.Done(), Rgb(0xD06C1C, 0.85), 0.95);
        }
        else if (isDog)
        {
            c.Dot(Mix(hip.X, chest.X, 0.22), Mix(hip.Y, chest.Y, 0.22) + 1.6, 3.3, 2.5, Rgb(0xA9673A));
        }
        else
        {
            var saddle = Chain(new[] { V(hip.X, hip.Y + 2.4), V(mid.X, mid.Y + 2.6), V(chest.X, chest.Y + 2.9) }, new[] { 1.5, 1.7, 1.9 });
            c.Fill(saddle, Rgb(0x5C6D86, 0.9), Rgb(0x5C6D86, 0.55));
        }
        c.Dot(chest.X + 1.5, chest.Y - 1.1, 2.4, 2.9, isCat ? Rgb(0xFFF1DF, 0.95) : q.pale);
        c.Restore();
        if (s >= 0.5 || l >= 0.5)
        {
            Leg(false, 1);
            c.Dot(hip.X + 0.7, hip.Y - 0.1, q.hip * 0.92, q.hip * 0.95, q.coatBottom);
        }
        Leg(true, 1);
        if (p.curl >= 0.5)
        {
            var wrap = Chain(new[] { V(hip.X - 2.2, 2.2), V(hip.X + 0.5, 1.2), V(chest.X, 1.0), V(chest.X + 3, 1.5) },
                isCat ? new[] { 1.1, 1.15, 1.1, 0.9 } : new[] { 1.3, 1.8, 1.8, 1.2 });
            c.Fill(wrap, isDog ? Rgb(0xA9673A) : q.coatTop, isDog ? Rgb(0x8E512B) : q.coatBottom);
        }

        // Head.
        var h = V(chest.X + q.neck.X + p.reach, chest.Y + q.neck.Y - p.drop);
        h.X = Mix(h.X, chest.X + q.neck.X * 0.55, s); h.Y = Mix(h.Y, chest.Y + q.neck.Y * 0.98 - p.drop, s);
        h = Mix(h, V(chest.X + 2.8, q.head * 0.86), Math.Max(0, l - s * 0.2) * (0.45 + 0.55 * p.shut));
        h = Mix(h, V(chest.X + 1.9, q.head * 0.92), p.curl);
        h.Y = Math.Max(h.Y, q.head * 0.80);
        if (!isCat || s > 0.2)
        {
            var neck = Chain(new[] { V(chest.X + 0.3, chest.Y + 0.5), h }, new[] { q.chest * 0.78, q.head * 0.62 });
            c.Fill(neck, q.coatTop, q.coatBottom);
        }
        if (isDog && p.curl < 0.5)
        {
            var n = Mix(V(chest.X + 0.3, chest.Y + 0.5), h, 0.42);
            var collar = Shape(b => b.Move(n.X - 2.3, n.Y + 0.9).Quad(n.X + 0.6, n.Y - 1.1, n.X + 2.5, n.Y - 1.0));
            c.Stroke(collar, Rgb(0xF0483E), 1.25);
            c.Dot(n.X + 1.9, n.Y - 1.8, 0.75, 0.75, Rgb(0xFFCF4A));
        }
        c.Save(); c.Translate(h.X, h.Y); c.Rotate(p.look);
        if (isCat) CatHead(q, p, c); else if (isDog) DogHead(q, p, c); else WolfHead(q, p, c);
        c.Restore();
        if (p.paw > 0.5) Leg(true, 1);
    }

    static void Ear(PetPaint c, double x, double y, double w, double h, double lean, Color a, Color? inner)
    {
        Geometry Tri(double k) => Shape(p => p
            .Move(x - w * k, y)
            .Quad(x - w * 0.72 * k + lean * 0.4, y + h * 0.72 * k, x + lean, y + h * k)
            .Quad(x + w * 0.8 * k + lean * 0.4, y + h * 0.62 * k, x + w * k, y - 0.3)
            .Close());
        c.Fill(Tri(1), a, a);
        if (inner is Color i) c.Fill(Tri(0.55), i, i);
    }

    static void CatHead(Quad q, PetPose p, PetPaint c)
    {
        double e = p.ears * 0.5;
        Ear(c, -2.0, 2.3, 1.75, 3.7, -0.7 + e, q.coatBottom, Rgb(0xF7A7A0));
        Ear(c, 2.0, 2.4, 1.75, 3.7, 0.6 + e, q.coatTop, Rgb(0xFFBFB6));
        c.Fill(Circle(0, 0, 4.55, 3.85), q.coatTop, q.coatBottom);
        var marks = new PB();
        foreach (double x in new[] { -0.6, 0.6, 1.8 }) marks.Move(x, 3.55).Line(x + 0.05, 2.3);
        c.Stroke(marks.Done(), Rgb(0xD06C1C), 0.8);
        c.Dot(1.5, -1.5, 2.25, 1.6, q.pale);
        Eye(c, -0.75, 0.35, 0.92, p.shut); Eye(c, 3.05, 0.35, 0.86, p.shut);
        c.Dot(1.45, -0.72, 0.62, 0.45, Rgb(0xF0797A));
        if (p.mouth > 0.15) c.Dot(1.5, -1.95, 0.75, 0.95 * p.mouth, Rgb(0x8C2F39));
        if (p.tongue > 0.1) c.Dot(1.7, -2.1 - 0.5 * p.tongue, 0.7, 0.9 * p.tongue, Rgb(0xFF8FA0));
        var whisk = new PB();
        foreach (var (y, d) in new[] { (-0.9, 0.45), (-1.6, -0.35) })
        {
            whisk.Move(-1.0, y).Line(-4.6, y + d); whisk.Move(3.6, y).Line(6.0, y + d);
        }
        c.Stroke(whisk.Done(), Rgb(0xFFFFFF, 0.55), 0.32);
    }

    static void DogHead(Quad q, PetPose p, PetPaint c)
    {
        var brown = Rgb(0xA9673A); var dark = Rgb(0x8E512B);
        void Flop(double x, double side, Color a, Color b)
        {
            double up = p.ears * 2.6;
            var g = Chain(new[] { V(x, 2.9), V(x + side * 1.7, 1.9 + up * 0.7), V(x + side * 2.1, -1.3 + up * 1.6) }, new[] { 1.2, 1.55, 1.35 });
            c.Fill(g, a, b);
        }
        Flop(2.5, 0.75, dark, dark);
        c.Fill(Circle(0, 0.1, 4.3, 3.95), q.coatTop, q.coatBottom);
        c.Save(); c.Clip(Circle(0, 0.1, 4.3, 3.95));
        c.Dot(-2.1, 1.5, 3.1, 3.1, brown);
        c.Dot(4.0, 1.9, 1.7, 2.6, brown);
        c.Restore();
        if (p.mouth > 0.1) c.Dot(3.1, -2.2 - p.mouth * 0.5, 1.6, 1.0 + p.mouth * 0.4, Rgb(0x7D2C34));
        if (p.tongue > 0.1)
        {
            var tongue = Chain(new[] { V(3.2, -2.1), V(3.5, -2.6 - 2.0 * p.tongue) }, new[] { 0.85, 0.95 });
            c.Fill(tongue, Rgb(0xFF93A2), Rgb(0xF4697D));
        }
        c.Fill(Circle(3.0, -0.95, 2.75, 1.85), Rgb(0xFFFFFF), Rgb(0xEFE7DC));
        c.Dot(4.85, -0.05, 1.0, 0.8, Rgb(0x2A1F22)); c.Dot(5.0, 0.25, 0.3, 0.18, Rgb(0xFFFFFF, 0.7));
        Eye(c, -0.35, 0.85, 0.95, p.shut, lid: Rgb(0x2A1A12)); Eye(c, 3.1, 1.3, 0.85, p.shut, lid: Rgb(0x2A1A12));
        Flop(-2.3, -0.85, brown, dark);
    }

    static void WolfHead(Quad q, PetPose p, PetPaint c)
    {
        double e = p.ears * 0.6;
        Ear(c, -1.0, 2.3, 1.45, 4.0, -0.5 + e, Rgb(0x4C5B71), null);
        Ear(c, 1.5, 2.2, 1.45, 4.0, 0.1 + e, q.coatBottom, Rgb(0x3F4C60));
        foreach (var (x, y, r) in new[] { (-3.1, -1.2, 2.0), (-2.2, -2.5, 1.9), (-3.3, 0.6, 1.8) }) c.Dot(x, y, r, r, q.coatBottom);
        c.Fill(Circle(0, 0, 3.95, 3.45), q.coatTop, q.coatBottom);
        c.Dot(-0.7, -1.9, 2.7, 1.5, q.pale);
        double open = p.mouth;
        if (open > 0.1)
        {
            var jaw = Shape(b => b.Move(1.2, -1.4).Line(6.0, -1.6 - open * 1.6).Quad(3.6, -4.2, 1.0, -3.2).Close());
            c.Fill(jaw, Rgb(0xDCE5EF), Rgb(0xC3CEDB)); c.Dot(3.2, -1.7 - open * 0.4, 1.9, 0.75 * open, Rgb(0x7D2C34));
        }
        var muzzle = Shape(m => m.Move(1.4, 1.5).Quad(4.2, 1.0, 7.1, -0.3).Quad(7.4, -1.6, 5.9, -1.75).Quad(3.4, -2.6, 0.8, -2.4).Close());
        c.Fill(muzzle, q.coatTop, q.pale);
        c.Dot(6.75, -0.35, 0.92, 0.74, Rgb(0x20242C)); c.Dot(6.9, -0.08, 0.28, 0.16, Rgb(0xFFFFFF, 0.6));
        c.Dot(1.55, 0.65, 1.25, 0.95, Rgb(0xE8EEF6, 0.85));
        if (p.shut > 0.6) Eye(c, 1.6, 0.6, 0.85, p.shut);
        else
        {
            c.Dot(1.6, 0.6, 0.9, 0.85 * (1 - p.shut), Rgb(0xFFC53D)); c.Dot(1.8, 0.6, 0.46, 0.6 * (1 - p.shut), Rgb(0x1B1518)); c.Dot(1.95, 0.85, 0.2, 0.2, Rgb(0xFFFFFF));
        }
    }

    // MARK: bunny

    static void Bunny(PetPose p, PetPaint c)
    {
        var top = Rgb(0xF3EBF4); var low = Rgb(0xCDBFD3); var far = Rgb(0xA797AF); var pale = Rgb(0xFFFBFF); var pink = Rgb(0xF6A9B8);
        double s = p.sit, air = Math.Min(1, p.lift / 3);
        var hip = V(-2.6, 4.0); var chest = V(2.2, 4.3 + s * 2.6);
        hip.X += s * 1.0; chest.X -= s * 1.6;
        double cs = Math.Cos(p.pitch), sn = Math.Sin(p.pitch);
        Point Turn(Point a) => V(a.X * cs - (a.Y - 4) * sn, 4 + a.X * sn + (a.Y - 4) * cs);
        hip = Turn(hip); chest = Turn(chest); hip.Y -= p.lie * 0.6; chest.Y -= p.lie * 1.4;
        c.Dot(hip.X - 3.8, hip.Y + 0.7 + p.wag, 1.75, 1.75, pale);
        void Back(bool near)
        {
            double o = near ? 0.4 : -0.7; var col = near ? low : far;
            var heel = Mix(V(hip.X - 0.6 + o, 1.0), V(hip.X - 3.4 + o, hip.Y - 3.0), air);
            var toe = Mix(V(heel.X + 3.4, 0.85), V(heel.X - 2.0, heel.Y - 1.2), air);
            c.Fill(Chain(new[] { V(hip.X + o * 0.4, hip.Y - 0.6), heel }, new[] { 1.7, 1.0 }), col, col);
            c.Fill(Chain(new[] { heel, toe }, new[] { 0.95, 0.9 }), near ? pale : far, near ? pale : far);
        }
        void Front(bool near)
        {
            double o = near ? 0.5 : -0.5; var col = near ? low : far;
            var toe = Mix(V(chest.X + 0.9 + o, 0.85), V(chest.X + 3.0 + o, chest.Y - 2.6), air);
            toe = Mix(toe, V(chest.X + 1.9 + o, chest.Y - 0.6), Math.Max(s * 0.9, 0) * (1 - p.paw));
            toe = Mix(toe, V(chest.X + 3.0 + o, chest.Y + 2.1), p.paw);
            c.Fill(Chain(new[] { V(chest.X + 0.6 + o * 0.5, chest.Y - 0.9), toe }, new[] { 1.05, 0.85 }), col, near ? pale : far);
        }
        Back(false); Front(false);
        var body = Chain(new[] { hip, chest }, new[] { 3.75, 2.95 });
        c.Fill(body, top, low);
        c.Save(); c.Clip(body); c.Dot(chest.X + 1.4, chest.Y - 1.2, 2.2, 2.9, pale); c.Restore();
        c.Dot(hip.X + 0.3, hip.Y - 0.7, 2.7, 2.6, low); c.Dot(hip.X + 0.2, hip.Y - 0.3, 2.5, 2.3, Rgb(0xDDD1E1));
        Back(true);

        var h = V(chest.X + 2.3 + p.reach - s * 0.6 - p.lie * 0.2, chest.Y + 3.6 - p.drop);
        c.Save(); c.Translate(h.X, h.Y); c.Rotate(p.look);
        void Lug(double x, double a, Color col, bool inner)
        {
            double ang = 1.75 - p.ears * 1.05 + a; var root = V(x, 2.6);
            var tip = V(root.X + Math.Cos(ang) * 7.4, root.Y + Math.Sin(ang) * 7.4);
            var bend = V(root.X + Math.Cos(ang - 0.16) * 4, root.Y + Math.Sin(ang - 0.16) * 4);
            c.Fill(Chain(new[] { root, bend, tip }, new[] { 0.95, 1.55, 0.85 }), col, col);
            if (inner) c.Fill(Chain(new[] { Mix(root, bend, 0.35), bend, Mix(bend, tip, 0.7) }, new[] { 0.4, 0.8, 0.4 }), pink, pink);
        }
        Lug(-0.1, -0.22, low, false); Lug(-1.3, 0.16, top, true);
        c.Fill(Circle(0, 0, 4.0, 3.55), top, low);
        c.Dot(2.4, -1.25, 1.95, 1.5, pale);
        c.Dot(0.35, -1.35, 1.1, 0.7, Rgb(0xF9B9C6, 0.75));
        Eye(c, 1.0, 0.55, 1.0, p.shut, ink: Rgb(0x2B1B2C), lid: Rgb(0x4A3650));
        c.Dot(3.75, -0.45 + p.mouth * 0.35, 0.62, 0.48, Rgb(0xEF7C93));
        c.Restore();
        Front(true);
    }

    // MARK: parrot

    static void Parrot(PetPose p, PetPaint c)
    {
        var red = Rgb(0xFF5A4B); var deep = Rgb(0xD92F33); var yellow = Rgb(0xFFC93C); var blue = Rgb(0x3D8BFF); var navy = Rgb(0x2560D6);
        double fly = p.wing;
        c.Save();
        c.Translate(0, 7.2); c.Rotate(-fly * 0.95 + p.pitch + p.roll * 0.3); c.Translate(0, -7.2);
        void Wing(bool near)
        {
            var root = V(0.4, 9.0); double beat = p.flap * 1.0 + (near ? 0 : 0.18);
            for (int i = 5; i >= 0; i--)
            {
                double f = i / 5.0, ang = Math.PI + 0.95 - (beat + 0.35) * 1.15 - f * 0.62 * fly, len = (11.0 - f * 4.0) * (0.35 + 0.65 * fly);
                var tip = V(root.X + Math.Cos(ang) * len, root.Y + Math.Sin(ang) * len);
                var a = near ? (f < 0.35 ? blue : f < 0.7 ? yellow : red) : navy;
                c.Fill(Chain(new[] { root, Mix(root, tip, 0.55), tip }, new[] { 1.6, 1.75, 0.8 }), a, near ? (f < 0.35 ? navy : a) : navy);
            }
            c.Dot(root.X, root.Y, 2.2, 2.0, near ? red : navy);
        }
        if (fly > 0.25) Wing(false);
        foreach (var (dx, len, col) in new[] { (-0.6, 8.6, navy), (0.1, 7.8, blue), (0.8, 6.4, deep) })
        {
            double a = 4.05 + p.tail * 0.35 + p.wag * 0.2 - fly * 0.55;
            c.Fill(Chain(new[] { V(-1.4 + dx, 5.2), V(-1.4 + dx + Math.Cos(a) * len, Math.Max(0.7 - fly * 6, 5.2 + Math.Sin(a) * len)) }, new[] { 1.35, 0.75 }), col, col);
        }
        if (fly < 0.6)
        {
            foreach (var (x, o) in new[] { (-0.6, 0.5), (1.4, 0.0) })
            {
                var g = Foot(p.phase + o, 1.5 * p.step, 1.6 * p.step);
                var legs = Shape(b => b.Move(x, 3.4).Line(x + g.X, 0.6 + g.Y).Move(x + g.X - 0.9, 0.5 + g.Y).Line(x + g.X + 1.4, 0.5 + g.Y));
                c.Stroke(legs, Rgb(0x8D93A3), 1.0);
            }
        }
        c.Fill(Chain(new[] { V(-0.5, 5.2), V(0.5, 8.3), V(1.0, 10.6) }, new[] { 3.0, 3.35, 2.7 }), red, deep);
        if (fly <= 0.25)
        {
            var w = V(-0.9, 8.9);
            c.Fill(Chain(new[] { w, V(-2.1, 6.0), V(-3.3, 3.0) }, new[] { 2.15, 2.0, 0.8 }), blue, navy);
            c.Fill(Chain(new[] { w, V(-1.6, 6.8) }, new[] { 2.0, 1.65 }), yellow, Rgb(0xF0A92B));
            c.Fill(Chain(new[] { V(-0.8, 9.4), V(-1.1, 8.2) }, new[] { 1.95, 1.75 }), red, deep);
        }
        else Wing(true);
        c.Restore();

        // The head stays level while the body tips, the way a bird's does.
        double t = -fly * 0.95 + p.pitch; var r = V(1.4 + p.reach, 5.6 - p.drop);
        c.Save();
        c.Translate(r.X * Math.Cos(t) - r.Y * Math.Sin(t), 7.2 + r.X * Math.Sin(t) + r.Y * Math.Cos(t)); c.Rotate(p.look);
        if (p.ears > 0.2)
            foreach (var (a, l) in new[] { (2.2, 3.6), (1.9, 4.2), (1.6, 3.6) })
                c.Fill(Chain(new[] { V(-0.8, 2.4), V(-0.8 + Math.Cos(a) * l * p.ears, 2.4 + Math.Sin(a) * l * p.ears) }, new[] { 0.9, 0.5 }), yellow, yellow);
        c.Fill(Circle(0, 0, 3.6, 3.45), red, deep);
        var lowerBeak = Shape(b => b.Move(2.3, -0.9).Quad(4.0, -0.8 - p.mouth * 0.4, 4.6, -2.0 - p.mouth * 1.3).Quad(3.2, -3.1 - p.mouth, 1.9, -2.5).Close());
        c.Fill(lowerBeak, Rgb(0x3A3F4C), Rgb(0x262A34));
        var upperBeak = Shape(b => b.Move(2.2, 1.7).Curve(5.0, 2.2, 6.4, -0.2, 5.5, -2.4).Quad(4.2, -0.9, 2.3, -1.0).Close());
        c.Fill(upperBeak, Rgb(0xFFF6E6), Rgb(0xE9D8BC));
        c.Dot(1.25, 0.1, 1.85, 1.75, Rgb(0xFFF9F2));
        Eye(c, 1.15, 0.45, 0.88, p.shut);
        c.Restore();
    }

    // MARK: penguin

    static void Penguin(PetPose p, PetPaint c)
    {
        var top = Rgb(0x6E88B4); var low = Rgb(0x465C86); var dark = Rgb(0x3A4D73); var white = Rgb(0xFFFFFF); var cream = Rgb(0xDDE7F5); var orange = Rgb(0xFFA62E);
        double g = p.slide;
        void Feet(Point at)
        {
            foreach (var (x, o) in new[] { (-1.7, 0.0), (1.7, 0.5) })
            {
                var f = Foot(p.phase + o, 1.7 * p.step, 1.5 * p.step);
                c.Dot(at.X + x + f.X + 0.5, at.Y + 0.75 + f.Y, 1.85, 0.85, orange);
            }
        }
        if (g < 0.5) Feet(V(0, 0));
        c.Save();
        c.Rotate(p.roll + p.pitch);
        c.Translate(-g * 5.8, g * 3.7); c.Rotate(-g * Math.PI / 2 * 0.97);
        if (g >= 0.5)
            foreach (double x in new[] { -1.3, 1.5 })
                c.Fill(Chain(new[] { V(x, 1.0), V(x + 0.2, -1.4 + p.wag * 1.4 * (x > 0 ? 1 : -1)) }, new[] { 0.95, 1.15 }), orange, orange);
        c.Dot(-3.1, 1.7, 1.5, 0.9, dark);
        void Flipper(bool near)
        {
            double a = near ? -(1.95 - p.flap * 1.25 - g * 0.1) : -(1.2 + p.flap * 1.2), x = near ? -2.5 : 3.5;
            c.Fill(Chain(new[] { V(x, 8.6), V(x + Math.Cos(a) * 5.2, 8.6 + Math.Sin(a) * 5.2) }, new[] { 1.25, 0.75 }), near ? dark : low, dark);
        }
        Flipper(false);
        var body = Chain(new[] { V(0, 4.9), V(0.1, 8.2), V(0.5, 12.3) }, new[] { 4.5, 4.1, 3.45 });
        c.Fill(body, top, low);
        c.Save(); c.Clip(body);
        c.Fill(Chain(new[] { V(1.7, 4.2), V(1.9, 8.3) }, new[] { 3.75, 3.1 }), white, cream);
        c.Restore();
        c.Translate(0.5, 12.4 - p.drop); c.Rotate(p.look + g * 1.42);
        c.Dot(0, 0, 3.6, 3.45, low); c.Fill(Circle(0, 0.1, 3.6, 3.45), top, low);
        c.Dot(1.55, -0.55, 2.0, 2.0, white); c.Dot(0.55, -1.0, 1.0, 0.75, Rgb(0xFFC2A8, 0.9));
        Eye(c, 1.35, 0.35, 0.92, p.shut);
        if (p.mouth > 0.1)
        {
            var lower = Shape(b => b.Move(2.7, -0.9).Line(5.0, -1.2 - p.mouth * 1.1).Line(2.5, -1.7).Close());
            c.Fill(lower, Rgb(0xE58A1C), Rgb(0xE58A1C));
        }
        var beak = Shape(b => b.Move(2.8, 0.45).Quad(5.0, 0.2, 5.9, -0.85).Quad(4.0, -1.3, 2.6, -1.2).Close());
        c.Fill(beak, Rgb(0xFFBE55), orange);
        c.Restore();
        c.Save(); c.Rotate(p.roll + p.pitch); c.Translate(-g * 5.8, g * 3.7); c.Rotate(-g * Math.PI / 2 * 0.97); Flipper(true); c.Restore();
    }
}
