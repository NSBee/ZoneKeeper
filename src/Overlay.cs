using System;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

namespace ZoneKeeper
{
    // Calls frame once per screen refresh, on the thread of the window it belongs to. The thread only waits for the screen.
    public class Beat
    {
        readonly Control ui; readonly Action frame; int run, pending;
        public readonly Stopwatch Clock = new Stopwatch();
        public bool Running { get; private set; }
        public Beat(Control ui, Action frame) { this.ui = ui; this.frame = frame; }
        public void Start()
        {
            if (Running) return;
            Running = true; int mine = ++run; Clock.Restart();
            Action once = () => { Interlocked.Exchange(ref pending, 0); if (Running && mine == run) frame(); };
            new Thread(() =>
            {
                while (Volatile.Read(ref run) == mine)
                {
                    if (Native.DwmFlush() != 0) Thread.Sleep(15);
                    if (Interlocked.CompareExchange(ref pending, 1, 0) != 0) continue;   // the last frame is still being drawn
                    try { ui.BeginInvoke(once); } catch (InvalidOperationException) { return; }   // closed meanwhile
                }
            }) { IsBackground = true, Priority = ThreadPriority.AboveNormal }.Start();
        }
        public void Stop() { Running = false; Interlocked.Increment(ref run); Interlocked.Exchange(ref pending, 0); }
    }

    // A click-through window made of pixels with their own transparency, animated in step with the screen.
    public abstract class Layered : Form
    {
        IntPtr dc, dib, old, bits;
        int cw, ch; readonly Beat beat;
        protected Stopwatch Clock { get { return beat.Clock; } }
        protected static readonly double S = ScreenScale();   // sizes are written for 96 dpi

        protected Layered()
        {
            FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; StartPosition = FormStartPosition.Manual; AutoScaleMode = AutoScaleMode.None;
            beat = new Beat(this, () => Frame()); var force = Handle;
        }
        protected override bool ShowWithoutActivation { get { return true; } }
        // no-activate, layered, tool window, click-through
        protected override CreateParams CreateParams { get { var p = base.CreateParams; p.ExStyle |= 0x08000000 | 0x80000 | 0x80 | 0x20; return p; } }

        static double ScreenScale() { using (var g = Graphics.FromHwnd(IntPtr.Zero)) return g.DpiX / 96.0; }

        // Off when the user has switched off animation effects in Windows.
        public static bool Smooth { get { int on = 1; return !Native.SystemParametersInfo(0x1042, 0, ref on, 0) || on != 0; } }

        protected bool Canvas(int w, int h)
        {
            if (dib != IntPtr.Zero && w == cw && h == ch) return true;
            Release();
            var info = new BITMAPINFO { biSize = 40, biWidth = w, biHeight = -h, biPlanes = 1, biBitCount = 32 };
            dc = Native.CreateCompatibleDC(IntPtr.Zero);
            dib = Native.CreateDIBSection(dc, ref info, 0, out bits, IntPtr.Zero, 0);
            if (dib == IntPtr.Zero) { Release(); return false; }
            old = Native.SelectObject(dc, dib); cw = w; ch = h;
            return true;
        }

        protected void Release()   // a full zone is about 20 MB, so it is not kept between uses
        {
            if (old != IntPtr.Zero) Native.SelectObject(dc, old);
            if (dib != IntPtr.Zero) Native.DeleteObject(dib);
            if (dc != IntPtr.Zero) Native.DeleteDC(dc);
            dc = dib = old = bits = IntPtr.Zero; cw = ch = 0;
        }

        protected void Put(int[] row, int from, int x, int y, int count) { if (count > 0) Marshal.Copy(row, from, IntPtr.Add(bits, (y * cw + x) * 4), count); }

        protected void Present(int x, int y, int w, int h, double alpha)
        {
            var pos = new POINT { X = x, Y = y }; var size = new POINT { X = w, Y = h }; var zero = new POINT();
            var blend = new BLENDFUNCTION { Alpha = (byte)Math.Round(255 * Math.Max(0, Math.Min(1, alpha))), Format = 1 };
            Native.UpdateLayeredWindow(Handle, IntPtr.Zero, ref pos, ref size, dc, ref zero, 0, ref blend, 2);
        }

