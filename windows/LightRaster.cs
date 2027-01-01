using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Veylit;

// The wake animations are a direct port of the LightRenderer fragment shader in
// LivingLight.swift (silk / ripple / sunrise + halo). They are evaluated per pixel on the
// CPU into a half-resolution buffer and drawn scaled up; the effects are soft glows and
// dark veils, so the upscale is invisible and keeps a full-screen pass under a few ms.
static partial class LightArt
{
    const float PI = 3.14159265f;
    static WriteableBitmap? lightBitmap;
    static int[] lightPixels = Array.Empty<int>();
    static int lightW, lightH;

    static WriteableBitmap EnsureLightBitmap(int bw, int bh)
    {
        if (lightBitmap == null || lightW != bw || lightH != bh)
        {
            lightW = bw; lightH = bh;
            lightBitmap = new WriteableBitmap(bw, bh, 96, 96, PixelFormats.Pbgra32, null);
            lightPixels = new int[bw * bh];
        }
        return lightBitmap;
    }

    static float Hash(float n) { float v = MathF.Sin(n) * 43758.5453f; return v - MathF.Floor(v); }
    static float N1(float x)
    {
        float i = MathF.Floor(x), f = x - i;
        f = f * f * (3 - 2 * f);
        return Hash(i) + (Hash(i + 1) - Hash(i)) * f;
    }
    static float Sat(float x) => x < 0 ? 0 : x > 1 ? 1 : x;
    static float Step(float a, float b, float x)
    {
        float t = Sat((x - a) / (b - a));
        return t * t * (3 - 2 * t);
    }
    static float Mix(float a, float b, float k) => a + (b - a) * k;
    static float Dot3(float x, float y, float z) => x * x + y * y + z * z;

    // soap-bubble film colour
    static void Film(float x, out float r, out float g, out float b)
    {
        r = Mix(0.96f, 0.5f + 0.5f * MathF.Cos(2 * PI * (x + 0.00f)), 0.72f);
        g = Mix(0.99f, 0.5f + 0.5f * MathF.Cos(2 * PI * (x + 0.33f)), 0.72f);
        b = Mix(1.00f, 0.5f + 0.5f * MathF.Cos(2 * PI * (x + 0.62f)), 0.72f);
    }

    const float MintR = 0.36f, MintG = 0.98f, MintB = 0.68f;
    const float PearlR = 0.96f, PearlG = 0.99f, PearlB = 1.00f;
    const float SkyR = 0.42f, SkyG = 0.70f, SkyB = 1.00f;
    const float AmberR = 1.00f, AmberG = 0.60f, AmberB = 0.20f;

    struct Params
    {
        public float W, H, pillX, pillY, pillW, pillH, pillR, t, g, halo, hitA, hit, warm;
        public float qyOff; // pill centre y
    }

