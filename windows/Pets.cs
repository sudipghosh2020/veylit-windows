using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows;
using System.Windows.Media;

namespace Veylit;

// Port of upstream/src/Pets.swift: what a pet does (PetActor), how it is drawn
// (PetView), and the small set of views used by the island and smoke test.
public sealed class PetWorld
{
    public double width = 180;
    public double? gapLo, gapHi;
    public bool walks = true, low;
    public bool HasGap => gapLo != null && gapHi != null;
}

public enum PetGait { Stroll, Trot, Sprint, Prowl, Lope, Hop, Waddle, Slide, Fly, Sidle }

public sealed class PetActor
{
    enum StepKind { Go, Act, Rest, Base, Face, Floor, Gone }

    sealed class Step
    {
        public StepKind kind;
        public double to, seconds, way;
        public bool down;
        public PetGait gait;
        public Action<PetPose, double, double>? act;
        public Action<PetPose>? change;
    }

    static Step MakeGo(double to, PetGait gait) => new() { kind = StepKind.Go, to = to, gait = gait };
    static Step MakeAct(double seconds, Action<PetPose, double, double> act) => new() { kind = StepKind.Act, seconds = seconds, act = act };
    static Step MakeRest(double seconds) => new() { kind = StepKind.Rest, seconds = seconds };
    static Step MakeBase(Action<PetPose> change) => new() { kind = StepKind.Base, change = change };
    static Step MakeFace(double way) => new() { kind = StepKind.Face, way = way };
    static Step MakeFloor(bool down) => new() { kind = StepKind.Floor, down = down };
    static Step MakeGone() => new() { kind = StepKind.Gone };

    static double Hold(double t, double edge = 0.18)
    {
        double a = Math.Clamp(Math.Min(t, 1 - t) / edge, 0, 1);
        return a * a * (3 - 2 * a);
    }

    public readonly PetKind kind;
    public PetWorld world = new();
    public PetPose pose = new();
    public double x = 20;
    public double facing = 1;
    public bool floorDown, asleep, visiting, finished;
    public double pause;
    public Func<bool> away = () => false;
    public bool lively, music;

    PetPose bas = new();
    double turn = 1, speed, clock, began, from;
    List<Step> steps = new();
    Step? step;
    double nextWalk = 0.8;
    int lastTrick = -1;
    readonly Random dice = new();

    public PetActor(PetKind kind) { this.kind = kind; }

    double Random(double lo, double hi) => lo + dice.NextDouble() * (hi - lo);
    bool Chance(double p) => dice.NextDouble() < p;

    // MARK: places

    const double Body = 17.0;
    (double lo, double hi) Homes()
    {
        if (!world.HasGap) return (Body, Math.Max(Body, world.width - Body));
        return (world.gapLo!.Value / 2 + 2.5, (world.gapHi!.Value + world.width) / 2 - 2.5);
    }
    bool OnLeft => x < world.width / 2;

    // Puts it at home at once, dropping whatever it was doing.
    public void Settle()
    {
        steps.Clear(); step = null; floorDown = false; finished = false; visiting = false; pause = 0; speed = 0;
        var (lo, hi) = Homes();
        x = !world.HasGap ? Math.Clamp(x, lo, hi) : (OnLeft ? lo : hi);
        pose = Clone(bas);
    }

    // Walks in from one side and out of the other.
    public void Visit()
    {
        steps.Clear(); finished = false; visiting = true; asleep = false; bas = new PetPose(); pose = new PetPose(); pause = 0; speed = 0;
        bool left = Chance(0.5);
        double start = left ? -22 : world.width + 22, end = left ? world.width + 22 : -22;
        x = start; turn = left ? 1 : -1; facing = turn; step = null;
        double middle = start + (end - start) * Random(0.44, 0.56);
        (PetGait, PetGait) gaits = kind switch
        {
            PetKind.Cat => (PetGait.Stroll, PetGait.Stroll),
            PetKind.Dog => (PetGait.Sprint, PetGait.Sprint),
            PetKind.Wolf => (PetGait.Prowl, PetGait.Lope),
            PetKind.Parrot => (PetGait.Fly, PetGait.Fly),
            PetKind.Bunny => (PetGait.Hop, PetGait.Hop),
            _ => (PetGait.Waddle, PetGait.Slide)
        };
        var look = MakeAct(0.6, (p, t, s) => { double h = Hold(t); p.look = 0.3 * h; p.ears = 0.4 * h; p.wag = Math.Sin(s * 9) * 0.5 * h; });
        if (music)
            steps = new List<Step> { MakeFloor(true), MakeGo(middle, gaits.Item1), MakeAct(3.6, Dance()) };
        else
            steps = new List<Step> { MakeFloor(true), MakeGo(middle, gaits.Item1), look, MakeGo(end, gaits.Item2), MakeFloor(false), MakeGone() };
    }

    public void HoldStill()
    {
        Settle(); bas = new PetPose(); if (kind != PetKind.Parrot && kind != PetKind.Penguin) bas.sit = 1;
        pose = Clone(bas); turn = 1; facing = 1; pause = double.PositiveInfinity;
    }

    public void Greet() => nextWalk = clock + 0.6;

    public void StartDancing()
    {
        asleep = false;
        pause = 0;
        step = null;
        if (!visiting) steps.Clear();
    }

    // MARK: time

