using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("ZoneKeeper")]
[assembly: AssemblyProduct("ZoneKeeper")]
[assembly: AssemblyDescription("Set your zones once. Your apps stay put.")]
[assembly: AssemblyVersion(ZoneKeeper.Config.Version)]

namespace ZoneKeeper
{
    class Tray : ApplicationContext
    {
        readonly string exe = Application.ExecutablePath;
        readonly string settings, logFile;
        readonly NotifyIcon icon; readonly Icon awake, asleep;   // asleep: while paused
        readonly Engine engine;
        readonly Input input;
        readonly ToolStripMenuItem reset, openAll, pause, presets;
        readonly object logLock = new object();
        string lastLog;
        Config config;
        ZoneEditor editor; SettingsForm form; Welcome welcome;

        public Tray(bool atSignIn, bool updated)
        {
            bool moved = false; string dir = Store.App ? Store.Folder(out moved) : Path.GetDirectoryName(exe);
            settings = Path.Combine(dir, "settings.json"); logFile = Path.Combine(dir, "zonekeeper.log");
            try { if (File.Exists(logFile) && new FileInfo(logFile).Length > 200000) File.Delete(logFile); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            Log("Started" + (atSignIn ? " at sign-in" : ""));
            string problem;
            bool first = !File.Exists(settings);
            config = Config.Load(settings, out problem);
            if (problem != null) Log(problem);

            Theme.Use(config.Theme);
            engine = new Engine(config) { Log = Log, Tell = Tell };
            input = new Input(engine) { SwitchPreset = SwitchTo, OpenMissing = () => OpenAll(0) };
            presets = Theme.Item("Workspaces", delegate { });
            reset = Theme.Item("Snap apps to zones", () => engine.ResetAll());
            pause = Theme.Item("Pause", () => { engine.Paused = !engine.Paused; pause.Checked = engine.Paused; reset.Enabled = openAll.Enabled = presets.Enabled = !engine.Paused; icon.Icon = engine.Paused ? asleep : awake; icon.Text = engine.Paused ? "ZoneKeeper (paused)" : "ZoneKeeper"; });
            openAll = Theme.Item("Open missing apps", () => OpenAll(0));
            var menu = new ContextMenuStrip(); Theme.Menu(menu); Theme.Menu(presets.DropDown);
            menu.Items.AddRange(new ToolStripItem[] {
                reset, openAll, presets, new ToolStripSeparator(), Theme.Item("Edit zones and apps...", EditZones), Theme.Item("Settings...", ShowSettings), pause,
                new ToolStripSeparator(), Theme.Item("Quit ZoneKeeper", ExitThread) });
            awake = Glyph.Load(SystemInformation.SmallIconSize); asleep = Glyph.Gray(awake);
            icon = new NotifyIcon { Icon = awake, ContextMenuStrip = menu, Text = "ZoneKeeper", Visible = true };
            icon.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) ShowSettings(); };
            problem = input.Apply() ?? problem;
            Labels();
            if (problem != null) Tell(problem);
            if (first) Greet();
            else if (config.OpenAppsAtStart && !updated) engine.OpenApps(atSignIn ? 500 : 0);
            if (Store.App) ThreadPool.QueueUserWorkItem(delegate { try { SignIn.Keep(moved); } catch (Exception e) { if (e is OutOfMemoryException) throw; Log("The start at sign-in could not be checked: " + e.Message); } });
        }

        public void OpenAll(int delay) { if (engine.Paused) return; engine.ResetAll(); engine.OpenApps(delay); }

        void SwitchTo(int i)
        {
            if (editor != null || welcome != null || i >= config.Presets.Count) return;   // the open editor would save the old choice back
            if (form != null && form.Unsaved) { Front(); return; }
            var c = config.Clone(); c.ActivePreset = i;
            Log("Switching to workspace " + (i + 1));
            Use(c, true); if (form != null) form.Reload(config);
        }

        void Labels()
        {
            reset.ShortcutKeyDisplayString = config.Hotkey; openAll.ShortcutKeyDisplayString = config.OpenHotkey;
            presets.DropDownItems.Clear();
            for (int i = 0; i < config.Presets.Count; i++)
            {
                int n = i; var p = config.Presets[i];
                var item = Theme.Item(p.Name, () => SwitchTo(n)); item.Checked = i == config.ActivePreset; item.ShortcutKeyDisplayString = p.Hotkey;
                presets.DropDownItems.Add(item);
            }
            presets.DropDownItems.Add(new ToolStripSeparator()); presets.DropDownItems.Add(Theme.Item("Manage workspaces...", () => { ShowSettings(); if (form != null) form.Go("Workspaces"); }));
        }
        void Tell(string s) { Log(s); icon.ShowBalloonTip(8000, "ZoneKeeper", s, ToolTipIcon.Warning); }

