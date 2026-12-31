using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Timer = System.Windows.Forms.Timer;

namespace ZoneKeeper
{
    // A version that is published on GitHub. File is empty when it cannot be installed from here.
    public class Release { public Version Version; public string Page = "", File = "", Sha256 = ""; }

    // Goes online only when the user asks for it, and sends nothing but the request itself.
    public static class Updates
    {
        public static readonly string Repo = "NSBee/ZoneKeeper";   // on GitHub
        public static string Latest = "https://api.github.com/repos/" + Repo + "/releases/latest";
        public static Version Mine { get { return Three(new Version(Config.Version)); } }
        static Version Three(Version v) { return new Version(v.Major, v.Minor, Math.Max(0, v.Build)); }   // otherwise 1.0 is older than 1.0.0

        static HttpWebResponse Get(string url)
        {
            ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;   // TLS 1.2, which .NET does not always use by itself
            var r = (HttpWebRequest)WebRequest.Create(url); r.UserAgent = "ZoneKeeper"; r.Timeout = r.ReadWriteTimeout = 15000; return (HttpWebResponse)r.GetResponse();
        }

        public static Release Check()
        {
            using (var r = Get(Latest)) using (var s = new StreamReader(r.GetResponseStream())) return Read(s.ReadToEnd());
        }

        // What GitHub says about its latest release. Anything unexpected in it is an error, not a reason to guess.
        public static Release Read(string json)
        {
            try
            {
                var d = (Dictionary<string, object>)new JavaScriptSerializer { MaxJsonLength = 20000000 }.DeserializeObject(json); var r = new Release { Version = Three(new Version(((string)d["tag_name"]).TrimStart('v', 'V'))), Page = Safe((string)d["html_url"]) };
                foreach (Dictionary<string, object> a in (object[])d["assets"])
                {
                    object sum; if ((string)a["name"] != "ZoneKeeper.exe" || !a.TryGetValue("digest", out sum) || !((sum as string) ?? "").StartsWith("sha256:")) continue;
                    r.File = Safe((string)a["browser_download_url"]); r.Sha256 = ((string)sum).Substring(7);
                }
                return r;
            }
            catch (Exception e) { if (e is OutOfMemoryException) throw; throw new InvalidDataException("GitHub gave an unexpected answer", e); }
        }
        // Only addresses on GitHub itself (or, for tests, on this PC).
        static string Safe(string url) { var u = new Uri(url); return u.Scheme == "http" && u.IsLoopback || u.Scheme == "https" && u.Host == "github.com" ? url : ""; }

