using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace ZoneKeeper
{
    // A question with a safe answer, which Enter and Escape give too. offer: the yellow button is the one that does something (OK), the other says No, and Escape neither.
    public class Ask : Window
    {
        readonly Label title, text; readonly Btn risky, safe;
        public Ask(string question, string about, string risk, string keep, bool offer = false) : base("ZoneKeeper", 420, 196, false)
        {
            ShowInTaskbar = offer; SuspendLayout(); AccessibleName = question;
            title = new Label { Text = question, Font = Theme.Letter(14, true), UseMnemonic = false }; text = new Label { Text = about, Font = Theme.Letter(11), Tag = "dim", UseMnemonic = false };
            risky = new Btn { Text = risk, DialogResult = DialogResult.OK }; safe = new Btn { Text = keep, Primary = true, DialogResult = DialogResult.Cancel }; AcceptButton = safe; if (offer) { safe.DialogResult = DialogResult.OK; risky.DialogResult = DialogResult.No; } else CancelButton = safe;
            Controls.AddRange(new Control[] { title, text, safe, risky }); ActiveControl = safe; Theme.Apply(this); ResumeLayout(true);
        }
        protected override bool ProcessDialogKey(Keys k) { if (k == Keys.Escape && CancelButton == null) { DialogResult = DialogResult.Cancel; return true; } return base.ProcessDialogKey(k); }
        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e); if (safe == null) return; int wide = ClientSize.Width - 2 * Pad, foot = ClientSize.Height - U(20) - U(36);
            title.SetBounds(Pad - 3, CapH + U(2), wide, U(30)); text.SetBounds(Pad - 3, CapH + U(34), wide, U(46));
            safe.SetBounds(Pad + wide - U(128), foot, U(128), U(36)); risky.SetBounds(safe.Left - U(130), foot, U(120), U(36));
        }
    }

    // All installed apps, with a box to search in.
    public class AppPicker : Window
    {
        readonly List<AppRule> all; readonly Field search = new Field("Search for an app"); readonly AppList list; readonly Btn ok = new Btn { Text = "Choose", Primary = true }, cancel = new Btn { Text = "Cancel", DialogResult = DialogResult.Cancel }, browse = new Btn { Text = "Find a file..." };
        public AppRule Chosen { get; private set; }

        // file: lets the user find a program that is not in the list; null when they changed their mind
        public AppPicker(List<AppRule> apps, Func<AppPicker, AppRule> file) : base("Choose an app", 440, 580, false)
        {
            all = apps; list = new AppList(apps); ShowInTaskbar = false; SuspendLayout(); search.Box.MaxLength = 40; search.WhenEmpty("Search", ContentAlignment.MiddleLeft); AcceptButton = ok; CancelButton = cancel;
            Controls.AddRange(new Control[] { search, list, browse, cancel, ok }); ActiveControl = search;
            search.Box.TextChanged += delegate { Fill(); };
            // Typing and choosing go together: the arrow keys move through the list while the search box has the keyboard.
            search.Box.KeyDown += (s, e) =>
            {
                int by = e.KeyCode == Keys.Down ? 1 : e.KeyCode == Keys.Up ? -1 : e.KeyCode == Keys.PageDown ? 8 : e.KeyCode == Keys.PageUp ? -8 : 0; if (by == 0) return;
                list.Step(by); e.Handled = e.SuppressKeyPress = true;
            };
            ok.Click += delegate { Take(list.Selected); }; list.Taken += () => Take(list.Selected); browse.Click += delegate { Take(file(this)); };
            list.Changed += () => ok.Enabled = list.Selected != null;
            Fill(); Theme.Apply(this); ResumeLayout(true);
        }
        protected override void OnMouseWheel(MouseEventArgs e) { list.Wheel(e.Delta); }   // also while the mouse is elsewhere in the window
        void Take(AppRule r) { if (r == null) return; Chosen = r; DialogResult = DialogResult.OK; }

        // Names that start with what was typed come first.
        void Fill()
        {
            string find = search.Box.Text.Trim(); var found = all.Where(a => a.Name.IndexOf(find, StringComparison.CurrentCultureIgnoreCase) >= 0).OrderBy(a => a.Name.StartsWith(find, StringComparison.CurrentCultureIgnoreCase) ? 0 : 1).ToArray();
            list.Show(found);
        }
        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e); if (list == null) return; int wide = ClientSize.Width - 2 * Pad, foot = ClientSize.Height - U(20) - U(36), top = CapH + U(4);
            search.SetBounds(Pad, top, wide, U(36)); list.SetBounds(Pad, top + U(46), wide, foot - U(18) - top - U(46));
            ok.SetBounds(Pad + wide - U(100), foot, U(100), U(36)); cancel.SetBounds(ok.Left - U(100), foot, U(90), U(36)); browse.SetBounds(Pad, foot, U(116), U(36));
        }
    }

    // The apps below each other. It glides instead of jumping from row to row, and loads the icons in the background, so that scrolling never waits for them.
    public class AppList : Draggable
    {
        const double GlideMs = 60;
        static int High { get { return Theme.U(40); } } static int Side { get { return Theme.U(24); } } static int Rail { get { return Theme.U(14); } }   // Rail: room for the scroll bar
        AppRule[] items = new AppRule[0]; int chosen = -1, over = -1, grab; bool near; double at, to, last, shade = 1;   // at: how far it is scrolled now, to: where it is going, shade: how much of the highlight under the mouse shows
        public Func<Point> Mouse = () => MousePosition;
        readonly Dictionary<AppRule, Bitmap> icons = new Dictionary<AppRule, Bitmap>(); readonly Beat beat; volatile bool gone;
        public event Action Changed = delegate { }, Taken = delegate { };   // another app is selected; double-clicked

        public AppList(List<AppRule> all)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true); SetStyle(ControlStyles.Selectable, false);   // typing goes on in the search box
            TabStop = false; Font = Theme.Letter(11); AccessibleRole = AccessibleRole.List; AccessibleName = "Apps"; beat = new Beat(this, Glide); int side = Side;
            var load = new Thread(() =>
            {
                foreach (var a in all)
                {
                    if (gone) return; Bitmap small = null;
                    using (var big = Icons.Fresh(a)) if (big != null) { small = new Bitmap(side, side, System.Drawing.Imaging.PixelFormat.Format32bppPArgb); using (var g = Graphics.FromImage(small)) { g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic; g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Half; g.DrawImage(big, new Rectangle(0, 0, side, side)); } }
                    if (small != null) lock (icons) { if (gone) { small.Dispose(); return; } icons[a] = small; }
                    try { if (IsHandleCreated) BeginInvoke((Action)Invalidate); } catch (InvalidOperationException) { return; }   // closed meanwhile
                }
            }) { IsBackground = true, Priority = ThreadPriority.BelowNormal }; load.SetApartmentState(ApartmentState.STA); load.Start();
        }
        protected override void Dispose(bool disposing) { gone = true; beat.Stop(); if (disposing) lock (icons) { foreach (var b in icons.Values) b.Dispose(); icons.Clear(); } base.Dispose(disposing); }

        public int Count { get { return items.Length; } }
        public AppRule Selected { get { return chosen < 0 ? null : items[chosen]; } }
        public double Position { get { return at; } }
        public void Show(AppRule[] found) { items = found; over = -1; Select(found.Length > 0 ? 0 : -1); beat.Stop(); at = to = 0; shade = 1; Invalidate(); }   // at the top, also before the window has its size

        // by: how many rows further
        public void Step(int by) { if (items.Length > 0) Select(Math.Max(0, Math.Min(items.Length - 1, chosen + by))); }
        void Select(int i)
        {
            chosen = i; AccessibleName = i < 0 ? "Apps" : "Apps: " + items[i].Name; AccessibilityNotifyClients(AccessibleEvents.NameChange, -1); Invalidate(); Changed();
            if (i >= 0) { if (i * High < to) Go(i * High); else if ((i + 1) * High > to + Height) Go((i + 1) * High - Height); }
        }

        int Most { get { return Math.Max(0, items.Length * High - Height); } }
        void Go(double y)
        {
            to = Math.Max(0, Math.Min(Most, y)); if (to == at) return;
            if (!Layered.Smooth || !IsHandleCreated) { at = to; if (IsHandleCreated) Point(); Invalidate(); return; }
            if (!beat.Running) last = 0; beat.Start();
        }
        void Glide()
        {
            double now = beat.Clock.Elapsed.TotalMilliseconds, dt = Math.Min(50, now - last); last = now;
            // On the way the highlight goes along with its app and fades out. Under a mouse that stays still it would jump from app to app.
            if (at != to)
            {
                shade = Math.Max(0, shade - dt / 90); at += (to - at) * (1 - Math.Exp(-dt / GlideMs));
                if (Math.Abs(to - at) < .5) { at = to; int was = over; Point(); if (over != was) shade = 0; }
            }
            else shade = Math.Min(1, shade + dt / 120);
            if (at == to && (shade == 1 || over < 0)) { shade = 1; beat.Stop(); } Invalidate(); Update();
        }
        // Wheels turn in steps of 120, touchpads in many small ones.
        public void Wheel(int delta) { int lines = SystemInformation.MouseWheelScrollLines; Go(to - delta / 120.0 * (lines < 0 ? Height : lines * High)); }
        protected override void OnMouseWheel(MouseEventArgs e) { Wheel(e.Delta); var h = e as HandledMouseEventArgs; if (h != null) h.Handled = true; }

        RectangleF Thumb { get { float high = Math.Max(Theme.U(32), (float)Height * Height / Math.Max(1, items.Length * High)), y = Most == 0 ? 0 : (float)(at / Most) * (Height - high), wide = Theme.U(near || Dragging ? 8 : 5); return new RectangleF(Width - wide - Theme.U(1), y, wide, high); } }
        void Point() { var p = PointToClient(Mouse()); int i = !Dragging && ClientRectangle.Contains(p) && p.X < Width - Rail ? (int)((p.Y + at) / High) : -1; over = i < items.Length ? i : -1; }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e); int was = over; bool had = near; near = Most > 0 && e.X >= Width - Rail;
            if (Dragging) { float room = Height - Thumb.Height; beat.Stop(); shade = 1; at = to = Math.Max(0, Math.Min(Most, room <= 0 ? 0 : (e.Y - grab) / (double)room * Most)); Invalidate(); Update(); return; }
            if (at == to) { over = near || e.X >= Width - Rail ? -1 : (int)((e.Y + at) / High); if (over >= items.Length) over = -1; } Cursor = over >= 0 ? Theme.Hand : Cursors.Default; if (over != was || near != had) Invalidate();
        }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); over = -1; near = false; Invalidate(); }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e); if (e.Button != MouseButtons.Left) return;
            if (e.X >= Width - Rail) { if (Most == 0) return; var t = Thumb; if (e.Y >= t.Top && e.Y < t.Bottom) { Dragging = true; grab = (int)(e.Y - t.Top); Invalidate(); } else Go(to + (e.Y < t.Top ? -Height : Height)); return; }
            int i = (int)((e.Y + at) / High); if (i < items.Length) Select(i);
        }
        protected override void OnMouseDoubleClick(MouseEventArgs e) { base.OnMouseDoubleClick(e); if (e.Button == MouseButtons.Left && e.X < Width - Rail && (e.Y + at) / High < items.Length) Taken(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.Clear(Parent.BackColor); int top = (int)Math.Round(at), wide = Width - Rail;
            if (items.Length == 0) { TextRenderer.DrawText(g, "No app with that name. Use Find a file to choose\nits program yourself.", Font, new Rectangle(0, Theme.U(20), Width, Theme.U(60)), Theme.Dim, TextFormatFlags.HorizontalCenter); return; }
            for (int i = top / High; i < items.Length && i * High - top < Height; i++)
            {
                var r = new Rectangle(0, i * High - top + 1, wide, High - 2); if (i == chosen) Theme.Round(g, r, Theme.U(6), Theme.Tint, Theme.Accent); else if (i == over) Theme.Solid(g, r, Theme.U(6), Color.FromArgb((int)(255 * shade), Theme.Field));
                int x = Theme.U(10); lock (icons) { Bitmap icon; if (icons.TryGetValue(items[i], out icon)) g.DrawImage(icon, new Rectangle(x, r.Y + (r.Height - Side) / 2, icon.Width, icon.Height)); }
                TextRenderer.DrawText(g, items[i].Name, Font, new Rectangle(x + Side + Theme.U(12), r.Y, wide - Side - Theme.U(30), r.Height), Theme.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }
            if (Most > 0) { var t = Thumb; Theme.Solid(g, t, t.Width / 2, near || Dragging ? Theme.Dim : Theme.Off); }
        }
    }
}