        void Log(string s)
        {
            try
            {
                lock (logLock)
                {
                    if (s == lastLog) return;   // a repeating error must not fill the disk
                    lastLog = s;
                    File.AppendAllText(logFile, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff  ") + s + Environment.NewLine);
                }
            }
            catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        bool Use(Config c, bool switching = false)
        {
            try { c.Save(settings); }
            catch (Exception e) { MessageBox.Show(Form.ActiveForm, "The settings could not be saved.\n\n" + e.Message, "ZoneKeeper"); return false; }
            config = c; Theme.Use(c.Theme);
            if (switching) engine.Switch(c); else engine.Apply(c);
            string problem = input.Apply();
            Labels();
            if (problem != null) Tell(problem);
            return true;
        }

        void EditZones()
        {
            if (welcome != null) welcome.Focus();
            else if (editor != null) editor.Focus();
            else if (form != null) form.EditZones();   // so that neither undoes the changes of the other
            else Edit(config, c => { if (c != null && Use(c)) engine.ResetAll(); });
        }
        void Edit(Config c, Action<Config> done) { Theme.Use(c.Theme); editor = new ZoneEditor(c, r => { editor = null; done(r); }); editor.Show(); }

        bool StartAtSignIn(bool on)
        {
#if TEST
            Log("Start at sign-in: " + on); return true;   // the real setting belongs to the installed copy
#else
            if (SignIn.Set(on, exe)) return true;
            Tell(Store.App ? "Windows did not allow it. Switch ZoneKeeper on in Windows Settings > Apps > Startup." : "Windows did not accept the change to starting at sign-in."); return false;
#endif
        }

        // The first time: a card, the zone editor with tips, and a last card. Comes back at the next start until the zones are saved or it is skipped.
        void Greet()
        {
            Theme.Scale = Welcome.Lead(Wnd.Monitors()).Scale;
            welcome = new Welcome(new FirstCard(() => FirstZones(true)), () => { Use(config); FirstZones(false); });
            welcome.Show();
        }
        void FirstZones(bool tips)
        {
            if (editor != null) return;
            editor = new ZoneEditor(config, c =>
            {
                bool guided = editor.Guided; editor = null;
                if (c == null) { if (guided) Greet(); return; }
                if (!Use(c)) return;
                engine.ResetAll(); if (!guided) return;
                bool any = c.Monitors.Any(m => m.Apps.Any(a => a.Exe.Length > 0)); var since = DateTime.UtcNow; engine.OpenApps(0);   // apps that are closed open now, so that the card is right
                var wait = new System.Windows.Forms.Timer { Interval = any ? 1300 : 200 };   // first the apps are seen moving
                wait.Tick += delegate { bool late = (DateTime.UtcNow - since).TotalSeconds > 30; if (any && engine.Busy && !late) { wait.Interval = 300; return; } wait.Dispose(); if (form == null && editor == null) Finale(any && !engine.Busy); }; wait.Start();
            }, tips) { Opened = () => { if (welcome != null) welcome.Close(); welcome = null; }, Skipped = () => Use(config) };
            editor.Show();
        }
        void Finale(bool any)
        {
            Theme.Scale = Welcome.Lead(Wnd.Monitors()).Scale; LastCard card = null;
            Action<bool, bool> end = (accept, settings) =>
            {
                if (welcome == null) return;
                var c = config.Clone(); c.Hotkey = card.Shortcut.Shortcut; if (accept) c.OpenAppsAtStart = card.Open.Checked; bool start = accept && card.SignIn.Checked; welcome.Close(); welcome = null;
                if (c.Hotkey != config.Hotkey || c.OpenAppsAtStart != config.OpenAppsAtStart) Use(c); if (start && !SignIn.IsOn(exe)) StartAtSignIn(true);
                if (settings) ShowSettings();
            };
            card = new LastCard(any, config.Hotkey, Input.FancyZonesRunning(), busy => { if (busy) input.ReleaseHotkeys(); else input.Apply(); }, settings => end(true, settings)) { Escape = () => end(false, false) };
            welcome = new Welcome(card, null, IconAt()); welcome.Show();
        }

        // Where the tray icon is; while it is hidden, that is the arrow it is hidden behind.
        RECT? IconAt()
        {
            var hidden = BindingFlags.Instance | BindingFlags.NonPublic; var window = typeof(NotifyIcon).GetField("window", hidden); var id = typeof(NotifyIcon).GetField("id", hidden); RECT at;
            if (window == null || id == null) return null;
            var i = new NOTIFYICONIDENTIFIER { Size = System.Runtime.InteropServices.Marshal.SizeOf(typeof(NOTIFYICONIDENTIFIER)), Window = ((NativeWindow)window.GetValue(icon)).Handle, Id = (int)id.GetValue(icon) };
            return Native.Shell_NotifyIconGetRect(ref i, out at) == 0 ? at : (RECT?)null;
        }

        void Front() { if (form.WindowState == FormWindowState.Minimized) form.WindowState = FormWindowState.Normal; form.Activate(); }

        void ShowSettings()
        {
            if (welcome != null) { welcome.Focus(); return; }
            if (editor != null) { editor.Focus(); return; }
            if (form != null) { Front(); return; }
            bool on = SignIn.IsOn(exe), zones = false; Theme.Use(config.Theme);
            POINT mouse; Native.GetCursorPos(out mouse); Theme.Scale = Wnd.ScaleOf(Native.MonitorFromPoint(mouse, 2));   // it opens on the monitor with the mouse
            var f = form = new SettingsForm(config, on, engine.ZonesAround);
            f.Use = () =>
            {
                bool move = zones || f.Result.Gap != config.Gap || config.DynamicZones && !f.Result.DynamicZones;
                if (!Use(f.Result, f.Switched)) return null;
                if (move && !f.Switched) engine.ResetAll();
                if (f.SignIn != on) { if (StartAtSignIn(f.SignIn)) on = f.SignIn; else f.SignIn = on; }
                return config;
            };
            f.Bar.Restart = fresh =>
            {
                Updates.Swap(exe, fresh);
                try { Engine.DefaultStart(new AppRule { Launch = exe, Args = "--updated" }); } catch (Exception e) { if (e is OutOfMemoryException) throw; Log("The new version could not be started: " + e.Message); Updates.Undo(exe); throw new IOException(e.Message, e); }
                Log("Updating"); ExitThread();
            };
            f.Edit = c => { f.Cloak(true); Edit(c, r => { f.Cloak(false); zones = true; f.ZonesDone(r); zones = false; }); };
            f.Recording = busy => { if (busy) input.ReleaseHotkeys(); else input.Apply(); };
            f.FormClosed += delegate { form = null; input.Apply(); Theme.Use(config.Theme); };
            f.Show(); f.Activate();
        }

        public void Updated() { Setup.Refresh(exe); ThreadPool.QueueUserWorkItem(delegate { Updates.Clean(exe); }); ShowSettings(); if (form != null) form.Bar.Updated(); }

        protected override void ExitThreadCore()
        {
            Log("Quit"); if (form != null) form.Close(); if (welcome != null) welcome.Close();
            icon.Visible = false; icon.Dispose(); input.Dispose(); engine.Dispose();
            base.ExitThreadCore();
        }

#if TEST
        const string Single = "Local\\ZoneKeeperTest";   // lets tests run beside the installed copy
#else
        const string Single = "Local\\ZoneKeeper";
#endif

        // Everything that is not simply starting: putting ZoneKeeper in its place, and taking it away. True when that is all there was to do.
        static bool Placed(string exe, string[] args)
        {
            if (Store.App) return false;
#if TEST
            string root = Environment.GetEnvironmentVariable("ZK_ROOT"); if (root == null) return false;   // tests have their own places for everything
            Setup.Home = root + "\\Home"; Setup.Menu = root + "\\Menu"; Setup.Entry = "Software\\ZoneKeeperTest"; string api = Environment.GetEnvironmentVariable("ZK_API"); if (api != null) Updates.Latest = api;
#endif
            bool away = args.Contains("--uninstall"), now = args.Contains("--install"), quiet = args.Contains("--quiet"), only; if (!away && !now && !Setup.Elsewhere(exe)) return false;
            // One question at a time: a second one would keep the program file in use while the first takes it away.
            using (var one = new Mutex(true, Single + "-setup", out only))
            {
                if (!only) { if (now || quiet) { Environment.ExitCode = 1; return true; } IntPtr open = Native.FindWindow(null, Setup.Title); if (open != IntPtr.Zero) Native.SetForegroundWindow(open); return true; }
                bool done = Place(exe, away, now, quiet); GC.KeepAlive(one); return done;
            }
        }
        static bool Place(string exe, bool away, bool now, bool quiet)
        {
            if (away)
            {
                if (!quiet) using (var q = Setup.Farewell()) if (q.ShowDialog() != DialogResult.OK) return true;
                if (!Stopped(quiet)) { Environment.ExitCode = 1; return true; }
#if !TEST
                if (SignIn.IsOn(exe)) SignIn.Set(false, exe);
#endif
                Setup.Remove(exe); return true;
            }
            var have = Setup.Have; bool newer = have != null && have < Updates.Mine;
            if (!now && have != null && !newer) { Engine.DefaultStart(new AppRule { Launch = Setup.Exe }); return true; }   // it is installed already
            if (!now)
            {
                bool stay = Setup.CanStay(exe) && !newer;
                using (var q = Setup.Question(stay, newer))
                { var a = q.ShowDialog(); if (a == DialogResult.No && stay) return false; if (a != DialogResult.OK) return true; }
            }
            if (!Stopped(quiet)) { Environment.ExitCode = 1; return true; }
#if TEST
            Setup.Install(exe);
#else
            bool starts = SignIn.IsOn(exe); Setup.Install(exe); if (starts) SignIn.Set(true, Setup.Exe);
#endif
            Engine.DefaultStart(new AppRule { Launch = Setup.Exe, Args = have != null ? "--updated" : "" }); return true;
        }
        static bool Stopped(bool quiet) { if (Setup.Quit(Single)) return true; if (!quiet) MessageBox.Show("Please quit ZoneKeeper from its icon in the system tray first, and then try again.", "ZoneKeeper"); return false; }

        // The user switched the Store copy off in Windows' own list, which knows nothing of the task. When Windows does not answer, it starts.
        static bool SwitchedOff() { try { return !Store.Starts(); } catch (Exception e) { if (e is OutOfMemoryException) throw; return false; } }

        [STAThread]
        static void Main(string[] args)
        {
            Native.SetDefaultDllDirectories(0x800);   // before anything else: otherwise a library that someone planted in the Downloads folder would be used instead of the one from Windows
            bool mine, updated = args.Contains("--updated"); Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
            try { if (Placed(Application.ExecutablePath, args)) return; }
            catch (Exception e) { if (!(e is IOException || e is UnauthorizedAccessException || e is System.Security.SecurityException)) throw; Environment.ExitCode = 1; if (!args.Contains("--quiet")) MessageBox.Show("That did not work.\n\n" + e.Message, "ZoneKeeper"); return; }
            bool task = args.Contains("--signin"), atSignIn = task || Store.App && Store.AtSignIn();
            if (Store.App && task && SwitchedOff()) { SignIn.Keep(false); return; }
            using (var once = new Mutex(true, Single, out mine))
            using (var again = new EventWaitHandle(false, EventResetMode.AutoReset, Single + "-open")) using (var quit = new EventWaitHandle(false, EventResetMode.AutoReset, Single + "-quit"))
            {
                if (!mine && updated) try { mine = once.WaitOne(20000); } catch (AbandonedMutexException) { mine = true; }   // the version before this one is just ending
                if (!mine) { if (!atSignIn) { Native.AllowSetForegroundWindow(-1); again.Set(); } return; }   // already running: ask that copy to show its window, in front, but not when Windows starts it a second time at sign-in
                Tray tray = null;
                Application.ThreadException += (s, e) => { if (tray != null) tray.Log("Unexpected error: " + e.Exception); };
                try { tray = new Tray(atSignIn, updated); }
                catch (Exception e) { if (!(e is IOException || e is UnauthorizedAccessException)) throw; MessageBox.Show("ZoneKeeper could not start because its settings could not be read.\n\n" + e.Message, "ZoneKeeper"); return; }
                using (var ui = new Control())
                {
                    var h = ui.Handle;
                    ThreadPool.RegisterWaitForSingleObject(again, delegate { try { ui.BeginInvoke((Action)tray.ShowSettings); } catch (InvalidOperationException) { } }, null, -1, false);
                    ThreadPool.RegisterWaitForSingleObject(quit, delegate { try { ui.BeginInvoke((Action)tray.ExitThread); } catch (InvalidOperationException) { } }, null, -1, true);
                    if (updated) ui.BeginInvoke((Action)tray.Updated);
                    Application.Run(tray);
                }
                GC.KeepAlive(once);
            }
        }
    }
}
