using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;
using static PinkKitty.Native;

namespace PinkKitty
{
    internal enum Pose { Stand, Sit, Lie }

    /// <summary>The cat: body + animation + behaviour ("brain") + interaction + rendering.</summary>
    internal sealed class Pet : IDisposable
    {
        public readonly Body B = new Body();
        public readonly Effects Fx = new Effects();
        public readonly Random R = new Random();
        public readonly Settings Cfg;
        readonly Sprites spr;
        readonly App app;
        internal readonly LayeredWindow Win;

        public int Facing = 1;
        public AnimId Anim = AnimId.Idle;
        public double Frame;
        public bool Compensate;   // draw airborne frames so the paws sit at the body position
        public bool ShowShadow = true;
        public string Activity = "Arriving";

        public double S { get; private set; } = 1;
        public double U(double v) => v * S;
        public double SpeedMul => Mth.Clamp(Cfg.Speed / 100.0, 0.3, 3);
        public double AnimMul => 1;
        public double WalkSpeed => U(48) * SpeedMul;
        public double RunSpeed => U(175) * SpeedMul;
        public double MaxJump => U(340);
        public double ActFactor => Mth.Clamp(Cfg.Activity / 5.0, 0.2, 2.0);

        public double Energy { get => Cfg.Energy; set => Cfg.Energy = Mth.Clamp(value, 0, 100); }
        public double Affection { get => Cfg.Affection; set => Cfg.Affection = Mth.Clamp(value, 0, 100); }

        readonly List<Step> steps = new List<Step>();
        public Step FrontStep => steps.Count > 0 ? steps[0] : null;

        // interaction state
        bool pressed, dblPress, dragging;
        Point pressPos; double pressTime;
        double grabOffX, grabOffY, dragVX, dragVY;
        readonly List<double> clickTimes = new List<double>();
        double petAccum, lastPetMove = -100, heartCd, sleepPokeT = -100;
        Point lastCursor; double cursorSpeed, interest, chaseCd = 20, lookCd, playCd = 5, eatCd, idleOnWindow;
        double sniffT;
        bool justWoke;
        double now;
        int canvasW, canvasH; float feetCY;
        (AnimId, int, int, bool, bool) lastKey;
        bool fxWasActive, forceRedraw = true;

        public bool Dragging => dragging;
        public double SincePetMove => now - lastPetMove;

        public Pet(App app, Sprites sprites, Settings cfg)
        {
            this.app = app; spr = sprites; Cfg = cfg;
            Win = new LayeredWindow(10, 10, "Pink Kitty");
            Win.Mouse += OnMouse;
            ApplyScale(true);
            Spawn();
        }

        public void ApplyScale(bool force = false)
        {
            double s = Mth.Clamp(Cfg.Scale, 0.4, 4);
            if (!force && Math.Abs(s - S) < 0.001) return;
            S = s;
            B.HalfW = U(34); B.Height = U(72); B.Gravity = U(2600);
            canvasW = (int)Math.Ceiling(190 * S);
            canvasH = (int)Math.Ceiling(160 * S);
            feetCY = (float)(152 * S);
            Win.Resize(canvasW, canvasH);
            forceRedraw = true;
        }

        /// <summary>Drops the kitty in from the top of the screen, near the middle.</summary>
        public void Spawn()
        {
            World.RefreshScreens();
            var pri = Array.FindIndex(World.Bounds, b => b.Contains(Screen.PrimaryScreen.Bounds.Location));
            if (pri < 0) pri = 0;
            var w = World.Work[pri];
            B.X = w.Left + w.Width * (0.3 + R.NextDouble() * 0.4);
            B.Y = w.Top + U(80);
            B.VX = 0; B.VY = 0; B.Drop();
            steps.Clear();
            steps.Add(new FallStep());
            steps.Add(new DoStep(p => { p.Say(p.Pick("Hi! ♥", "Meow!", "Mrrp~")); p.Fx.Spawn(FxKind.Heart, p.HeadX(), p.HeadY() - 8, 2); }));
            Activity = "Arriving";
        }

        public void EnsureOnScreen()
        {
            if (World.ScreenAt(B.X, B.Y - 10) < 0 && World.ScreenAt(B.X, B.Y - B.Height) < 0) Spawn();
            else if (B.Surf != null && B.Surf.IsGround) B.UpdateSurface();
        }

        // ───────────────────────────── helpers used by steps ─────────────────────────────

        public void SetAnim(AnimId a, double frame = 0) { Anim = a; Frame = frame; Compensate = false; ShowShadow = true; }
        public int FrameIndex => Math.Clamp((int)Math.Floor(Frame), 0, Sprites.Defs[(int)Anim].Frames - 1);
        public string Pick(params string[] s) => s[R.Next(s.Length)];
        public void Say(string text) { if (Cfg.Bubbles) Fx.Say(text); }
        public void FaceToward(double x) { if (Math.Abs(x - B.X) > 2) Facing = x > B.X ? 1 : -1; }
        public void PushFront(Step s) { steps.Insert(0, s); }
        public bool SameSurface(Surface s)
        {
            if (B.Surf == null || s == null) return false;
            if (B.Surf.IsGround && s.IsGround) return Math.Abs(B.Surf.Y - s.Y) < 3;
            return B.Surf.Hwnd == s.Hwnd;
        }

        public Pose CurrentPose()
        {
            switch (Anim)
            {
                case AnimId.Sit: case AnimId.Groom: case AnimId.Play: return Pose.Sit;
                case AnimId.Sleep: return Pose.Lie;
                case AnimId.SitDown: return FrameIndex >= 4 ? Pose.Sit : Pose.Stand;
                case AnimId.LieDown: return FrameIndex >= 4 ? Pose.Lie : Pose.Sit;
                default: return Pose.Stand;
            }
        }