    static PetPose Clone(PetPose p) => new()
    {
        phase = p.phase, step = p.step, bound = p.bound, lift = p.lift, pitch = p.pitch, roll = p.roll, squash = p.squash,
        sit = p.sit, lie = p.lie, curl = p.curl, bow = p.bow, look = p.look, drop = p.drop, reach = p.reach, shut = p.shut,
        mouth = p.mouth, tongue = p.tongue, paw = p.paw, tail = p.tail, wag = p.wag, ears = p.ears, wing = p.wing, flap = p.flap, slide = p.slide
    };

    // Moves time on. Returns whether anything changed on screen.
    public bool Advance(double dt)
    {
        clock += dt;
        if (pause > 0)
        {
            pause = Math.Max(0, pause - dt);
            if (pause > 0) return false;
            dt = Math.Min(dt, 1.0 / 60);
        }
        var goal = Clone(bas); goal.phase = pose.phase;
        if (step == null) Begin(ref goal);
        if (step != null && Perform(step, dt, ref goal)) step = null;
        if (world.low) goal.lift *= 0.35;
        pose.Ease(goal, dt);
        double before = facing;
        facing += (turn - facing) * (1 - Math.Exp(-dt * 26));
        if (Math.Abs(turn - facing) < 0.02) facing = turn;
        if (step?.kind == StepKind.Rest && facing == before && Near(pose, bas))
        {
            pose = Clone(bas);
            pause = Math.Max(0.01, step.seconds - (clock - began));
        }
        return true;
    }

    static bool Near(PetPose a, PetPose b)
    {
        static bool Close(double x, double y) => Math.Abs(x - y) < 0.012;
        return Close(a.step, b.step) && Close(a.sit, b.sit) && Close(a.lie, b.lie) && Close(a.curl, b.curl) && Close(a.bow, b.bow)
            && Close(a.look, b.look) && Close(a.drop, b.drop) && Close(a.reach, b.reach) && Close(a.tail, b.tail) && Close(a.wag, b.wag)
            && Close(a.ears, b.ears) && Close(a.paw, b.paw) && Close(a.wing, b.wing) && Close(a.flap, b.flap) && Close(a.slide, b.slide)
            && Close(a.lift, b.lift) && Close(a.pitch, b.pitch) && Close(a.roll, b.roll) && Close(a.squash, b.squash) && Close(a.shut, b.shut)
            && Close(a.mouth, b.mouth) && Close(a.tongue, b.tongue);
    }

    void Begin(ref PetPose goal)
    {
        if (steps.Count == 0)
        {
            if (visiting && music)
                steps = new List<Step> { MakeAct(3.6, Dance()) };
            else if (visiting)
            {
                double end = facing >= 0 ? world.width + 22 : -22;
                steps = new List<Step> { MakeGo(end, PetGait.Stroll), MakeFloor(false), MakeGone() };
            }
            else
                steps = finished ? new List<Step> { MakeRest(3600) } : Plan();
        }
        while (steps.Count > 0)
        {
            var next = steps[0]; steps.RemoveAt(0);
            began = clock; from = x; speed = 0;
            switch (next.kind)
            {
                case StepKind.Base:
                    bas = new PetPose(); next.change?.Invoke(bas);
                    double phase = goal.phase; goal = Clone(bas); goal.phase = phase;
                    continue;
                case StepKind.Face:
                    turn = next.way; continue;
                case StepKind.Gone:
                    finished = true; continue;
                case StepKind.Floor:
                    floorDown = next.down;
                    step = MakeAct(next.down ? 0.2 : 0.14, (p, t, _) => p.squash = 0.07 * Math.Sin(t * Math.PI));
                    return;
                default:
                    step = next; return;
            }
        }
        step = MakeRest(0.1);
    }

    bool Perform(Step s, double dt, ref PetPose goal)
    {
        double t = clock - began;
        switch (s.kind)
        {
            case StepKind.Rest: return t >= s.seconds;
            case StepKind.Act: s.act!(goal, Math.Min(1, t / s.seconds), t); return t >= s.seconds;
            case StepKind.Go: return Move(s.to, s.gait, t, dt, goal);
            default: return true;
        }
    }

    // MARK: getting about

    double Stride => kind switch { PetKind.Cat => 2.7, PetKind.Dog => 3.3, PetKind.Wolf => 3.6, PetKind.Penguin => 1.7, _ => 1.5 };