    static void Silk(float px, float py, in Params u, out float lr, out float lg, out float lb, out float alpha)
    {
        float qx = px - u.pillX, qy = py - u.qyOff;
        float H = u.H, g = u.g, t = u.t;
        float live = Step(0, 0.10f, g);
        float a = Mix(H * 2.4f, H * 0.04f, Step(0, 0.8f, g));
        float vx = qx, vy = qy + a;
        float len = MathF.Sqrt(vx * vx + vy * vy) - a;
        float s = MathF.Atan2(vx, vy) * (a + H * 0.5f) / H;
        float reach = MathF.Sqrt(MathF.Max(u.pillX, u.W - u.pillX) * MathF.Max(u.pillX, u.W - u.pillX) + (H + a) * (H + a)) - a;
        float lag = (N1(s * 5f + 3f) - 0.5f) * 0.17f * MathF.Sin(PI * g);
        float phi = s * 30f + 4f * N1(s * 7f + t * 0.5f) + t * 1.6f + len * 0.0022f;
        float f1 = MathF.Sin(phi), f2 = MathF.Sin(phi * 2.31f + 1.3f + t);
        float hem = (reach + 90f) * (1f - Sat(g + lag)) + (f1 * 17f + f2 * 6f) * (1f - g * 0.7f) * live;
        float d = hem - len, over = Step(-1.2f, 1.2f, d);
        float lit = 0.5f + 0.5f * MathF.Cos(phi - 0.9f) + 0.18f * MathF.Cos(phi * 2.31f + 0.4f);
        float sat = MathF.Pow(MathF.Max(0f, MathF.Cos(phi * 0.5f + 0.35f + len * 0.0014f)), 42f);
        float up = MathF.Exp(-MathF.Max(d, 0f) / (H * 0.30f));
        Film(s * 0.9f + len * 0.0011f + t * 0.25f, out float fr, out float fg, out float fb);
        float thin = (0.10f + 0.34f * up) * Sat(lit) * live, gone = Step(1.0f, 0.90f, g);
        float cl = lit * lit * 0.85f;
        float clothR = 0.010f + cl * Mix(0.030f, 0.16f, up);
        float clothG = 0.014f + cl * Mix(0.042f, 0.22f, up);
        float clothB = 0.030f + cl * Mix(0.090f, 0.42f, up);
        float satK = sat * (0.10f + 0.55f * up);
        lr = (clothR + satK * fr) * over * live;
        lg = (clothG + satK * fg) * over * live;
        lb = (clothB + satK * fb) * over * live;

        // hem splits light a little: three channels sit slightly apart
        float hdR = MathF.Abs(d - 1.6f), hdG = MathF.Abs(d), hdB = MathF.Abs(d + 1.6f);
        float wr = MathF.Exp(-hdR / 1.7f) * 1.25f + MathF.Exp(-hdR / 9f) * 0.42f * fr + MathF.Exp(-hdR / 42f) * 0.20f * SkyR;
        float wg = MathF.Exp(-hdG / 1.7f) * 1.25f + MathF.Exp(-hdG / 9f) * 0.42f * fg + MathF.Exp(-hdG / 42f) * 0.20f * SkyG;
        float wb = MathF.Exp(-hdB / 1.7f) * 1.25f + MathF.Exp(-hdB / 9f) * 0.42f * fb + MathF.Exp(-hdB / 42f) * 0.20f * SkyB;
        lr += wr * live; lg += wg * live; lb += wb * live;

        float under = MathF.Max(-d, 0f);
        float ray = MathF.Pow(0.5f + 0.5f * MathF.Sin(phi * 0.5f + 1.0f), 3f) * (1f - over) * MathF.Exp(-under / 120f) * 0.20f * live;
        lr += ray * Mix(SkyR, PearlR, 0.4f);
        lg += ray * Mix(SkyG, PearlG, 0.4f);
        lb += ray * Mix(SkyB, PearlB, 0.4f);

        float gi = MathF.Floor(s * 70f), gx = (s * 70f - gi - 0.5f) * (len + a) / 70f * H / (a + H * 0.5f);
        float tw = MathF.Pow(Hash(gi * 2.3f + MathF.Floor(t * 14f)), 7f) * 1.1f * live;
        float glint = tw * (MathF.Exp(-MathF.Abs(d) / 1.5f - MathF.Abs(gx) / 9f) + MathF.Exp(-MathF.Abs(gx) - MathF.Abs(d) / 16f));
        lr += glint * PearlR; lg += glint * PearlG; lb += glint * PearlB;

        alpha = over * (1f - thin) * gone;
    }

