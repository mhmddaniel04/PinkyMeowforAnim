using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;

namespace PinkKitty
{
    internal enum AnimId { Idle, Walk, Run, SitDown, Sit, Groom, LieDown, Sleep, Jump, Play, Stretch }

    internal sealed class AnimDef
    {
        public string Key; public int Row, Frames; public double Fps; public bool Loop;
        public AnimDef(string key, int row, int frames, double fps, bool loop) { Key = key; Row = row; Frames = frames; Fps = fps; Loop = loop; }
    }

    /// <summary>
    /// Cuts the sprite sheet into individual frames. The cat and its painted ground shadow are
    /// separated (shadow pixels are the faint, low-alpha ones) so the shadow can be hidden while
    /// the cat is really airborne (jumping between windows, being carried, falling).
    /// </summary>
    internal sealed class Sprites : IDisposable
    {
        public const int FW = 128, FH = 116, GroundY = 110;

        public static readonly AnimDef[] Defs =
        {
            new AnimDef("idle",     0, 16, 10, true),
            new AnimDef("walk",     1, 12, 12, true),
            new AnimDef("run",      2, 12, 18, true),
            new AnimDef("sit_down", 3,  8, 12, false),
            new AnimDef("sit",      4, 16,  8, true),
            new AnimDef("groom",    5, 16,  8, true),
            new AnimDef("lie_down", 6,  8,  8, false),
            new AnimDef("sleep",    7, 16,  6, true),
            new AnimDef("jump",     8, 14, 14, false),
            new AnimDef("play",     9, 14,  8, true),
            new AnimDef("stretch", 10, 16,  8, true),
        };

        public readonly Bitmap[][] Cat;
        public readonly Bitmap[][] Shadow;
        /// <summary>Pixels between the lowest opaque cat pixel and the ground line (how far the art is "lifted").</summary>
        public readonly int[][] Lift;

        public static Stream OpenResource(string name) => Assembly.GetExecutingAssembly().GetManifestResourceStream(name);

        public Sprites()
        {
            using var stream = OpenResource("PinkKitty.spritesheet.png");
            using var src = new Bitmap(stream);
            int w = src.Width, h = src.Height;
            byte[] buf;
            int stride;
            using (var sheet = new Bitmap(w, h, PixelFormat.Format32bppArgb))
            {
                using (var g = Graphics.FromImage(sheet))
                {
                    g.CompositingMode = System.Drawing.Drawing2D.CompositingMode.SourceCopy;
                    g.DrawImage(src, new Rectangle(0, 0, w, h), 0, 0, w, h, GraphicsUnit.Pixel);
                }
                var data = sheet.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                stride = data.Stride;
                buf = new byte[stride * h];
                Marshal.Copy(data.Scan0, buf, 0, buf.Length);
                sheet.UnlockBits(data);
            }

            int n = Defs.Length;
            Cat = new Bitmap[n][]; Shadow = new Bitmap[n][]; Lift = new int[n][];
            var cat = new byte[FW * FH * 4];
            var sh = new byte[FW * FH * 4];
            for (int a = 0; a < n; a++)
            {
                var d = Defs[a];
                Cat[a] = new Bitmap[d.Frames]; Shadow[a] = new Bitmap[d.Frames]; Lift[a] = new int[d.Frames];
                for (int f = 0; f < d.Frames; f++)
                {
                    Array.Clear(cat); Array.Clear(sh);
                    int ox = f * FW, oy = d.Row * FH, bottom = 0; bool anyShadow = false;
                    for (int y = 0; y < FH; y++)
                    {
                        int sy = oy + y; if (sy >= h) break;
                        for (int x = 0; x < FW; x++)
                        {
                            int sx = ox + x; if (sx >= w) break;
                            int si = sy * stride + sx * 4;
                            byte A = buf[si + 3];
                            if (A == 0) continue;
                            int di = (y * FW + x) * 4;
                            byte[] dst = A >= 64 ? cat : sh;
                            dst[di] = (byte)(buf[si] * A / 255);
                            dst[di + 1] = (byte)(buf[si + 1] * A / 255);
                            dst[di + 2] = (byte)(buf[si + 2] * A / 255);
                            dst[di + 3] = A;
                            if (A >= 64) { if (y + 1 > bottom && y < 112) bottom = y + 1; }
                            else anyShadow = true;
                        }
                    }
                    Cat[a][f] = ToBitmap(cat);
                    Shadow[a][f] = anyShadow ? ToBitmap(sh) : null;
                    Lift[a][f] = Math.Max(0, (GroundY + 1) - bottom);
                }
            }
        }

        static Bitmap ToBitmap(byte[] px)
        {
            var bmp = new Bitmap(FW, FH, PixelFormat.Format32bppPArgb);
            var data = bmp.LockBits(new Rectangle(0, 0, FW, FH), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
            for (int y = 0; y < FH; y++)
                Marshal.Copy(px, y * FW * 4, data.Scan0 + y * data.Stride, FW * 4);
            bmp.UnlockBits(data);
            return bmp;
        }

        public void Dispose()
        {
            foreach (var arr in Cat) foreach (var b in arr) b?.Dispose();
            foreach (var arr in Shadow) foreach (var b in arr) b?.Dispose();
        }
    }
}
