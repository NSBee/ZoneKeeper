using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace ZoneKeeper
{
    // Resizes the windows on both sides of a line while the mouse pulls it. What is seen are the windows themselves, at their real size, all the time.
    // Without a gap nothing may show between them, although every app takes its own time: the side that grows goes first, behind the other one, and the side that
    // shrinks only gives way to what has been filled already. The line with the handle lies where they meet.
    // The form itself cannot be seen. It keeps the mouse, so that no app reacts to it meanwhile.
    public class Stage : Form
    {
        public class Line
        {
            public bool Rows; public RECT At; public int Most;   // At: without thickness, where the mouse wants it; Most: how far it can go to the right or down
            public int Seam, Goal; public bool Known, Grows, Sorted, Covered; public double Pace; public long PacedAt, TurnedAt;   // Seam: how far the shrinking side has given way; Goal: where it is going; Grows: to the right or down; Sorted: the side that shrinks is in front, if Covered; Pace: of the mouse, in pixels per ms
            public void Go(Line o, long now)
            {
                Seam = o.Seam; Goal = o.Goal; Known = o.Known; Grows = o.Grows; Sorted = o.Sorted; Covered = o.Covered; TurnedAt = o.TurnedAt; double ms = Math.Max(1, now - o.PacedAt), step = Rows ? At.Top - o.At.Top : At.Left - o.At.Left; Pace = o.Pace + (step / ms - o.Pace) * Math.Min(1, ms / 60); PacedAt = now;
            }
        }

        // The line or its handle: one color with a thin dark edge, so that it can be seen on any app.
        class Mark : Layered
        {
            public Mark(int w, int h, Func<double, double, double> far, double edge, Color c)   // far: how far a pixel lies outside the shape
            {
                if (!Canvas(w, h)) return; var row = new int[w];
                for (int y = 0; y < h; y++) { for (int x = 0; x < w; x++) row[x] = Dot(far(x + .5, y + .5), edge, c); Put(row, 0, 0, y, w); }
            }
            static int Dot(double far, double edge, Color c)
            {
                double inside = Math.Max(0, Math.Min(1, .5 - far)), dark = .35 * Math.Max(0, Math.Min(1, 1 - far / edge)) * (1 - inside); return Pixel(inside, c) + (Pixel(dark, Color.Black) & unchecked((int)0xFF000000));
            }
            public void Place(int x, int y, int w, int h, double alpha, IntPtr before) { if (w < 1 || h < 1) { w = h = 1; alpha = 0; } Present(x, y, w, h, alpha); if (Visible) return; Show(); Native.SetWindowPos(Handle, before, 0, 0, 0, 0, 0x13); }
            protected override void Frame() { }
        }

        class Edge { public long Until; public RECT At; }
        class Actor
        {
            public IntPtr Window; public int Zone, Draws; public RECT Pane, Now, Asked; public long AskedAt = -1000; public readonly List<Edge> Had = new List<Edge>();   // Pane: its zone; Had: where it was shortly before; Draws: what it needs to draw itself after its window has grown, in ms
        }

        const int SlowMs = 50, StuckMs = 300, LineIn = 70, LineOut = 130;
        public static int DrawMs = 120;   // of apps that do not wait for their own drawing, such as Steam. Browsers, and apps made like one, do
        readonly RECT area; readonly int gap; readonly bool round, touch;   // touch: there is no gap
        readonly Color color; readonly double scale; readonly List<Actor> actors = new List<Actor>();
        readonly Beat beat; readonly Stopwatch clock = Stopwatch.StartNew(); readonly Action frame; Action done; long shownAt, closedAt; bool closing, settled, gone, lowered;
        List<Line> lines = new List<Line>(); readonly List<Mark> bars = new List<Mark>(); Mark knob; int thick, knobWide, knobHigh; IntPtr under;

        // windows: every window at the line, and its zone
        public Stage(RECT area, IEnumerable<KeyValuePair<IntPtr, int>> windows, IList<RECT> zones, bool round, int gap, int cursor, Color color, double scale, Action frame)
        {
            this.area = area; this.round = round; this.gap = gap; touch = gap == 0; this.color = color; this.scale = scale; this.frame = frame;
            FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; StartPosition = FormStartPosition.Manual; AutoScaleMode = AutoScaleMode.None; BackColor = Color.Black; Opacity = .005;   // the least that still keeps the mouse
            beat = new Beat(this, Frame); var force = Handle; Native.SetWindowPos(Handle, IntPtr.Zero, area.Left, area.Top, area.Width, area.Height, 0x14); Cursor = new Cursor(Native.LoadCursor(IntPtr.Zero, (IntPtr)cursor));
            foreach (var w in windows) { RECT c = Wnd.Content(w.Key); actors.Add(new Actor { Window = w.Key, Zone = w.Value, Pane = zones[w.Value], Now = c, Asked = c, Draws = Wnd.ClassOf(w.Key).StartsWith("Chrome_WidgetWin") ? 0 : DrawMs }); }
            beat.Start();
        }
        protected override bool ShowWithoutActivation { get { return true; } }
        protected override CreateParams CreateParams { get { var p = base.CreateParams; p.ExStyle |= 0x08000000 | 0x80; return p; } }   // no-activate, tool window

        public bool Showing, Escaped;
        public long Age { get { return clock.ElapsedMilliseconds; } }
        public static bool Off;   // for tests: Windows resizes the window, and its neighbours only follow
        public static Action<string> Did = delegate { };   // for tests: what happened, as it happens

        public void Start()
        {
            double half = Math.Max(1.5, 2 * scale), edge = 1.5 * scale; thick = 2 * (int)Math.Ceiling(half + edge);
            foreach (var l in lines) for (int i = 0; i < 2; i++) { bool rows = l.Rows; bars.Add(new Mark(rows ? area.Width : thick, rows ? thick : area.Height, (x, y) => Math.Abs((rows ? y : x) - thick / 2) - half, edge, color)); }
            // The handle: a pill along the line, or a dot where two lines meet. Its picture has the piece of the line in it, and the line leaves that place free: so nothing lies on top of each other, and all of it fades as one.
            double big = (lines.Count > 1 ? 8 : 5) * scale, reach = lines.Count > 1 ? 0 : 20 * scale; bool level = lines[0].Rows; int across = 2 * (int)Math.Ceiling(big + edge), along = across + 2 * (int)reach; knobWide = level ? along : across; knobHigh = level ? across : along;
            var at = new Point(lines.Where(l => !l.Rows).Select(l => l.At.Left).FirstOrDefault(), lines.Where(l => l.Rows).Select(l => l.At.Top).FirstOrDefault());
            knob = new Mark(knobWide, knobHigh, (x, y) =>
            {
                double u = x - knobWide / 2, w = y - knobHigh / 2, far = level ? Math.Sqrt(Math.Pow(Math.Max(0, Math.Abs(u) - reach), 2) + w * w) - big : Math.Sqrt(u * u + Math.Pow(Math.Max(0, Math.Abs(w) - reach), 2)) - big;
                // Where two lines meet, one of them may end there.
                foreach (var l in lines) if (lines.Count == 1 || (l.Rows ? u < 0 ? l.At.Left < at.X - knobWide : l.At.Right > at.X + knobWide : w < 0 ? l.At.Top < at.Y - knobHigh : l.At.Bottom > at.Y + knobHigh)) far = Math.Min(far, Math.Abs(l.Rows ? w : u) - half);
                return far;
            }, edge, color);
            shownAt = Age; Show(); under = Wnd.LastOnTop(); if (under == IntPtr.Zero) under = (IntPtr)(-1); Native.SetWindowPos(Handle, (IntPtr)(-1), 0, 0, 0, 0, 0x13); Native.SetWindowPos(Handle, under, 0, 0, 0, 0, 0x13);   // in front of the active window, but not of what always stays in front
            Native.RegisterHotKey(Handle, 1, 0, 0x1B); Showing = true;
        }
        protected override void WndProc(ref Message m) { if (m.Msg == 0x0312) Escaped = true; else base.WndProc(ref m); }

        // Where the mouse wants everything now.
        public void Set(IList<RECT> zones, List<Line> now)
        {
            for (int i = 0; i < now.Count && i < lines.Count; i++) now[i].Go(lines[i], Age);
            lines = now; foreach (var a in actors) a.Pane = zones[a.Zone];
        }

        static int Low(RECT r, bool rows) { return rows ? r.Top : r.Left; }
        static int High(RECT r, bool rows) { return rows ? r.Bottom : r.Right; }
        static bool Along(RECT pane, Line l) { return l.Rows ? pane.Left < l.At.Right && pane.Right > l.At.Left : pane.Top < l.At.Bottom && pane.Bottom > l.At.Top; }
        // The windows that end at a line (before it), or begin there.
        IEnumerable<Actor> Beside(Line l, bool before) { return actors.Where(a => Along(a.Pane, l) && Math.Abs((before ? High(a.Pane, l.Rows) : Low(a.Pane, l.Rows)) - Low(l.At, l.Rows)) <= gap); }

        // How far the shrinking side can give way: only to what the growing side has had time to fill.
        void Give(Line l, long now)
        {
            int to = Low(l.At, l.Rows); if (!l.Known) { l.Known = true; var any = Beside(l, false).FirstOrDefault(); l.Seam = any == null ? to : Low(any.Now, l.Rows); l.Grows = to > l.Seam; }
            bool turns = to != l.Seam && to > l.Seam != l.Grows; if (turns && !closing && Math.Abs(to - l.Seam) < 3) to = l.Seam;   // a trembling hand is no change of direction
            l.Goal = to; if (to == l.Seam) return; if (turns) { l.Grows = !l.Grows; l.Sorted = false; l.TurnedAt = now; }
            var grow = Beside(l, l.Grows).ToList(); var shrink = Beside(l, !l.Grows).ToList();
            if (!l.Sorted)
            {
                // What had grown ahead goes back first; it would come out in front.
                if (now - l.TurnedAt < StuckMs && shrink.Any(a => l.Grows ? Low(a.Now, l.Rows) < l.Seam : High(a.Now, l.Rows) > l.Seam)) return;
                l.Covered = Behind(grow, shrink); l.Sorted = true;
            }
            int ready = to;
            foreach (var a in grow)
            {
                if (!Native.IsWindow(a.Window) || now - a.AskedAt > StuckMs && !a.Now.Same(a.Asked)) continue;   // it does not answer
                foreach (RECT r in a.Had.Select(h => h.At).Concat(new[] { a.Now })) ready = l.Grows ? Math.Min(ready, High(r, l.Rows)) : Math.Max(ready, Low(r, l.Rows));
            }
            l.Seam = l.Grows ? Math.Max(l.Seam, ready) : Math.Min(l.Seam, ready);
        }

        // The windows that grow go behind those that shrink. Not when another window would come to light between them. True when all of them are.
        bool Behind(List<Actor> grow, List<Actor> shrink)
        {
            var order = Wnd.Shown(); Func<Actor, int> at = a => order.IndexOf(a.Window); if (grow.Count == 0 || shrink.Count == 0) return false; int last = shrink.Max(at); bool all = true;
            foreach (var a in grow.Where(a => at(a) >= 0 && at(a) < last).OrderByDescending(at))
            {
                if (order.Skip(at(a) + 1).Take(last - at(a) - 1).Any(h => !actors.Any(x => x.Window == h) && Meet(Wnd.Content(h), a.Now))) { all = false; continue; }
                Native.SetWindowPos(a.Window, order[last], 0, 0, 0, 0, 0x4213); lowered = true;
            }
            return all;
        }
        static bool Meet(RECT a, RECT b) { return a.Left < b.Right && b.Left < a.Right && a.Top < b.Bottom && b.Top < a.Bottom; }

        void Fit(Actor a, long now)
        {
            RECT to = a.Pane;
            if (touch) foreach (var l in lines)
            {
                if (!Along(a.Pane, l)) continue; int at = Low(l.At, l.Rows); bool ends = High(a.Pane, l.Rows) == at, begins = Low(a.Pane, l.Rows) == at; if (!ends && !begins) continue;
                int edge = ends == l.Grows ? l.Goal : l.Seam;
                // An app that is slow to draw goes further ahead, out of sight, so that it has filled the place by the time the mouse gets there. Only on the side where it would be empty.
                bool first = l.Goal != l.Seam && now - a.AskedAt > 2 * a.Draws; if (ends && l.Grows && a.Draws > 0 && l.Covered && !closing && (first || l.Pace > .03))
                {
                    double way = l.Pace * a.Draws; int most = Math.Max(edge, l.Most), had = High(a.Asked, l.Rows), ahead = (int)(way * 2.4); if (first) ahead = Math.Max(ahead, (int)(120 * scale));   // at the start the pace is not known yet
                    edge = Math.Min(most, l.Goal + ahead); if (!first && had <= most && had > l.Goal + way * 1.4 && had < l.Goal + way * 3.5 + 8) edge = had;
                }
                if (l.Rows) { if (ends) to.Bottom = edge; else to.Top = edge; } else { if (ends) to.Right = edge; else to.Left = edge; }
            }
            if (a.Now.Same(to) || !a.Now.Same(a.Asked) && now - a.AskedAt < SlowMs || a.Draws > 0 && !closing && now - a.AskedAt < a.Draws) return;   // an app that is slow gets the newest size next, not every one in between
            a.Asked = to; a.AskedAt = now; Wnd.Place(a.Window, to, round);
        }

        void Rule()
        {
            double seen = closing ? 1 - Ease(Age - closedAt, LineOut) : Ease(Age - shownAt, LineIn); POINT m; Native.GetCursorPos(out m); int x = m.X, y = m.Y;
            var at = lines.Select(l => touch && l.Known ? l.Seam : Low(l.At, l.Rows)).ToList(); for (int i = 0; i < at.Count; i++) if (lines[i].Rows) y = at[i]; else x = at[i];
            RECT on = lines[0].At; if (lines.Count == 1) { if (lines[0].Rows) x = Within(x, on.Left, on.Right, knobWide); else y = Within(y, on.Top, on.Bottom, knobHigh); }
            int left = x - knobWide / 2, top = y - knobHigh / 2; knob.Place(left, top, knobWide, knobHigh, seen, under);
            for (int i = 0; 2 * i < bars.Count && i < lines.Count; i++)
            {
                RECT r = lines[i].At; int from = at[i] - thick / 2;
                if (lines[i].Rows) { bars[2 * i].Place(r.Left, from, left - r.Left, thick, seen, under); bars[2 * i + 1].Place(left + knobWide, from, r.Right - left - knobWide, thick, seen, under); }
                else { bars[2 * i].Place(from, r.Top, thick, top - r.Top, seen, under); bars[2 * i + 1].Place(from, top + knobHigh, thick, r.Bottom - top - knobHigh, seen, under); }
            }
        }
        static int Within(int at, int from, int to, int size) { return Math.Max(from + size / 2, Math.Min(to - size / 2, at)); }
        static double Ease(long ms, int length) { return !Layered.Smooth ? 1 : Math.Max(0, Math.Min(1, ms / (double)length)); }

        void Frame()
        {
            if (gone) return; if (Showing) Did("frame");
            if (!closing) frame(); if (gone || !Showing) return; long now = Age;
            if (!settled)
            {
                foreach (var a in actors) { RECT c = Wnd.Content(a.Window); if (!c.Same(a.Now)) { a.Had.Add(new Edge { Until = now, At = a.Now }); a.Now = c; } a.Had.RemoveAll(h => now - h.Until > a.Draws); }
                if (touch) foreach (var l in lines) Give(l, now); foreach (var a in actors) Fit(a, now);
            }
            Rule(); if (!closing) return;
            if (!settled && (actors.All(a => a.Now.Same(a.Pane) || !Native.IsWindow(a.Window)) || now - closedAt > 700)) { settled = true; Hide(); IntPtr f = Native.GetForegroundWindow(); if (lowered && actors.Any(a => a.Window == f)) Native.SetWindowPos(f, IntPtr.Zero, 0, 0, 0, 0, 0x4213); if (done != null) done(); }   // the active window is in front again
            if (settled && now - closedAt > LineOut) { gone = true; BeginInvoke((Action)Dispose); }
        }

        public void Finish(Action after) { if (closing) return; done = after; closedAt = Age; closing = true; }

        protected override void Dispose(bool disposing)
        {
            gone = true; beat.Stop(); if (IsHandleCreated) Native.UnregisterHotKey(Handle, 1); if (disposing) { foreach (var b in bars) b.Dispose(); if (knob != null) knob.Dispose(); } base.Dispose(disposing);
        }
    }
}