        /// <summary>Head position in sprite pixels relative to the feet (for hearts and speech bubbles).</summary>
        public double HeadX() => Facing * (CurrentPose() == Pose.Lie ? 26 : 22);
        public double HeadY() => CurrentPose() == Pose.Lie ? -32 : (Anim == AnimId.Stretch ? -48 : -62);

        public enum MoveResult { Moving, Arrived, Blocked }

        /// <summary>Smooth walking/running toward x with acceleration, braking, turning around and distance-synced leg animation.</summary>
        public MoveResult Locomote(double tx, bool run, double dt, double tol)
        {
            var (l, r) = B.Span(U(22));
            tx = Mth.Clamp(tx, l, r);
            double dx = tx - B.X;
            bool arrived = Math.Abs(dx) <= tol;
            int want = Math.Sign(dx);
            double vmax = run ? RunSpeed : WalkSpeed;
            double accel = (run ? U(900) : U(330)) * SpeedMul;
            double target;
            if (arrived || want == 0) target = 0;
            else if (want != Facing)
            {
                target = 0;
                if (Math.Abs(B.VX) < U(10)) { Facing = want; B.VX = 0; }
            }
            else target = want * Math.Min(vmax, Math.Sqrt(2 * accel * Math.Abs(dx)) + U(8));
            B.VX = Approach(B.VX, target, accel * dt);
            if (B.MoveGround(B.X + B.VX * dt)) { B.VX = 0; return MoveResult.Blocked; }
            AnimateLocomotion(dt);
            if (arrived && Math.Abs(B.VX) < U(8)) { B.VX = 0; return MoveResult.Arrived; }
            return MoveResult.Moving;
        }

        static double Approach(double v, double target, double step)
        {
            if (v < target) return Math.Min(target, v + step);
            return Math.Max(target, v - step);
        }

        public void AnimateLocomotion(double dt)
        {
            double sp = Math.Abs(B.VX);
            if (sp < U(4))
            {
                if (Anim != AnimId.Idle) SetAnim(AnimId.Idle);
                Frame = (Frame + 10 * dt) % 16;
                return;
            }
            bool running = sp > WalkSpeed * 1.45;
            var want = running ? AnimId.Run : AnimId.Walk;
            if (Anim != want)
            {
                double keep = (Anim == AnimId.Walk || Anim == AnimId.Run) ? Frame : 0;
                SetAnim(want, keep);
            }
            double cycle = running ? U(115) : U(52); // pixels travelled per full 12-frame cycle
            Frame = (Frame + sp * dt / cycle * 12) % 12;
            Energy -= (running ? 0.45 : 0.1) * dt;
        }

        /// <summary>Picks the jump frame matching the current vertical speed.</summary>
        public void AirFrame()
        {
            double vy = B.VY;
            int f = vy < -U(800) ? 3 : vy < -U(250) ? 4 : vy < U(150) ? 5 : vy < U(600) ? 6 : 7;
            SetAnim(AnimId.Jump, f);
            Compensate = true; ShowShadow = false;
            if (Math.Abs(B.VX) > U(30)) Facing = B.VX > 0 ? 1 : -1;
        }

        /// <summary>Initial velocity for an arc from the feet to (tx, ty), peaking `extra` pixels above the higher end.</summary>
        public (double, double) Ballistic(double tx, double ty, double extra)
        {
            double g = B.Gravity;
            double apex = Math.Min(B.Y, ty) - Math.Max(U(6), extra);
            double h1 = B.Y - apex, h2 = ty - apex;
            double vy = -Math.Sqrt(2 * g * h1);
            double T = Math.Sqrt(2 * h1 / g) + Math.Sqrt(2 * Math.Max(1, h2) / g);
            return ((tx - B.X) / T, vy);
        }

        // ───────────────────────────── main update ─────────────────────────────

        public void Update(double dt, double time)
        {
            now = time;
            Fx.Enabled = Cfg.Bubbles;
            Fx.Update(dt);
            Affection += (55 - Affection) * 0.002 * dt;
            Energy -= 0.02 * dt;

            if (dragging) UpdateDrag(dt);
            else
            {
                if (B.InAir) B.StepAir(dt);
                else B.UpdateSurface();

                if (B.InAir && (steps.Count == 0 || !steps[0].HandlesAir))
                {
                    if (CurrentPose() == Pose.Lie) { Say("!!"); Fx.Spawn(FxKind.Exclaim, HeadX(), HeadY() - 12); }
                    steps.Clear(); steps.Add(new FallStep()); Activity = "Falling!";
                }

                if (!B.InAir)
                {
                    CheckPetting(dt);
                    CheckChaseTrigger(dt);
                    CheckTreats(dt);
                    LookAtCursor(dt);
                    if (B.Surf != null && !B.Surf.IsGround) idleOnWindow += dt; else idleOnWindow = 0;
                }

                if (steps.Count == 0) Think();
                if (steps.Count > 0)
                {
                    var s = steps[0];
                    if (!s.Started) { s.Started = true; s.Begin(this); }
                    if (s.Tick(this, dt)) steps.Remove(s);
                }
            }
            playCd -= dt; chaseCd -= dt; eatCd -= dt;
            Render();
        }

        // ───────────────────────────── brain ─────────────────────────────

        void Do(string name, List<Step> l) { steps.Clear(); steps.AddRange(l); Activity = name; }

