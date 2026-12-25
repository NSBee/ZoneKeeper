using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace ZoneKeeper
{
    // One full-screen page per monitor; all pages save or cancel together. A page is two windows: a see-through one with the lines, so that the apps behind it
    // can be seen, and in front of it a solid one with the tools, so that they can be read whatever is behind them.
    public class ZoneEditor
    {
        readonly List<Page> pages = new List<Page>();
        readonly List<AppRule> choices = new List<AppRule>();
        readonly Config config;
        readonly Action<Config> done; readonly string before;   // before: the zones and apps as they were
        List<AppRule> installed = new List<AppRule>(); readonly Thread installing; bool asking;
        bool closing; int tip, drawn; Page lead;   // the tips: 1 = drag a line, 2 = choose apps, 3 = save; 0 = none
        public bool Guided { get { return tip > 0; } }
        public Action Opened = delegate { }, Skipped = delegate { };   // about to be seen; "Skip intro" was pressed

        // guide: for the first time, with tips on the main monitor and something to drag
        public ZoneEditor(Config c, Action<Config> done, bool guide = false)
        {
            config = c.Clone(); config.Normalize(); this.done = done;
            foreach (var a in config.Presets.SelectMany(p => p.Monitors).SelectMany(m => m.Apps).Where(a => a.Exe.Length > 0))
                if (!choices.Any(x => x.Exe == a.Exe && x.Title == a.Title)) choices.Add(a);
            foreach (var a in Wnd.OpenApps()) if (!choices.Any(x => x.Exe.Equals(a.Exe, StringComparison.OrdinalIgnoreCase))) choices.Add(a);
            var look = new Thread(() => installed = Launching.Installed()) { IsBackground = true }; look.SetApartmentState(ApartmentState.STA); look.Start(); installing = look;
            var mons = Wnd.Monitors(); var ids = mons.Select(m => m.Id).ToList();
            foreach (var m in mons)
            {
                var layout = config.Monitors.FirstOrDefault(l => Zones.MatchMonitor(l.Id, ids) == m.Id);
                if (layout == null) { layout = new MonitorLayout { Id = m.Id }; config.Monitors.Add(layout); config.Normalize(); }
                if (guide && layout.Count() == 1) layout.Split(0, m.Work.Height > m.Work.Width);
                pages.Add(new Page(this, m, layout)); if (m == Welcome.Lead(mons)) lead = pages.Last();
            }
            if (guide) tip = 1;
            before = Print();
        }

        public void Show() { foreach (var p in pages) p.Show(); Focus(); }
        public void Focus() { if (lead != null) (Guided ? lead : pages[0]).Tools.Activate(); }
        void Tell(int next) { tip = next; lead.Rebuild(); }

        string Print() { return new JavaScriptSerializer().Serialize(config.Presets); }
        // Escape is easily pressed by accident, so changes are not thrown away without a question. Cancel is clear enough by itself.
        void Leave(Page from)
        {
            if (closing || asking) return;
            if (Print() != before)
            {
                asking = true; double was = Theme.Scale; Theme.Scale = from.Zoom;
                try { using (var q = new Ask("Discard your changes?", "The zones and apps you changed here\nare not saved yet.", "Discard", "Keep editing") { Home = from.Bounds }) if (q.ShowDialog(from.Tools) != DialogResult.OK) return; }
                finally { asking = false; Theme.Scale = was; }
            }
            Finish(false);
        }

        void Finish(bool save)
        {
            if (closing) return;
            closing = true;
            foreach (var p in pages) p.Close();
            done(save ? config : null);
        }

        void Assign(MonitorLayout layout, int zone, AppRule app)
        {
            // One app, one zone: picking it here takes it out of its old zone.
            foreach (var m in config.Monitors) for (int i = 0; i < m.Apps.Count; i++)
                if (app.Exe.Length > 0 && m.Apps[i].Exe == app.Exe && m.Apps[i].Title == app.Title) m.Apps[i] = new AppRule();
            layout.Apps[zone] = app; if (tip == 1) tip = 2;
            foreach (var p in pages) p.Rebuild();
        }

        public const double Behind = .7;   // how much the apps behind the pages are dimmed

        class Page : Form
        {
            Tip note; Btn skip; int aim; bool moved; readonly Beat sway;   // for the tips; aim: the zone that is to get an app
            bool Hot { get { return owner.tip == 1 && owner.lead == this; } }
            readonly ZoneEditor owner; readonly MonitorInfo mon; readonly MonitorLayout layout;
            readonly List<Control> parts = new List<Control>();
            public readonly Sheets Tools; public double Zoom { get { return mon.Scale; } }

            // Holds the tools. Between them it is cut away, so the mouse gets to the lines behind it.
            public class Sheets : Form
            {
                readonly Page page;
                public Sheets(Page p)
                {
                    page = p; AutoScaleMode = AutoScaleMode.None; FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; StartPosition = FormStartPosition.Manual; Text = "ZoneKeeper zone tools"; Icon = Glyph.Icon; TopMost = true; Opacity = 0; KeyPreview = true;
                    // The color of the corners around the rounded panels. High contrast has no color to spare for that.
                    BackColor = Theme.Back; if (!SystemInformation.HighContrast) TransparencyKey = Theme.Back;
                }
                public void Cut(IEnumerable<Rectangle> panels) { var r = new Region(Rectangle.Empty); foreach (var p in panels) r.Union(p); var old = Region; Region = r; if (old != null) old.Dispose(); }
                protected override bool ProcessTabKey(bool forward) { return page.NextOrOther(this, page, forward); }
            }
            // Tab goes on from the last tool to the first line, and back.
            bool NextOrOther(Form here, Form other, bool forward)
            {
                if (here.SelectNextControl(here.ActiveControl, forward, true, true, false)) return true;
                other.Activate(); return other.SelectNextControl(null, forward, true, true, true);
            }
            protected override bool ProcessTabKey(bool forward) { return NextOrOther(this, Tools, forward); }

            public Page(ZoneEditor o, MonitorInfo m, MonitorLayout l)
            {
                owner = o; mon = m; layout = l; sway = new Beat(this, () => { foreach (var d in parts.OfType<Divider>()) d.Sway(sway.Clock.Elapsed.TotalSeconds); });
                AutoScaleMode = AutoScaleMode.None; FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; StartPosition = FormStartPosition.Manual;
                Text = "ZoneKeeper zones"; Icon = Glyph.Icon; Font = Theme.Letter(11, false, m.Scale); KeyPreview = true; TopMost = true; Opacity = 0;   // not double-buffered: that would redraw the whole screen for every step of a drag
                Tools = new Sheets(this) { Font = Font, Owner = this };
                foreach (var f in new Form[] { this, Tools })
                {
                    f.KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) owner.Leave(this); };
                    f.FormClosing += (s, e) => { if (!owner.closing && e.CloseReason != CloseReason.FormOwnerClosing) {   // the page itself is asked next
                        e.Cancel = e.CloseReason == CloseReason.UserClosing; BeginInvoke((Action)(() => { if (e.CloseReason == CloseReason.UserClosing) owner.Leave(this); else owner.Finish(false); })); } };
                }
            }

            protected override void OnShown(EventArgs e)
            {
                base.OnShown(e);
                Native.SetWindowPos(Handle, IntPtr.Zero, mon.Work.Left, mon.Work.Top, mon.Work.Width, mon.Work.Height, 0x14);
                Tools.Show(); Native.SetWindowPos(Tools.Handle, IntPtr.Zero, mon.Work.Left, mon.Work.Top, mon.Work.Width, mon.Work.Height, 0x14);
                Rebuild();
                foreach (var f in new Form[] { this, Tools }) Native.RedrawWindow(f.Handle, IntPtr.Zero, IntPtr.Zero, 0x181);
                for (int i = 0; i < 3; i++) Native.DwmFlush();
                if (++owner.drawn < owner.pages.Count) return;
                owner.Opened(); foreach (var p in owner.pages) { p.Opacity = Behind; p.Tools.Opacity = 1; }   // invisible until everything is drawn, then all monitors at once
            }

            static Btn Make(string text, Action click)
            {
                var b = new Btn { Text = text, AutoSize = true, Margin = new Padding(4), Padding = new Padding(10, 4, 10, 4) };
                b.Click += delegate { click(); }; return b;
            }

            public void Rebuild()
            {
                if (!IsHandleCreated) return;
                SuspendLayout(); Tools.SuspendLayout();
                foreach (var c in parts) { c.Parent.Controls.Remove(c); BeginInvoke((Action)c.Dispose); }
                parts.Clear(); bool tips = owner.Guided && owner.lead == this; aim = -1;
                if (tips && owner.tip == 1 && layout.Count() == 1) owner.tip = 2;
                if (tips && owner.tip == 2) { aim = layout.Apps.FindIndex(a => a.Exe.Length == 0); if (aim < 0) owner.tip = 3; }
                for (int i = 0; i < layout.Apps.Count; i++) parts.Add(ZonePanel(i));
                int n = 0; foreach (var line in Zones.Dividers(Screen, layout)) parts.Add(new Divider(this, line, ++n));
                var bar = new Sheet { Padding = new Padding(10) }; var save = Make("Save", () => owner.Finish(true)); save.Primary = true;
                bar.Controls.Add(new Label { Text = mon.Label + "     Workspace: " + owner.config.Current.Name.Replace("&", "&&") + "     Drag a line to resize zones, or select it and use the arrow keys", AutoSize = true, Margin = new Padding(6, 12, 14, 6) });
                bar.Controls.Add(Make("Cancel", () => owner.Finish(false))); bar.Controls.Add(save);
                parts.Insert(0, bar); note = null; skip = null;
                if (tips) { parts.Add(note = new Tip(owner.tip, layout.Rows, layout.Apps.Any(a => a.Exe.Length > 0), mon.Scale, () => owner.Tell(owner.tip + 1))); parts.Add(skip = Make("Skip intro", () => { owner.tip = 0; owner.Skipped(); Rebuild(); })); }
                if (tips && owner.tip == 1 && Layered.Smooth) sway.Start(); else sway.Stop();
                Controls.AddRange(parts.Where(c => c is Divider).ToArray()); Tools.Controls.AddRange(parts.Where(c => !(c is Divider)).ToArray());
                if (tips) { skip.BringToFront(); note.BringToFront(); }
                Theme.Apply(this); Theme.Apply(Tools);
                ResumeLayout(true); Tools.ResumeLayout(true);   // gives the panels their final size, which centering needs
                Arrange();
            }

            Control ZonePanel(int zone)
            {
                var p = new Sheet { FlowDirection = FlowDirection.TopDown, Padding = new Padding(14), Tag = zone }; int wide = Font.Height * 15;
                string plain = "Zone " + (zone + 1);
                var name = new Field("Name of zone " + (zone + 1)) { Font = Theme.Letter(15, true, mon.Scale), Width = wide, Margin = new Padding(4) }; name.Height = name.Font.Height * 3 / 2;
                name.Box.Text = layout.Names[zone].Length > 0 ? layout.Names[zone] : plain; name.Box.MaxLength = 40;
                name.Box.TextChanged += delegate { layout.Names[zone] = name.Box.Text.Trim() == plain ? "" : name.Box.Text; };
                p.Controls.Add(name);
                p.Controls.Add(new Label { Size = new Size(wide, Font.Height + 4), Margin = new Padding(4), Name = "size", Tag = "dim" });
                var combo = new Pick("App for zone " + (zone + 1)) { Size = new Size(wide, Font.Height * 9 / 5), Margin = new Padding(4), Aim = zone == aim };
                combo.Items.Add("No app"); foreach (var a in owner.choices) combo.Items.Add(a.Name); combo.Items.Add("More apps...");
                var cur = layout.Apps[zone];
                combo.SelectedIndex = 1 + owner.choices.FindIndex(a => cur.Exe.Length > 0 && a.Exe == cur.Exe && a.Title == cur.Title);
                combo.Picked += delegate
                {
                    int n = combo.SelectedIndex;
                    AppRule pick = n == 0 ? new AppRule() : n <= owner.choices.Count ? owner.choices[n - 1] : Browse();
                    BeginInvoke((Action)(() => { if (pick != null) owner.Assign(layout, zone, pick); else Rebuild(); }));
                };
                p.Controls.Add(combo);
                Action<string, string, ZoneBtn.Sign, Action> add = (text, key, sign, click) =>
                {
                    var b = new ZoneBtn { Text = text, Name = key, Shows = sign, Size = new Size(wide, Font.Height * 9 / 5), Margin = new Padding(4, key == "upright" ? 10 : 4, 4, 4) };
                    b.Click += delegate { BeginInvoke((Action)(() => { click(); Rebuild(); })); }; p.Controls.Add(b);
                };
                add("Split zone vertically", "upright", ZoneBtn.Sign.Upright, () => layout.Split(zone, false));
                add("Split zone horizontally", "level", ZoneBtn.Sign.Level, () => layout.Split(zone, true));
                add("Remove this zone", "remove", ZoneBtn.Sign.Cross, () => layout.Remove(zone));
                return p;
            }

            AppRule Browse()
            {
                owner.installing.Join(5000); double was = Theme.Scale; Theme.Scale = Zoom; AppRule r;
                try { using (var d = new AppPicker(owner.installed, FromFile) { Home = Bounds }) r = d.ShowDialog(Tools) == DialogResult.OK ? d.Chosen : null; }
                finally { Theme.Scale = was; }
                if (r == null) return null;
                int same = owner.choices.FindIndex(x => x.Exe.Equals(r.Exe, StringComparison.OrdinalIgnoreCase));
                if (same >= 0) return owner.choices[same];
                owner.choices.Add(r); return r;
            }
            static AppRule FromFile(AppPicker over)
            {
                using (var d = new OpenFileDialog { Filter = "Programs (*.exe)|*.exe", Title = "Choose a program" }) return d.ShowDialog(over) == DialogResult.OK ? Launching.RuleFor(d.FileName, null) : null;
            }

            RECT Screen { get { return new RECT(0, 0, mon.Work.Width, mon.Work.Height); } }

            // Zones stay big enough for the panel in them.
            int Smallest(bool rows) { return parts.Where(c => c.Tag is int).Max(c => rows ? c.Height : c.Width) + Font.Height; }

            void Drag(Zones.Divider line, int to)
            {
                int start = line.Area.Rows ? line.In.Top : line.In.Left, size = line.Area.Rows ? line.In.Height : line.In.Width;
                line.Area.Move(line.Index, (double)(to - start) / size, (double)Smallest(line.Area.Rows) / size);
                if (to != line.At) moved = true;   // Windows also reports the mouse when it only clicks
                Arrange();
            }

            void Arrange()
            {
                var zones = Zones.Compute(Screen, layout, 0); var lines = Zones.Dividers(Screen, layout); int n = 0, wide = Smallest(false), high = Smallest(true);
                var bar = parts[0]; bar.Location = new Point((mon.Work.Width - bar.Width) / 2, 24);
                foreach (var c in parts)
                {
                    if (c is Divider) ((Divider)c).Put(lines[n++]);
                    else if (c.Tag is int)
                    {
                        RECT r = zones[(int)c.Tag];
                        c.Controls["size"].Text = r.Width + " x " + r.Height + " pixels";
                        c.Controls["upright"].Enabled = r.Width >= 2 * wide; c.Controls["level"].Enabled = r.Height >= 2 * high; c.Controls["remove"].Enabled = zones.Count > 1;
                        var at = new Rectangle(r.Left + Math.Max(8, (r.Width - c.Width) / 2), r.Top + (r.Height - c.Height) / 2, c.Width, c.Height);
                        if (at.IntersectsWith(bar.Bounds)) at.Y = bar.Bottom + 8;
                        c.Location = at.Location;
                    }
                }
                if (note != null) { skip.Location = new Point(mon.Work.Width - skip.Width - U(24), mon.Work.Height - skip.Height - U(24)); PlaceNote(); }
                Tools.Cut(parts.Where(c => !(c is Divider)).Select(c => c.Bounds));
                Update(); Tools.Update();   // draw now, so the line keeps up with the mouse
            }

            int U(double size) { return (int)Math.Round(size * mon.Scale); }

            // Next to what it is about, and if possible not over anything else.
            void PlaceNote()
            {
                var all = new Rectangle(0, 0, mon.Work.Width, mon.Work.Height); int gap = U(10);
                if (owner.tip == 3) { var save = parts[0].Controls.OfType<Btn>().First(b => b.Primary); note.Put(Tip.Side.Top, parts[0].Left + save.Left + save.Width / 2, parts[0].Bottom + gap / 2, all); return; }
                if (owner.tip == 1)
                {
                    var line = parts.OfType<Divider>().First(); int low = parts.Where(c => c.Tag is int).Max(c => c.Bottom);
                    if (layout.Rows) note.Put(Tip.Side.Top, all.Width * 3 / 4, line.Bottom + gap, all); else note.Put(Tip.Side.Top, line.Left + line.Width / 2, Math.Min(low + gap, all.Height - note.Height), all); return;
                }
                var panel = parts.First(c => c.Tag is int && (int)c.Tag == aim); var pick = panel.Controls.OfType<Pick>().First(); int y = panel.Top + pick.Top + pick.Height / 2; bool right = panel.Left + panel.Width / 2 < all.Width / 2;
                Action<bool> beside = r => note.Put(r ? Tip.Side.Left : Tip.Side.Right, r ? panel.Right + gap : panel.Left - gap, y, all);
                Func<bool> free = () => !note.Bounds.IntersectsWith(panel.Bounds) && !parts.Any(c => c != panel && c != note && !(c is Divider) && c.Bounds.IntersectsWith(note.Bounds));
                beside(right); if (free()) return; beside(!right); if (free()) return;
                note.Put(Tip.Side.Top, panel.Left + panel.Width / 2, panel.Bottom + gap, all); if (!free()) beside(right);
            }
            protected override void Dispose(bool disposing) { sway.Stop(); base.Dispose(disposing); }

            // Wide enough to grab easily; only the middle is drawn.
            class Divider : Draggable
            {
                readonly Page page; Zones.Divider line; int grab; bool over; float off;
                bool Level { get { return line.Area.Rows; } }
                public Divider(Page p, Zones.Divider l, int number)
                {
                    page = p; line = l; Cursor = l.Area.Rows ? Cursors.SizeNS : Cursors.SizeWE; TabStop = true; AccessibleName = "Divider " + number; AccessibleRole = AccessibleRole.Separator;
                    SetStyle(ControlStyles.Selectable | ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
                }
                public void Put(Zones.Divider l)
                {
                    line = l; int grip = page.Font.Height * 4 / 5;
                    if (Level) SetBounds(l.In.Left, l.At - grip / 2, l.In.Width, grip); else SetBounds(l.At - grip / 2, l.In.Top, grip, l.In.Height);
                }
                int Along(MouseEventArgs e) { return Level ? Top + e.Y : Left + e.X; }
                protected override void OnMouseDown(MouseEventArgs e) { Focus(); page.moved = false; Dragging = e.Button == MouseButtons.Left; grab = Along(e) - line.At; Invalidate(); }
                protected override void OnMouseMove(MouseEventArgs e) { if (Dragging) page.Drag(line, Along(e) - grab); }
                protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); if (page.Hot && page.moved) page.BeginInvoke((Action)(() => { if (page.Hot) page.owner.Tell(2); })); }
                protected override void OnMouseEnter(EventArgs e) { over = true; Invalidate(); base.OnMouseEnter(e); }
                protected override void OnMouseLeave(EventArgs e) { over = false; Invalidate(); base.OnMouseLeave(e); }
                // The handle that the first tip is about moves a little from side to side, until the line is taken hold of.
                Rectangle Grip { get { int half = page.U(28); return Level ? new Rectangle(Width / 2 - half, 0, 2 * half, Height) : new Rectangle(0, Height / 2 - half, Width, 2 * half); } }
                public void Sway(double t) { if (Dragging) return; int grip = Level ? Height : Width; off = (float)((grip - page.U(8)) / 2.0 * -Math.Cos(2 * Math.PI * t / 1.8)); Invalidate(Grip); Update(); }
                protected override bool IsInputKey(Keys k) { return k == Keys.Left || k == Keys.Right || k == Keys.Up || k == Keys.Down || base.IsInputKey(k); }
                protected override void OnKeyDown(KeyEventArgs e)
                {
                    if (e.KeyCode == (Level ? Keys.Up : Keys.Left)) page.Drag(line, line.At - 1); else if (e.KeyCode == (Level ? Keys.Down : Keys.Right)) page.Drag(line, line.At + 1);
                    base.OnKeyDown(e);
                }
                protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
                protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
                protected override void OnPaint(PaintEventArgs e)
                {
                    int grip = Level ? Height : Width, thick = Math.Max(3, grip / 6) + (over || Dragging ? 2 : 0), from = (grip - thick) / 2;
                    e.Graphics.Clear(Theme.Back);
                    using (var b = new SolidBrush(Focused || Dragging || over || page.Hot ? Theme.Accent : Theme.Off)) { if (Level) e.Graphics.FillRectangle(b, 0, from, Width, thick); else e.Graphics.FillRectangle(b, from, 0, thick, Height); }
                    if (!page.Hot) return; float w = page.U(8), l = page.U(48), c = (grip - w) / 2f + (Dragging ? 0 : off);
                    Theme.Solid(e.Graphics, Level ? new RectangleF((Width - l) / 2, c, l, w) : new RectangleF(c, (Height - l) / 2, w, l), w / 2, Theme.Accent);
                }
            }
        }
    }

    // One tip of the welcome, with a small point towards what it is about.
    public class Tip : Panel
    {
        public enum Side { Left, Right, Top }   // where the point is
        Side side; int point; readonly int edge;
        public Tip(int step, bool rows, bool more, double scale, Action next)
        {
            Func<double, int> u = v => (int)Math.Round(v * scale); edge = u(8); DoubleBuffered = true; ResizeRedraw = true; int extra = step == 2 && !more ? 22 : 0; Size = new Size(u(300) + 2 * edge, u((step < 3 ? 130 : 106) + extra) + 2 * edge);
            string title = step == 1 ? "Drag the line" : step == 3 ? "Save" : more ? "And one for this zone" : "Choose an app", text = step == 1 ? "Make each zone as " + (rows ? "tall" : "wide") + " as you like." : step == 3 ? "Your apps move into their zones." : more ? "You can change them at any time." : "Pick what belongs in this zone.\nClosed apps are under More apps.";
            Action<string, double, bool, bool, int, int> words = (s, size, bold, dim, y, h) => Controls.Add(new Label { Text = s, Font = Theme.Letter(size, bold, scale), Tag = dim ? "dim" : null, Bounds = new Rectangle(edge + u(15), edge + u(y), u(270), u(h)), TextAlign = ContentAlignment.MiddleLeft });
            words(title, 12.5, true, false, 13, 26); words(text, 11, false, true, 40, 24 + extra); words(step + " of 3", 10, false, true, (step < 3 ? 87 : 74) + extra, 22); AccessibleName = title + ". " + text;
            if (step == 3) return;
            var b = new Btn { Text = "Next", TabStop = true, Font = Theme.Letter(11, false, scale), Bounds = new Rectangle(edge + u(300 - 18 - 74), edge + u(80 + extra), u(74), u(36)) }; b.Click += delegate { BeginInvoke(next); }; Controls.Add(b); b.BringToFront();
        }
        // x, y: where the point ends
        public void Put(Side s, int x, int y, Rectangle within)
        {
            side = s; int left = s == Side.Left ? x : s == Side.Right ? x - Width : x - Width / 2, top = s == Side.Top ? y : y - edge - (Height - 2 * edge) * 2 / 5;
            left = Math.Max(within.Left, Math.Min(within.Right - Width, left)); top = Math.Max(within.Top, Math.Min(within.Bottom - Height, top)); point = s == Side.Top ? x - left : y - top;
            Location = new Point(left, top); Invalidate();
        }
        protected override void OnPaintBackground(PaintEventArgs e)
        {
            var g = e.Graphics; g.Clear(Parent.BackColor); var r = new Rectangle(edge, edge, Width - 2 * edge, Height - 2 * edge); Theme.Round(g, r, edge, Theme.Card, Theme.Line);
            float p = point, w = edge, i = edge + 1.2f; PointF[] at = side == Side.Top ? new[] { new PointF(p - w, i), new PointF(p, 1), new PointF(p + w, i) } : side == Side.Left ? new[] { new PointF(i, p - w), new PointF(1, p), new PointF(i, p + w) } : new[] { new PointF(Width - i, p - w), new PointF(Width - 1, p), new PointF(Width - i, p + w) };
            Theme.Smoothly(g, () => { using (var b = new SolidBrush(Theme.Card)) using (var line = new Pen(Theme.Line)) { g.FillPolygon(b, at); g.DrawLines(line, at); } });
        }
    }

    // The app icon in all its sizes.
    public static class Glyph
    {
        public static readonly Icon Icon = Load(SystemInformation.IconSize);
        // The same icon without its color, for when ZoneKeeper is paused.
        public static Icon Gray(Icon icon)
        {
            using (var from = icon.ToBitmap()) using (var to = new Bitmap(from.Width, from.Height)) using (var look = new System.Drawing.Imaging.ImageAttributes())
            {
                look.SetColorMatrix(new System.Drawing.Imaging.ColorMatrix(new[] { new[] { .26f, .26f, .26f, 0, 0 }, new[] { .48f, .48f, .48f, 0, 0 }, new[] { .06f, .06f, .06f, 0, 0 }, new[] { 0, 0, 0, 1f, 0 }, new[] { 0, 0, 0, 0, 1f } }));
                using (var g = Graphics.FromImage(to)) g.DrawImage(from, new Rectangle(0, 0, to.Width, to.Height), 0, 0, from.Width, from.Height, GraphicsUnit.Pixel, look);
                return Icon.FromHandle(to.GetHicon());
            }
        }
        public static Icon Load(Size size) { return Icon.FromHandle(Native.LoadImage(Native.GetModuleHandle(null), (IntPtr)32512, 1, size.Width, size.Height, 0)); }
    }
}