    bool Move(double to, PetGait gait, double t, double dt, PetPose p)
    {
        double left = Math.Abs(to - x), way = to >= x ? 1.0 : -1.0, total = Math.Max(1, Math.Abs(to - from)), done = 1 - left / total;
        if (gait != PetGait.Sidle) turn = way;
        if (gait != PetGait.Sidle && Math.Abs(facing - way) > 0.5) return left < 0.5;
        double top = 24.0, pull = 92.0;
        switch (gait)
        {
            case PetGait.Stroll: top = 27; pull = 100; break;
            case PetGait.Trot: top = 45; pull = 140; break;
            case PetGait.Sprint: top = 105; pull = 220; break;
            case PetGait.Prowl: top = 24; pull = 80; break;
            case PetGait.Lope: top = 72; pull = 155; break;
            case PetGait.Waddle: top = 26; pull = 96; break;
            case PetGait.Slide: top = 92; pull = 125; break;
            case PetGait.Fly: top = 79; pull = 145; break;
            case PetGait.Sidle: top = 20; pull = 80; break;
            case PetGait.Hop:
                double length = 16.0, air = 0.29, cycle0 = 0.44;
                double n = Math.Max(1, Math.Ceiling(total / length)), hop = Math.Min(n - 1, Math.Floor(t / cycle0)), f = t - hop * cycle0;
                double a = Math.Min(1, Math.Max(0, (f - 0.05) / air)), up = Math.Sin(a * Math.PI);
                x = from + way * total / n * (hop + a);
                p.lift = up * 4.6; p.pitch = a > 0 && a < 1 ? Math.Cos(a * Math.PI) * 0.34 : 0;
                p.ears = a > 0 && a < 1 ? -0.35 - 0.6 * (1 - a) : 0.15;
                p.squash = a == 0 ? 0.10 : a == 1 ? 0.12 : -0.05;
                if (t >= n * cycle0) { x = to; return true; }
                return false;
        }
        speed = Math.Min(top, Math.Min(speed + pull * dt, Math.Sqrt(2 * pull * left) + 3));
        double dx = Math.Min(left, speed * dt); x += way * dx;
        double quick = Math.Min(1, speed / top);
        double cycle = 2 * Stride / 0.58;
        switch (gait)
        {
            case PetGait.Stroll:
                p.step = 0.5 + 0.5 * quick; p.tail = 0.85; p.wag = Math.Sin(t * 2.1) * 0.35; p.ears = 0.2; cycle *= 2.5; break;
            case PetGait.Trot:
                p.step = 1.1; p.lift = Math.Abs(Math.Sin(pose.phase * 2 * Math.PI)) * 0.55; p.tail = 0.8;
                p.wag = Math.Sin(t * 19) * 0.8; p.ears = 0.12 + Math.Sin(pose.phase * 4 * Math.PI) * 0.12; p.tongue = 0.6; p.mouth = 0.5; cycle *= 2.6; break;
            case PetGait.Sprint:
                p.step = 1.35; p.bound = 1; p.lift = Math.Max(0, Math.Sin(pose.phase * 2 * Math.PI)) * 2.4;
                p.pitch = Math.Cos(pose.phase * 2 * Math.PI) * 0.11; p.ears = 0.55; p.tongue = 0.9; p.mouth = 0.8; p.tail = 0.4;
                p.wag = Math.Sin(t * 9) * 0.3; cycle *= 5.0;
                if (left < 26) { p.pitch = 0.17; p.step = 0.3; p.lift = 0; p.ears = -0.1; p.sit = 0.35; }
                break;
            case PetGait.Prowl:
                p.step = 0.95; p.drop = 3.4; p.reach = 1.3; p.tail = -0.35; p.ears = 0.35; p.lie = 0.22; p.shut = 0.25; p.wag = Math.Sin(t * 1.3) * 0.15; cycle *= 2.8; break;
            case PetGait.Lope:
                p.step = 1.25; p.bound = 0.75; p.lift = Math.Max(0, Math.Sin(pose.phase * 2 * Math.PI)) * 1.5;
                p.pitch = Math.Cos(pose.phase * 2 * Math.PI) * 0.07; p.tail = 0.5; p.reach = 0.7; p.ears = -0.3; cycle *= 4.7; break;
            case PetGait.Waddle:
                p.step = 1; p.roll = Math.Sin(pose.phase * 2 * Math.PI) * 0.17; p.flap = -0.55 + Math.Sin(pose.phase * 4 * Math.PI) * 0.12; cycle *= 3.2; break;
            case PetGait.Slide:
                p.slide = left > 9 ? 1 : 0; p.flap = -0.75; p.wag = Math.Sin(t * 14) * (1 - done); p.look = 0.1;
                p.lift = t < 0.24 ? Math.Sin(t / 0.24 * Math.PI) * 2.6 : 0; cycle *= 1.8; break;
            case PetGait.Fly:
                p.wing = left > 7 ? 1 : 0.3; p.flap = Math.Sin(t * 2 * Math.PI * 5.2);
                p.lift = Math.Min(1, t * 4) * Math.Min(1, left / 16) * (3.0 + Math.Sin(done * Math.PI) * 2.2) + p.flap * -0.5;
                p.pitch = 0.16 - done * 0.3; p.mouth = done > 0.4 && done < 0.6 ? 0.8 : 0; cycle *= 1.8; break;
            case PetGait.Sidle:
                p.step = 1; p.roll = Math.Sin(pose.phase * 2 * Math.PI) * 0.14; p.drop = Math.Abs(Math.Sin(pose.phase * 2 * Math.PI)) * 0.8; cycle *= 3.8; break;
        }
        pose.phase += dx / (cycle * Math.Max(0.4, p.step)); p.phase = pose.phase;
        return left - dx < 0.05;
    }

    // MARK: scripts

    Step Blink() => MakeAct(0.17, (p, _, _) => p.shut = 1);