        /// <summary>Adds the in-between animations needed to get from the current pose to the wanted one.</summary>
        void Transition(List<Step> l, Pose target)
        {
            var pose = CurrentPose();
            if (pose == target) return;
            if (pose == Pose.Lie)
            {
                l.Add(new AnimStep(AnimId.LieDown, reverse: true, fromCurrent: Anim == AnimId.LieDown && l.Count == 0));
                pose = Pose.Sit;
            }
            if (pose == Pose.Sit && target == Pose.Stand)
            {
                l.Add(new AnimStep(AnimId.SitDown, reverse: true, fromCurrent: Anim == AnimId.SitDown && l.Count == 0));
                return;
            }
            if (pose == Pose.Stand)
            {
                l.Add(new AnimStep(AnimId.SitDown, fromCurrent: Anim == AnimId.SitDown && l.Count == 0));
                pose = Pose.Sit;
            }
            if (pose == Pose.Sit && target == Pose.Lie)
                l.Add(new AnimStep(AnimId.LieDown, fromCurrent: Anim == AnimId.LieDown && l.Count == 0));
        }

        double Rnd(double a, double b) => a + R.NextDouble() * (b - a);

        void Think()
        {
            if (!B.InAir && B.Surf == null) return;
            var fish = app.Toys.FirstOrDefault(t => t.K == Toy.Kind.Fish && !t.Dead && !t.B.InAir && !t.Dragging);
            if (fish != null && eatCd <= 0 && ActEat(fish)) return;
            var ball = app.Toys.FirstOrDefault(t => t.K == Toy.Kind.Ball && !t.Dead && !t.Dragging);
            if (ball != null && playCd <= 0 && Energy > 12 && R.NextDouble() < 0.75) { ActBall(ball); return; }
            if (Cfg.Chase == ChaseMode.Always && Energy > 5 && CursorReachable()) { ActChase(Rnd(20, 40), quiet: true); return; }
            if (justWoke) { justWoke = false; if (R.NextDouble() < 0.85) { ActStretch(); return; } }

            var pose = CurrentPose();
            double act = ActFactor;
            int hour = DateTime.Now.Hour;
            bool night = hour >= 23 || hour < 6;
            double sleepy = Energy < 12 ? 200 : Energy < 30 ? 5 : Energy < 55 ? 0.5 : 0.04;
            if (night) sleepy *= 2;
            bool onWindow = B.Surf != null && !B.Surf.IsGround;
            bool wander = Cfg.Wander;
            var climbTarget = Cfg.ClimbWindows && wander && !onWindow && Energy > 25 ? FindClimbTarget() : null;

            var options = new List<(double w, Action a)>
            {
                (1.4, () => ActIdle(Rnd(2, 5))),
                (wander ? 3.6 * act : 0, () => ActWalk(false)),
                (wander ? 0.55 * act * (Energy / 100) : 0, () => ActWalk(true)),
                (2.0 / Math.Sqrt(act) * (pose == Pose.Sit ? 1.6 : 1), () => ActSit(Rnd(4, 12) / Math.Sqrt(act), false)),
                (1.2, () => ActSit(Rnd(2, 5), true)),
                (0.5, () => ActStretch()),
                (0.8 * act * (Energy > 30 ? 1 : 0.3), () => ActPlay()),
                (sleepy, () => ActSleep(false)),
                (climbTarget != null ? 1.5 * act : 0, () => ActClimb(climbTarget)),
                (onWindow ? 0.8 + idleOnWindow / 30.0 + (Energy < 40 ? 2 : 0) : 0, () => ActJumpDown()),
                (wander ? 0.18 * act : 0, () => ActHop()),
            };
            double total = options.Sum(o => o.w);
            double pick = R.NextDouble() * total;
            foreach (var o in options)
            {
                if ((pick -= o.w) <= 0 && o.w > 0) { o.a(); return; }
            }
            ActIdle(3);
        }

        void ActIdle(double sec)
        {
            var l = new List<Step>(); Transition(l, Pose.Stand);
            l.Add(new HoldStep(AnimId.Idle, sec));
            Do("Looking around", l);
        }

        void ActWalk(bool run)
        {
            var (lo, hi) = B.Span(U(24));
            if (hi - lo < U(10)) { ActIdle(2); return; }
            double dist = run ? Rnd(U(350), U(900)) : Rnd(U(120), U(500));
            int dir = R.NextDouble() < 0.5 ? -1 : 1;
            if (B.X + dir * dist > hi || B.X + dir * dist < lo) dir = -dir;
            double tx = Mth.Clamp(B.X + dir * dist, lo, hi);
            var l = new List<Step>(); Transition(l, Pose.Stand);
            l.Add(new MoveStep(tx, run));
            if (run && R.NextDouble() < 0.4) l.Add(new DoStep(p => p.Fx.Spawn(FxKind.Sparkle, p.HeadX(), p.HeadY(), 2)));
            l.Add(new HoldStep(AnimId.Idle, Rnd(0.8, 2.5)));
            if (run) Say(Pick("Zoomies!", "Nyoom~", "Wheee!"));
            Do(run ? "Zoomies!" : "Strolling around", l);
        }

        void ActSit(double sec, bool groom)
        {
            var l = new List<Step>(); Transition(l, Pose.Sit);
            if (groom)
            {
                l.Add(new HoldStep(AnimId.Sit, Rnd(0.5, 1.5)));
                l.Add(new AnimStep(AnimId.Groom, loops: R.Next(1, 3)));
                l.Add(new HoldStep(AnimId.Sit, sec));
                Do("Grooming", l);
            }
            else
            {
                l.Add(new HoldStep(AnimId.Sit, sec));
                Do("Sitting pretty", l);
            }
        }

