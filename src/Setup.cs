using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using Microsoft.Win32;

namespace ZoneKeeper
{
    // ZoneKeeper is one file that puts itself in its own folder and takes itself away again. Only for this user, so no administrator is needed.
    public static class Setup
    {
        public static string Home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "ZoneKeeper"), Menu = Environment.GetFolderPath(Environment.SpecialFolder.Programs), Entry = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\ZoneKeeper";
        public static string Exe { get { return Path.Combine(Home, "ZoneKeeper.exe"); } }
        public const string Title = "ZoneKeeper setup";   // of the questions below
        static string Link { get { return Path.Combine(Menu, "ZoneKeeper.lnk"); } }

        public static bool Installed(string exe) { return string.Equals(Path.GetFullPath(exe), Path.GetFullPath(Exe), StringComparison.OrdinalIgnoreCase); }
        // Started for the first time from anywhere else. Someone who chose a folder of their own has settings next to the program.
        public static bool Elsewhere(string exe) { return !Installed(exe) && !File.Exists(Path.Combine(Path.GetDirectoryName(exe), "settings.json")); }
        // A program started inside a zip file runs from a temporary copy, which is thrown away later, with the settings. Other folders may not be writable.
        public static bool CanStay(string exe)
        {
            string dir = Path.GetDirectoryName(Path.GetFullPath(exe)) + "\\"; if (dir.StartsWith(Path.GetFullPath(Path.GetTempPath()), StringComparison.OrdinalIgnoreCase) || dir.IndexOf("\\AppData\\Local\\Temp\\", StringComparison.OrdinalIgnoreCase) >= 0) return false;
            try { string test = Path.Combine(dir, "zk-" + Guid.NewGuid().ToString("N")); File.WriteAllText(test, ""); File.Delete(test); return true; } catch (IOException) { return false; } catch (UnauthorizedAccessException) { return false; }
        }
        public static Version Have { get { Version v; return File.Exists(Exe) && Version.TryParse(FileVersionInfo.GetVersionInfo(Exe).FileVersion, out v) ? new Version(v.Major, v.Minor, Math.Max(0, v.Build)) : null; } }

        public static Ask Question(bool stay, bool newer)
        {
            return Named(newer ? new Ask("Update to version " + Config.Version + "?", "ZoneKeeper is already on this PC.\nYour zones and settings stay as they are.", "Cancel", "Update", true)
                : new Ask("Install ZoneKeeper?", stay ? "It gets its own folder and a place in the Start menu.\nNo administrator needed." : "In a zip file or a temporary folder, your settings\nwould get lost. Installing takes only a moment.", stay ? "Run from here" : "Cancel", "Install", true));
        }
        public static Ask Farewell() { return Named(new Ask("Remove ZoneKeeper?", "Your zones and settings are deleted too.\nYour apps stay as they are.", "Remove", "Keep")); }
        static Ask Named(Ask q) { q.Text = Title; return q; }

        // Also brings an older version up to date; settings stay.
        public static void Install(string from)
        {
            Directory.CreateDirectory(Home);
            if (!Installed(from))
            {
                string fresh = Exe + ".new"; File.WriteAllBytes(fresh, File.ReadAllBytes(from));   // not File.Copy, which takes along the mark that makes Windows ask again at every start
                if (File.Exists(Exe)) Updates.Swap(Exe, fresh); else File.Move(fresh, Exe);
            }
            string mine = Path.Combine(Path.GetDirectoryName(from), "settings.json"), own = Path.Combine(Home, "settings.json"); if (File.Exists(mine) && !File.Exists(own)) File.Copy(mine, own);   // moving in from a folder of their own
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")); dynamic link = shell.CreateShortcut(Link); link.TargetPath = Exe; link.WorkingDirectory = Home; link.Description = "Set your zones once. Your apps stay put."; link.Save();
            Register();
        }
        // The line in Windows' list of installed apps, with its Uninstall button.
        public static void Register()
        {
            using (var k = Registry.CurrentUser.CreateSubKey(Entry))
            {
                k.SetValue("DisplayName", "ZoneKeeper"); k.SetValue("DisplayVersion", Config.Version); k.SetValue("DisplayIcon", Exe); k.SetValue("Publisher", "ZoneKeeper"); k.SetValue("InstallLocation", Home); k.SetValue("UninstallString", "\"" + Exe + "\" --uninstall"); k.SetValue("QuietUninstallString", "\"" + Exe + "\" --uninstall --quiet");   // quiet: for tools like winget
                k.SetValue("EstimatedSize", (int)(new FileInfo(Exe).Length / 1024)); k.SetValue("NoModify", 1); k.SetValue("NoRepair", 1);
            }
        }

        public static void Refresh(string exe) { if (Installed(exe)) Register(); }

        // Takes away only what is ZoneKeeper's own; a folder with anything else in it stays.
        public static void Remove(string exe)
        {
            string dir = Path.GetDirectoryName(Path.GetFullPath(exe));
            if (Installed(exe)) { File.Delete(Link); Registry.CurrentUser.DeleteSubKeyTree(Entry, false); }
            foreach (string own in new[] { "settings.json", "settings.json.tmp", "zonekeeper.log", Path.GetFileName(exe) + ".old", Path.GetFileName(exe) + ".new" }) File.Delete(Path.Combine(dir, own));
            foreach (string kept in Directory.GetFiles(dir, "settings.json.broken-*")) File.Delete(kept);
            // A running program cannot delete itself, so Windows' command line does it a moment later.
            var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), "/d /s /c \"(for /l %i in (1,1,20) do @if exist \"%ZK_EXE%\" (ping -n 2 127.0.0.1 >nul & del /f /q \"%ZK_EXE%\")) & rd \"%ZK_DIR%\"\"") { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Environment.SystemDirectory };
            psi.EnvironmentVariables["ZK_EXE"] = Path.GetFullPath(exe); psi.EnvironmentVariables["ZK_DIR"] = dir; Process.Start(psi).Dispose();
        }

        // Asks the ZoneKeeper that runs now to quit. False when it does not.
        public static bool Quit(string single)
        {
            for (int i = 0; i < 100; i++)
            {
                Mutex running; if (!Mutex.TryOpenExisting(single, out running)) return true; running.Dispose();
                EventWaitHandle quit; if (EventWaitHandle.TryOpenExisting(single + "-quit", out quit)) using (quit) quit.Set();
                Thread.Sleep(100);
            }
            return false;
        }
    }
}
