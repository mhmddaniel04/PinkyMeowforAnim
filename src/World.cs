using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;
using static PinkKitty.Native;

namespace PinkKitty
{
    /// <summary>Something the cat can stand on: the taskbar edge (ground) or the top edge of a window.</summary>
    internal sealed class Surface
    {
        public IntPtr Hwnd;     // Zero = ground (top of the taskbar / bottom of a screen's work area)
        public int Screen = -1;
        public double Y, X1, X2;
        public bool IsGround => Hwnd == IntPtr.Zero;
        public Surface Clone() => (Surface)MemberwiseClone();
    }

    /// <summary>The desktop as the cat sees it: screens, the taskbar line, and the tops of open windows.</summary>
    internal static class World
    {
        public static Rectangle[] Bounds = Array.Empty<Rectangle>();
        public static Rectangle[] Work = Array.Empty<Rectangle>();
        public static Surface[] Grounds = Array.Empty<Surface>();
        public static List<Surface> Tops = new List<Surface>();
        public static bool MultiMonitor = true;
        static readonly int myPid = Environment.ProcessId;

        static readonly HashSet<string> IgnoredClasses = new HashSet<string>
        {
            "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "Windows.UI.Core.CoreWindow",
            "NotifyIconOverflowWindow", "TopLevelWindowForOverflowXamlIsland", "XamlExplorerHostIslandWindow",
            "Xaml_WindowedPopupClass", "ForegroundStaging", "MultitaskingViewFrame", "TaskListThumbnailWnd",
        };

        public static void RefreshScreens()
        {
            var screens = MultiMonitor ? Screen.AllScreens : new[] { Screen.PrimaryScreen };
            Bounds = new Rectangle[screens.Length];
            Work = new Rectangle[screens.Length];
            Grounds = new Surface[screens.Length];
            for (int i = 0; i < screens.Length; i++)
            {
                Bounds[i] = screens[i].Bounds;
                Work[i] = screens[i].WorkingArea;
                Grounds[i] = new Surface { Screen = i, Y = Work[i].Bottom, X1 = Work[i].Left, X2 = Work[i].Right };
            }
        }

        public static int ScreenAt(double x, double y)
        {
            for (int i = 0; i < Bounds.Length; i++)
                if (x >= Bounds[i].Left && x < Bounds[i].Right && y >= Bounds[i].Top && y < Bounds[i].Bottom) return i;
            return -1;
        }

        public static int NearestScreen(double x, double y)
        {
            int best = 0; double bd = double.MaxValue;
            for (int i = 0; i < Bounds.Length; i++)
            {
                var b = Bounds[i];
                double dx = x < b.Left ? b.Left - x : x >= b.Right ? x - b.Right + 1 : 0;
                double dy = y < b.Top ? b.Top - y : y >= b.Bottom ? y - b.Bottom + 1 : 0;
                double d = dx * dx + dy * dy;
                if (d < bd) { bd = d; best = i; }
            }
            return best;
        }

        public static bool Inside(double x, double y) => ScreenAt(x, y) >= 0;

        /// <summary>The first ground line at or below y, for a column x.</summary>
        public static Surface GroundBelow(double x, double y)
        {
            Surface best = null;
            for (int i = 0; i < Grounds.Length; i++)
            {
                var w = Work[i];
                if (x < w.Left || x >= w.Right) continue;
                if (Grounds[i].Y >= y - 2 && (best == null || Grounds[i].Y < best.Y)) best = Grounds[i];
            }
            if (best != null) return best;
            int s = ScreenAt(x, y);
            if (s >= 0) return Grounds[s];
            return null;
        }

        /// <summary>Ground line closest to y in column x (used to keep a walking cat glued to the taskbar).</summary>
        public static Surface GroundNear(double x, double y)
        {
            Surface best = null; double bd = double.MaxValue;
            for (int i = 0; i < Grounds.Length; i++)
            {
                var w = Work[i];
                if (x < w.Left || x >= w.Right) continue;
                double d = Math.Abs(Grounds[i].Y - y);
                if (d < bd) { bd = d; best = Grounds[i]; }
            }
            return best;
        }

        /// <summary>The walkable span of connected ground at the height of g (screens side by side with the same taskbar height join up).</summary>
        public static (double, double) GroundSpan(Surface g)
        {
            double l = g.X1, r = g.X2;
            bool grew = true;
            while (grew)
            {
                grew = false;
                foreach (var o in Grounds)
                {
                    if (Math.Abs(o.Y - g.Y) > 2) continue;
                    if (Math.Abs(o.X1 - r) < 2) { r = o.X2; grew = true; }
                    if (Math.Abs(o.X2 - l) < 2) { l = o.X1; grew = true; }
                }
            }
            return (l, r);
        }