        // Saves the file and makes sure that it is complete, the published one, and ZoneKeeper. progress: percent
        public static void Download(Release r, string to, Action<int> progress)
        {
            try
            {
                using (var answer = Get(r.File)) using (var from = answer.GetResponseStream()) using (var file = File.Create(to)) using (var sha = SHA256.Create())
                {
                    var part = new byte[32768]; long done = 0; int n;
                    while (true)
                    {
                        try { n = from.Read(part, 0, part.Length); } catch (IOException e) { throw new WebException("The connection was lost", e); }
                        if (n == 0) break;
                        file.Write(part, 0, n); sha.TransformBlock(part, 0, n, null, 0); done += n; if (done > 50000000) throw new InvalidDataException("The file is too large");
                        if (answer.ContentLength > 0) progress((int)(100 * done / answer.ContentLength));
                    }
                    sha.TransformFinalBlock(part, 0, 0); if (!BitConverter.ToString(sha.Hash).Replace("-", "").Equals(r.Sha256, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("The file is not the published one");
                }
                var info = FileVersionInfo.GetVersionInfo(to); if (info.ProductName != "ZoneKeeper" || Three(new Version(info.FileVersion)) != r.Version) throw new InvalidDataException("The file is not this version of ZoneKeeper");
            }
            catch { File.Delete(to); throw; }
        }

        // Windows lets a running program be renamed, but not replaced.
        public static void Swap(string exe, string fresh)
        {
            string old = exe + ".old"; File.Delete(old); File.Move(exe, old);
            try { File.Move(fresh, exe); } catch { File.Move(old, exe); throw; }
        }
        public static void Undo(string exe) { File.Delete(exe); File.Move(exe + ".old", exe); }
        // After an update, when the old version has ended.
        public static void Clean(string exe)
        {
            for (int i = 0; i < 40; i++) try { File.Delete(exe + ".old"); File.Delete(exe + ".new"); return; } catch (IOException) { Thread.Sleep(250); } catch (UnauthorizedAccessException) { Thread.Sleep(250); }
        }
    }

    // Looks like a link, for the less important of two choices.
    public class LinkBtn : Btn
    {
        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(Parent.BackColor); using (var f = new Font(Font, FontStyle.Underline)) TextRenderer.DrawText(e.Graphics, Text, f, ClientRectangle, Over || Focused && ShowFocusCues ? Theme.Text : Theme.Dim, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
        }
    }

    // The bottom left of Settings: the version, and what comes of checking for a newer one.
    public class UpdateBar : Panel
    {
        readonly VersionBtn version = new VersionBtn(); readonly Btn go = new Btn { Primary = true, Visible = false }, more = new LinkBtn { Visible = false }; readonly Timer back = new Timer();
        string strong = "", text = ""; bool tick; int percent = -1, run; Action onGo, onMore; readonly Font bold = Theme.Letter(9.75, true);
        public string Exe = Application.ExecutablePath;
        public Func<bool> May = () => true;                      // asked before anything is installed
        public Action<string> Restart = delegate { };            // puts the downloaded file in place and starts it
        public string Says { get { return version.Visible ? version.Shown : (strong + " " + text).Trim(); } }

        public UpdateBar()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true); Font = Theme.Letter(9.75); go.Font = Theme.Letter(9.75, true);
            Controls.AddRange(new Control[] { version, go, more }); version.Click += delegate { if (Store.App) Process.Start(Store.Page); else Check(); }; go.Click += delegate { onGo(); }; more.Click += delegate { onMore(); }; back.Tick += delegate { Idle(); };
        }
        protected override void Dispose(bool disposing) { run++; if (disposing) { back.Dispose(); bold.Dispose(); } base.Dispose(disposing); }

        void Idle() { back.Stop(); run++; version.Free(); Show("", "", false, null, null, null, null); version.Visible = true; }
        void Show(string strong, string text, bool tick, string first, Action onFirst, string second, Action onSecond, int ms = 0)
        {
            bool had = go.Focused || more.Focused || version.Focused;
            this.strong = strong; this.text = text; this.tick = tick; percent = -1; onGo = onFirst; onMore = onSecond; back.Stop(); if (ms > 0) { back.Interval = ms; back.Start(); }
            go.Text = first ?? ""; more.Text = second ?? ""; version.Visible = false; go.Visible = first != null; more.Visible = second != null; if (had) { if (first != null) go.Focus(); else if (second != null) more.Focus(); }
            AccessibleName = Says; AccessibilityNotifyClients(AccessibleEvents.NameChange, -1); PerformLayout(); Invalidate();
        }

        // Does the slow part aside; what it returns is done here, unless something else was started meanwhile.
        void Aside(Func<Action> slow, Action again)
        {
            int mine = ++run;
            new Thread(() =>
            {
                Action then; try { then = slow(); } catch (Exception e) { if (e is OutOfMemoryException) throw; then = () => Failed(e, again); }
                Here(() => { if (mine == run) then(); });
            }) { IsBackground = true }.Start();
        }
        void Here(Action a) { try { if (IsHandleCreated) BeginInvoke(a); } catch (InvalidOperationException) { } }   // closed meanwhile