        void ActStretch()
        {
            var l = new List<Step>(); Transition(l, Pose.Stand);
            l.Add(new AnimStep(AnimId.Stretch, from: 0, to: 4));
            l.Add(new HoldStep(AnimId.Stretch, Rnd(0.8, 1.6), 5, 10, 0.6));
            l.Add(new AnimStep(AnimId.Stretch, from: 11, to: 15));
            if (R.NextDouble() < 0.5) l.Insert(Math.Min(1, l.Count), new DoStep(p => p.Say(p.Pick("Mrrrow~", "*yaaawn*", "Mmmh~"))));
            Do("Stretching", l);
        }

        void ActPlay()
        {
            var l = new List<Step>(); Transition(l, Pose.Sit);
            l.Add(new AnimStep(AnimId.Play, loops: R.Next(1, 3)));
            l.Add(new HoldStep(AnimId.Sit, Rnd(1, 3)));
            if (R.NextDouble() < 0.5) l.Insert(0, new DoStep(p => p.Fx.Spawn(FxKind.Note, p.HeadX(), p.HeadY() - 8)));
            Do("Playing", l);
        }

        void ActHop()
        {
            var l = new List<Step>(); Transition(l, Pose.Stand);
            l.Add(new AnimStep(AnimId.Jump));
            Do("Hopping", l);
        }

        public void ActSleep(bool forced)
        {
            var l = new List<Step>();
            if (Cfg.SleepOnTaskbar && B.Surf != null && !B.Surf.IsGround)
            {
                // cats like a warm spot: go down to the taskbar first
                Transition(l, Pose.Stand);
                PlanJumpDown(l, null);
                l.Add(new MoveStep(p => { var (a, b) = p.B.Span(p.U(24)); return Mth.Clamp(p.B.X + p.Facing * p.U(60), a, b); }, false, 6, 4));
                l.Add(new HoldStep(AnimId.Idle, 0.6));
                l.Add(new AnimStep(AnimId.SitDown));
            }
            else Transition(l, Pose.Sit);
            if (R.NextDouble() < 0.6) l.Add(new AnimStep(AnimId.Groom, loops: 1));
            l.Add(new DoStep(p => { if (p.R.NextDouble() < 0.6) p.Say(p.Pick("*yawn*", "Sleepy...", "Nap time~")); }));
            l.Add(new AnimStep(AnimId.LieDown));
            double act = ActFactor;
            l.Add(forced ? new SleepStep(45, 600) : new SleepStep(Rnd(25, 60) / act, Rnd(90, 240) / Math.Sqrt(act)));
            l.Add(new AnimStep(AnimId.LieDown, reverse: true));
            l.Add(new HoldStep(AnimId.Sit, Rnd(0.6, 1.5)));
            l.Add(new DoStep(p => p.justWoke = true));
            Do(Cfg.SleepOnTaskbar ? "Napping on the taskbar" : "Napping", l);
            Activity = Cfg.SleepOnTaskbar ? "Napping on the taskbar" : "Napping";
        }

        public void WakeUp()
        {
            if (CurrentPose() != Pose.Lie) return;
            var l = new List<Step>();
            Transition(l, Pose.Sit);
            l.Add(new HoldStep(AnimId.Sit, 0.8));
            l.Add(new DoStep(p => p.justWoke = true));
            Say(Pick("Mrrow?", "Huh..?", "*blink blink*"));
            Do("Waking up", l);
        }

        // ── climbing onto windows ──

        Surface FindClimbTarget()
        {
            if (B.Surf == null) return null;
            var (lo, hi) = B.Span(U(24));
            var cands = new List<Surface>();
            foreach (var t in World.Tops)
            {
                double h = B.Y - t.Y;
                if (h < U(40) || h > MaxJump) continue;
                if (t.X2 - t.X1 < U(90)) continue;
                // must be able to stand somewhere below that's within horizontal reach
                double nearest = Mth.Clamp(B.X, t.X1 + U(30), t.X2 - U(30));
                double launch = Mth.Clamp(nearest, lo, hi);
                if (Math.Abs(launch - nearest) > U(200)) continue;
                cands.Add(t);
            }
            if (cands.Count == 0) return null;
            return cands[R.Next(cands.Count)];
        }

        void ActClimb(Surface t)
        {
            var l = new List<Step>(); Transition(l, Pose.Stand);
            if (!PlanJumpUp(l, t, null)) { ActIdle(2); return; }
            l.Add(new HoldStep(AnimId.Idle, Rnd(1, 2.5)));
            if (R.NextDouble() < 0.4) l.Add(new DoStep(p => p.Say(p.Pick("Up here!", "Nice view~", "Mrrp!"))));
            Do("Climbing on a window", l);
        }

        bool PlanJumpUp(List<Step> l, Surface t, double? wantX)
        {
            var (lo, hi) = B.Span(U(24));
            double landX = Mth.Clamp(wantX ?? Rnd(t.X1 + U(40), t.X2 - U(40)), t.X1 + U(30), t.X2 - U(30));
            if (t.X2 - t.X1 < U(70)) landX = (t.X1 + t.X2) / 2;
            int dir = landX >= B.X ? 1 : -1;
            double launch = Mth.Clamp(landX - dir * U(90), lo, hi);
            if (Math.Abs(landX - launch) > U(260)) return false;
            IntPtr hwnd = t.Hwnd;
            double winLeft = World.LiveTop(hwnd, out var r0) ? r0.Left : t.X1;
            double offX = landX - winLeft;
            l.Add(new MoveStep(launch, Math.Abs(launch - B.X) > U(300)));
            l.Add(new JumpStep(p =>
            {
                double y = t.Y, x = landX;
                if (World.LiveTop(hwnd, out var r)) { y = r.Top; x = Mth.Clamp(r.Left + offX, r.Left + p.U(20), r.Right - p.U(20)); }
                return (x, y, p.U(40));
            }));
            return true;
        }