        // after: the window to sit behind, or -1 for on top of everything.
        protected void Raise(IntPtr after) { if (!Visible) Show(); Native.SetWindowPos(Handle, after, 0, 0, 0, 0, 0x13); }

        protected abstract void Frame();
        protected bool Running { get { return beat.Running; } }
        protected void Animate() { beat.Start(); }
        protected void Rest() { beat.Stop(); }

        protected override void Dispose(bool disposing) { Rest(); Release(); base.Dispose(disposing); }

        protected static int Pixel(double a, Color c) { int v = (int)(255 * Math.Max(0, Math.Min(1, a)) + .5); return v << 24 | c.R * v / 255 << 16 | c.G * v / 255 << 8 | c.B * v / 255; }
        protected static double Bell(double d, double width) { return Math.Exp(-(d * d) / (width * width)); }
        protected static double Step(double a, double b, double v) { v = Math.Max(0, Math.Min(1, (v - a) / (b - a))); return v * v * (3 - 2 * v); }
        // Rounded windows: how much of a pixel lies inside the corner, measured from the corner of the zone.
        protected static readonly double Radius = 8 * S;
        protected static double Inside(double x, double y) { return x < Radius && y < Radius ? Radius - Math.Sqrt((Radius - x) * (Radius - x) + (Radius - y) * (Radius - y)) : Math.Min(x, y); }
        protected static double Bend(double x, double y) { return Math.Max(0, Math.Min(1, Inside(x, y) + .5)); }
        protected static double Out(double t) { return 1 - Math.Pow(1 - t, 3); }
    }

    // Shows which zone a dragged window will go into. Fades in, and glides from one zone to the next.
    public class Overlay : Layered
    {
        public static readonly string[] Styles = { "soft", "glow", "marks" }, Titles = { "Soft pane", "Inner glow", "Corner marks" };
        const double FadeMs = 130, GlideMs = 45;
        RECT area; double x, y, w, h, alpha;   // where it is going, and where it is now
        string style; int opacity, band, roomW, roomH; bool round; Color color; int[][] corner; int[] row;
        bool leaving; double last;

        public static Color WindowsAccent()
        {
            object v = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\DWM", "AccentColor", null);
            return v is int ? Color.FromArgb((int)v & 0xFF, ((int)v >> 8) & 0xFF, ((int)v >> 16) & 0xFF) : Color.FromArgb(0, 120, 215);
        }

        public static Color ColorOf(Config c) { return c.HighlightColor.Length == 0 ? WindowsAccent() : ColorTranslator.FromHtml(c.HighlightColor); }

        public void ShowZone(RECT zone, Config look, IntPtr after)
        {
            bool same = look.DragStyle == style && look.HighlightOpacity == opacity && ColorOf(look) == color && look.RoundCorners == round;
            if (Visible && !leaving && same && zone.Same(area)) return;
            if (!same) { style = look.DragStyle; opacity = look.HighlightOpacity; color = ColorOf(look); round = look.RoundCorners; Corner(); }
            bool fresh = !Visible, smooth = Smooth;
            area = zone; leaving = false;
            if (fresh || !smooth) { x = zone.Left; y = zone.Top; w = zone.Width; h = zone.Height; }
            if (fresh) alpha = 0;
            if (!smooth) alpha = 1;
            roomW = Math.Max((int)Math.Ceiling(w), zone.Width); roomH = Math.Max((int)Math.Ceiling(h), zone.Height);   // one picture for the whole glide
            Draw();
            if (fresh) Raise(after);
            if (smooth) { if (!Running) last = 0; Animate(); }
        }

        public void HideZone()
        {
            if (!Visible || leaving) return;
            if (Smooth) { leaving = true; if (!Running) last = 0; Animate(); } else Gone();
        }
        void Gone() { Rest(); Hide(); Release(); leaving = false; }

        protected override void Frame()
        {
            double now = Clock.Elapsed.TotalMilliseconds, dt = Math.Min(50, now - last); last = now;
            if (leaving) { alpha -= dt / FadeMs; if (alpha <= 0) Gone(); else Present((int)x, (int)y, (int)w, (int)h, alpha); return; }
            alpha = Math.Min(1, alpha + dt / FadeMs);
            double k = 1 - Math.Exp(-dt / GlideMs), far = Math.Abs(area.Left - x) + Math.Abs(area.Top - y) + Math.Abs(area.Width - w) + Math.Abs(area.Height - h);
            if (far < 1)
            {
                bool moved = far > 0;
                x = area.Left; y = area.Top; w = area.Width; h = area.Height;
                if (moved) Draw(); else Present(area.Left, area.Top, area.Width, area.Height, alpha);
                if (alpha >= 1) Rest();
                return;
            }
            x += (area.Left - x) * k; y += (area.Top - y) * k; w += (area.Width - w) * k; h += (area.Height - h) * k;
            Draw();
        }

