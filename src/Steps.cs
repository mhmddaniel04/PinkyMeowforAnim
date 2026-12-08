using System;
using System.Drawing;
using System.Windows.Forms;

namespace PinkKitty
{
    /// <summary>One small piece of a behaviour (play an animation, walk somewhere, jump...). Activities are queues of steps.</summary>
    internal abstract class Step
    {
        public bool Started;
        public virtual bool HandlesAir => false;
        public virtual void Begin(Pet p) { }
        /// <summary>Returns true when finished.</summary>
        public abstract bool Tick(Pet p, double dt);
    }

    /// <summary>Runs an action instantly.</summary>
    internal sealed class DoStep : Step
    {
        readonly Action<Pet> act;
        public DoStep(Action<Pet> a) { act = a; }
        public override bool Tick(Pet p, double dt) { act(p); return true; }
    }

    /// <summary>Plays (part of) an animation forwards or backwards a number of times.</summary>
    internal sealed class AnimStep : Step
    {
        readonly AnimId a; readonly bool rev, fromCurrent; readonly int loops; int from, to; readonly double fpsMul;
        int done;
        public AnimStep(AnimId a, bool reverse = false, bool fromCurrent = false, int loops = 1, int from = 0, int to = -1, double fpsMul = 1)
        { this.a = a; rev = reverse; this.fromCurrent = fromCurrent; this.loops = Math.Max(1, loops); this.from = from; this.to = to; this.fpsMul = fpsMul; }

        public override void Begin(Pet p)
        {
            var d = Sprites.Defs[(int)a];
            if (to < 0 || to >= d.Frames) to = d.Frames - 1;
            double start = rev ? to + 0.999 : from;
            if (fromCurrent && p.Anim == a) start = p.Frame;
            p.SetAnim(a, start);
        }

        public override bool Tick(Pet p, double dt)
        {
            double fps = Sprites.Defs[(int)a].Fps * fpsMul;
            double f = p.Frame + (rev ? -1 : 1) * fps * dt;
            if (!rev && f >= to + 1)
            {
                if (++done >= loops) { p.Frame = to; return true; }
                f = from + (f - (to + 1));
            }
            else if (rev && f < from)
            {
                if (++done >= loops) { p.Frame = from; return true; }
                f = to + 1 - (from - f);
            }
            p.Frame = f;
            return false;
        }
    }

    /// <summary>Loops an animation (or a frame range) for a while, optionally until a condition holds.</summary>
    internal sealed class HoldStep : Step
    {
        readonly AnimId a; readonly double dur; int from, to; readonly double fpsMul;
        public Func<Pet, bool> Until; public Action<Pet, double> Each;
        double t;
        public HoldStep(AnimId a, double seconds, int from = 0, int to = -1, double fpsMul = 1)
        { this.a = a; dur = seconds; this.from = from; this.to = to; this.fpsMul = fpsMul; }

        public override void Begin(Pet p)
        {
            var d = Sprites.Defs[(int)a];
            if (to < 0 || to >= d.Frames) to = d.Frames - 1;
            if (p.Anim != a || p.Frame < from || p.Frame >= to + 1) p.SetAnim(a, from);
        }

        public override bool Tick(Pet p, double dt)
        {
            t += dt;
            double f = p.Frame + Sprites.Defs[(int)a].Fps * fpsMul * p.AnimMul * dt;
            if (f >= to + 1) f = from + ((f - from) % (to + 1 - from));
            p.Frame = f;
            Each?.Invoke(p, dt);
            if (Until != null && Until(p)) return true;
            return t >= dur;
        }
    }

    /// <summary>Walks or runs to a (possibly moving) x position on the current surface.</summary>
    internal sealed class MoveStep : Step
    {
        readonly Func<Pet, double> target; readonly bool run; readonly double tol, maxTime;
        double t;
        public MoveStep(double x, bool run, double tolerance = 3, double maxTime = 30) : this(_ => x, run, tolerance, maxTime) { }
        public MoveStep(Func<Pet, double> target, bool run, double tolerance = 3, double maxTime = 30)
        { this.target = target; this.run = run; tol = tolerance; this.maxTime = maxTime; }

        public override bool Tick(Pet p, double dt)
        {
            t += dt;
            var r = p.Locomote(target(p), run, dt, p.U(tol));
            if (r != Pet.MoveResult.Moving) { p.B.VX = 0; if (p.Anim == AnimId.Walk || p.Anim == AnimId.Run) p.SetAnim(AnimId.Idle); return true; }
            return t > maxTime;
        }
    }

    /// <summary>A real physical jump: crouch, launch on a ballistic arc, fly, land.</summary>
    internal sealed class JumpStep : Step
    {
        readonly Func<Pet, (double x, double y, double apexExtra)> plan;
        readonly bool jumpingDown;
        public Action<Pet> OnLand;
        int phase; double crouchFps;
        public override bool HandlesAir => true;

        public JumpStep(Func<Pet, (double, double, double)> plan, bool jumpingDown = false, double crouchFps = 16)
        { this.plan = plan; this.jumpingDown = jumpingDown; this.crouchFps = crouchFps; }