        void ActJumpDown()
        {
            var l = new List<Step>(); Transition(l, Pose.Stand);
            PlanJumpDown(l, null);
            l.Add(new HoldStep(AnimId.Idle, Rnd(0.5, 1.5)));
            Do("Hopping down", l);
        }

        /// <summary>Walks to the nearer edge of the window it's standing on and jumps down to the ground.</summary>
        void PlanJumpDown(List<Step> l, double? towardX)
        {
            if (B.Surf == null || B.Surf.IsGround) return;
            double x1 = B.Surf.X1, x2 = B.Surf.X2;
            double tx = towardX ?? B.X;
            int dir;
            if (tx < x1) dir = -1; else if (tx > x2) dir = 1; else dir = (tx - x1) < (x2 - tx) ? -1 : 1;
            // prefer an edge that has a screen beyond it
            double edge = dir < 0 ? x1 : x2;
            if (!World.Inside(edge + dir * U(60), B.Y + U(20))) { dir = -dir; edge = dir < 0 ? x1 : x2; }
            double launchOff = U(22);
            l.Add(new MoveStep(p => (dir < 0 ? p.B.Surf?.X1 ?? x1 : p.B.Surf?.X2 ?? x2) - dir * launchOff, false, 4));
            l.Add(new JumpStep(p =>
            {
                double e = dir < 0 ? p.B.Surf?.X1 ?? x1 : p.B.Surf?.X2 ?? x2;
                double dist = towardX.HasValue ? Mth.Clamp(Math.Abs(towardX.Value - e), p.U(60), p.U(240)) : p.U(70 + p.R.NextDouble() * 110);
                double lx = e + dir * dist;
                var g = World.GroundBelow(lx, p.B.Y + 1);
                double ly = g?.Y ?? p.B.Y + p.U(200);
                return (lx, ly, p.U(18));
            }, jumpingDown: true));
        }

        /// <summary>Plans a route to x on surface target (walk / jump down / jump up). False if out of reach.</summary>
        bool PlanGoTo(List<Step> l, Surface target, Func<double> x, bool run)
        {
            if (B.Surf == null || target == null) return false;
            if (SameSurface(target) || (B.Surf.IsGround && target.IsGround))
            {
                l.Add(new MoveStep(_ => x(), run, 4));
                return true;
            }
            if (target.IsGround)
            {
                PlanJumpDown(l, x());
                l.Add(new MoveStep(_ => x(), run, 4));
                return true;
            }
            if (!World.LiveTop(target.Hwnd, out var r)) return false;
            var live = new Surface { Hwnd = target.Hwnd, Y = r.Top, X1 = r.Left, X2 = r.Right };
            double h = B.Y - r.Top;
            if (h > U(30) && h <= MaxJump)
            {
                if (!PlanJumpUp(l, live, x())) return false;
                l.Add(new MoveStep(_ => x(), run, 4));
                return true;
            }
            if (h < -U(30) && !B.Surf.IsGround)
            {
                // target window is below us: hop down off our window, it may catch us
                PlanJumpDown(l, x());
                l.Add(new MoveStep(_ => x(), run, 4));
                return true;
            }
            return false;
        }

        // ── chasing / toys ──

        bool CursorReachable()
        {
            var c = Cursor.Position;
            return World.ScreenAt(c.X, c.Y) >= 0 && B.Surf != null;
        }

        public void ActChase(double seconds, bool quiet = false)
        {
            if (B.InAir || dragging) return;
            var l = new List<Step>(); Transition(l, Pose.Stand);
            if (!quiet) l.Insert(0, new DoStep(p => { p.Fx.Spawn(FxKind.Exclaim, p.HeadX(), p.HeadY() - 12); p.Say(p.Pick("!!", "What's that?!", "Mrrp?!")); }));
            l.Add(new ChaseStep(seconds));
            l.Add(new AnimStep(AnimId.SitDown));
            l.Add(new HoldStep(AnimId.Sit, Rnd(1.5, 3)));
            Do("Chasing your cursor!", l);
            chaseCd = Rnd(40, 100) / ActFactor;
        }

        void ActBall(Toy ball)
        {
            var l = new List<Step>(); Transition(l, Pose.Stand);
            l.Add(new DoStep(p => p.Fx.Spawn(FxKind.Exclaim, p.HeadX(), p.HeadY() - 12)));
            l.Add(new BallStep(ball, R.Next(3, 8)));
            l.Add(new AnimStep(AnimId.SitDown));
            l.Add(new AnimStep(AnimId.Play, loops: 1));
            l.Add(new HoldStep(AnimId.Sit, Rnd(1, 3)));
            Do("Playing with the yarn ball", l);
            playCd = Rnd(18, 45) / ActFactor;
        }

