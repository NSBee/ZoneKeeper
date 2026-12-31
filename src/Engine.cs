using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace ZoneKeeper
{
    // Watches the assigned apps, opens missing ones, and puts windows in their zones. Runs on one UI thread.
    public partial class Engine : IDisposable
    {
        class Slot { public AppRule App; public string MonitorId; public int Zone; public IntPtr Window; public HashSet<IntPtr> Known = new HashSet<IntPtr>(); public bool WaitRestore; }
        class Place { public string MonitorId; public int Zone; public DateTime? Left; public bool WhenShown; }   // Left: since when it is no longer there
        class Job { public RECT Zone; public DateTime Until, NextTry; public int Tries; public bool Arrived, ByUser; public Grip Resized; }

        const int QuickMs = 25, FastMs = 200, SlowMs = 2000, MaxTries = 8;
        static readonly TimeSpan SettleFor = TimeSpan.FromSeconds(4), LaunchWait = TimeSpan.FromSeconds(25), Calm = TimeSpan.FromSeconds(1.5), GoneFor = TimeSpan.FromSeconds(3);

        public Config Config { get; private set; }
        public bool Paused;
        public Action<string> Log = delegate { };
        public Action<RECT> Snapped = delegate { };   // a window the user just moved has reached its zone
        public Func<AppRule, bool> IsRunning = DefaultIsRunning;
        public Func<List<MonitorInfo>> Screens = Wnd.Monitors;
        public Func<bool> Occupied = Wnd.UserIsOccupied;
        public Action<AppRule> Start;

        readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
        readonly System.Windows.Forms.Timer polish = new System.Windows.Forms.Timer { Interval = 30 };
        DateTime polishUntil;
        readonly Native.WinEventProc onEvent;
        readonly List<IntPtr> hooks = new List<IntPtr>();
        readonly Dictionary<IntPtr, Job> jobs = new Dictionary<IntPtr, Job>();
        readonly HashSet<IntPtr> dressed = new HashSet<IntPtr>();
        readonly Queue<Slot> toOpen = new Queue<Slot>();
        readonly Dictionary<IntPtr, Place> places = new Dictionary<IntPtr, Place>();   // windows that are in a zone, or were when their monitor went away
        DateTime nextLook; string arrangement; DateTime? calmAt;   // the monitors as last seen, and when they have been still long enough after a change
        List<Slot> slots = new List<Slot>();
        DateTime busyUntil, nextOpen, openDeadline;
        Slot opening, late;   // late: was being opened when the user switched to a preset without it
        volatile string failed;   // why the app being opened could not be started
        public Action<string> Tell = delegate { };   // something the user should know
        readonly HashSet<string> refused = new HashSet<string>();   // programs that Windows does not let us move, so that this is said once
        // Still opening apps or bringing windows to their zones.
        public bool Busy { get { return toOpen.Count > 0 || opening != null || jobs.Values.Any(j => !j.Arrived); } }

        public Engine(Config c)
        {
            Start = DefaultStart;
            Apply(c);
            onEvent = OnEvent;
            Hook(0x8002, 0x8003);   // window shown / hidden
            Hook(0x0017, 0x0017);   // un-minimised
            Hook(0x0003, 0x0003);   // foreground changed
            timer.Tick += delegate { Tick(); };
            timer.Interval = FastMs;
            timer.Start();
            polish.Tick += delegate { DressAll(); if (DateTime.UtcNow > polishUntil) polish.Stop(); };
            Wake();
        }

        void Hook(uint min, uint max) { hooks.Add(Native.SetWinEventHook(min, max, IntPtr.Zero, onEvent, 0, 0, 2)); }

        static bool Same(Slot a, Slot b) { return a.App.Exe == b.App.Exe && a.App.Title == b.App.Title; }

        public void Apply(Config c)
        {
            var old = slots; var waiting = toOpen.ToList(); var now = opening;
            Config = c; KeepLive();
            slots = new List<Slot>(); var known = new HashSet<IntPtr>(places.Keys); places.Clear();
            foreach (var m in c.Monitors)
                for (int i = 0; i < m.Apps.Count; i++)
                    if (m.Apps[i].Exe.Length > 0)
                    {
                        var s = new Slot { App = m.Apps[i], MonitorId = m.Id, Zone = i };
                        var was = old.FirstOrDefault(o => Same(o, s));
                        if (was != null) { s.Window = was.Window; s.Known = was.Known; s.WaitRestore = was.WaitRestore; if (known.Contains(s.Window)) places[s.Window] = new Place { MonitorId = s.MonitorId, Zone = s.Zone }; }
                        slots.Add(s);
                    }
            // Apps that were still to be opened stay in the queue.
            toOpen.Clear(); foreach (var s in slots) if (waiting.Any(w => Same(w, s))) toOpen.Enqueue(s);
            opening = now == null ? null : slots.FirstOrDefault(s => Same(s, now));
            Wake();
        }

        // Another preset: its open apps take their zones and come to the front, the previous preset's apps are minimised
        // (never closed), and then missing apps open one at a time.
        public void Switch(Config c)
        {
            var before = slots.Select(s => s.Window).ToList(); var started = opening != null && opening.Window == IntPtr.Zero ? opening : null;
            Apply(c); live.Clear(); late = !c.TidySwitch || started == null || slots.Any(s => Same(s, started)) ? null : started; if (Paused) return;
            ResetAll();
            ToFront();
            if (c.TidySwitch) foreach (var h in before) if (h != IntPtr.Zero && !slots.Any(s => s.Window == h) && !Wnd.IsFullScreen(h)) { jobs.Remove(h); Native.ShowWindowAsync(h, 7); }
            OpenApps(0);
        }

        // Windows keeps the active window on top of whatever another program raises. Making a window topmost for a moment gets it past that.
        void ToFront()
        {
            var mine = slots.Select(s => s.Window).Where(h => h != IntPtr.Zero).ToList(); IntPtr active = Native.GetForegroundWindow(); bool game = Occupied();
            foreach (var h in mine) { if (!game && !Wnd.IsFullScreen(h)) Native.SetWindowPos(h, (IntPtr)(-1), 0, 0, 0, 0, 0x4213); Native.SetWindowPos(h, game ? IntPtr.Zero : (IntPtr)(-2), 0, 0, 0, 0, 0x4213); }
            // The active window is now behind them; typing must not go on in there. ZoneKeeper's own windows keep the keyboard.
            if (!game && mine.Count > 0 && !mine.Contains(active) && !Wnd.IsOwn(active)) Native.SetForegroundWindow(mine[0]);
        }

        void Wake() { busyUntil = DateTime.UtcNow.AddSeconds(5); timer.Interval = FastMs; }

        // ---- zones ----

        public List<RECT> ZonesOn(MonitorInfo m) { return ZonesOn(m, Screens().Select(x => x.Id).ToList()); }
        List<RECT> ZonesOn(MonitorInfo m, List<string> present)
        {
            var layout = Config.Monitors.FirstOrDefault(l => Zones.MatchMonitor(l.Id, present) == m.Id);
            var zones = layout == null ? new List<RECT>() : Zones.Compute(m.Work, Shown(layout), Config.Gap);
            return zones.Count == 1 && zones[0].Same(m.Full) ? new List<RECT> { Wnd.BesideHiddenBar(m.Full) } : zones;
        }

        RECT? ZoneOf(Slot s) { return ZoneAt(s.MonitorId, s.Zone); }
        RECT? ZoneAt(string monitor, int zone)
        {
            var mons = Screens(); var ids = mons.Select(x => x.Id).ToList();
            string id = Zones.MatchMonitor(monitor, ids);
            if (id == null) return null;   // monitor not connected: leave its apps alone
            var z = ZonesOn(mons.First(x => x.Id == id), ids);
            return zone < z.Count ? z[zone] : (RECT?)null;
        }

        // ---- after a monitor or driver change ----

        // Windows says that something about the screens changed, even if it looks the same again by now.
        public void ScreensChanged() { if (calmAt == null) Log("The monitors changed"); calmAt = DateTime.UtcNow + Calm; Wake(); }

        void Watch()
        {
            if (calmAt == null && DateTime.UtcNow < nextLook) return;
            nextLook = DateTime.UtcNow.AddMilliseconds(400); var mons = Screens(); string now = string.Join("|", mons.Select(m => m.Id + " " + m.Full + " " + m.Work));
            if (arrangement != null && now != arrangement) ScreensChanged();
            arrangement = now;
            if (calmAt == null) { Notice(mons); return; }
            // Monitors come back one by one, and a game may have changed the screen: wait until it is over.
            if (DateTime.UtcNow < calmAt || Occupied()) return;
            calmAt = null; if (Config.PutBack) PutBack();
        }

        // Keeps track of which windows are exactly in a zone. One that has left its zone for a few seconds was moved on purpose.
        void Notice(List<MonitorInfo> mons)
        {
            var ids = mons.Select(m => m.Id).ToList(); var zones = mons.ToDictionary(m => m.Id, m => ZonesOn(m, ids));
            foreach (var h in places.Keys.Where(h => !Native.IsWindow(h)).ToList()) places.Remove(h);
            foreach (var h in dressed.Concat(slots.Select(s => s.Window)).Where(h => h != IntPtr.Zero && !Native.IsIconic(h)).Distinct().ToList())
            {
                Place p; places.TryGetValue(h, out p);
                if (p != null && p.WhenShown) { p.WhenShown = false; var z = ZoneAt(p.MonitorId, p.Zone); if (z != null) Snap(h, z.Value); continue; }

                RECT at = Wnd.Content(h); string on = Native.IsZoomed(h) ? null : zones.Where(z => z.Value.Any(r => r.Same(at))).Select(z => z.Key).FirstOrDefault();
                if (on != null) places[h] = new Place { MonitorId = on, Zone = zones[on].FindIndex(r => r.Same(at)) };
                else if (p == null || jobs.ContainsKey(h) || Zones.MatchMonitor(p.MonitorId, ids) == null) continue;   // its monitor is away: it goes back when that returns
                else if (p.Left == null) p.Left = DateTime.UtcNow;
                else if (DateTime.UtcNow - p.Left > GoneFor) places.Remove(h);
            }
        }

        void PutBack()
        {
            int n = 0;
            foreach (var e in places.ToList())
            {
                IntPtr h = e.Key; var z = Native.IsWindow(h) ? ZoneAt(e.Value.MonitorId, e.Value.Zone) : null;
                if (z == null || Native.IsZoomed(h) || Wnd.IsFullScreen(h)) continue;
                if (Native.IsIconic(h)) e.Value.WhenShown = true; else { Snap(h, z.Value); n++; }   // also when it is there already: Windows may still move it
            }
            if (n > 0) Log("Putting " + n + (n == 1 ? " window" : " windows") + " back after the change");
        }

        // ---- actions ----

        public void Snap(IntPtr h, RECT zone)
        {
            jobs[h] = new Job { Zone = zone, Until = DateTime.UtcNow + SettleFor };
            Wake();
        }

        // For a drag or a key press: moves it now instead of on the next tick, and tells when it has arrived.
        public void SnapNow(IntPtr h, RECT zone) { Snap(h, zone); jobs[h].ByUser = true; RunJobs(); timer.Interval = QuickMs; }

        // The user took hold of the window: stop correcting it.
        public void Release(IntPtr h) { jobs.Remove(h); }

        public void Undress(IntPtr h) { if (dressed.Remove(h)) Wnd.Dress(h, false, false); }

        public void ResetAll()
        {
            if (Paused) return;
            Log("Reset requested");
            Scan(); Redraw();
            foreach (var s in slots)
            {
                if (s.Window == IntPtr.Zero || Wnd.IsFullScreen(s.Window)) continue;
                var z = ZoneOf(s);
                if (z == null) continue;
                s.WaitRestore = false;
                if (Native.IsIconic(s.Window)) Wnd.Restore(s.Window);
                Snap(s.Window, z.Value);
            }
        }

        public void OpenApps(int delayMs)
        {
            toOpen.Clear();
            foreach (var s in slots) if (s.App.Launch.Length > 0) toOpen.Enqueue(s);
            nextOpen = DateTime.UtcNow.AddMilliseconds(delayMs);
            Wake();
        }

        public List<RECT> ZonesAround(IntPtr h)
        {
            IntPtr mon = Native.MonitorFromWindow(h, 2);
            var m = Screens().FirstOrDefault(x => x.Handle == mon);
            return m == null ? new List<RECT>() : ZonesOn(m);
        }

        public bool CanMoveByKey(IntPtr h) { return !Paused && Wnd.CanSnap(h) && ZonesAround(h).Count > 0; }

        public void MoveByKey(IntPtr h, int dir)
        {
            if (!CanMoveByKey(h)) return;
            var zones = ZonesAround(h);
            Job j;
            int cur = jobs.TryGetValue(h, out j) ? zones.FindIndex(z => z.Same(j.Zone)) : zones.FindIndex(z => Wnd.InZone(h, z));
            int next = Zones.Next(zones.Count, cur, dir);
            if (next >= 0) SnapNow(h, zones[next]);
        }

        // ---- loop ----

        void OnEvent(IntPtr hook, uint ev, IntPtr h, int obj, int child, uint thread, uint time)
        {
            if (obj != 0 || child != 0 || h == IntPtr.Zero) return;
            try
            {
                if (ev == 0x0003) { DressAll(); polishUntil = DateTime.UtcNow.AddMilliseconds(600); polish.Start(); return; }
                if (ev == 0x8003) { if (slots.Any(s => s.Window == h)) Tick(); return; }
                if (!Wnd.IsMain(h)) return;   // tooltips and menus of these apps are shown all the time; anything missed is found on the next slow tick
                string exe = Path.GetFileName(Wnd.ExePath(h));
                if (slots.Any(s => s.App.Exe.Equals(exe, StringComparison.OrdinalIgnoreCase))) { Wake(); Tick(); }
            }
            catch (Exception e) { Log("Event error: " + e.Message); }
        }

        // Discord and other Chromium apps switch their border back on up to about 60 ms after gaining or losing focus.
        // It shows as a line along the top, so it is cleared for a moment after every focus change, and on every tick.
        void DressAll() { if (!Paused) foreach (var h in dressed) Wnd.Dress(h, true, Config.RoundCorners); }

        void Tick()
        {
            if (stage != null) return;   // everything waits until the zones are resized
            try
            {
                dressed.RemoveWhere(h => !Native.IsWindow(h));
                if (Paused) { places.Clear(); arrangement = null; calmAt = null; }
                else { Watch(); Scan(); RunJobs(); OpenNext(); DressAll(); }
            }
            catch (Exception e) { Log("Error: " + e); }
            bool busy = jobs.Count > 0 || toOpen.Count > 0 || opening != null || late != null || DateTime.UtcNow < busyUntil || (calmAt != null && DateTime.UtcNow < calmAt);
            int want = jobs.Values.Any(j => j.ByUser && !j.Arrived) ? QuickMs : busy ? FastMs : SlowMs;
            if (timer.Interval != want) timer.Interval = want;
        }

        // An app counts as "just opened" only when none of its earlier windows is still around.
        // Second windows, and windows the user moved, are therefore never touched.
        void Scan()
        {
            var mains = Wnd.MainWindows();
            var info = mains.ToDictionary(h => h, h => new { Exe = Path.GetFileName(Wnd.ExePath(h)), Title = Wnd.TitleOf(h) });
            if (late != null)
            {
                IntPtr h = mains.FirstOrDefault(w => !late.Known.Contains(w) && info[w].Title.Length > 0 && late.App.Matches(info[w].Exe, info[w].Title));
                if (h != IntPtr.Zero) { Native.ShowWindowAsync(h, 7); late = null; } else if (DateTime.UtcNow > openDeadline) late = null;
            }
            foreach (var s in slots)
            {
                var mine = mains.Where(h => info[h].Exe.Length > 0 && info[h].Title.Length > 0 && s.App.Matches(info[h].Exe, info[h].Title)).ToList();
                bool alive = s.Window != IntPtr.Zero && Native.IsWindow(s.Window) && Native.IsWindowVisible(s.Window);
                if (!alive)
                {
                    s.Window = IntPtr.Zero; s.WaitRestore = false;
                    IntPtr survivor = mine.FirstOrDefault(h => s.Known.Contains(h));
                    if (survivor != IntPtr.Zero) s.Window = survivor;
                    else if (mine.Count > 0)
                    {
                        s.Window = mine.FirstOrDefault(h => !Native.IsIconic(h));
                        if (s.Window == IntPtr.Zero) s.Window = mine[0];
                        s.WaitRestore = true;
                    }
                }
                s.Known = new HashSet<IntPtr>(mine);
                if (s.WaitRestore && !Native.IsIconic(s.Window))   // opened minimised: snap when it is first shown
                {
                    s.WaitRestore = false;
                    var z = ZoneOf(s);
                    if (z != null) { Log(s.App.Name + ": window found"); Snap(s.Window, z.Value); }
                    else { Log(s.App.Name + ": its monitor is not connected, left alone"); places[s.Window] = new Place { MonitorId = s.MonitorId, Zone = s.Zone }; }
                }
            }
        }

        void RunJobs()
        {
            foreach (var h in jobs.Keys.ToList())
            {
                Job j = jobs[h];
                if (!Native.IsWindow(h)) { jobs.Remove(h); continue; }
                bool changedByUser = j.Arrived && (Native.IsIconic(h) || Native.IsZoomed(h) || Wnd.IsFullScreen(h));
                if (changedByUser || DateTime.UtcNow > j.Until) { jobs.Remove(h); continue; }
                if (!j.Arrived && j.Tries >= 5 && j.Resized != null && Learn(h, j.Resized)) continue;
                if (!j.Arrived && j.Tries >= MaxTries) { Log("Window would not take its zone " + j.Zone + ", stopped at " + Wnd.Content(h)); jobs.Remove(h); continue; }
                if (DateTime.UtcNow < j.NextTry && !Wnd.InZone(h, j.Zone)) continue;   // events can call this many times a second; give the app time to react
                j.NextTry = DateTime.UtcNow.AddMilliseconds(FastMs - 20);
                PlaceResult r = Wnd.Place(h, j.Zone, Config.RoundCorners);
                if (r == PlaceResult.InPlace) { bool now = !j.Arrived; j.Arrived = true; dressed.Add(h); if (now) { Log("In place: " + j.Zone); if (j.ByUser) Snapped(j.Zone); } }
                else if (r == PlaceResult.Moved) { dressed.Add(h); if (++j.Tries >= MaxTries && j.Arrived) jobs.Remove(h); }
                else if (r == PlaceResult.Refused) { Log("Windows refused to move a window"); jobs.Remove(h); }
                else if (r == PlaceResult.Denied)
                {
                    string path = Wnd.ExePath(h), name = path.Length > 0 ? Launching.RuleFor(path, null).Name : "this window"; jobs.Remove(h);
                    if (refused.Add(name)) Tell("Windows does not let ZoneKeeper move " + name + ", because it runs as administrator."); else Log("Not allowed to move " + name);
                }
            }
        }

        void OpenNext()
        {
            if (opening != null)
            {
                bool settled = opening.Window != IntPtr.Zero && (!jobs.ContainsKey(opening.Window) || jobs[opening.Window].Arrived);
                if (!settled && failed == null && DateTime.UtcNow < openDeadline) return;
                if (failed != null) { string sorry = opening.App.Name + " could not be opened: " + failed; Log(sorry); Tell(sorry); }
                else if (!settled) Log(opening.App.Name + ": no window yet, moving on (it will still be snapped when it appears)");
                opening = null; failed = null; nextOpen = DateTime.UtcNow.AddMilliseconds(100);
            }
            if (toOpen.Count == 0 || DateTime.UtcNow < nextOpen || Native.GetShellWindow() == IntPtr.Zero) return;   // right after sign-in the desktop may not be there yet
            Slot s = toOpen.Dequeue();
            if (s.Window != IntPtr.Zero || IsRunning(s.App)) { Log(s.App.Name + ": already open, not launched"); return; }
            Log(s.App.Name + ": opening");
            opening = s; openDeadline = DateTime.UtcNow + LaunchWait;
            AppRule app = s.App;
            failed = null;
            ThreadPool.QueueUserWorkItem(delegate { try { Start(app); } catch (Exception e) { failed = e.Message; } });
        }

        static bool DefaultIsRunning(AppRule a)
        {
            foreach (string n in a.ProcessNames())
            {
                var ps = Process.GetProcessesByName(n);
                foreach (var p in ps) p.Dispose();
                if (ps.Length > 0) return true;
            }
            return false;
        }

        // Opened by Explorer, as if double-clicked. A program we start ourselves would join the sign-in task's job,
        // and Windows can end everything in that job together with ZoneKeeper.
        public static void DefaultStart(AppRule a)
        {
            bool file = !a.Launch.StartsWith("shell:", StringComparison.OrdinalIgnoreCase);
            if (file && !File.Exists(a.Launch)) throw new FileNotFoundException(a.Launch + " was not found");
            dynamic windows = Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("9BA05972-F6A8-11CF-A442-00A0C90A8F39")));   // ShellWindows
            for (int tries = 0; ; tries++)
            {
                int hwnd;
                dynamic desktop = windows.FindWindowSW(0, 0, 8, out hwnd, 1);   // 8 = the desktop, 1 = give me its object
                if (desktop != null) { desktop.Document.Application.ShellExecute(a.Launch, a.Args, file ? Path.GetDirectoryName(a.Launch) : "", "open", 1); return; }
                if (tries == 100) throw new InvalidOperationException("the Windows desktop is not ready");
                Thread.Sleep(100);
            }
        }

        public void Dispose()
        {
            timer.Dispose(); polish.Dispose(); if (stage != null) stage.Dispose();
            foreach (var h in hooks) Native.UnhookWinEvent(h);
            foreach (var h in dressed.ToList()) if (Native.IsWindow(h)) Wnd.Dress(h, false, false);
        }
    }
}
