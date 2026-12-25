using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using System.Xml.Linq;

namespace ZoneKeeper
{
    public class AppRule
    {
        public string Name = "";
        public string Exe = "";     // process file name that owns the main window
        public string Title = "";   // exact window title, only needed when an app has several main-looking windows (Steam)
        public string Launch = "";
        public string Args = "";

        public bool Matches(string exe, string title)
        {
            return Exe.Length > 0 && string.Equals(exe, Exe, StringComparison.OrdinalIgnoreCase)
                && (Title.Length == 0 || title == Title);
        }

        // Any of these running means the app is already open (or on its way), so it must not be launched again.
        public List<string> ProcessNames()
        {
            var names = new List<string>();
            if (Exe.Length > 0) names.Add(Path.GetFileNameWithoutExtension(Exe));
            if (Launch.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                string n = Path.GetFileNameWithoutExtension(Launch);
                if (!n.Equals("Update", StringComparison.OrdinalIgnoreCase) && !names.Contains(n)) names.Add(n);
            }
            return names;
        }
    }

    // A part of a monitor. Without splits it is one zone; otherwise its parts lie side by side, or on top of each other when Rows is set.
    public class Area
    {
        public bool Rows;
        public List<double> Splits = new List<double>();       // divider positions within this area, 0..1, ascending
        public List<Area> Parts = new List<Area>();            // one more than Splits

        public int Count() { return Splits.Count == 0 ? 1 : Parts.Sum(p => p.Count()); }
        public double Edge(int i) { return i < 0 ? 0 : i >= Splits.Count ? 1 : Splits[i]; }

        public void Clean(int depth)
        {
            var clean = new List<double>();
            foreach (double s in (Splits ?? new List<double>()).OrderBy(x => x))
                if (depth < 12 && s >= Zones.MinShare && s <= 1 - Zones.MinShare && (clean.Count == 0 || s - clean[clean.Count - 1] >= Zones.MinShare - 1e-9)) clean.Add(s);
            Splits = clean;
            Parts = clean.Count == 0 ? new List<Area>() : (Parts ?? new List<Area>()).Take(clean.Count + 1).Select(p => p ?? new Area()).ToList();
            while (clean.Count > 0 && Parts.Count < clean.Count + 1) Parts.Add(new Area());   // settings from before zones could be stacked have no parts
            foreach (var p in Parts) p.Clean(depth + 1);
        }

        // The area that directly holds a zone, and the zone's place in it. Null when this area is that zone itself.
        Area Holder(ref int zone, out int at)
        {
            for (at = 0; at < Parts.Count; at++)
            {
                if (Parts[at].Splits.Count == 0) { if (zone-- == 0) return this; continue; }
                int inner; Area found = Parts[at].Holder(ref zone, out inner);
                if (found != null) { at = inner; return found; }
            }
            return null;
        }

        protected void SplitZone(int zone, bool rows)
        {
            int at; Area holder = Holder(ref zone, out at);
            if (holder != null && holder.Rows == rows) { holder.Splits.Insert(at, (holder.Edge(at - 1) + holder.Edge(at)) / 2); holder.Parts.Insert(at + 1, new Area()); return; }
            Area a = holder == null ? this : holder.Parts[at];
            a.Rows = rows; a.Splits.Add(.5); a.Parts.Add(new Area()); a.Parts.Add(new Area());
        }

        // The neighbour in the same area takes the space.
        protected void RemoveZone(int zone)
        {
            int at; Area holder = Holder(ref zone, out at); if (holder == null) return;
            holder.Splits.RemoveAt(Math.Max(0, at - 1)); holder.Parts.RemoveAt(at);
            if (holder.Splits.Count > 0) return;
            Area only = holder.Parts[0]; holder.Rows = only.Rows; holder.Splits = only.Splits; holder.Parts = only.Parts;
            Flatten();
        }

