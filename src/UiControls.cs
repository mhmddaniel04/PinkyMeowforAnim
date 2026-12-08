using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace PinkKitty
{
    internal static class Theme
    {
        public static readonly Color Accent = Color.FromArgb(232, 85, 154);
        public static readonly Color AccentDark = Color.FromArgb(196, 52, 120);
        public static readonly Color AccentSoft = Color.FromArgb(253, 232, 242);
        public static readonly Color Back = Color.White;
        public static readonly Color Panel = Color.FromArgb(248, 247, 250);
        public static readonly Color Border = Color.FromArgb(226, 224, 232);
        public static readonly Color Text = Color.FromArgb(40, 38, 48);
        public static readonly Color SubText = Color.FromArgb(128, 124, 140);
        public static readonly Color Green = Color.FromArgb(46, 184, 108);
        public static readonly Color Off = Color.FromArgb(200, 198, 208);

        public static GraphicsPath Round(RectangleF r, float rad)
        {
            var p = new GraphicsPath();
            rad = Math.Max(0.5f, Math.Min(rad, Math.Min(r.Width, r.Height) / 2));
            float d = rad * 2;
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }
    }

    /// <summary>iOS-style on/off switch.</summary>
    internal sealed class ToggleSwitch : Control
    {
        bool on; float anim;
        readonly Timer t = new Timer { Interval = 15 };
        public event EventHandler CheckedChanged;
        public bool Checked
        {
            get => on;
            set { if (on == value) return; on = value; t.Start(); CheckedChanged?.Invoke(this, EventArgs.Empty); Invalidate(); }
        }
        public void SetSilently(bool v) { on = v; anim = v ? 1 : 0; Invalidate(); }

        public ToggleSwitch()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            Size = new Size(38, 20); Cursor = Cursors.Hand; BackColor = Color.Transparent;
            t.Tick += (s, e) =>
            {
                float target = on ? 1 : 0;
                anim += Math.Sign(target - anim) * 0.2f;
                if (Math.Abs(anim - target) < 0.2f) { anim = target; t.Stop(); }
                Invalidate();
            };
        }

        protected override void OnClick(EventArgs e) { Checked = !Checked; base.OnClick(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new RectangleF(1, 1, Width - 3, Height - 3);
            Color c = Blend(Theme.Off, Enabled ? Theme.Accent : Theme.Off, anim);
            using (var p = Theme.Round(r, r.Height / 2)) using (var b = new SolidBrush(c)) g.FillPath(b, p);
            float k = r.Height - 4;
            float x = r.X + 2 + (r.Width - k - 4) * anim;
            using (var sb = new SolidBrush(Color.FromArgb(40, 0, 0, 0))) g.FillEllipse(sb, x, r.Y + 3, k, k);
            g.FillEllipse(Brushes.White, x, r.Y + 2, k, k);
        }

        static Color Blend(Color a, Color b, float t) =>
            Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));

        protected override void Dispose(bool disposing) { if (disposing) t.Dispose(); base.Dispose(disposing); }
    }

    /// <summary>Flat slider with a pink fill.</summary>
    internal sealed class FlatSlider : Control
    {
        int min = 0, max = 100, val = 50, step = 1;
        bool drag;
        public event EventHandler ValueChanged;
        public int Minimum { get => min; set { min = value; Invalidate(); } }
        public int Maximum { get => max; set { max = value; Invalidate(); } }
        public int Step { get => step; set => step = Math.Max(1, value); }
        public int Value
        {
            get => val;
            set { int v = Math.Clamp(value, min, max); if (v == val) return; val = v; Invalidate(); ValueChanged?.Invoke(this, EventArgs.Empty); }
        }
        public void SetSilently(int v) { val = Math.Clamp(v, min, max); Invalidate(); }

        public FlatSlider()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            Size = new Size(150, 22); Cursor = Cursors.Hand; BackColor = Color.Transparent;
        }

        float Knob => Height * 0.62f;
        float TrackL => Knob / 2 + 1;
        float TrackR => Width - Knob / 2 - 1;

        void SetFromMouse(int x)
        {
            float t = Math.Clamp((x - TrackL) / (TrackR - TrackL), 0, 1);
            int v = min + (int)Math.Round(t * (max - min) / step) * step;
            Value = v;
        }

        protected override void OnMouseDown(MouseEventArgs e) { drag = true; Capture = true; SetFromMouse(e.X); base.OnMouseDown(e); }
        protected override void OnMouseMove(MouseEventArgs e) { if (drag) SetFromMouse(e.X); base.OnMouseMove(e); }
        protected override void OnMouseUp(MouseEventArgs e) { drag = false; Capture = false; base.OnMouseUp(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            float cy = Height / 2f, th = Math.Max(4, Height * 0.2f);
            float t = max == min ? 0 : (float)(val - min) / (max - min);
            float kx = TrackL + (TrackR - TrackL) * t;
            using (var p = Theme.Round(new RectangleF(TrackL, cy - th / 2, TrackR - TrackL, th), th / 2)) using (var b = new SolidBrush(Theme.Border)) g.FillPath(b, p);
            if (kx - TrackL > 1)
                using (var p = Theme.Round(new RectangleF(TrackL, cy - th / 2, kx - TrackL, th), th / 2)) using (var b = new SolidBrush(Theme.Accent)) g.FillPath(b, p);
            float k = Knob;
            using (var sb = new SolidBrush(Color.FromArgb(35, 0, 0, 0))) g.FillEllipse(sb, kx - k / 2, cy - k / 2 + 1.5f, k, k);
            g.FillEllipse(Brushes.White, kx - k / 2, cy - k / 2, k, k);
            using (var pen = new Pen(Theme.Accent, Math.Max(2, k * 0.14f))) g.DrawEllipse(pen, kx - k / 2, cy - k / 2, k, k);
        }
    }

    /// <summary>Rounded progress meter (energy / mood).</summary>
    internal sealed class Meter : Control
    {
        double v;
        public Color Bar = Theme.Accent;
        public double Value { get => v; set { value = Math.Clamp(value, 0, 1); if (Math.Abs(value - v) < 0.002) return; v = value; Invalidate(); } }
        public Meter()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            Size = new Size(150, 10); BackColor = Color.Transparent;
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new RectangleF(0, 0, Width - 1, Height - 1);
            using (var p = Theme.Round(r, r.Height / 2)) using (var b = new SolidBrush(Color.FromArgb(236, 234, 240))) g.FillPath(b, p);
            if (v > 0.01)
            {
                var f = new RectangleF(0, 0, Math.Max(r.Height, (float)(r.Width * v)), r.Height);
                using var p = Theme.Round(f, r.Height / 2);
                using var b = new LinearGradientBrush(new RectangleF(0, 0, r.Width + 1, r.Height + 1), ControlPaint.Light(Bar, 0.35f), Bar, 0f);
                g.FillPath(b, p);
            }
        }
    }

    /// <summary>Big Laragon-style bottom button with a drawn icon above the caption.</summary>
    internal sealed class BigButton : Control
    {
        public Action<Graphics, RectangleF, Color> Icon;
        public bool Primary;
        bool hover, down;
        public BigButton()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            Size = new Size(108, 64); Cursor = Cursors.Hand; BackColor = Color.Transparent;
        }
        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; down = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { down = true; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { down = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnTextChanged(EventArgs e) { Invalidate(); base.OnTextChanged(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            var r = new RectangleF(0.5f, 0.5f, Width - 2, Height - 2);
            Color bg, fg, border;
            if (Primary) { bg = down ? Theme.AccentDark : hover ? Color.FromArgb(240, 104, 170) : Theme.Accent; fg = Color.White; border = bg; }
            else { bg = down ? Color.FromArgb(250, 214, 231) : hover ? Theme.AccentSoft : Theme.Panel; fg = hover ? Theme.AccentDark : Theme.Text; border = hover ? Color.FromArgb(244, 180, 210) : Theme.Border; }
            float rad = Height * 0.14f;
            using (var p = Theme.Round(r, rad))
            {
                using (var b = new SolidBrush(bg)) g.FillPath(b, p);
                using (var pen = new Pen(border)) g.DrawPath(pen, p);
            }
            float iconSize = Height * 0.38f;
            var ir = new RectangleF(Width / 2f - iconSize / 2, Height * 0.13f, iconSize, iconSize);
            Icon?.Invoke(g, ir, fg);
            var tr = new Rectangle(0, (int)(Height * 0.6f), Width, (int)(Height * 0.36f));
            TextRenderer.DrawText(g, Text, Font, tr, fg, TextFormatFlags.NoPrefix | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        }
    }

    /// <summary>Small flat button used for the quick-action row and the menu button.</summary>
    internal sealed class FlatButton : Button
    {
        public FlatButton()
        {
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderColor = Theme.Border;
            FlatAppearance.MouseOverBackColor = Theme.AccentSoft;
            FlatAppearance.MouseDownBackColor = Color.FromArgb(250, 214, 231);
            BackColor = Theme.Panel; ForeColor = Theme.Text;
            Cursor = Cursors.Hand; UseVisualStyleBackColor = false;
            SetStyle(ControlStyles.Selectable, false);
        }
        protected override bool ShowFocusCues => false;
    }

    /// <summary>Icons for the big buttons, drawn with GDI+ so they look the same on every Windows version.</summary>
    internal static class Icons
    {
        static Pen P(Color c, RectangleF r) => new Pen(c, Math.Max(1.6f, r.Width * 0.1f)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };

        public static void Power(Graphics g, RectangleF r, Color c)
        {
            using var pen = P(c, r);
            var rr = RectangleF.Inflate(r, -r.Width * 0.08f, -r.Height * 0.08f);
            g.DrawArc(pen, rr, -60, 300);
            g.DrawLine(pen, r.X + r.Width / 2, r.Y, r.X + r.Width / 2, r.Y + r.Height * 0.45f);
        }

        public static void Paw(Graphics g, RectangleF r, Color c)
        {
            using var b = new SolidBrush(c);
            float w = r.Width;
            g.FillEllipse(b, r.X + w * 0.22f, r.Y + w * 0.45f, w * 0.56f, w * 0.48f);
            g.FillEllipse(b, r.X + w * 0.02f, r.Y + w * 0.28f, w * 0.2f, w * 0.26f);
            g.FillEllipse(b, r.X + w * 0.24f, r.Y + w * 0.06f, w * 0.2f, w * 0.27f);
            g.FillEllipse(b, r.X + w * 0.56f, r.Y + w * 0.06f, w * 0.2f, w * 0.27f);
            g.FillEllipse(b, r.X + w * 0.78f, r.Y + w * 0.28f, w * 0.2f, w * 0.26f);
        }

        public static void Yarn(Graphics g, RectangleF r, Color c)
        {
            using var pen = P(c, r);
            var rr = RectangleF.Inflate(r, -r.Width * 0.1f, -r.Height * 0.1f);
            g.DrawEllipse(pen, rr);
            using var thin = new Pen(c, Math.Max(1.2f, r.Width * 0.07f));
            g.DrawArc(thin, rr.X + rr.Width * 0.15f, rr.Y - rr.Height * 0.1f, rr.Width * 1.0f, rr.Height * 0.9f, 110, 90);
            g.DrawArc(thin, rr.X - rr.Width * 0.2f, rr.Y + rr.Height * 0.2f, rr.Width * 0.9f, rr.Height * 1.0f, 290, 90);
            g.DrawBezier(thin, rr.Right - rr.Width * 0.1f, rr.Bottom - rr.Height * 0.2f, rr.Right + r.Width * 0.05f, rr.Bottom,
                rr.Right, rr.Bottom + r.Height * 0.08f, r.Right, r.Bottom);
        }

        public static void Fish(Graphics g, RectangleF r, Color c)
        {
            using var pen = P(c, r);
            float cy = r.Y + r.Height / 2;
            g.DrawEllipse(pen, r.X + r.Width * 0.02f, cy - r.Height * 0.25f, r.Width * 0.68f, r.Height * 0.5f);
            g.DrawPolygon(pen, new[] { new PointF(r.X + r.Width * 0.68f, cy), new PointF(r.Right, cy - r.Height * 0.25f), new PointF(r.Right, cy + r.Height * 0.25f) });
            using var b = new SolidBrush(c);
            g.FillEllipse(b, r.X + r.Width * 0.14f, cy - r.Height * 0.08f, r.Width * 0.1f, r.Width * 0.1f);
        }

        public static void Cursor(Graphics g, RectangleF r, Color c)
        {
            using var pen = P(c, r);
            var pts = new[]
            {
                new PointF(r.X + r.Width * 0.2f, r.Y), new PointF(r.X + r.Width * 0.2f, r.Y + r.Height * 0.8f),
                new PointF(r.X + r.Width * 0.4f, r.Y + r.Height * 0.62f), new PointF(r.X + r.Width * 0.55f, r.Bottom),
                new PointF(r.X + r.Width * 0.68f, r.Y + r.Height * 0.93f), new PointF(r.X + r.Width * 0.53f, r.Y + r.Height * 0.57f),
                new PointF(r.X + r.Width * 0.8f, r.Y + r.Height * 0.57f),
            };
            g.DrawPolygon(pen, pts);
        }

        public static void Moon(Graphics g, RectangleF r, Color c)
        {
            using var path = new GraphicsPath();
            var rr = RectangleF.Inflate(r, -r.Width * 0.06f, -r.Height * 0.06f);
            path.AddEllipse(rr);
            using var region = new Region(path);
            using var cut = new GraphicsPath();
            cut.AddEllipse(rr.X + rr.Width * 0.35f, rr.Y - rr.Height * 0.15f, rr.Width, rr.Height);
            region.Exclude(cut);
            using var b = new SolidBrush(c);
            g.FillRegion(b, region);
        }
    }
}
