using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using static PinkKitty.Native;

namespace PinkKitty
{
    /// <summary>A yarn ball the cat bats around, or a fish treat it eats. Both can be dragged and thrown.</summary>
    internal sealed class Toy : IDisposable
    {
        public enum Kind { Ball, Fish }
        public readonly Kind K;
        public readonly Body B = new Body();
        public bool Dead;
        public double Bites;          // 0..1, how much of the fish has been eaten
        public double Age;
        internal readonly LayeredWindow Win;
        readonly App app;
        double s, angle;
        bool pressed, dragging;
        Point pressPos;
        double grabX, grabY, dvx, dvy;
        int cw, ch;
        public bool Dragging => dragging;

        public Toy(App app, Kind k, double x, double y, double scale)
        {
            this.app = app; K = k; s = scale;
            cw = (int)Math.Ceiling(56 * s); ch = (int)Math.Ceiling(44 * s);
            Win = new LayeredWindow(cw, ch, k == Kind.Ball ? "Yarn ball" : "Fish treat");
            Win.HoverCursor = Cursors.Hand;
            Win.Mouse += OnMouse;
            B.X = x; B.Y = y;
            B.HalfW = (k == Kind.Ball ? 11 : 14) * s;
            B.Height = (k == Kind.Ball ? 22 : 14) * s;
            B.Gravity = 2600 * s;
            B.Drop();
        }

        public void Kick(double vx, double vy)
        {
            if (dragging) return;
            B.Launch(vx, vy);
        }

        public void Update(double dt)
        {
            Age += dt;
            if (dragging)
            {
                var c = Cursor.Position;
                double nx = c.X - grabX, ny = c.Y - grabY;
                if (dt > 0)
                {
                    dvx += ((nx - B.X) / dt - dvx) * Math.Min(1, dt * 18);
                    dvy += ((ny - B.Y) / dt - dvy) * Math.Min(1, dt * 18);
                }
                angle += (nx - B.X) / (11 * s);
                B.X = nx; B.Y = ny;
            }
            else if (B.InAir)
            {
                double vxBefore = B.VX;
                if (B.StepAir(dt, K == Kind.Ball ? 0.6 : 0.2))
                {
                    double impact = B.LastImpact;
                    if (K == Kind.Ball && impact > 320 * s) B.Launch(B.VX * 0.85, -impact * 0.45);
                    else if (K == Kind.Ball) B.VX = vxBefore;
                }
                angle += B.VX * dt / (11 * s);
            }
            else
            {
                B.UpdateSurface();
                if (!B.InAir)
                {
                    double friction = K == Kind.Ball ? 1.1 : 9;
                    B.VX *= Math.Exp(-friction * dt);
                    if (Math.Abs(B.VX) < 4 * s) B.VX = 0;
                    if (B.VX != 0 && B.MoveGround(B.X + B.VX * dt)) B.VX = -B.VX * 0.55;
                    angle += B.VX * dt / (11 * s);
                }
            }
            Render();
        }

        void Render()
        {
            using (var g = Win.BeginDraw())
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                float fx = cw / 2f, fy = ch - 3 * (float)s;
                if (!B.InAir || dragging)
                {
                    using var sh = new SolidBrush(Color.FromArgb(B.InAir ? 0 : 45, 82, 25, 58));
                    g.FillEllipse(sh, fx - 12 * (float)s, fy - 2 * (float)s, 24 * (float)s, 5 * (float)s);
                }
                if (K == Kind.Ball) DrawBall(g, fx, fy - 11 * (float)s, 11 * (float)s);
                else DrawFish(g, fx, fy - 7 * (float)s, (float)s);
            }
            Win.Present((int)Math.Round(B.X - cw / 2.0), (int)Math.Round(B.Y - (ch - 3 * s)));
            if (!Win.Visible && !app.HiddenForFullscreen) Win.Show();
        }