        // All four corners are the same picture mirrored, and everything between them is flat, so only one corner is worked out.
        void Corner()
        {
            band = (int)((style == "glow" ? 90 : 60) * S);
            double fill = opacity / 100.0, inset = 7 * S, bend = round ? 9 * S : 0, alone = Math.Max(0, 1 - fill / .3);   // alone: with little or no fill, the line has to be seen by itself
            corner = new int[band][];
            for (int j = 0; j < band; j++)
            {
                corner[j] = new int[band];
                for (int i = 0; i < band; i++)
                {
                    double px = i + .5, py = j + .5, a;
                    if (style == "glow") { double gx = Glow(px), gy = Glow(py); a = (1 - (1 - fill * .35) * (1 - gx) * (1 - gy)) * (round ? Bend(px, py) : 1); }
                    else
                    {
                        double ex = inset + bend - px, ey = inset + bend - py;
                        double outside = ex > 0 && ey > 0 ? (bend > 0 ? Math.Sqrt(ex * ex + ey * ey) : Math.Max(ex, ey)) - bend : Math.Max(ex, ey) - bend;   // distance to the rounded edge
                        double inside = Math.Max(0, Math.Min(1, .5 - outside)), wide = style == "marks" ? 2.2 * S : S * (1 + .45 * alone);
                        double line = Math.Max(0, Math.Min(1, wide / 2 + .5 - Math.Abs(outside + wide / 2)));
                        if (style == "marks") a = Math.Max(inside * fill * .4, line * .9 * (1 - Step(26 * S, 34 * S, Math.Max(px, py) - inset)));
                        else a = inside * fill + line * (.5 + .4 * alone) * (1 - fill);
                    }
                    corner[j][i] = Pixel(a, color);
                }
            }
        }
        static double Glow(double d) { return (.3 * Math.Exp(-d / (4 * S)) + .22 * Math.Exp(-d / (20 * S))) * (1 - Step(60 * S, 88 * S, d)); }

        void Draw()
        {
            int wide = (int)w, high = (int)h, edge = Math.Min(band, Math.Min(wide, high) / 2);
            if (wide < 2 || high < 2 || !Canvas(roomW, roomH)) return;
            if (row == null || row.Length < wide) row = new int[wide];
            for (int j = 0; j < edge; j++)
            {
                Array.Copy(corner[j], row, edge);
                int flat = corner[j][band - 1];
                for (int i = edge; i < wide - edge; i++) row[i] = flat;
                for (int i = 0; i < edge; i++) row[wide - 1 - i] = corner[j][i];
                Put(row, 0, 0, j, wide); Put(row, 0, 0, high - 1 - j, wide);
                if (j == edge - 1) for (int y2 = edge; y2 < high - edge; y2++) Put(row, 0, 0, y2, wide);
            }
            Present((int)x, (int)y, wide, high, alpha);
        }
    }

    // A short light in the corner of a zone when a window lands in it.
    public class SnapLight : Layered
    {
        public static readonly string[] Styles = { "edge", "ripple", "glow", "glint", "lock" }, Titles = { "Edge light", "Ripple", "Corner glow", "Glint", "Lock in" };
        static readonly int[] Lasts = { 800, 900, 950, 750, 620 };
        const int Shades = 64;
        static readonly double[] noise = MakeNoise();   // hides the steps between nearly equal shades
        static readonly double Line = 2.4 * S;          // width of the bright line

        int style, w, h, px, py, frames, curve; bool left, top; double[] near, mask;   // near: distance to the edge inside the curve of a rounded corner
        double size, reach, power; double[] a1, a2;
        readonly double[] red = new double[Shades], green = new double[Shades], blue = new double[Shades];   // from the chosen color to white, 0..1