        public override void Begin(Pet p)
        {
            p.B.VX = 0;
            var (x, _, _) = plan(p);
            p.FaceToward(x);
            p.SetAnim(AnimId.Jump, 0);
            phase = 0;
        }

        public override bool Tick(Pet p, double dt)
        {
            switch (phase)
            {
                case 0: // crouch
                    if (p.B.InAir) { phase = 1; return false; }
                    p.Frame += crouchFps * dt;
                    if (p.Frame >= 3)
                    {
                        var (tx, ty, extra) = plan(p);
                        var (vx, vy) = p.Ballistic(tx, ty, extra);
                        p.FaceToward(tx);
                        p.B.Launch(vx, vy, jumpingDown);
                        p.Energy -= 0.8;
                        phase = 1;
                        p.AirFrame();
                    }
                    return false;
                case 1: // airborne (physics integrated by Pet)
                    if (p.B.InAir) { p.AirFrame(); return false; }
                    phase = 2;
                    p.SetAnim(AnimId.Jump, p.B.LastImpact > p.U(900) ? 8 : 10);
                    OnLand?.Invoke(p);
                    return false;
                default: // landing recovery
                    if (p.B.InAir) { phase = 1; return false; }
                    p.Frame += 16 * dt;
                    if (p.Frame >= 13.99) { p.SetAnim(AnimId.Idle); return true; }
                    return false;
            }
        }
    }

    /// <summary>Unplanned fall: walked off a window, window closed under the cat, or dropped after being carried.</summary>
    internal sealed class FallStep : Step
    {
        bool landed;
        public override bool HandlesAir => true;
        public override bool Tick(Pet p, double dt)
        {
            if (p.B.InAir) { landed = false; p.AirFrame(); return false; }
            if (!landed)
            {
                landed = true;
                bool big = p.B.LastImpact > p.U(1100);
                p.SetAnim(AnimId.Jump, big ? 8 : 10);
                if (p.B.LastImpact > p.U(1700)) { p.Fx.Spawn(FxKind.Sparkle, p.HeadX(), p.HeadY() - 6, 3); p.Say(p.Pick("Oof!", "Mrrf!", "*lands*")); }
            }
            p.Frame += 16 * dt;
            if (p.Frame >= 13.99) { p.SetAnim(AnimId.Idle); return true; }
            return false;
        }
    }

    /// <summary>Deep sleep (lying on the taskbar). Recovers energy.</summary>
    internal sealed class SleepStep : Step
    {
        readonly double minT, maxT; double t;
        public SleepStep(double min, double max) { minT = min; maxT = max; }
        public override void Begin(Pet p) { if (p.Anim != AnimId.Sleep) p.SetAnim(AnimId.Sleep, 0); }
        public override bool Tick(Pet p, double dt)
        {
            t += dt;
            p.Frame = (p.Frame + Sprites.Defs[(int)AnimId.Sleep].Fps * dt) % 16;
            p.Energy = Math.Min(100, p.Energy + 0.9 * dt);
            return (p.Energy >= 100 && t >= minT) || t >= maxT;
        }
    }

    /// <summary>Being petted: eyes closed, purring, hearts.</summary>
    internal sealed class PurrStep : Step
    {
        double t, heart;
        public override void Begin(Pet p) { p.SetAnim(AnimId.Groom, 12); }
        public override bool Tick(Pet p, double dt)
        {
            t += dt; heart -= dt;
            p.Frame += 4 * dt; if (p.Frame >= 16) p.Frame = 12 + (p.Frame - 16);
            if (heart <= 0) { heart = 0.55; p.Fx.Spawn(FxKind.Heart, p.HeadX(), p.HeadY() - 10); }
            p.Affection = Math.Min(100, p.Affection + 2.5 * dt);
            return p.SincePetMove > 1.8 || t > 30;
        }
    }

    /// <summary>Chases the mouse cursor: runs after it, swats at it, pounces when it's just overhead.</summary>
    internal sealed class ChaseStep : Step
    {
        readonly double dur; double t, still, pounceCd, sayCd, swatCd;
        Point last;
        public ChaseStep(double seconds) { dur = seconds; }
        public override void Begin(Pet p) { last = Cursor.Position; }

