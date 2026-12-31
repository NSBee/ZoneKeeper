using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using Windows.ApplicationModel;
using Windows.ApplicationModel.Activation;
using Windows.Foundation;

namespace ZoneKeeper
{
    // The copy from the Microsoft Store: the Store installs, updates and removes it, its folder cannot be written to, and Windows has its own switch for starting at sign-in.
    public static class Store
    {
        public const string Page = "ms-windows-store://pdp/?productid=9NKXFP3CGZ2L";
        public static readonly bool App = Packaged();
        // Starts the installed version, whatever its number; the real folder has the number in its name. Windows removes it together with the app.
        public static readonly string Alias = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\WindowsApps\NSBee.ZoneKeeper_atxhas8chnqgc\ZoneKeeper.exe");
        // By name: a program that another Store app starts, such as Windows Terminal, can carry the name of that app.
        static bool Packaged() { int n = 200; var s = new StringBuilder(n); return Native.GetCurrentPackageFullName(ref n, s) == 0 && s.ToString().StartsWith("NSBee.ZoneKeeper_", StringComparison.Ordinal); }

        // Windows keeps this folder apart for the Store copy, and deletes it together with the app. Someone who had the copy from GitHub keeps their zones.
        public static string Folder(out bool moved)
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ZoneKeeper"), own = Path.Combine(dir, "settings.json"), before = Path.Combine(Setup.Home, "settings.json");
            Directory.CreateDirectory(dir); moved = !File.Exists(own) && File.Exists(before); if (moved) File.Copy(before, own); return dir;
        }

        // Methods that use Windows' own types stay apart, so that they are only looked for when they are needed.
        [MethodImpl(MethodImplOptions.NoInlining)] public static bool AtSignIn() { var a = AppInstance.GetActivatedEventArgs(); return a != null && a.Kind == ActivationKind.StartupTask; }
        [MethodImpl(MethodImplOptions.NoInlining)] public static bool Starts() { return On(Wait(StartupTask.GetAsync("ZoneKeeper")).State); }
        [MethodImpl(MethodImplOptions.NoInlining)] public static bool Start(bool on)
        {
            var t = Wait(StartupTask.GetAsync("ZoneKeeper")); if (!on) { t.Disable(); return true; }
            return On(Wait(t.RequestEnableAsync()));   // not when the user has switched it off in Windows' own list
        }
        static bool On(StartupTaskState s) { return s == StartupTaskState.Enabled || s == StartupTaskState.EnabledByPolicy; }
        static T Wait<T>(IAsyncOperation<T> o) { for (int i = 0; o.Status == AsyncStatus.Started && i < 500; i++) Thread.Sleep(10); return o.GetResults(); }
    }
}