    static void Ripple(float px, float py, in Params u, out float lr, out float lg, out float lb, out float alpha)
    {
        float qx = px - u.pillX, qy = py - u.qyOff;
        float g = u.g, t = u.t;
        float hx = u.pillW * 0.5f - u.pillR, hy = u.pillH * 0.5f - u.pillR;
        float ax = MathF.Abs(qx) - hx, ay = MathF.Abs(qy) - hy;
        float mx = MathF.Max(ax, 0f), my = MathF.Max(ay, 0f);
        float d = MathF.Sqrt(mx * mx + my * my) + MathF.Min(MathF.Max(ax, ay), 0f) - u.pillR;
        if (d < 0) d = 0;

        float fx = MathF.Max(u.pillX, u.W - u.pillX), fy = u.H - u.qyOff;
        float an = MathF.Atan2(qx, qy + 20f);
        float live = Step(0, 0.05f, g);
        float R = -8f + (MathF.Sqrt(fx * fx + fy * fy) + 150f) * g +
            ((N1(an * 2.6f + 5f + t) - 0.5f) * 70f + (N1(an * 8f - t * 2f + 30f) - 0.5f) * 16f) * Step(0, 0.35f, g);
        float x = d - R, w = MathF.Max(-x, 0f), o = MathF.Max(x, 0f);
        float over = Step(-1.2f, 1.2f, x), in1 = 1f - over, fade = 1f - Step(0.80f, 1.0f, g);
        float wave = MathF.Cos(w / Mix(9f, 19f, g)), env = MathF.Exp(-w / Mix(60f, 150f, g));
        Film(w * 0.010f + an * 0.35f - t * 0.5f, out float fr, out float fg, out float fb);

        float xdR = MathF.Abs(x - 2.2f), xdG = MathF.Abs(x), xdB = MathF.Abs(x + 2.2f);
        lr = MathF.Exp(-xdR / 2f) * 1.3f;
        lg = MathF.Exp(-xdG / 2f) * 1.3f;
        lb = MathF.Exp(-xdB / 2f) * 1.3f;
        float k1 = in1 * 0.75f * MathF.Exp(-w / 15f) + in1 * MathF.Pow(MathF.Max(wave, 0f), 5f) * env * 0.50f;
        float k2 = over * 0.55f * MathF.Exp(-o / 16f);
        lr += k1 * fr + k2 * fr + over * MathF.Exp(-o / 95f) * 0.24f * 0.22f;
        lg += k1 * fg + k2 * fg + over * MathF.Exp(-o / 95f) * 0.24f * 0.42f;
        lb += k1 * fb + k2 * fb + over * MathF.Exp(-o / 95f) * 0.24f * 1.00f;
        float c = N1(an * 22f + t * 3f) * N1(o * 0.03f - t * 5f + an * 4f);
        float cs = over * c * c * MathF.Exp(-o / 170f) * 0.32f;
        lr += cs * SkyR; lg += cs * SkyG; lb += cs * SkyB;
        float shade = in1 * MathF.Max(-wave, 0f) * MathF.Max(-wave, 0f) * env * 0.42f;
        lr *= live * fade; lg *= live * fade; lb *= live * fade;
        alpha = MathF.Max(over, shade * fade);
    }