        bool ActEat(Toy fish)
        {
            var l = new List<Step>(); Transition(l, Pose.Stand);
            double side = fish.B.X > B.X ? -1 : 1;
            if (!PlanGoTo(l, fish.B.Surf, () => fish.B.X + side * U(34), true))
            {
                eatCd = 10;
                Say("Mew? ☹");
                return false;
            }
            l.Add(new DoStep(p => p.FaceToward(fish.B.X)));
            l.Add(new AnimStep(AnimId.SitDown));
            var eat = new HoldStep(AnimId.Groom, 3.2, 2, 11, 1.3)
            {
                Each = (p, dt) =>
                {
                    if (Math.Abs(fish.B.X - p.B.X) > p.U(70) || fish.Dead) return;
                    fish.Bites = Math.Min(1, fish.Bites + dt / 3.0);
                },
            };
            eat.Until = p => fish.Dead || fish.Dragging || Math.Abs(fish.B.X - p.B.X) > p.U(80);
            l.Add(new DoStep(p => p.Say("Nom nom~")));
            l.Add(eat);
            l.Add(new DoStep(p =>
            {
                if (fish.Bites >= 0.95 && !fish.Dead)
                {
                    fish.Dead = true;
                    p.Energy += 35; p.Affection += 10; p.Cfg.TreatsEaten++;
                    p.Fx.Spawn(FxKind.Heart, p.HeadX(), p.HeadY() - 8, 3);
                    p.Say(p.Pick("Yummy! ♥", "Thank you~ ♥", "Purrr ♥"));
                }
            }));
            l.Add(new AnimStep(AnimId.Groom, from: 12, to: 15, loops: 2));
            l.Add(new HoldStep(AnimId.Sit, Rnd(1.5, 3)));
            Do("Eating a treat", l);
            return true;
        }

        void CheckTreats(double dt)
        {
            bool fishAround = app.Toys.Any(t => t.K == Toy.Kind.Fish && !t.Dead && !t.B.InAir);
            if (!fishAround) { sniffT = 0; return; }
            if (CurrentPose() == Pose.Lie && steps.Count > 0 && steps[0] is SleepStep)
            {
                sniffT += dt;
                if (sniffT > 2.5) { sniffT = 0; Fx.Spawn(FxKind.Question, HeadX(), HeadY() - 10); WakeUp(); justWoke = false; }
            }
            else if (eatCd <= 0 && steps.Count > 0 && (steps[0] is HoldStep || steps[0] is MoveStep) && !(Activity == "Eating a treat"))
            {
                // drop what it was doing (sitting, strolling...) for food
                if (CurrentPose() != Pose.Lie && Activity != "Being petted ♥") steps.Clear();
            }
        }

        // ── commands from the control panel / menus ──

        public void Command(string cmd)
        {
            if (B.InAir || dragging) return;
            var l = new List<Step>();
            switch (cmd)
            {
                case "walk": ActWalk(false); break;
                case "run": ActWalk(true); break;
                case "jump": DoubleClickJump(); break;
                case "sit": ActSit(Rnd(10, 20), false); break;
                case "groom": ActSit(Rnd(3, 6), true); break;
                case "stretch": ActStretch(); break;
                case "play": ActPlay(); break;
                case "sleep": ActSleep(true); break;
                case "wake": if (CurrentPose() == Pose.Lie) WakeUp(); else { Say("I'm awake!"); } break;
                case "chase": ActChase(30); break;
                case "pet":
                    Transition(l, Pose.Sit); l.Add(new PurrStep()); lastPetMove = now + 2;
                    Fx.Spawn(FxKind.Heart, HeadX(), HeadY() - 8, 2); Say("Purrr~ ♥"); Cfg.TimesPetted++;
                    Do("Being petted ♥", l); break;
            }
        }

        /// <summary>Comes over to x on the given surface (e.g. the control panel's title bar, or under the cursor).</summary>
        public void Call(Surface target, double x)
        {
            if (B.InAir || dragging) return;
            var l = new List<Step>(); Transition(l, Pose.Stand);
            Say(Pick("Coming!", "Mrrp!", "Meow?"));
            if (target == null || !PlanGoTo(l, target, () => x, true))
            {
                var g = World.GroundBelow(x, -1e9);
                if (!PlanGoTo(l, g ?? B.Surf, () => x, true)) l.Add(new MoveStep(x, true));
            }
            l.Add(new DoStep(p => { p.FaceToward(Cursor.Position.X); p.Fx.Spawn(FxKind.Heart, p.HeadX(), p.HeadY() - 8, 2); p.Say(p.Pick("Meow ♥", "Here I am!", "Mrrp~")); }));
            l.Add(new AnimStep(AnimId.SitDown));
            l.Add(new HoldStep(AnimId.Sit, Rnd(5, 9)));
            Do("Coming to you", l);
        }

        // ───────────────────────────── mouse interaction ─────────────────────────────

        void OnMouse(int msg)
        {
            if (!Cfg.Enabled) return;
            switch (msg)
            {
                case WM_LBUTTONDOWN:
                case WM_LBUTTONDBLCLK:
                    pressed = true; dblPress = msg == WM_LBUTTONDBLCLK;
                    pressPos = Cursor.Position; pressTime = now;
                    SetCapture(Win.Handle);
                    break;
                case WM_MOUSEMOVE:
                    if (pressed && !dragging && Cfg.AllowDrag)
                    {
                        var c = Cursor.Position;
                        if (Math.Abs(c.X - pressPos.X) + Math.Abs(c.Y - pressPos.Y) > 6) StartDrag();
                    }
                    break;
                case WM_LBUTTONUP:
                    {
                        bool wasPressed = pressed, wasDrag = dragging, dbl = dblPress;
                        pressed = false;
                        if (wasDrag) EndDrag();
                        ReleaseCapture();
                        if (!wasDrag && wasPressed)
                        {
                            if (dbl) OnDoubleClick(); else OnClick();
                        }
                    }
                    break;
                case WM_CAPTURECHANGED:
                    if (dragging) EndDrag();
                    pressed = false;
                    break;
                case WM_RBUTTONUP:
                    app.ShowPetMenu();
                    break;
            }
        }

