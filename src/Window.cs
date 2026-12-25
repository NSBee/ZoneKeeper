using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace ZoneKeeper
{
    // A Windows window of one fixed size (minimising, shadow, rounded corners) that draws its own title bar, so that it is one piece in every theme.
    public class Window : Form
    {
        protected static int U(double size) { return Theme.U(size); }
        protected static int CapH { get { return U(42); } } protected static int Pad { get { return U(24); } }   // Pad: everything in the window starts and ends this far from its sides
        readonly bool main; readonly Size design; readonly List<CapBtn> caption = new List<CapBtn>();
        Icon small; double scale = Theme.Scale; Dictionary<Control, SizeF> sizes; Dictionary<Control, float> fonts;
        protected virtual int DragH { get { return CapH; } }      // the part at the top that moves the window
        public Rectangle Home { get; set; }   // opens in the middle of this; empty = the monitor with the mouse

        // main: has the app icon and can be minimised
        protected Window(string title, int width, int height, bool main)
        {
            this.main = main; design = new Size(width, height); small = Glyph.Load(new Size(U(20), U(20)));
            AutoScaleMode = AutoScaleMode.None; Text = title; Icon = Glyph.Icon; Font = Theme.Letter(11); DoubleBuffered = true; ResizeRedraw = true;
            FormBorderStyle = FormBorderStyle.FixedSingle; MaximizeBox = false; MinimizeBox = main; SizeGripStyle = SizeGripStyle.Hide;   // Windows would draw a white grip in the corner
            StartPosition = FormStartPosition.Manual;
            var close = new CapBtn(CapBtn.Sign.Close); close.Click += delegate { Close(); }; caption.Add(close);
            if (main) { var min = new CapBtn(CapBtn.Sign.Minimize); min.Click += delegate { WindowState = FormWindowState.Minimized; }; caption.Add(min); }
            Controls.AddRange(caption.ToArray());
        }

        // Hidden, but still drawn by Windows. (Outside the monitors nothing is drawn: a window moved in from there starts out white.)
        public void Cloak(bool on) { int v = on ? 1 : 0; Native.DwmSetWindowAttribute(Handle, 13, ref v, 4); }
        public bool Ready { get; private set; }   // completely drawn and visible
        protected virtual void Reveal() { Cloak(false); }

        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Outline(); if (!Ready) Cloak(true); }
        protected void Outline() { int dark = Theme.Dark ? 1 : 0, line = ColorTranslator.ToWin32(Theme.Line); Native.DwmSetWindowAttribute(Handle, 20, ref dark, 4); Native.DwmSetWindowAttribute(Handle, 34, ref line, 4); }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            if (Home.IsEmpty) Home = Screen.FromPoint(MousePosition).WorkingArea;
            Fit(Home.Size);
            Location = new Point(Home.Left + (Home.Width - Width) / 2, Home.Top + (Home.Height - Height) / 2);
        }
        void Fit(Size most) { Size = new Size(Math.Min(U(design.Width) + Width - ClientSize.Width, most.Width), Math.Min(U(design.Height) + Height - ClientSize.Height, most.Height)); }

        // On a monitor with another scale: the same window, as if it had been made there. What was set in it stays. Sizes are kept as they were
        // designed, so moving back and forth does not add up rounding.
        void Rescale(double to, Point place)
        {
            var all = new List<Control>(); Action<Control> walk = null; walk = c => { foreach (Control k in c.Controls) { all.Add(k); walk(k); } }; walk(this);
            if (sizes == null)
            {
                sizes = all.ToDictionary(c => c, c => new SizeF((float)(c.Width / scale), (float)(c.Height / scale)));
                fonts = all.Where(c => !ReferenceEquals(c.Font, c.Parent.Font)).ToDictionary(c => c, c => (float)(c.Font.SizeInPoints / scale));
            }
            scale = Theme.Scale = to; small.Dispose(); small = Glyph.Load(new Size(U(20), U(20)));
            AtOnce(() =>
            {
                SuspendLayout(); Font = Theme.Letter(11);
                foreach (var f in fonts) f.Key.Font = new Font(f.Key.Font.FontFamily, (float)(f.Value * to), f.Key.Font.Style);
                foreach (var c in all) { SizeF was; if (sizes.TryGetValue(c, out was)) c.Size = new Size((int)Math.Round(was.Width * to), (int)Math.Round(was.Height * to)); }
                Location = place; Fit(Screen.FromPoint(new Point(place.X + Width / 2, place.Y + U(20))).WorkingArea.Size); ResumeLayout(true);
                foreach (var c in all) c.PerformLayout();
                PerformLayout();
            });
        }

        // Holds drawing back during a big change and then draws everything at once, so that nothing half drawn is ever seen.
        protected void AtOnce(Action change)
        {
            bool shown = IsHandleCreated && Visible;
            if (shown) Native.SendMessage(Handle, 0x000B, IntPtr.Zero, IntPtr.Zero);
            change();
            if (shown) { Native.SendMessage(Handle, 0x000B, (IntPtr)1, IntPtr.Zero); Native.RedrawWindow(Handle, IntPtr.Zero, IntPtr.Zero, 0x181); }
        }

        protected override void OnShown(EventArgs e)
        {
            Native.SendMessage(Handle, 0x0127, (IntPtr)0x10001, IntPtr.Zero);   // no frame around the selected control until the Tab key is used here
            Native.RedrawWindow(Handle, IntPtr.Zero, IntPtr.Zero, 0x181); for (int i = 0; i < 3; i++) Native.DwmFlush();   // Windows takes over what was drawn a frame or two later
            Ready = true; Reveal();
            base.OnShown(e);
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            // The cross ends on the same line as the cards below it, not its button, which is only seen when the mouse is over it.
            int size = U(32), x = ClientSize.Width - Pad + size / 2 - CapBtn.Reach; foreach (var b in caption) { x -= size; b.SetBounds(x, (CapH - U(4) - size) / 2, size, size); x -= U(6); }
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            int x = Pad, side = U(20); if (main) { e.Graphics.DrawIcon(small, new Rectangle(x, (CapH - U(4) - side) / 2, side, side)); x += side + U(10); }
            using (var f = Theme.Letter(10)) TextRenderer.DrawText(e.Graphics, Text, f, new Rectangle(x, 0, ClientSize.Width / 2, CapH - U(4)), Theme.Dim, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }

        // After a restore the toolkit sets the size again and adds the height of the title bar it thinks is there. Windows has already put it back right.
        bool settling;
        protected override void SetBoundsCore(int x, int y, int width, int height, BoundsSpecified specified) { if (!settling) base.SetBoundsCore(x, y, width, height, specified); }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x02E0 && main)   // now on a monitor with another scale
            {
                double to = ((long)m.WParam & 0xFFFF) / 96.0; var at = (RECT)Marshal.PtrToStructure(m.LParam, typeof(RECT));
                if (Math.Abs(to - scale) > .005) Rescale(to, new Point(at.Left, at.Top));
                m.Result = IntPtr.Zero; return;
            }
            if (m.Msg == 0x0127 && ((long)m.WParam & 0xFFFF) == 3 && Ready) return;   // new controls ask to show that frame again when the keyboard was used last, for typing too
            if (m.Msg == 0x0047) { settling = true; try { base.WndProc(ref m); } finally { settling = false; } return; }
            if (m.Msg == 0x0083 && m.WParam != IntPtr.Zero)   // keep the borders, but use the place of the title bar ourselves
            {
                var before = (RECT)Marshal.PtrToStructure(m.LParam, typeof(RECT)); base.WndProc(ref m);
                var r = (RECT)Marshal.PtrToStructure(m.LParam, typeof(RECT)); r.Top = before.Top;
                Marshal.StructureToPtr(r, m.LParam, false); m.Result = IntPtr.Zero; return;
            }
            base.WndProc(ref m);
            if (m.Msg != 0x0084 || (int)m.Result != 1) return;
            var p = PointToClient(new Point((short)((long)m.LParam & 0xFFFF), (short)((long)m.LParam >> 16 & 0xFFFF)));
            if (p.Y < DragH) m.Result = (IntPtr)2;
        }
    }

    // Minimize and close.
    public class CapBtn : Btn
    {
        public enum Sign { Close, Minimize }
        public static int Reach { get { return Theme.U(5); } }   // of the sign, from the middle
        readonly Sign sign;
        public CapBtn(Sign s) { sign = s; AccessibleName = s.ToString(); TabStop = false; Cursor = Cursors.Default; }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; bool red = Over && sign == Sign.Close;
            g.Clear(Parent.BackColor); if (Over) Theme.Solid(g, ClientRectangle, Theme.U(7), red ? Color.FromArgb(196, 43, 28) : Theme.Field);
            float r = Reach, x = Width / 2, y = Height / 2;
            using (var p = new Pen(red ? Color.White : Over ? Theme.Text : Theme.Dim, Math.Max(1, Theme.U(1))))
            {
                if (sign == Sign.Minimize) g.DrawLine(p, x - r, y, x + r, y);
                else { g.SmoothingMode = SmoothingMode.AntiAlias; g.DrawLine(p, x - r, y - r, x + r, y + r); g.DrawLine(p, x + r, y - r, x - r, y + r); }
            }
        }
    }

    // Cards and headings below each other.
    public class Stack : Panel
    {
        Control stretch;
        public Stack() { AutoScroll = true; }
        public void Add(Control c, bool fills = false) { Controls.Add(c); if (fills) stretch = c; }
        static int Need(Control c) { return c is Card ? ((Card)c).Need : c.Height; }
        int Total() { return Controls.Cast<Control>().Sum(c => Need(c) + After(c)) - After(Controls[Controls.Count - 1]); }
        bool close; int After(Control c) { return Theme.U(c is Card ? close ? 8 : 18 : close ? 1 : 6); }
        protected override void OnLayout(LayoutEventArgs e)
        {
            if (Controls.Count == 0) return;
            // On a small screen the rows move closer together first; scrolling is the last resort.
            var cards = Controls.OfType<Card>().ToList(); int rows = cards.Sum(c => c.Rows);
            foreach (var c in cards) c.Row = Card.Roomy; close = false;
            int over = Total() - Height;
            if (rows > 0 && over > 0) foreach (var c in cards) c.Row = Math.Max(Card.Tight, Card.Roomy - (over + rows - 1) / rows);
            close = Total() > Height;
            int total = Total(), spare = Math.Max(0, Height - total);
            AutoScrollMinSize = spare == 0 && total > Height ? new Size(0, total) : Size.Empty;
            base.OnLayout(e);
            int wide = ClientSize.Width - (total > Height ? Theme.U(8) : 0), x = (ClientSize.Width - wide) / 2, y = AutoScrollPosition.Y;
            if (total > Height) x = Math.Min(x, 0);
            foreach (Control c in Controls) { int h = Need(c) + (c == stretch ? spare : 0); c.SetBounds(Math.Max(0, x), y, wide, h); y += h + After(c); }
        }
        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Bars(); }
        public void Bars() { if (IsHandleCreated) Native.SetWindowTheme(Handle, Theme.Dark ? "DarkMode_Explorer" : "Explorer", null); }
    }

    // A rounded panel of rows: a title and a sentence on the left, one control on the right. Something larger can sit above the rows.
    public class Card : Panel
    {
        class Line { public Label Title, Hint; public Control Right; }
        public static int Roomy { get { return Theme.U(62); } } public static int Tight { get { return Theme.U(42); } } public static int Pad { get { return Theme.U(18); } }
        public int Row = Roomy; public int Rows { get { return lines.Count; } }
        readonly List<Line> lines = new List<Line>(); readonly Control above; readonly int least;
        public Card(Control above = null, int least = 0) { this.above = above; this.least = least; if (above != null) Controls.Add(above); DoubleBuffered = true; ResizeRedraw = true; }
        public int Need { get { return least + Row * lines.Count; } }

        // Returns the sentence, for controls that have something to say there for a moment.
        public Label Add(string title, string hint, Control right)
        {
            var l = new Line { Right = right, Title = new Label { Text = title, UseMnemonic = false, Font = Theme.Letter(11) } };
            Controls.Add(l.Title);
            if (hint != null) Controls.Add(l.Hint = new Label { Text = hint, Tag = "dim", UseMnemonic = false, AutoEllipsis = true, Font = Theme.Letter(10) });
            Controls.Add(right); lines.Add(l); return l.Hint;
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            int top = Height - Row * lines.Count, inset = Theme.U(16);
            if (above != null) above.SetBounds(inset, inset, Width - 2 * inset, Math.Max(1, top - 2 * inset));
            foreach (var l in lines)
            {
                l.Right.Location = new Point(Width - Pad - l.Right.Width, top + (Row - l.Right.Height) / 2);
                int wide = Math.Max(1, l.Right.Left - Pad - Theme.U(12)), a = l.Title.Font.Height + 1, b = l.Hint == null ? 0 : l.Hint.Font.Height + 1, y = top + (Row - a - b) / 2;
                l.Title.SetBounds(Pad - 3, y, wide, a); if (l.Hint != null) l.Hint.SetBounds(Pad - 3, y + a, wide, b);
                top += Row;
            }
        }
        protected override void OnPaintBackground(PaintEventArgs e)
        {
            e.Graphics.Clear(Parent.BackColor); Theme.Round(e.Graphics, ClientRectangle, Theme.U(8), Theme.Card, Theme.Line); e.Graphics.SmoothingMode = SmoothingMode.None;
            using (var p = new Pen(Theme.Line)) for (int i = above == null ? 1 : 0; i < lines.Count; i++) { int y = Height - Row * (lines.Count - i); e.Graphics.DrawLine(p, 1, y, Width - 2, y); }
        }
    }

    // The icon Windows shows for a program, also for Store apps.
    public static class Icons
    {
        [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IFactory { [PreserveSig] int GetImage(POINT size, int flags, out IntPtr bitmap); }
        [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)] static extern void SHCreateItemFromParsingName(string path, IntPtr context, ref Guid id, [MarshalAs(UnmanagedType.Interface)] out IFactory item);
        [StructLayout(LayoutKind.Sequential)] struct BITMAP { public int Type, Width, Height, Stride; public short Planes, Bits; public IntPtr Data; }
        [DllImport("gdi32.dll")] static extern int GetObject(IntPtr h, int size, out BITMAP b);
        static readonly Dictionary<string, Bitmap> known = new Dictionary<string, Bitmap>();

        // Null when the program is not there.
        public static Bitmap For(AppRule app)
        {
            Bitmap icon;
            if (app.Launch.Length == 0) return null;
            if (!known.TryGetValue(app.Launch, out icon)) known[app.Launch] = icon = Load(Program(app));
            return icon;
        }

        // The same, but not kept, and usable from another thread.
        public static Bitmap Fresh(AppRule app) { return app.Launch.Length == 0 ? null : Load(Program(app)); }

        // Discord and similar apps start through an updater without an icon; the program itself is in the newest app-... folder.
        static string Program(AppRule app)
        {
            if (!app.Launch.EndsWith("\\Update.exe", StringComparison.OrdinalIgnoreCase)) return app.Launch;
            try { return new DirectoryInfo(Path.GetDirectoryName(app.Launch)).GetDirectories("app-*").OrderByDescending(d => d.LastWriteTimeUtc).Select(d => Path.Combine(d.FullName, app.Exe)).FirstOrDefault(File.Exists) ?? app.Launch; }
            catch (IOException) { return app.Launch; } catch (UnauthorizedAccessException) { return app.Launch; }
        }

        static Bitmap Load(string path)
        {
            IntPtr h = IntPtr.Zero; IFactory item = null;
            try
            {
                var id = typeof(IFactory).GUID; SHCreateItemFromParsingName(path, IntPtr.Zero, ref id, out item);
                if (item.GetImage(new POINT { X = 96, Y = 96 }, 4, out h) != 0) return null;   // 4 = the icon, not a preview of the file
                BITMAP b; GetObject(h, Marshal.SizeOf(typeof(BITMAP)), out b); if (b.Bits != 32 || b.Data == IntPtr.Zero) return null;
                using (var raw = new Bitmap(b.Width, b.Height, b.Stride, System.Drawing.Imaging.PixelFormat.Format32bppPArgb, b.Data)) { var copy = new Bitmap(raw); copy.RotateFlip(RotateFlipType.RotateNoneFlipY); return copy; }
            }
            catch (Exception e) { if (e is OutOfMemoryException) throw; return null; }   // no such program, or no icon: the name is shown instead
            finally { if (h != IntPtr.Zero) Native.DeleteObject(h); if (item != null) Marshal.ReleaseComObject(item); }
        }
    }

    // The monitors as they are arranged, with the zones and apps of one preset. Small zones show only the icon; pointing at a zone tells the rest.
    public class ZoneMap : Control
    {
        readonly Func<Preset> preset; readonly Func<bool> round; readonly ToolTip tip = new ToolTip { OwnerDraw = true, InitialDelay = 200 };
        readonly List<KeyValuePair<RectangleF, string>> spots = new List<KeyValuePair<RectangleF, string>>(); string shown = "";
        public Func<List<MonitorInfo>> Screens = Wnd.Monitors;   // where Windows says they are
        public ZoneMap(Func<Preset> preset, Func<bool> round)
        {
            this.preset = preset; this.round = round; Font = Theme.Letter(10); TabStop = false; Cursor = Theme.Hand; AccessibleRole = AccessibleRole.Graphic;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            tip.Draw += (s, e) => { e.Graphics.Clear(Theme.Field); using (var p = new Pen(Theme.Off)) e.Graphics.DrawRectangle(p, 0, 0, e.Bounds.Width - 1, e.Bounds.Height - 1); TextRenderer.DrawText(e.Graphics, e.ToolTipText, Font, e.Bounds, Theme.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix); };
            tip.Popup += (s, e) => { var size = TextRenderer.MeasureText(shown, Font); e.ToolTipSize = new Size(size.Width + Theme.U(14), size.Height + Theme.U(8)); };
        }
        protected override void Dispose(bool disposing) { tip.Dispose(); base.Dispose(disposing); }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e); string text = spots.Where(s => s.Key.Contains(e.Location)).Select(s => s.Value).FirstOrDefault() ?? "";
            if (text != shown) { shown = text; tip.SetToolTip(this, text); }
        }

        // The same as the picture, for screen readers.
        protected override AccessibleObject CreateAccessibilityInstance() { return new Acc(this); }
        class Acc : ControlAccessibleObject
        {
            readonly ZoneMap map; public Acc(ZoneMap o) : base(o) { map = o; }
            public override string Name { get { return map.Words(); } set { } }
        }
        public string Words()
        {
            var mons = Screens(); var ids = mons.Select(m => m.Id).ToList();
            return "Edit zones. " + string.Join(". ", mons.OrderBy(m => m.Number).Select(m => { var o = preset().Monitors.FirstOrDefault(p => Zones.MatchMonitor(p.Id, ids) == m.Id); return m.Label + ": " + (o == null ? "No app" : string.Join(", ", o.Apps.Select(a => a.Name.Length > 0 ? a.Name : "No app"))); }));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.Clear(Parent.BackColor); g.InterpolationMode = InterpolationMode.HighQualityBicubic; spots.Clear();
            var mons = Screens(); if (mons.Count == 0) return;
            var ids = mons.Select(m => m.Id).ToList();
            int l = mons.Min(m => m.Full.Left), t = mons.Min(m => m.Full.Top), wide = mons.Max(m => m.Full.Right) - l, high = mons.Max(m => m.Full.Bottom) - t;
            float s = Math.Min((Width - 2f) / wide, (Height - 2f) / high), x0 = (Width - wide * s) / 2, y0 = (Height - high * s) / 2, gap = Theme.U(4);
            var middle = TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis;
            foreach (var m in mons)
            {
                var layout = preset().Monitors.FirstOrDefault(o => Zones.MatchMonitor(o.Id, ids) == m.Id) ?? new MonitorLayout { Apps = { new AppRule() }, Names = { "" } };
                // A frame for the monitor, its label along the top, and the zones below.
                var screen = new RectangleF(x0 + (m.Full.Left - l) * s + gap, y0 + (m.Full.Top - t) * s + gap, m.Full.Width * s - 2 * gap, m.Full.Height * s - 2 * gap);
                Theme.Round(g, screen, Theme.U(7), Theme.Back, Theme.Off);
                int head = Font.Height + (int)(2 * gap);
                TextRenderer.DrawText(g, m.Label, Font, new Rectangle((int)screen.X, (int)screen.Y, (int)screen.Width, head), Theme.Dim, middle | TextFormatFlags.VerticalCenter);
                var zones = Zones.Compute(new RECT((int)(screen.X + gap), (int)screen.Y + head, (int)(screen.Right - gap), (int)(screen.Bottom - gap)), layout, 0);
                for (int i = 0; i < zones.Count; i++)
                {
                    var r = new RectangleF(zones[i].Left + gap / 4, zones[i].Top + gap / 4, zones[i].Width - gap / 2, zones[i].Height - gap / 2);
                    Theme.Round(g, r, round() ? Theme.U(5) : 0.5f, Theme.Field, Theme.Line);
                    bool empty = layout.Apps[i].Exe.Length == 0; string app = empty ? "No app" : layout.Apps[i].Name, name = layout.Names[i];
                    spots.Add(new KeyValuePair<RectangleF, string>(r, name.Length > 0 ? name + ": " + app : app));
                    Bitmap icon = empty ? null : Icons.For(layout.Apps[i]);
                    float line = Font.Height, size = icon == null ? 0 : Math.Min(Theme.U(44), Math.Min(r.Width, r.Height) * .5f);
                    bool label = r.Width > TextRenderer.MeasureText(app, Font).Width && r.Height > size + line * 1.6f, two = label && name.Length > 0 && r.Height > size + line * 2.8f;
                    if (!label && icon != null) size = Math.Min(Theme.U(44), Math.Min(r.Width, r.Height) * .7f);
                    float y = r.Y + (r.Height - size - (label ? line * (two ? 2 : 1) + (icon == null ? 0 : gap) : 0)) / 2;
                    if (icon != null) g.DrawImage(icon, r.X + (r.Width - size) / 2, y, size, size);
                    if (icon == null && !label) { TextRenderer.DrawText(g, empty ? "\u2013" : app, Font, Rectangle.Round(r), Theme.Dim, middle | TextFormatFlags.VerticalCenter); continue; }
                    if (!label) continue;
                    var at = Rectangle.Round(new RectangleF(r.X, y + size + (icon == null ? 0 : gap), r.Width, line));
                    TextRenderer.DrawText(g, app, Font, at, empty ? Theme.Dim : Theme.Text, middle);
                    at.Offset(0, (int)line); if (two) TextRenderer.DrawText(g, name, Font, at, Theme.Dim, middle);
                }
            }
        }
    }
}
