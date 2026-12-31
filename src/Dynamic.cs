using System;
using System.Collections.Generic;
using System.Linq;

namespace ZoneKeeper
{
    // Dynamic zones: resizing a window in a zone moves the line between the zones, and every other window at that line is resized with it.
    // The changed zones are kept until the apps are snapped to their zones again; the saved zones are never touched.
    public partial class Engine
    {
        class Live { public string Drawn; public Area Area; }   // Drawn: the shape of the saved zones it belongs to
        class Held { public IntPtr Window; public int Zone; public POINT Least; public RECT Asked; public DateTime When; }
        class Pull { public bool Rows, End; public int To, Off, Most; }    // one edge of the resized window, where it pulls its line to, how far that is from the mouse, and how far the line can go to the right or down
        class Grip
        {
            public MonitorLayout Layout; public string Monitor; public Area Before, Now; public RECT Work, Start; public int Gap, Zone; public IntPtr Window;
            public List<Held> All; public List<Pull> Pulls = new List<Pull>(), Taken = new List<Pull>();   // Taken: the lines the user took hold of; they stay when Esc ends the pulling
            public RECT Limits;   // where the pulled edges can go
            public POINT Mouse; public bool Began;
        }

        const int PushMs = 50;   // an app that is slow to resize gets the newest size next, not every one in between
        const int HoldMs = 120;   // the line appears when the mouse moves or the button is held this long, not for a click
        const double Floor = .03;   // smallest zone, as a share of the monitor, when an app does not say what it needs
        static readonly RECT Free = new RECT(int.MinValue, int.MinValue, int.MaxValue, int.MaxValue);
        readonly Dictionary<string, Live> live = new Dictionary<string, Live>();   // by monitor
        Grip grip; Stage stage;
        public bool Staged { get { return stage != null; } }   // the movement is shown by us now, and the mouse is followed here

        Area Shown(MonitorLayout l) { Live v; return live.TryGetValue(l.Id, out v) ? v.Area : l; }

        // New settings: a monitor whose zones were redrawn starts from the drawing again.
        void KeepLive() { foreach (var id in live.Keys.ToList()) { var l = Config.Monitors.FirstOrDefault(m => m.Id == id); if (l == null || l.Shape() != live[id].Drawn) live.Remove(id); } }

        // Back to the zones as they were drawn. Also for windows that no app rule brings back.
        void Redraw()
        {
            if (live.Count == 0) return;
            var ids = Screens().Select(x => x.Id).ToList(); var changed = live.Keys.Select(k => Zones.MatchMonitor(k, ids)).ToList(); var sitting = new List<KeyValuePair<IntPtr, Place>>();
            foreach (var p in places.Where(p => changed.Contains(Zones.MatchMonitor(p.Value.MonitorId, ids))).ToList()) { var z = ZoneAt(p.Value.MonitorId, p.Value.Zone); if (z != null && Native.IsWindow(p.Key) && (Native.IsIconic(p.Key) || Wnd.InZone(p.Key, z.Value))) sitting.Add(p); }
            live.Clear();
            foreach (var p in sitting) { var z = ZoneAt(p.Value.MonitorId, p.Value.Zone); if (z == null) continue; if (Native.IsIconic(p.Key)) p.Value.WhenShown = true; else Snap(p.Key, z.Value); }
        }

        // In its zone, or as near to it as an app gets that needs more room than its zone has.
        static bool Sits(IntPtr h, RECT zone)
        {
            RECT c = Wnd.Content(h); if (c.Same(zone)) return true;
            if (c.Left != zone.Left || c.Top != zone.Top || c.Width < zone.Width || c.Height < zone.Height) return false;
            POINT least = Wnd.Smallest(h); return c.Width == Math.Max(zone.Width, least.X) && c.Height == Math.Max(zone.Height, least.Y);
        }

        static bool Near(RECT a, RECT b, int by) { return Math.Abs(a.Left - b.Left) <= by && Math.Abs(a.Top - b.Top) <= by && Math.Abs(a.Right - b.Right) <= by && Math.Abs(a.Bottom - b.Bottom) <= by; }