    List<Step> Plan()
    {
        if (music)
        {
            asleep = false;
            return new List<Step> { MakeBase(_ => { }), MakeAct(3.6, Dance()) };
        }
        if (asleep)
        {
            if (away()) return new List<Step> { MakeAct(2.6, (p, t, _) => p.squash = 0.035 * Math.Sin(t * Math.PI)), MakeRest(9) };
            asleep = false;
            var w = Waking(); w.Add(MakeRest(1)); return w;
        }
        if (!lively && away())
        {
            asleep = true;
            var plan = new List<Step> {
                MakeAct(1.5, (p, t, _) => { p.mouth = Hold(t, 0.3); p.shut = p.mouth; p.look = 0.3 * p.mouth; }),
                MakeBase(p => {
                    p.shut = 1; p.lie = 1; p.ears = -0.3;
                    if (kind is PetKind.Cat or PetKind.Dog or PetKind.Wolf) p.curl = 1;
                    if (kind is PetKind.Penguin or PetKind.Parrot) { p.lie = 0; p.drop = 1.4; p.look = -0.45; p.squash = 0.06; }
                }),
                MakeRest(4)
            };
            return plan;
        }
        if (world.walks && nextWalk > clock && nextWalk - clock < 1.8)
            return new List<Step> { MakeRest(nextWalk - clock + 0.02) };
        if (world.walks && clock >= nextWalk)
        {
            nextWalk = clock + (lively ? Random(1.4, 2.6) : !world.HasGap ? Random(3.0, 4.8) : Random(3.6, 5.6));
            if (world.HasGap)
            {
                var (lo, hi) = Homes();
                double to = OnLeft ? hi : lo;
                var plan = new List<Step> { MakeBase(_ => { }) };
                plan.AddRange(Crossing(x, to));
                plan.Add(MakeFace(to > world.width / 2 ? -1 : 1));
                plan.AddRange(Exercise());
                plan.Add(MakeRest(0.25));
                return plan;
            }
            var (hlo, hhi) = Homes();
            double span = hhi - hlo;
            if (span > 60)
            {
                double to = OnLeft ? Random(hlo + span * 0.6, hhi) : Random(hlo, hlo + span * 0.4);
                var plan = new List<Step> { MakeBase(_ => { }) };
                plan.AddRange(Crossing(x, to));
                plan.AddRange(Exercise());
                plan.Add(MakeRest(0.2));
                return plan;
            }
        }
        if (!lively && !Chance(0.72))
        {
            var plan = new List<Step> { MakeRest(Random(0.45, 1.2)), Blink() };
            if (Chance(0.3)) { plan.Add(MakeRest(0.12)); plan.Add(Blink()); }
            return plan;
        }
        var tricks = Tricks();
        int i = (int)(Random(0, 0.999) * tricks.Count);
        if (i == lastTrick) i = (i + 1) % tricks.Count;
        lastTrick = i;
        var result = new List<Step>(tricks[i]) { MakeRest(lively ? Random(0.2, 0.45) : Random(0.3, 0.8)) };
        return result;
    }

    List<Step> Waking()
    {
        var yawn = MakeAct(1.3, (p, t, _) => { double h = Hold(t, 0.3); p.mouth = h; p.shut = h; p.look = 0.35 * h; p.tongue = h * 0.5; });
        var stretch = MakeAct(1.6, (p, t, _) => { double h = Hold(t, 0.3); p.bow = h; p.tail = h; p.shut = h; });
        switch (kind)
        {
            case PetKind.Cat or PetKind.Dog or PetKind.Wolf:
                return new List<Step> { MakeBase(_ => { }), stretch, yawn };
            case PetKind.Bunny:
                return new List<Step> { MakeBase(_ => { }), yawn, MakeAct(0.8, (p, _, s) => p.ears = Math.Sin(s * 9) * 0.3) };
            default:
                return new List<Step> { MakeBase(_ => { }), yawn, MakeAct(1, (p, t, s) => { p.wing = 0.6 * Hold(t); p.flap = Math.Sin(s * 18); p.ears = Hold(t); }) };
        }
    }

    List<Step> Crossing(double a, double b)
    {
        double At(double f) => a + (b - a) * f;
        switch (kind)
        {
            case PetKind.Cat:
                return new List<Step> {
                    MakeGo(At(Random(0.42, 0.56)), PetGait.Stroll),
                    MakeBase(p => { p.sit = 1; p.tail = 0.2; }),
                    MakeAct(0.6, (p, t, s) => { p.look = 0.34 * Hold(t); p.ears = 0.3; p.wag = Math.Sin(s * 3.2) * 0.5; p.shut = t > 0.62 && t < 0.7 ? 1 : 0; }),
                    MakeBase(_ => { }), MakeGo(b, PetGait.Stroll)
                };
            case PetKind.Dog:
                return new List<Step> {
                    MakeAct(0.3, (p, t, s) => { p.bow = Hold(t, 0.35); p.wag = Math.Sin(s * 26); p.tail = 1; p.tongue = 1; p.mouth = 0.8; }),
                    MakeGo(b, PetGait.Sprint),
                    MakeAct(0.35, (p, _, s) => { p.wag = Math.Sin(s * 24); p.tail = 0.8; p.tongue = 1; p.mouth = 0.7; })
                };
            case PetKind.Wolf:
                return new List<Step> {
                    MakeGo(At(0.40), PetGait.Prowl),
                    MakeAct(0.55, (p, t, _) => { double h = Hold(t, 0.12); p.look = Math.Sin(t * 2 * Math.PI) * 0.22; p.ears = 0.6 * h; p.drop = -0.6 * h; p.tail = 0.1; }),
                    MakeGo(b, PetGait.Lope)
                };
            case PetKind.Parrot:
                return new List<Step> {
                    MakeAct(0.22, (p, t, _) => { p.squash = 0.13 * Hold(t, 0.4); p.drop = p.squash * 12; p.ears = 1; }),
                    MakeGo(b, PetGait.Fly),
                    MakeAct(0.22, (p, t, s) => { p.wing = 0.55 * (1 - t); p.flap = Math.Sin(s * 24); p.squash = 0.08 * (1 - t); p.ears = 1 - t; })
                };
            case PetKind.Bunny:
                return new List<Step> {
                    MakeGo(At(0.30), PetGait.Hop),
                    MakeAct(0.35, (p, _, s) => { p.mouth = Math.Sin(s * 46) * 0.5 + 0.5; p.ears = Math.Sin(s * 5) * 0.22; }),
                    MakeGo(At(0.62), PetGait.Hop), Binky(),
                    MakeGo(b, PetGait.Hop)
                };
            default:
                return new List<Step> {
                    MakeGo(At(0.22), PetGait.Waddle),
                    MakeAct(0.18, (p, t, _) => { p.squash = 0.12 * t; p.flap = 0.7 * t; }),
                    MakeGo(At(0.90), PetGait.Slide),
                    MakeAct(0.3, (p, t, s) => { p.roll = Math.Sin(s * 30) * 0.12 * (1 - t); p.flap = Math.Sin(s * 26) * (1 - t); }),
                    MakeGo(b, PetGait.Waddle)
                };
        }
    }

