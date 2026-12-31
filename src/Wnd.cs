using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace ZoneKeeper
{
    public class MonitorInfo
    {
        public string Id, Name; public RECT Full, Work; public IntPtr Handle; public int Number; public bool Main; public double Scale = 1;
        public string Label { get { return "Monitor " + Number + (Main ? " (main)" : ""); } }
    }

    public enum PlaceResult { InPlace, Moved, Refused, Denied, Skip }   // Denied: it runs as administrator and we do not

    // Everything that reads or moves other programs' windows.
    public static class Wnd
    {
        const int WS_THICKFRAME = 0x40000, WS_CHILD = 0x40000000;
        const int WS_EX_TOOLWINDOW = 0x80, WS_EX_TOPMOST = 8, WS_EX_NOACTIVATE = 0x08000000;
        const uint SWP_NOZORDER = 4, SWP_NOACTIVATE = 0x10, SWP_NOOWNERZORDER = 0x200, SWP_ASYNC = 0x4000;
        const int DWM_CORNER = 33, DWM_BORDER = 34;
        static readonly int OwnPid = Process.GetCurrentProcess().Id;

        public static List<MonitorInfo> Monitors()
        {
            var list = new List<MonitorInfo>();
            Native.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (m, dc, r, l) =>
            {
                var i = new MONITORINFOEX { cbSize = Marshal.SizeOf(typeof(MONITORINFOEX)) };
                if (!Native.GetMonitorInfo(m, ref i)) return true;
                var d = new DISPLAY_DEVICE { cb = Marshal.SizeOf(typeof(DISPLAY_DEVICE)) };
                string id = i.szDevice, name = i.szDevice; int number;
                if (Native.EnumDisplayDevices(i.szDevice, 0, ref d, 1))   // 1: interface name, stable across reboots
                {
                    string[] p = d.DeviceID.Split('#');
                    if (p.Length >= 3) { id = p[1] + "#" + p[2]; name = p[1]; }
                }
                list.Add(new MonitorInfo { Id = id, Name = name, Full = i.rcMonitor, Work = i.rcWork, Handle = m, Main = (i.dwFlags & 1) != 0, Scale = ScaleOf(m), Number = int.TryParse(i.szDevice.Replace("\\\\.\\DISPLAY", ""), out number) ? number : 0 });
                return true;
            }, IntPtr.Zero);
            // Windows can skip numbers after a driver change; keep its order but count 1, 2, 3.
            int next = 1; foreach (var m in list.OrderBy(o => o.Number).ToList()) m.Number = next++;
            return list;
        }

        // Windows' scale of one monitor: 1.5 = 150%.
        public static double ScaleOf(IntPtr monitor) { uint x, y; return Native.GetDpiForMonitor(monitor, 0, out x, out y) == 0 ? x / 96.0 : Theme.SystemScale; }

        public static string TitleOf(IntPtr h) { var s = new StringBuilder(512); Native.GetWindowText(h, s, 512); return s.ToString(); }
        public static string ClassOf(IntPtr h) { var s = new StringBuilder(256); Native.GetClassName(h, s, 256); return s.ToString(); }

        public static string ExePath(IntPtr h)
        {
            uint pid; Native.GetWindowThreadProcessId(h, out pid);
            IntPtr p = Native.OpenProcess(0x1000, false, pid);
            if (p == IntPtr.Zero) return "";
            try { var s = new StringBuilder(1024); int n = 1024; return Native.QueryFullProcessImageName(p, 0, s, ref n) ? s.ToString() : ""; }
            finally { Native.CloseHandle(p); }
        }

        static string AppId(IntPtr h)   // Store apps only
        {
            uint pid; Native.GetWindowThreadProcessId(h, out pid);
            IntPtr p = Native.OpenProcess(0x1000, false, pid);
            if (p == IntPtr.Zero) return "";
            try { var s = new StringBuilder(256); int n = 256; return Native.GetApplicationUserModelId(p, ref n, s) == 0 ? s.ToString() : ""; }
            finally { Native.CloseHandle(p); }
        }

        // Open programs the user can pick from in the editor, one entry per program.
        public static List<AppRule> OpenApps()
        {
            var list = new List<AppRule>();
            foreach (IntPtr h in MainWindows())
            {
                uint pid; Native.GetWindowThreadProcessId(h, out pid);
                string path = ExePath(h);
                if (path.Length == 0 || pid == OwnPid || TitleOf(h).Length == 0) continue;
                // ApplicationFrameHost hosts many different Store apps, so its name does not identify one.
                if (path.EndsWith("\\ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase)) continue;
                AppRule r = Launching.RuleFor(path, AppId(h));
                if (!list.Exists(x => x.Exe.Equals(r.Exe, StringComparison.OrdinalIgnoreCase))) list.Add(r);
            }
            return list;
        }

        static bool Resizable(IntPtr h)
        {
            int style = Native.GetWindowLong(h, -16), ex = Native.GetWindowLong(h, -20);
            return (style & WS_THICKFRAME) != 0 && (style & WS_CHILD) == 0 && (ex & (WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE)) == 0;
        }

        // Splash screens and updaters are not resizable; pop-ups have an owner; picture-in-picture is topmost.
        public static bool IsMain(IntPtr h)
        {
            if (!Native.IsWindowVisible(h) || !Resizable(h) || Native.GetWindow(h, 4) != IntPtr.Zero) return false;
            if ((Native.GetWindowLong(h, -20) & WS_EX_TOPMOST) != 0) return false;
            int cloaked; Native.DwmGetWindowAttribute(h, 14, out cloaked, 4);
            return (cloaked & 1) == 0;   // 2 = on another virtual desktop, which still counts
        }

        public static bool IsOwn(IntPtr h) { uint pid; Native.GetWindowThreadProcessId(h, out pid); return pid == OwnPid; }

        // A window the user may snap by hand or with Win+arrows.
        public static bool CanSnap(IntPtr h)
        {
            if (h == IntPtr.Zero || !Native.IsWindowVisible(h) || !Resizable(h)) return false;
            uint pid; Native.GetWindowThreadProcessId(h, out pid);
            return pid != OwnPid && !IsFullScreen(h);
        }

        public static bool IsFullScreen(IntPtr h)
        {
            if (Native.IsZoomed(h) || Native.IsIconic(h)) return false;
            // Programs drop the sizing border when they go full screen. One that still has it only fills a zone as large as the monitor, which happens
            // with a hidden taskbar, or on a monitor without one.
            if ((Native.GetWindowLong(h, -16) & WS_THICKFRAME) != 0) return false;
            RECT r; Native.GetWindowRect(h, out r);
            var mi = new MONITORINFOEX { cbSize = Marshal.SizeOf(typeof(MONITORINFOEX)) };
            Native.GetMonitorInfo(Native.MonitorFromWindow(h, 2), ref mi);
            RECT m = mi.rcMonitor;
            return r.Left <= m.Left && r.Top <= m.Top && r.Right >= m.Right && r.Bottom >= m.Bottom;
        }

        // A taskbar that hides itself cannot come up in front of a window without a normal frame that covers the whole monitor: Windows takes that for a
        // full-screen game. Two pixels at its edge are enough; browsers do the same. Only asked for a zone as large as the monitor.
        static RECT askedFor, answer; static DateTime askedAt;
        public static RECT BesideHiddenBar(RECT monitor)
        {
            if (askedFor.Same(monitor) && (DateTime.UtcNow - askedAt).TotalSeconds < 1) return answer;
            RECT r = monitor; IntPtr shell = Native.FindWindow("Shell_TrayWnd", null);
            if (shell != IntPtr.Zero && !Native.IsHungAppWindow(shell))
                for (uint edge = 0; edge < 4; edge++)   // left, top, right, bottom
                {
                    var b = new APPBARDATA { Size = Marshal.SizeOf(typeof(APPBARDATA)), Edge = edge, At = monitor };
                    if (Native.SHAppBarMessage(11, ref b) == IntPtr.Zero) continue;
                    if (edge == 0) r.Left += 2; else if (edge == 1) r.Top += 2; else if (edge == 2) r.Right -= 2; else r.Bottom -= 2;
                }
            askedFor = monitor; askedAt = DateTime.UtcNow; return answer = r;
        }

        // Holding a mouse button, or in something full screen such as a game. The desktop itself also covers a whole monitor, but does not count.
        public static bool UserIsOccupied()
        {
            if ((Native.GetAsyncKeyState(1) & 0x8000) != 0) return true;
            IntPtr h = Native.GetForegroundWindow(); if (h == IntPtr.Zero || h == Native.GetShellWindow()) return false;
            string kind = ClassOf(h); return kind != "WorkerW" && kind != "Progman" && kind != "Shell_TrayWnd" && Native.IsWindowVisible(h) && IsFullScreen(h);
        }

        public static RECT Content(IntPtr h)
        {
            RECT frame, c; int border;
            if (Native.DwmGetWindowAttribute(h, 9, out frame, 16) != 0) Native.GetWindowRect(h, out frame);
            if (Native.DwmGetWindowAttribute(h, 37, out border, 4) != 0) border = 1;
            Native.GetClientRect(h, out c);
            var p = new POINT(); Native.ClientToScreen(h, ref p);
            return Zones.Content(frame, new RECT(p.X, p.Y, p.X + c.Right, p.Y + c.Bottom), border);
        }

        // Which of Windows' four arrows for resizing the mouse has now: 32642 to 32645, or 0.
        public static int SizingCursor()
        {
            var i = new CURSORINFO { Size = Marshal.SizeOf(typeof(CURSORINFO)) }; if (!Native.GetCursorInfo(ref i)) return 0;
            for (int id = 32642; id <= 32645; id++) if (Native.LoadCursor(IntPtr.Zero, (IntPtr)id) == i.Cursor) return id;
            return 0;
        }

        // The hindmost window of those that always stay in front.
        public static IntPtr LastOnTop()
        {
            IntPtr last = IntPtr.Zero; Native.EnumWindows((h, l) => { if ((Native.GetWindowLong(h, -20) & WS_EX_TOPMOST) != 0 && Native.IsWindowVisible(h)) last = h; return true; }, IntPtr.Zero); return last;
        }

        // Everything that can be seen, front to back, without what always stays in front.
        public static List<IntPtr> Shown()
        {
            var r = new List<IntPtr>();
            Native.EnumWindows((h, l) =>
            {
                if (!Native.IsWindowVisible(h) || Native.IsIconic(h) || (Native.GetWindowLong(h, -20) & (WS_EX_TOPMOST | 0x20)) != 0) return true;   // 0x20: clicks go through it
                int cloaked; Native.DwmGetWindowAttribute(h, 14, out cloaked, 4); if (cloaked == 0) r.Add(h); return true;
            }, IntPtr.Zero);
            return r;
        }

        // The smallest solid content the app allows, as far as it says so. 0 when it does not answer.
        public static POINT Smallest(IntPtr h)
        {
            var i = new MINMAXINFO(); IntPtr r; RECT w, c = Content(h); Native.GetWindowRect(h, out w);
            if (Native.SendMessageTimeout(h, 0x24, IntPtr.Zero, ref i, 2, 100, out r) == IntPtr.Zero) return new POINT();
            return new POINT { X = Math.Max(0, i.MinTrack.X - w.Width + c.Width), Y = Math.Max(0, i.MinTrack.Y - w.Height + c.Height) };
        }

        public static bool InZone(IntPtr h, RECT zone) { return !Native.IsIconic(h) && !Native.IsZoomed(h) && Content(h).Same(zone); }

        // Square or rounded corners, and no see-through border line.
        public static void Dress(IntPtr h, bool snapped, bool round)
        {
            int corner = !snapped ? 0 : round ? 2 : 1, border = snapped ? unchecked((int)0xFFFFFFFE) : unchecked((int)0xFFFFFFFF);
            Native.DwmSetWindowAttribute(h, DWM_CORNER, ref corner, 4);
            Native.DwmSetWindowAttribute(h, DWM_BORDER, ref border, 4);
        }

        public static void Restore(IntPtr h) { Native.ShowWindowAsync(h, 4); }   // without taking focus

        // One attempt. Never blocks on a hung app; the caller checks again on the next tick.
        public static PlaceResult Place(IntPtr h, RECT zone, bool round)
        {
            if (!Native.IsWindow(h) || Native.IsIconic(h) || Native.IsHungAppWindow(h) || IsFullScreen(h)) return PlaceResult.Skip;
            if (Native.IsZoomed(h)) { Restore(h); return PlaceResult.Moved; }
            Dress(h, true, round);
            RECT content = Content(h);
            if (content.Same(zone)) return PlaceResult.InPlace;
            RECT w; Native.GetWindowRect(h, out w);
            RECT t = Zones.WindowFor(zone, w, content);
            return Native.SetWindowPos(h, IntPtr.Zero, t.Left, t.Top, t.Width, t.Height, SWP_NOZORDER | SWP_NOACTIVATE | SWP_NOOWNERZORDER | SWP_ASYNC)
                ? PlaceResult.Moved : Marshal.GetLastWin32Error() == 5 ? PlaceResult.Denied : PlaceResult.Refused;
        }

        public static List<IntPtr> MainWindows()   // front to back
        {
            var r = new List<IntPtr>();
            Native.EnumWindows((h, l) => { if (IsMain(h)) r.Add(h); return true; }, IntPtr.Zero);
            return r;
        }
    }
}
