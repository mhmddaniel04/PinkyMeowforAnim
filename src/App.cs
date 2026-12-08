using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using Microsoft.Win32;

namespace PinkKitty
{
    /// <summary>Owns the kitty, the toys, the tray icon and the control panel, and runs the ~60 fps update loop.</summary>
    internal sealed class App : ApplicationContext
    {
        public readonly Settings Cfg;
        public readonly Sprites Spr;
        public readonly Pet Pet;
        public readonly List<Toy> Toys = new List<Toy>();
        public readonly ControlPanel Panel;
        public readonly Icon AppIcon;
        public bool Exiting { get; private set; }
        public bool HiddenForFullscreen { get; private set; }

        readonly NotifyIcon tray;
        readonly Timer timer = new Timer { Interval = 15 };
        readonly Stopwatch clock = Stopwatch.StartNew();
        readonly MenuHost menuHost = new MenuHost();
        readonly ContextMenuStrip petMenu = new ContextMenuStrip();
        readonly ContextMenuStrip trayMenu = new ContextMenuStrip();
        ToolStripMenuItem trayToggle, trayGhost, petGhost;
        double last, tWindows, tScreens, tFullscreen, tTop, tSave = 30;
        bool dirty, errorShown;
        double lastScale;
        bool lastMulti;

        public App(bool startHidden)
        {
            Cfg = Settings.Load();
            lastScale = Cfg.Scale; lastMulti = Cfg.MultiMonitor;
            using (var s = Sprites.OpenResource("PinkKitty.icon.ico")) AppIcon = new Icon(s);
            Spr = new Sprites();
            World.MultiMonitor = Cfg.MultiMonitor;
            World.RefreshScreens();
            Pet = new Pet(this, Spr, Cfg);
            Pet.Win.SetGhost(Cfg.Ghost);

            BuildMenus();
            tray = new NotifyIcon { Icon = AppIcon, Text = "Pink Kitty", Visible = true, ContextMenuStrip = trayMenu };
            tray.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) TogglePanel(); };

            Panel = new ControlPanel(this);
            _ = Panel.Handle; // create now so other instances can signal us
            _ = menuHost.Handle; // hidden owner for popup menus (like NotifyIcon's own hidden window)
            if (!startHidden && Cfg.ShowPanelOnStart) Panel.Show();
            if (!Cfg.Enabled) Pet.SetVisible(false);