        // The user takes hold of a window. True when it is in a zone that has neighbours.
        public bool HoldZone(IntPtr h)
        {
            if (stage != null) return false;
            grip = null; if (Paused || !Config.DynamicZones || !Native.IsWindow(h) || Native.IsZoomed(h) || Native.IsIconic(h)) return false;
            var mons = Screens(); var ids = mons.Select(x => x.Id).ToList(); RECT at = Wnd.Content(h);
            Place p; places.TryGetValue(h, out p); if (p != null && p.Left != null) p = null;
            foreach (var m in mons)
            {
                var layout = Config.Monitors.FirstOrDefault(l => Zones.MatchMonitor(l.Id, ids) == m.Id); if (layout == null || layout.Splits.Count == 0) continue;
                var zones = ZonesOn(m, ids);
                // By the time Windows tells us, the first few pixels may have been dragged already.
                int zone = p != null && Zones.MatchMonitor(p.MonitorId, ids) == m.Id && p.Zone < zones.Count && Near(at, zones[p.Zone], 40) ? p.Zone : zones.FindIndex(z => Sits(h, z));
                if (zone < 0) continue;
                grip = new Grip { Layout = layout, Monitor = m.Id, Before = Shown(layout).Copy(), Work = m.Work, Start = at, Gap = Config.Gap, Zone = zone, Window = h }; Native.GetCursorPos(out grip.Mouse); Prepare(grip); return true;
            }
            return false;
        }

        // From here on we resize the windows ourselves, and Windows does not.
        void Prepare(Grip g)
        {
            int shape = Wnd.SizingCursor(); if (Stage.Off || shape == 0 || (Native.GetAsyncKeyState(1) & 0x8000) == 0 && (Native.GetAsyncKeyState(2) & 0x8000) == 0) return;
            var pulls = new List<Pull>(); RECT s = g.Start;
            if (shape != 32645) pulls.Add(new Pull { End = g.Mouse.X > (s.Left + s.Right) / 2 }); if (shape != 32644) pulls.Add(new Pull { Rows = true, End = g.Mouse.Y > (s.Top + s.Bottom) / 2 });
            pulls.RemoveAll(p => Zones.LineAt(g.Work, g.Before, g.Zone, p.Rows, p.End) == null); if (pulls.Count == 0) return; Gather(g);
            var moves = new HashSet<int>();
            foreach (var p in pulls)
            {
                int edge = p.Rows ? p.End ? s.Bottom + g.Gap / 2 : s.Top - (g.Gap - g.Gap / 2) : p.End ? s.Right + g.Gap / 2 : s.Left - (g.Gap - g.Gap / 2); p.Off = edge - (p.Rows ? g.Mouse.Y : g.Mouse.X);
                foreach (int i in Zones.Beside(g.Work, g.Before, Zones.LineAt(g.Work, g.Before, g.Zone, p.Rows, p.End))) moves.Add(i);
            }
            g.Pulls = pulls; g.Taken = pulls.ToList();
            stage = new Stage(g.Work, g.All.Where(w => moves.Contains(w.Zone)).Select(w => new KeyValuePair<IntPtr, int>(w.Window, w.Zone)), Zones.Compute(g.Work, g.Before, g.Gap), Config.RoundCorners, g.Gap, shape, Overlay.ColorOf(Config), Wnd.ScaleOf(Native.MonitorFromPoint(g.Mouse, 2)), Pulling);
            Native.PostMessage(g.Window, 0x1F, IntPtr.Zero, IntPtr.Zero);   // Windows stops resizing the window, before it began; from here on we do
        }

        void Point(Grip g) { POINT m; Native.GetCursorPos(out m); foreach (var p in g.Pulls) p.To = (p.Rows ? m.Y : m.X) + p.Off; Stretch(g); }