        void StartDrag()
        {
            dragging = true;
            steps.Clear();
            B.Drop(); B.VX = B.VY = 0;
            var c = Cursor.Position;
            grabOffX = c.X - B.X; grabOffY = c.Y - B.Y;
            dragVX = dragVY = 0;
            Fx.Spawn(FxKind.Exclaim, HeadX(), HeadY() - 12);
            Say(Pick("Mew?!", "Whoa!", "Hey!", "Nyaa~"));
            Activity = "Being carried";
            AirFrame();
        }

        void UpdateDrag(double dt)
        {
            var c = Cursor.Position;
            double nx = c.X - grabOffX, ny = c.Y - grabOffY;
            if (dt > 0)
            {
                dragVX += ((nx - B.X) / dt - dragVX) * Math.Min(1, dt * 18);
                dragVY += ((ny - B.Y) / dt - dragVY) * Math.Min(1, dt * 18);
            }
            B.X = nx; B.Y = ny;
            SetAnim(AnimId.Jump, Math.Abs(dragVX) > U(700) ? 4 : (Math.Abs(dragVY) > U(700) ? 7 : 6));
            Compensate = true; ShowShadow = false;
            if (Math.Abs(dragVX) > U(250)) Facing = dragVX > 0 ? 1 : -1;
        }

        void EndDrag()
        {
            dragging = false;
            double max = U(2600);
            double vx = Mth.Clamp(dragVX, -max, max), vy = Mth.Clamp(dragVY, -max, max);
            B.Launch(vx, vy);
            steps.Clear(); steps.Add(new FallStep());
            if (Math.Abs(vx) + Math.Abs(vy) > U(1500)) Say(Pick("Wheee!", "Nyaaa!", "Aaah!"));
            Activity = "Falling!";
        }

        void OnClick()
        {
            if (!Cfg.ReactToClicks || B.InAir) return;
            Cfg.Clicks++;
            clickTimes.Add(now);
            clickTimes.RemoveAll(t => now - t > 4);
            var c = Cursor.Position;
            if (CurrentPose() == Pose.Lie)
            {
                if (now - sleepPokeT > 6)
                {
                    sleepPokeT = now;
                    Fx.Spawn(FxKind.Question, HeadX(), HeadY() - 10);
                    Say(Pick("...zzz?", "Mmh...", "*twitch*"));
                    return;
                }
                WakeUp();
                return;
            }
            var l = new List<Step>();
            if (clickTimes.Count >= 4)
            {
                clickTimes.Clear();
                Affection -= 6;
                Fx.Spawn(FxKind.Anger, HeadX(), HeadY() - 12);
                Say(Pick("Hiss!", "Hmph!", "Stop it!"));
                Transition(l, Pose.Stand);
                int dir = c.X > B.X ? -1 : 1;
                var (lo, hi) = B.Span(U(24));
                double tx = B.X + dir * Rnd(U(350), U(650));
                if (tx < lo || tx > hi) tx = B.X - dir * Rnd(U(350), U(650));
                l.Add(new MoveStep(Mth.Clamp(tx, lo, hi), true));
                l.Add(new AnimStep(AnimId.SitDown));
                l.Add(new AnimStep(AnimId.Groom));
                Do("Annoyed — running away", l);
                return;
            }
            FaceToward(c.X);
            double r = R.NextDouble();
            if (r < 0.42)
            {
                Affection += 4;
                Fx.Spawn(FxKind.Heart, HeadX(), HeadY() - 8, 3);
                Say(Pick("Meow!", "Mrrp~", "Nya~", "Prrr ♥", "Hi!"));
                if (CurrentPose() == Pose.Stand) l.Add(new AnimStep(AnimId.Jump));
                else l.Add(new AnimStep(AnimId.Groom, from: 12, to: 15, loops: 2));
                Do("Happy!", l);
            }
            else if (r < 0.72)
            {
                Say(Pick("*swat*", "Mine!", "Hehe"));
                Transition(l, Pose.Sit);
                l.Add(new DoStep(p => p.FaceToward(Cursor.Position.X)));
                l.Add(new AnimStep(AnimId.Play, from: 2, to: 5, loops: 2, fpsMul: 1.4));
                l.Add(new HoldStep(AnimId.Sit, Rnd(1, 2.5)));
                Do("Swatting at you", l);
            }
            else
            {
                Fx.Spawn(FxKind.Exclaim, HeadX(), HeadY() - 12);
                Say(Pick("!?", "Eek!", "Mew!"));
                Transition(l, Pose.Stand);
                l.Add(new AnimStep(AnimId.Jump));
                int dir = c.X > B.X ? -1 : 1;
                var (lo, hi) = B.Span(U(24));
                l.Add(new MoveStep(Mth.Clamp(B.X + dir * Rnd(U(140), U(260)), lo, hi), true));
                l.Add(new DoStep(p => p.FaceToward(Cursor.Position.X)));
                l.Add(new HoldStep(AnimId.Idle, Rnd(1, 2)));
                Do("Startled!", l);
            }
        }

        void OnDoubleClick()
        {
            if (!Cfg.ReactToClicks || B.InAir) return;
            if (CurrentPose() == Pose.Lie) { WakeUp(); return; }
            DoubleClickJump();
        }

        void DoubleClickJump()
        {
            var l = new List<Step>(); Transition(l, Pose.Stand);
            Fx.Spawn(FxKind.Heart, HeadX(), HeadY() - 8, 2);
            Say(Pick("Nya!!", "Boing!", "Wheee~"));
            var (lo, hi) = B.Span(U(24));
            double tx = Mth.Clamp(B.X + Facing * U(50), lo, hi);
            l.Add(new JumpStep(p => (tx, p.B.Y, p.U(150))));
            l.Add(new HoldStep(AnimId.Idle, 1));
            Do("Big jump!", l);
        }