        public static bool LiveTop(IntPtr h, out RECT r)
        {
            r = default;
            if (!IsWindow(h) || !IsWindowVisible(h) || IsIconic(h) || IsZoomed(h) || IsCloaked(h)) return false;
            if (!FrameRect(h, out r)) return false;
            return r.Width > 0 && r.Height > 0;
        }

        /// <summary>Rebuilds the list of window tops the cat can jump on: only the parts that aren't covered by other windows.</summary>
        public static void RefreshWindows(double minWidth, double headroom)
        {
            var tops = new List<Surface>();
            var occluders = new List<RECT>();
            EnumWindows((h, l) =>
            {
                try
                {
                    if (!IsWindowVisible(h) || IsIconic(h) || IsCloaked(h)) return true;
                    long ex = GetWindowLongPtr(h, GWL_EXSTYLE).ToInt64();
                    if (!FrameRect(h, out RECT r) || r.Width <= 0 || r.Height <= 0) return true;
                    GetWindowThreadProcessId(h, out uint pid);
                    bool mine = pid == myPid;
                    bool clickThroughOverlay = (ex & WS_EX_LAYERED) != 0 && (ex & WS_EX_TRANSPARENT) != 0;
                    if (mine && (ex & WS_EX_TOOLWINDOW) != 0) return true; // our own cat / toys
                    if (clickThroughOverlay) return true;
                    string cls = ClassOf(h);
                    if (IgnoredClasses.Contains(cls)) { if (cls.StartsWith("Shell_")) occluders.Add(r); return true; }

                    bool candidate = (ex & WS_EX_TOOLWINDOW) == 0
                                     && (GetWindow(h, GW_OWNER) == IntPtr.Zero || (ex & WS_EX_APPWINDOW) != 0)
                                     && GetWindowTextLength(h) > 0
                                     && !IsZoomed(h)
                                     && r.Width >= minWidth && r.Height >= 60;
                    if (candidate)
                    {
                        int si = ScreenAt(r.Left + r.Width / 2.0, r.Top + 1);
                        if (si < 0) si = ScreenAt(Math.Max(r.Left, 0) + 5, r.Top + 1);
                        if (si >= 0 && r.Top - headroom >= Bounds[si].Top && r.Top < Work[si].Bottom - 40)
                        {
                            var segs = new List<(double, double)> { (r.Left, r.Right) };
                            foreach (var o in occluders)
                            {
                                if (o.Bottom <= r.Top - headroom || o.Top > r.Top + 2) continue;
                                segs = Subtract(segs, o.Left, o.Right);
                                if (segs.Count == 0) break;
                            }
                            foreach (var s in segs)
                                if (s.Item2 - s.Item1 >= minWidth * 0.6)
                                    tops.Add(new Surface { Hwnd = h, Screen = si, Y = r.Top, X1 = s.Item1, X2 = s.Item2 });
                        }
                    }
                    occluders.Add(r);
                }
                catch { }
                return true;
            }, IntPtr.Zero);
            Tops = tops;
        }

        static List<(double, double)> Subtract(List<(double, double)> segs, double a, double b)
        {
            var res = new List<(double, double)>();
            foreach (var (l, r) in segs)
            {
                if (b <= l || a >= r) { res.Add((l, r)); continue; }
                if (a > l) res.Add((l, a));
                if (b < r) res.Add((b, r));
            }
            return res;
        }

        public static bool IsFullscreenAppActive()
        {
            try
            {
                IntPtr h = GetForegroundWindow();
                if (h == IntPtr.Zero) return false;
                GetWindowThreadProcessId(h, out uint pid);
                if (pid == myPid) return false;
                string cls = ClassOf(h);
                if (cls == "Progman" || cls == "WorkerW" || cls.StartsWith("Shell_")) return false;
                if (!GetWindowRect(h, out RECT r)) return false;
                var b = Screen.FromHandle(h).Bounds;
                return r.Left <= b.Left && r.Top <= b.Top && r.Right >= b.Right && r.Bottom >= b.Bottom;
            }
            catch { return false; }
        }
    }

    /// <summary>Simple platformer physics: gravity, walls (screen edges), one-way platforms (window tops / taskbar).</summary>
    internal sealed class Body
    {
        public double X, Y, VX, VY;
        public Surface Surf;                  // null while airborne
        public double HalfW = 30, Height = 60, Gravity = 2400;
        public double LastImpact;
        public bool InAir => Surf == null;
        IntPtr ignoreHwnd;
        int lastL, lastT;

        public void Launch(double vx, double vy, bool ignoreCurrentWindow = false)
        {
            ignoreHwnd = ignoreCurrentWindow && Surf != null && !Surf.IsGround ? Surf.Hwnd : IntPtr.Zero;
            Surf = null; VX = vx; VY = vy;
        }