    // Stretches and works out for about fifteen seconds once it reaches either end of the island.
    List<Step> Exercise()
    {
        static double Seg(double x, double a, double b) => Math.Clamp((x - a) / (b - a), 0, 1);
        var plan = new List<Step> { MakeBase(_ => { }) };
        plan.Add(MakeAct(15, (p, t, s) =>
        {
            // One long stretch, then four sets: two stretches, a quick workout, a breath.
            if (s < 1)
            {
                double h = Hold(s, 0.3);
                switch (kind)
                {
                    case PetKind.Cat: p.bow = 0.7 * h; p.tail = 0.9 * h; p.ears = -0.2 * h; p.look = 0.15 * h; break;
                    case PetKind.Dog: p.bow = 0.85 * h; p.tail = 1.0 * h; p.ears = 0.25 * h; p.look = -0.15 * h; break;
                    case PetKind.Wolf: p.bow = 0.7 * h; p.reach = 1.0 * h; p.drop = -0.3 * h; p.tail = 0.4; break;
                    case PetKind.Parrot: p.wing = 0.85 * h; p.flap = Math.Sin(s * 6); p.ears = 0.5 * h; p.look = 0.2 * h; break;
                    case PetKind.Bunny: p.pitch = 0.25 * h; p.ears = -0.35 * h; p.look = -0.1 * h; p.squash = 0.05 * h; break;
                    default: p.flap = 0.9 * h; p.roll = Math.Sin(s * 5) * 0.1; p.look = 0.2 * h; p.squash = 0.05 * h; break;
                }
                return;
            }
            double f = (s - 1) % 3.5 / 3.5;
            if (f < 0.26)
            {
                double h = Hold(Seg(f, 0, 0.26), 0.35);
                switch (kind)
                {
                    case PetKind.Cat: p.bow = 0.8 * h; p.tail = 0.9 * h; p.ears = -0.25 * h; break;
                    case PetKind.Dog: p.bow = 0.9 * h; p.tail = 1.0 * h; p.ears = 0.2 * h; p.wag = Math.Sin(s * 14) * 0.5 * h; break;
                    case PetKind.Wolf: p.bow = 0.65 * h; p.reach = 1.1 * h; p.drop = -0.35 * h; break;
                    case PetKind.Parrot: p.wing = 0.9 * h; p.flap = Math.Sin(s * 12); p.ears = 0.45 * h; break;
                    case PetKind.Bunny: p.pitch = 0.3 * h; p.ears = -0.4 * h; p.squash = 0.06 * h; break;
                    default: p.flap = 0.95 * h; p.look = 0.25 * h; p.squash = 0.06 * h; break;
                }
            }
            else if (f < 0.52)
            {
                double h = Hold(Seg(f, 0.26, 0.52), 0.35);
                switch (kind)
                {
                    case PetKind.Cat: p.look = -0.32 * h; p.paw = 0.55 * h; p.ears = 0.45 * h; p.wag = Math.Sin(s * 10) * 0.35 * h; break;
                    case PetKind.Dog: p.reach = 1.0 * h; p.bow = 0.25 * h; p.tongue = 0.6 * h; p.ears = 0.35 * h; break;
                    case PetKind.Wolf: p.look = -0.2 * h; p.reach = 1.2 * h; p.tail = 0.5 * h; p.ears = 0.3 * h; break;
                    case PetKind.Parrot: p.drop = 1.2 * h; p.reach = 0.5 * h; p.mouth = 0.4 * h; p.ears = 0.7 * h; break;
                    case PetKind.Bunny: p.reach = 0.9 * h; p.ears = -0.55 * h; p.look = -0.15 * h; break;
                    default: p.roll = Math.Sin(s * 8) * 0.12 * h; p.flap = Math.Sin(s * 10) * 0.8; p.look = 0.15 * h; break;
                }
            }
            else if (f < 0.86)
            {
                double w = Seg(f, 0.52, 0.86);
                switch (kind)
                {
                    case PetKind.Cat:
                        double cb = Math.Abs(Math.Sin(w * Math.PI * 2));
                        p.lift = 1.8 * cb; p.pitch = 0.2 * cb; p.squash = 0.08 * (1 - cb); p.ears = -0.4 * cb; p.tail = 0.6; break;
                    case PetKind.Dog:
                        double db = Math.Abs(Math.Sin(w * Math.PI * 3));
                        p.lift = 1.5 * db; p.squash = 0.12 * (1 - db); p.bow = 0.15 * (1 - db);
                        p.tail = 0.9; p.wag = Math.Sin(s * 24); p.tongue = 0.8; p.mouth = 0.5; break;
                    case PetKind.Wolf:
                        double wb = Math.Abs(Math.Sin(w * Math.PI * 2));
                        p.bow = 0.5 * wb; p.reach = 1.1 * wb; p.drop = -0.3 * wb; p.lift = 0.7 * wb; p.tail = 0.45; break;
                    case PetKind.Parrot:
                        double pb = Math.Abs(Math.Sin(w * Math.PI * 3));
                        p.wing = 0.95; p.flap = Math.Sin(s * 26); p.lift = 2.3 * pb; p.squash = 0.07 * (1 - pb); p.ears = 0.5 + 0.3 * pb; break;
                    case PetKind.Bunny:
                        double bb = Math.Abs(Math.Sin(w * Math.PI * 3));
                        p.lift = 4.2 * bb; p.ears = -0.55 * bb; p.squash = 0.10 * (1 - bb); p.pitch = 0.12 * bb; break;
                    default:
                        double gb = Math.Abs(Math.Sin(w * Math.PI * 3));
                        p.flap = Math.Sin(w * Math.PI * 6); p.lift = 1.5 * gb; p.squash = 0.09 * (1 - gb);
                        p.roll = Math.Sin(w * Math.PI * 6) * 0.08; p.mouth = 0.35; break;
                }
            }
            else
            {
                double b = Seg(f, 0.86, 1);
                double h = Hold(b, 0.4);
                p.shut = 0.9 * h; p.tail = 0.3; p.ears = 0.1; p.squash = 0.03 * Math.Sin(b * Math.PI);
            }
        }));
        return plan;
    }