        static double[] MakeNoise() { var r = new Random(1); var n = new double[4096]; for (int i = 0; i < n.Length; i++) n[i] = r.NextDouble(); return n; }

        public void Play(RECT zone, Config look, IntPtr after)
        {
            var mons = Wnd.Monitors(); POINT mid = new POINT { X = (zone.Left + zone.Right) / 2, Y = (zone.Top + zone.Bottom) / 2 };
            var m = mons.Find(o => o.Full.Contains(mid.X, mid.Y));
            if (!look.SnapEffect || m == null || !Smooth) return;
            Rest();
            Prepare(zone, look, mid.X <= (m.Work.Left + m.Work.Right) / 2, Zones.LightAtTop(zone, m.Full, mons.ConvertAll(o => o.Full)));
            if (!PaintAt(0)) return;
            Raise(after); Animate();
        }

        public int Prepare(RECT zone, Config look, bool atLeft, bool atTop)
        {
            style = Math.Max(0, Array.IndexOf(Styles, look.SnapStyle)); left = atLeft; top = atTop; frames = 0;
            size = Math.Max(zone.Width, zone.Height); reach = size * look.SnapReach / 100; power = look.SnapBrightness / 70.0;
            double need = style == 1 ? reach * .72 * 1.15 + 14 * S : style == 4 ? reach * .42 + 75 * S : reach;
            w = Math.Min(zone.Width, (int)Math.Ceiling(need)); h = Math.Min(zone.Height, (int)Math.Ceiling(need));
            px = left ? zone.Left : zone.Right - w; py = top ? zone.Top : zone.Bottom - h;
            a1 = new double[w]; a2 = new double[h];
            curve = look.RoundCorners ? Math.Min((int)Math.Ceiling(Radius), Math.Min(w, h)) : 0; near = new double[curve * curve]; mask = new double[near.Length];
            for (int j = 0; j < curve; j++) for (int i = 0; i < curve; i++) { near[j * curve + i] = Inside(i + .5, j + .5) - .5; mask[j * curve + i] = Bend(i + .5, j + .5); }
            Color c = Overlay.ColorOf(look);
            for (int i = 0; i < Shades; i++) { double hot = i / (Shades - 1.0); red[i] = (c.R + (255 - c.R) * hot) / 255; green[i] = (c.G + (255 - c.G) * hot) / 255; blue[i] = (c.B + (255 - c.B) * hot) / 255; }
            return Lasts[style];
        }

        protected override void Frame()
        {
            double t = Clock.Elapsed.TotalMilliseconds / Lasts[style];
            if (t >= 1) { Rest(); Hide(); Release(); } else PaintAt(t);
        }

        // t runs from 0 to 1. Distances are measured from the lit corner, so the four corners share the same drawing.
        public bool PaintAt(double t)
        {
            if (frames++ == 0) Release();   // a new, empty picture
            if (w < 2 || h < 2 || !Canvas(w, h)) return false;
            if (style == 0) EdgeLight(t);
            else if (style == 1) Ripple(t);
            else if (style == 2) Glow(t);
            else if (style == 3) Glint(t);
            else LockIn(t);
            Present(px, py, w, h, 1);
            return true;
        }

        int Shade(double a, double hot, int i, int j)
        {
            if (i < curve && j < curve) a *= mask[j * curve + i];
            int k = (int)((hot + .14) * (Shades - 1)); if (k >= Shades) k = Shades - 1;
            return Ink(a, red[k], green[k], blue[k], i, j);
        }
        // The noise decides between two neighboring shades, for the colors as well as for the strength. Always rounding down makes the faint parts darker than what is behind them.
        int Ink(double a, double r, double g, double b, int i, int j)
        {
            double v = 255 * Math.Min(1, a * power), n = noise[(j & 63) << 6 | i & 63]; int all = (int)(v + n);
            return all <= 0 ? 0 : all << 24 | (int)(v * r + n) << 16 | (int)(v * g + n) << 8 | (int)(v * b + n);
        }
        // All processor cores share the rows, to keep up with fast screens. draw fills one row and tells how much of it, from the lit corner, there is to show.
        void Rows(int step, Func<int, int[], int> draw)
        {
            Parallel.For(0, (h + step - 1) / step, () => new int[w], (k, s, line) => { int j = k * step, count = draw(j, line); for (int n = j; n < Math.Min(h, j + step); n++) PutRow(line, n, count); return line; }, line => { });
        }
        // Ripple, glow and glint are wide and soft, so they are worked out in 2 x 2 blocks.
        void Blocks(Action<int, int[]> draw) { Rows(2, (j, line) => { Array.Clear(line, 0, w); draw(j, line); return w; }); }
        void Block(int[] line, int i, int pixel) { line[left ? i : w - 1 - i] = pixel; if (i + 1 < w) line[left ? i + 1 : w - 2 - i] = pixel; }
        int Edge(int i, int j) { return i < curve && j < curve ? Math.Max(0, (int)near[j * curve + i]) : Math.Min(i, j); }
        void PutRow(int[] line, int j, int count) { int from = left ? 0 : w - count; Put(line, from, from, top ? j : h - 1 - j, count); }

