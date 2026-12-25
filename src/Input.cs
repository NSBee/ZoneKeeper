using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace ZoneKeeper
{
    // Reset shortcut, Win+Left/Right, and Shift+drag.
    public class Input : NativeWindow, IDisposable
    {
        const int VK_LEFT = 0x25, VK_RIGHT = 0x27, DragMs = 15;
        readonly Engine engine;
        readonly Native.HookProc onKey;
        readonly Native.WinEventProc onDrag;
        readonly IntPtr dragHook;
        readonly Timer timer = new Timer { Interval = DragMs };
        readonly Overlay overlay = new Overlay();
        readonly SnapLight light = new SnapLight();
        readonly Control ui = new Control();
        IntPtr keyHook, dragged;
        RECT dragStart;
        bool resizing;
        RECT? dropZone;
        uint swallowed;
        int registered;
        public Action<int> SwitchPreset = delegate { };
        public Action OpenMissing = delegate { };

        public Input(Engine e)
        {
            engine = e;
            CreateHandle(new CreateParams());
            ui.CreateControl(); var force = ui.Handle;
            onKey = OnKey; onDrag = OnDrag;
            engine.Snapped = zone => light.Play(zone, engine.Config, (IntPtr)(-1));
            dragHook = Native.SetWinEventHook(0x000A, 0x000B, IntPtr.Zero, onDrag, 0, 0, 2);
            timer.Tick += delegate { DragTick(); };
        }

        // Also used while a shortcut box in Settings has the keyboard, so that pressing a shortcut there records it instead of running it.
        public void ReleaseHotkeys() { for (int id = 0; id < registered; id++) Native.UnregisterHotKey(Handle, id); registered = 0; }

        // Returns a message for the user when something could not be switched on.
        public string Apply()
        {
            ReleaseHotkeys();
            var taken = new List<string>();
            var c = engine.Config;
            var keys = new[] { c.Hotkey, c.OpenHotkey }.Concat(c.Presets.Select(p => p.Hotkey)).ToList();
            for (int id = 0; id < keys.Count; id++)   // 0 = snap apps to zones, 1 = open missing apps, then one per preset
            {
                string text = keys[id];
                uint mods, vk;
                if (!HotkeyText.TryParse(text, out mods, out vk)) continue;
                if (Native.RegisterHotKey(Handle, id, mods | 0x4000, vk)) registered = id + 1; else taken.Add(text);
            }
            string problem = taken.Count == 0 ? null : string.Join(" and ", taken) + (taken.Count == 1 ? " is" : " are") + " already used by another program. Choose something else in Settings.";
            if (keyHook != IntPtr.Zero) { Native.UnhookWindowsHookEx(keyHook); keyHook = IntPtr.Zero; swallowed = 0; }
            if (engine.Config.WinArrows)
            {
                keyHook = Native.SetWindowsHookEx(13, onKey, Native.GetModuleHandle(null), 0);
                if (keyHook == IntPtr.Zero) problem = "Windows did not allow ZoneKeeper to take over Win+Left/Right.";
            }
            return problem;
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x0312 && !engine.Paused) { int id = (int)m.WParam; if (id == 0) engine.ResetAll(); else if (id == 1) OpenMissing(); else SwitchPreset(id - 2); }
            if (m.Msg == 0x007E) engine.ScreensChanged();
            base.WndProc(ref m);
        }

        static bool Down(int vk) { return (Native.GetAsyncKeyState(vk) & 0x8000) != 0; }

        IntPtr OnKey(int code, IntPtr w, IntPtr l)
        {
            try { if (code == 0 && Handled((int)w, (KBDLLHOOKSTRUCT)Marshal.PtrToStructure(l, typeof(KBDLLHOOKSTRUCT)))) return (IntPtr)1; }
            catch (Exception e) { engine.Log("Key error: " + e.Message); }
            return Native.CallNextHookEx(keyHook, code, w, l);
        }

        bool Handled(int msg, KBDLLHOOKSTRUCT k)
        {
            if (k.vkCode != VK_LEFT && k.vkCode != VK_RIGHT) return false;
            if (msg == 0x101 || msg == 0x105)   // key up: hide it only if its key down was hidden
            {
                if (swallowed != k.vkCode) return false;
                swallowed = 0; return true;
            }
            if (!(Down(0x5B) || Down(0x5C)) || Down(0x10) || Down(0x11) || Down(0x12)) return false;
            if (swallowed == k.vkCode) return true;   // auto-repeat
            IntPtr h = Native.GetForegroundWindow();
            if (!engine.CanMoveByKey(h)) return false;   // let Windows handle it
            swallowed = k.vkCode;
            // Without another key press Windows would open Start when Win is released. 0xFF is an unassigned key.
            Native.keybd_event(0xFF, 0, 2, UIntPtr.Zero);
            int dir = k.vkCode == VK_LEFT ? -1 : 1;
            ui.BeginInvoke((Action)(() => engine.MoveByKey(h, dir)));
            return true;
        }

        // ---- dragging ----

        public Func<bool> FancyZonesActive = FancyZonesRunning;

        public static bool FancyZonesRunning()
        {
            var ps = Process.GetProcessesByName("PowerToys.FancyZones");
            foreach (var p in ps) p.Dispose();
            return ps.Length > 0;
        }

        void OnDrag(IntPtr hook, uint ev, IntPtr h, int obj, int child, uint thread, uint time)
        {
            try { if (obj == 0 && h != IntPtr.Zero) { if (ev == 0x000A) Begin(h); else if (h == dragged) End(); } }
            catch (Exception e) { engine.Log("Drag error: " + e.Message); Stop(); }
        }

        void Begin(IntPtr h)
        {
            engine.Release(h);
            if (engine.Paused || !Wnd.CanSnap(h)) return;
            dragged = h;
            Native.GetWindowRect(h, out dragStart);
            RECT c = Wnd.Content(h); POINT p; Native.GetCursorPos(out p);
            resizing = !Native.IsZoomed(h) && (p.X < c.Left + 8 || p.X >= c.Right - 8 || p.Y >= c.Bottom - 8 || p.Y < c.Top + 3);
            // With FancyZones on, both would show zones and move the window. FancyZones keeps the job until it is turned off.
            if (engine.Config.ShiftDrag && !resizing && !FancyZonesActive()) timer.Start();
        }

        RECT? ZoneAtCursor()
        {
            POINT p; Native.GetCursorPos(out p);
            var m = Wnd.Monitors().FirstOrDefault(x => x.Full.Contains(p.X, p.Y));
            if (m == null) return null;
            var zones = engine.ZonesOn(m);
            int over = Zones.At(zones, p.X, p.Y);
            return over < 0 ? (RECT?)null : zones[over];
        }

        void DragTick()
        {
            try
            {
                if (!Native.IsWindow(dragged)) { Stop(); return; }
                // The end-of-drag event can arrive after Shift is let go, so what counts is the state at mouse-up.
                if (!Down(1) && !Down(2)) return;
                dropZone = Down(0x10) ? ZoneAtCursor() : null;
                if (dropZone == null) overlay.HideZone(); else overlay.ShowZone(dropZone.Value, engine.Config, (IntPtr)(-1));
            }
            catch (Exception e) { engine.Log("Drag error: " + e.Message); Stop(); }
        }

        void Stop() { timer.Stop(); overlay.HideZone(); dragged = IntPtr.Zero; dropZone = null; }

        void End()
        {
            IntPtr h = dragged; RECT? drop = dropZone;
            Stop();
            RECT now; Native.GetWindowRect(h, out now);
            if (now.Same(dragStart)) return;   // cancelled with Esc, or not moved
            if (drop != null) engine.SnapNow(h, drop.Value);
            else engine.Undress(h);
        }

        public void Dispose()
        {
            if (keyHook != IntPtr.Zero) Native.UnhookWindowsHookEx(keyHook);
            Native.UnhookWinEvent(dragHook);
            ReleaseHotkeys();
            timer.Dispose(); overlay.Dispose(); light.Dispose(); ui.Dispose();
            DestroyHandle();
        }
    }
}