        // Columns directly inside columns (or rows inside rows) become one row of columns, so that moving one line leaves the others alone.
        void Flatten()
        {
            for (int i = 0; i < Parts.Count; i++)
            {
                Area p = Parts[i]; p.Flatten();
                if (p.Splits.Count == 0 || p.Rows != Rows) continue;
                double from = Edge(i - 1), size = Edge(i) - from;
                Splits.InsertRange(i, p.Splits.Select(s => from + s * size).ToList()); Parts.RemoveAt(i); Parts.InsertRange(i, p.Parts); i += p.Parts.Count - 1;
            }
        }

        // How much of this area's width (or height, for rows) it needs so that every zone in it keeps the smallest size.
        double Need(bool rows, double smallest)
        {
            if (Splits.Count == 0) return smallest;
            return rows == Rows ? Enumerable.Range(0, Parts.Count).Max(i => Parts[i].Need(rows, smallest) / (Edge(i) - Edge(i - 1))) : Parts.Max(p => p.Need(rows, smallest));
        }

        // smallest: the smallest zone, as a share of this area
        public void Move(int split, double to, double smallest)
        {
            double low = Edge(split - 1) + Parts[split].Need(Rows, smallest), high = Edge(split + 1) - Parts[split + 1].Need(Rows, smallest);
            if (low <= high) Splits[split] = Math.Max(low, Math.Min(high, to));
        }
    }

    public class MonitorLayout : Area
    {
        public string Id = "";
        public List<AppRule> Apps = new List<AppRule>();       // one per zone; empty Exe = no app
        public List<string> Names = new List<string>();        // one per zone; empty = "Zone n"

        // The app stays in the left or upper half.
        public void Split(int zone, bool rows) { SplitZone(zone, rows); Apps.Insert(zone + 1, new AppRule()); Names.Insert(zone + 1, ""); }
        public void Remove(int zone) { if (Apps.Count < 2) return; RemoveZone(zone); Apps.RemoveAt(zone); Names.RemoveAt(zone); }
    }

    // Called a workspace in the app. The settings file keeps the first name, so that older settings stay readable.
    public class Preset
    {
        public string Name = "Default";
        public string Hotkey = "";      // optional
        public List<MonitorLayout> Monitors = new List<MonitorLayout>();
    }

    public class Config
    {
        public const string Version = "0.9.1";
        const string FirstHotkey = "Alt+K";   // short, and hardly used by other programs. Not Ctrl+Alt with a letter: that is AltGr, which types something on many keyboards
        public string Hotkey = FirstHotkey;     // snaps the open apps to their zones
        public string OpenHotkey = "";          // optional: also opens the missing ones
        public int Gap = 0;
        public bool OpenAppsAtStart = true;
        public bool ShiftDrag = true;
        public bool WinArrows = false;
        public bool PutBack = true;             // after a monitor or graphics driver change
        public string HighlightColor = "";      // "#RRGGBB", or empty to follow the Windows accent color
        public int HighlightOpacity = 10;       // percent, in steps of 10
        public string DragStyle = "soft";       // see Overlay.Styles
        public bool SnapEffect = true;
        public string SnapStyle = "edge";       // see SnapLight.Styles
        public int SnapReach = 40, SnapBrightness = 60;   // percent, in steps of 10
        public bool TidySwitch = true;          // switching presets minimises the apps of the previous one
        public bool RoundCorners = false;       // of windows in a zone
        public string Theme = "dark";           // or "light"; not taken from Windows
        public List<Preset> Presets = new List<Preset> { new Preset() };
        public int ActivePreset = 0;

        // Windows 10 has no rounded windows.
        public static readonly bool CanRound = Environment.OSVersion.Version.Build >= 22000;

        [ScriptIgnore] public Preset Current { get { return Presets[ActivePreset]; } }
        // Not saved, but still read: settings from before presets existed have "Monitors" at the top level.
        [ScriptIgnore] public List<MonitorLayout> Monitors { get { return Current.Monitors; } set { Current.Monitors = value; } }