        void EdgeLight(double t)
        {
            double head = Out(t) * 1.15, life = 1 - Step(.5, 1, t);
            Func<double, double> along = q => q >= 1 ? 0 : life * (1 - Step(head - .22, head + .02, q)) * Math.Pow(1 - q, 1.5) * (.55 + .45 * Math.Exp(-Math.Max(0, head - q) * 1.7));
            for (int i = 0; i < w; i++) a1[i] = along(i / reach);
            for (int j = 0; j < h; j++) a2[j] = along(j / reach);
            Arms(0, .55, 24 * S, .6, .6);
        }

        void LockIn(double t)
        {
            double length = reach * .42, inset = (1 - Out(Math.Min(1, t / .42))) * 70 * S, hit = Bell(t - .42, .13), life = Step(0, .14, t) * (1 - Step(.5, 1, t));
            Func<double, double> along = d => life * (1 - Step(.45, 1, (d - inset) / length)) * Step(-Line * 1.5, 0, d - inset);
            for (int i = 0; i < w; i++) a1[i] = along(i);
            for (int j = 0; j < h; j++) a2[j] = along(j);
            Arms(inset, .42 * hit, 22 * S, 0, .25 + .4 * hit);
        }

        // Two lines meeting in the corner, each with a soft halo. a1 and a2 hold the brightness along them.
        void Arms(double inset, double halo, double width, double taper, double hot)
        {
            int deep = Math.Min(Math.Min(w, h), (int)(135 * S));
            var core = new double[deep]; var fall = new double[w];
            for (int d = 0; d < deep; d++) core[d] = Bell(d - inset, Line);
            for (int i = 0; i < w; i++) fall[i] = -1 / (width * Math.Max(.1, 1 - taper * i / reach) + 1);
            Rows(1, (j, line) =>
            {
                int count = j < deep ? w : deep; double cj = j < deep ? core[j] : 0, aj = a2[j], side = aj * halo;
                double shrink = aj == 0 ? 0 : Math.Exp(-1 / (width * Math.Max(.1, 1 - taper * j / reach) + 1));
                for (int i = 0; i < count; i++)
                {
                    double cx = a1[i] * cj, cy = i < deep ? aj * core[i] : 0, hx = j < deep && a1[i] > 0 ? a1[i] * halo * Math.Exp(j * fall[i]) : 0, hy = i < deep ? side : 0;
                    if (i < curve && j < curve) { cx = Math.Max(a1[i], aj) * Bell(near[j * curve + i] - inset, Line); cy = 0; }   // the line follows the curve
                    side *= shrink;
                    double a = 1 - (1 - cx) * (1 - cy) * (1 - hx) * (1 - hy);
                    line[left ? i : w - 1 - i] = a < .002 ? 0 : Shade(a, hot * Math.Max(cx, cy), i, j);
                }
                return count;
            });
        }

