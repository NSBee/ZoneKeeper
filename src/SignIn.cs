using System;
using System.Diagnostics;
using System.IO;
using System.Security;
using System.Security.Principal;
using System.Text;

namespace ZoneKeeper
{
    // A sign-in task starts right away; the Startup folder and Run list are held back by Windows. No admin needed.
    public static class SignIn
    {
        static string Task { get { return "ZoneKeeper-" + Environment.UserName; } }

        static int Run(string args, out string output)
        {
            var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "schtasks.exe"), args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
            using (var p = Process.Start(psi)) { output = p.StandardOutput.ReadToEnd(); p.WaitForExit(); return p.ExitCode; }
        }

        public static string Xml(string user, string exe)
        {
            string u = SecurityElement.Escape(user), e = SecurityElement.Escape(exe);
            return "<?xml version=\"1.0\" encoding=\"UTF-16\"?><Task version=\"1.3\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\">"
                + "<Triggers><LogonTrigger><Enabled>true</Enabled><UserId>" + u + "</UserId></LogonTrigger></Triggers>"
                + "<Principals><Principal id=\"A\"><UserId>" + u + "</UserId><LogonType>InteractiveToken</LogonType><RunLevel>LeastPrivilege</RunLevel></Principal></Principals>"
                + "<Settings><DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries><StopIfGoingOnBatteries>false</StopIfGoingOnBatteries><ExecutionTimeLimit>PT0S</ExecutionTimeLimit><Priority>4</Priority></Settings>"
                + "<Actions Context=\"A\"><Exec><Command>" + e + "</Command><Arguments>--signin</Arguments></Exec></Actions></Task>";
        }

        // Only counts as on when it points at this copy of the program.
        public static bool IsOn(string exe)
        {
            return Store.App ? Store.Starts() : Points(Task, exe);
        }

        // Asks Windows directly: the text schtasks prints loses accented letters.
        public static bool Points(string task, string exe)
        {
            try
            {
                dynamic service = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service")); service.Connect();
                dynamic t = service.GetFolder("\\").GetTask(task);
                return t.Enabled && ((string)t.Xml).IndexOf(SecurityElement.Escape(exe), StringComparison.OrdinalIgnoreCase) >= 0;
            }
            catch (IOException) { return false; }   // there is no such task
            catch (System.Runtime.InteropServices.COMException) { return false; } catch (UnauthorizedAccessException) { return false; }
        }

        public static bool Set(bool on, string exe)
        {
            if (!Store.App) return SetTask(on, exe);
            bool done = Store.Start(on); Keep(false); return done;
        }

        // Windows starts Store apps last, one every 30 seconds. So the Store copy has the task too, for as long as Windows' own switch for it is on.
        // moved: it has just taken over the settings of the copy from GitHub, and then starts at sign-in if that one did.
        public static void Keep(bool moved)
        {
            if (moved && Points(Task, Setup.Exe)) Store.Start(true);
            bool on = Store.Starts(); if (on != Points(Task, Store.Alias)) SetTask(on, Store.Alias);
        }

        static bool SetTask(bool on, string exe)
        {
            string o;
            if (!on) return Run("/delete /tn \"" + Task + "\" /f", out o) == 0;
            string f = Path.GetTempFileName();
            try { File.WriteAllText(f, Xml(WindowsIdentity.GetCurrent().Name, exe), Encoding.Unicode); return Run("/create /tn \"" + Task + "\" /xml \"" + f + "\" /f", out o) == 0; }
            finally { File.Delete(f); }
        }
    }
}