        void CheckPetting(double dt)
        {
            var c = Cursor.Position;
            bool moved = c != lastCursor;
            cursorSpeed = dt > 0 ? Math.Sqrt(Math.Pow(c.X - lastCursor.X, 2) + Math.Pow(c.Y - lastCursor.Y, 2)) / dt : 0;
            lastCursor = c;
            heartCd -= dt;
            if (!Cfg.ReactToClicks || Cfg.Ghost || dragging || pressed) { petAccum = 0; return; }
            bool over = Win.AlphaAt(c.X, c.Y) > 100;
            if (over && moved) lastPetMove = now;
            // "stroking" = the cursor is over her and has moved within the last moment (works for slow strokes too)
            if (over && now - lastPetMove < 0.25) petAccum += dt;
            else petAccum = Math.Max(0, petAccum - dt * 0.6);
            if (petAccum < 0.6 || !over) return;

            if (CurrentPose() == Pose.Lie)
            {
                if (heartCd <= 0) { heartCd = 0.8; Fx.Spawn(FxKind.Heart, HeadX(), HeadY() - 6); Affection += 1; }
                return;
            }
            if (steps.Count > 0 && steps[0] is PurrStep) return;
            if (steps.Count > 0 && (steps[0] is JumpStep || steps[0] is FallStep)) return;
            var l = new List<Step>(); Transition(l, Pose.Sit);
            l.Add(new PurrStep());
            l.Add(new HoldStep(AnimId.Sit, Rnd(1, 3)));
            Say(Pick("Purrr~", "Prrr ♥", "Mrrr~"));
            Cfg.TimesPetted++;
            Do("Being petted ♥", l);
        }

        void CheckChaseTrigger(double dt)
        {
            if (Cfg.Chase != ChaseMode.Sometimes || chaseCd > 0 || pressed) { interest = 0; return; }
            if (steps.Count > 0 && !(steps[0] is HoldStep || steps[0] is MoveStep)) { interest = 0; return; }
            if (CurrentPose() == Pose.Lie || Energy < 15 || Activity.StartsWith("Being petted")) return;
            var c = Cursor.Position;
            double d = Math.Abs(c.X - B.X) + Math.Abs(c.Y - B.Y) * 0.6;
            if (cursorSpeed > 900 && d < U(380)) interest += dt;
            else interest = Math.Max(0, interest - dt * 0.5);
            if (interest > 0.35)
            {
                interest = 0;
                if (R.NextDouble() < 0.55 * ActFactor) ActChase(Rnd(6, 14));
                else chaseCd = Rnd(15, 40);
            }
        }

        void LookAtCursor(double dt)
        {
            lookCd -= dt;
            if (lookCd > 0 || steps.Count == 0 || !(steps[0] is HoldStep)) return;
            if (Anim != AnimId.Idle && Anim != AnimId.Sit) return;
            var c = Cursor.Position;
            double dx = c.X - B.X;
            if (cursorSpeed > 150 && Math.Abs(dx) > U(40) && Math.Abs(dx) < U(800) && Math.Sign(dx) != Facing)
            {
                Facing = Math.Sign(dx);
                lookCd = Rnd(1.5, 4);
            }
        }

        // ───────────────────────────── rendering ─────────────────────────────

        public void Render()
        {
            if (!Cfg.Enabled) return;
            int fi = FrameIndex;
            var key = (Anim, fi, Facing, Compensate, ShowShadow);
            bool fx = Fx.Active;
            int wx = (int)Math.Round(B.X - canvasW / 2.0), wy = (int)Math.Round(B.Y - feetCY);
            if (forceRedraw || !key.Equals(lastKey) || fx || fxWasActive)
            {
                forceRedraw = false; lastKey = key; fxWasActive = fx;
                using (var g = Win.BeginDraw()) DrawCat(g, canvasW / 2f, feetCY, (float)S, true);
                Win.Present(wx, wy);
                if (!Win.Visible && !app.HiddenForFullscreen) Win.Show();
            }
            else Win.MoveTo(wx, wy);
        }

        /// <summary>Draws the current frame with its feet at (fx, fy). Also used for the control panel's live preview.</summary>
        public void DrawCat(Graphics g, float fx, float fy, float s, bool effects)
        {
            int a = (int)Anim, fi = FrameIndex;
            bool integer = Math.Abs(s - Math.Round(s)) < 0.01;
            g.InterpolationMode = integer ? InterpolationMode.NearestNeighbor : InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.CompositingQuality = CompositingQuality.HighQuality;
            float w = Sprites.FW * s, h = Sprites.FH * s;
            float lift = Compensate ? spr.Lift[a][fi] * s : 0;
            float left = fx - 64 * s, top = fy - Sprites.GroundY * s + lift;
            var state = g.Save();
            if (Facing < 0)
            {
                g.TranslateTransform(left + w, top);
                g.ScaleTransform(-1, 1);
            }
            else g.TranslateTransform(left, top);
            var dst = new RectangleF(0, 0, w, h);
            if (ShowShadow && spr.Shadow[a][fi] != null) g.DrawImage(spr.Shadow[a][fi], dst);
            g.DrawImage(spr.Cat[a][fi], dst);
            g.Restore(state);
            if (effects && Fx.Active)
            {
                var head = new PointF(fx + (float)HeadX() * s, fy + (float)HeadY() * s);
                Fx.Draw(g, fx, fy, s, head, canvasW);
            }
        }

        public void SetVisible(bool v)
        {
            if (v) { forceRedraw = true; Render(); Win.Show(); }
            else Win.Hide();
        }

        public void Dispose() => Win.Dispose();
    }
}