        void Ripple(double t)
        {
            double full = reach * .72, r = Out(t) * full, wide = 12 * S + .1 * r, life = Math.Pow(1 - t, 1.5), from = Math.Max(0, r - 2.6 * wide), to = r + wide * .75;
            var ring = new double[(int)((to - from) * 2) + 3]; var hot = new double[ring.Length];
            for (int n = 0; n < ring.Length; n++) { double d = from + n / 2.0 - r, sharp = Bell(d, wide * .28); ring[n] = .7 * life * (d > 0 ? sharp : .75 * Bell(d, wide) + .25 * sharp); hot[n] = .35 * life * Bell(d, wide * .25); }
            for (int i = 0; i < w; i++) a1[i] = .28 + .72 * Math.Exp(-i / (.22 * full));   // brightest near the edges of the zone
            Blocks((j, line) =>
            {
                if (j < to)
                {
                    int i = j < from ? (int)Math.Sqrt(from * from - (double)j * j) & ~1 : 0, end = Math.Min(w, (int)Math.Sqrt(to * to - (double)j * j) + 1);
                    for (; i < end; i += 2)
                    {
                        int n = (int)((Math.Sqrt((double)i * i + (double)j * j) - from) * 2 + .5); if (n < 0 || n >= ring.Length) continue;
                        double near = a1[Math.Min(i, j)]; Block(line, i, Shade(ring[n] * near, hot[n] * near, i, j));
                    }
                }
            });
        }

        // Opens up from the corner and keeps moving outward while it fades: at the end the middle goes first, so it leaves instead of being pulled back.
        void Glow(double t)
        {
            double open = 1 - Math.Pow(1 - t, 2.5), life = Step(-.03, .17, t) * (1 - Step(.3, 1, t)), leave = .5 * Step(.45, 1, t);
            var close = Hill(reach * (.05 + .17 * open)); var wide = Hill(reach * (.12 + .32 * open)); var hole = Hill(reach * (.03 + .3 * open)); var core = Hill(reach * (.03 + .05 * open)); var edge = new double[close.Length];
            for (int n = 0; n < edge.Length; n++) edge[n] = 1 + .8 * Bell(n, Line);
            Blocks((j, line) =>
            {
                double c1 = .5 * life * close[j] * edge[j], c2 = .44 * life * wide[j] * edge[j], c3 = leave * hole[j], c4 = .4 * (1 - open) * core[j];   // white-hot only at the start
                for (int i = 0; i < w; i += 2)
                {
                    double a = c1 * close[i] + c2 * wide[i]; if (a < .0001) break;
                    Block(line, i, Shade(a * edge[i] * (1 - c3 * hole[i]), c4 * core[i], i, j));
                }
            });
        }
        // A round hill is one hill along the width times the same one along the height.
        double[] Hill(double width) { var r = new double[Math.Max(w, h)]; for (int n = 0; n < r.Length; n++) r[n] = Bell(n, width); return r; }

        void Glint(double t)
        {
            const int Fine = 8192;
            double move = t < .5 ? 2 * t * t : 1 - Math.Pow(2 - 2 * t, 2) / 2, pos = (-.15 + 1.1 * move) * reach, life = Math.Sin(Math.PI * t), from = pos - .21 * reach, to = pos + .215 * reach;   // beyond this it is too faint to see
            var band = new double[(int)(to - from) + 3]; var shade = new int[band.Length]; var fall = new double[Fine + 1]; var edge = new double[Math.Max(w, h)];
            for (int n = 0; n < band.Length; n++)
            {
                double q = from + n - pos, broad = .22 * Bell(q, .11 * reach), thin = .22 * Bell(q - .17 * reach, .02 * reach + 1);
                band[n] = life * (broad + thin); shade[n] = (int)((.1 + .3 * thin / (broad + thin + 1e-9)) * (Shades - 1));   // the chosen color; only the thin line shines a little lighter
            }
            for (int n = 0; n <= Fine; n++) fall[n] = 1 - Step(.25, 1, Math.Sqrt((double)n / Fine));   // by the square of the distance, which needs no root for every pixel
            double most = reach * reach, scale = Fine / most;
            for (int n = 0; n < edge.Length; n++) edge[n] = 1 + 2.6 * Bell(n, Line);
            Blocks((j, line) =>
            {
                int i = Math.Max(0, (int)((from - j * .57) / .82)) & ~1, end = Math.Min(w, (int)((to - j * .57) / .82) + 1);
                for (; i < end; i += 2)
                {
                    int n = (int)(i * .82 + j * .57 - from); double far = (double)i * i + (double)j * j; if (far >= most) break;
                    if (n < 0 || n >= band.Length) continue;
                    double a = band[n] * fall[(int)(far * scale)] * edge[Edge(i, j)]; if (i < curve && j < curve) a *= mask[j * curve + i];
                    int k = shade[n]; Block(line, i, Ink(a, red[k], green[k], blue[k], i, j));
                }
            });
        }
    }
}