        public override bool Tick(Pet p, double dt)
        {
            t += dt; pounceCd -= dt; sayCd -= dt; swatCd -= dt;
            var c = Cursor.Position;
            bool moved = Math.Abs(c.X - last.X) + Math.Abs(c.Y - last.Y) > 1;
            last = c;
            still = moved ? 0 : still + dt;
            if (t > dur || still > 5) return true;

            var (l, r) = p.B.Span(p.U(20));
            double tx = Mth.Clamp(c.X, l, r);
            double dx = tx - p.B.X;
            double above = p.B.Y - c.Y;
            bool sameColumn = Math.Abs(c.X - tx) < p.U(40);

            if (Math.Abs(dx) > p.U(30))
            {
                var res = p.Locomote(tx, Math.Abs(dx) > p.U(170), dt, p.U(20));
                if (res == Pet.MoveResult.Blocked) { p.SetAnim(AnimId.Idle); }
                return false;
            }

            p.B.VX = 0;
            p.FaceToward(c.X);
            if (above > -p.U(40) && above < p.U(95) && sameColumn && swatCd <= 0)
            {
                swatCd = 1.2;
                // cursor right in front: swat at it (standing pounce-wiggle)
                // sit down quickly, bat at it a few times, stand back up (pushed in reverse order)
                p.PushFront(new AnimStep(AnimId.SitDown, reverse: true, fpsMul: 2.5));
                p.PushFront(new AnimStep(AnimId.Play, from: 2, to: 5, loops: 2, fpsMul: 1.5));
                p.PushFront(new AnimStep(AnimId.SitDown, fpsMul: 2.5));
                if (sayCd <= 0) { sayCd = 4; p.Say(p.Pick("Gotcha!", "Mrrp!", "*swat*")); }
                return false;
            }
            if (above >= p.U(95) && above < p.MaxJump && sameColumn && pounceCd <= 0)
            {
                // cursor hovering just overhead: leap up at it
                pounceCd = 1.4;
                double apex = c.Y + p.U(18);
                double landX = Mth.Clamp(c.X + p.Facing * p.U(20), l, r);
                p.PushFront(new JumpStep(pp => (landX, pp.B.Y, Math.Max(pp.U(10), pp.B.Y - apex))));
                p.Fx.Spawn(FxKind.Exclaim, p.HeadX(), p.HeadY() - 14);
                return false;
            }
            if (p.Anim != AnimId.Idle) p.SetAnim(AnimId.Idle);
            p.Frame = (p.Frame + 10 * dt) % 16;
            return false;
        }
    }

    /// <summary>Plays with the yarn ball: stalks it, wiggles, pounces and bats it away.</summary>
    internal sealed class BallStep : Step
    {
        readonly Toy ball; double t, wiggle, give; int hits, maxHits; int phase;
        public BallStep(Toy ball, int maxHits) { this.ball = ball; this.maxHits = maxHits; }

        public override bool Tick(Pet p, double dt)
        {
            t += dt;
            if (ball.Dead || hits >= maxHits || t > 40) return true;
            bool sameSurface = !ball.B.InAir && ball.B.Surf != null && p.SameSurface(ball.B.Surf);
            if (!sameSurface)
            {
                give += dt;
                p.B.VX = 0; p.FaceToward(ball.B.X);
                if (p.Anim != AnimId.Idle) p.SetAnim(AnimId.Idle);
                p.Frame = (p.Frame + 10 * dt) % 16;
                return give > (ball.B.InAir ? 4 : 2.5);
            }
            give = 0;
            double dir = Math.Sign(ball.B.X - p.B.X); if (dir == 0) dir = p.Facing;
            double dist = Math.Abs(ball.B.X - p.B.X);
            if (phase == 0)
            {
                double want = ball.B.X - dir * p.U(85);
                if (dist > p.U(120) || dist < p.U(55))
                {
                    var (l, r) = p.B.Span(p.U(20));
                    want = Mth.Clamp(want, l, r);
                    var res = p.Locomote(want, dist > p.U(220), dt, p.U(10));
                    if (res == Pet.MoveResult.Moving) return false;
                    if (Math.Abs(ball.B.X - p.B.X) > p.U(140) && res != Pet.MoveResult.Blocked) return false;
                }
                p.B.VX = 0; p.FaceToward(ball.B.X);
                phase = 1; wiggle = 0.35 + p.R.NextDouble() * 0.4;
                p.SetAnim(AnimId.Jump, 1);
                return false;
            }
            if (phase == 1)
            {
                // butt wiggle before the pounce
                wiggle -= dt;
                p.Frame = 1 + ((int)(t * 9) % 2);
                p.FaceToward(ball.B.X);
                if (wiggle > 0) return false;
                phase = 0;
                double landX = ball.B.X + ball.B.VX * 0.3 - dir * p.U(10);
                var (l, r) = p.B.Span(p.U(20));
                landX = Mth.Clamp(landX, l, r);
                var jump = new JumpStep(pp => (landX, pp.B.Y, pp.U(30)), crouchFps: 30);
                jump.OnLand = pp =>
                {
                    if (!ball.Dead && Math.Abs(ball.B.X - pp.B.X) < pp.U(55) && Math.Abs(ball.B.Y - pp.B.Y) < pp.U(30))
                    {
                        hits++;
                        double power = pp.U(260 + pp.R.NextDouble() * 420);
                        ball.Kick(pp.Facing * power, -pp.U(120 + pp.R.NextDouble() * 380));
                        pp.Fx.Spawn(FxKind.Sparkle, pp.HeadX() + pp.Facing * 18, pp.HeadY() + 20);
                        if (pp.R.NextDouble() < 0.35) pp.Say(pp.Pick("Mine!", "Nya!", "Hehe~", "*bap*"));
                    }
                };
                p.PushFront(jump);
                return false;
            }
            return false;
        }
    }
}
