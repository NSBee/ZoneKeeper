using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace ZoneKeeper
{
    public class SettingsForm : Window
    {
        static int HeadH { get { return U(50); } } static int FootH { get { return U(66); } }
        protected override int DragH { get { return CapH + HeadH; } }
        readonly KeyBtn hotkey = Keys("Shortcut that snaps apps to zones", false), openKey = Keys("Shortcut that opens missing apps", true), presetKey = Keys("Shortcut that switches to this workspace", true);
        readonly Field gap = Entry("Gap between windows in pixels"), presetName = Entry("Workspace name");
        readonly Switch open = Toggle("Open my apps when ZoneKeeper starts"), signIn = Toggle("Start ZoneKeeper when I sign in"), drag = Toggle("Snap windows using Shift+drag"),
            arrows = Toggle("Move windows using Win+Left/Right"), putBack = Toggle("Put windows back after a monitor change"), effect = Toggle("Show an effect"), dynamic = Toggle("Dynamic zones"), tidy = Toggle("Minimize the previous workspace's apps");
        readonly ThemeSwitch theme = new ThemeSwitch();
        readonly Swatch color = new Swatch { Size = new Size(U(52), U(34)), AccessibleName = "Highlight color" };
        readonly Slider opacity = Percent("Highlight opacity", 0), reach = Percent("Snap effect reach", 10), bright = Percent("Snap effect brightness", 10);
        readonly Pick preset = List("Workspace"), dragStyle = List("Highlight style"), snapStyle = List("Snap effect style"), corners = List("Window corners");
        readonly Btn removePreset = Button("Delete", 96), play = Button("Play", 76), save = Button("Save", 100), cancel = Button("Close", 100);
        public readonly UpdateBar Bar = new UpdateBar();
        readonly ZoneMap map;
        readonly TabMark mark = new TabMark(); readonly List<Tab> tabs = new List<Tab>(); readonly List<Stack> pages = new List<Stack>();
        Config work;
        Preset startedWith; string clean;   // the preset and all settings as last saved
        bool loading = true;
        readonly Overlay overlay = new Overlay();
        readonly SnapLight light = new SnapLight();
        readonly Timer previewEnd = new Timer { Interval = 1500 }, savedEnd = new Timer { Interval = 1500 };
        readonly Func<IntPtr, List<RECT>> zonesAround;
        public Config Result; public bool Switched;   // what Save hands over, and whether it is about another preset
        public Func<Config> Use;                      // saves Result and starts using it; returns what is in use now, or null when that failed
        public Action<Config> Edit = delegate { };    // opens the zone editor, which ends with ZonesDone
        public Action<bool> Recording = delegate { }; // a shortcut box has the keyboard, so shortcuts must not run
        public bool SignIn { get { return signIn.Checked; } set { signIn.Checked = value; } }
        public bool Unsaved { get { return Print() != clean; } }

        static Field Entry(string label) { var f = new Field(label) { Size = new Size(U(180), U(34)) }; f.Box.MaxLength = 40; return f; }
        static KeyBtn Keys(string label, bool optional) { return new KeyBtn(label) { Size = new Size(U(180), U(34)), Optional = optional }; }
        static Switch Toggle(string label) { return new Switch(label); }
        static Slider Percent(string label, int least) { return new Slider(label, least) { Size = new Size(U(230), U(30)) }; }
        static Pick List(string label) { return new Pick(label) { Size = new Size(U(180), U(34)) }; }
        static Btn Button(string text, int width) { return new Btn { Text = text, Size = new Size(U(width), U(34)) }; }
        // Puts controls next to each other so that they count as one.
        static Control Beside(params Control[] all) { var p = new Side { Size = new Size(all.Sum(c => c.Width) + U(8) * (all.Length - 1), all.Max(c => c.Height)) }; p.Controls.AddRange(all); return p; }
        class Side : Panel { protected override void OnLayout(LayoutEventArgs e) { base.OnLayout(e); int x = 0; foreach (Control c in Controls) { c.Location = new Point(x, (Height - c.Height) / 2); x += c.Width + U(8); } } }
        static Label Heading(string text) { return new Heading { Text = text, Height = U(28), Font = Theme.Letter(11.5, true) }; }

        public SettingsForm(Config c, bool startsAtSignIn, Func<IntPtr, List<RECT>> zonesAround) : base("ZoneKeeper", 800, 802, true)
        {
            this.zonesAround = zonesAround; work = c.Clone(); startedWith = work.Current;
            SuspendLayout();
            hotkey.Shortcut = c.Hotkey; openKey.Shortcut = c.OpenHotkey; gap.Width = U(62); gap.Box.Text = c.Gap.ToString(); gap.Box.TextAlign = HorizontalAlignment.Center; gap.Box.MaxLength = 3;
            open.Checked = c.OpenAppsAtStart; signIn.Checked = startsAtSignIn; drag.Checked = c.ShiftDrag; arrows.Checked = c.WinArrows; putBack.Checked = c.PutBack; dynamic.Checked = c.DynamicZones; effect.Checked = c.SnapEffect; tidy.Checked = c.TidySwitch; theme.Checked = Theme.Dark;
            color.Color = Overlay.ColorOf(c); opacity.Value = c.HighlightOpacity; reach.Value = c.SnapReach; bright.Value = c.SnapBrightness;
            dragStyle.Items.AddRange(Overlay.Titles); dragStyle.SelectedIndex = Array.IndexOf(Overlay.Styles, c.DragStyle);
            corners.Items.AddRange(new[] { "Square", "Rounded" }); corners.SelectedIndex = c.RoundCorners ? 1 : 0;
            snapStyle.Items.AddRange(SnapLight.Titles); snapStyle.SelectedIndex = Array.IndexOf(SnapLight.Styles, c.SnapStyle);

            var edit = Button("Edit zones", 128); var edit2 = Button("Edit zones", 128); var add = Button("New", 70); var less = Button("\u2212", 36); var more = Button("+", 36);
            less.AccessibleName = "Smaller gap"; more.AccessibleName = "Larger gap";

            map = new ZoneMap(() => work.Current, () => work.RoundCorners);
            var general = new Card(map, U(230));
            general.Add("Zones and apps", "Split your monitors into zones and choose an app for each one", edit);
            Says(hotkey, general.Add("Snap apps to zones", "Moves the apps that are already open to their assigned zones", hotkey));
            Says(openKey, general.Add("Open missing apps", "Opens your apps that are closed, then moves all of them to their zones", openKey));
            Page("General").Add(general, true);

            var presets = new Card(); var switching = new Card(); var presetPage = Page("Workspaces");
            presets.Add("Current workspace", "Each workspace has its own zones and apps", Beside(preset, add));
            presets.Add("Name", "Shown here and in the tray menu", presetName);
            Says(presetKey, presets.Add("Shortcut", "Switches to this workspace from anywhere", presetKey));
            presets.Add("Zones and apps", "Choose the zones and apps of this workspace", edit2);
            presets.Add("Delete this workspace", "Removes its zones and shortcut but leaves your apps alone", removePreset);
            switching.Add(tidy.AccessibleName, "They stay open, and come back when you switch back", tidy);
            presetPage.Add(Heading("Create workspaces for different situations")); presetPage.Add(presets); presetPage.Add(Heading("When you switch workspaces")); presetPage.Add(switching);

            var dragging = new Card(); var snapping = new Card(); var effects = Page("Effects");
            dragging.Add("Highlight style", "How a zone lights up while you Shift+drag a window over it", dragStyle);
            dragging.Add("Color", "Used for the zone highlight and for the snap effect", color);
            dragging.Add("Opacity", "How strongly the zone is filled, with only the outline left at 0%", opacity);
            snapping.Add("Show an effect", "Plays a short light when a window lands in its zone", effect);
            snapping.Add("Effect style", "Press Play to see it in the zone behind this window", Beside(play, snapStyle));
            snapping.Add("Reach", "How far the effect travels along the zone", reach);
            snapping.Add("Brightness", "How bright the effect is", bright);
            effects.Add(Heading("While dragging")); effects.Add(dragging); effects.Add(Heading("When a window snaps")); effects.Add(snapping);

            var starting = new Card(); var windows = new Card(); var moving = new Card(); var prefs = Page("Preferences");
            starting.Add(signIn.AccessibleName, "Runs quietly in the background as soon as Windows starts", signIn);
            starting.Add(open.AccessibleName, "Opens the apps in your zones one at a time, if they are closed", open);
            moving.Add(drag.AccessibleName, "Hold Shift while dragging (switch off PowerToys FancyZones first)", drag);
            moving.Add(arrows.AccessibleName, "Moves the active window to the next zone, instead of half the screen", arrows);
            moving.Add(putBack.AccessibleName, "Also after a graphics driver update, if they were in their zones", putBack);
            windows.Add(dynamic.AccessibleName, "Resize a window and its neighbors resize with it, until you snap apps to zones again", dynamic);
            windows.Add("Gap between windows", "Empty space between the windows in your zones, in pixels", Beside(less, gap, more));
            if (Config.CanRound) windows.Add("Window corners", "The shape of the corners of windows in your zones", corners);
            prefs.Add(Heading("Starting up")); prefs.Add(starting); prefs.Add(Heading("Moving windows")); prefs.Add(moving); prefs.Add(Heading("Windows in zones")); prefs.Add(windows);

            mark.MouseDown += (s, e) => { foreach (var t in tabs) if (e.X + mark.Left >= t.Left && e.X + mark.Left < t.Right) t.Checked = true; };
            Controls.Add(mark); mark.BringToFront(); save.Primary = true; cancel.Click += delegate { Close(); }; Controls.Add(theme); Controls.Add(Bar); Bar.May = MayRestart; Controls.Add(cancel); Controls.Add(save); AcceptButton = save; CancelButton = cancel;

            Use = () => Result; Reload(work);

            save.Click += delegate { if (Collect()) Keep(); };
            edit.Click += delegate { EditZones(); }; edit2.Click += delegate { EditZones(); }; map.Click += delegate { EditZones(); };
            less.Click += delegate { gap.Box.Text = Math.Max(0, Gap() - 1).ToString(); }; more.Click += delegate { gap.Box.Text = Math.Min(100, Gap() + 1).ToString(); };
            gap.Box.KeyPress += (s, e) => { if (!char.IsControl(e.KeyChar) && !char.IsDigit(e.KeyChar)) e.Handled = true; };
            corners.Picked += delegate { work.RoundCorners = corners.SelectedIndex == 1; map.Invalidate(); ShowDrag(); };
            preset.Picked += delegate { work.ActivePreset = preset.SelectedIndex; LoadPreset(); };
            presetName.Box.TextChanged += delegate { if (loading) return; work.Current.Name = presetName.Box.Text; preset.Items[preset.SelectedIndex] = presetName.Box.Text; preset.SelectedIndex = preset.SelectedIndex; };
            presetKey.Changed += delegate { work.Current.Hotkey = presetKey.Shortcut; };
            add.Click += delegate
            {
                Preset copy = work.Clone().Current; copy.Name = "New workspace"; copy.Hotkey = "";   // starts as a copy, which is quicker to adjust than an empty one
                work.Presets.Add(copy); preset.Items.Add(copy.Name); preset.Choose(work.Presets.Count - 1);
                presetName.Box.Focus(); presetName.Box.SelectAll();
            };
            removePreset.Click += delegate
            {
                int gone = work.ActivePreset; work.Presets.RemoveAt(gone); work.ActivePreset = Math.Max(0, gone - 1);
                preset.Items.RemoveAt(gone); LoadPreset(); Touched();
            };

            theme.CheckedChanged += delegate { work.Theme = theme.Checked ? "dark" : "light"; Restyle(); };
            color.Click += delegate { PickColor(); };
            opacity.Changed += ShowDrag; dragStyle.Picked += ShowDrag;
            reach.Changed += ShowSnap; bright.Changed += ShowSnap; snapStyle.Picked += ShowSnap; play.Click += delegate { ShowSnap(); };
            effect.CheckedChanged += delegate { EffectRows(); if (effect.Checked) ShowSnap(); };
            previewEnd.Tick += delegate { previewEnd.Stop(); overlay.HideZone(); };
            savedEnd.Tick += delegate { savedEnd.Stop(); save.Text = "Save"; TopMost = false; };
            foreach (var s in new[] { open, signIn, drag, arrows, putBack, dynamic, effect, tidy, theme }) s.CheckedChanged += delegate { Touched(); };
            foreach (var s in new[] { opacity, reach, bright }) s.Changed += Touched;
            foreach (var p in new[] { preset, dragStyle, snapStyle, corners }) p.Picked += Touched;
            foreach (var f in new[] { gap, presetName }) f.Box.TextChanged += delegate { Touched(); };
            foreach (var k in new[] { hotkey, openKey, presetKey }) { k.Changed += Touched; k.Recording = busy => Recording(busy); }
            FormClosed += delegate { previewEnd.Dispose(); savedEnd.Dispose(); overlay.Dispose(); light.Dispose(); };
            EffectRows(); Theme.Apply(this); ResumeLayout(true);
        }

        static void Says(KeyBtn keys, Label hint) { string usual = hint.Text; keys.Told = s => hint.Text = s ?? usual; }

        Stack Page(string title)
        {
            var page = new Stack { Visible = pages.Count == 0, AccessibleName = title };
            var tab = new Tab(title) { Checked = pages.Count == 0, Size = new Size(Theme.Wide(title, Font) + 2 * U(13), HeadH - 2) };
            tab.CheckedChanged += delegate { if (tab.Checked) AtOnce(() => { foreach (var p in pages) p.Visible = p == page; }); if (tab.Checked) Mark(true); };
            tabs.Add(tab); pages.Add(page); Controls.Add(tab); Controls.Add(page);
            return page;
        }

        public void Go(string tab) { foreach (var t in tabs) if (t.Text == tab) t.Checked = true; }
        void Mark(bool glide) { var t = tabs.FirstOrDefault(o => o.Checked); if (t != null) mark.Go(t.Left + t.Width / 2 - mark.Left, glide); }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e); if (save == null || pages == null) return;
            // The light/dark switch is exactly above the other switches.
            int wide = ClientSize.Width, high = ClientSize.Height, x = Pad - U(13), top = CapH + HeadH + U(18);
            foreach (var t in tabs) { t.Location = new Point(x, CapH); x += t.Width; }
            if (tabs.Count > 0) { var was = mark.Bounds; mark.SetBounds(tabs[0].Left, CapH + HeadH - U(15), x - tabs[0].Left, U(12)); if (mark.Bounds != was) Mark(false); }   // changing pages also comes here, and then it should glide
            theme.Location = new Point(wide - Pad - Card.Pad - theme.Width, CapH + (HeadH - theme.Height) / 2);
            foreach (var p in pages) p.SetBounds(Pad, top, wide - 2 * Pad, Math.Max(1, high - FootH - U(18) - top));
            save.Location = new Point(wide - Pad - save.Width, high - FootH + (FootH - save.Height) / 2); cancel.Location = new Point(save.Left - U(10) - cancel.Width, save.Top); Bar.SetBounds(Pad, save.Top, cancel.Left - U(16) - Pad, save.Height);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using (var p = new Pen(Theme.Line)) foreach (int y in new[] { CapH + HeadH, ClientSize.Height - FootH }) e.Graphics.DrawLine(p, 0, y, Width, y);
        }

        // An update starts ZoneKeeper again, and changes that are not saved would be gone.
        bool MayRestart()
        {
            if (!Unsaved) return true;
            using (var q = new Ask("Install without saving?", "The changes you made in Settings\nare not saved yet.", "Install", "Go back") { Home = Bounds }) return q.ShowDialog(this) == DialogResult.OK;
        }

        void Restyle() { Theme.Use(work.Theme); color.Color = Overlay.ColorOf(work); AtOnce(() => Theme.Apply(this)); Outline(); }

        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            if (m.Msg == 0x007E && map != null) map.Invalidate();   // monitors were added, removed or moved
        }

        void EffectRows() { snapStyle.Enabled = play.Enabled = reach.Enabled = bright.Enabled = effect.Checked; }
        int Gap() { int n; return int.TryParse(gap.Box.Text, out n) ? Math.Max(0, Math.Min(100, n)) : 0; }

        void LoadPreset()
        {
            loading = true;
            preset.SelectedIndex = work.ActivePreset; presetName.Box.Text = work.Current.Name; presetKey.Shortcut = work.Current.Hotkey; removePreset.Enabled = work.Presets.Count > 1; map.Invalidate();
            loading = false;
        }

        void PickColor()
        {
            string before = work.HighlightColor;
            Action<string> use = c => { work.HighlightColor = c; color.Color = Overlay.ColorOf(work); color.Invalidate(); Touched(); ShowDrag(); };
            using (var d = new ColorPicker(before, use) { Home = Bounds }) if (d.ShowDialog(this) != DialogResult.OK) use(before);
        }

        // Everything as it is set in this window now.
        void Read() { work.Hotkey = hotkey.Shortcut; work.OpenHotkey = openKey.Shortcut; work.Gap = Gap(); work.OpenAppsAtStart = open.Checked; work.ShiftDrag = drag.Checked; work.WinArrows = arrows.Checked; work.PutBack = putBack.Checked; work.DynamicZones = dynamic.Checked; work.TidySwitch = tidy.Checked; ReadEffects(); }
        string Print() { Read(); return new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(work) + signIn.Checked; }
        void Touched()
        {
            if (loading) return;
            if (savedEnd.Enabled) save.Text = "Save";
            cancel.Text = Unsaved ? "Cancel" : "Close"; cancel.Update();   // in the same frame as the change
        }

        // Shows other settings, for example after they were tidied up on saving.
        public void Reload(Config c)
        {
            work = c.Clone(); startedWith = work.Current; loading = true;
            hotkey.Shortcut = work.Hotkey; openKey.Shortcut = work.OpenHotkey; gap.Box.Text = work.Gap.ToString();
            preset.Items.Clear(); foreach (var p in work.Presets) preset.Items.Add(p.Name);
            LoadPreset(); clean = Print(); Touched();
        }

        // False when something has to be changed first.
        bool Collect()
        {
            var twice = work.Presets.Select(p => p.Hotkey).Concat(new[] { hotkey.Shortcut, openKey.Shortcut }).Where(k => k.Length > 0).GroupBy(k => k).FirstOrDefault(g => g.Count() > 1);
            if (twice != null) { MessageBox.Show(this, twice.Key + " is used twice. Give each action its own shortcut.", Text); return false; }
            Read(); Result = work.Clone(); Switched = work.Current != startedWith;
            return true;
        }

        // The window stays open, and in front while windows move to their zones.
        void Keep()
        {
            var now = Use(); if (now == null) return;
            Reload(now); save.Text = "Saved"; TopMost = true; savedEnd.Stop(); savedEnd.Start();
        }

        public void EditZones() { if (Collect()) Edit(Result); }
        public void ZonesDone(Config c) { if (c != null) { work = c.Clone(); Result = c; Keep(); map.Invalidate(); Touched(); } Activate(); }   // null = cancelled; changes made here are still here

        void ReadEffects()
        {
            work.HighlightOpacity = opacity.Value; work.DragStyle = Overlay.Styles[dragStyle.SelectedIndex];
            work.SnapEffect = effect.Checked; work.SnapStyle = SnapLight.Styles[snapStyle.SelectedIndex]; work.SnapReach = reach.Value; work.SnapBrightness = bright.Value;
        }

        // The real highlight or effect, in the zone behind this window.
        RECT? Behind()
        {
            var zones = Visible ? zonesAround(Handle) : new List<RECT>();
            return zones.Count == 0 ? (RECT?)null : zones[Math.Max(0, Zones.At(zones, Left + Width / 2, Top + Height / 2))];
        }
        void ShowDrag() { var z = Behind(); if (z == null) return; ReadEffects(); overlay.ShowZone(z.Value, work, Handle); previewEnd.Stop(); previewEnd.Start(); }
        void ShowSnap() { var z = Behind(); if (z == null) return; ReadEffects(); light.Play(z.Value, work, Handle); }
    }

    // Choose a color by eye, by code or from a few good ones, or follow Windows.
    public class ColorPicker : Window
    {
        static readonly string[] Good = { "#FF8C00", "#E8483F", "#E3478C", "#9B5DE5", "#3D7DFF", "#12A5C8", "#1FA971", "#8A929E" };
        readonly Plane board = new Plane("Saturation and brightness"), hues = new Plane("Hue"); readonly Field code = new Field("Color code"); readonly Panel sample = new Panel();
        readonly Switch follow = new Switch("Use my Windows accent color"); readonly Label followText = new Label { Text = "Use my Windows accent color", TextAlign = ContentAlignment.MiddleLeft };
        readonly List<Swatch> ready = new List<Swatch>(); readonly Btn ok = new Btn { Text = "Use color", Primary = true }, cancel = new Btn { Text = "Cancel" };
        readonly Action<string> live; double h, s, v; bool filling;

        // current and the reported value: "#RRGGBB", or empty to follow Windows
        public ColorPicker(string current, Action<string> live) : base("Choose a color", 400, 520, false)
        {
            this.live = live; ShowInTaskbar = false; SuspendLayout();
            foreach (string c in Good) { var b = new Swatch { Color = ColorTranslator.FromHtml(c), AccessibleName = c }; string pick = c; b.Click += delegate { Take(ColorTranslator.FromHtml(pick)); }; ready.Add(b); }
            ok.DialogResult = DialogResult.OK; cancel.DialogResult = DialogResult.Cancel; AcceptButton = ok; CancelButton = cancel; code.Box.MaxLength = 7; code.Box.TextAlign = HorizontalAlignment.Center;
            Controls.AddRange(new Control[] { board, hues }); Controls.AddRange(ready.ToArray()); Controls.AddRange(new Control[] { sample, code, followText, follow, cancel, ok });

            board.Draw = (g, r) =>
            {
                using (var b = new SolidBrush(ToColor(h, 1, 1))) g.FillRectangle(b, r);
                using (var b = new LinearGradientBrush(new Rectangle(r.X - 1, r.Y, r.Width + 2, r.Height), Color.White, Color.FromArgb(0, 255, 255, 255), 0f)) g.FillRectangle(b, r);
                using (var b = new LinearGradientBrush(new Rectangle(r.X, r.Y - 1, r.Width, r.Height + 2), Color.FromArgb(0, 0, 0, 0), Color.Black, 90f)) g.FillRectangle(b, r);
            };
            hues.Draw = (g, r) =>
            {
                using (var b = new LinearGradientBrush(new Rectangle(r.X - 1, r.Y, r.Width + 2, r.Height), Color.Red, Color.Red, 0f))
                { b.InterpolationColors = new ColorBlend { Colors = Enumerable.Range(0, 7).Select(i => ToColor(i * 60, 1, 1)).ToArray(), Positions = Enumerable.Range(0, 7).Select(i => i / 6f).ToArray() }; g.FillRectangle(b, r); }
            };
            board.Moved = (x, y) => { s = x; v = 1 - y; Changed(); }; hues.Moved = (x, y) => { h = Math.Min(359.9, x * 360); Changed(); };
            sample.Paint += (o, e) => { e.Graphics.Clear(BackColor); Theme.Round(e.Graphics, sample.ClientRectangle, U(6), Now, Theme.Line); };
            code.Box.TextChanged += delegate { string t = "#" + code.Box.Text.TrimStart('#'); if (!filling && Regex.IsMatch(t, "^#[0-9A-Fa-f]{6}$")) Take(ColorTranslator.FromHtml(t), false); };
            follow.CheckedChanged += delegate { if (filling) return; if (follow.Checked) { Set(Overlay.WindowsAccent()); Show(true); live(""); } else Changed(); };

            Set(current.Length == 0 ? Overlay.WindowsAccent() : ColorTranslator.FromHtml(current)); Show(true); filling = true; follow.Checked = current.Length == 0; filling = false;
            Theme.Apply(this); ResumeLayout(true);
        }

        Color Now { get { return ToColor(h, s, v); } }
        void Set(Color c) { double was = h; FromColor(c, out h, out s, out v); if (s == 0) h = was; }
        void Take(Color c, bool writeCode = true) { Set(c); Changed(writeCode); }
        void Changed(bool writeCode = true) { filling = true; follow.Checked = false; filling = false; Show(writeCode); live(Html(Now)); }
        void Show(bool writeCode)
        {
            board.At = new PointF((float)s, (float)(1 - v)); hues.At = new PointF((float)(h / 360), .5f); board.Ink = Now; hues.Ink = ToColor(h, 1, 1); board.Invalidate(); hues.Invalidate(); sample.Invalidate();
            if (writeCode) { filling = true; code.Box.Text = Html(Now); filling = false; }
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e); if (ok == null || ready == null || ready.Count == 0) return;
            int p = U(24), wide = ClientSize.Width - 2 * p, y = CapH + U(4), each = U(34);
            board.SetBounds(p, y, wide, U(200)); y += U(214); hues.SetBounds(p, y, wide, U(24)); y += U(40);
            for (int i = 0; i < ready.Count; i++) ready[i].SetBounds(p + i * (wide - each) / (ready.Count - 1), y, each, each); y += U(50);
            sample.SetBounds(p, y, wide - U(142), U(36)); code.SetBounds(p + wide - U(130), y, U(130), U(36)); y += U(50);
            follow.Location = new Point(p + wide - follow.Width, y + U(4)); followText.SetBounds(p - 3, y, wide - follow.Width - U(8), U(32));
            int foot = ClientSize.Height - U(20) - U(36); ok.SetBounds(p + wide - U(120), foot, U(120), U(36)); cancel.SetBounds(ok.Left - U(110), foot, U(100), U(36));
        }

        public static string Html(Color c) { return "#" + (c.ToArgb() & 0xFFFFFF).ToString("X6"); }
        // Hue 0..360, saturation and brightness 0..1.
        public static Color ToColor(double hue, double sat, double val)
        {
            Func<double, int> part = n => { double k = (n + hue / 60) % 6; return (int)Math.Round(255 * (val - val * sat * Math.Max(0, Math.Min(1, Math.Min(k, 4 - k))))); };
            return Color.FromArgb(part(5), part(3), part(1));
        }
        public static void FromColor(Color c, out double hue, out double sat, out double val) { int max = Math.Max(c.R, Math.Max(c.G, c.B)), min = Math.Min(c.R, Math.Min(c.G, c.B)); hue = c.GetHue(); val = max / 255.0; sat = max == 0 ? 0 : 1 - (double)min / max; }

        // An area to pick a point in, with the mouse or the arrow keys.
        class Plane : Draggable
        {
            public Action<Graphics, Rectangle> Draw; public Action<double, double> Moved; public PointF At; public Color Ink;
            public Plane(string label) { AccessibleName = label; AccessibleRole = AccessibleRole.Slider; Cursor = Cursors.Cross; TabStop = true; SetStyle(ControlStyles.Selectable | ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true); }
            bool Flat { get { return Height < Width / 4; } }
            void Go(double x, double y) { Moved(Math.Max(0, Math.Min(1, x)), Math.Max(0, Math.Min(1, y))); }
            protected override void OnMouseDown(MouseEventArgs e) { Focus(); Dragging = e.Button == MouseButtons.Left; if (Dragging) Go((double)e.X / Width, (double)e.Y / Height); }
            protected override void OnMouseMove(MouseEventArgs e) { if (Dragging) Go((double)e.X / Width, (double)e.Y / Height); }
            protected override bool IsInputKey(Keys k) { return k == Keys.Left || k == Keys.Right || k == Keys.Up || k == Keys.Down || base.IsInputKey(k); }
            protected override void OnKeyDown(KeyEventArgs e)
            {
                float x = e.KeyCode == Keys.Left ? -.01f : e.KeyCode == Keys.Right ? .01f : 0, y = e.KeyCode == Keys.Up ? -.01f : e.KeyCode == Keys.Down ? .01f : 0;
                if (x != 0 || (y != 0 && !Flat)) Go(At.X + x, At.Y + y); base.OnKeyDown(e);
            }
            protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
            protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics; Draw(g, ClientRectangle); Theme.Corners(g, ClientRectangle, U(Flat ? 6 : 8), Parent.BackColor); g.SmoothingMode = SmoothingMode.AntiAlias;
                float r = Flat ? Height / 2f - 2 : U(9), x = Math.Max(r + 1, Math.Min(Width - r - 2, At.X * Width)), y = Math.Max(r + 1, Math.Min(Height - r - 2, At.Y * Height));
                using (var b = new SolidBrush(Ink)) g.FillEllipse(b, x - r, y - r, 2 * r, 2 * r);
                using (var dark = new Pen(Color.FromArgb(120, 0, 0, 0), U(4))) using (var white = new Pen(Color.White, U(Focused ? 3 : 2))) { g.DrawEllipse(dark, x - r, y - r, 2 * r, 2 * r); g.DrawEllipse(white, x - r, y - r, 2 * r, 2 * r); }
            }
        }
    }

    // The version at the bottom of Settings: a quiet button that says what it does when pointed at. The old text goes before the new one comes, and nothing slides, so the words never seem to be at different heights.
    public class VersionBtn : Btn
    {
        enum Face { Version, Check, Note }   // Note: something it says for a while
        Face now, next; double seen = 1, fill, turn, last, spin; string say = ""; bool holding, busy; readonly Beat beat; readonly Timer note = new Timer { Interval = 3000 };   // seen: how much of the text shows, fill: of the background, turn: how far the arrow has turned
        Font measured; readonly Dictionary<string, Rectangle> inks = new Dictionary<string, Rectangle>();
        public VersionBtn() { Font = Theme.Letter(9.75); AccessibleName = Words(Face.Version) + ". " + Words(Face.Check); beat = new Beat(this, Frame); note.Tick += delegate { Free(); }; }
        protected override void Dispose(bool disposing) { beat.Stop(); if (disposing) note.Dispose(); base.Dispose(disposing); }

        string Words(Face f) { return f == Face.Version ? "Version " + Config.Version : f == Face.Check ? "Check for updates" : say; }
        public string Shown { get { return Words(now); } }
        bool Lit { get { return Over || Focused && ShowFocusCues; } }
        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); Look(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); Look(); }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Look(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Look(); }
        protected override void OnClick(EventArgs e) { if (!holding) base.OnClick(e); }
        // ms: for how long; 0 = until Free, with the arrow turning
        public void Say(string text, int ms) { say = text; holding = true; busy = ms == 0; note.Stop(); if (ms > 0) { note.Interval = ms; note.Start(); } AccessibleDescription = text; Look(); }
        public void Free() { note.Stop(); holding = busy = false; AccessibleDescription = null; Look(); }

        void Look()
        {
            next = holding ? Face.Note : Lit ? Face.Check : Face.Version;
            if (!Layered.Smooth || !IsHandleCreated) { now = next; seen = turn = 1; fill = Lit || holding ? 1 : 0; Invalidate(); return; }
            if (!beat.Running) last = 0; beat.Start();
        }
        void Frame()
        {
            double t = beat.Clock.Elapsed.TotalMilliseconds, dt = Math.Min(50, t - last); last = t; int goal = Lit || holding ? 1 : 0; spin = busy ? spin + dt * .4 : 0;
            if (now != next) { seen -= dt / 80; if (seen <= 0) { seen = turn = 0; now = next; } } else { seen = Math.Min(1, seen + dt / 140); turn = Math.Min(1, turn + dt / 400); }
            fill = goal > fill ? Math.Min(goal, fill + dt / 160) : Math.Max(goal, fill - dt / 160); Invalidate(); Update();
            if (now == next && seen == 1 && turn == 1 && fill == goal && !busy) beat.Stop();
        }

        static Color Mix(Color a, Color b, double t) { return Color.FromArgb((int)Math.Round(a.R + (b.R - a.R) * t), (int)Math.Round(a.G + (b.G - a.G) * t), (int)Math.Round(a.B + (b.B - a.B) * t)); }
        // What is really seen of a text, when it is drawn at 0,0. Windows leaves room above for accents, and uneven room beside the letters.
        Rectangle Seen(string text)
        {
            Rectangle r; if (measured != Font) { inks.Clear(); measured = Font; } if (inks.TryGetValue(text, out r)) return r;
            using (var b = new Bitmap(Theme.Wide(text, Font) + Theme.U(8), Theme.U(40))) using (var g = Graphics.FromImage(b))
            {
                g.Clear(Color.Black); TextRenderer.DrawText(g, text, Font, Point.Empty, Color.White, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix); int left = b.Width, top = b.Height, right = 0, bottom = 0;
                for (int y = 0; y < b.Height; y++) for (int x = 0; x < b.Width; x++) if (b.GetPixel(x, y).G > 100) { left = Math.Min(left, x); right = Math.Max(right, x + 1); top = Math.Min(top, y); bottom = Math.Max(bottom, y + 1); }
                return inks[text] = Rectangle.FromLTRB(left, top, right, bottom);
            }
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.Clear(Parent.BackColor); Color back = Mix(Parent.BackColor, Theme.Field, fill), ink = Mix(back, Mix(Theme.Dim, Theme.Text, fill), seen);
            Theme.Round(g, ClientRectangle, Height / 5f, back, Focused && ShowFocusCues ? Theme.Accent : Theme.Line);
            // The middle of the capitals is the middle of the button, and of the arrow.
            string text = Words(now); Rectangle seenText = Seen(text), caps = Seen("V"); float s = now == Face.Check || now == Face.Note && busy ? Theme.U(14) / 16f : 0, wide = 12.6f * s, gap = s > 0 ? Theme.U(9) : 0, x = (Width - wide - gap - seenText.Width) / 2f; int y = (int)Math.Round(Height / 2.0 - (caps.Top + caps.Bottom) / 2.0);
            TextRenderer.DrawText(g, text, Font, new Point((int)Math.Round(x + wide + gap) - seenText.Left, y), ink, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix); if (s == 0) return;
            Theme.Smoothly(g, () =>
            {
                g.TranslateTransform(x + wide / 2, y + (caps.Top + caps.Bottom) / 2f); g.RotateTransform((float)(spin - 120 * Math.Pow(1 - turn, 3))); g.ScaleTransform(s, s);
                using (var p = new Pen(ink, 1.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round }) { g.DrawArc(p, -5.5f, -5.5f, 11, 11, 0, 313); g.DrawLines(p, new[] { new PointF(5.5f, -6.2f), new PointF(5.5f, -3.5f), new PointF(2.8f, -3.5f) }); }
            });
        }
    }
}