        // Once per screen refresh while the button is down.
        void Pulling()
        {
            try { Pulled(); }
            catch (Exception e) { Log("Resize error: " + e); var g = grip; if (stage != null) stage.Dispose(); stage = null; grip = null; if (g != null && g.Now != null) Done(g); }   // never leave the stage in front of the apps
        }
        void Pulled()
        {
            var g = grip; bool held = (Native.GetAsyncKeyState(1) & 0x8000) != 0 || (Native.GetAsyncKeyState(2) & 0x8000) != 0;
            if (!stage.Showing)
            {
                POINT m; Native.GetCursorPos(out m); bool moved = Math.Abs(m.X - g.Mouse.X) + Math.Abs(m.Y - g.Mouse.Y) > 1;
                if (!moved && !held) { stage.Dispose(); stage = null; grip = null; return; }   // only clicked
                if (!moved && stage.Age < HoldMs) return;
                Point(g); Show(g); stage.Start();
            }
            if (stage.Escaped) { g.Pulls.Clear(); Stretch(g); } else Point(g);
            Show(g); if (held && !stage.Escaped) return;
            grip = null; stage.Finish(() => { stage = null; Done(g); });
        }

        void Show(Grip g)
        {
            var zones = Zones.Compute(g.Work, g.Now, g.Gap); var lines = new List<Stage.Line>();
            foreach (var p in g.Taken)
            {
                var d = Zones.LineAt(g.Work, g.Now, g.Zone, p.Rows, p.End); var at = Zones.Beside(g.Work, g.Now, d).Select(i => zones[i]).ToList();
                lines.Add(new Stage.Line { Rows = p.Rows, Most = p.Most, At = p.Rows ? new RECT(at.Min(z => z.Left), d.At, at.Max(z => z.Right), d.At) : new RECT(d.At, at.Min(z => z.Top), d.At, at.Max(z => z.Bottom)) });
            }
            stage.Set(zones, lines);
        }

        // Called while the window changes. True once one of its edges moves a line; limits: how far those edges can go.
        public bool Follow(out RECT limits)
        {
            limits = Free; var g = grip; if (g == null || !Native.IsWindow(g.Window)) return false;
            RECT c = Wnd.Content(g.Window), s = g.Start; var pulls = new List<Pull>();
            // When both sides move, the window itself is being moved.
            if (c.Left != s.Left && c.Right == s.Right) pulls.Add(new Pull { To = c.Left - (g.Gap - g.Gap / 2) });
            if (c.Right != s.Right && c.Left == s.Left) pulls.Add(new Pull { End = true, To = c.Right + g.Gap / 2 });
            if (c.Top != s.Top && c.Bottom == s.Bottom) pulls.Add(new Pull { Rows = true, To = c.Top - (g.Gap - g.Gap / 2) });
            if (c.Bottom != s.Bottom && c.Top == s.Top) pulls.Add(new Pull { Rows = true, End = true, To = c.Bottom + g.Gap / 2 });
            pulls.RemoveAll(p => Zones.LineAt(g.Work, g.Before, g.Zone, p.Rows, p.End) == null);
            if (!g.Began)
            {
                if (pulls.Count == 0) return false;
                g.Began = true; if (g.All == null) Gather(g);
            }
            g.Pulls = pulls; Stretch(g);
            foreach (var w in g.All) if (w.Window != g.Window) Push(w, g);
            limits = g.Limits; return true;
        }

        void Gather(Grip g)
        {
            var zones = Zones.Compute(g.Work, g.Before, g.Gap); g.All = new List<Held>();
            foreach (var h in Wnd.MainWindows().Concat(dressed).Concat(new[] { g.Window }).Distinct())
            {
                if (!Native.IsWindow(h) || Native.IsIconic(h) || Native.IsZoomed(h) || Wnd.IsOwn(h)) continue;
                int zone = h == g.Window ? g.Zone : zones.FindIndex(z => Sits(h, z)); if (zone < 0) continue;
                g.All.Add(new Held { Window = h, Zone = zone, Least = Wnd.Smallest(h) }); jobs.Remove(h);
            }
        }