        void Check()
        {
            version.Visible = true; version.Say("Checking...", 0); go.Visible = more.Visible = false; text = strong = ""; tick = false; back.Stop(); Invalidate();
            Aside(() => { var least = Stopwatch.StartNew(); var r = Updates.Check(); Thread.Sleep((int)Math.Max(0, 600 - least.ElapsedMilliseconds)); return () => Found(r); }, Check);   // a shorter flash would only look like a mistake
        }
        void Found(Release r)
        {
            if (r.Version <= Updates.Mine) { Show("", "You have the latest version", true, null, null, null, null, 4000); return; }
            Action page = () => { if (r.Page.Length > 0) Process.Start(r.Page); };
            if (r.File.Length > 0) Show("Version " + r.Version, "is available", false, "Install", () => Install(r), "What's new", page); else Show("Version " + r.Version, "is available", false, "Open page", page, null, null);
        }
        void Install(Release r)
        {
            if (!May()) return;
            Show("", "Downloading", false, null, null, null, null); percent = 0; string fresh = Exe + ".new"; int mine = run + 1;
            Aside(() => { Updates.Download(r, fresh, p => Here(() => { if (mine == run && percent != p) { percent = p; Invalidate(); } })); return () => { Show("", "Restarting ZoneKeeper...", false, null, null, null, null); Refresh(); try { Restart(fresh); } catch (Exception e) { if (!(e is IOException || e is UnauthorizedAccessException)) throw; File.Delete(fresh); Failed(e, () => Install(r)); } }; }, () => Install(r));
        }
        void Failed(Exception e, Action again)
        {
            var w = e as WebException; var answer = w == null ? null : w.Response as HttpWebResponse; int code = answer == null ? 0 : (int)answer.StatusCode; version.Free();
            if (code == 404) { Idle(); version.Say("Not published yet", 3000); return; }
            Show("", code == 403 || code == 429 ? "GitHub is busy. Try again later" : w != null ? "No connection to GitHub" : e is InvalidDataException ? e.Message : "This folder does not allow updates", false, null, null, "Try again", again);
        }
        public void Updated() { Show("", "Updated to version " + Config.Version, true, null, null, null, null, 5000); }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e); version.SetBounds(0, 0, Theme.U(160), Height); int x = End() + Theme.U(12);
            if (go.Visible) { int w = Theme.Wide(go.Text, go.Font) + Theme.U(28); go.SetBounds(x, (Height - Theme.U(30)) / 2, w, Theme.U(30)); x += w + Theme.U(12); }
            if (more.Visible) more.SetBounds(x, 0, Theme.Wide(more.Text, Font) + Theme.U(6), Height);
        }
        int Lead { get { return tick ? Theme.U(24) : 0; } }
        int End() { return Lead + (strong.Length > 0 ? Theme.Wide(strong, bold) + Theme.U(5) : 0) + Theme.Wide(text, Font); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.Clear(BackColor); if (text.Length == 0) return; int x = Lead; var how = TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;
            if (tick) Theme.Smoothly(g, () => { using (var p = new Pen(Theme.Accent, Theme.U(2)) { StartCap = System.Drawing.Drawing2D.LineCap.Round, EndCap = System.Drawing.Drawing2D.LineCap.Round, LineJoin = System.Drawing.Drawing2D.LineJoin.Round }) { float s = Theme.U(14) / 14f, y = Height / 2f; g.DrawLines(p, new[] { new PointF(2 * s, y), new PointF(6 * s, y + 4 * s), new PointF(13 * s, y - 4 * s) }); } });
            if (strong.Length > 0) { int w = Theme.Wide(strong, bold); TextRenderer.DrawText(g, strong, bold, new Rectangle(x, 0, w + 9, Height), Theme.Text, how); x += w + Theme.U(5); }
            TextRenderer.DrawText(g, text, Font, new Rectangle(x, 0, Width, Height), Theme.Dim, how); if (percent < 0) return;
            var bar = new RectangleF(End() + Theme.U(12), (Height - Theme.U(5)) / 2, Theme.U(150), Theme.U(5)); Theme.Solid(g, bar, bar.Height / 2, Theme.Field); bar.Width = Math.Max(bar.Height, bar.Width * percent / 100); Theme.Glow(g, bar, bar.Height / 2);
        }
    }
}