        public void Drop() { Surf = null; ignoreHwnd = IntPtr.Zero; }

        void LandOn(Surface s)
        {
            LastImpact = VY;
            VY = 0;
            Y = s.Y;
            ignoreHwnd = IntPtr.Zero;
            if (s.IsGround) { Surf = s; return; }
            Surf = s.Clone();
            if (World.LiveTop(s.Hwnd, out var r)) { lastL = r.Left; lastT = r.Top; Surf.X1 = r.Left; Surf.X2 = r.Right; }
            else { lastL = (int)s.X1; lastT = (int)s.Y; }
        }

        public void PlaceOnGround(double x)
        {
            X = x;
            var g = World.GroundBelow(x, -1e9) ?? World.Grounds[0];
            VX = VY = 0;
            LandOn(g);
        }

        /// <summary>Integrates one physics step while airborne. Returns true when it landed.</summary>
        public bool StepAir(double dt, double bounce = 0.35)
        {
            double prevY = Y;
            VY = Math.Min(VY + Gravity * dt, 4000);
            double nx = X + VX * dt;
            if (VX != 0)
            {
                double edge = nx + Math.Sign(VX) * HalfW;
                double py = Y - Height * 0.5;
                if (!World.Inside(edge, py) && !World.Inside(edge, Y - 2))
                {
                    VX = -VX * bounce; nx = X;
                    if (!World.Inside(X, py) && !World.Inside(X, Y - 2))
                    {   // got pushed outside every screen (e.g. thrown hard): pull back in
                        var b = World.Bounds[World.NearestScreen(X, py)];
                        nx = Math.Max(b.Left + HalfW, Math.Min(b.Right - HalfW, X));
                    }
                }
            }
            X = nx;
            double ny = Y + VY * dt;

            int si = World.ScreenAt(X, Y - Height * 0.5);
            if (si < 0) si = World.NearestScreen(X, Y - Height * 0.5);
            double ceiling = World.Bounds[si].Top + Height;
            if (ny < ceiling && VY < 0)
            {
                // only a ceiling if there's no screen stacked above
                if (!World.Inside(X, World.Bounds[si].Top - 4)) { ny = ceiling; VY = 0; }
            }

            if (VY >= 0)
            {
                Surface best = null; double bestY = double.MaxValue;
                foreach (var t in World.Tops)
                {
                    if (t.Hwnd == ignoreHwnd) continue;
                    if (X >= t.X1 && X <= t.X2 && prevY <= t.Y + 0.5 && ny >= t.Y && t.Y < bestY) { best = t; bestY = t.Y; }
                }
                var g = World.GroundBelow(X, prevY);
                if (g != null && ny >= g.Y && g.Y < bestY) { best = g; bestY = g.Y; }
                if (best != null) { LandOn(best); return true; }
            }
            Y = ny;
            return false;
        }

        /// <summary>Keeps a standing body attached to its surface (rides along with moving windows). Returns false if it lost its footing.</summary>
        public bool UpdateSurface()
        {
            if (Surf == null) return false;
            if (Surf.IsGround)
            {
                var g = World.GroundNear(X, Y);
                if (g == null || g.Y > Y + 6) { Drop(); return false; }
                Y = g.Y; Surf = g;
                return true;
            }
            if (!World.LiveTop(Surf.Hwnd, out var r)) { Drop(); return false; }
            X += r.Left - lastL;
            lastL = r.Left; lastT = r.Top;
            Y = r.Top; Surf.Y = r.Top; Surf.X1 = r.Left; Surf.X2 = r.Right;
            int si = World.ScreenAt(X, Y - 2);
            if (X < r.Left - 2 || X > r.Right + 2 || si < 0 || Y - Height < World.Bounds[si].Top) { Drop(); return false; }
            return true;
        }

        /// <summary>Walks horizontally. Returns true if blocked by a wall (screen edge).</summary>
        public bool MoveGround(double nx)
        {
            if (Surf == null) { X = nx; return false; }
            if (Surf.IsGround)
            {
                double dir = Math.Sign(nx - X);
                if (dir != 0 && !World.Inside(nx + dir * HalfW, Y - 10)) return true;
            }
            X = nx;
            return false;
        }

        /// <summary>Where a standing body can walk to on its current surface.</summary>
        public (double, double) Span(double margin)
        {
            if (Surf == null) return (X, X);
            double l, r;
            if (Surf.IsGround) { (l, r) = World.GroundSpan(Surf); l += HalfW; r -= HalfW; }
            else { l = Surf.X1 + margin; r = Surf.X2 - margin; }
            if (l > r) { double m = (l + r) / 2; l = r = m; }
            return (l, r);
        }
    }
}