    static void Sunrise(float px, float py, in Params u, out float lr, out float lg, out float lb, out float alpha)
    {
        float W = u.W, H = u.H, g = u.g, t = u.t;
        float R = W * 1.35f, hw = MathF.Max(u.pillX, W - u.pillX);
        float sag = R - MathF.Sqrt(R * R - hw * hw), top = Mix(H + 90f, -sag - 90f, g);
        float live = Step(0, 0.10f, g);
        float cy = top + R;
        float ax = px - u.pillX, ay = py - cy;
        float a = MathF.Sqrt(ax * ax + ay * ay) - R;
        float dx = px - u.pillX, o = MathF.Max(a, 0f), in1 = Step(1.2f, -1.2f, a);
        float sun = MathF.Exp(-dx * dx / (W * W * 0.035f));
        float wide = MathF.Exp(-MathF.Abs(dx) / (W * 0.42f));
        float rise = Step(0.06f, 0.40f, g), fade = 1f - Step(0.88f, 1.0f, g);
        float sr = sun * rise;
        float lowR = Mix(SkyR, 1.00f, sr), lowG = Mix(SkyG, 0.66f, sr), lowB = Mix(SkyB, 0.34f, sr);
        float dp = sun * rise * 0.75f;
        float deepR = Mix(0.07f, 0.85f, dp), deepG = Mix(0.20f, 0.24f, dp), deepB = Mix(0.85f, 0.34f, dp);

        float eo2 = MathF.Exp(-o / 2.2f), eo15 = MathF.Exp(-o / 15f), eo58 = MathF.Exp(-o / 58f), eo190 = MathF.Exp(-o / 190f);
        float white = eo2 * 1.1f * Mix(1f, 1f, sun);
        float k = (1f - in1) * wide;
        lr = k * (white * PearlR + eo15 * 0.80f * lowR + eo58 * 0.50f * deepR + eo190 * 0.20f * deepR);
        lg = k * (white * PearlG + eo15 * 0.80f * lowG + eo58 * 0.50f * deepG + eo190 * 0.20f * deepG);
        lb = k * (white * PearlB + eo15 * 0.80f * lowB + eo58 * 0.50f * deepB + eo190 * 0.20f * deepB);

        float w = MathF.Max(-a, 0f);
        float iw = in1 * wide;
        lr += iw * (MathF.Exp(-w / 2f) * 0.9f * PearlR + MathF.Exp(-w / 26f) * 0.30f * lowR + MathF.Exp(-w / 120f) * 0.10f * lowR);
        lg += iw * (MathF.Exp(-w / 2f) * 0.9f * PearlG + MathF.Exp(-w / 26f) * 0.30f * lowG + MathF.Exp(-w / 120f) * 0.10f * lowG);
        lb += iw * (MathF.Exp(-w / 2f) * 0.9f * PearlB + MathF.Exp(-w / 26f) * 0.30f * lowB + MathF.Exp(-w / 120f) * 0.10f * lowB);

        float spy = py - top + 3f, spx = dx, spr = MathF.Sqrt(spx * spx + spy * spy);
        float sunCore = rise * (MathF.Exp(-spr / 20f) * 1.5f + MathF.Exp(-spr / 85f) * 0.55f);
        lr += sunCore * 1.00f; lg += sunCore * 0.90f; lb += sunCore * 0.74f;
        float sunLine = rise * MathF.Exp(-MathF.Abs(spy) / 1.4f) * MathF.Exp(-MathF.Abs(dx) / 210f) * 0.75f;
        lr += sunLine * 1.00f; lg += sunLine * 0.86f; lb += sunLine * 0.72f;
        float an = MathF.Atan2(spx, -spy);
        float sunRay = rise * (1f - in1) * MathF.Exp(-spr / 230f) * MathF.Pow(N1(an * 9f + t * 0.8f + 20f), 3f) * 0.55f;
        lr += sunRay * 1.00f; lg += sunRay * 0.74f; lb += sunRay * 0.50f;

        // Dust motes catching first light.
        float cx = MathF.Floor(px / 38f), cy2 = MathF.Floor(py / 38f);
        float fx2 = px / 38f - cx - 0.5f, fy2 = py / 38f - cy2 - 0.5f;
        float h = Hash(cx * 17.3f + cy2 * 59.1f);
        if (h > 0.62f)
        {
            float jx = Hash(h * 91f) * 0.7f - 0.35f, jy = Hash(h * 47f) * 0.7f - 0.35f;
            float rx = (fx2 - jx) * 38f, ry = (fy2 - jy) * 38f;
            float r2 = rx * rx + ry * ry;
            float mote = (1f - in1) * MathF.Exp(-r2 / (0.5f + h)) * (h - 0.55f) * 2f *
                (0.7f + 0.3f * MathF.Sin(t * 12f + h * 90f)) * Step(40f, 200f, o);
            lr += mote * PearlR; lg += mote * PearlG; lb += mote * PearlB;
        }

        lr *= live * fade; lg *= live * fade; lb *= live * fade;
        alpha = 1f - in1;
    }