    Action<PetPose, double, double> Dance() => (p, t, s) =>
    {
        double h = Hold(t, 0.1), beat = s * 2 * Math.PI * 1.95;
        p.squash = (0.07 + 0.07 * Math.Sin(beat)) * h; p.look = Math.Sin(beat / 2) * 0.24 * h; p.wag = Math.Sin(beat) * 0.8 * h; p.tail = 0.7 * h;
        p.ears = (0.3 + 0.3 * Math.Sin(beat)) * h; p.shut = 0.75 * h;
        if (kind == PetKind.Parrot) { p.drop = (1 + Math.Sin(beat)) * 1.5 * h; p.shut = 0; }
        if (kind == PetKind.Penguin) { p.flap = Math.Sin(beat) * h; p.roll = Math.Sin(beat / 2) * 0.17 * h; }
    };

    Step Binky() => MakeAct(0.45, (p, t, _) =>
    {
        double a = Math.Min(1, Math.Max(0, (t - 0.08) / 0.30)), up = Math.Sin(a * Math.PI);
        p.lift = up * 6.4; p.roll = Math.Sin(a * 2 * Math.PI) * 0.75; p.pitch = up * 0.35; p.ears = -0.7 * up; p.squash = a == 0 || a == 1 ? 0.14 : -0.07;
    });

