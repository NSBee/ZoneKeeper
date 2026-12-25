using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace ZoneKeeper
{
    // One set of colors for the tray menu, Settings and the zone editor.
    public static class Theme
    {
        public static bool Dark;
        public static Color Back, Card, Line, Text, Dim, Field, Off, OnAccent, Tint;   // Tint: a field to use now
        public static Color Bright, Deep;   // the app's own yellow, always used as a blend
        public static Color Accent;         // for lines, and the shadow under the yellow where the background is light

        // The hand from Windows, in the user's own style, color and size. Cursors.Hand is an old picture inside .NET; the other cursors do come from Windows.
        public static readonly Cursor Hand = new Cursor(Native.LoadCursor(IntPtr.Zero, (IntPtr)32649));

        // Windows' scale of the main monitor at sign-in, which fonts are measured with, and of the monitor that Settings is on.
        public static readonly double SystemScale = MainScale(); public static double Scale = SystemScale;
        static double MainScale() { using (var g = Graphics.FromHwnd(IntPtr.Zero)) return g.DpiX / 96.0; }
        public static Font Letter(double points, bool bold = false, double at = 0) { return new Font(bold ? "Segoe UI Semibold" : "Segoe UI", (float)(points * (at > 0 ? at : Scale) / SystemScale)); }
        // The width of a text without room around it. Without a surface to draw on, MeasureText always adds some.
        public static int Wide(string text, Font f) { using (var g = Graphics.FromHwnd(IntPtr.Zero)) return TextRenderer.MeasureText(g, text, f, new Size(9999, 999), TextFormatFlags.NoPadding).Width; }
        public static int U(double size) { return (int)Math.Round(size * Scale); }   // sizes are written for 96 dpi

        static Theme() { Use("dark"); }

        public static void Use(string choice)
        {
            Dark = choice != "light";
            // Yellow almost disappears on white, so in light mode it gets a soft amber shadow (see Glow) and lines are amber.
            Bright = Hex(Dark ? 0xFFDE16 : 0xFFD21A); Deep = Hex(Dark ? 0xF0A90F : 0xF2A60A); Accent = Hex(Dark ? 0xFFC814 : 0xB06E00); OnAccent = Hex(0x241C04);
            Back = Hex(Dark ? 0x1F2023 : 0xF5F5F7); Card = Hex(Dark ? 0x292A2E : 0xFFFFFF); Line = Hex(Dark ? 0x3A3C41 : 0xDCDDE1);
            Text = Hex(Dark ? 0xF3F3F4 : 0x1B1C1F); Dim = Hex(Dark ? 0xADB0B7 : 0x5A5D65); Field = Hex(Dark ? 0x35373C : 0xECECEF); Off = Hex(Dark ? 0x8A8E97 : 0x7C8089); Tint = Hex(Dark ? 0x3D3A31 : 0xFFF7DA);
            if (!SystemInformation.HighContrast) return;
            Back = Card = Field = Tint = SystemColors.Window; Line = Off = Text = Dim = SystemColors.WindowText; Accent = Bright = Deep = SystemColors.Highlight; OnAccent = SystemColors.HighlightText;
        }
        static Color Hex(int rgb) { return Color.FromArgb(255, rgb >> 16, rgb >> 8 & 255, rgb & 255); }

        public static void Apply(Control c)
        {
            if (c is Form) c.BackColor = c is Float ? Card : Back;
            else c.BackColor = c is Card || c is Sheet || c is Tip ? Card : c is TextBox || c.Parent is Field ? Field : c.Parent.BackColor;
            if (c is Stack) ((Stack)c).Bars();
            c.ForeColor = c.Tag as string == "dim" ? Dim : Text;
            foreach (Control k in c.Controls) Apply(k);
            c.Invalidate();
        }

        // Themed, rounded menu. Colors are read when it opens, so it follows a theme change by itself.
        public static void Menu(ToolStripDropDown d)
        {
            d.Renderer = new MenuLook(); d.Font = Letter(10.5);
            Action look = () => { int round = 2, line = ColorTranslator.ToWin32(Line); d.BackColor = Card; Native.DwmSetWindowAttribute(d.Handle, 33, ref round, 4); Native.DwmSetWindowAttribute(d.Handle, 34, ref line, 4); };
            d.Opened += delegate { look(); };
            d.HandleCreated += delegate { look(); };
        }
        public static ToolStripMenuItem Item(string text, Action click) { return new ToolStripMenuItem(text.Replace("&", "&&"), null, delegate { click(); }) { Padding = new Padding(4, 4, 4, 4) }; }

        public static GraphicsPath Shape(RectangleF r, float radius)
        {
            float d = Math.Max(.1f, Math.Min(radius * 2, Math.Min(r.Width, r.Height))); var p = new GraphicsPath();
            p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90); p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90); p.CloseFigure(); return p;
        }
        // GDI+ draws curves uneven and cuts off the right and bottom edge, unless pixels are measured from their middle. It also takes its 8 x 4 samples
        // from the corner of each part instead of the middle, which the small shift makes up for.
        public static void Smoothly(Graphics g, Action draw)
        {
            var was = g.Save(); g.SmoothingMode = SmoothingMode.AntiAlias; g.PixelOffsetMode = PixelOffsetMode.Half; g.TranslateTransform(-1 / 16f, -1 / 8f); draw(); g.Restore(was);
        }
        public static void Round(Graphics g, RectangleF r, float radius, Color fill, Color border)
        {
            Smoothly(g, () => { using (var p = Shape(new RectangleF(r.X + .5f, r.Y + .5f, r.Width - 1, r.Height - 1), radius - .5f)) using (var b = new SolidBrush(fill)) using (var line = new Pen(border)) { g.FillPath(b, p); g.DrawPath(line, p); } });
        }
        // Only the shape, without an outline: a see-through outline over a see-through shape shows as a second line.
        public static void Solid(Graphics g, RectangleF r, float radius, Color fill) { Smoothly(g, () => { using (var p = Shape(r, radius)) using (var b = new SolidBrush(fill)) g.FillPath(b, p); }); }
        // Rounds off something that is already drawn, by covering its corners.
        public static void Corners(Graphics g, RectangleF r, float radius, Color around) { Smoothly(g, () => { using (var p = Shape(r, radius)) using (var b = new SolidBrush(around)) { p.AddRectangle(RectangleF.Inflate(r, 1, 1)); g.FillPath(b, p); } }); }
        public static float Shadow { get { return Dark ? 0 : Math.Max(3, U(3)) * .75f; } }   // room the shadow takes inside a shape
        // The same shape in the app's yellow. strength: 0..1, for fading in
        public static void Glow(Graphics g, RectangleF r, float radius, float strength = 1)
        {
            if (strength <= 0) return;
            int a = (int)(255 * strength); bool thin = r.Height < U(9); Color from = Bright, to = Deep;
            if (!Dark && thin) { from = Deep; to = Hex(0xDB8C05); }   // a thin line has no room for a shadow, so it is a little deeper itself
            else if (!Dark)
            {
                // On a light background a soft amber shadow lifts the shape off the page, without a hard outline.
                int steps = Math.Max(3, U(3)); float room = Shadow;
                for (int i = 0; i < steps; i++) Solid(g, RectangleF.Inflate(r, -room * i / steps, -room * i / steps), radius, Color.FromArgb((int)(strength * (14 + 60 * i / steps)), Accent));
                r = new RectangleF(r.X + room, r.Y + room * .7f, r.Width - 2 * room, r.Height - 2 * room); radius = Math.Max(1, radius - room);
            }
            Smoothly(g, () => { using (var p = Shape(r, radius)) using (var b = new LinearGradientBrush(new RectangleF(r.X - 1, r.Y - 1, r.Width + 2, r.Height + 2), Color.FromArgb(a, from), Color.FromArgb(a, to), r.Width > 5 * r.Height ? 0f : 45f)) g.FillPath(b, p); });
        }

        class MenuLook : ToolStripProfessionalRenderer
        {
            protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e) { e.Graphics.Clear(Theme.Card); }
            protected override void OnRenderImageMargin(ToolStripRenderEventArgs e) { }
            protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e) { }
            protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
            {
                if (e.Item.Selected && e.Item.Enabled) Round(e.Graphics, new RectangleF(4, 1, e.Item.Width - 8, e.Item.Height - 2), 4, Theme.Field, SystemInformation.HighContrast ? Accent : Theme.Field);
            }
            protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
            {
                var item = e.Item as ToolStripMenuItem;
                bool quiet = !e.Item.Enabled || (item != null && e.Text == item.ShortcutKeyDisplayString);
                TextRenderer.DrawText(e.Graphics, e.Text, e.TextFont, e.TextRectangle, !e.Item.Enabled ? Off : quiet ? Dim : Theme.Text, e.TextFormat);
            }
            protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e) { using (var p = new Pen(Line)) e.Graphics.DrawLine(p, 10, e.Item.Height / 2, e.Item.Width - 10, e.Item.Height / 2); }
            protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e) { e.ArrowColor = Dim; base.OnRenderArrow(e); }
            protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
            {
                var r = e.ImageRectangle; e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using (var p = new Pen(Accent, Math.Max(1.6f, r.Height / 9f))) e.Graphics.DrawLines(p, new[] { new PointF(r.X + r.Width * .2f, r.Y + r.Height * .52f), new PointF(r.X + r.Width * .42f, r.Y + r.Height * .74f), new PointF(r.X + r.Width * .82f, r.Y + r.Height * .28f) });
            }
        }
    }

    public class Btn : Button
    {
        protected bool Over;
        public bool Primary, Aim;   // Aim: this one is to be used now
        public Btn() { FlatStyle = FlatStyle.Flat; UseMnemonic = false; Cursor = Theme.Hand; }
        protected override void OnMouseEnter(EventArgs e) { Over = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { Over = false; Invalidate(); base.OnMouseLeave(e); }
        protected Color Ink { get { return !Enabled ? Theme.Off : Primary ? Theme.OnAccent : Theme.Text; } }
        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(Parent.BackColor);
            bool ring = Focused && ShowFocusCues, yellow = Primary && Enabled;
            if (yellow) Theme.Glow(e.Graphics, ClientRectangle, Height / 5f);
            if (Aim) Theme.Round(e.Graphics, ClientRectangle, Height / 5f, Theme.Tint, Theme.Accent);
            else if (!yellow || ring || Over) Theme.Round(e.Graphics, ClientRectangle, Height / 5f, yellow ? Color.Transparent : Theme.Field, ring ? (yellow ? Theme.Text : Theme.Accent) : Over ? (yellow ? Theme.OnAccent : Theme.Off) : Theme.Line);
            PaintText(e.Graphics);
        }
        protected virtual void PaintText(Graphics g) { TextRenderer.DrawText(g, Text, Font, ClientRectangle, Ink, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix); }
    }

    // A button with a small picture of a zone: split by an upright line, by a level line, or crossed out.
    public class ZoneBtn : Btn
    {
        public enum Sign { Upright, Level, Cross }
        public Sign Shows;
        protected override void PaintText(Graphics g)
        {
            float h = Height * .4f, w = h * 1.35f, x = Height * .4f, y = (Height - h) / 2;
            Theme.Round(g, new RectangleF(x, y, w, h), h / 6, Color.Transparent, Ink);
            using (var p = new Pen(Enabled ? Theme.Accent : Theme.Off, Math.Max(1.5f, Height / 20f)))
            {
                if (Shows == Sign.Upright) g.DrawLine(p, x + w / 2, y + 2, x + w / 2, y + h - 2);
                else if (Shows == Sign.Level) g.DrawLine(p, x + 2, y + h / 2, x + w - 2, y + h / 2);
                else { float i = h * .3f; g.DrawLine(p, x + w / 2 - h / 2 + i, y + i, x + w / 2 + h / 2 - i, y + h - i); g.DrawLine(p, x + w / 2 + h / 2 - i, y + i, x + w / 2 - h / 2 + i, y + h - i); }
            }
            int left = (int)(x + w + Height * .3f);
            TextRenderer.DrawText(g, Text, Font, new Rectangle(left, 0, Width - left, Height), Ink, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
        }
    }

    // Shows one color.
    public class Swatch : Btn
    {
        public Color Color;
        protected override void PaintText(Graphics g) { float i = Height / 6f; Theme.Round(g, new RectangleF(i, i, Width - 2 * i, Height - 2 * i), Height / 8f, Color, Color); }
    }

    // A drop-down list that uses the themed menu.
    public class Pick : Btn
    {
        readonly string label;
        public readonly List<string> Items = new List<string>();
        int index = -1, closed; bool shut; ContextMenuStrip list;   // closed: when a mouse press closed the list; shut: this press closed it
        public event Action Picked = delegate { };
        public string Label { get { return label; } }
        public Pick(string label) { this.label = label; AccessibleRole = AccessibleRole.ComboBox; }
        public int SelectedIndex { get { return index; } set { index = value; Text = value >= 0 && value < Items.Count ? Items[value] : ""; AccessibleName = label + ": " + Text; Invalidate(); } }
        public void Choose(int i) { if (i < 0 || i >= Items.Count || i == index) return; SelectedIndex = i; Picked(); }

        protected override bool IsInputKey(Keys k) { return k == Keys.Up || k == Keys.Down || base.IsInputKey(k); }
        protected override void OnKeyDown(KeyEventArgs e) { if (e.KeyCode == Keys.Up) Choose(index - 1); else if (e.KeyCode == Keys.Down) Choose(index + 1); base.OnKeyDown(e); }
        // A press on the box closes its open list, and the click that follows must not open it again. Usually the list is still open when the box hears of the press;
        // it can also have been closed by that same press already.
        protected override void OnMouseDown(MouseEventArgs e)
        {
            bool open = list != null && list.Visible; shut = open || (closed != 0 && closed == Native.GetMessageTime());
            if (open) list.Close(); base.OnMouseDown(e);
        }
        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); shut = false; }
        protected override void OnClick(EventArgs e)
        {
            base.OnClick(e); if (shut) return;
            var m = list = new ContextMenuStrip { MinimumSize = new Size(Width, 0) }; Theme.Menu(m);
            for (int i = 0; i < Items.Count; i++) { int n = i; var item = Theme.Item(Items[i], () => Choose(n)); item.Checked = i == index; m.Items.Add(item); }
            m.Closed += (s, c) => { closed = c.CloseReason == ToolStripDropDownCloseReason.AppClicked ? Native.GetMessageTime() : 0; if (list == m) list = null; if (IsHandleCreated) BeginInvoke((Action)m.Dispose); };
            m.Show(this, new Point(0, Height + 2));
        }
        protected override void PaintText(Graphics g)
        {
            int pad = Height / 3; var r = new Rectangle(pad, 0, Width - pad * 3, Height);
            TextRenderer.DrawText(g, Text, Font, r, Ink, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
            float x = Width - pad * 1.5f, y = Height / 2f, s = Height / 8f;
            using (var p = new Pen(Aim ? Theme.Accent : Theme.Dim, Math.Max(1.3f, Height / 20f))) g.DrawLines(p, new[] { new PointF(x - s, y - s / 2), new PointF(x, y + s / 2), new PointF(x + s, y - s / 2) });
        }
    }

    // Shows a shortcut. Click it and press other keys to change it.
    public class KeyBtn : Btn
    {
        readonly string label; string shortcut = "";
        public bool Optional;                                       // Backspace takes it away
        public Action<bool> Recording = delegate { };               // it has the keyboard, so shortcuts must not run
        public Action<string> Told = delegate { };                  // something to say next to it; null = nothing any more
        public event Action Changed = delegate { };
        public KeyBtn(string label) { this.label = label; Shortcut = ""; }
        public string Shortcut { get { return shortcut; } set { shortcut = value; if (!Aim) Rest(); } }
        void Rest() { Text = shortcut.Length > 0 ? shortcut : "Not set"; AccessibleName = label + ": " + Text; Invalidate(); }

        protected override void OnClick(EventArgs e) { base.OnClick(e); if (Aim) return; Recording(true); Aim = true; Text = "Press new keys"; Told(Optional ? "Backspace clears it, Esc keeps the old one" : "For example Alt+J. Esc keeps the old one."); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Stop(null); }
        void Stop(string now) { if (!Aim) return; Aim = false; bool other = now != null && now != shortcut; if (now != null) shortcut = now; Rest(); Told(null); Recording(false); if (other) Changed(); }

        protected override bool ProcessCmdKey(ref Message m, Keys k)
        {
            if (!Aim) return base.ProcessCmdKey(ref m, k);
            if (k == Keys.Escape) { Stop(null); return true; }
            if ((k & Keys.KeyCode) == Keys.Tab) { Stop(null); return base.ProcessCmdKey(ref m, k); }
            if (Optional && (k == Keys.Back || k == Keys.Delete)) { Stop(""); return true; }
            string text = HotkeyText.Format(k, Held(0x5B) || Held(0x5C)); if (text == null) return true;
            uint mods, key; HotkeyText.TryParse(text, out mods, out key);
            if (!Native.RegisterHotKey(Handle, 1, mods | 0x4000, key)) { Told(text + " is taken by another program"); return true; }
            Native.UnregisterHotKey(Handle, 1); Stop(text); return true;
        }
        static bool Held(int key) { return (Native.GetAsyncKeyState(key) & 0x8000) != 0; }
    }

    // A text box with a rounded, themed frame.
    public class Field : Panel
    {
        public readonly TextBox Box = new TextBox { BorderStyle = BorderStyle.None };
        readonly Label empty = new Label { Tag = "dim", Visible = false };
        public void WhenEmpty(string text, ContentAlignment where) { empty.Text = text; empty.TextAlign = where; empty.Click += delegate { Box.Focus(); }; Controls.Add(empty); empty.BringToFront(); Box.TextChanged += delegate { empty.Visible = Box.TextLength == 0; }; empty.Visible = Box.TextLength == 0; }
        public Field(string label) { Box.AccessibleName = label; Controls.Add(Box); DoubleBuffered = true; Cursor = Cursors.IBeam; Box.GotFocus += delegate { Invalidate(); }; Box.LostFocus += delegate { Invalidate(); }; }
        protected override void OnClick(EventArgs e) { Box.Focus(); base.OnClick(e); }
        protected override void OnLayout(LayoutEventArgs e) { base.OnLayout(e); int pad = Height / 3; Box.SetBounds(pad, (Height - Box.Height) / 2, Math.Max(1, Width - 2 * pad), Box.Height); empty.Bounds = Box.Bounds; }
        protected override void OnPaintBackground(PaintEventArgs e) { e.Graphics.Clear(Parent.BackColor); Theme.Round(e.Graphics, ClientRectangle, Height / 5f, Theme.Field, Box.Focused ? Theme.Accent : Theme.Line); }
    }

    // Moves a value to its target the way a real object would: quicker over a longer distance, and it can change its mind halfway.
    public class Spring
    {
        const double Damping = .74;   // below 1 it goes a touch too far and settles
        public double At, To; double speed;
        public void Set(double v) { At = To = v; speed = 0; }
        // quick: how fast it answers, per second
        public void Step(double seconds, double quick) { for (int n = Math.Max(1, (int)(seconds * 500)), i = 0; i < n; i++) { double dt = seconds / n; speed += (quick * quick * (To - At) - 2 * Damping * quick * speed) * dt; At += speed * dt; } }
        public bool Still(double near) { if (Math.Abs(To - At) > near || Math.Abs(speed) > near * 20) return false; Set(To); return true; }
    }

    // An on/off switch. The front of the knob sets off first and the back catches up, so the knob stretches on its way.
    public class Switch : CheckBox
    {
        public static Size Pill { get { return new Size(Theme.U(64), Theme.U(28)); } }
        readonly Spring left = new Spring(), right = new Spring();   // the two sides of the knob, 0 = off, 1 = on
        readonly Beat beat; double last;
        public Switch(string label) { AccessibleName = label; AutoSize = false; Size = Pill; Cursor = Theme.Hand; beat = new Beat(this, Slide); }
        void Slide()
        {
            double now = beat.Clock.Elapsed.TotalSeconds, dt = Math.Min(.05, now - last); last = now; bool on = Checked;
            left.Step(dt, on ? 19 : 34); right.Step(dt, on ? 34 : 19);
            if (left.Still(.004) & right.Still(.004)) beat.Stop();
            Invalidate(); Update();
        }
        protected override void OnCheckedChanged(EventArgs e)
        {
            left.To = right.To = Checked ? 1 : 0;
            if (Visible && IsHandleCreated && Layered.Smooth) { if (!beat.Running) last = 0; beat.Start(); } else { left.Set(left.To); right.Set(right.To); }
            Invalidate(); base.OnCheckedChanged(e);
        }
        protected override void Dispose(bool disposing) { beat.Stop(); base.Dispose(disposing); }
        protected static Color Mix(Color a, Color b, float t) { return Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t)); }
        protected float Ease { get { return (float)Math.Max(0, Math.Min(1, (left.At + right.At) / 2)); } }
        // In light mode the yellow leaves room for its shadow.
        protected RectangleF Track { get { float room = Theme.Shadow; return new RectangleF(room, room * .7f, Width - 2 * room, Height - 2 * room); } }
        protected RectangleF Knob(float d, float pad)
        {
            float room = Width - 2 * pad - d, x = pad + room * (float)left.At, end = pad + d + room * (float)right.At, over = pad * .5f;
            x = Math.Max(pad - over, x); end = Math.Min(Width - pad + over, end); float wide = Math.Max(d * .86f, end - x), high = d * (1 - .16f * Math.Min(1, Math.Max(0, wide / d - 1)));
            return new RectangleF(x, (Height - high) / 2, wide, high);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.Clear(Parent.BackColor); float ease = Ease, line = Math.Max(1, Height / 24f);
            // Off and on have the same outline, so nothing shows through or jumps while one turns into the other.
            var pill = Track;
            if (ease < 1) { Theme.Solid(g, pill, pill.Height / 2, Mix(Theme.Off, Theme.Bright, ease)); pill.Inflate(-line, -line); Theme.Solid(g, pill, pill.Height / 2, Mix(Theme.Field, Theme.Bright, ease)); }
            Theme.Glow(g, ClientRectangle, Height / 2f, ease);
            if (Focused && ShowFocusCues) Theme.Round(g, ClientRectangle, Height / 2f, Color.Transparent, Theme.Text);
            float d = Height * .54f; var knob = Knob(d, (Height - d) / 2); knob.Y -= Theme.Shadow * .3f; Theme.Solid(g, knob, knob.Height / 2, Mix(Theme.Off, Theme.OnAccent, ease));
        }
    }

    // Sun on the left, moon on the right.
    public class ThemeSwitch : Switch
    {
        public ThemeSwitch() : base("Dark mode") { }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.Clear(Parent.BackColor); float h = Height, pad = h * .1f, d = h - 2 * pad;
            var pill = Track;   // no outline: that would make it look like a switch that is off
            Theme.Solid(g, pill, pill.Height / 2, Theme.Dark ? Theme.Field : Theme.Line); if (Focused && ShowFocusCues) Theme.Round(g, pill, pill.Height / 2, Color.Transparent, Theme.Text);
            var knob = Knob(d, pad); Theme.Glow(g, knob, knob.Height / 2);
            Theme.Smoothly(g, () =>
            {
                Signs(g, Theme.Dim, d, pad);
                using (var over = Theme.Shape(knob, knob.Height / 2)) { g.SetClip(over); Signs(g, Theme.OnAccent, d, pad); }   // dark exactly where the yellow is
            });
        }
        void Signs(Graphics g, Color ink, float d, float pad)
        {
            float size = Track.Height, cx = pad + d / 2, cy = Track.Top + size / 2, r = size * .13f;
            using (var p = new Pen(ink, size / 17f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                g.DrawEllipse(p, cx - r, cy - r, 2 * r, 2 * r);
                for (int i = 0; i < 8; i++) { double a = (i / 4.0 + Ease / 2) * Math.PI; float x = (float)Math.Cos(a), y = (float)Math.Sin(a); g.DrawLine(p, cx + x * r * 1.75f, cy + y * r * 1.75f, cx + x * r * 2.2f, cy + y * r * 2.2f); }   // the sun turns as it sets
            }
            cx = Width - pad - d / 2; r = size * .25f;
            using (var moon = new GraphicsPath()) using (var b = new SolidBrush(ink)) { moon.AddArc(cx - r, cy - r, 2 * r, 2 * r, 21.4f, 238.6f); moon.AddArc(cx - r * .35f, cy - r * 1.35f, 1.8f * r, 1.8f * r, 216.4f, -151.4f); moon.CloseFigure(); g.FillPath(b, moon); }
        }
    }

    // Something that is dragged. Windows takes the mouse away when another program comes to the front; the drag goes on as long as the button is down,
    // and ends when it turns out to be up.
    public class Draggable : Control
    {
        protected bool Dragging;
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x0200 && Dragging) { if (((long)m.WParam & 1) == 0) { Dragging = false; Invalidate(); } else if (!Capture) Capture = true; }
            base.WndProc(ref m);
        }
        protected override void OnMouseUp(MouseEventArgs e) { Dragging = false; Invalidate(); base.OnMouseUp(e); }
    }

    // Percent in steps of 10.
    public class Slider : Draggable
    {
        readonly int least; int value;
        public event Action Changed = delegate { };
        public Slider(string label, int least = 10) { this.least = value = least; AccessibleName = label; SetStyle(ControlStyles.Selectable | ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true); TabStop = true; Cursor = Theme.Hand; }
        public int Value { get { return value; } set { int v = Math.Max(least, Math.Min(100, (int)Math.Round(value / 10.0) * 10)); if (v == this.value) return; this.value = v; Invalidate(); AccessibilityNotifyClients(AccessibleEvents.ValueChange, -1); Changed(); } }
        float Track { get { return Width - Height * 1.7f; } }
        void Follow(int x) { Value = (int)Math.Round(least + (100 - least) * (x - Height * .3f) / (Track - Height * .6f)); }
        protected override void OnMouseDown(MouseEventArgs e) { Focus(); if (e.Button == MouseButtons.Left) { Dragging = true; Follow(e.X); } base.OnMouseDown(e); }
        protected override void OnMouseMove(MouseEventArgs e) { if (Dragging) Follow(e.X); base.OnMouseMove(e); }
        protected override bool IsInputKey(Keys k) { return k == Keys.Left || k == Keys.Right || k == Keys.Up || k == Keys.Down || base.IsInputKey(k); }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Left || e.KeyCode == Keys.Down) Value -= 10; else if (e.KeyCode == Keys.Right || e.KeyCode == Keys.Up) Value += 10; else if (e.KeyCode == Keys.Home) Value = least; else if (e.KeyCode == Keys.End) Value = 100;
            base.OnKeyDown(e);
        }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.Clear(Parent.BackColor);
            float r = Height * .3f, line = Height * .13f, y = (Height - line) / 2, x = r + (Track - 2 * r) * (value - least) / (100f - least); Color c = Theme.Off;
            Theme.Round(g, new RectangleF(r / 2, y, Track - r, line), line, Theme.Field, Theme.Line);
            var done = new RectangleF(r / 2, y, Math.Max(line, x - r / 2), line); var knob = new RectangleF(x - r * .85f, Height / 2f - r * .85f, r * 1.7f, r * 1.7f);
            if (Enabled) { Theme.Glow(g, done, line); knob.Inflate(Theme.Shadow, Theme.Shadow); Theme.Glow(g, knob, knob.Height / 2); } else { Theme.Round(g, done, line, c, c); Theme.Round(g, knob, r, c, c); }
            if (Focused && ShowFocusCues) using (var p = new Pen(Theme.Text, Math.Max(1, Height / 18f))) g.DrawEllipse(p, x - r, Height / 2f - r, 2 * r, 2 * r);
            TextRenderer.DrawText(g, value + "%", Font, new Rectangle((int)Track, 0, Width - (int)Track, Height), Enabled ? Theme.Text : Theme.Off, TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }
        protected override AccessibleObject CreateAccessibilityInstance() { return new Acc(this); }
        class Acc : ControlAccessibleObject
        {
            readonly Slider s; public Acc(Slider o) : base(o) { s = o; }
            public override AccessibleRole Role { get { return AccessibleRole.Slider; } }
            public override string Value { get { return s.value + "%"; } set { } }
        }
    }

    // A label that starts exactly at its left edge. An ordinary one leaves a few pixels free there.
    public class Heading : Label
    {
        protected override void OnPaint(PaintEventArgs e) { TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle, ForeColor, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix); }
    }

    // One tab. The bar under the chosen one is a TabMark.
    public class Tab : RadioButton
    {
        public Tab(string text) { Text = text; Appearance = Appearance.Button; AutoSize = false; AccessibleRole = AccessibleRole.PageTab; Cursor = Theme.Hand; }
        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); Invalidate(); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.Clear(Parent.BackColor);
            bool over = ClientRectangle.Contains(PointToClient(MousePosition));
            TextRenderer.DrawText(g, Text, Font, ClientRectangle, Checked || over ? Theme.Text : Theme.Dim, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            if (Focused && ShowFocusCues) Theme.Round(g, new RectangleF(2, Height / 6, Width - 4, Height * .56f), Theme.U(6), Color.Transparent, Theme.Accent);
        }
    }

    // A short bar with round ends that glides from tab to tab. Like the knob of a switch, its front sets off first and its back catches up.
    public class TabMark : Control
    {
        public static int Long { get { return Theme.U(30); } }
        readonly Spring left = new Spring(), right = new Spring(); readonly Beat beat; double last;
        public TabMark() { SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true); TabStop = false; Cursor = Theme.Hand; AccessibleRole = AccessibleRole.None; beat = new Beat(this, Slide); }
        public float Middle { get { return (float)(left.At + right.At) / 2; } }
        public void Go(int middle, bool glide)
        {
            left.To = middle - Long / 2.0; right.To = middle + Long / 2.0;
            if (glide && Visible && IsHandleCreated && Layered.Smooth) { if (!beat.Running) last = 0; beat.Start(); } else { beat.Stop(); left.Set(left.To); right.Set(right.To); Invalidate(); }
        }
        void Slide()
        {
            double now = beat.Clock.Elapsed.TotalSeconds, dt = Math.Min(.05, now - last); last = now; bool on = right.To >= right.At;
            left.Step(dt, on ? 21 : 33); right.Step(dt, on ? 33 : 21);
            if (left.Still(.2) & right.Still(.2)) beat.Stop();
            Invalidate(); Update();
        }
        protected override void Dispose(bool disposing) { beat.Stop(); base.Dispose(disposing); }
        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(Parent.BackColor); float wide = Math.Max(Long * .55f, (float)(right.At - left.At)), high = Theme.U(4) * (1 - .25f * Math.Min(1, Math.Max(0, wide / Long - 1) / 3));
            Theme.Glow(e.Graphics, new RectangleF(Middle - wide / 2, (Height - high) / 2, wide, high), high / 2);
        }
    }

    // A rounded panel that lays out what is put in it.
    public class Sheet : FlowLayoutPanel
    {
        public Sheet() { AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink; WrapContents = false; DoubleBuffered = true; }
        protected override void OnPaintBackground(PaintEventArgs e) { e.Graphics.Clear(Parent.BackColor); Theme.Round(e.Graphics, ClientRectangle, 10, Theme.Card, Theme.Line); }
    }
}