    static void Halo(float px, float py, in Params u, ref float lr, ref float lg, ref float lb)
    {
        if (u.halo <= 0.0001f && u.hitA <= 0.0001f) return;
        float qx = px - u.pillX, qy = py - u.qyOff;
        float hx = u.pillW * 0.5f - u.pillR, hy = u.pillH * 0.5f - u.pillR;
        float ax = MathF.Abs(qx) - hx, ay = MathF.Abs(qy) - hy;
        float mx = MathF.Max(ax, 0f), my = MathF.Max(ay, 0f);
        float d = MathF.Sqrt(mx * mx + my * my) + MathF.Min(MathF.Max(ax, ay), 0f) - u.pillR;
        if (d < 0) d = 0;
        float low = Step(108f, 55f, py);
        float an = MathF.Atan2(qx, qy + u.pillH);
        float dk = Sat(d / 34f), wm = Sat(u.warm);
        float tr = Mix(Mix(MintR, 0.20f, dk), AmberR, wm);
        float tg = Mix(Mix(MintG, 0.72f, dk), AmberG, wm);
        float tb = Mix(Mix(MintB, 1.00f, dk), AmberB, wm);
        float ripple = 0.75f + 0.5f * N1(an * 4f + u.t * 3f);
        float glow = u.halo * low;
        float k0 = 0.85f * MathF.Exp(-d / 2.4f) * glow;
        float k1 = (0.42f * MathF.Exp(-d / 13f) + 0.14f * MathF.Exp(-d / 36f)) * ripple * glow;
        lr += k0 * Mix(tr, PearlR, 0.45f) + k1 * tr;
        lg += k0 * Mix(tg, PearlG, 0.45f) + k1 * tg;
        lb += k0 * Mix(tb, PearlB, 0.45f) + k1 * tb;

        if (u.hitA > 0.0001f)
        {
            float R = 66f * u.hit, k = u.hitA * low;
            float ddR = MathF.Abs(d - R - 0.6f), ddG = MathF.Abs(d - R), ddB = MathF.Abs(d - R + 0.6f);
            float inner = MathF.Exp(-MathF.Abs(d - R * 0.55f) / 3f) * 0.35f * k;
            lr += (MathF.Exp(-ddR / 1.8f) * 0.85f + MathF.Exp(-ddR / 9f) * 0.30f * tr) * k + inner * tr;
            lg += (MathF.Exp(-ddG / 1.8f) * 0.85f + MathF.Exp(-ddG / 9f) * 0.30f * tg) * k + inner * tg;
            lb += (MathF.Exp(-ddB / 1.8f) * 0.85f + MathF.Exp(-ddB / 9f) * 0.30f * tb) * k + inner * tb;
            float c = (an + 3.2f) * 7f, id = MathF.Floor(c), h = Hash(id * 5.1f);
            if (h >= 0.35f)
            {
                float drx = (c - id - 0.5f) * (d + 30f) / 7f, dry = d - R * (0.7f + 0.75f * h);
                float spark = MathF.Exp(-(drx * drx + dry * dry) / 3f) * 1.4f * k;
                lr += spark * Mix(tr, PearlR, 0.6f);
                lg += spark * Mix(tg, PearlG, 0.6f);
                lb += spark * Mix(tb, PearlB, 0.6f);
            }
        }
    }