    List<List<Step>> Tricks()
    {
        switch (kind)
        {
            case PetKind.Cat:
                return new() {
                    new() { MakeBase(p => { p.sit = 1; p.tail = 0.1; }), MakeRest(0.4), MakeAct(3.4, (p, t, s) => {
                        double h = Hold(t, 0.12); p.paw = h * (0.86 + 0.14 * Math.Sin(s * 9)); p.look = -0.26 * h + Math.Sin(s * 9) * 0.07 * h; p.tongue = h * Math.Max(0, Math.Sin(s * 9)); p.shut = 0.8 * h; }) },
                    new() { MakeBase(_ => { }), MakeAct(2.0, (p, t, _) => { double h = Hold(t, 0.3); p.bow = h; p.tail = 1.1 * h; p.shut = h; p.mouth = h * 0.8; }) },
                    new() { MakeBase(p => { p.lie = 1; p.tail = -0.2; }), MakeAct(3.0, (p, _, s) => p.wag = Math.Sin(s * 1.7) * 0.7), Blink() },
                    new() { MakeBase(p => { p.sit = 1; p.tail = 0.1; }), MakeAct(2.6, (p, t, s) => { p.look = 0.5 * Hold(t, 0.14); p.ears = 0.4; p.wag = t > 0.5 ? Math.Sin(s * 11) * 0.5 : 0; }) }
                };
            case PetKind.Dog:
                var tail = new List<Step> { MakeBase(_ => { }) };
                for (int i = 0; i < 5; i++)
                {
                    tail.Add(MakeFace(i % 2 == 0 ? -turn : turn));
                    tail.Add(MakeAct(0.24, (p, t, _) => { p.step = 1; p.look = -0.25; p.wag = 1; p.tail = 1; p.lift = Math.Sin(t * Math.PI) * 1.4; p.mouth = 0.8; }));
                }
                tail.Add(MakeBase(p => p.sit = 1));
                tail.Add(MakeAct(0.9, (p, _, s) => { p.roll = Math.Sin(s * 9) * 0.09; p.tongue = 1; p.mouth = 0.7; }));
                return new() {
                    new() { MakeBase(p => p.sit = 1), MakeAct(2.4, (p, _, s) => { p.wag = Math.Sin(s * 21); p.tail = 0.6; p.tongue = 0.8 + 0.2 * Math.Sin(s * 16); p.mouth = 0.6 + 0.2 * Math.Sin(s * 16); p.squash = 0.012 * Math.Sin(s * 16); }) },
                    new() { MakeBase(p => p.sit = 1), MakeAct(1.8, (p, t, _) => { p.look = (t < 0.5 ? 0.34 : -0.26) * Hold(t < 0.5 ? t * 2 : t * 2 - 1, 0.25); p.ears = 0.8; }) },
                    tail,
                    new() { MakeBase(_ => { }), MakeAct(1.5, (p, t, s) => { p.bow = Hold(t); p.wag = Math.Sin(s * 25); p.tail = 1; p.tongue = 1; p.mouth = 0.8; }) },
                    new() { MakeBase(p => p.lie = 1), MakeAct(2.0, (p, _, s) => p.wag = Math.Sin(s * 6) * 0.6), Blink() }
                };
            case PetKind.Wolf:
                return new() {
                    new() { MakeBase(p => { p.sit = 1; p.tail = -0.1; }), MakeRest(0.35), MakeAct(3.3, (p, t, s) => {
                        double h = Hold(t, 0.2); p.look = 0.98 * h; p.mouth = h * (0.85 + 0.15 * Math.Sin(s * 22)); p.shut = h; p.ears = -0.9 * h; p.squash = -0.05 * h; p.reach = -0.8 * h; }) },
                    new() { MakeBase(_ => { }), MakeAct(2.4, (p, t, s) => { double h = Hold(t); p.drop = 5.2 * h; p.reach = 1.4 * h; p.look = -0.32 * h + Math.Sin(s * 12) * 0.04 * h; p.tail = -0.2; }) },
                    new() { MakeBase(p => { p.sit = 1; p.tail = -0.1; }), MakeAct(2.2, (p, t, _) => { p.look = Math.Sin(t * 2 * Math.PI) * 0.2; p.ears = 0.55 * Hold(t); }) },
                    new() { MakeBase(p => { p.lie = 1; p.tail = -0.4; }), MakeAct(1.4, (p, t, _) => { p.shut = 0.5 * Hold(t); p.wag = Math.Sin(t * Math.PI) * 0.4; }) }
                };
            case PetKind.Parrot:
                return new() {
                    new() { MakeBase(_ => { }), MakeAct(2.6, (p, t, s) => { p.drop = (1 - Math.Cos(s * 8.5)) * 1.7; p.reach = p.drop * 0.25; p.ears = Hold(t); p.wag = Math.Sin(s * 8.5) * 0.3; }) },
                    new() { MakeBase(_ => { }), MakeAct(2.4, (p, t, s) => { double h = Hold(t, 0.14); p.look = -1.25 * h + Math.Sin(s * 13) * 0.1 * h; p.drop = 2.6 * h; p.reach = -1.6 * h; p.mouth = h * Math.Max(0, Math.Sin(s * 13)) * 0.6; p.shut = 0.7 * h; }) },
                    new() { MakeBase(_ => { }), MakeAct(1.1, (p, t, s) => { double h = Hold(t); p.wing = 0.9 * h; p.flap = Math.Sin(s * 26); p.lift = h * 1.2; p.ears = h; }) },
                    new() { MakeBase(_ => { }), MakeAct(1.7, (p, t, s) => { p.mouth = Math.Max(0, Math.Sin(s * 15)) * Hold(t); p.look = Math.Sin(s * 5) * 0.13; p.ears = 0.8 * Hold(t); }) },
                    new() { MakeBase(_ => { }), MakeGo(Math.Min(Math.Max(x + (OnLeft ? 5 : -5), Homes().lo - 3), Homes().hi + 3), PetGait.Sidle), MakeRest(0.5), MakeGo(OnLeft ? Homes().lo : Homes().hi, PetGait.Sidle) }
                };
            case PetKind.Bunny:
                return new() {
                    new() { MakeBase(_ => { }), MakeAct(1.6, (p, _, s) => p.mouth = 0.5 + 0.5 * Math.Sin(s * 44)) },
                    new() { MakeBase(p => p.sit = 1), MakeRest(0.25), MakeAct(2.6, (p, t, s) => { double h = Hold(t, 0.12); p.paw = h * (0.75 + 0.25 * Math.Sin(s * 14)); p.look = -0.16 * h + Math.Sin(s * 14) * 0.07; p.shut = h; p.ears = -0.25 * h; }) },
                    new() { MakeBase(p => p.sit = 1), MakeAct(2.2, (p, t, s) => { p.look = 0.18 * Hold(t); p.ears = Math.Sin(s * 4) * 0.25; p.mouth = 0.5 + 0.5 * Math.Sin(s * 40); }) },
                    new() { MakeBase(_ => { }), Binky(), MakeRest(0.2) },
                    new() { MakeBase(p => { p.lie = 1; p.ears = -0.55; }), MakeRest(3), Blink() }
                };
            default:
                return new() {
                    new() { MakeBase(_ => { }), MakeAct(1.7, (p, t, s) => { double h = Hold(t); p.flap = -1 + h + h * Math.Sin(s * 21); p.squash = -0.05 * h; p.look = 0.25 * h; p.mouth = 0.7 * h; }) },
                    new() { MakeBase(_ => { }), MakeAct(2.3, (p, t, s) => { double h = Hold(t); p.look = -0.75 * h + Math.Sin(s * 11) * 0.07 * h; p.drop = 1.2 * h; p.shut = 0.8 * h; p.reach = 0.4; }) },
                    new() { MakeBase(_ => { }), MakeAct(1.6, (p, _, s) => { p.roll = Math.Sin(s * 7) * 0.13; p.flap = -0.6 + Math.Sin(s * 7) * 0.3; }) },
                    new() { MakeBase(_ => { }), MakeAct(0.5, (p, t, _) => { p.lift = Math.Sin(t * Math.PI) * 2.6; p.flap = Math.Sin(t * Math.PI); p.squash = t < 0.1 || t > 0.9 ? 0.1 : 0; }), MakeRest(0.15), Blink() },
                    new() { MakeBase(_ => { }), MakeAct(2.2, (p, t, _) => p.look = Math.Sin(t * 2 * Math.PI) * 0.3) }
                };
        }
    }
}