        public void Normalize()
        {
            uint m, k;
            if (Hotkey == null || !HotkeyText.TryParse(Hotkey, out m, out k)) Hotkey = FirstHotkey;
            Gap = Math.Max(0, Math.Min(100, Gap));
            if (HighlightColor == null || !Regex.IsMatch(HighlightColor, "^#[0-9A-Fa-f]{6}$")) HighlightColor = "";
            HighlightOpacity = Tens(HighlightOpacity, 0); SnapReach = Tens(SnapReach, 1); SnapBrightness = Tens(SnapBrightness, 1);
            if (!Overlay.Styles.Contains(DragStyle)) DragStyle = Overlay.Styles[0];
            if (!SnapLight.Styles.Contains(SnapStyle)) SnapStyle = SnapLight.Styles[0];
            if (!CanRound) RoundCorners = false;
            if (Theme != "light") Theme = "dark";
            Presets = (Presets ?? new List<Preset>()).Where(p => p != null).ToList();
            if (Presets.Count == 0) Presets.Add(new Preset());
            ActivePreset = Math.Max(0, Math.Min(Presets.Count - 1, ActivePreset));
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase); var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Hotkey };
            if (string.IsNullOrEmpty(OpenHotkey) || !HotkeyText.TryParse(OpenHotkey, out m, out k) || !keys.Add(OpenHotkey)) OpenHotkey = "";
            foreach (var p in Presets)
            {
                string name = Trimmed(p.Name); if (name.Length == 0) name = "Workspace";
                p.Name = name; for (int n = 2; !names.Add(p.Name); n++) p.Name = name + " " + n;
                if (string.IsNullOrEmpty(p.Hotkey) || !HotkeyText.TryParse(p.Hotkey, out m, out k) || !keys.Add(p.Hotkey)) p.Hotkey = "";
                p.Monitors = CleanLayouts(p.Monitors);
            }
        }

        static int Tens(int percent, int least) { return Math.Max(least, Math.Min(10, (int)Math.Round(percent / 10.0))) * 10; }
        static string Trimmed(string s) { s = (s ?? "").Trim(); return s.Length > 40 ? s.Substring(0, 40) : s; }

        static List<MonitorLayout> CleanLayouts(List<MonitorLayout> layouts)
        {
            layouts = (layouts ?? new List<MonitorLayout>()).Where(x => x != null && !string.IsNullOrEmpty(x.Id)).ToList();
            foreach (var mon in layouts)
            {
                mon.Clean(0); int count = mon.Count();
                var apps = (mon.Apps ?? new List<AppRule>()).Take(count).Select(a => a ?? new AppRule()).ToList();
                while (apps.Count < count) apps.Add(new AppRule());
                foreach (var a in apps) { a.Name = a.Name ?? ""; a.Exe = a.Exe ?? ""; a.Title = a.Title ?? ""; a.Launch = a.Launch ?? ""; a.Args = a.Args ?? ""; }
                mon.Apps = apps;
                var zoneNames = (mon.Names ?? new List<string>()).Take(apps.Count).Select(Trimmed).ToList();
                while (zoneNames.Count < apps.Count) zoneNames.Add("");
                mon.Names = zoneNames;
            }
            return layouts;
        }

        // An unreadable file is set aside, never overwritten, and defaults are used.
        public static Config Load(string path, out string problem)
        {
            problem = null;
            if (!File.Exists(path)) return new Config();
            string text = File.ReadAllText(path);   // a locked file throws: better to stop than replace good settings
            Config c = null;
            try { c = new JavaScriptSerializer().Deserialize<Config>(text); } catch (Exception e) { problem = e.Message; }
            if (c == null)
            {
                string bad = path + ".broken-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
                File.Copy(path, bad, true);
                problem = "The settings file could not be read. It was kept as " + Path.GetFileName(bad) + ".";
                c = new Config();
            }
            c.Normalize();
            return c;
        }

        public void Save(string path)
        {
            Normalize();
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, new JavaScriptSerializer().Serialize(this), new UTF8Encoding(false));
            if (File.Exists(path)) File.Replace(tmp, path, null); else File.Move(tmp, path);
        }

        public Config Clone()
        {
            var js = new JavaScriptSerializer();
            return js.Deserialize<Config>(js.Serialize(this));
        }
    }

    public static class HotkeyText
    {
        public const uint Alt = 1, Ctrl = 2, Shift = 4, Win = 8;

        public static bool TryParse(string s, out uint mods, out uint vk)
        {
            mods = 0; vk = 0;
            foreach (string part in s.Split('+').Select(x => x.Trim()))
            {
                switch (part.ToLowerInvariant())
                {
                    case "ctrl": mods |= Ctrl; continue;
                    case "alt": mods |= Alt; continue;
                    case "shift": mods |= Shift; continue;
                    case "win": mods |= Win; continue;
                }
                Keys key;
                string name = part.Length == 1 && char.IsDigit(part[0]) ? "D" + part : part;
                if (vk != 0 || name.Length == 0 || char.IsDigit(name[0]) || !Enum.TryParse(name, true, out key) || (key & Keys.Modifiers) != 0) return false;
                vk = (uint)key;
            }
            // Shift alone would take over an ordinary typing key.
            return vk != 0 && ((mods & (Ctrl | Alt | Win)) != 0 || (vk >= (uint)Keys.F1 && vk <= (uint)Keys.F24));
        }

        // win: whether a Windows key is held, which Keys has no room for
        public static string Format(Keys data, bool win = false)
        {
            Keys k = data & Keys.KeyCode;
            if (k == Keys.ControlKey || k == Keys.Menu || k == Keys.ShiftKey || k == Keys.LWin || k == Keys.RWin || k == Keys.None) return null;
            string n = k >= Keys.D0 && k <= Keys.D9 ? k.ToString().Substring(1) : k.ToString();
            string s = (win ? "Win+" : "") + ((data & Keys.Control) != 0 ? "Ctrl+" : "") + ((data & Keys.Alt) != 0 ? "Alt+" : "") + ((data & Keys.Shift) != 0 ? "Shift+" : "") + n;
            uint m, v;
            return TryParse(s, out m, out v) ? s : null;
        }
    }

    public static class Zones
    {
        public const double MinShare = 0.03;

        // The line between two parts of an area.
        public class Divider { public Area Area; public int Index; public RECT In; public int At; }

        static RECT Piece(RECT r, bool rows, int from, int to) { return rows ? new RECT(r.Left, from, r.Right, to) : new RECT(from, r.Top, to, r.Bottom); }

        // Neighbouring zones use the same boundary number, so at gap 0 they touch exactly.
        static void Walk(RECT r, Area a, List<RECT> cells, List<Divider> lines)
        {
            if (a.Splits.Count == 0) { cells.Add(r); return; }
            int start = a.Rows ? r.Top : r.Left, size = a.Rows ? r.Height : r.Width, from = start;
            for (int i = 0; i <= a.Splits.Count; i++)
            {
                int to = i == a.Splits.Count ? start + size : start + (int)Math.Round(size * a.Splits[i]);
                if (i < a.Splits.Count) lines.Add(new Divider { Area = a, Index = i, In = r, At = to });
                Walk(Piece(r, a.Rows, from, to), a.Parts[i], cells, lines); from = to;
            }
        }

        public static List<Divider> Dividers(RECT work, Area a) { var lines = new List<Divider>(); Walk(work, a, new List<RECT>(), lines); return lines; }

        public static List<RECT> Compute(RECT work, Area a, int gap)
        {
            var cells = new List<RECT>(); Walk(work, a, cells, new List<Divider>());
            return cells.Select(c => new RECT(
                c.Left + (c.Left == work.Left ? gap : gap - gap / 2), c.Top + (c.Top == work.Top ? gap : gap - gap / 2),
                c.Right - (c.Right == work.Right ? gap : gap / 2), c.Bottom - (c.Bottom == work.Bottom ? gap : gap / 2))).ToList();
        }

        // Windows draws the frame's side/bottom border see-through. Content is the solid part:
        // the client edge where the border sits outside it, the frame edge where the app draws its own frame.
        public static RECT Content(RECT frame, RECT client, int border)
        {
            return new RECT(
                frame.Left + Clamp(client.Left - frame.Left, border), frame.Top,
                frame.Right - Clamp(frame.Right - client.Right, border),
                frame.Bottom - Clamp(frame.Bottom - client.Bottom, border));
        }

        static int Clamp(int v, int max) { return v < 0 || v > max ? 0 : v; }

        // The window rectangle that puts the solid content exactly on the zone.
        public static RECT WindowFor(RECT zone, RECT window, RECT content)
        {
            return new RECT(zone.Left - (content.Left - window.Left), zone.Top - (content.Top - window.Top),
                zone.Right + (window.Right - content.Right), zone.Bottom + (window.Bottom - content.Bottom));
        }

        public static int Next(int count, int current, int dir)
        {
            if (count == 0) return -1;
            if (current < 0) return dir < 0 ? count - 1 : 0;
            return (current + dir + count) % count;
        }

        public static int At(IList<RECT> zones, int x, int y)
        {
            for (int i = 0; i < zones.Count; i++) if (zones[i].Contains(x, y)) return i;
            return -1;
        }

        // The snap effect sits in the outer corner of the zone. For a zone as tall as its monitor that is the top
        // when the monitor is above another one, otherwise the bottom.
        public static bool LightAtTop(RECT zone, RECT monitor, IEnumerable<RECT> all)
        {
            if (zone.Height < monitor.Height * .8) return zone.Top + zone.Bottom < monitor.Top + monitor.Bottom;
            return all.Any(o => o.Top >= monitor.Bottom - monitor.Height / 4);
        }

        // Exact monitor first; a driver reinstall can change the instance part, so fall back to a unique model.
        public static string MatchMonitor(string wanted, IList<string> present)
        {
            if (present.Contains(wanted)) return wanted;
            string model = wanted.Split('#')[0];
            var same = present.Where(p => p.Split('#')[0] == model).ToList();
            return same.Count == 1 ? same[0] : null;
        }
    }

    public static class Launching
    {
        public static AppRule RuleFor(string exePath, string aumid)
        {
            var r = new AppRule { Exe = Path.GetFileName(exePath), Name = Path.GetFileNameWithoutExtension(exePath) };
            For(exePath, aumid, out r.Launch, out r.Args);
            if (r.Exe.Equals("steamwebhelper.exe", StringComparison.OrdinalIgnoreCase)) { r.Name = r.Title = "Steam"; }   // its friends list looks like a main window too
            else r.Name = Known(exePath) ?? (r.Name.Length > 0 ? char.ToUpper(r.Name[0]) + r.Name.Substring(1) : "");
            return r;
        }
        // The name a program gives itself: "Microsoft Edge", not "msedge".
        static string Known(string exePath)
        {
            try { string s = (FileVersionInfo.GetVersionInfo(exePath).FileDescription ?? "").Trim(); return s.Length == 0 || s.Length > 40 ? null : s; }
            catch (IOException) { return null; } catch (UnauthorizedAccessException) { return null; } catch (ArgumentException) { return null; }
        }

        // All apps in the Start menu, by name. Needs a thread of the kind that windows have.
        public static List<AppRule> Installed()
        {
            var list = new List<AppRule>();
            try
            {
                dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application"));
                foreach (dynamic i in shell.NameSpace("shell:AppsFolder").Items())
                {
                    AppRule r = null;
                    try { r = FromStart((string)i.Name, (string)i.Path, i.ExtendedProperty("System.Link.TargetParsingPath") as string, i.ExtendedProperty("System.Link.Arguments") as string, i.ExtendedProperty("System.AppUserModel.PackageInstallPath") as string); }
                    catch (IOException) { } catch (UnauthorizedAccessException) { } catch (System.Xml.XmlException) { } catch (System.Runtime.InteropServices.COMException) { } catch (ArgumentException) { }
                    if (r != null && !list.Exists(x => x.Exe.Equals(r.Exe, StringComparison.OrdinalIgnoreCase))) list.Add(r);
                }
            }
            catch (System.Runtime.InteropServices.COMException) { }   // then there is still the file dialog
            return list.OrderBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        // Null for what is not an app with a window of its own: web pages, uninstallers, web apps that run inside a browser, and Store apps that Windows shows in a window of its own.
        // shortcut: an app that starts through another program than the one with the window is not recognised, except Steam and Discord. Choosing it while it is open always works.
        public static AppRule FromStart(string name, string id, string file, string args, string folder)
        {
            if (string.IsNullOrEmpty(name) || name.IndexOf("uninstall", StringComparison.OrdinalIgnoreCase) >= 0) return null;
            args = args ?? "";
            if (!string.IsNullOrEmpty(file))
            {
                if (!file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || !File.Exists(file)) return null;
                string leaf = Path.GetFileName(file).ToLowerInvariant();
                if (leaf.EndsWith("_proxy.exe") || leaf.StartsWith("unins") || args.Contains("--app")) return null;
                if (leaf == "steam.exe") return new AppRule { Name = name, Title = "Steam", Exe = "steamwebhelper.exe", Launch = file };
                var start = Regex.Match(args, @"--processStart\s+""?([^""\s]+\.exe)""?", RegexOptions.IgnoreCase);
                if (start.Success) return new AppRule { Name = name, Exe = start.Groups[1].Value, Launch = file, Args = "--processStart " + start.Groups[1].Value };
                var r = new AppRule { Name = name, Exe = Path.GetFileName(file) }; For(file, null, out r.Launch, out r.Args); if (r.Launch == file) r.Args = args; return r;
            }
            if (string.IsNullOrEmpty(folder) || !id.Contains("!")) return null;
            string app = id.Substring(id.IndexOf('!') + 1); var part = XDocument.Load(Path.Combine(folder, "AppxManifest.xml")).Descendants().FirstOrDefault(e => e.Name.LocalName == "Application" && (string)e.Attribute("Id") == app);
            if (part == null || (string)part.Attribute("Executable") == null) return null;
            bool plain = (string)part.Attribute("EntryPoint") == "Windows.FullTrustApplication" || part.Attributes().Any(a => a.Name.LocalName == "RuntimeBehavior" && (a.Value == "packagedClassicApp" || a.Value == "win32App"));
            return plain ? new AppRule { Name = name, Exe = Path.GetFileName((string)part.Attribute("Executable")), Launch = "shell:AppsFolder\\" + id } : null;
        }

        // Paths inside versioned folders stop working after an update; return something that keeps working.
        public static void For(string exePath, string aumid, out string launch, out string args)
        {
            args = "";
            launch = exePath;
            if (exePath.IndexOf("\\WindowsApps\\", StringComparison.OrdinalIgnoreCase) >= 0 && !string.IsNullOrEmpty(aumid)) { launch = "shell:AppsFolder\\" + aumid; return; }
            var sq = Regex.Match(exePath, @"^(.*)\\app-[\d.]+\\([^\\]+\.exe)$", RegexOptions.IgnoreCase);
            if (sq.Success && File.Exists(sq.Groups[1].Value + "\\Update.exe")) { launch = sq.Groups[1].Value + "\\Update.exe"; args = "--processStart " + sq.Groups[2].Value; return; }
            var st = Regex.Match(exePath, @"^(.*)\\bin\\cef\\.*\\steamwebhelper\.exe$", RegexOptions.IgnoreCase);
            if (st.Success) launch = st.Groups[1].Value + "\\steam.exe";
        }
    }
}