    /// <summary>Draws the wake clearing light (the dark veil and the animation that removes it) and the halo.</summary>
    public static void DrawWake(DrawingContext dc, Size size, Rect rawPill, LightFrame f, WakeStyle style)
    {
        double W = size.Width, H = size.Height;
        if (W < 10 || H < 10) return;
        double sc = Math.Min(W / BaseW, H / BaseH);
        Rect pill = NormalizePill(rawPill, W, H, sc);

        // Half resolution keeps a full-screen software pass fast; everything here is soft light.
        int bw = Math.Max(64, (int)Math.Round(W * 0.625));
        int bh = Math.Max(36, (int)Math.Round(H * 0.625));
        var bitmap = EnsureLightBitmap(bw, bh);

        var u = new Params
        {
            W = (float)W, H = (float)H,
            pillX = (float)(pill.X + pill.Width / 2),
            pillY = (float)pill.Y,
            qyOff = (float)(pill.Y + pill.Height / 2),
            pillW = (float)pill.Width, pillH = (float)pill.Height,
            pillR = (float)Math.Max(2, Math.Min(pill.Height / 2, 28 * sc)),
            t = (float)f.T, g = (float)Clamp01(f.Wake), halo = (float)f.Halo,
            hitA = (float)f.HitA, hit = (float)f.Hit, warm = (float)f.Warm
        };
        float stepX = (float)(W / bw), stepY = (float)(H / bh);
        int styleIndex = (int)style;

        Parallel.For(0, bh, y =>
        {
            float py = (y + 0.5f) * stepY;
            int row = y * bw;
            for (int x = 0; x < bw; x++)
            {
                float px = (x + 0.5f) * stepX;
                float lr, lg, lb, a;
                if (styleIndex == 0) Silk(px, py, in u, out lr, out lg, out lb, out a);
                else if (styleIndex == 1) Ripple(px, py, in u, out lr, out lg, out lb, out a);
                else Sunrise(px, py, in u, out lr, out lg, out lb, out a);

                Halo(px, py, in u, ref lr, ref lg, ref lb);

                lr = lr < 0 ? 0 : lr > 1 ? 1 : lr;
                lg = lg < 0 ? 0 : lg > 1 ? 1 : lg;
                lb = lb < 0 ? 0 : lb > 1 ? 1 : lb;
                float m = MathF.Max(lr, MathF.Max(lg, lb));
                if (a < m * 0.8f) a = m * 0.8f;
                if (a < 0) a = 0; else if (a > 1) a = 1;
                // Pbgra32: colour is alpha-weighted. min(L, a) keeps the bright core strong.
                byte ab = (byte)MathF.Round(a * 255f);
                byte rb = (byte)MathF.Round(MathF.Min(lr, a) * 255f);
                byte gb = (byte)MathF.Round(MathF.Min(lg, a) * 255f);
                byte bb = (byte)MathF.Round(MathF.Min(lb, a) * 255f);
                lightPixels[row + x] = (ab << 24) | (rb << 16) | (gb << 8) | bb;
            }
        });

        bitmap.WritePixels(new Int32Rect(0, 0, bw, bh), lightPixels, bw * 4, 0);
        dc.DrawImage(bitmap, new Rect(0, 0, W, H));
    }

    // MARK: - Charger current and moments (port of the power branch of lightFragment)

    static void Rail(float ex, float ey, float H, out float dx, out float dy)
    {
        const float r = 26f;
        float a = H - r;
        if (ex < r && ey < r)
        {
            float vx = r - ex, vy = r - ey;
            dx = r - MathF.Sqrt(vx * vx + vy * vy);
            dy = a + MathF.Atan2(vy, vx) * r;
            return;
        }
        float d = MathF.Min(ex, ey);
        float k = Step(-1f - d, 1f + d, ex - ey);
        dx = d;
        dy = Mix(H - ey, a + 1.5708f * r + (ex - r), k);
    }

