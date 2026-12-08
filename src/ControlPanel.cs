using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace PinkKitty
{
    /// <summary>
    /// Laragon-style control panel: a header with the live kitty and status, a "services" list of
    /// behaviours with on/off switches, sliders, mood meters, quick actions and big buttons at the bottom.
    /// Closing it only hides it to the tray; it shows in the taskbar so it can be pinned.
    /// </summary>
    internal sealed class ControlPanel : Form
    {
        readonly App app;
        readonly Header header;
        readonly Timer refresh = new Timer { Interval = 80 };
        BigButton btnPower;
        Meter energy, mood;
        Label stats, sizeVal, speedVal, actVal;
        FlatSlider size, speed, activity;
        ComboBox chase;
        readonly ToolTip tips = new ToolTip { InitialDelay = 400, AutoPopDelay = 8000 };
        readonly System.Collections.Generic.List<(ToggleSwitch sw, Func<bool> get)> toggles = new();
        readonly ContextMenuStrip menu = new ContextMenuStrip();
        ToolStripMenuItem miStartup, miShowOnStart;

        public ControlPanel(App app)
        {
            this.app = app;
            SuspendLayout();
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            Text = "Pink Kitty — Control Panel";
            Icon = app.AppIcon;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(640, 578);
            BackColor = Theme.Back;
            Font = new Font("Segoe UI", 9F);
            ShowInTaskbar = true;

            header = new Header(app) { Location = new Point(0, 0), Size = new Size(640, 100) };
            Controls.Add(header);

            var menuBtn = new FlatButton { Text = "☰  Menu", Location = new Point(540, 14), Size = new Size(86, 30), BackColor = Color.White };
            menuBtn.Click += (s, e) => menu.Show(menuBtn, new Point(0, menuBtn.Height));
            header.Controls.Add(menuBtn);
            BuildMenu();

            // ── left: behaviour "services" ──
            AddSection("BEHAVIOUR", 16, 112);
            int y = 138;
            AddToggle(ref y, "Wander & explore", "Walks, runs and hops around freely", () => app.Cfg.Wander, v => app.Cfg.Wander = v);
            AddChaseRow(ref y);
            AddToggle(ref y, "Climb on windows", "Jumps up onto your open windows", () => app.Cfg.ClimbWindows, v => app.Cfg.ClimbWindows = v);
            AddToggle(ref y, "Nap on the taskbar", "Goes down to the taskbar to sleep", () => app.Cfg.SleepOnTaskbar, v => app.Cfg.SleepOnTaskbar = v);
            AddToggle(ref y, "React to clicks & petting", "Click, double-click, or hover to pet", () => app.Cfg.ReactToClicks, v => app.Cfg.ReactToClicks = v);
            AddToggle(ref y, "Pick up & throw", "Drag the kitty (and toys) around", () => app.Cfg.AllowDrag, v => app.Cfg.AllowDrag = v);
            AddToggle(ref y, "Speech bubbles & hearts", "Meows, purrs and little hearts", () => app.Cfg.Bubbles, v => app.Cfg.Bubbles = v);
            AddToggle(ref y, "Hide during fullscreen", "Out of the way for games & videos", () => app.Cfg.HideInFullscreen, v => app.Cfg.HideInFullscreen = v);
            AddToggle(ref y, "Ghost mode", "Clicks pass straight through the kitty", () => app.Cfg.Ghost, v => app.Cfg.Ghost = v);
            AddToggle(ref y, "Roam all monitors", "Allowed to walk onto other screens", () => app.Cfg.MultiMonitor, v => app.Cfg.MultiMonitor = v);

            var divider = new Panel { BackColor = Theme.Border, Location = new Point(352, 116), Size = new Size(1, 330) };
            Controls.Add(divider);

            // ── right: kitty sliders + status ──
            AddSection("KITTY", 370, 112);
            int ry = 138;
            size = AddSlider(ref ry, "Size", 50, 300, 25, (int)Math.Round(app.Cfg.Scale * 100), out sizeVal, v => { app.Cfg.Scale = v / 100.0; return v + "%"; });
            speed = AddSlider(ref ry, "Speed", 50, 200, 10, app.Cfg.Speed, out speedVal, v => { app.Cfg.Speed = v; return v + "%"; });
            activity = AddSlider(ref ry, "Energy level", 1, 10, 1, app.Cfg.Activity, out actVal, v => { app.Cfg.Activity = v; return ActivityName(v); });
            tips.SetToolTip(activity, "How playful vs. lazy the kitty is");

            AddSection("MOOD", 370, ry + 8);
            ry += 34;
            AddMeterRow(ref ry, "Energy", out energy, Color.FromArgb(255, 170, 60));
            AddMeterRow(ref ry, "Happiness", out mood, Theme.Accent);
            stats = new Label { Location = new Point(370, ry + 2), Size = new Size(256, 40), ForeColor = Theme.SubText, Font = new Font("Segoe UI", 8.5F) };
            Controls.Add(stats);
            var tip = new Label
            {
                Text = "Tips: wiggle your mouse over her to pet her \u2665  Double-click for a big jump. Drag to pick her up. Right-click for more.",
                Location = new Point(370, 384), Size = new Size(256, 58), ForeColor = Theme.SubText, Font = new Font("Segoe UI", 8F, FontStyle.Italic),
            };
            Controls.Add(tip);

            // ── quick actions ──
            var qa = new Panel { Location = new Point(0, 452), Size = new Size(640, 40), BackColor = Theme.Panel };
            Controls.Add(qa);
            var qaLbl = new Label { Text = "Quick:", Location = new Point(14, 12), AutoSize = true, ForeColor = Theme.SubText };
            qa.Controls.Add(qaLbl);
            string[] acts = { "Walk", "Run", "Jump", "Sit", "Groom", "Stretch", "Play", "Pet", "Sleep", "Wake" };
            int qx = 60;
            foreach (var a in acts)
            {
                var b = new FlatButton { Text = a, Location = new Point(qx, 6), Size = new Size(55, 28), BackColor = Color.White, Font = new Font("Segoe UI", 8.5F) };
                string cmd = a.ToLowerInvariant();
                b.Click += (s, e) => app.Command(cmd);
                qa.Controls.Add(b);
                qx += 57;
            }

            // ── big bottom buttons (Laragon style) ──
            int bx = 14, by = 500, bw = 116, bh = 66, gap = 7;
            btnPower = Big("Stop Kitty", Icons.Power, bx, by, bw, bh, () => app.SetEnabled(!app.Cfg.Enabled), true);
            Big("Call Kitty", Icons.Paw, bx += bw + gap, by, bw, bh, () => app.CallToPanel());
            Big("Toss Yarn", Icons.Yarn, bx += bw + gap, by, bw, bh, () => app.TossBall());
            Big("Give Treat", Icons.Fish, bx += bw + gap, by, bw, bh, () => app.GiveTreat());
            var chaseBtn = Big("Chase Me!", Icons.Cursor, bx += bw + gap, by, bw, bh, () => app.Command("chase"));
            tips.SetToolTip(chaseBtn, "The kitty chases your mouse cursor for 30 seconds");

            ResumeLayout(false);
            PerformLayout();

            refresh.Tick += (s, e) => RefreshLive();
            refresh.Start();
            SyncFromSettings();
        }

        static string ActivityName(int v) => v <= 2 ? "Sleepy" : v <= 4 ? "Calm" : v <= 6 ? "Normal" : v <= 8 ? "Playful" : "Hyper!";

        void BuildMenu()
        {
            miStartup = new ToolStripMenuItem("Start with Windows", null, (s, e) => { App.SetStartup(!App.IsStartupEnabled()); miStartup.Checked = App.IsStartupEnabled(); });
            miShowOnStart = new ToolStripMenuItem("Show this panel on start", null, (s, e) => { app.Cfg.ShowPanelOnStart = !app.Cfg.ShowPanelOnStart; miShowOnStart.Checked = app.Cfg.ShowPanelOnStart; app.SaveSoon(); });
            menu.Items.Add(new ToolStripMenuItem("Rename kitty…", null, (s, e) => Rename()));
            menu.Items.Add(new ToolStripMenuItem("Bring kitty back to screen", null, (s, e) => app.Pet.Spawn()));
            menu.Items.Add(new ToolStripMenuItem("Put away toys", null, (s, e) => app.ClearToys()));
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(miStartup);
            menu.Items.Add(miShowOnStart);
            menu.Items.Add(new ToolStripMenuItem("Open settings folder", null, (s, e) =>
            {
                try { System.IO.Directory.CreateDirectory(Settings.Folder); System.Diagnostics.Process.Start("explorer.exe", Settings.Folder); } catch { }
            }));
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(new ToolStripMenuItem("About Pink Kitty", null, (s, e) => MessageBox.Show(this,
                "Pink Kitty Desktop Pet 1.0\n\nA little cat that lives on your desktop.\n\n" +
                "• Click: she reacts   • Double-click: big jump\n• Hover & wiggle the mouse over her: petting\n" +
                "• Drag: pick her up and throw her\n• Right-click: menu\n\nClosing this window keeps her running in the tray.",
                "About", MessageBoxButtons.OK, MessageBoxIcon.Information)));
            menu.Items.Add(new ToolStripMenuItem("Exit", null, (s, e) => app.ExitApp()));
            menu.Opening += (s, e) => { miStartup.Checked = App.IsStartupEnabled(); miShowOnStart.Checked = app.Cfg.ShowPanelOnStart; };
        }

        void Rename()
        {
            using var f = new Form
            {
                Text = "Rename kitty", FormBorderStyle = FormBorderStyle.FixedDialog, MinimizeBox = false, MaximizeBox = false,
                StartPosition = FormStartPosition.CenterParent, ClientSize = new Size(300, 96), Font = Font, BackColor = Color.White,
                AutoScaleDimensions = new SizeF(96F, 96F), AutoScaleMode = AutoScaleMode.Dpi, ShowInTaskbar = false,
            };
            var tb = new TextBox { Text = app.Cfg.Name, Location = new Point(14, 16), Width = 272, MaxLength = 24 };
            var ok = new FlatButton { Text = "Save", Location = new Point(126, 54), Size = new Size(76, 28), DialogResult = DialogResult.OK };
            var cancel = new FlatButton { Text = "Cancel", Location = new Point(210, 54), Size = new Size(76, 28), DialogResult = DialogResult.Cancel };
            f.Controls.AddRange(new Control[] { tb, ok, cancel });
            f.AcceptButton = ok; f.CancelButton = cancel;
            if (f.ShowDialog(this) == DialogResult.OK && !string.IsNullOrWhiteSpace(tb.Text))
            {
                app.Cfg.Name = tb.Text.Trim();
                app.SaveSoon();
                app.Pet.Say($"I'm {app.Cfg.Name}! ♥");
                header.Invalidate();
            }
        }

        void AddSection(string text, int x, int y)
        {
            Controls.Add(new Label { Text = text, Location = new Point(x, y), AutoSize = true, ForeColor = Theme.AccentDark, Font = new Font("Segoe UI Semibold", 8.25F, FontStyle.Bold) });
        }

        void AddToggle(ref int y, string title, string sub, Func<bool> get, Action<bool> set)
        {
            var sw = new ToggleSwitch { Location = new Point(18, y + 6), Size = new Size(38, 20) };
            sw.SetSilently(get());
            sw.CheckedChanged += (s, e) => { set(sw.Checked); app.ApplySettings(); };
            var t = new Label { Text = title, UseMnemonic = false, Location = new Point(66, y + 1), AutoSize = true, ForeColor = Theme.Text, Font = new Font("Segoe UI Semibold", 9F) };
            var d = new Label { Text = sub, UseMnemonic = false, Location = new Point(66, y + 17), AutoSize = true, ForeColor = Theme.SubText, Font = new Font("Segoe UI", 7.75F) };
            t.Click += (s, e) => sw.Checked = !sw.Checked; t.Cursor = Cursors.Hand;
            Controls.Add(sw); Controls.Add(t); Controls.Add(d);
            toggles.Add((sw, get));
            y += 31;
        }

        void AddChaseRow(ref int y)
        {
            var t = new Label { Text = "Chase mouse cursor", Location = new Point(66, y + 1), AutoSize = true, ForeColor = Theme.Text, Font = new Font("Segoe UI Semibold", 9F) };
            var d = new Label { Text = "Off / sometimes / always", Location = new Point(66, y + 17), AutoSize = true, ForeColor = Theme.SubText, Font = new Font("Segoe UI", 7.75F) };
            chase = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Location = new Point(238, y + 4), Width = 96, FlatStyle = FlatStyle.Flat };
            chase.Items.AddRange(new object[] { "Off", "Sometimes", "Always" });
            chase.SelectedIndex = (int)app.Cfg.Chase;
            chase.SelectedIndexChanged += (s, e) => { app.Cfg.Chase = (ChaseMode)chase.SelectedIndex; app.ApplySettings(); };
            var icon = new PictureBox { Location = new Point(22, y + 4), Size = new Size(28, 24) };
            icon.Paint += (s, e) => { e.Graphics.SmoothingMode = SmoothingMode.AntiAlias; Icons.Cursor(e.Graphics, new RectangleF(6, 2, 18, 20), Theme.Accent); };
            Controls.Add(icon); Controls.Add(t); Controls.Add(d); Controls.Add(chase);
            y += 31;
        }

        FlatSlider AddSlider(ref int y, string title, int min, int max, int step, int value, out Label valLabel, Func<int, string> onChange)
        {
            var t = new Label { Text = title, Location = new Point(370, y + 3), AutoSize = true, ForeColor = Theme.Text, Font = new Font("Segoe UI Semibold", 9F) };
            var sl = new FlatSlider { Location = new Point(460, y), Size = new Size(110, 24), Minimum = min, Maximum = max, Step = step };
            sl.SetSilently(value);
            var v = new Label { Location = new Point(572, y + 3), Size = new Size(60, 20), ForeColor = Theme.SubText, TextAlign = ContentAlignment.TopLeft };
            v.Text = onChange(sl.Value);
            sl.ValueChanged += (s, e) => { v.Text = onChange(sl.Value); app.ApplySettings(); };
            Controls.Add(t); Controls.Add(sl); Controls.Add(v);
            valLabel = v;
            y += 34;
            return sl;
        }

        void AddMeterRow(ref int y, string title, out Meter m, Color c)
        {
            var t = new Label { Text = title, Location = new Point(370, y), AutoSize = true, ForeColor = Theme.Text };
            m = new Meter { Location = new Point(460, y + 4), Size = new Size(166, 10), Bar = c };
            Controls.Add(t); Controls.Add(m);
            y += 26;
        }

        BigButton Big(string text, Action<Graphics, RectangleF, Color> icon, int x, int y, int w, int h, Action click, bool primary = false)
        {
            var b = new BigButton { Text = text, Icon = icon, Location = new Point(x, y), Size = new Size(w, h), Primary = primary, Font = new Font("Segoe UI Semibold", 9F) };
            b.Click += (s, e) => click();
            Controls.Add(b);
            return b;
        }

        public void SyncFromSettings()
        {
            foreach (var (sw, get) in toggles) if (sw.Checked != get()) sw.SetSilently(get());
            chase.SelectedIndex = (int)app.Cfg.Chase;
            size.SetSilently((int)Math.Round(app.Cfg.Scale * 100)); sizeVal.Text = size.Value + "%";
            speed.SetSilently(app.Cfg.Speed); speedVal.Text = speed.Value + "%";
            activity.SetSilently(app.Cfg.Activity); actVal.Text = ActivityName(activity.Value);
            RefreshLive();
        }

        void RefreshLive()
        {
            if (!Visible || WindowState == FormWindowState.Minimized) return;
            bool on = app.Cfg.Enabled;
            btnPower.Text = on ? "Stop Kitty" : "Start Kitty";
            btnPower.Primary = true;
            btnPower.Invalidate();
            energy.Value = app.Cfg.Energy / 100;
            mood.Value = app.Cfg.Affection / 100;
            stats.Text = $"Petted {app.Cfg.TimesPetted}× · Treats {app.Cfg.TreatsEaten} · Clicks {app.Cfg.Clicks}\n" +
                         (app.Cfg.Energy < 25 ? "Getting sleepy…" : app.Cfg.Affection > 80 ? "Loves you very much ♥" : app.Cfg.Affection < 30 ? "A bit grumpy — try petting her" : "Content and curious");
            header.Invalidate();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (e.CloseReason == CloseReason.UserClosing && !app.Exiting)
            {
                e.Cancel = true;
                Hide();
                app.ShowTrayHintOnce();
                return;
            }
            base.OnFormClosing(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { refresh.Dispose(); tips.Dispose(); menu.Dispose(); }
            base.Dispose(disposing);
        }

        /// <summary>Top banner: live animated kitty, name, version and running status.</summary>
        sealed class Header : Control
        {
            readonly App app;
            public Header(App app)
            {
                this.app = app;
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics;
                float k = DeviceDpi / 96f;
                using (var bg = new LinearGradientBrush(ClientRectangle, Color.FromArgb(255, 241, 248), Color.FromArgb(250, 246, 255), 0f))
                    g.FillRectangle(bg, ClientRectangle);
                using (var line = new Pen(Theme.Border)) g.DrawLine(line, 0, Height - 1, Width, Height - 1);

                // avatar circle with the live kitty
                var circle = new RectangleF(16 * k, 10 * k, 80 * k, 80 * k);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (var cb = new SolidBrush(Color.White)) g.FillEllipse(cb, circle);
                using (var cp = new Pen(Color.FromArgb(246, 196, 220), 2 * k)) g.DrawEllipse(cp, circle);
                var st = g.Save();
                using (var clip = new GraphicsPath()) { clip.AddEllipse(circle); g.SetClip(clip); }
                var pet = app.Pet;
                float s = 0.62f * k;
                float fy = circle.Bottom - 12 * k;
                if (pet.CurrentPose() == Pose.Lie) fy += 4 * k;
                bool comp = pet.Compensate;
                pet.DrawCat(g, circle.X + circle.Width / 2, comp ? fy - 2 * k : fy, s, false);
                g.Restore(st);
                if (!app.Cfg.Enabled)
                    using (var veil = new SolidBrush(Color.FromArgb(150, 255, 255, 255))) g.FillEllipse(veil, circle);

                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
                using var titleFont = new Font("Segoe UI Semibold", 17F * 1, FontStyle.Bold, GraphicsUnit.Point);
                using var subFont = new Font("Segoe UI", 8.5F);
                using var statFont = new Font("Segoe UI Semibold", 9F);
                float x = 110 * k;
                TextRenderer.DrawText(g, app.Cfg.Name, titleFont, new Point((int)x, (int)(10 * k)), Theme.Text);
                TextRenderer.DrawText(g, "Pink Kitty Desktop Pet  ·  v1.0", subFont, new Point((int)(x + 2 * k), (int)(44 * k)), Theme.SubText);

                // status pill
                bool on = app.Cfg.Enabled;
                string status = on ? (app.HiddenForFullscreen ? "Hiding (fullscreen app)" : pet.Activity) : "Stopped";
                string label = (on ? "Running  •  " : "") + status;
                var sz = TextRenderer.MeasureText(g, label, statFont);
                var pill = new RectangleF(x, 66 * k, sz.Width + 30 * k, 22 * k);
                using (var pp = Theme.Round(pill, pill.Height / 2))
                using (var pb = new SolidBrush(on ? Color.FromArgb(228, 247, 236) : Color.FromArgb(240, 238, 244)))
                    g.FillPath(pb, pp);
                using (var dot = new SolidBrush(on ? Theme.Green : Theme.Off))
                    g.FillEllipse(dot, pill.X + 9 * k, pill.Y + pill.Height / 2 - 4 * k, 8 * k, 8 * k);
                TextRenderer.DrawText(g, label, statFont, new Point((int)(pill.X + 22 * k), (int)(pill.Y + (pill.Height - sz.Height) / 2)),
                    on ? Color.FromArgb(30, 120, 70) : Theme.SubText);
            }
        }
    }
}
