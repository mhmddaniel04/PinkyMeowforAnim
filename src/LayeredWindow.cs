using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using static PinkKitty.Native;

namespace PinkKitty
{
    /// <summary>
    /// A borderless, always-on-top, per-pixel-alpha window that never takes focus.
    /// Fully transparent pixels let mouse clicks fall through to whatever is underneath,
    /// so only the cat itself is "solid".
    /// </summary>
    internal sealed class LayeredWindow : NativeWindow, IDisposable
    {
        public int W { get; private set; }
        public int H { get; private set; }
        public int X { get; private set; }
        public int Y { get; private set; }
        public bool Visible { get; private set; }
        public Bitmap Canvas { get; private set; }
        public event Action<int> Mouse;
        public Cursor HoverCursor = Cursors.Hand;

        IntPtr memDC, hBmp, oldBmp, bits;
        bool ghost;

        public LayeredWindow(int w, int h, string title)
        {
            var cp = new CreateParams
            {
                Caption = title,
                X = -32000, Y = -32000, Width = w, Height = h,
                Style = WS_POPUP,
                ExStyle = WS_EX_LAYERED | WS_EX_TOOLWINDOW | WS_EX_TOPMOST | WS_EX_NOACTIVATE,
                ClassStyle = CS_DBLCLKS,
            };
            CreateHandle(cp);
            memDC = CreateCompatibleDC(IntPtr.Zero);
            Allocate(w, h);
        }

        void Allocate(int w, int h)
        {
            W = Math.Max(1, w); H = Math.Max(1, h);
            var bi = new BITMAPINFOHEADER
            {
                biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
                biWidth = W, biHeight = -H, biPlanes = 1, biBitCount = 32, biCompression = 0,
            };
            hBmp = CreateDIBSection(memDC, ref bi, 0, out bits, IntPtr.Zero, 0);
            var prev = SelectObject(memDC, hBmp);
            if (oldBmp == IntPtr.Zero) oldBmp = prev;
            Canvas = new Bitmap(W, H, W * 4, PixelFormat.Format32bppPArgb, bits);
        }

        void Free()
        {
            Canvas?.Dispose(); Canvas = null;
            if (oldBmp != IntPtr.Zero) SelectObject(memDC, oldBmp);
            if (hBmp != IntPtr.Zero) DeleteObject(hBmp);
            hBmp = IntPtr.Zero; bits = IntPtr.Zero;
        }

        public void Resize(int w, int h)
        {
            if (w == W && h == H) return;
            Free();
            Allocate(w, h);
        }

        public Graphics BeginDraw()
        {
            var g = Graphics.FromImage(Canvas);
            g.Clear(Color.Transparent);
            return g;
        }

        /// <summary>Pushes the canvas to the screen at (x, y).</summary>
        public void Present(int x, int y)
        {
            X = x; Y = y;
            GdiFlush();
            IntPtr screen = GetDC(IntPtr.Zero);
            var dst = new POINT(X, Y); var size = new SIZE(W, H); var src = new POINT(0, 0);
            var blend = new BLENDFUNCTION { BlendOp = 0, BlendFlags = 0, SourceConstantAlpha = 255, AlphaFormat = 1 };
            UpdateLayeredWindow(Handle, screen, ref dst, ref size, memDC, ref src, 0, ref blend, ULW_ALPHA);
            ReleaseDC(IntPtr.Zero, screen);
        }

        public void MoveTo(int x, int y)
        {
            if (x == X && y == Y) return;
            X = x; Y = y;
            SetWindowPos(Handle, IntPtr.Zero, x, y, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_NOOWNERZORDER);
        }

        public void Show()
        {
            if (Visible) return;
            ShowWindow(Handle, SW_SHOWNOACTIVATE);
            Visible = true;
            BringToTop();
        }

        public void Hide()
        {
            if (!Visible) return;
            ShowWindow(Handle, SW_HIDE);
            Visible = false;
        }

        public void BringToTop()
        {
            SetWindowPos(Handle, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
        }

        /// <summary>Ghost mode: every click passes straight through the window.</summary>
        public void SetGhost(bool on)
        {
            if (on == ghost) return;
            ghost = on;
            long ex = GetWindowLongPtr(Handle, GWL_EXSTYLE).ToInt64();
            ex = on ? (ex | WS_EX_TRANSPARENT) : (ex & ~(long)WS_EX_TRANSPARENT);
            SetWindowLongPtr(Handle, GWL_EXSTYLE, new IntPtr(ex));
        }

        /// <summary>Alpha of the pixel under a screen point (0 = transparent / outside).</summary>
        public byte AlphaAt(int sx, int sy)
        {
            if (!Visible || bits == IntPtr.Zero) return 0;
            int x = sx - X, y = sy - Y;
            if (x < 0 || y < 0 || x >= W || y >= H) return 0;
            return Marshal.ReadByte(bits, (y * W + x) * 4 + 3);
        }

        protected override void WndProc(ref Message m)
        {
            switch (m.Msg)
            {
                case WM_MOUSEACTIVATE:
                    m.Result = (IntPtr)MA_NOACTIVATE; // never steal focus from the user's work
                    return;
                case WM_SETCURSOR:
                    SetCursor(HoverCursor.Handle);
                    m.Result = (IntPtr)1;
                    return;
                case WM_LBUTTONDOWN:
                case WM_LBUTTONUP:
                case WM_LBUTTONDBLCLK:
                case WM_RBUTTONUP:
                case WM_MOUSEMOVE:
                case WM_CAPTURECHANGED:
                    try { Mouse?.Invoke(m.Msg); } catch (Exception ex) { Log.Error(ex); }
                    break;
            }
            base.WndProc(ref m);
        }

        public void Dispose()
        {
            Free();
            if (memDC != IntPtr.Zero) { DeleteDC(memDC); memDC = IntPtr.Zero; }
            if (Handle != IntPtr.Zero) DestroyHandle();
        }
    }
}