            SystemEvents.DisplaySettingsChanged += OnDisplayChanged;
            SystemEvents.SessionEnding += (s, e) => Cfg.Save();
            timer.Tick += Tick;
            timer.Start();
        }

        void OnDisplayChanged(object s, EventArgs e)
        {
            World.RefreshScreens();
            Pet.EnsureOnScreen();
        }

        void Tick(object sender, EventArgs e)
        {
            double now = clock.Elapsed.TotalSeconds;
            double dt = Math.Min(0.05, now - last);
            last = now;
            try
            {
                tScreens -= dt; tWindows -= dt; tFullscreen -= dt; tTop -= dt; tSave -= dt;
                if (tScreens <= 0) { tScreens = 3; World.RefreshScreens(); }
                if (tFullscreen <= 0) { tFullscreen = 0.7; UpdateFullscreen(); }
                if (!Cfg.Enabled || HiddenForFullscreen) return;

                if (tWindows <= 0)
                {
                    tWindows = 0.25;
                    if (Cfg.ClimbWindows || Toys.Count > 0) World.RefreshWindows(Pet.U(90), Pet.U(60));
                    else World.Tops.Clear();
                }
                if (tTop <= 0)
                {
                    tTop = 2.5;
                    Pet.Win.BringToTop();
                    foreach (var t in Toys) t.Win.BringToTop();
                }

                Pet.Update(dt, now);
                for (int i = Toys.Count - 1; i >= 0; i--)
                {
                    var t = Toys[i];
                    if (!t.Dead) t.Update(dt);
                    if (t.Dead || (t.K == Toy.Kind.Ball && t.Age > 900)) { t.Dispose(); Toys.RemoveAt(i); }
                }
                if (tSave <= 0) { tSave = 60; Cfg.Save(); dirty = false; }
                else if (dirty && tSave < 55) { Cfg.Save(); dirty = false; }
            }
            catch (Exception ex)
            {
                Log.Error(ex);
                if (!errorShown) { errorShown = true; Pet.Spawn(); }
            }
        }

        void UpdateFullscreen()
        {
            bool hide = Cfg.Enabled && Cfg.HideInFullscreen && World.IsFullscreenAppActive();
            if (hide == HiddenForFullscreen) return;
            HiddenForFullscreen = hide;
            Pet.SetVisible(!hide && Cfg.Enabled);
            foreach (var t in Toys) t.SetVisible(!hide);
        }

        public void SaveSoon() { dirty = true; tSave = Math.Min(tSave, 54.5); }

        /// <summary>Called by the control panel whenever a setting changes.</summary>
        public void ApplySettings()
        {
            if (Math.Abs(Cfg.Scale - lastScale) > 0.001) { lastScale = Cfg.Scale; Pet.ApplyScale(); }
            if (Cfg.MultiMonitor != lastMulti)
            {
                lastMulti = Cfg.MultiMonitor;
                World.MultiMonitor = Cfg.MultiMonitor;
                World.RefreshScreens();
                Pet.EnsureOnScreen();
            }
            Pet.Win.SetGhost(Cfg.Ghost);
            trayGhost.Checked = petGhost.Checked = Cfg.Ghost;
            if (!Cfg.Bubbles) Pet.Fx.Clear();
            SaveSoon();
        }

        public void SetEnabled(bool on)
        {
            Cfg.Enabled = on;
            trayToggle.Checked = on;
            if (on)
            {
                World.RefreshScreens();
                Pet.EnsureOnScreen();
                Pet.SetVisible(!HiddenForFullscreen);
                Pet.Say(Pet.Pick("I'm back! ♥", "Meow!", "Hi again~"));
            }
            else
            {
                Pet.SetVisible(false);
                ClearToys();
            }
            SaveSoon();
        }

        public void Command(string cmd)
        {
            if (!Cfg.Enabled) SetEnabled(true);
            Pet.Command(cmd);
        }

        public void CallToPanel()
        {
            if (!Cfg.Enabled) SetEnabled(true);
            if (Panel.Visible && Panel.WindowState == FormWindowState.Normal && Native.FrameRect(Panel.Handle, out var r))
            {
                World.RefreshWindows(Pet.U(90), Pet.U(60));
                var top = World.Tops.FirstOrDefault(t => t.Hwnd == Panel.Handle);
                if (top != null && Cfg.ClimbWindows)
                {
                    Pet.Call(new Surface { Hwnd = Panel.Handle, Y = r.Top, X1 = r.Left, X2 = r.Right }, r.Left + r.Width * 0.75);
                    return;
                }
                Pet.Call(null, r.Left + r.Width / 2.0);
                return;
            }
            CallToCursor();
        }

        public void CallToCursor()
        {
            if (!Cfg.Enabled) SetEnabled(true);
            Pet.Call(null, Cursor.Position.X);
        }

        Point SpawnPointNearKitty()
        {
            int si = World.ScreenAt(Pet.B.X, Pet.B.Y - 10);
            if (si < 0) si = 0;
            var b = World.Work[si];
            double x = Pet.B.X + (Pet.R.NextDouble() < 0.5 ? -1 : 1) * Pet.U(160 + Pet.R.NextDouble() * 200);
            x = Mth.Clamp(x, b.Left + Pet.U(40), b.Right - Pet.U(40));
            return new Point((int)x, b.Top + (int)Pet.U(40));
        }

        public void TossBall()
        {
            if (!Cfg.Enabled) SetEnabled(true);
            foreach (var t in Toys.Where(t => t.K == Toy.Kind.Ball)) t.Dead = true;
            var p = SpawnPointNearKitty();
            var ball = new Toy(this, Toy.Kind.Ball, p.X, p.Y, Pet.S);
            ball.Kick((Pet.B.X > p.X ? 1 : -1) * Pet.U(120), 0);
            Toys.Add(ball);
            Pet.Say(Pet.Pick("A ball?!", "Ooh!", "!!"));
        }

        public void GiveTreat()
        {
            if (!Cfg.Enabled) SetEnabled(true);
            if (Toys.Count(t => t.K == Toy.Kind.Fish) >= 3) return;
            var p = SpawnPointNearKitty();
            Toys.Add(new Toy(this, Toy.Kind.Fish, p.X, p.Y, Pet.S));
        }

        public void ClearToys()
        {
            foreach (var t in Toys) t.Dispose();
            Toys.Clear();
        }

        // ── menus / tray ──

        void BuildMenus()
        {
            trayToggle = new ToolStripMenuItem("Kitty is on", null, (s, e) => SetEnabled(!Cfg.Enabled)) { Checked = Cfg.Enabled };
            trayGhost = new ToolStripMenuItem("Ghost mode (click-through)", null, (s, e) => { Cfg.Ghost = !Cfg.Ghost; ApplySettings(); Panel.SyncFromSettings(); }) { Checked = Cfg.Ghost };
            trayMenu.Items.Add(new ToolStripMenuItem("Open Control Panel", null, (s, e) => ShowPanel()) { Font = new Font(trayMenu.Font, FontStyle.Bold) });
            trayMenu.Items.Add(trayToggle);
            trayMenu.Items.Add(new ToolStripSeparator());
            trayMenu.Items.Add(new ToolStripMenuItem("Call kitty", null, (s, e) => CallToCursor()));
            trayMenu.Items.Add(new ToolStripMenuItem("Chase my cursor", null, (s, e) => Command("chase")));
            trayMenu.Items.Add(new ToolStripMenuItem("Toss yarn ball", null, (s, e) => TossBall()));
            trayMenu.Items.Add(new ToolStripMenuItem("Give a treat", null, (s, e) => GiveTreat()));
            trayMenu.Items.Add(new ToolStripMenuItem("Nap time", null, (s, e) => Command("sleep")));
            trayMenu.Items.Add(trayGhost);
            trayMenu.Items.Add(new ToolStripSeparator());
            trayMenu.Items.Add(new ToolStripMenuItem("Exit", null, (s, e) => ExitApp()));

            petGhost = new ToolStripMenuItem("Ghost mode (click-through)", null, (s, e) => { Cfg.Ghost = !Cfg.Ghost; ApplySettings(); Panel.SyncFromSettings(); }) { Checked = Cfg.Ghost };
            petMenu.Items.Add(new ToolStripMenuItem("Pet her ♥", null, (s, e) => Command("pet")));
            petMenu.Items.Add(new ToolStripMenuItem("Play", null, (s, e) => Command("play")));
            petMenu.Items.Add(new ToolStripMenuItem("Chase my cursor", null, (s, e) => Command("chase")));
            petMenu.Items.Add(new ToolStripMenuItem("Stretch", null, (s, e) => Command("stretch")));
            petMenu.Items.Add(new ToolStripMenuItem("Nap time", null, (s, e) => Command("sleep")));
            petMenu.Items.Add(new ToolStripMenuItem("Wake up", null, (s, e) => Command("wake")));
            petMenu.Items.Add(new ToolStripSeparator());
            petMenu.Items.Add(new ToolStripMenuItem("Toss yarn ball", null, (s, e) => TossBall()));
            petMenu.Items.Add(new ToolStripMenuItem("Give a treat", null, (s, e) => GiveTreat()));
            petMenu.Items.Add(new ToolStripSeparator());
            petMenu.Items.Add(new ToolStripMenuItem("Control Panel…", null, (s, e) => ShowPanel()) { Font = new Font(petMenu.Font, FontStyle.Bold) });
            petMenu.Items.Add(petGhost);
            petMenu.Items.Add(new ToolStripMenuItem("Hide kitty", null, (s, e) => SetEnabled(false)));
            petMenu.Items.Add(new ToolStripMenuItem("Exit", null, (s, e) => ExitApp()));
        }

        public void ShowPetMenu()
        {
            // the pet window never activates, so give the menu a (hidden) foreground owner to close properly
            Native.SetForegroundWindow(menuHost.Handle);
            petMenu.Show(Cursor.Position);
        }

        public void ShowPanel()
        {
            Panel.SyncFromSettings();
            if (!Panel.Visible) Panel.Show();
            if (Panel.WindowState == FormWindowState.Minimized) Panel.WindowState = FormWindowState.Normal;
            Panel.Activate();
            Panel.BringToFront();
        }

        void TogglePanel()
        {
            if (Panel.Visible && Panel.WindowState != FormWindowState.Minimized) Panel.Hide();
            else ShowPanel();
        }

        public void ShowTrayHintOnce()
        {
            if (Cfg.TrayHintShown) return;
            Cfg.TrayHintShown = true; SaveSoon();
            tray.ShowBalloonTip(4000, "Pink Kitty is still here ♥", "She keeps living on your desktop. Click the tray icon to open the control panel again.", ToolTipIcon.Info);
        }

        public void ExitApp()
        {
            Exiting = true;
            timer.Stop();
            Cfg.Save();
            tray.Visible = false;
            SystemEvents.DisplaySettingsChanged -= OnDisplayChanged;
            ClearToys();
            Pet.Dispose();
            Panel.Close();
            menuHost.Close();
            ExitThread();
        }

        // ── start with Windows ──

        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        public static bool IsStartupEnabled()
        {
            try { using var k = Registry.CurrentUser.OpenSubKey(RunKey); return k?.GetValue("PinkKitty") != null; }
            catch { return false; }
        }
        public static void SetStartup(bool on)
        {
            try
            {
                using var k = Registry.CurrentUser.CreateSubKey(RunKey);
                if (on) k.SetValue("PinkKitty", $"\"{Environment.ProcessPath}\" --tray");
                else k.DeleteValue("PinkKitty", false);
            }
            catch (Exception ex) { Log.Error(ex); }
        }

        /// <summary>Invisible window that owns popup menus opened from the (non-activating) pet window.</summary>
        sealed class MenuHost : Form
        {
            public MenuHost()
            {
                FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; StartPosition = FormStartPosition.Manual;
                Location = new Point(-32000, -32000); Size = new Size(1, 1); Opacity = 0;
            }
            protected override CreateParams CreateParams
            {
                get { var cp = base.CreateParams; cp.ExStyle |= Native.WS_EX_TOOLWINDOW; return cp; }
            }
        }
    }
}
