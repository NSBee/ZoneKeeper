using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace ZoneKeeper
{
    // Shown once, the first time ZoneKeeper runs: a card in front of the dimmed desktop. The first card leads to the zone editor, which shows the tips itself.
    public class Welcome
    {
        readonly List<Shade> shades; public readonly Float Card; public readonly Float Corner; public readonly Pointer Arrow;
        readonly Beat fade;

        // skip: the button in the corner, or null for none. icon: where the tray icon is, to point at.
        public Welcome(Float card, Action skip, RECT? icon = null, List<MonitorInfo> monitors = null)
        {
            var mons = monitors ?? Wnd.Monitors(); var main = Lead(mons); Card = card; shades = mons.Select(m => new Shade(m.Work)).ToList();
            RECT w = main.Work; card.Owner = shades[mons.IndexOf(main)]; card.Location = new Point(w.Left + (w.Width - card.Width) / 2, w.Top + (w.Height - card.Height) / 2);
            if (skip != null)
            {
                var b = new Btn { Text = "Skip intro", Dock = DockStyle.Fill }; b.Click += delegate { skip(); };
                Corner = new Float("Skip intro", 104, 36) { Owner = card.Owner, Escape = skip, Other = card, Quiet = true }; Corner.Controls.Add(b); Theme.Apply(Corner); Corner.BackColor = Theme.Field;
                Corner.Location = new Point(w.Right - Corner.Width - Theme.U(24), w.Bottom - Corner.Height - Theme.U(24)); card.Escape = skip; card.Other = Corner;
            }
            if (icon != null) Arrow = Pointer.To(icon.Value, main);
            fade = new Beat(shades[0], () => { double t = fade.Clock.Elapsed.TotalSeconds / .2; Dim(t); if (t >= 1) fade.Stop(); });
        }

        public static MonitorInfo Lead(List<MonitorInfo> mons) { return mons.FirstOrDefault(m => m.Main) ?? mons[0]; }
        void Dim(double t) { foreach (var s in shades) s.Opacity = ZoneEditor.Behind * Math.Min(1, t); }

        public void Show()
        {
            Card.Show();   // before the rest: Windows gives the keyboard to the first window of a program that was just started. It is seen once it is drawn
            foreach (var s in shades) s.Show();
            if (Layered.Smooth) fade.Start(); else Dim(1);
            if (Corner != null) Corner.Show();
            if (Arrow != null) Arrow.Play();
        }
        public void Focus() { Card.Activate(); }
        public void Close()
        {
            fade.Stop(); if (Arrow != null) Arrow.Dispose();
            foreach (var f in new[] { Corner, Card }) if (f != null) f.Finish();
            foreach (var s in shades) s.Dispose();
        }

        // Dims one monitor. The mouse does nothing on it, and it never takes the keyboard.
        class Shade : Form
        {
            readonly RECT at;
            public Shade(RECT work) { at = work; AutoScaleMode = AutoScaleMode.None; FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; StartPosition = FormStartPosition.Manual; Text = "ZoneKeeper welcome"; Opacity = 0; BackColor = Theme.Back; Location = new Point(work.Left, work.Top); }
            protected override bool ShowWithoutActivation { get { return true; } }
            protected override CreateParams CreateParams { get { var p = base.CreateParams; p.ExStyle |= 0x08000000 | 0x80 | 8; return p; } }   // on top, but not with TopMost: that would take the keyboard away from the card
            protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Native.SetWindowPos(Handle, IntPtr.Zero, at.Left, at.Top, at.Width, at.Height, 0x14); }
            protected override void OnShown(EventArgs e) { base.OnShown(e); Native.SetWindowPos(Handle, IntPtr.Zero, at.Left, at.Top, at.Width, at.Height, 0x14); }
        }
    }

    // A small window without a title bar that floats in front of everything. Windows rounds it and gives it a shadow.
    public class Float : Form
    {
        protected static int U(double size) { return Theme.U(size); }
        public Action Escape = delegate { };   // Escape, or Alt+F4
        public Float Other;                   // where Tab goes on to
        public bool Quiet; protected override bool ShowWithoutActivation { get { return Quiet; } }   // Quiet: leaves the keyboard where it is
        protected override CreateParams CreateParams { get { var p = base.CreateParams; p.ExStyle |= 8; return p; } }   // on top; see Shade
        bool over; public bool Ready { get; private set; }

        public Float(string title, int width, int height)
        {
            AutoScaleMode = AutoScaleMode.None; FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; StartPosition = FormStartPosition.Manual; Text = title; Icon = Glyph.Icon; Font = Theme.Letter(11);
            DoubleBuffered = true; ClientSize = new Size(U(width), U(height));
        }
        void Cloak(bool on) { int v = on ? 1 : 0; Native.DwmSetWindowAttribute(Handle, 13, ref v, 4); }
        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e); int round = 2, line = ColorTranslator.ToWin32(Theme.Line);
            Native.DwmSetWindowAttribute(Handle, 33, ref round, 4); Native.DwmSetWindowAttribute(Handle, 34, ref line, 4); if (!Ready) Cloak(true);
        }
        protected override void OnShown(EventArgs e)
        {
            Native.SendMessage(Handle, 0x0127, (IntPtr)0x10001, IntPtr.Zero);   // no frame around the selected button until the Tab key is used here
            Native.RedrawWindow(Handle, IntPtr.Zero, IntPtr.Zero, 0x181); for (int i = 0; i < 3; i++) Native.DwmFlush();
            Ready = true; Reveal(); base.OnShown(e);
        }
        protected virtual void Reveal() { Cloak(false); }
        // Windows does not make a window smaller than a title bar needs, not even one without a title bar, unless told to.
        protected override void WndProc(ref Message m) { base.WndProc(ref m); if (m.Msg == 0x0024) { Marshal.WriteInt32(m.LParam, 24, 1); Marshal.WriteInt32(m.LParam, 28, 1); } }
        public void Finish() { over = true; Close(); Dispose(); }
        protected override void OnFormClosing(FormClosingEventArgs e) { base.OnFormClosing(e); if (!over && e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; BeginInvoke(Escape); } }
        protected override bool ProcessDialogKey(Keys k) { if (k != Keys.Escape) return base.ProcessDialogKey(k); BeginInvoke(Escape); return true; }
        protected override bool ProcessTabKey(bool forward) { if (SelectNextControl(ActiveControl, forward, true, true, Other == null)) return true; if (Other == null) return false; Other.Activate(); return Other.SelectNextControl(null, forward, true, true, true); }
        protected override void OnPaint(PaintEventArgs e) { base.OnPaint(e); if (!Config.CanRound) using (var p = new Pen(Theme.Line)) e.Graphics.DrawRectangle(p, 0, 0, Width - 1, Height - 1); }

        protected Label Words(string text, double points, bool bold, bool quiet, double x, double y, double w, double h, ContentAlignment align)
        {
            var l = new Label { Text = text, Font = Theme.Letter(points, bold), Tag = quiet ? "dim" : null, UseMnemonic = false, TextAlign = align, Bounds = new Rectangle(U(x), U(y), U(w), U(h)) };
            Controls.Add(l); return l;
        }
        protected Btn Key(string text, bool main, double x, double y, double w, double h, Action click)
        {
            var b = new Btn { Text = text, Primary = main, Bounds = new Rectangle(U(x), U(y), U(w), U(h)) }; b.Click += delegate { click(); };
            Controls.Add(b); if (main) { AcceptButton = b; ActiveControl = b; } return b;
        }
    }

    public class FirstCard : Float
    {
        public FirstCard(Action start) : base("Welcome to ZoneKeeper", 480, 460)
        {
            Controls.Add(new Scene { Bounds = new Rectangle(U(60), U(32), U(360), U(216)) });
            Words(Text, 18.5, true, false, 0, 268, 480, 36, ContentAlignment.MiddleCenter);
            Words("Give each app its own place on\nyour screen. It only takes a minute.", 12, false, true, 0, 308, 480, 54, ContentAlignment.TopCenter);
            Key("Set up my zones", true, 155, 384, 170, 42, start); Theme.Apply(this);
        }
    }

    public class LastCard : Float
    {
        const int Top1 = 84, Row = 76, Lines = 5;
        readonly Icon icon = Glyph.Load(new Size(U(40), U(40)));
        readonly Label told; public readonly KeyBtn Shortcut; public readonly Switch SignIn = new Switch("Start ZoneKeeper when I sign in") { Checked = true }, Open = new Switch("Open my apps when ZoneKeeper starts") { Checked = true };

        // others: PowerToys FancyZones runs, which also reacts to Shift + drag. done: true to go on to Settings
        public LastCard(bool any, string hotkey, bool others, Action<bool> recording, Action<bool> done) : base("ZoneKeeper is ready", 580, 550)
        {
            Words(any ? "Your apps are in their zones" : "Your zones are ready", 18.5, true, false, 0, 28, 580, 38, ContentAlignment.MiddleCenter);
            Shortcut = new KeyBtn("Shortcut that snaps apps to zones") { Recording = recording, Shortcut = hotkey, Font = Theme.Letter(11, true) }; const string Idle = "Click the keys to choose your own shortcut"; told = Line(0, "Bring your apps back to their zones", Idle, Shortcut);
            Shortcut.Told = s => told.Text = s ?? Idle; Shortcut.Changed += delegate { told.Text = "You can change it again in Settings"; };
            Line(1, "Put any window in a zone", others ? "Switch off PowerToys FancyZones first" : "Hold Shift while you drag the window", new Chip { Text = "Shift + drag" });
            Line(2, "ZoneKeeper is in your system tray", "Open it at any time from the tray icon", null);
            Line(3, SignIn.AccessibleName, "It runs quietly in the background", SignIn); Line(4, Open.AccessibleName, "One at a time, each in its own zone", Open);
            Key("Open settings", false, 153, 486, 132, 36, () => done(true)); Key("Done", true, 295, 486, 132, 36, () => done(false)); Theme.Apply(this);
        }

        // Everything on the left has its middle on one line.
        Label Line(int n, string title, string hint, Control left)
        {
            int y = Top1 + n * Row;
            if (left != null) { if (!(left is Switch)) left.Size = new Size(U(156), U(40)); left.Location = new Point(U(32) + (U(156) - left.Width) / 2, U(y) + (U(Row) - left.Height) / 2); Controls.Add(left); }
            var t = Words(title, 11, false, false, 205, y + 16, 345, 22, ContentAlignment.MiddleLeft); var on = left as Switch; if (on != null) t.Click += delegate { on.Checked = !on.Checked; };
            return Words(hint, 10, false, true, 205, y + 38, 345, 20, ContentAlignment.MiddleLeft);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e); using (var p = new Pen(Theme.Line)) for (int i = 0; i <= Lines; i++) e.Graphics.DrawLine(p, U(32), U(Top1 + i * Row), Width - U(32), U(Top1 + i * Row));
            int side = U(40); e.Graphics.DrawIcon(icon, new Rectangle(U(32) + (U(156) - side) / 2, U(Top1 + 2 * Row) + (U(Row) - side) / 2, side, side));
        }
        protected override void Dispose(bool disposing) { if (disposing) Native.DestroyIcon(icon.Handle); base.Dispose(disposing); }

        // Keys that can only be read, so without the look of a button.
        class Chip : Label
        {
            public Chip() { Font = Theme.Letter(11, true); }
            protected override void OnPaint(PaintEventArgs e) { Theme.Round(e.Graphics, ClientRectangle, Height / 5f, Theme.Card, Theme.Line); TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle, Theme.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter); }
        }
    }

    // Four apps lie over each other, settle into their zones and turn into the four windows of the icon.
    public class Scene : Control
    {
        const double Go = 1.2, Shine = 2.75, Rest = 3.75, Back = 6.3, Home = 6.75, Loop = 7.75;   // seconds
        static readonly double[][] Messy = { new double[] { 30, 20, 132, 86 }, new double[] { 54, 92, 140, 104 }, new double[] { 134, 32, 172, 112 }, new double[] { 212, 100, 124, 96 } };
        static readonly double[][] Tidy = { new[] { 24, 24, 151, 63.2 }, new[] { 24, 97.2, 151, 94.8 }, new[] { 185, 24, 151, 94.8 }, new[] { 185, 128.8, 151, 63.2 } };   // as in tests\IconMaker.cs
        static readonly PointF Near = new PointF(40.8f, -13.2f), Distant = new PointF(319.2f, 229.2f);   // the light in the icon goes from here to there

        readonly Beat beat; Bitmap ground, layer; Graphics on; double at, moved, front, gone;
        public Scene() { SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true); TabStop = false; AccessibleRole = AccessibleRole.Graphic; AccessibleName = "Four apps move into their zones"; beat = new Beat(this, () => At = beat.Clock.Elapsed.TotalSeconds % Loop); At = Layered.Smooth ? 0 : 2.6; }

        // A moment in the loop. Draws only when something looks different from before.
        public double At
        {
            get { return at; }
            set
            {
                at = value; double m = at < Home ? Settle(at - Go) : 1 - Ease((at - Home) / (Loop - Home)), f = -.25 + 1.5 * Ease((at - Shine) / (Rest - Shine)), g = 1 - Ease((at - Back) / .55);
                if (m == moved && f == front && g == gone) return;
                moved = m; front = f; gone = g; Invalidate(); if (IsHandleCreated) Update();
            }
        }
        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); if (Layered.Smooth) beat.Start(); }
        protected override void Dispose(bool disposing) { beat.Stop(); Forget(); base.Dispose(disposing); }
        void Forget() { if (on != null) on.Dispose(); if (layer != null) layer.Dispose(); if (ground != null) ground.Dispose(); on = null; layer = ground = null; }

        // A spring that goes a touch too far and settles; and a move that starts and ends gently.
        static double Settle(double t) { const double z = .82, w = 9.5; double d = w * Math.Sqrt(1 - z * z); return t <= 0 ? 0 : t > 1.4 ? 1 : 1 - Math.Exp(-z * w * t) * (Math.Cos(d * t) + z / Math.Sqrt(1 - z * z) * Math.Sin(d * t)); }
        static double Ease(double x) { x = Math.Min(1, Math.Max(0, x)); return x * x * x * (x * (6 * x - 15) + 10); }
        static Color Rgb(int c, int a = 255) { return Color.FromArgb(a, c >> 16, c >> 8 & 255, c & 255); }

        protected override void OnPaint(PaintEventArgs e)
        {
            float k = Width / 360f;
            if (ground == null || ground.Size != Size) { Forget(); Prepare(k); }
            on.CompositingMode = CompositingMode.SourceCopy; on.DrawImageUnscaled(ground, 0, 0); on.CompositingMode = CompositingMode.SourceOver;
            Theme.Smoothly(on, () => { foreach (int i in new[] { 1, 0, 2, 3 }) Draw(on, i, k); });
            on.Flush(FlushIntention.Sync); e.Graphics.DrawImageUnscaled(layer, 0, 0);
        }

        void Prepare(float k)
        {
            ground = new Bitmap(Width, Height, PixelFormat.Format32bppPArgb); layer = new Bitmap(Width, Height, PixelFormat.Format32bppPArgb); on = Graphics.FromImage(layer);
            using (var g = Graphics.FromImage(ground))
            {
                g.Clear(Theme.Card);
                Theme.Smoothly(g, () =>
                {
                    g.ScaleTransform(k, k);
                    using (var p = Theme.Shape(new RectangleF(1, 1, 358, 214), 30)) using (var y = new LinearGradientBrush(new PointF(40, -40), new PointF(320, 256), Rgb(0xFFE234), Rgb(0xFFBD1C))) g.FillPath(y, p);
                    using (var p = Theme.Shape(new RectangleF(1.75f, 1.75f, 356.5f, 212.5f), 29.3f)) using (var line = new Pen(Rgb(0xE89000, 140), 1.5f)) g.DrawPath(line, p);
                });
            }
        }

        void Draw(Graphics g, int i, float k)
        {
            var v = Enumerable.Range(0, 4).Select(n => Messy[i][n] + (Tidy[i][n] - Messy[i][n]) * moved).ToArray();
            var r = new RectangleF((float)v[0] * k, (float)v[1] * k, (float)v[2] * k, (float)v[3] * k); float round = 6 * k, room = (float)(8 - 4 * moved) * k; const int Steps = 7;
            var all = g.Save(); g.SetClip(RectangleF.Inflate(r, -round, -round), CombineMode.Exclude);   // under the window it is not seen
            for (int s = 0; s < Steps; s++)
            {
                float by = room * (1 - s / (float)Steps); var soft = RectangleF.Inflate(r, by, by); soft.Offset(0, room * .45f);
                using (var p = Theme.Shape(soft, round + by)) using (var b = new SolidBrush(Rgb(0x3C2300, 13))) g.FillPath(b, p);
            }
            g.Restore(all); bool dark = at > Shine && gone > 0;
            using (var shape = Theme.Shape(r, round))
            {
                if (!dark || front < 1.25 || gone < 1)   // the app itself; then what was around it comes back over its edges, which leaves smooth ones, also between two pixels
                {
                    var outer = Rectangle.Intersect(new Rectangle((int)r.X - 1, (int)r.Y - 1, (int)r.Width + 4, (int)r.Height + 4), new Rectangle(Point.Empty, layer.Size));
                    using (var around = new TextureBrush(layer, WrapMode.Clamp, outer)) using (var edge = (GraphicsPath)shape.Clone())
                    {
                        all = g.Save(); g.SetClip(outer); g.ScaleTransform(k, k); new Action<float, float, float, float>[] { Music, Chat, Browser, Documents }[i]((float)v[0], (float)v[1], (float)v[2], (float)v[3]); g.Restore(all);
                        around.TranslateTransform(outer.X, outer.Y); edge.AddRectangle(outer); g.FillPath(around, edge);
                    }
                }
                if (dark) using (var b = Light(k, p => { double a = gone * Math.Min(1, Math.Max(0, (front - p) / .25)); return Shade(p, (int)(255 * a)); })) g.FillPath(b, shape);
                if (dark && at < Rest) using (var b = Light(k, p => Rgb(0xFFFFFF, (int)(190 * Math.Max(0, 1 - Math.Abs(front - .1 - p) / .16))))) g.FillPath(b, shape);
            }
            using (var p = Theme.Shape(RectangleF.Inflate(r, -.5f, -.5f), round - .5f)) using (var line = new Pen(Rgb(0xFFFFFF, dark ? (int)(50 * gone) : 25))) g.DrawPath(line, p);
        }
        // The glass of the icon: one shade across all four windows.
        static Color Shade(double t, int a)
        {
            int[][] c = { new[] { 107, 110, 120 }, new[] { 65, 67, 75 }, new[] { 33, 35, 41 } }; int n = t < .5 ? 0 : 1; double f = t * 2 - n;
            return Color.FromArgb(a, (int)(c[n][0] + (c[n + 1][0] - c[n][0]) * f), (int)(c[n][1] + (c[n + 1][1] - c[n][1]) * f), (int)(c[n][2] + (c[n + 1][2] - c[n][2]) * f));
        }
        static Brush Light(float k, Func<double, Color> color)
        {
            const int Stops = 24; var b = new LinearGradientBrush(new PointF(Near.X * k, Near.Y * k), new PointF(Distant.X * k, Distant.Y * k), Color.Black, Color.Black);
            b.InterpolationColors = new ColorBlend { Positions = Enumerable.Range(0, Stops + 1).Select(n => n / (float)Stops).ToArray(), Colors = Enumerable.Range(0, Stops + 1).Select(n => color(n / (double)Stops)).ToArray() };
            return b;
        }

        // The apps look familiar by their colors and layout; there are no logos or names of others in here.
        void Box(double x, double y, double w, double h, int c, double q = 0, int a = 255)
        {
            if (w <= 0 || h <= 0) return; var r = new RectangleF((float)x, (float)y, (float)w, (float)h);
            using (var b = new SolidBrush(Rgb(c, a))) { if (q <= 0) on.FillRectangle(b, r); else using (var p = Theme.Shape(r, (float)q)) on.FillPath(b, p); }
        }
        void Dot(double x, double y, double r, int c) { using (var b = new SolidBrush(Rgb(c))) on.FillEllipse(b, (float)(x - r), (float)(y - r), (float)(2 * r), (float)(2 * r)); }
        void Caption(float x, float y, float w, int c)   // minimize, maximize, close
        {
            float a = x + w - 25, m = y + 5.5f; using (var p = new Pen(Rgb(c), .9f)) { on.DrawLine(p, a, m, a + 4, m); on.DrawRectangle(p, a + 8.5f, m - 2, 4, 4); on.DrawLine(p, a + 17, m - 2, a + 21, m + 2); on.DrawLine(p, a + 21, m - 2, a + 17, m + 2); }
        }

        void Music(float x, float y, float w, float h)
        {
            int[] c = { 0x1ED760, 0x7A5CFF, 0xFF6B57, 0x2FA8C9 };
            Box(x - 2, y - 2, w + 4, h + 4, 0x17181A); Box(x - 2, y + 11, 32, h, 0x0C0D0E); for (int i = 0; i < 7; i++) Box(x + 6, y + 18 + i * 8, i % 3 != 0 ? 16 : 19, 2.5, i == 1 ? 0x1ED760 : 0x4A4D52, 1);
            for (int k = 0; k < 2; k++) for (int i = 0; i < 4; i++) Box(x + 36 + i * 33, y + 17 + k * 33, 27, 27, c[(i + k * 3) % 4], 3);
            Box(x - 2, y + h - 15, w + 4, 18, 0x232528); Dot(x + w / 2, y + h - 9.5, 3.6, 0xFFFFFF); Box(x + w * .24, y + h - 3.6, w * .52, 1.5, 0x55585E); Box(x + w * .24, y + h - 3.6, w * .23, 1.5, 0x1ED760); Caption(x, y, w, 0xB8BBC0);
        }
        void Chat(float x, float y, float w, float h)
        {
            int[] rooms = { 0x5865F2, 0xFF7A59, 0x3BA55D, 0x8A8F98, 0x5B5F68 }, people = { 0x5865F2, 0xF0B232, 0xEB459E, 0x3BA55D };
            Box(x - 2, y - 2, w + 4, h + 4, 0x36383F); Box(x - 2, y - 2, w + 4, 13, 0x222327); Box(x - 2, y + 11, 19, h, 0x222327); Box(x + 17, y + 11, 34, h, 0x2C2E33); for (int i = 0; i < 5; i++) Dot(x + 8.5, y + 20 + i * 14, 4.7, rooms[i]);
            Box(x + 20, y + 32, 28, 8.5, 0x454850, 2); for (int i = 0; i < 8; i++) Box(x + 24, y + 17 + i * 9, i % 2 != 0 ? 16 : 20, 2.5, i == 2 ? 0xFFFFFF : 0x777B84, 1);
            for (int i = 0; i < 4; i++) { double t = y + 22 + i * 18; Dot(x + 60, t, 4.7, people[i]); Box(x + 68, t - 4, 20 + i % 2 * 7, 2.6, people[i], 1); Box(x + 68, t + 1, Math.Min(w - 76, 46 + i * 13 % 30), 2.6, 0xA9ADB5, 1); }
            Box(x + 55, y + h - 13, w - 60, 9, 0x464950, 3); Caption(x, y, w, 0xB5B9C0);
        }
        void Browser(float x, float y, float w, float h)
        {
            Box(x - 2, y - 2, w + 4, h + 4, 0xFFFFFF); Box(x - 2, y - 2, w + 4, 14, 0xCFD9E8); Box(x + 5, y + 3, 42, 10, 0xFFFFFF, 3); Dot(x + 11, y + 7.5, 2.2, 0x2F7DF6); Box(x + 16, y + 6.5, 22, 2, 0x8D97A6, 1); Dot(x + 56, y + 7, 1.6, 0x8D97A6);
            Dot(x + 8, y + 18.5, 1.8, 0x8D97A6); Dot(x + 15, y + 18.5, 1.8, 0x8D97A6); Box(x + 22, y + 14.5, w - 32, 8, 0xE9EEF5, 4); Box(x + 28, y + 17.5, 38, 2, 0x9AA4B3, 1);
            var top = new RectangleF(x + 8, y + 28, w - 16, h * .34f); using (var p = Theme.Shape(top, 3)) using (var b = new LinearGradientBrush(RectangleF.Inflate(top, 1, 1), Rgb(0x26B7D9), Rgb(0x2F6DF2), 30f)) on.FillPath(b, p);
            Box(x + 15, y + 35, w * .34, 4, 0xFFFFFF, 2); Box(x + 15, y + 43, w * .24, 2.5, 0xFFFFFF, 1, 180);
            double t = y + 34 + h * .34, z = (w - 28) / 3; int[] c = { 0xFFD9C7, 0xD5EFDF, 0xDCDCFF }; for (int i = 0; i < 3; i++) { Box(x + 8 + i * (z + 6), t, z, h * .22, c[i], 3); Box(x + 8 + i * (z + 6), t + h * .22 + 4, z * .8, 2.5, 0xA7AFBB, 1); }
            Caption(x, y, w, 0x5C6675);
        }
        void Documents(float x, float y, float w, float h)
        {
            double[] lines = { .8, .76, .8, .5, .8, .72, .8, .78, .4 }; double p = Math.Min(w - 24, 96), a = x + (w - p) / 2;
            Box(x - 2, y - 2, w + 4, h + 4, 0xE4E8EE); Box(x - 2, y - 2, w + 4, 14, 0x2459B8); Box(x + 6, y + 4.5, 34, 2.6, 0xFFFFFF, 1, 217); Box(x - 2, y + 12, w + 4, 10, 0xF7F9FB); for (int i = 0; i < 6; i++) Box(x + 7 + i * 11, y + 15, 6, 4, i == 1 ? 0x2459B8 : 0xA9B4C4, 1);
            Box(a, y + 27, p, h, 0xFFFFFF); Box(a + 9, y + 34, p * .44, 4, 0x2459B8, 1); for (int i = 0; i < 9; i++) Box(a + 9, y + 43 + i * 6.2, p * lines[i], 2.2, 0xB3BBC7, 1);
            Caption(x, y, w, 0xFFFFFF);
        }
    }

    // A moving arrow with a few words, pointing at the tray icon (or at the arrow in the taskbar that it is hidden behind).
    public class Pointer : Layered
    {
        const string Says = "ZoneKeeper is here";
        readonly bool up; readonly int w, h, tip, left, top; readonly Font font = new Font("Segoe UI Semibold", 11); readonly int[] row;

        // shortcut: only for a taskbar at the bottom or top. At the side, or hidden, the text on the card has to do.
        public static Pointer To(RECT icon, MonitorInfo m)
        {
            int x = (icon.Left + icon.Right) / 2, y = (icon.Top + icon.Bottom) / 2; bool below = icon.Top >= m.Work.Bottom, above = icon.Bottom <= m.Work.Top;
            return m.Full.Contains(x, y) && (below || above) ? new Pointer(x, below ? icon.Top : icon.Bottom, above, m.Full) : null;
        }
        Pointer(int x, int y, bool up, RECT full)
        {
            this.up = up; Text = "ZoneKeeper arrow"; w = Theme.Wide(Says, font) + Px(32); h = Px(104); left = Math.Max(full.Left + Px(8), Math.Min(full.Right - w - Px(8), x - w / 2)); tip = x - left; top = up ? y + Px(4) : y - h - Px(4); row = new int[w];
        }
        static int Px(double v) { return (int)Math.Round(v * S); }
        public Rectangle Place { get { return new Rectangle(left, top, w, h); } }
        public void Play() { if (!Canvas(w, h)) return; Render(0); Raise((IntPtr)(-1)); if (Smooth) Animate(); }
        protected override void Frame() { Render(Clock.Elapsed.TotalSeconds); }

        public void Render(double t)
        {
            float bob = (float)(4.5 * (1 - Math.Cos(2 * Math.PI * t / 1.3)) * S), s = (float)S, label = 36 * s;
            using (var b = new Bitmap(w, h, PixelFormat.Format32bppPArgb))
            {
                using (var g = Graphics.FromImage(b))
                {
                    var r = new RectangleF(0, up ? h - label : 0, w, label); Theme.Round(g, r, 8 * s, Theme.Card, Theme.Line); g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                    using (var ink = new SolidBrush(Theme.Text)) using (var f = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap }) g.DrawString(Says, font, ink, r, f);
                    float end = up ? 4 * s + bob : h - 4 * s - bob, d = up ? 1 : -1;
                    Theme.Smoothly(g, () =>
                    {
                        using (var y = new LinearGradientBrush(new PointF(0, end + d * 46 * s), new PointF(0, end - d * 4 * s), Theme.Bright, Theme.Deep) { WrapMode = WrapMode.TileFlipXY }) using (var p = new Pen(y, 6 * s) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                        { g.DrawLine(p, tip, end + d * 42 * s, tip, end + d * 2 * s); g.DrawLines(p, new[] { new PointF(tip - 12 * s, end + d * 14 * s), new PointF(tip, end + d * 2 * s), new PointF(tip + 12 * s, end + d * 14 * s) }); }
                    });
                }
                var data = b.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
                for (int y = 0; y < h; y++) { Marshal.Copy(IntPtr.Add(data.Scan0, y * data.Stride), row, 0, w); Put(row, 0, 0, y, w); }
                b.UnlockBits(data);
            }
            Present(left, top, w, h, 1);
        }
        protected override void Dispose(bool disposing) { if (disposing) font.Dispose(); base.Dispose(disposing); }
    }
}