// Draws the chosen pet inside the resting notch and drives its animation.
public sealed class PetView : FrameworkElement
{
    readonly Stopwatch clock = Stopwatch.StartNew();
    PetActor? actor;
    PetKind? current;
    bool hooked, onStage, still;
    double last, petScale = 1;
    double gapPx;
    bool walks = true, music;
    public Func<bool> Away = () => false;
    public Action<bool>? FloorChanged;
    public Action? VisitDone;
    public bool FloorDown => actor?.floorDown ?? false;
    public bool Finished => actor?.finished ?? false;
    public bool Visiting => actor?.visiting ?? false;
    public bool Still { get => still; set { still = value; if (value) Unhook(); else if (onStage) Hook(); } }

    public PetView()
    {
        IsHitTestVisible = false;
        ClipToBounds = true;
        Visibility = Visibility.Collapsed;
        Unloaded += (_, _) => Unhook();
    }

    public PetKind? Kind => current;

    public void SetKind(PetKind? kind)
    {
        if (current == kind && (kind == null || actor != null)) return;
        current = kind;
        if (kind == null) { actor = null; Hide(); return; }
        actor = new PetActor(kind.Value) { away = () => Away(), lively = false };
        actor.Greet();
        if (onStage) InvalidateVisual();
    }

    public void Configure(double width, double height, double gap, bool walk, bool dance)
    {
        gapPx = gap; walks = walk; music = dance;
        if (actor == null) return;
        double room = Math.Max(12, height);
        petScale = Math.Min(1, (room - 3) / 19.5);
        if (petScale < 0.2) petScale = 0.2;
        var w = new PetWorld
        {
            width = Math.Max(40, width / petScale),
            walks = walks,
            low = room / petScale < 27,
            gapLo = gapPx > 0 ? gapPx / petScale : null,
            gapHi = gapPx > 0 ? (width - gapPx) / petScale : null
        };
        bool moved = actor.visiting ? false : Math.Abs(w.width - actor.world.width) > 0.6 || w.HasGap != actor.world.HasGap ||
            (w.HasGap && (Math.Abs(w.gapLo!.Value - actor.world.gapLo!.Value) > 0.05 || Math.Abs(w.gapHi!.Value - actor.world.gapHi!.Value) > 0.05));
        if (actor.visiting) actor.Settle();
        bool wasMusic = actor.music;
        actor.world = w;
        actor.music = music;
        if (music && !wasMusic) actor.StartDancing();
        if (moved || actor.finished) actor.Settle();
        Show(true);
        if (onStage) InvalidateVisual();
    }

    public void Home(double width, double height, double gap, bool walk, bool away, bool dance = false) =>
        Configure(width, height, gap, walk, dance);

    // A visit walks in from one side, stops in the middle, and leaves the other side.
    public void Visit(double width, double height, bool walk, bool dance)
    {
        if (actor == null) return;
        double room = Math.Max(12, height);
        petScale = Math.Clamp(Math.Min(1, (room - 3) / 19.5), 0.2, 1);
        var w = new PetWorld {
            width = Math.Max(40, width / petScale), walks = walk, low = room / petScale < 27
        };
        bool changed = Math.Abs(w.width - actor.world.width) > 0.6 || actor.world.HasGap || actor.world.gapLo != null;
        actor.world = w;
        actor.music = dance;
        if (!actor.visiting || actor.finished || changed) actor.Visit();
        Show(true);
        if (onStage) InvalidateVisual();
    }

    public void Show(bool visible)
    {
        if (visible == onStage) return;
        onStage = visible;
        if (visible && actor != null)
        {
            Visibility = Visibility.Visible;
            last = clock.Elapsed.TotalSeconds;
            if (!still) Hook();
            InvalidateVisual();
        }
        else
        {
            Unhook();
            Visibility = Visibility.Collapsed;
        }
    }

    public void Hide() => Show(false);

    // Drops the current visit and sends the pet home.
    public void Leave() => actor?.Settle();

    // Shows off right after being picked.
    public void Greet() => actor?.Greet();

    public void StepForSnapshot(double seconds, bool sit = false)
    {
        if (actor == null) return;
        if (sit && actor.kind != PetKind.Parrot && actor.kind != PetKind.Penguin) { actor.HoldStill(); }
        else actor.Greet();
        bool floor = actor.floorDown, finished = actor.finished;
        for (int i = 0; i < (int)(seconds * 60); i++)
        {
            actor.Advance(1.0 / 60);
            if (floor != actor.floorDown) { floor = actor.floorDown; FloorChanged?.Invoke(floor); }
            if (!finished && actor.finished) { finished = true; VisitDone?.Invoke(); }
        }
        InvalidateVisual();
    }

    void Hook()
    {
        if (hooked || still) return;
        hooked = true;
        CompositionTarget.Rendering += OnFrame;
    }

    void Unhook()
    {
        if (!hooked) return;
        hooked = false;
        CompositionTarget.Rendering -= OnFrame;
    }

    void OnFrame(object? sender, EventArgs e)
    {
        if (!onStage || actor == null) return;
        double now = clock.Elapsed.TotalSeconds;
        double dt = Math.Clamp(now - last, 0, 0.05);
        last = now;
        bool floor = actor.floorDown, finished = actor.finished;
        if (actor.Advance(dt)) InvalidateVisual();
        if (floor != actor.floorDown) FloorChanged?.Invoke(actor.floorDown);
        if (!finished && actor.finished) VisitDone?.Invoke();
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        if (actor == null || ActualWidth < 2 || ActualHeight < 2) return;
        double facing = actor.facing;
        if (Math.Abs(facing) < 0.12) facing = facing < 0 ? -0.12 : 0.12;
        double s = petScale;
        var m = new Matrix(s * facing, 0, 0, -s, actor.x * s, ActualHeight - 1.5);
        PetArt.Draw(new PetPaint(dc, m), actor.kind, actor.pose);
    }
}
