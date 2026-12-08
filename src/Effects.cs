using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace PinkKitty
{
    internal enum FxKind { Heart, Exclaim, Question, Anger, Note, Sparkle }

    internal sealed class Particle
    {
        public FxKind Kind; public double X, Y, VX, VY, Life, Max, Size, Wobble;
    }

    /// <summary>Little floating hearts, "!", "?", music notes and speech bubbles drawn around the cat.</summary>
    internal sealed class Effects
    {
        public readonly List<Particle> Items = new List<Particle>();
        public string Bubble; public double BubbleT, BubbleMax;
        readonly Random rnd = new Random();
        public bool Enabled = true;

        public bool Active => Items.Count > 0 || BubbleT > 0;

        public void Spawn(FxKind k, double x, double y, int count = 1)
        {
            if (!Enabled) return;
            for (int i = 0; i < count; i++)
            {
                var p = new Particle
                {
                    Kind = k,
                    X = x + (count > 1 ? (rnd.NextDouble() - 0.5) * 36 : 0),
                    Y = y - rnd.NextDouble() * 6,
                    VX = (rnd.NextDouble() - 0.5) * 14,
                    VY = -(18 + rnd.NextDouble() * 14),
                    Max = k == FxKind.Heart || k == FxKind.Note ? 1.6 + rnd.NextDouble() * 0.5 : 1.1,
                    Size = k == FxKind.Heart ? 0.8 + rnd.NextDouble() * 0.45 : 1,
                    Wobble = rnd.NextDouble() * 6.28,
                };
                if (k == FxKind.Exclaim || k == FxKind.Question || k == FxKind.Anger) { p.VY = -10; p.VX = 0; }
                p.Life = p.Max;
                Items.Add(p);
            }
        }

        public void Say(string text, double seconds = 2.2)
        {
            if (!Enabled) return;
            Bubble = text; BubbleT = BubbleMax = seconds;
        }

        public void Update(double dt)
        {
            for (int i = Items.Count - 1; i >= 0; i--)
            {
                var p = Items[i];
                p.Life -= dt;
                if (p.Life <= 0) { Items.RemoveAt(i); continue; }
                p.Wobble += dt * 5;
                p.X += (p.VX + Math.Sin(p.Wobble) * 8) * dt;
                p.Y += p.VY * dt;
            }
            if (BubbleT > 0) BubbleT -= dt;
        }

        public void Clear() { Items.Clear(); BubbleT = 0; }

        /// <summary>Draws effects. (ox, oy) = canvas point of the cat's feet, s = scale, coordinates of particles are in sprite pixels relative to the feet.</summary>
        public void Draw(Graphics g, float ox, float oy, float s, PointF head, float canvasW)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            foreach (var p in Items)
            {
                float a = (float)Math.Min(1, p.Life / 0.4) * (float)Math.Min(1, (p.Max - p.Life) / 0.12 + 0.2);
                float x = ox + (float)p.X * s, y = oy + (float)p.Y * s;
                int alpha = (int)(255 * Math.Clamp(a, 0, 1));
                switch (p.Kind)
                {
                    case FxKind.Heart: DrawHeart(g, x, y, 9f * s * (float)p.Size, alpha); break;
                    case FxKind.Exclaim: DrawGlyph(g, "!", x, y, 20 * s, Color.FromArgb(alpha, 255, 120, 40), alpha); break;
                    case FxKind.Question: DrawGlyph(g, "?", x, y, 18 * s, Color.FromArgb(alpha, 90, 140, 255), alpha); break;
                    case FxKind.Note: DrawGlyph(g, "♪", x, y, 15 * s, Color.FromArgb(alpha, 170, 90, 220), alpha); break;
                    case FxKind.Anger: DrawAnger(g, x, y, 8 * s, alpha); break;
                    case FxKind.Sparkle: DrawSparkle(g, x, y, 6 * s, alpha); break;
                }
            }
            if (BubbleT > 0 && !string.IsNullOrEmpty(Bubble))
            {
                float a = (float)Math.Min(1, BubbleT / 0.35) * (float)Math.Min(1, (BubbleMax - BubbleT) / 0.12);
                DrawBubble(g, Bubble, head.X, head.Y - 16 * s, s, (int)(255 * Math.Clamp(a, 0, 1)), canvasW);
            }
        }

        static void DrawHeart(Graphics g, float cx, float cy, float r, int alpha)
        {
            using var path = new GraphicsPath();
            path.AddBezier(cx, cy + r * 0.9f, cx - r * 1.4f, cy - r * 0.1f, cx - r * 0.7f, cy - r * 1.1f, cx, cy - r * 0.45f);
            path.AddBezier(cx, cy - r * 0.45f, cx + r * 0.7f, cy - r * 1.1f, cx + r * 1.4f, cy - r * 0.1f, cx, cy + r * 0.9f);
            path.CloseFigure();
            using var b = new SolidBrush(Color.FromArgb(alpha, 255, 82, 145));
            using var pen = new Pen(Color.FromArgb(alpha, 255, 255, 255), Math.Max(1f, r * 0.18f));
            g.FillPath(b, path);
            g.DrawPath(pen, path);
            using var shine = new SolidBrush(Color.FromArgb(alpha * 2 / 3, 255, 220, 235));
            g.FillEllipse(shine, cx - r * 0.62f, cy - r * 0.62f, r * 0.32f, r * 0.26f);
        }

        static readonly FontFamily Family = PickFamily();
        static FontFamily PickFamily()
        {
            try { return new FontFamily("Segoe UI"); } catch { return FontFamily.GenericSansSerif; }
        }

        static void DrawGlyph(Graphics g, string text, float cx, float cy, float size, Color c, int alpha)
        {
            using var path = new GraphicsPath();
            using var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            path.AddString(text, Family, (int)FontStyle.Bold, size, new PointF(cx, cy), fmt);
            using var pen = new Pen(Color.FromArgb(alpha, 255, 255, 255), Math.Max(2f, size * 0.16f)) { LineJoin = LineJoin.Round };
            g.DrawPath(pen, path);
            using var b = new SolidBrush(c);
            g.FillPath(b, path);
        }

        static void DrawAnger(Graphics g, float cx, float cy, float r, int alpha)
        {
            using var pen = new Pen(Color.FromArgb(alpha, 235, 40, 60), Math.Max(2f, r * 0.35f)) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            for (int i = 0; i < 4; i++)
            {
                var st = g.Save();
                g.TranslateTransform(cx, cy);
                g.RotateTransform(i * 90 + 45);
                g.DrawArc(pen, r * 0.25f, r * 0.25f, r, r, 180, 90);
                g.Restore(st);
            }
        }

        static void DrawSparkle(Graphics g, float cx, float cy, float r, int alpha)
        {
            using var path = new GraphicsPath();
            path.AddPolygon(new[]
            {
                new PointF(cx, cy - r), new PointF(cx + r * 0.25f, cy - r * 0.25f), new PointF(cx + r, cy),
                new PointF(cx + r * 0.25f, cy + r * 0.25f), new PointF(cx, cy + r), new PointF(cx - r * 0.25f, cy + r * 0.25f),
                new PointF(cx - r, cy), new PointF(cx - r * 0.25f, cy - r * 0.25f),
            });
            using var b = new SolidBrush(Color.FromArgb(alpha, 255, 214, 80));
            g.FillPath(b, path);
        }

        static float SafeClamp(float v, float lo, float hi) => hi < lo ? (lo + hi) / 2 : Math.Clamp(v, lo, hi);

        static void DrawBubble(Graphics g, string text, float hx, float bottom, float s, int alpha, float canvasW)
        {
            float size = Math.Max(11f, 11.5f * s);
            using var fmt = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Near };
            using var textPath = new GraphicsPath();
            textPath.AddString(text, Family, (int)FontStyle.Bold, size, new PointF(0, 0), fmt);
            var tb = textPath.GetBounds();
            float padX = 7 * Math.Max(1, s * 0.8f), padY = 4 * Math.Max(1, s * 0.8f);
            float w = tb.Width + padX * 2, h = tb.Height + padY * 2;
            float x = SafeClamp(hx - w / 2, 2, canvasW - w - 2), y = bottom - h - 6 * s;
            float rad = Math.Min(h / 2, 9 * s);
            using var bubble = new GraphicsPath();
            bubble.AddArc(x, y, rad * 2, rad * 2, 180, 90);
            bubble.AddArc(x + w - rad * 2, y, rad * 2, rad * 2, 270, 90);
            bubble.AddArc(x + w - rad * 2, y + h - rad * 2, rad * 2, rad * 2, 0, 90);
            float tx = SafeClamp(hx, x + rad + 4 * s, x + w - rad - 4 * s);
            bubble.AddLine(tx + 5 * s, y + h, tx, y + h + 6 * s);
            bubble.AddLine(tx, y + h + 6 * s, tx - 3 * s, y + h);
            bubble.AddArc(x, y + h - rad * 2, rad * 2, rad * 2, 90, 90);
            bubble.CloseFigure();
            using var fill = new SolidBrush(Color.FromArgb(alpha * 240 / 255, 255, 255, 255));
            using var border = new Pen(Color.FromArgb(alpha, 236, 100, 160), Math.Max(1.2f, 1.4f * s));
            g.FillPath(fill, bubble);
            g.DrawPath(border, bubble);
            using var m = new Matrix();
            m.Translate(x + padX - tb.X, y + padY - tb.Y);
            textPath.Transform(m);
            using var tbrush = new SolidBrush(Color.FromArgb(alpha, 180, 50, 110));
            g.FillPath(tbrush, textPath);
        }
    }
}