        void DrawBall(Graphics g, float cx, float cy, float r)
        {
            var rect = new RectangleF(cx - r, cy - r, r * 2, r * 2);
            using (var path = new GraphicsPath())
            {
                path.AddEllipse(rect);
                using var pgb = new PathGradientBrush(path)
                {
                    CenterPoint = new PointF(cx - r * 0.35f, cy - r * 0.4f),
                    CenterColor = Color.FromArgb(255, 255, 170, 205),
                    SurroundColors = new[] { Color.FromArgb(255, 214, 64, 140) },
                };
                g.FillPath(pgb, path);
            }
            var st = g.Save();
            g.TranslateTransform(cx, cy);
            g.RotateTransform((float)(angle * 180 / Math.PI));
            using (var pen = new Pen(Color.FromArgb(150, 255, 235, 245), Math.Max(1f, r * 0.12f)))
            {
                g.DrawEllipse(pen, -r * 0.95f, -r * 0.42f, r * 1.9f, r * 0.84f);
                g.RotateTransform(60);
                g.DrawEllipse(pen, -r * 0.95f, -r * 0.42f, r * 1.9f, r * 0.84f);
                g.RotateTransform(60);
                g.DrawEllipse(pen, -r * 0.95f, -r * 0.42f, r * 1.9f, r * 0.84f);
            }
            g.Restore(st);
            using (var outline = new Pen(Color.FromArgb(255, 150, 30, 95), Math.Max(1f, r * 0.1f)))
                g.DrawEllipse(outline, rect);
            // loose strand of yarn
            using var strand = new Pen(Color.FromArgb(255, 214, 64, 140), Math.Max(1f, r * 0.14f)) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            float dir = B.VX > 0 ? -1 : 1;
            g.DrawBezier(strand, cx + dir * r * 0.6f, cy + r * 0.75f, cx + dir * r * 1.2f, cy + r * 1.05f,
                cx + dir * r * 1.5f, cy + r * 0.6f, cx + dir * r * 2.0f, cy + r * 0.95f);
        }

        void DrawFish(Graphics g, float cx, float cy, float s)
        {
            float k = (float)(1 - Bites * 0.75);
            if (k <= 0.05) return;
            var st = g.Save();
            g.TranslateTransform(cx, cy);
            g.ScaleTransform(k, k);
            float L = 15 * s, H = 7 * s;
            using (var tail = new GraphicsPath())
            {
                tail.AddPolygon(new[] { new PointF(L * 0.6f, 0), new PointF(L * 1.15f, -H * 0.9f), new PointF(L * 1.0f, 0), new PointF(L * 1.15f, H * 0.9f) });
                using var tb = new SolidBrush(Color.FromArgb(255, 120, 180, 235));
                g.FillPath(tb, tail);
                using var tp = new Pen(Color.FromArgb(255, 45, 90, 150), Math.Max(1f, s * 0.9f));
                g.DrawPath(tp, tail);
            }
            var body = new RectangleF(-L, -H, L * 1.75f, H * 2);
            using (var bb = new LinearGradientBrush(body, Color.FromArgb(255, 170, 215, 250), Color.FromArgb(255, 80, 140, 210), 90f))
                g.FillEllipse(bb, body);
            using (var bp = new Pen(Color.FromArgb(255, 45, 90, 150), Math.Max(1f, s * 0.9f)))
            {
                g.DrawEllipse(bp, body);
                g.DrawArc(bp, -L * 0.55f, -H * 0.7f, H * 1.0f, H * 1.4f, -60, 120);
            }
            using (var eye = new SolidBrush(Color.FromArgb(255, 30, 40, 60)))
                g.FillEllipse(eye, -L * 0.78f, -H * 0.35f, 2.2f * s, 2.2f * s);
            g.Restore(st);
        }

        void OnMouse(int msg)
        {
            switch (msg)
            {
                case WM_LBUTTONDOWN:
                case WM_LBUTTONDBLCLK:
                    pressed = true; pressPos = Cursor.Position; SetCapture(Win.Handle); break;
                case WM_MOUSEMOVE:
                    if (pressed && !dragging)
                    {
                        var c = Cursor.Position;
                        if (Math.Abs(c.X - pressPos.X) + Math.Abs(c.Y - pressPos.Y) > 4)
                        {
                            dragging = true; B.Drop(); B.VX = B.VY = 0; dvx = dvy = 0;
                            grabX = c.X - B.X; grabY = c.Y - B.Y;
                        }
                    }
                    break;
                case WM_LBUTTONUP:
                    {
                        bool wasDrag = dragging;
                        pressed = false;
                        if (wasDrag) Release();
                        ReleaseCapture();
                        if (!wasDrag && K == Kind.Ball && !B.InAir) Kick((Cursor.Position.X < B.X ? 1 : -1) * 350 * s, -300 * s);
                    }
                    break;
                case WM_CAPTURECHANGED:
                    if (dragging) Release();
                    pressed = false;
                    break;
                case WM_RBUTTONUP:
                    Dead = true; break; // right-click puts the toy away
            }
        }

        void Release()
        {
            dragging = false;
            double max = 2600 * s;
            B.Launch(Math.Clamp(dvx, -max, max), Math.Clamp(dvy, -max, max));
        }

        public void SetVisible(bool v) { if (v) Win.Show(); else Win.Hide(); }

        public void Dispose() => Win.Dispose();
    }
}