        // The zones as the pulled edges want them, as far as every app allows.
        void Stretch(Grip g)
        {
            Area a = g.Before.Copy(); RECT limits = Free;
            foreach (var p in g.Pulls)
            {
                var d = Zones.LineAt(g.Work, a, g.Zone, p.Rows, p.End); int low, high;
                var cells = Zones.Compute(g.Work, a, 0); var zones = Zones.Compute(g.Work, a, g.Gap); int floor = Math.Max(1, (int)((p.Rows ? g.Work.Height : g.Work.Width) * Floor));
                Func<int, int> need = i => g.All.Where(w => w.Zone == i).Select(w => p.Rows ? w.Least.Y + cells[i].Height - zones[i].Height : w.Least.X + cells[i].Width - zones[i].Width).Concat(new[] { floor }).Max();
                Zones.Range(g.Work, a, d, need, out low, out high); if (low > high) { low = high = d.At; }   // no room at all: the line stays
                p.Most = high;
                Zones.MoveLine(d, Math.Max(low, Math.Min(high, p.To)));
                int by = p.End ? -(g.Gap / 2) : g.Gap - g.Gap / 2;   // from the line to the edge of the window
                if (p.Rows) { limits.Top = low + by; limits.Bottom = high + by; } else { limits.Left = low + by; limits.Right = high + by; }
            }
            g.Now = a; g.Limits = limits; string drawn = g.Layout.Shape();
            if (a.Shape() == drawn) live.Remove(g.Layout.Id); else live[g.Layout.Id] = new Live { Drawn = drawn, Area = a };
        }

        void Push(Held w, Grip g)
        {
            RECT to = Zones.Compute(g.Work, g.Now, g.Gap)[w.Zone];
            if (w.When != DateTime.MinValue && DateTime.UtcNow - w.When < TimeSpan.FromMilliseconds(PushMs) && !Wnd.InZone(w.Window, w.Asked)) return;
            if (Wnd.InZone(w.Window, to)) return;
            w.Asked = to; w.When = DateTime.UtcNow; if (Wnd.Place(w.Window, to, Config.RoundCorners) == PlaceResult.Moved) dressed.Add(w.Window);
        }

        // The user lets go. True when lines were moved; then every window at them is put exactly in its zone.
        public bool LetGo()
        {
            RECT limits; var g = grip; if (g == null) return false;
            Follow(out limits); grip = null; if (!g.Began) return false;
            Done(g); return true;
        }

        void Done(Grip g)
        {
            foreach (var p in places) if ((p.Value.MonitorId == g.Layout.Id || p.Value.MonitorId == g.Monitor) && Native.IsIconic(p.Key)) p.Value.WhenShown = true;
            Settle(g); RunJobs(); Log("Zones resized: " + string.Join("  ", Zones.Compute(g.Work, g.Now, g.Gap)));
        }

        void Settle(Grip g)
        {
            var zones = Zones.Compute(g.Work, g.Now, g.Gap);
            foreach (var w in g.All)
            {
                if (!Native.IsWindow(w.Window)) continue;
                places[w.Window] = new Place { MonitorId = g.Monitor, Zone = w.Zone }; Snap(w.Window, zones[w.Zone]); jobs[w.Window].Resized = g;
            }
        }

        // An app stopped at a larger size than it said it could take. The line goes to where the app ended.
        bool Learn(IntPtr h, Grip g)
        {
            var w = g.All.First(x => x.Window == h); RECT c = Wnd.Content(h), zone = Zones.Compute(g.Work, g.Now, g.Gap)[w.Zone];
            bool wide = c.Width > Math.Max(zone.Width, w.Least.X), tall = c.Height > Math.Max(zone.Height, w.Least.Y); if (!wide && !tall) return false;
            if (wide) w.Least.X = c.Width; if (tall) w.Least.Y = c.Height;
            Stretch(g); Settle(g); return true;
        }
    }
}