    static void Current(float dsx, float dsy, float along, float tail, float t, bool warm,
        out float cr, out float cg, out float cb)
    {
        float b = along > 0 ? along : 0f, k = b / tail, body = MathF.Exp(-k), open = Step(0, 90f, b);
        float ahead = along < 0 ? MathF.Exp(-along * along / 90f) : 1f;
        float bow = Step(-14f, 60f, along - dsx * 1.1f);
        float threads = 0;
        for (int i = 0; i < 3; i++)
        {
            float f = i;
            float off = 2.5f + f * 5f * open + (2f + 3.2f * f) * open *
                MathF.Sin(dsy * (0.041f - 0.009f * f) - t * (15f + 5f * f) + f * 2.1f);
            float w = 0.9f + 0.35f * f, d = dsx - off;
            threads += (MathF.Exp(-d * d / (w * w)) + 0.22f * MathF.Exp(-MathF.Abs(d) / 5f)) * (1f - 0.24f * f);
        }
        float flow = 0.55f + 0.9f * N1(dsy * 0.021f + t * 6f) * N1(dsy * 0.057f - t * 4f + 9f);
        float hx = dsx - 2f, hy = along * (along > 0 ? 0.16f : 0.6f), r2 = hx * hx + hy * hy;
        float head = MathF.Exp(-r2 / 26f) * 1.5f + MathF.Exp(-MathF.Sqrt(r2) / 13f) * 0.55f;
        float nr = warm ? 1.00f : MintR, ng = warm ? 0.72f : MintG, nb = warm ? 0.34f : MintB;
        float mr = warm ? 1.00f : 0.08f, mg = warm ? 0.42f : 0.80f, mb = warm ? 0.14f : 0.86f;
        float fr = warm ? 0.80f : 0.36f, fg = warm ? 0.12f : 0.34f, fb = warm ? 0.16f : 1.00f;
        float k1 = Step(0.05f, 0.7f, k), k2 = Step(0.6f, 2.0f, k + dsx * 0.008f);
        float cR = Mix(Mix(nr, mr, k1), fr, k2);
        float cG = Mix(Mix(ng, mg, k1), fg, k2);
        float cB = Mix(Mix(nb, mb, k1), fb, k2);
        float glow = body * (ahead * threads * 0.95f + bow * flow *
            (0.62f * MathF.Exp(-dsx / 14f) + 0.26f * MathF.Exp(-dsx / 42f)));
        float core = body * ahead * MathF.Exp(-dsx / 1.5f) * 0.7f * MathF.Exp(-k * 1.5f);
        float hk = head;
        cr = cR * glow + PearlR * core + Mix(nr, PearlR, 0.8f) * hk;
        cg = cG * glow + PearlG * core + Mix(ng, PearlG, 0.8f) * hk;
        cb = cB * glow + PearlB * core + Mix(nb, PearlB, 0.8f) * hk;
    }

    static float Specks(float dsx, float dsy, float along, float life, float drift, float seed)
    {
        float sum = 0;
        for (int k = -1; k <= 1; k++)
        {
            float id = MathF.Floor(dsy / 19f) + k;
            float h = Hash(id * 1.7f + seed), h2 = Hash(id * 3.1f + seed + 4f);
            float at = (id + h) * 19f;
            float age = (along + (dsy - at) * MathF.Sign(drift)) / life;
            if (h2 < 0.42f || age < 0 || age > 1) continue;
            float qx = dsx - (5f + h * 10f + age * (26f + 58f * h2));
            float qy = dsy - at + age * MathF.Abs(drift) * (h - 0.3f);
            float r = 0.8f + 1.1f * h;
            sum += MathF.Exp(-(qx * qx + qy * qy) / (r * r)) * (1f - age) * (1f - age) *
                (0.6f + 0.4f * MathF.Sin(age * 30f + h * 40f));
        }
        return sum;
    }

    /// <summary>Draws the charger light running along the screen edge into the island, the halo, and the landing splash.</summary>
    public static void DrawPower(DrawingContext dc, Size size, Rect rawPill, LightFrame f)
    {
        double W = size.Width, H = size.Height;
        if (W < 10 || H < 10) return;
        double sc = Math.Min(W / BaseW, H / BaseH);
        Rect pill = NormalizePill(rawPill, W, H, sc);
        int bw = Math.Max(64, (int)Math.Round(W * 0.625));
        int bh = Math.Max(36, (int)Math.Round(H * 0.625));
        var bitmap = EnsureLightBitmap(bw, bh);

        var u = new Params
        {
            W = (float)W, H = (float)H,
            pillX = (float)(pill.X + pill.Width / 2),
            pillY = (float)pill.Y,
            qyOff = (float)(pill.Y + pill.Height / 2),
            pillW = (float)pill.Width, pillH = (float)pill.Height,
            pillR = (float)Math.Max(2, Math.Min(pill.Height / 2, 28 * sc)),
            t = (float)f.T, halo = (float)f.Halo, hitA = (float)f.HitA, hit = (float)f.Hit,
            warm = (float)f.Warm
        };
        float plugA = (float)f.PlugA, unplugA = (float)f.UnplugA, plug = (float)f.Plug, unplug = (float)f.Unplug;
        float tail = (float)f.Tail, t = (float)f.T;
        bool haloOn = u.halo > 0.0001f || u.hitA > 0.0001f;
        float stepX = (float)(W / bw), stepY = (float)(H / bh);
        float pillL = (float)pill.X - 170f, pillR = (float)(pill.X + pill.Width) + 170f;

        Parallel.For(0, bh, y =>
        {
            float py = (y + 0.5f) * stepY;
            int row = y * bw;
            for (int x = 0; x < bw; x++)
            {
                float px = (x + 0.5f) * stepX;
                float lr = 0, lg = 0, lb = 0;

                // Power only draws along the top and side strips; the halo lives just under the island.
                if (py < 112f)
                {
                    float ex = MathF.Min(px, u.W - px);
                    Rail(ex, py, u.H, out float dsx, out float dsy);
                    float edge = Step(108f, 55f, dsx);
                    if (edge > 0.001f)
                    {
                        if (plugA > 0.001f)
                        {
                            float b = plug - dsy;
                            Current(dsx, dsy, b, tail, t, false, out float cr, out float cg, out float cb);
                            float sp = Specks(dsx, dsy, b + MathF.Max(t - 0.5f, 0f) * 900f, 620f, 40f, 1f) * 1.3f;
                            float kk = plugA * edge;
                            lr += (cr + sp * Mix(MintR, PearlR, 0.5f)) * kk;
                            lg += (cg + sp * Mix(MintG, PearlG, 0.5f)) * kk;
                            lb += (cb + sp * Mix(MintB, PearlB, 0.5f)) * kk;
                        }
                        if (unplugA > 0.001f)
                        {
                            float b = dsy - unplug;
                            Current(dsx, dsy, b, tail, t, true, out float cr, out float cg, out float cb);
                            float kk = unplugA * 0.9f * edge;
                            lr += cr * kk; lg += cg * kk; lb += cb * kk;
                        }
                        if (unplug > 0 && u.warm > 0)
                        {
                            float b = dsy - unplug + MathF.Max(t - 0.5f, 0f) * 2200f;
                            float sp = Specks(dsx, dsy, b, 2300f, -60f, 7f) * 1.7f * u.warm * edge;
                            float kk = Sat(b / 1500f);
                            lr += sp * Mix(AmberR, 1.00f, kk);
                            lg += sp * Mix(AmberG, 0.25f, kk);
                            lb += sp * Mix(AmberB, 0.10f, kk);
                        }
                    }
                }
                if (haloOn && py < 108f && px > pillL && px < pillR)
                    Halo(px, py, in u, ref lr, ref lg, ref lb);

                if (lr <= 0 && lg <= 0 && lb <= 0)
                {
                    lightPixels[row + x] = 0;
                    continue;
                }
                lr = lr > 1 ? 1 : lr; lg = lg > 1 ? 1 : lg; lb = lb > 1 ? 1 : lb;
                float m = MathF.Max(lr, MathF.Max(lg, lb));
                float a = m * 0.8f;
                if (a > 1) a = 1;
                byte ab = (byte)MathF.Round(a * 255f);
                byte rb = (byte)MathF.Round(MathF.Min(lr, a) * 255f);
                byte gb = (byte)MathF.Round(MathF.Min(lg, a) * 255f);
                byte bb = (byte)MathF.Round(MathF.Min(lb, a) * 255f);
                lightPixels[row + x] = (ab << 24) | (rb << 16) | (gb << 8) | bb;
            }
        });

        bitmap.WritePixels(new Int32Rect(0, 0, bw, bh), lightPixels, bw * 4, 0);
        dc.DrawImage(bitmap, new Rect(0, 0, W, H));
    }
}
