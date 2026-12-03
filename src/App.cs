// Squall (named Tempest until 19 Oct 2026): Storm's own Claude team app.
// A small Windows window around the web UI (WebView2). It runs each agent as a Claude Code process
// (claude -p, stream-json) and streams every line of output to the page, which runs the team logic.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;

namespace Squall
{
    static class Program
    {
        [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr value);

        // Storm renamed everything Tempest to Squall (19 Oct 2026): the first start after that moves the saved data (chats, settings, image
        // cache, usage, the WebView2 profile) from the Tempest folders in AppData and LocalAppData to Squall ones, one item at a time, and
        // never over something already there; anything locked or left behind stays in the old folder
        static void MigrateOldName()
        {
            foreach (var sf in new[] { Environment.SpecialFolder.ApplicationData, Environment.SpecialFolder.LocalApplicationData })
            {
                try
                {
                    string root = Environment.GetFolderPath(sf), from = Path.Combine(root, "Tempest"), to = Path.Combine(root, "Squall");
                    if (!Directory.Exists(from)) continue;
                    Directory.CreateDirectory(to);
                    foreach (string d in Directory.GetDirectories(from)) { string t = Path.Combine(to, Path.GetFileName(d)); if (!Directory.Exists(t) && !File.Exists(t)) try { Directory.Move(d, t); } catch { } }
                    foreach (string f in Directory.GetFiles(from))
                    {
                        string name = Path.GetFileName(f);
                        if (name.StartsWith("tempest", StringComparison.OrdinalIgnoreCase)) name = "squall" + name.Substring(7);   // tempest.log -> squall.log
                        string t = Path.Combine(to, name);
                        if (!File.Exists(t) && !Directory.Exists(t)) try { File.Move(f, t); } catch { }
                    }
                }
                catch { }
            }
        }
        // Runs the Squall Uno checks (src\UnoChecks.cs) inside this exe, with the results in a file. By reflection, so a build without UnoChecks.cs still
        // compiles and this just says so. The checks use fake screens and a fake Anthropic server only: nothing real is clicked, typed or sent.
        static int RunUnoChecks(string file)
        {
            var t = Type.GetType("Squall.UnoChecks");
            var m = t == null ? null : t.GetMethod("RunToFile", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
            if (m == null) { try { File.WriteAllText(file, "UnoChecks is not part of this build.\n"); } catch { } return 3; }
            return (int)m.Invoke(null, new object[] { file });
        }

        [STAThread]
        static int Main(string[] args)
        {
            Bundle.Hook();   // first: when the exe is run on its own, the WebView2 file comes out of the exe itself (one exe, 1 Dec)
            return Run(args);
        }

        // kept apart from Main so nothing here is compiled before the hook above is in place
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static int Run(string[] args)
        {
            var o = new Options(args);
            if (o.UnoChecksOut != null) return RunUnoChecks(o.UnoChecksOut);   // "--uno-checks <file>": Squall Uno's unit checks (UnoChecks.cs), no window, nothing else started
            if (o.ParakeetDll != null) return ParakeetHost.Run(o.ParakeetDll, o.ParakeetModel, o.ParakeetThreads);   // "--parakeet-host": warm Parakeet for calls (ParakeetWarm.cs), no window
            if (!o.SelfTest) MigrateOldName();
            try { SetProcessDpiAwarenessContext(new IntPtr(-4)); } catch { }
            if (o.TeamSetName != null) return MainForm.SetTeamFlag(o.TeamSetName, o.TeamSetKey, o.TeamSetValue);   // "--team-set <name> <key> <value>": any teammate setting, with Squall closed
            if (o.VaultName != null) return MainForm.SetTeamVault(o.VaultName, o.VaultWrite);   // "--team-vault <name> write|read": the menu's change, made before the window opens
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            if (Bundle.Present)
            {
                try { Bundle.Folder(); }   // unpack the page and the WebView2 files now, so a failure says so instead of crashing later
                catch (Exception ex)
                {
                    if (o.SelfTest) Console.Error.WriteLine("unpack: " + ex);
                    else MessageBox.Show("Squall could not unpack its own files, so it can't start.\n\n" + ex.Message, "Squall", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return 4;
                }
            }
            var f = new MainForm(o);
            Application.Run(f);
            return f.ExitCode;
        }
    }

    class Options
    {
        public bool Mock, Dev, LiveTest, TimerProbe;
        public string SelfTestDir, VaultName, TeamSetName, TeamSetKey, TeamSetValue, ParakeetDll, ParakeetModel, UnoChecksOut;
        public int ParakeetThreads;
        public bool VaultWrite;
        public Options(string[] a)
        {
            for (int i = 0; i < a.Length; i++)
            {
                if (a[i] == "--mock") Mock = true;
                else if (a[i] == "--dev") Dev = true;
                else if (a[i] == "--selftest" && i + 1 < a.Length) { SelfTestDir = a[++i]; Mock = true; }
                else if (a[i] == "--livetest" && i + 1 < a.Length) { SelfTestDir = a[++i]; LiveTest = true; }
                else if (a[i] == "--timer-probe" && i + 1 < a.Length) { SelfTestDir = a[++i]; Mock = true; TimerProbe = true; }   // diagnostic: how the page's timers run while minimized
                else if (a[i] == "--uno-checks" && i + 1 < a.Length) UnoChecksOut = a[++i];   // Squall Uno's unit checks run in this exe (UnoChecks.cs), results in that file
                else if (a[i] == "--team-vault" && i + 2 < a.Length) { VaultName = a[++i]; VaultWrite = a[++i] == "write"; }
                else if (a[i] == "--team-set" && i + 3 < a.Length) { TeamSetName = a[++i]; TeamSetKey = a[++i]; TeamSetValue = a[++i]; }
                else if (a[i] == "--parakeet-host" && i + 3 < a.Length) { ParakeetDll = a[++i]; ParakeetModel = a[++i]; int.TryParse(a[++i], out ParakeetThreads); }
            }
        }
        public bool SelfTest { get { return SelfTestDir != null; } }
    }

    class AgentRun
    {
        public string Agent, RunId;
        public Process Proc;
        public volatile bool Stopped;
        // approvals: the run's input stays open (stream-json) so Squall can answer Claude's permission prompts with Storm's pick
        public readonly object InLock = new object();
        public bool StdinOpen;
        public readonly Dictionary<string, Dictionary<string, object>> Pending = new Dictionary<string, Dictionary<string, object>>();
        public readonly Dictionary<string, System.Threading.Timer> Timers = new Dictionary<string, System.Threading.Timer>();
        public string MockDecision;   // demo runs: the answer, since there's no process to write it to
        public readonly ManualResetEvent MockAnswered = new ManualResetEvent(false);
        public bool KeepWarm, Exited;   // the process stays up after the reply for the next turn (a voice call, a follow-up); Exited: the page has its exit
        public int WarmMs = 90000;      // how long it waits for that turn
        public RunHolder Holder;
    }
    // which run a Claude process's output belongs to now: a warm process carries one run after another
    class RunHolder { public AgentRun Run; }
    // a bot's process kept running after its reply, for a voice call's next turn or a follow-up (Storm: "Is there a way to get faster responses")
    class WarmProc { public Process Proc; public RunHolder Holder; public string SessionId = ""; public System.Threading.Timer Timer; public DateTime Since = DateTime.Now; }

    partial class MainForm : Form   // partial: UnoHost.cs holds Squall Uno's side of the window
    {
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
        [StructLayout(LayoutKind.Sequential)] struct FlashInfo { public uint Size; public IntPtr Hwnd; public uint Flags; public uint Count; public uint Timeout; }
        [DllImport("user32.dll")] static extern bool FlashWindowEx(ref FlashInfo info);

        // Flashes Tempest's taskbar button until Storm switches to it (when a session is waiting on him). Never steals focus.
        // Storm's to-do (19 Oct): bot notifications come through Nimbus, not Squall's own alerts. While Nimbus is reading notes (it touches
        // nimbus-notes.ack every few seconds), a note goes to %LOCALAPPDATA%\Squall\nimbus-notes.json (the newest 10, oldest first) and Nimbus shows
        // it on the island; Squall then leaves its own taskbar button alone. Without Nimbus, or with an older Nimbus, Squall flashes as before.
        readonly List<string> nimbusNotes = new List<string>();
        long nimbusNoteId;
        static string JsonString(string s)
        {
            var sb = new StringBuilder("\"");
            foreach (char c in s ?? "")
            {
                if (c == '"') sb.Append("\\\"");
                else if (c == '\\') sb.Append("\\\\");
                else if (c == '\n') sb.Append("\\n");
                else if (c == '\r') sb.Append("\\r");
                else if (c == '\t') sb.Append("\\t");
                else if (c < ' ') sb.Append("\\u").Append(((int)c).ToString("x4"));
                else sb.Append(c);
            }
            return sb.Append('"').ToString();
        }
        bool NimbusReadsNotes()
        {
            try
            {
                string ack = Path.Combine(NimbusDir(), "nimbus-notes.ack");
                return File.Exists(ack) && (DateTime.UtcNow - File.GetLastWriteTimeUtc(ack)).TotalSeconds < 15;
            }
            catch (Exception) { return false; }
        }
        // The line Squall writes into nimbus-notes.json (Storm, 22 Oct; Chip's design, crew-notes\chip-nimbus-notes.md). "color" (the bot's
        // colour from team.json, #RRGGBB) and "important" (true opens the island on a note that a bot is waiting on him) are optional:
        // Nimbus reads them, and a note without them looks as it did before.
        internal static string NimbusNoteJson(long id, string who, string text, string color, bool important)
        {
            string extra = (HexColor(color) ? ",\"color\":" + JsonString(color) : "") + (important ? ",\"important\":true" : "");
            return "{\"id\":" + id + ",\"who\":" + JsonString(who) + ",\"text\":" + JsonString(text) + extra + "}";
        }
        internal static bool HexColor(string s)
        {
            if (string.IsNullOrEmpty(s) || s.Length != 7 || s[0] != '#') return false;
            for (int i = 1; i < 7; i++) if (!Uri.IsHexDigit(s[i])) return false;
            return true;
        }
        bool NimbusNote(string who, string text, string color, bool important)
        {
            if (opt.SelfTest) return false;   // a self-test's made-up notes never reach the real island
            try
            {
                string dir = NimbusDir();
                Directory.CreateDirectory(dir);
                lock (nimbusNotes)
                {
                    long now = (long)(DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds;
                    nimbusNoteId = Math.Max(nimbusNoteId + 1, now);
                    nimbusNotes.Add(NimbusNoteJson(nimbusNoteId, who, text, color, important));
                    while (nimbusNotes.Count > 10) nimbusNotes.RemoveAt(0);
                    string p = Path.Combine(dir, "nimbus-notes.json"), tmp = p + ".tmp";
                    File.WriteAllText(tmp, "{\"notes\":[" + string.Join(",", nimbusNotes.ToArray()) + "]}", new UTF8Encoding(false));
                    if (File.Exists(p)) File.Replace(tmp, p, null); else File.Move(tmp, p);
                }
                return true;
            }
            catch (Exception ex) { Log("nimbus note: " + ex.Message); return false; }
        }

        void Attention(string who, string text)
        {
            if (Form.ActiveForm == this) return;
            string name = string.IsNullOrEmpty(who) ? "Squall" : who, said = string.IsNullOrEmpty(text) ? "needs you" : text;
            if (NimbusReadsNotes())
            {
                var bot = string.IsNullOrEmpty(who) ? null : FindAgent(who);
                bool waiting = said.IndexOf("waiting on you", StringComparison.OrdinalIgnoreCase) >= 0;
                if (NimbusNote(name, said, bot == null ? "" : Str(bot, "color"), waiting)) return;
            }
            var fi = new FlashInfo { Size = (uint)Marshal.SizeOf(typeof(FlashInfo)), Hwnd = Handle, Flags = 2 | 12, Count = 0, Timeout = 0 };   // FLASHW_TRAY | FLASHW_TIMERNOFG
            FlashWindowEx(ref fi);
        }

        readonly Options opt;
        public int ExitCode;
        CoreWebView2Controller controller;
        CoreWebView2 core;
        readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue, RecursionLimit = 200 };
        readonly string appDir = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
        readonly string dataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Squall");
        System.Windows.Forms.Timer updateTimer;   // checks next\ready.json at start and every 30 s (see StartUpdateWatch)
        // images a watched session looked at, saved once by content hash and shown through https://tempest-img.local/
        readonly string imgDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Squall", "mirror-img");
        string webDir, workDir, claudePath, memoryDir, teamPath;
        Dictionary<string, object> team;
        readonly Dictionary<string, AgentRun> runs = new Dictionary<string, AgentRun>(StringComparer.OrdinalIgnoreCase);
        readonly object runsLock = new object();
        readonly object logLock = new object();
        int runSeq;
        bool closeReady, pageReady;
        bool stripNow;          // the window sits in the strip below the work area (see CheckStrip)
        bool? stripForced;      // self-test only: forces the strip on or off, since the off-screen test window cannot be docked

        public MainForm(Options o)
        {
            opt = o;
            Directory.CreateDirectory(dataDir);
            Text = "Squall";
            BackColor = Color.FromArgb(8, 11, 16);
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            StartPosition = FormStartPosition.Manual;
            Rectangle wa = Screen.PrimaryScreen.WorkingArea;
            int w = Math.Min(1500, (int)(wa.Width * 0.9)), h = Math.Min(940, (int)(wa.Height * 0.94));
            Bounds = new Rectangle(wa.Left + (wa.Width - w) / 2, wa.Top + (wa.Height - h) / 2, w, h);
            MinimumSize = new Size(900, 340);   // a quarter snap of the window manager is about 356 px tall on a 713 px work area
            if (opt.SelfTest)
            {
                // a test copy never shows: its own title, no taskbar button or Alt+Tab (see CreateParams), and placed off every screen.
                // Start it normally, never minimized: a minimized tool window sits as a little bar above the taskbar. (Storm: "STOP MAKING MULTIPLE SQUALLS OPEN")
                Text = "Squall self-test";
                ShowInTaskbar = false;
                Bounds = TestBounds(w, h);
            }
            LoadWindow();
            CheckStrip();
            ResolvePaths();
            Log("===== session " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " build=" + BuildInfo.Stamp + (opt.Mock ? " mock" : "") + " claude=" + claudePath);
        }

        protected override bool ShowWithoutActivation { get { return opt.SelfTest; } }

        // a test copy is a tool window from the moment it exists: no taskbar button and no Alt+Tab entry, not even for a moment
        protected override CreateParams CreateParams
        {
            get { var cp = base.CreateParams; if (opt != null && opt.SelfTest) cp.ExStyle |= 0x80; return cp; }   // WS_EX_TOOLWINDOW
        }

        // ---------- setup ----------
        // "Tempest.exe --team-set <name> <key> <value>": a team.json setting of one teammate, saved before any window opens. The value is a number,
        // true or false, a word, or "unset" to remove the setting.
        internal static int SetTeamFlag(string name, string key, string text)
        {
            if (!System.Text.RegularExpressions.Regex.IsMatch(key ?? "", @"^[A-Za-z][A-Za-z0-9]{0,30}$")) { Console.Error.WriteLine("That isn't a team setting name."); return 1; }
            object value;
            int number;
            if (text == null || text == "" || text == "unset") value = null;
            else if (int.TryParse(text, out number)) value = number;
            else if (text == "true" || text == "false") value = text == "true";
            else value = text;
            string appDirNow = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
            string teamFile = Path.Combine(appDirNow, "team.json");
            if (!File.Exists(teamFile)) teamFile = Path.GetFullPath(Path.Combine(appDirNow, "..", "team.json"));
            var js = new System.Web.Script.Serialization.JavaScriptSerializer { MaxJsonLength = int.MaxValue, RecursionLimit = 200 };
            var t = js.Deserialize<Dictionary<string, object>>(File.ReadAllText(teamFile, Encoding.UTF8));
            var agents = t.ContainsKey("agents") ? t["agents"] as System.Collections.ArrayList : null;
            if (agents == null) { Console.Error.WriteLine("team.json has no agents list."); return 1; }
            foreach (object o in agents)
            {
                var ag = o as Dictionary<string, object>;
                if (ag == null || !string.Equals(Str(ag, "name"), name, StringComparison.OrdinalIgnoreCase)) continue;
                if (value == null) ag.Remove(key); else ag[key] = value;
                File.WriteAllText(teamFile, js.Serialize(t), new UTF8Encoding(false));
                Console.WriteLine(Str(ag, "name") + ": " + key + " = " + (value == null ? "(unset)" : Convert.ToString(value)) + " (" + teamFile + ")");
                return 0;
            }
            Console.Error.WriteLine("There's no teammate called " + name + ".");
            return 1;
        }

        // "Tempest.exe --team-vault <name> write|read": the same change as the menu's, saved to team.json before any window opens
        internal static int SetTeamVault(string name, bool write)
        {
            string appDirNow = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
            string teamFile = Path.Combine(appDirNow, "team.json");
            if (!File.Exists(teamFile)) teamFile = Path.GetFullPath(Path.Combine(appDirNow, "..", "team.json"));
            var js = new System.Web.Script.Serialization.JavaScriptSerializer { MaxJsonLength = int.MaxValue, RecursionLimit = 200 };
            var t = js.Deserialize<Dictionary<string, object>>(File.ReadAllText(teamFile, Encoding.UTF8));
            var agents = t.ContainsKey("agents") ? t["agents"] as System.Collections.ArrayList : null;
            if (agents == null) { Console.Error.WriteLine("team.json has no agents list."); return 1; }
            foreach (object o in agents)
            {
                var ag = o as Dictionary<string, object>;
                if (ag == null || !string.Equals(Str(ag, "name"), name, StringComparison.OrdinalIgnoreCase)) continue;
                if (write) ag["vault"] = "write"; else ag.Remove("vault");
                File.WriteAllText(teamFile, js.Serialize(t), new UTF8Encoding(false));
                Console.WriteLine(Str(ag, "name") + ": vault " + (write ? "write" : "read-only") + " (" + teamFile + ")");
                return 0;
            }
            Console.Error.WriteLine("There's no teammate called " + name + ".");
            return 1;
        }

        void ResolvePaths()
        {
            // the page inside the exe (unpacked); a build without one reads the web folder beside it, as before
            if (Bundle.Present) webDir = Bundle.WebFolder;
            else
            {
                webDir = Path.Combine(appDir, "web");
                if (!Directory.Exists(webDir)) webDir = Path.GetFullPath(Path.Combine(appDir, "..", "web"));
            }
            string teamFile = Path.Combine(appDir, "team.json");
            if (!File.Exists(teamFile)) teamFile = Path.GetFullPath(Path.Combine(appDir, "..", "team.json"));
            if (!File.Exists(teamFile) && Bundle.Present)   // Squall.exe run on its own somewhere new: the starting team goes beside it
            {
                teamFile = Path.Combine(appDir, "team.json");
                try { File.WriteAllBytes(teamFile, Bundle.DefaultTeamJson()); Log("team.json: none here, so the starting team was written beside Squall.exe"); }
                catch (Exception ex) { Log("team.json: could not write the starting team: " + ex.Message); }
            }
            teamPath = teamFile;
            try { team = json.Deserialize<Dictionary<string, object>>(File.ReadAllText(teamFile, Encoding.UTF8)); }
            catch (Exception ex) { team = new Dictionary<string, object>(); Log("team.json: " + ex.Message); }
            // once (Storm, 19 Oct): the old "everything on Haiku" forceModel gave way to models by role (Chief Opus, bots Sonnet, subagents Haiku); that hand-over no longer clears a Haiku forceModel
            // (Storm, 2 Dec: "All squall bots should always run Haiku"): the marker is still written once, nothing else changes
            if (team.Count > 0 && !team.ContainsKey("modelsByRole"))
            {
                team["modelsByRole"] = true;
                try { File.WriteAllText(teamFile, json.Serialize(team), new UTF8Encoding(false)); } catch (Exception ex) { Log("team.json models: " + ex.Message); }
            }
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            claudePath = Str(team, "claude");
            if (string.IsNullOrEmpty(claudePath) || !File.Exists(claudePath)) claudePath = Path.Combine(home, ".local", "bin", "claude.exe");
            if (!File.Exists(claudePath)) claudePath = FindOnPath("claude.exe") ?? claudePath;
            memoryDir = Str(team, "memory");
            if (string.IsNullOrEmpty(memoryDir)) memoryDir = VaultRoot;
            workDir = Path.Combine(opt.SelfTest ? opt.SelfTestDir : appDir, "workspace");
            // the page's Uno self-test was written for the 5 Nov "works like Chief" mode (cards that answer themselves); the shipped default is the paused one (asking), which the Uno unit checks cover: only the hidden test copy runs the old way
            if (opt.SelfTest) UnoEngine.SelfApproved = new[] { "run", "files", "tool", "confirm" };
            Directory.CreateDirectory(Path.Combine(workDir, "shared"));
        }

        static string FindOnPath(string exe)
        {
            foreach (string d in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';'))
            {
                try { string p = Path.Combine(d.Trim(), exe); if (File.Exists(p)) return p; } catch { }
            }
            return null;
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            try
            {
                int on = 1; DwmSetWindowAttribute(Handle, 20, ref on, 4);
                int caption = 0x00100B08; DwmSetWindowAttribute(Handle, 35, ref caption, 4);
                int text = 0x00F3EEE8; DwmSetWindowAttribute(Handle, 36, ref text, 4);
            }
            catch { }
        }

        protected override async void OnShown(EventArgs e)
        {
            base.OnShown(e);
            StartUpdateWatch();
            if (!opt.SelfTest && Bool(team, "mobile")) try { MobileCmd("on", new Dictionary<string, object>()); } catch (Exception ex) { Log("mobile: " + ex.Message); }   // Storm turned phone access on
            try
            {
                string udf = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Squall", opt.SelfTest ? "WebView2-test" : "WebView2");
                // page timers keep full speed while the window is minimized, covered or off-screen: the work timer's 2 s watch stalled
                // while Squall was minimized (17 Oct, 15:38-15:54), and the off-screen test copy needs it to render and tick
                Bundle.LoadNative();
                var env = await CoreWebView2Environment.CreateAsync(null, udf,new CoreWebView2EnvironmentOptions("--disable-background-timer-throttling --disable-renderer-backgrounding --disable-backgrounding-occluded-windows"));
                controller = await env.CreateCoreWebView2ControllerAsync(Handle);
                controller.DefaultBackgroundColor = Color.FromArgb(255, 8, 11, 16);
                controller.Bounds = ClientRectangle;
                core = controller.CoreWebView2;
                // the timer probe (diagnostic): the page counts as visible for 15 s, then hidden like a minimized window, to see whether its timers slow down
                if (opt.TimerProbe)
                {
                    controller.IsVisible = true;
                    var vt = new System.Windows.Forms.Timer { Interval = 15000 };
                    vt.Tick += (o3, a3) => { vt.Stop(); controller.IsVisible = false; Log("probe: the page is hidden now (as if minimized)"); };
                    vt.Start();
                }
                var s = core.Settings;
                s.AreDevToolsEnabled = opt.Dev;
                s.AreDefaultContextMenusEnabled = true;
                s.IsStatusBarEnabled = false;
                s.AreBrowserAcceleratorKeysEnabled = opt.Dev;
                s.IsPasswordAutosaveEnabled = false;
                s.IsGeneralAutofillEnabled = false;
                core.SetVirtualHostNameToFolderMapping("squall.local", webDir, CoreWebView2HostResourceAccessKind.Allow);
                Directory.CreateDirectory(imgDir);
                core.SetVirtualHostNameToFolderMapping("squall-img.local", imgDir, CoreWebView2HostResourceAccessKind.Allow);
                core.SetVirtualHostNameToFolderMapping("tempest-img.local", imgDir, CoreWebView2HostResourceAccessKind.Allow);   // links saved before the rename
                Directory.CreateDirectory(PasteDir());
                core.SetVirtualHostNameToFolderMapping("squall-files.local", PasteDir(), CoreWebView2HostResourceAccessKind.Allow);
                core.SetVirtualHostNameToFolderMapping("tempest-files.local", PasteDir(), CoreWebView2HostResourceAccessKind.Allow);
                Directory.CreateDirectory(TtsDir);
                core.SetVirtualHostNameToFolderMapping("squall-tts.local", TtsDir, CoreWebView2HostResourceAccessKind.Allow);   // replies read aloud by Piper
                if (Directory.Exists(VaultRoot)) { core.SetVirtualHostNameToFolderMapping("squall-vault.local", VaultRoot, CoreWebView2HostResourceAccessKind.Allow); core.SetVirtualHostNameToFolderMapping("tempest-vault.local", VaultRoot, CoreWebView2HostResourceAccessKind.Allow); }   // pictures and animated SVGs in EVO notes (read-only)
                ThreadPool.QueueUserWorkItem(_ => PruneImages());
                core.WebMessageReceived += OnWebMessage;
                core.NavigationStarting += (o2, a) =>
                {
                    if (a.Uri.StartsWith("https://squall.local/", StringComparison.OrdinalIgnoreCase)) return;
                    a.Cancel = true;
                    OpenExternal(a.Uri);
                };
                core.NewWindowRequested += (o2, a) => { a.Handled = true; OpenExternal(a.Uri); };
                // the voice chat button needs the microphone: only this app's own page may use it
                core.PermissionRequested += (o2, a) => { a.State = a.PermissionKind == CoreWebView2PermissionKind.Microphone && a.Uri.StartsWith("https://squall.local/", StringComparison.OrdinalIgnoreCase) ? CoreWebView2PermissionState.Allow : CoreWebView2PermissionState.Deny; };
                core.ProcessFailed += (o2, a) => Log("webview process failed: " + a.ProcessFailedKind);
                core.Navigate("https://squall.local/index.html");
                if (opt.SelfTest)
                {
                    int limit = opt.TimerProbe ? 1080000 : 2700000;   // the demo self-test runs the timer, voice (Vosk, Piper, Whisper, Parakeet) and live checks too; on a loaded PC (a game, a clean-up routine, a full memory) it takes far longer than 900 s (30 Nov: it died at the old 15-minute cap with about 400 of 600 checks done), so the cap is 45 minutes: a finished test ends at once either way
                    var t = new System.Windows.Forms.Timer { Interval = limit };
                    t.Tick += (o2, a) => { t.Stop(); WriteSelfTest("{\"ok\":false,\"errors\":[\"timed out after " + (limit / 1000) + " s\"]}"); ExitCode = 2; closeReady = true; Close(); };
                    t.Start();
                }
            }
            catch (Exception ex)
            {
                Log("webview init failed: " + ex);
                MessageBox.Show(this, "Squall couldn't start its web view.\n\n" + ex.Message, "Squall", MessageBoxButtons.OK, MessageBoxIcon.Error);
                ExitCode = 1; closeReady = true; Close();
            }
        }

        bool lastMinimized;
        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            CheckStrip();
            if (controller == null) return;
            try
            {
                bool min = WindowState == FormWindowState.Minimized;
                controller.IsVisible = !min;
                if (!min) controller.Bounds = ClientRectangle;
                // the page pauses its animations while minimized: with background throttling off (so timers keep running), it would otherwise keep drawing
                if (min != lastMinimized && pageReady && core != null) { lastMinimized = min; Post(new Dictionary<string, object> { { "event", "winstate" }, { "minimized", min } }); }
            }
            catch { }
        }

        protected override void OnMove(EventArgs e)
        {
            base.OnMove(e);
            if (controller != null) try { controller.NotifyParentWindowPositionChanged(); } catch { }
            CheckStrip();
        }

        protected override void OnActivated(EventArgs e)
        {
            base.OnActivated(e);
            if (controller != null) try { controller.MoveFocus(CoreWebView2MoveFocusReason.Programmatic); } catch { }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!closeReady && pageReady && core != null)
            {
                e.Cancel = true;
                closeReady = true;
                Post(new Dictionary<string, object> { { "event", "closing" } });
                var t = new System.Windows.Forms.Timer { Interval = 1500 };
                t.Tick += (o, a) => { t.Stop(); Close(); };
                t.Start();
                return;
            }
            // a stuck step must never keep Squall from closing (an update restarts it, and the self-test waits for the exit): 8 s at most
            shuttingDown = true;   // from here nothing posts to the page (it was disposing: 18 "post failed" lines in the log on 19 Oct)
            var exitCode = ExitCode;
            new Thread(() => { Thread.Sleep(8000); Log("closing took over 8 s, so Squall exits now"); Environment.Exit(exitCode); }) { IsBackground = true }.Start();
            Log("closing: runs"); KillSpare(); StopAll();
            Log("closing: uno"); UnoShutdown();
            Log("closing: voice"); if (voice != null) { try { voice.Dispose(); } catch { } }
            try { StopEcho(); } catch { }
            Log("closing: live views"); foreach (var k in mirrors.Keys.ToList()) StopMirror(k);
            if (!opt.SelfTest) SaveWindow();
            Log("closing: done");
            base.OnFormClosing(e);
        }

        // ---------- page <-> host messages ----------
        void OnWebMessage(object sender, CoreWebView2WebMessageReceivedEventArgs e)
        {
            Dictionary<string, object> m;
            try { m = json.Deserialize<Dictionary<string, object>>(e.WebMessageAsJson); } catch { return; }
            object id; m.TryGetValue("id", out id);
            string cmd = m.ContainsKey("cmd") ? Convert.ToString(m["cmd"]) : "";
            var args = (m.ContainsKey("args") ? m["args"] : null) as Dictionary<string, object> ?? new Dictionary<string, object>();
            object result;
            try { result = HandleCommand(cmd, args); }
            catch (Exception ex) { Reply(id, false, null, ex.Message); return; }
            var task = result as Task<object>;
            if (task == null) { Reply(id, true, result, null); return; }
            task.ContinueWith(t => BeginInvoke(new Action(() =>
            {
                if (t.IsFaulted) Reply(id, false, null, t.Exception.GetBaseException().Message);
                else Reply(id, true, t.Result, null);
            })));
        }

        object HandleCommand(string cmd, Dictionary<string, object> a)
        {
            switch (cmd)
            {
                case "init":
                    if (!pageReady) ThreadPool.QueueUserWorkItem(_ => { Thread.Sleep(6000); StartSpare(); });   // a spare for the next new teammate, after start-up settles
                    pageReady = true;
                    UnoBoot();   // Squall Uno keeps its Lightning session going while Squall runs (UnoHost.cs); nothing happens until Storm has set it up
                    lastMinimized = WindowState == FormWindowState.Minimized;   // the page hears the state now, then each change
                    return new Dictionary<string, object> {
                        { "team", team }, { "state", LoadState() }, { "mock", opt.Mock }, { "selftest", opt.SelfTest }, { "livetest", opt.LiveTest }, { "probe", opt.TimerProbe },
                        { "claude", claudePath }, { "claudeFound", File.Exists(claudePath) }, { "workDir", workDir },
                        { "memoryDir", memoryDir }, { "memoryFound", Directory.Exists(memoryDir) }, { "version", RunningBuild }, { "pasteDir", PasteDir() }, { "strip", stripNow },
                        { "realProbe", opt.SelfTest && Environment.GetEnvironmentVariable("SQUALL_REAL_PROBE") == "1" }, { "minimized", WindowState == FormWindowState.Minimized } };
                case "authStatus": return Task.Run(() => AuthStatus());
                case "signIn": SignIn(); return true;
                case "run": return StartRun(Str(a, "agent"), Str(a, "prompt"), Str(a, "sessionId"), Bool(a, "warm"), Int(a, "warmSecs", 90), Str(a, "cwd"), Bool(a, "spare"), Str(a, "model"));
                case "closeWarm": CloseAllWarm(); return true;
                case "gameCheck": return GameRunning();   // the page asks before an update restarts Squall (never during a game)
                case "warmInfo": if (!opt.SelfTest) throw new InvalidOperationException("self-test only"); lock (warmLock) return warmProcs.Select(kv => (object)new Dictionary<string, object> { { "agent", kv.Key }, { "pid", kv.Value.Proc.Id }, { "session", kv.Value.SessionId } }).ToList();
                case "stop": StopAgent(Str(a, "agent")); return true;
                case "approveAnswer": return AnswerApproval(Str(a, "runId"), Str(a, "requestId"), Str(a, "decision"));
                case "realProbe":   // self-test, opt-in (SQUALL_REAL_PROBE=1): one real Claude run through the bots' own code, asking to make a folder
                {
                    if (!opt.SelfTest) throw new InvalidOperationException("self-test only");
                    bool bypassProbe = Bool(a, "bypass");
                    string probeName = bypassProbe ? "ProbeB" : "Probe";
                    var probe = new Dictionary<string, object> { { "name", probeName }, { "prompt", "You are a test bot in Squall's self-test. Do exactly what the message says, then reply in one line." },
                        { "allowedTools", new System.Collections.ArrayList { "Read" } }, { "disallowedTools", new System.Collections.ArrayList { "Bash" } }, { "maxTurns", 4 } };
                    if (bypassProbe) probe["permissionMode"] = "bypassPermissions";
                    string ask = Str(a, "prompt");
                    if (ask.Length == 0) { try { Directory.Delete(Path.Combine(workDir, probeName, "probe-made-this")); } catch { } ask = "Use the Bash tool to run exactly: mkdir probe-made-this . Then reply done."; }
                    return StartRunFor(probe, ask, Str(a, "sessionId"), false, Bool(a, "warm"));
                }
                case "probeMade": if (!opt.SelfTest) throw new InvalidOperationException("self-test only"); return Directory.Exists(Path.Combine(workDir, Str(a, "name").Length > 0 ? Str(a, "name") : "Probe", "probe-made-this"));
                case "setApprovals": team["approvals"] = Bool(a, "on"); SaveTeam(); Log("approvals " + (Bool(a, "on") ? "on" : "off")); return Bool(a, "on");
                case "stopAll": StopAll(); return true;
                case "saveState": SaveState(a.ContainsKey("state") ? a["state"] : null); return true;
                case "openFolder": OpenFolder(Str(a, "agent")); return true;
                case "openInApp": OpenInApp(Str(a, "agent"), Str(a, "session")); return true;
                case "showPath": ShowPath(Str(a, "path")); return true;
                case "openCoreshell": return OpenCoreshell();
                case "screenCapture": if (opt.SelfTest) return "selftest-screen.png"; return ScreenCapture();
                case "keepAwake": return KeepAwake(Bool(a, "on"));
                case "clipboardRead": if (opt.SelfTest) return "selftest clipboard"; return Clipboard.ContainsText() ? Clipboard.GetText() : "";
                case "clipboardWrite": if (opt.SelfTest) return true; Clipboard.SetText(Str(a, "text").Length > 0 ? Str(a, "text") : " "); return true;
                case "saveImage": return SaveUpload(Str(a, "data"), Str(a, "type"), Str(a, "name"));
                case "revealFile": RevealFile(Str(a, "path")); return true;
                case "setModel": SetModel(Str(a, "model")); return true;
                case "vaultSearch": return Task.Run(() => VaultSearch(Str(a, "query")));
                case "vaultRead": return Task.Run(() => (object)VaultRead(Str(a, "path")));
                case "vaultGraph": return Task.Run(() => VaultGraph());
                case "todoRead": return Task.Run(() => (object)TodoRead());
                case "todoSave": TodoSave(a.ContainsKey("items") ? a["items"] : null); return true;
                case "nimbusAsks": NimbusAsks(Str(a, "json")); return true;
                case "orbitPcView": return Task.Run(() => (object)OrbitPcView.Read(a));
                case "orbitPcClick": return Task.Run(() => (object)OrbitPcView.Click(a));
                case "orbitPcType": return Task.Run(() => (object)OrbitPcView.Type(a));
                case "orbitPcKey": return Task.Run(() => (object)OrbitPcView.Key(a));
                case "orbitPcStart": return Task.Run(() => (object)OrbitPcView.Start(a));
                case "orbitPcStop": return Task.Run(() => (object)OrbitPcView.Stop(a));
                case "updateLogSave": UpdateLogSave(Str(a, "text")); return true;
                case "mobile": return MobileCmd(Str(a, "do"), a);
                case "vaultAppend": VaultAppend(Str(a, "path"), Str(a, "text")); return true;
                case "usageRead": return Task.Run(() => (object)UsageRead());
                case "usageProbe": return UsageProbe();
                case "appTasks": return Task.Run(() => AppTasks());
                case "farsideNotes": return FarsideNotes();
                case "projectList": return ProjectList();
                case "teamAdd": return TeamAdd(a);
                case "teamRename": return TeamRename(a);
                case "teamRemove": return TeamRemove(a);
                case "teamVault": return TeamVault(a);
                case "teamNow": return TeamNow();
                case "teamSetFlag": return TeamSetFlag(a);
                case "teamDisk": if (!opt.SelfTest) throw new InvalidOperationException("self-test only"); return TeamDisk(Str(a, "name"));
                case "sysPrompt":
                {
                    if (!opt.SelfTest) throw new InvalidOperationException("self-test only");
                    var sa = FindAgent(Str(a, "name"));
                    if (sa == null) throw new InvalidOperationException("no such bot");
                    return SystemPrompt(sa);
                }
                case "teamFile": if (!opt.SelfTest) throw new InvalidOperationException("self-test only"); return TeamFileVault(Str(a, "name"));
                case "routineAdd": return RoutineAdd(a);
                case "routineRemove": return RoutineRemove(a);
                case "routineRan": return RoutineRan(a);
                case "openExternal": OpenExternal(Str(a, "url")); return true;
                case "setTitle": Text = Str(a, "title"); return true;
                case "attention": Attention(Str(a, "who"), Str(a, "text")); return true;
                case "log": Log("page " + Str(a, "level") + ": " + Str(a, "msg")); return true;
                case "capture": if (!opt.SelfTest) throw new InvalidOperationException("capture is self-test only"); return CaptureAsync(Str(a, "name"));
                case "teamChief": return TeamChief(a);
                case "voiceStart": voiceWords = Clip(Str(a, "words"), 400); voiceCall = Str(a, "mode") == "call"; voiceCallWait = Bool(a, "callWait"); voiceEcho = Bool(a, "echo");   /* Storm, 19 Oct: cut all speaker audio, in dictation too (was calls only) */ return VoiceStartAsync(Int(a, "rate", 16000), Str(a, "engine"));
                case "echoTest": if (!opt.SelfTest) throw new InvalidOperationException("self-test only"); return EchoSelfTest();
                case "callTest": if (!opt.SelfTest) throw new InvalidOperationException("self-test only"); return CallSelfTestAsync(Bool(a, "echo"));
                case "summarize": return SummarizeAsync(Str(a, "text"));
                case "judge": return JudgeAsync(Str(a, "ask"), Str(a, "reply"), Str(a, "bot"));
                case "voiceAudio": return VoiceAudio(Str(a, "pcm"));
                case "voiceStop": return VoiceStopNow(Str(a, "mode"));
                case "speak": return SpeakAsync(Str(a, "text"));
                case "voiceTest": if (!opt.SelfTest) throw new InvalidOperationException("self-test only"); return VoiceTestAsync(Str(a, "phrase"));
                case "voiceEngines": { string vd = Voice.Find(appDir); var ve = vd != null ? new Voice(vd) : null; return new Dictionary<string, object> { { "whisper", ve != null && ve.HasWhisper }, { "parakeet", ve != null && ve.HasParakeet } }; }
                case "whisperTest": if (!opt.SelfTest) throw new InvalidOperationException("self-test only"); return WhisperTestAsync(Str(a, "phrase"));
                case "whisperServerTest": if (!opt.SelfTest) throw new InvalidOperationException("self-test only"); return WhisperServerTestAsync(Str(a, "phrase"));
                case "parakeetWarmTest": if (!opt.SelfTest) throw new InvalidOperationException("self-test only"); return ParakeetWarmTestAsync(Str(a, "phrase"));
                case "dictationTest": if (!opt.SelfTest) throw new InvalidOperationException("self-test only"); return DictationTestAsync(Str(a, "phrase"), Bool(a, "parakeet"));
                case "voiceStatus": return VoiceStatusText();
                case "dictationCheck": if (!opt.SelfTest) throw new InvalidOperationException("self-test only"); return new Dictionary<string, object> { { "serverTakes", dictVoice == null ? 0 : dictVoice.ServerTakes - dictBefore }, { "note", dictVoice == null ? "" : dictVoice.ServerNote } };
                case "updateRestart": return UpdateRestart();
                case "updateCheck":
                {
                    if (!opt.SelfTest) throw new InvalidOperationException("self-test only");
                    string fp = Path.Combine(opt.SelfTestDir, "update-" + Str(a, "name") + ".json");
                    if (!File.Exists(fp))   // the fixtures the self-test checks: a newer build and an older one
                        File.WriteAllText(fp, json.Serialize(new Dictionary<string, object> { { "build", Str(a, "name") == "newer" ? "2099.01.01.0000" : "2000.01.01.0000" }, { "summary", new List<object> { "Self-test fixture" } }, { "tests", "1/1" }, { "at", "self-test" } }), new UTF8Encoding(false));
                    return ReadUpdate(fp);
                }
                case "updatePlan": if (!opt.SelfTest) throw new InvalidOperationException("self-test only"); return UpdatePlanDryRun();
                case "appliedTest":   // self-test: an applied update with its ready file, reported once
                {
                    if (!opt.SelfTest) throw new InvalidOperationException("self-test only");
                    string ap = Path.Combine(opt.SelfTestDir, "applied.json"), rp = Path.Combine(opt.SelfTestDir, "ready.json");
                    File.WriteAllText(ap, "{\"build\":\"2099.01.01.1234\",\"from\":\"2099.01.01.1200\",\"at\":\"self-test\"}", new UTF8Encoding(false));
                    File.WriteAllText(rp, "{\"build\":\"2099.01.01.1234\",\"tests\":\"9/9 self-test\",\"summary\":[\"First change\",\"Second change\"]}", new UTF8Encoding(false));
                    var first = AppliedEvent(ap, rp, "2099.01.01.1234");
                    return new Dictionary<string, object> { { "event", first }, { "again", AppliedEvent(ap, rp, "2099.01.01.1234") } };
                }
                case "stripTest": if (!opt.SelfTest) throw new InvalidOperationException("self-test only"); return StripTest(a);
                case "selftestDone":
                    if (!opt.SelfTest) throw new InvalidOperationException("self-test only");
                    WriteSelfTest(json.Serialize(a));
                    ExitCode = (a.ContainsKey("ok") && a["ok"] is bool && (bool)a["ok"]) ? 0 : 1;
                    BeginInvoke(new Action(() => { closeReady = true; Close(); }));
                    return true;
                case "closeReady": BeginInvoke(new Action(() => { closeReady = true; Close(); })); return true;
                case "liveSessions": return Task.Run(() => (object)FindDesktopSessions());
                case "inboxPut": return InboxPut(Str(a, "agent"), Str(a, "chat"), Str(a, "id"), Str(a, "text"), Str(a, "from"));
                case "inboxStatus": return InboxStatus(Str(a, "agent"), Str(a, "file"));
                case "inboxSelfFile": return InboxSelfFile(Str(a, "agent"), Str(a, "name"), Str(a, "where"));
                case "inboxAlive": return new Dictionary<string, object> { { "alive", InboxListening(Str(a, "agent")) } };
                case "selfParse": if (!opt.SelfTest) throw new InvalidOperationException("self-test only"); return SelfParse(Str(a, "lines"));   // what the live view would make of these transcript lines
                case "mirrorStart": StartMirror(Str(a, "agent"), Str(a, "transcript")); return true;
                case "mirrorStop": StopMirror(Str(a, "agent")); return true;
                case "uno": return UnoCmd(a);   // Squall Uno (UnoHost.cs): the page's do = status, send, decide, ...
                default: throw new NotSupportedException("Unknown command: " + cmd);
            }
        }

        void Reply(object id, bool ok, object result, string error)
        {
            if (id == null || core == null) return;
            var d = new Dictionary<string, object> { { "id", id }, { "ok", ok } };
            if (ok) d["result"] = result; else d["error"] = error;
            Post(d);
        }

        volatile bool shuttingDown;
        void Post(Dictionary<string, object> d)
        {
            if (core == null || shuttingDown || IsDisposed) return;
            try { core.PostWebMessageAsJson(json.Serialize(d)); } catch (Exception ex) { Log("post failed: " + ex.Message); }
        }

        // ---------- update ready: the staging copy writes next\ready.json for a newer build. The chip shows it; nothing applies until Storm clicks Restart ----------
        // The file: {"build": "2026.10.17.1530", "summary": [short bullets], "tests": "N/N", "at": "time"}. Build stamps sort as text.
        // ---------- Squall's open questions on Nimbus's island (Storm, 2026-10-20: "If one of Squall's team members have a question it should drop
        // down from Nimbus and ask me what it needs"). The page sends its open question cards here and they go to %LOCALAPPDATA%/Squall/nimbus-asks.json;
        // Nimbus (NotchWindow.SquallAsk.cs) asks them on the island and writes the taps to nimbus-answers.json, which this hands to the page ----------
        static string NimbusDir() { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Squall"); }
        void NimbusAsks(string json)
        {
            if (opt.SelfTest) return;   // a self-test's made-up cards never reach the real island
            try
            {
                string dir = NimbusDir();
                Directory.CreateDirectory(dir);
                string p = Path.Combine(dir, "nimbus-asks.json"), tmp = p + ".tmp";
                File.WriteAllText(tmp, string.IsNullOrEmpty(json) ? "{\"asks\":[]}" : json, new UTF8Encoding(false));
                if (File.Exists(p)) File.Replace(tmp, p, null); else File.Move(tmp, p);
            }
            catch (Exception ex) { Log("nimbus asks: " + ex.Message); }
        }
        DateTime nimbusAnswersAt = DateTime.MinValue;
        void StartNimbusAnswers()
        {
            if (opt.SelfTest) return;
            var t = new System.Windows.Forms.Timer { Interval = 1000 };
            t.Tick += (o, e) =>
            {
                try
                {
                    string p = Path.Combine(NimbusDir(), "nimbus-answers.json");
                    if (!File.Exists(p)) return;
                    DateTime at = File.GetLastWriteTimeUtc(p);
                    if (at == nimbusAnswersAt) return;
                    nimbusAnswersAt = at;
                    if (pageReady && core != null) Post(new Dictionary<string, object> { { "event", "nimbusAnswers" }, { "text", File.ReadAllText(p) } });
                }
                catch { }
            };
            t.Start();
        }

        void StartUpdateWatch()
        {
            StartNimbusAnswers();
            if (opt.SelfTest) return;   // the self-test feeds its own fixtures through updateCheck
            updateTimer = new System.Windows.Forms.Timer { Interval = 5000 };   // a first look a few seconds after start, then every 30 s
            updateTimer.Tick += (o, a) => { updateTimer.Interval = 30000; CheckUpdate(); };
            updateTimer.Start();
        }
        void CheckUpdate()
        {
            var d = ReadUpdate(Path.Combine(appDir, "next", "ready.json"));
            d["event"] = "update";
            Post(d);
            CheckApplied();
        }
        // what the apply script last applied (next\applied.json, written after a successful copy): the page shows "Updated to build X" once
        void CheckApplied()
        {
            string path = Path.Combine(appDir, "next", "applied.json");
            if (!pageReady || core == null || !File.Exists(path)) return;
            var ev = AppliedEvent(path, Path.Combine(appDir, "next", "ready.json"), RunningBuild);
            if (ev != null) Post(ev);
        }
        // the page's "applied" event, once per update: the new build, the one before, and what changed (from the ready file it shipped with)
        Dictionary<string, object> AppliedEvent(string appliedPath, string readyPath, string running)
        {
            try
            {
                var d = json.Deserialize<Dictionary<string, object>>(File.ReadAllText(appliedPath, Encoding.UTF8));
                if (d == null || Bool(d, "shown") || Str(d, "build") != running) return null;
                var ev = new Dictionary<string, object> { { "event", "applied" }, { "build", Str(d, "build") }, { "from", Str(d, "from") } };
                if (File.Exists(readyPath))
                {
                    var r = json.Deserialize<Dictionary<string, object>>(File.ReadAllText(readyPath, Encoding.UTF8));
                    object sm;
                    if (r != null && Str(r, "build") == Str(d, "build")) { if (r.TryGetValue("summary", out sm)) ev["summary"] = sm; ev["tests"] = Str(r, "tests"); }
                }
                d["shown"] = true;
                File.WriteAllText(appliedPath, json.Serialize(d), new UTF8Encoding(false));
                return ev;
            }
            catch (Exception ex) { Log("applied: " + ex.Message); return null; }
        }
        // the update record for the page; "newer" is true only when that build is later than the one running
        Dictionary<string, object> ReadUpdate(string path)
        {
            var r = new Dictionary<string, object> { { "newer", false }, { "build", "" }, { "summary", new List<object>() }, { "tests", "" }, { "at", "" } };
            if (!File.Exists(path)) return r;
            try
            {
                var d = json.Deserialize<Dictionary<string, object>>(File.ReadAllText(path, Encoding.UTF8));
                string build = Str(d, "build");
                var summary = new List<object>();
                var arr = d.ContainsKey("summary") ? d["summary"] as System.Collections.ArrayList : null;
                if (arr != null) foreach (object o in arr) summary.Add(Convert.ToString(o));
                r["build"] = build; r["summary"] = summary; r["tests"] = Str(d, "tests"); r["at"] = Str(d, "at");
                r["newer"] = build.Length > 0 && string.CompareOrdinal(build, RunningBuild) > 0;
            }
            catch (Exception ex) { Log("update: ready.json unreadable: " + ex.Message); }
            return r;
        }
        // the apply script: tools\apply-update.ps1 beside Squall, else the one in the staging copy (next\tools)
        string UpdateScript()
        {
            foreach (string c in new[] { Path.Combine(appDir, "tools", "apply-update.ps1"), Path.Combine(appDir, "next", "tools", "apply-update.ps1"), Path.GetFullPath(Path.Combine(appDir, "..", "tools", "apply-update.ps1")) })
                if (File.Exists(c)) return c;
            return null;
        }
        // The build that's running: the exe's stamp, or a newer page-only build applied in place since it started (web\build.txt).
        // A one-exe build has its page inside, so its stamp is the whole story.
        string runningBuild;
        string RunningBuild
        {
            get
            {
                if (runningBuild != null) return runningBuild;
                runningBuild = BuildInfo.Stamp;
                if (Bundle.Present) return runningBuild;
                try
                {
                    string f = Path.Combine(appDir, "web", "build.txt");
                    if (File.Exists(f)) { string w = File.ReadAllText(f).Trim(); if (string.CompareOrdinal(w, runningBuild) > 0) runningBuild = w; }
                }
                catch { }
                return runningBuild;
            }
        }
        // Storm (19 Oct): "Make squall update without restarting the app". A build whose C# is the same as the running one's (next\build\src.sha
        // equals src.sha beside Squall) only changes the page: its web folder is copied in (the old one backed up first) and the page reloads,
        // with no restart. Anything else still goes through the apply script and a restart.
        bool WebOnlyUpdate()
        {
            if (Bundle.Present) return false;   // the page lives inside the exe: every update swaps the exe and restarts
            string staged = Path.Combine(appDir, "next", "build", "src.sha"), mine = Path.Combine(appDir, "src.sha");
            return File.Exists(staged) && File.Exists(mine) && File.ReadAllText(staged).Trim().Length > 0 && File.ReadAllText(staged).Trim() == File.ReadAllText(mine).Trim()
                && Directory.Exists(Path.Combine(appDir, "next", "build", "web"));
        }
        object ApplyWebOnly()
        {
            var r = ReadUpdate(Path.Combine(appDir, "next", "ready.json"));
            string build = Str(r, "build"), from = RunningBuild;
            string web = Path.Combine(appDir, "web"), staged = Path.Combine(appDir, "next", "build", "web");
            string backup = Path.Combine(appDir, "backups", from + "-web");
            if (Directory.Exists(backup)) backup += "-" + DateTime.Now.ToString("HHmmss");
            CopyDir(web, backup);
            CopyDir(staged, web);
            File.WriteAllText(Path.Combine(web, "build.txt"), build, new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(appDir, "next", "applied.json"), json.Serialize(new Dictionary<string, object> { { "build", build }, { "from", from }, { "at", DateTime.Now.ToString("s") }, { "shown", false }, { "inPlace", true } }), new UTF8Encoding(false));
            runningBuild = build;
            Log("update: build " + build + " applied in place (page only, from " + from + "); the page reloads, no restart");
            Post(new Dictionary<string, object> { { "event", "reloadForUpdate" } });   // the page saves its state, then reloads itself
            return new Dictionary<string, object> { { "inPlace", true }, { "build", build } };
        }
        static void CopyDir(string from, string to)
        {
            Directory.CreateDirectory(to);
            foreach (string f in Directory.GetFiles(from)) File.Copy(f, Path.Combine(to, Path.GetFileName(f)), true);
            foreach (string d in Directory.GetDirectories(from)) CopyDir(d, Path.Combine(to, Path.GetFileName(d)));
        }

        // "Restart" on the update chip: the apply script waits for this window to close, applies the staged build and starts Squall again.
        // The window closes through its normal path (the page saves its state first).
        object UpdateRestart()
        {
            if (opt.SelfTest) throw new InvalidOperationException("not in the self-test");
            if (WebOnlyUpdate()) return ApplyWebOnly();
            string script = UpdateScript();
            if (script == null) throw new FileNotFoundException("apply-update.ps1 isn't there (looked in tools\\ and next\\tools\\), so nothing was changed.");
            if (!File.Exists(Path.Combine(appDir, "next", "build", "Squall.exe"))) throw new FileNotFoundException("next\\build\\Squall.exe isn't there, so nothing was changed.");
            // the window state comes back the same way: the script starts Squall in the state it's in now
            string state = WindowState == FormWindowState.Maximized ? "Maximized" : WindowState == FormWindowState.Minimized ? "Minimized" : "Normal";
            var psi = new ProcessStartInfo("powershell.exe", "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File " + Quote(script) + " -Root " + Quote(appDir) + " -ProcessId " + Process.GetCurrentProcess().Id + " -OldBuild " + RunningBuild + " -WindowState " + state) { UseShellExecute = false, CreateNoWindow = true };
            Process.Start(psi);
            Log("update: restart from build " + RunningBuild + "; the apply script takes over when this window closes");
            BeginInvoke(new Action(() => Close()));   // the normal close: the page saves its state first, then the window closes
            return true;
        }
        // self-test only: the apply script's plan as a dry run in a temp folder laid out like the Squall folder (nothing is copied or started)
        object UpdatePlanDryRun()
        {
            string root = Path.Combine(Path.GetTempPath(), "squall-update-plan-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            foreach (string d in new[] { "next\\build", "next\\build\\web", "next\\web", "next\\src", "web", "src" }) Directory.CreateDirectory(Path.Combine(root, d));
            foreach (string f in new[] { "next\\build\\Squall.exe", "next\\build\\one-exe.txt", "next\\build\\Microsoft.Web.WebView2.Core.dll", "next\\build\\team.json","next\\build\\web\\app.js", "next\\web\\app.js", "next\\src\\App.cs", "Squall.exe", "Microsoft.Web.WebView2.Core.dll", "team.json", "web\\app.js", "src\\App.cs" })
                File.WriteAllText(Path.Combine(root, f), "dry run");
            string script = UpdateScript();
            if (script == null) throw new FileNotFoundException("apply-update.ps1 not found");
            var psi = new ProcessStartInfo("powershell.exe", "-NoProfile -ExecutionPolicy Bypass -File " + Quote(script) + " -Root " + Quote(root) + " -OldBuild 2026.10.17.0001 -DryRun") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8 };
            var p = Process.Start(psi);
            string text = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
            p.WaitForExit(60000);
            var lines = new List<object>();
            foreach (string l in text.Split('\n')) if (l.Trim().Length > 0) lines.Add(l.Trim());
            return new Dictionary<string, object> { { "root", root }, { "lines", lines }, { "exit", p.HasExited ? p.ExitCode : -1 } };
        }

        void Emit(string kind, AgentRun run, string line)
        {
            var d = new Dictionary<string, object> { { "event", kind }, { "agent", run.Agent }, { "runId", run.RunId }, { "line", line } };
            try { BeginInvoke(new Action(() => Post(d))); } catch { }
        }

        void EmitExit(AgentRun run, int code)
        {
            lock (run.InLock) { if (run.Exited) return; run.Exited = true; }
            lock (runsLock) { AgentRun cur; if (runs.TryGetValue(run.Agent, out cur) && cur == run) runs.Remove(run.Agent); }
            List<string> left;
            lock (run.InLock) { left = run.Pending.Keys.ToList(); run.Pending.Clear(); foreach (var tm in run.Timers.Values) tm.Dispose(); run.Timers.Clear(); run.StdinOpen = false; }
            foreach (string rid in left) { string id = rid; try { BeginInvoke(new Action(() => Post(new Dictionary<string, object> { { "event", "approveDone" }, { "requestId", id }, { "outcome", "gone" } }))); } catch { } }
            var d = new Dictionary<string, object> { { "event", "exit" }, { "agent", run.Agent }, { "runId", run.RunId }, { "code", code }, { "stopped", run.Stopped } };
            Log("exit " + run.RunId + " " + run.Agent + " code " + code + (run.Stopped ? " (stopped)" : ""));
            try { BeginInvoke(new Action(() => Post(d))); } catch { }
        }

        // ---------- agents ----------
        // "Open in Claude app" on a bot's menu: claude --desktop --resume <id> from the bot's folder, in a console of its own (with redirected
        // output it refuses), so the bot's conversation shows in the Claude desktop app
        void OpenInApp(string name, string session)
        {
            var ag = FindAgent(name);
            if (ag == null) throw new ArgumentException("Unknown bot: " + name);
            if (!System.Text.RegularExpressions.Regex.IsMatch(session ?? "", "^[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}$")) throw new ArgumentException("That isn't a session id.");
            if (opt.SelfTest) { Log("open in app (self-test, not started): " + name + " " + session); return; }
            Process.Start(new ProcessStartInfo("cmd.exe", "/c \"" + Quote(claudePath) + " --desktop --resume " + session + "\"")
                { WorkingDirectory = BotFolder(ag), UseShellExecute = true, WindowStyle = ProcessWindowStyle.Minimized });
            Log("open in app: " + name + " " + session);
        }

        Dictionary<string, object> FindAgent(string name)
        {
            var list = team.ContainsKey("agents") ? team["agents"] as System.Collections.ArrayList : null;
            if (list == null) return null;
            foreach (object o in list)
            {
                var ag = o as Dictionary<string, object>;
                if (ag != null && string.Equals(Str(ag, "name"), name, StringComparison.OrdinalIgnoreCase)) return ag;
            }
            return null;
        }

        static string Safe(string name)
        {
            var sb = new StringBuilder();
            foreach (char c in name) sb.Append(char.IsLetterOrDigit(c) || c == '-' || c == '_' ? c : '_');
            return sb.Length > 0 ? sb.ToString() : "agent";
        }

        // Where a bot works: Storm's Projects folder, so every bot sees all his projects (Storm, 18 Oct: "Change all these to the projects folder
        // NOW AND WHY WOULD YOU LIMIT THEM TO A FOLDER WITH NOTHING IN IT. YOU EVEN LIMITED THE CHIEF WHEN IT SHOULD BE ABOVE YOU").
        // A bot's own "folder" in team.json can point somewhere else; the self-test keeps each bot in its workspace folder
        string BotFolder(Dictionary<string, object> agent)
        {
            string own = Str(agent, "folder").Trim();
            if (own.Length > 0 && Directory.Exists(own)) return own;
            if (opt.SelfTest) return Path.Combine(workDir, Safe(Str(agent, "name")));
            string projects = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Projects");
            return Directory.Exists(projects) ? projects : Path.Combine(workDir, Safe(Str(agent, "name")));
        }
        // Claude Code keeps a conversation under its folder (~/.claude/projects/<the folder with every non-letter as ->). A conversation from
        // the bot's old folder can't be resumed in the new one, so the bot starts a new one there (its memory is in EVO, its chats in Squall)
        string ResumableId(string sessionId, string cwd, string agentName)
        {
            if (string.IsNullOrEmpty(sessionId) || opt.Mock) return sessionId;
            try
            {
                string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude", "projects");
                if (File.Exists(Path.Combine(root, ProjectSlug(cwd), sessionId + ".jsonl"))) return sessionId;
            }
            catch (Exception ex) { Log(agentName + ": couldn't check its conversation: " + ex.Message); return sessionId; }
            Log(agentName + ": starts a new conversation in " + cwd + " (its last one was in another folder)");
            return "";
        }
        // Claude Code's folder name for a working folder's conversations: every character that isn't a letter or digit becomes "-"
        // ("C:\" is C--, "C:\Users\CadenceH\Documents\Projects" is C--Users-CadenceH-Documents-Projects); a trailing "\" counts only on a drive root
        public static string ProjectSlug(string dir)
        {
            string full = Path.GetFullPath(dir);
            if (full.Length > 3) full = full.TrimEnd('\\');
            return System.Text.RegularExpressions.Regex.Replace(full, "[^A-Za-z0-9]", "-");
        }
        string StartRun(string agentName, string prompt, string sessionId, bool warm, int warmSecs = 90, string cwd = "", bool spare = false, string model = "")
        {
            var agent = FindAgent(agentName);
            if (agent == null) throw new ArgumentException("Unknown agent: " + agentName);
            return StartRunFor(agent, prompt, sessionId, opt.Mock, warm, warmSecs, cwd, spare, model);
        }
        // cwdOverride: the folder of the bot's real Claude app session (Storm, 20 Oct: "No relay"). Squall then runs that very session itself,
        // and Claude Code finds its conversation only from the folder it was started in
        string StartRunFor(Dictionary<string, object> agent, string prompt, string sessionId, bool mock, bool warm = false, int warmSecs = 90, string cwdOverride = "", bool spare = false, string modelPick = "")
        {
            if (string.IsNullOrWhiteSpace(prompt)) throw new ArgumentException("Empty prompt");
            string agentName = Str(agent, "name");
            StopAgent(agentName);
            string runId = "r" + Interlocked.Increment(ref runSeq) + "-" + DateTime.Now.ToString("HHmmss");
            Directory.CreateDirectory(Path.Combine(workDir, Safe(agentName)));   // the bot's own notes folder stays
            string cwd = !string.IsNullOrEmpty(cwdOverride) && Directory.Exists(cwdOverride) ? cwdOverride : BotFolder(agent);
            sessionId = ResumableId(sessionId, cwd, agentName);
            var run = new AgentRun { Agent = agentName, RunId = runId };
            lock (runsLock) runs[agentName] = run;
            if (mock)
            {
                ThreadPool.QueueUserWorkItem(_ => { try { MockRun(run, agent, prompt); } catch (Exception ex) { Log("mock: " + ex); EmitExit(run, 1); } });
                return runId;
            }
            if (!File.Exists(claudePath)) { lock (runsLock) runs.Remove(agentName); throw new FileNotFoundException("Claude Code isn't installed at " + claudePath); }
            string userLine = json.Serialize(new Dictionary<string, object> { { "type", "user" }, { "message", new Dictionary<string, object> { { "role", "user" }, { "content", prompt } } } });
            run.KeepWarm = warm;
            run.WarmMs = Math.Max(10, Math.Min(600, warmSecs)) * 1000;
            WarmProc w = null;
            lock (warmLock)
            {
                if (warmProcs.TryGetValue(agentName, out w)) { warmProcs.Remove(agentName); if (w.Timer != null) w.Timer.Dispose(); }
                bool fits = w != null && warm && !w.Proc.HasExited && w.SessionId.Length > 0 && w.SessionId == (sessionId ?? "");
                if (w != null && !fits) { CloseWarmInput(w); w = null; }   // a different chat or session: that process ends, this run starts its own
            }
            if (w != null)
            {
                // a voice call's next turn or a follow-up goes straight into the bot's running process: no new process, no session to load
                run.Proc = w.Proc; run.Holder = w.Holder;
                lock (run.InLock) run.StdinOpen = true;
                w.Holder.Run = run;
                WriteInput(run, userLine);
                Log("run " + runId + " " + agentName + " pid " + w.Proc.Id + " (warm: its process was kept ready)");
                return runId;
            }
            if (spare && string.IsNullOrEmpty(sessionId) && string.IsNullOrEmpty(cwdOverride))
            {
                Process sp = null, stale = null; RunHolder sh = null;
                string want = SpareArgs(agent) + "|" + cwd;
                lock (spareLock)
                {
                    if (spareProc != null && !spareProc.HasExited && spareKey == want && (DateTime.Now - spareSince).TotalMinutes < 60) { sp = spareProc; sh = spareHolder; }
                    else stale = spareProc;
                    spareProc = null; spareHolder = null; spareKey = "";
                }
                if (stale != null) { try { if (!stale.HasExited) stale.Kill(); } catch { } }
                ThreadPool.QueueUserWorkItem(_ => { Thread.Sleep(sp != null ? 2500 : 8000); StartSpare(); });   // the next new teammate gets one too
                if (sp != null)
                {
                    try { sp.PriorityClass = ProcessPriorityClass.Normal; } catch { }
                    run.Proc = sp; run.Holder = sh; sh.Run = run;
                    lock (run.InLock) run.StdinOpen = true;
                    WriteInput(run, userLine);
                    Log("run " + runId + " " + agentName + " pid " + sp.Id + " (the spare: Claude was already loaded)");
                    return runId;
                }
            }
            var p = NewClaudeProcess(BuildArgsFor(agent, sessionId, modelPick), cwd);
            var holder = new RunHolder { Run = run };
            run.Holder = holder;
            AttachOutput(p, holder);
            p.Start();
            run.Proc = p;
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();
            lock (run.InLock) run.StdinOpen = true;   // stream-json input for every bot: Squall answers permission prompts on it, and a call's turns reuse it
            WriteInput(run, userLine);
            StartWaiter(p, holder);
            Log("run " + runId + " " + agentName + " pid " + p.Id + (string.IsNullOrEmpty(sessionId) ? " (new session)" : " (resume " + sessionId + ")"));
            return runId;
        }

        Process NewClaudeProcess(string args, string cwd)
        {
            var psi = new ProcessStartInfo(claudePath, args);
            psi.WorkingDirectory = cwd;
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardInput = true;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            psi.StandardOutputEncoding = Encoding.UTF8;
            psi.StandardErrorEncoding = Encoding.UTF8;
            string forced = ForcedModel();
            if (forced.Length > 0) psi.EnvironmentVariables["ANTHROPIC_MODEL"] = forced;
            // Storm (19 Oct): the bots' own subagents and workflow agents always run on Haiku, whatever the bot itself runs on.
            // CLAUDE_CODE_SUBAGENT_MODEL alone is only a default; _FORCE=1 makes it override everything.
            psi.EnvironmentVariables["CLAUDE_CODE_SUBAGENT_MODEL"] = SubagentModel;
            psi.EnvironmentVariables["CLAUDE_CODE_SUBAGENT_MODEL_FORCE"] = "1";
            return new Process { StartInfo = psi };
        }
        void AttachOutput(Process p, RunHolder holder)
        {
            p.OutputDataReceived += (s, e) =>
            {
                var cur = holder.Run;
                if (e.Data == null || cur == null || cur.Stopped) return;   // a spare has no run until a new teammate takes it
                if (e.Data.IndexOf("\"control_request\"", StringComparison.Ordinal) >= 0 && OnControlRequest(cur, e.Data)) return;
                Emit("line", cur, e.Data);
                // the turn is over: Claude waits for more input until it closes, then exits. The result line doesn't start with its type
                // (it begins {"duration_api_ms":…), so look for the key anywhere and confirm it at the top level
                if (e.Data.IndexOf("\"type\":\"result\"", StringComparison.Ordinal) >= 0 && TopType(e.Data) == "result")
                {
                    if (cur.KeepWarm) KeepWarm(cur, p, holder, e.Data);
                    else CloseInput(cur);
                }
            };
            p.ErrorDataReceived += (s, e) => { var cur = holder.Run; if (e.Data != null && cur != null) Emit("err", cur, e.Data); };
        }
        void StartWaiter(Process p, RunHolder holder)
        {
            var waiter = new Thread(() =>
            {
                int code = -1;
                try { p.WaitForExit(); code = p.ExitCode; } catch { }
                var r = holder.Run;
                if (r != null) lock (warmLock) { WarmProc wp; if (warmProcs.TryGetValue(r.Agent, out wp) && wp.Proc == p) { warmProcs.Remove(r.Agent); if (wp.Timer != null) wp.Timer.Dispose(); } }
                lock (spareLock) if (spareProc == p) { spareProc = null; spareHolder = null; spareKey = ""; }
                if (r != null) EmitExit(r, code);   // a warm process's last run already had its exit; EmitExit skips it then
                else Log("spare: pid exited with " + code + " before a new teammate took it");
                try { p.Dispose(); } catch { }
            }) { IsBackground = true };
            waiter.Start();
        }

        // Storm, 26 Oct: "make it instant". One spare Claude process waits, already started and loaded, for the next new teammate. It gets no
        // input until then, so it makes no API call and uses nothing from the plan. A new bot's greeting (the page's run with "spare") goes
        // into it, so Claude's start-up is already done; then another spare starts. It carries a short neutral system prompt instead of the
        // bot's own (the greeting prompt names the bot, its role and brief); the bot's next runs resume that conversation with its full prompt.
        Process spareProc; RunHolder spareHolder; string spareKey = ""; DateTime spareSince = DateTime.Now;
        readonly object spareLock = new object();
        const string SparePrompt = "You are a brand-new teammate on Storm's team in Squall, his app for running a team of Claude bots. Your first message tells you your name, role and brief.";
        // a new teammate's settings, as BuildArgs would give a bot with no model, tools or folder of its own (the key that says the spare fits)
        string SpareArgs(Dictionary<string, object> agent)
        {
            var a = new List<string> { "-p", "--output-format", "stream-json", "--verbose", "--include-partial-messages", "--append-system-prompt", SparePrompt };
            string model = ForcedModel();
            if (model.Length == 0) model = Str(agent, "model");
            if (string.IsNullOrEmpty(model)) model = Str(team, "model");
            if (string.IsNullOrEmpty(model)) model = DefaultModel(agent);
            if (!string.IsNullOrEmpty(model)) { a.Add("--model"); a.Add(model); }
            var dirs = new List<string> { Path.Combine(workDir, "shared") };
            if (Directory.Exists(memoryDir)) dirs.Add(memoryDir);
            a.Add("--add-dir"); a.AddRange(dirs);
            if (Strings(agent, "allowedTools").Count > 0 || Strings(agent, "disallowedTools").Count > 0 || Bypass(agent) || Str(agent, "folder").Trim().Length > 0) a.Add("--squall-no-spare");   // never matches: that bot starts its own
            a.Add("--input-format"); a.Add("stream-json");
            if (AsksStorm(agent)) { a.Add("--permission-prompt-tool"); a.Add("stdio"); }
            a.Add("--strict-mcp-config");
            return string.Join(" ", a.Select(Quote));
        }
        void StartSpare()
        {
            if (opt.Mock || opt.SelfTest || shuttingDown || !File.Exists(claudePath)) return;
            lock (spareLock) { if (spareProc != null && !spareProc.HasExited) return; }
            try
            {
                var ag = new Dictionary<string, object> { { "name", "Newbot" } };
                string args = SpareArgs(ag), cwd = BotFolder(ag);
                if (args.Contains("--squall-no-spare")) return;
                Directory.CreateDirectory(cwd);
                var holder = new RunHolder();
                var p = NewClaudeProcess(args, cwd);
                AttachOutput(p, holder);
                p.Start(); p.BeginOutputReadLine(); p.BeginErrorReadLine();
                try { p.PriorityClass = ProcessPriorityClass.BelowNormal; } catch { }
                bool keep;
                lock (spareLock) { keep = spareProc == null && !shuttingDown; if (keep) { spareProc = p; spareHolder = holder; spareKey = args + "|" + cwd; spareSince = DateTime.Now; } }
                if (!keep) { try { p.Kill(); } catch { } return; }
                StartWaiter(p, holder);
                Log("spare: pid " + p.Id + " is loaded and idle for the next new teammate (no input, no API call)");
            }
            catch (Exception ex) { Log("spare: couldn't start: " + ex.Message); }
        }
        void KillSpare()
        {
            Process p; lock (spareLock) { p = spareProc; spareProc = null; spareHolder = null; spareKey = ""; }
            if (p != null) { try { if (!p.HasExited) p.Kill(); } catch { } }
        }

        // team.json "forceModel": the model every agent run must use, whatever an agent's own "model" says.
        // the model every agent run uses: the one picked in Tempest's model chip, else team.json's forceModel
        string modelOverride = "";
        string ForcedModel() { return modelOverride.Length > 0 ? modelOverride : Str(team, "forceModel").Trim(); }
        // with no model set anywhere (Storm, 2 Dec: "All squall bots should always run Haiku"): every bot, chief or not, runs on Haiku 5.5 (on 19 Oct it was a chief on Opus 5.5, the other bots on Sonnet 5.5, their subagents on Haiku)
        const string SubagentModel = "claude-haiku-5-5";
        string DefaultModel(Dictionary<string, object> agent) { return SubagentModel; }

        void SetModel(string model)
        {
            model = (model ?? "").Trim();
            bool valid = model.Length == 0 || (model.StartsWith("claude-", StringComparison.Ordinal) && model.Length < 60 && model.All(ch => char.IsLetterOrDigit(ch) || ch == '-' || ch == '.'));
            if (!valid) throw new ArgumentException("Unknown model: " + model);
            modelOverride = model;
            CloseAllWarm();
            Log("model for agents: " + (model.Length > 0 ? model : "team default"));
        }

        // what every teammate is told about the team tools (Squall carries out the actions; deleting waits for Storm's OK)
        const string ToolsNote = "Squall tools: when Storm asks you to change the team, end your reply with a ```squall block holding {\"actions\":[...]}. " +
            "Actions: {\"do\":\"create_bot\",\"name\":\"Scout\",\"role\":\"Research\",\"prompt\":\"what it focuses on\"} adds a teammate; {\"do\":\"rename_bot\",\"from\":\"Fox\",\"to\":\"Kit\"}; " +
            "{\"do\":\"delete_bot\",\"name\":\"Fox\"} (Squall asks Storm first); {\"do\":\"add_routine\",\"name\":\"Morning check\",\"bot\":\"Chip\",\"time\":\"09:00\",\"days\":\"daily\",\"prompt\":\"what to do\"} " +
            "(days: daily, weekdays or weekends; at that time the bot gets the prompt, while Squall is open); {\"do\":\"remove_routine\",\"name\":\"Morning check\"} (Squall asks Storm first); " +
            "The team's To do list (Storm sees it in Squall's right pane, and each message shows you its open items with their ids): {\"do\":\"todo_add\",\"text\":\"what needs doing\"} adds one (add \"start\":true when you begin it now); " +
            "{\"do\":\"todo_doing\",\"id\":\"t...\"} marks the one you're working on; {\"do\":\"todo_done\",\"id\":\"t...\"} closes it when it's finished. Keep it current: add Storm's requests you won't finish in one reply, and close what you finish. " +
            "To message a teammate's live Claude session (like Laptop, when its session is running): {\"do\":\"message_session\",\"to\":\"Laptop\",\"text\":\"what you need\"}; its answer comes back to you as a new message. " +
            "More tools: {\"do\":\"show_path\",\"path\":\"C:\\\\Users\\\\...\"} opens a file or folder in Explorer for Storm; {\"do\":\"screenshot\"} takes a photo of his screen and {\"do\":\"clipboard_read\"} reads his clipboard (each asks him on a card first, and the result comes back to you as your next message); {\"do\":\"clipboard_write\",\"text\":\"...\"} puts text on his clipboard (asks first). Web search and reading web pages are among your normal tools. " +
            "Names are letters and digits, 2 to 20 characters. Only create, rename or delete teammates, or remove routines, when Storm asks. " +
            "You may add a routine on your own when a recurring job would really help Storm (a daily check on something you work on, a weekly tidy-up): say in your reply that you added it, and keep it to a few that matter (Squall allows 4 per bot).";

        // A bot's system prompt: its role, the team rules, the shared EVO memory (read-only, or write when team.json says "vault":"write"), the team tools
        string SystemPrompt(Dictionary<string, object> agent)
        {
            // Storm's own words for this bot (team.json "customPrompt", written in the bot editor, 30 Nov) come FIRST, before Squall's own brief for it ("prompt", which every bot already had)
            string custom = (Str(agent, "customPrompt") ?? "").Trim();
            string sys = (custom.Length > 0 ? custom + "\n\n" : "") + Str(agent, "prompt");
            string rules = Str(team, "rules");
            if (!string.IsNullOrEmpty(rules)) sys += "\n\n" + rules;
            if (Directory.Exists(memoryDir))
            {
                sys += "\n\nShared memory: the team's EVO vault is at " + memoryDir + ". Read its \"Claude Memory.md\" before you start: it has Storm's rules and what the team knows. EVO is Storm's Obsidian vault: when he says Obsidian, he means EVO. ";
                if (Str(agent, "vault") == "write")
                    sys += "You may add and update notes in the vault, following Skills/evo-note-style.md. Never delete, move or rename files. End each reply with the notes you changed (their paths): Laptop-Claude commits them, and you can't run git. " +
                           "Diagrams and animations work in the vault (Storm: \"Make it possible for bots to create diagrams and animations inside of Obsidian\"): a ```mermaid code block in a note draws as a diagram (flowchart, sequence, timeline, mindmap); a board goes in Diagrams/ as an Obsidian Canvas file (.canvas, JSON with nodes and edges); an animation goes in Diagrams/ as an animated SVG (SMIL <animate> or CSS @keyframes inside the SVG, no scripts, under 200 KB) and shows in a note with ![[name.svg]].";
                else
                    sys += "Don't edit files in the vault; if something should be remembered, say so in your reply.";
            }
            sys += "\n\n" + ToolsNote;
            sys += "\n\nQuestions for Storm: when you need him to choose, end your reply with a ```squall-ask block holding JSON, for example {\"questions\":[{\"question\":\"Which one?\",\"header\":\"Short label\",\"multiSelect\":false,\"options\":[{\"label\":\"First choice (Recommended)\",\"description\":\"what it means\"},{\"label\":\"Second choice\",\"description\":\"...\"}]}]}. " +
                   "Up to 4 questions, 2 to 4 options each, your recommended option first. Squall shows it as a card he clicks, and his picks come back as your next message.";
            sys += "\n\nSquall's update log (what changed in each build, newest first) is at " + UpdateLogPath + ": read it when you need to know what Squall can do now.";
            return sys;
        }

        // a bot's long system prompt, written to workspace\_prompts\<Name>.txt for --append-system-prompt-file
        string PromptFile(Dictionary<string, object> agent, string sys)
        {
            string dir = Path.Combine(workDir, "_prompts");
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, Safe(Str(agent, "name")) + ".txt");
            File.WriteAllText(path, sys, new UTF8Encoding(false));
            return path;
        }

        string BuildArgs(Dictionary<string, object> agent, string sessionId) { return BuildArgsFor(agent, sessionId, ""); }
        // a model id Squall may pass on the command line (the same rule SetModel applies)
        static bool ModelIdOk(string m) { return !string.IsNullOrEmpty(m) && m.StartsWith("claude-", StringComparison.Ordinal) && m.Length < 60 && m.All(ch => char.IsLetterOrDigit(ch) || ch == '-' || ch == '.'); }
        // modelPick: the model Storm picked for this run, from the model menu of a live session (Squall runs that session itself, so it is Squall
        // that switches its model); anything that is not a model id is ignored and the usual order applies
        string BuildArgsFor(Dictionary<string, object> agent, string sessionId, string modelPick)
        {
            var a = new List<string> { "-p", "--output-format", "stream-json", "--verbose", "--include-partial-messages" };
            // a long bot prompt goes in a file: Windows refuses a command line over 32,767 characters, and the prompt is most of it
            string sys = SystemPrompt(agent);
            if (sys.Length <= 8000) { a.Add("--append-system-prompt"); a.Add(sys); }
            else { a.Add("--append-system-prompt-file"); a.Add(PromptFile(agent, sys)); }
            // no turn limit (Storm, 19 Oct: "Remove any turn limit"): a bot runs until its work is done; team.json's maxTurns is ignored
            string model = ModelIdOk(modelPick) ? modelPick : ForcedModel();
            if (model.Length == 0) model = Str(agent, "model");
            if (string.IsNullOrEmpty(model)) model = Str(team, "model");
            if (string.IsNullOrEmpty(model)) model = DefaultModel(agent);
            if (!string.IsNullOrEmpty(model)) { a.Add("--model"); a.Add(model); }
            var dirs = new List<string> { Path.Combine(workDir, "shared"), Path.Combine(workDir, Safe(Str(agent, "name"))) };   // the team's shared folder and the bot's own notes
            if (Directory.Exists(memoryDir)) dirs.Add(memoryDir);   // every teammate reads the team's memory (Storm: "Make Claude memory connected to everything")
            a.Add("--add-dir"); a.AddRange(dirs);
            var allowed = Strings(agent, "allowedTools");
            if (allowed.Count > 0) { a.Add("--allowedTools"); a.AddRange(allowed); }
            var denied = Strings(agent, "disallowedTools");
            bool bypass = Bypass(agent);
            if (bypass || Approvals()) denied = denied.Where(x => x != "Bash").ToList();   // a bot may ask to run a command (Storm OKs each one), or runs it in bypass mode
            if (denied.Count > 0) { a.Add("--disallowedTools"); a.AddRange(denied); }
            if (bypass) { a.Add("--permission-mode"); a.Add("bypassPermissions"); }   // Storm's pick for this bot (Storm: "Can you set Obsidian to bypass permissions mode?")
            a.Add("--input-format"); a.Add("stream-json");   // every bot: permission prompts come back on it, and a call's turns can reuse the process
            if (AsksStorm(agent)) { a.Add("--permission-prompt-tool"); a.Add("stdio"); }
            a.Add("--strict-mcp-config");   // Storm's claude.ai connectors (Gmail, Drive, Figma…) stay out of the bots, and their tool list stays short
            if (!string.IsNullOrEmpty(sessionId)) { a.Add("--resume"); a.Add(sessionId); }
            return string.Join(" ", a.Select(Quote));
        }

        // ---------- approvals (Storm's must-have: "Approve or deny risky actions from the app") ----------
        // With stream-json input and --permission-prompt-tool stdio, Claude asks the host before a tool the bot can't use on its own.
        // Squall shows Storm a card (Allow once, Always allow, Deny) in the bot's chat and answers with his pick; no answer in 10 minutes is a no.
        bool Approvals() { object v; return !team.TryGetValue("approvals", out v) || !(v is bool) || (bool)v; }
        // a bot in bypass mode ("permissionMode": "bypassPermissions" in team.json) runs every tool without asking; the others ask Storm when approvals are on
        static bool Bypass(Dictionary<string, object> agent) { return Str(agent, "permissionMode") == "bypassPermissions"; }
        bool AsksStorm(Dictionary<string, object> agent) { return Approvals() && !Bypass(agent); }
        string TopType(string line) { try { var d = json.Deserialize<Dictionary<string, object>>(line); return d == null ? "" : Str(d, "type"); } catch { return ""; } }
        void WriteInput(AgentRun run, string line)
        {
            lock (run.InLock)
            {
                if (!run.StdinOpen || run.Proc == null) return;
                try { byte[] b = new UTF8Encoding(false).GetBytes(line + "\n"); run.Proc.StandardInput.BaseStream.Write(b, 0, b.Length); run.Proc.StandardInput.BaseStream.Flush(); }
                catch (Exception ex) { Log("stdin " + run.RunId + ": " + ex.Message); }
            }
        }
        void CloseInput(AgentRun run)
        {
            lock (run.InLock) { if (!run.StdinOpen) return; run.StdinOpen = false; try { run.Proc.StandardInput.Close(); } catch { } }
        }
        // the "always allow" rule Claude suggests for this request (it's saved in that bot's own folder), or null
        static Dictionary<string, object> AlwaysRule(Dictionary<string, object> req)
        {
            object v;
            if (req == null || !req.TryGetValue("permission_suggestions", out v) || !(v is System.Collections.IEnumerable)) return null;
            foreach (object o in (System.Collections.IEnumerable)v)
            {
                var s = o as Dictionary<string, object>;
                if (s != null && Str(s, "type") == "addRules" && Str(s, "behavior") == "allow") return s;
            }
            return null;
        }
        bool OnControlRequest(AgentRun run, string line)
        {
            Dictionary<string, object> o;
            try { o = json.Deserialize<Dictionary<string, object>>(line); } catch { return false; }
            if (o == null || Str(o, "type") != "control_request") return false;
            string rid = Str(o, "request_id");
            var req = o.ContainsKey("request") ? o["request"] as Dictionary<string, object> : null;
            if (req == null || Str(req, "subtype") != "can_use_tool")
            {
                WriteInput(run, json.Serialize(new Dictionary<string, object> { { "type", "control_response" }, { "response", new Dictionary<string, object> { { "subtype", "error" }, { "request_id", rid }, { "error", "Squall doesn't handle " + (req == null ? "that request" : Str(req, "subtype")) } } } }));
                return true;
            }
            lock (run.InLock)
            {
                run.Pending[rid] = req;
                run.Timers[rid] = new System.Threading.Timer(_ => AnswerApproval(run.RunId, rid, "timeout"), null, 10 * 60000, Timeout.Infinite);
            }
            Log("approve? " + run.Agent + " " + Str(req, "tool_name") + ": " + Clip(Str(req, "description"), 160));
            var ev = new Dictionary<string, object> { { "event", "approve" }, { "runId", run.RunId }, { "agent", run.Agent }, { "requestId", rid }, { "tool", Str(req, "tool_name") },
                { "display", Str(req, "display_name") }, { "description", Str(req, "description") }, { "input", req.ContainsKey("input") ? req["input"] : null }, { "canAlways", AlwaysRule(req) != null } };
            try { BeginInvoke(new Action(() => Post(ev))); } catch { }
            return true;
        }
        object AnswerApproval(string runId, string rid, string decision)
        {
            AgentRun run;
            lock (runsLock) run = runs.Values.FirstOrDefault(x => x.RunId == runId);
            if (run == null) return new Dictionary<string, object> { { "ok", false } };
            Dictionary<string, object> req;
            lock (run.InLock)
            {
                if (!run.Pending.TryGetValue(rid, out req)) return new Dictionary<string, object> { { "ok", false } };
                run.Pending.Remove(rid);
                System.Threading.Timer tm;
                if (run.Timers.TryGetValue(rid, out tm)) { tm.Dispose(); run.Timers.Remove(rid); }
            }
            var resp = new Dictionary<string, object>();
            if (decision == "once" || decision == "always")
            {
                resp["behavior"] = "allow";
                resp["updatedInput"] = req.ContainsKey("input") && req["input"] != null ? req["input"] : new Dictionary<string, object>();
                var rule = decision == "always" ? AlwaysRule(req) : null;
                if (rule != null) resp["updatedPermissions"] = new List<object> { rule };
            }
            else
            {
                resp["behavior"] = "deny";
                resp["message"] = decision == "timeout" ? "Storm didn't answer in Squall within 10 minutes, so this isn't allowed. Carry on without it, or ask him in your reply."
                                                        : "Storm said no in Squall. Carry on without it, or say in your reply why you need it.";
            }
            string sent = json.Serialize(new Dictionary<string, object> { { "type", "control_response" }, { "response", new Dictionary<string, object> { { "subtype", "success" }, { "request_id", rid }, { "response", resp } } } });
            if (run.Proc != null) WriteInput(run, sent);
            else { run.MockDecision = decision; run.MockAnswered.Set(); }
            Log("approve " + run.Agent + " " + Str(req, "tool_name") + ": " + decision);
            if (decision == "timeout") { try { BeginInvoke(new Action(() => Post(new Dictionary<string, object> { { "event", "approveDone" }, { "requestId", rid }, { "outcome", "timeout" } }))); } catch { } }
            return new Dictionary<string, object> { { "ok", true }, { "sent", sent } };
        }

        // ---------- warm runs: after a reply the bot's process can stay up (90 s in a voice call, 2.5 minutes for a follow-up in the chat
        // Storm has open), so the next turn skips starting Claude and loading the session. 2 at most, and none while a game runs ----------
        readonly object warmLock = new object();
        readonly Dictionary<string, WarmProc> warmProcs = new Dictionary<string, WarmProc>(StringComparer.OrdinalIgnoreCase);
        const int WarmMax = 2;
        void KeepWarm(AgentRun run, Process p, RunHolder holder, string resultLine)
        {
            if (GameRunning()) { Log("warm: " + run.Agent + "'s process ends now (a game is running)"); CloseInput(run); return; }
            string sid = "";
            try { var d = json.Deserialize<Dictionary<string, object>>(resultLine); sid = Str(d, "session_id"); } catch { }
            var w = new WarmProc { Proc = p, Holder = holder, SessionId = sid };
            var drop = new List<WarmProc>();
            lock (warmLock)
            {
                WarmProc old;
                if (warmProcs.TryGetValue(run.Agent, out old) && old.Proc != p) { if (old.Timer != null) old.Timer.Dispose(); drop.Add(old); }
                warmProcs[run.Agent] = w;
                while (warmProcs.Count > WarmMax)   // the bot that has waited longest lets go first
                {
                    var oldest = warmProcs.OrderBy(kv => kv.Value.Since).First();
                    warmProcs.Remove(oldest.Key);
                    if (oldest.Value.Timer != null) oldest.Value.Timer.Dispose();
                    drop.Add(oldest.Value);
                }
                w.Timer = new System.Threading.Timer(_ => { lock (warmLock) { WarmProc cur; if (warmProcs.TryGetValue(run.Agent, out cur) && cur == w) warmProcs.Remove(run.Agent); } CloseWarmInput(w); }, null, run.WarmMs, Timeout.Infinite);
            }
            foreach (var x in drop) CloseWarmInput(x);
            EmitExit(run, 0);   // the page's turn is done; the process waits for the next one
        }

        // A game on screen (Storm: nothing may slow a game): Roblox or a truck simulator running, or a fullscreen window without a title bar
        // in front that isn't Squall's. Then no bot waits in memory for a follow-up.
        // stay awake while working (Storm, 19 Oct): while a work timer runs or a bot is mid-task, Squall asks Windows not to idle-sleep, the way
        // a video player does. It changes no setting, ends when Squall closes, and a closed lid on battery still sleeps (that's the lid's own setting)
        [DllImport("kernel32.dll")] static extern uint SetThreadExecutionState(uint flags);
        const uint EsContinuous = 0x80000000, EsSystemRequired = 0x00000001;
        bool awake;
        object KeepAwake(bool on)
        {
            if (opt.SelfTest) { awake = on; return on; }
            if (on != awake) { SetThreadExecutionState(on ? EsContinuous | EsSystemRequired : EsContinuous); awake = on; Log("keep awake: " + (on ? "on (a bot is working)" : "off")); }
            return awake;
        }
        // the Vault button opens Coreshell, Storm's notes app on the EVO vault (Storm, 19 Oct: "Put coreshell into the vault button");
        // a Coreshell that's already open comes to the front instead of a second one starting
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr hwnd, int cmd);
        object OpenCoreshell()
        {
            if (opt.SelfTest) return "selftest";
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Projects", "Coreshell"), exe = Path.Combine(dir, "Coreshell.exe");
            if (!File.Exists(exe)) throw new FileNotFoundException("Coreshell isn't built yet (" + exe + ").");
            foreach (var p in Process.GetProcessesByName("Coreshell"))
                if (p.MainWindowHandle != IntPtr.Zero) { ShowWindow(p.MainWindowHandle, 9); SetForegroundWindow(p.MainWindowHandle); return "focused"; }
            Process.Start(new ProcessStartInfo(exe) { WorkingDirectory = dir, UseShellExecute = true });
            return "started";
        }
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr hwnd, StringBuilder name, int max);
        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr hwnd, int index);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd, out WinRect rect);
        [StructLayout(LayoutKind.Sequential)] struct WinRect { public int Left, Top, Right, Bottom; }
        // The games whose running means "no update restarts Squall now, the warm speech server stays off": process names as Process.ProcessName gives them (no .exe), each
        // compared WHOLE and ignoring case (so "BeamNG.drive" does not match "BeamNG.drive.x64": both are listed). Storm, 4 Nov 2026, 16:20: Squall installed an update and restarted
        // while BeamNG was open, because only Roblox and the truck games were in this list (a maximized game window has a caption, so the full-screen test below misses it).
        // Names checked against the files on this PC: Steam\...\BeamNG.drive\Bin64\BeamNG.drive.x64.exe and BeamNG.drive.exe, No Man's Sky's Binaries\NMS.exe (the real name;
        // "NoMansSky" stays in case a build is named so), Geometry Dash\GeometryDash.exe, and Farside's runner\FarsideRunner.exe.
        internal static readonly string[] GameProcs = { "RobloxPlayerBeta", "eurotrucks2", "amtrucks", "BeamNG.drive.x64", "BeamNG.drive", "NMS", "NoMansSky", "GeometryDash", "FarsideRunner" };
        // is one of the running processes (their names) a game from the list? which: the list's own spelling of the first one found
        internal static bool GameInList(IEnumerable<string> processNames, out string which)
        {
            which = "";
            if (processNames == null) return false;
            var running = new HashSet<string>(processNames.Where(n => !string.IsNullOrEmpty(n)), StringComparer.OrdinalIgnoreCase);
            foreach (string g in GameProcs) if (running.Contains(g)) { which = g; return true; }
            return false;
        }
        static readonly int MyPid = Process.GetCurrentProcess().Id;
        bool GameRunning()
        {
            try
            {
                var all = Process.GetProcesses();                       // one look at the process list (not one per game)
                var names = new List<string>();
                foreach (var x in all) { try { names.Add(x.ProcessName); } catch (Exception) { } finally { x.Dispose(); } }
                string which;
                if (GameInList(names, out which)) return true;
                IntPtr fg = GetForegroundWindow();
                if (fg == IntPtr.Zero) return false;
                uint pid;
                GetWindowThreadProcessId(fg, out pid);
                if (pid == (uint)MyPid) return false;
                var cls = new StringBuilder(64);
                GetClassName(fg, cls, cls.Capacity);
                string c = cls.ToString();
                if (c == "Progman" || c == "WorkerW" || c.StartsWith("Shell_")) return false;   // the desktop and the taskbar cover the screen too
                const int GWL_STYLE = -16, WS_CAPTION = 0x00C00000;
                if ((GetWindowLong(fg, GWL_STYLE) & WS_CAPTION) == WS_CAPTION) return false;   // a normal or maximized window
                WinRect r;
                if (!GetWindowRect(fg, out r)) return false;
                var b = Screen.FromHandle(fg).Bounds;
                return r.Left <= b.Left && r.Top <= b.Top && r.Right >= b.Right && r.Bottom >= b.Bottom;
            }
            catch { return false; }
        }
        // ends a warm process: its input closes and Claude exits (straight on the process: the last turn's run already let go of its input)
        void CloseWarmInput(WarmProc w) { if (w == null) return; try { if (!w.Proc.HasExited) w.Proc.StandardInput.Close(); } catch { } }
        void CloseAllWarm()
        {
            if (warmLock == null || warmProcs == null) return;   // a form built without its fields (the team unit test) has none
            List<WarmProc> all;
            lock (warmLock) { all = warmProcs.Values.ToList(); warmProcs.Clear(); }
            foreach (var w in all) { if (w.Timer != null) w.Timer.Dispose(); CloseWarmInput(w); }
        }

        void StopAgent(string name)
        {
            AgentRun run;
            lock (runsLock) { if (!runs.TryGetValue(name ?? "", out run)) return; }
            run.Stopped = true;
            if (run.Proc != null) KillTree(run.Proc);
        }

        void StopAll()
        {
            List<AgentRun> all;
            lock (runsLock) all = runs.Values.ToList();
            foreach (var r in all) { r.Stopped = true; if (r.Proc != null) KillTree(r.Proc); }
        }

        void KillTree(Process p)
        {
            try
            {
                if (p.HasExited) return;
                var k = new ProcessStartInfo("taskkill.exe", "/PID " + p.Id + " /T /F") { UseShellExecute = false, CreateNoWindow = true };
                using (var kp = Process.Start(k)) kp.WaitForExit(5000);
            }
            catch (Exception ex) { Log("kill: " + ex.Message); try { p.Kill(); } catch { } }
        }

        // ---------- inbox: Squall -> a teammate's own Claude session (Storm, 30 Nov 2026: "THIS CLAUDE CODE SESSION NEEDS TO BE HOOKED UP TO SQUALL") ----------
        // Each message Storm types in a teammate's chat is written as a file in workspace\inbox\<Name>\. The teammate's own session runs
        // tools\squall-inbox-watch.ps1 as a Monitor, which turns every file into one event that wakes that very session: no helper session in
        // between and no second copy of the conversation. The watcher keeps a heartbeat file (.alive); its age tells Squall the session listens.
        string InboxDir(string agent) { return Path.Combine(workDir, "inbox", Safe(agent)); }
        bool InboxListening(string agent)
        {
            try { string hb = Path.Combine(InboxDir(agent), ".alive"); return File.Exists(hb) && (DateTime.UtcNow - File.GetLastWriteTimeUtc(hb)).TotalSeconds < 20; }
            catch { return false; }
        }
        // "from" is who wrote it: Storm for his own messages, Squall for the app's notes (To do nudges, work timer, away and back, team news)
        object InboxPut(string agent, string chat, string id, string text, string from)
        {
            if (FindAgent(agent) == null) throw new ArgumentException("Unknown agent: " + agent);
            if (string.IsNullOrWhiteSpace(text)) throw new ArgumentException("Empty message");
            string who = System.Text.RegularExpressions.Regex.Replace((from ?? "").Trim(), "[^A-Za-z0-9_.-]", "");
            if (who.Length == 0) who = "Storm";
            if (who.Length > 24) who = who.Substring(0, 24);
            string dir = InboxDir(agent);
            Directory.CreateDirectory(dir);
            string safeId = System.Text.RegularExpressions.Regex.Replace(id ?? "", "[^A-Za-z0-9_-]", "");
            if (safeId.Length == 0) safeId = Guid.NewGuid().ToString("N").Substring(0, 8);
            // one of the app's own notes is only good for the moment it is sent: nobody listening means it is dropped, not kept for a flood later
            if (!who.Equals("Storm", StringComparison.OrdinalIgnoreCase) && !InboxListening(agent))
            {
                Log("inbox: " + agent + " <- " + safeId + " from " + who + " dropped (nobody listens, and it is only a note)");
                return new Dictionary<string, object> { { "ok", true }, { "alive", false }, { "dropped", true } };
            }
            var m = new Dictionary<string, object> { { "id", safeId }, { "at", DateTime.UtcNow.ToString("o") }, { "from", who }, { "chat", chat ?? "" }, { "text", text } };
            string file = Path.Combine(dir, DateTime.UtcNow.Ticks + "-" + safeId + ".json"), tmp = file + ".tmp";
            File.WriteAllText(tmp, json.Serialize(m), new UTF8Encoding(false));
            // the watcher only looks at *.json, so it never reads a half-written file. The virus scanner can hold the new file for a moment
            // (the .json.tmp files left in the inbox, 30 Nov), so the rename is retried for up to 3 s
            for (int i = 0; ; i++)
            {
                try { File.Move(tmp, file); break; }
                catch (IOException) { if (i >= 30) throw; }
                catch (UnauthorizedAccessException) { if (i >= 30) throw; }
                Thread.Sleep(100);
            }
            bool alive = InboxListening(agent);
            Log("inbox: " + agent + " <- " + safeId + " from " + who + " (" + text.Length + " chars, listening: " + alive + ")");
            return new Dictionary<string, object> { { "ok", true }, { "alive", alive }, { "file", Path.GetFileName(file) } };
        }
        // Phase 1 (1 Dec, S2): where a note Squall put in an inbox has got to. queued = still in the inbox folder; delivered = the watcher moved it to done\;
        // dropped = the watcher set it aside as stale (.stale: it waited more than 10 MINUTES with nobody listening, notes of Squall's only);
        // failed = a file the watcher could not read (.bad); missing = in none of those (the page decides: delivered (not verified) or failed: file missing);
        // unknown = the name is not a usable file name. The file name is cleaned the way InboxPut cleans its id, and it must stay inside the agent's inbox.
        object InboxStatus(string agent, string file)
        {
            string name = System.Text.RegularExpressions.Regex.Replace(Path.GetFileName(file ?? ""), "[^A-Za-z0-9_.-]", "");
            string state = "unknown";
            if (name.Length > 0 && name.IndexOf("..", StringComparison.Ordinal) < 0)
            {
                try
                {
                    string dir = Path.GetFullPath(InboxDir(agent)), done = Path.Combine(dir, "done");
                    state = "missing";
                    if (File.Exists(Path.Combine(dir, name))) state = "queued";
                    else if (File.Exists(Path.Combine(done, name))) state = "delivered";
                    else if (File.Exists(Path.Combine(done, name + ".stale"))) state = "dropped";
                    else if (File.Exists(Path.Combine(done, name + ".bad"))) state = "failed";
                }
                catch { state = "unknown"; }
            }
            return new Dictionary<string, object> { { "state", state }, { "alive", InboxListening(agent) } };
        }
        // Phase 1 (self-test only): puts a file where the watcher would leave it (inbox, done, done\x.stale, done\x.bad) or in the folder above the
        // inbox (what a name with ..\ would reach), so the self-test's host checks can see every state. Refused outside the self-test.
        object InboxSelfFile(string agent, string name, string where)
        {
            if (!opt.SelfTest) throw new InvalidOperationException("self-test only");
            string dir = InboxDir(agent), done = Path.Combine(dir, "done");
            Directory.CreateDirectory(done);
            string clean = System.Text.RegularExpressions.Regex.Replace(Path.GetFileName(name ?? ""), "[^A-Za-z0-9_.-]", "");
            if (clean.Length == 0) throw new ArgumentException("no file name");
            string from = Path.Combine(dir, clean);
            switch (where)
            {
                case "inbox": File.WriteAllText(from, "{}"); break;
                case "done": File.Move(from, Path.Combine(done, clean)); break;
                case "stale": File.Move(from, Path.Combine(done, clean + ".stale")); break;
                case "bad": File.Move(from, Path.Combine(done, clean + ".bad")); break;
                case "outside": File.WriteAllText(Path.Combine(Path.GetDirectoryName(dir), clean), "{}"); break;
                default: throw new ArgumentException("unknown place: " + where);
            }
            return new Dictionary<string, object> { { "ok", true } };
        }
        // self-test: transcript lines (one JSON object per line) through the same reader the live view uses: the entries it shows and the status it keeps
        object SelfParse(string lines)
        {
            var m = new Mirror { Agent = "selftest" };
            var entries = new List<object>();
            foreach (string line in (lines ?? "").Split('\n')) AddMirrorEntries(line, entries, m);
            return new Dictionary<string, object> { { "entries", entries }, { "status", m.Status() } };
        }

        // ---------- live view: read a real session's conversation as it happens ----------
        // The desktop app keeps a record per session (title, cliSessionId, cwd); the conversation itself is
        // %USERPROFILE%\.claude\projects\<cwd with : and \ turned into ->\<cliSessionId>.jsonl.
        class Mirror
        {
            public string Agent, Path; public long Offset; public string Partial = ""; public System.Threading.Timer Timer; public FileSystemWatcher Watch; public volatile bool Busy;
            // What the session is doing, from the last line that says so: running a tool, thinking, or finished its turn.
            public bool Working; public string Tool = "", Detail = "", Since = "", At = "", SentKey = "";
            public string Model = "";   // the model the session last answered with (from its transcript)
            public bool CompactPending;   // a compact_boundary line was read; its summary line (which follows) is the same compaction
            public long Ctx;   // tokens in the session's context at its last assistant message (input + cache reads and writes)
            public readonly Dictionary<string, string[]> Tools = new Dictionary<string, string[]>();   // tool_use id -> name, detail
            // messages waiting in the session's queue (sent while it was busy), from its queue-operation lines
            public readonly List<string> Queue = new List<string>();
            // subagents and workflows the session started, oldest first: id, kind, title, type, background, status, started, ended
            public readonly List<Dictionary<string, object>> Runs = new List<Dictionary<string, object>>();
            public Dictionary<string, object> Status() { return new Dictionary<string, object> { { "working", Working }, { "tool", Tool }, { "detail", Detail }, { "since", Since }, { "at", At }, { "queue", Queue.ToArray() }, { "ctx", Ctx }, { "model", Model }, { "runs", Runs.ToArray() } }; }
            public string StatusKey() { return Working + "|" + Tool + "|" + Detail + "|" + Since + "|" + Model + "|" + string.Join(",", Runs.Select(r => r["id"] + ":" + r["status"])) + "|" + string.Join("\u0001", Queue); }
            public void AddRun(string id, string kind, string title, string type, bool background, string time)
            {
                if (id.Length == 0 || Runs.Any(r => (string)r["id"] == id)) return;
                Runs.Add(new Dictionary<string, object> { { "id", id }, { "kind", kind }, { "title", title }, { "type", type }, { "background", background }, { "status", "running" }, { "started", time }, { "ended", "" } });
                if (Runs.Count > 30) Runs.RemoveAt(0);
            }
            public void FinishRun(string id, string status, string time)
            {
                var r = Runs.FirstOrDefault(x => (string)x["id"] == id);
                if (r == null || (string)r["status"] != "running") return;
                r["status"] = status; r["ended"] = time;
            }
            // a subagent's tool result: a foreground one is finished; a background one has only been started (its end comes as a task notification)
            public void ToolResult(string id, bool error, string time)
            {
                var r = Runs.FirstOrDefault(x => (string)x["id"] == id);
                if (r == null) return;
                if (error) FinishRun(id, "failed", time);
                else if (!(bool)r["background"]) FinishRun(id, "done", time);
            }
            public void SetWorking(string tool, string detail, string time) { if (!Working) { Working = true; Since = time; } Tool = tool ?? ""; Detail = detail ?? ""; }
            public void SetIdle() { Working = false; Tool = ""; Detail = ""; }
            // A queued message was delivered (its text showed up in the transcript): it leaves the queue. Matched by text,
            // because the queue lines don't always say which message they took.
            public void Delivered(string text)
            {
                string n = NormText(text);
                if (n.Length == 0 || Queue.Count == 0) return;
                // a Squall inbox event starts the same way as every other one from its monitor: match it by its own id
                Queue.RemoveAll(q => { string qid = SquallEventId(q); if (qid.Length > 0) return n.IndexOf("SQUALL[" + qid + "]", StringComparison.Ordinal) >= 0; string nq = NormText(q); return nq.Length > 0 && n.IndexOf(nq.Substring(0, Math.Min(40, nq.Length)), StringComparison.Ordinal) >= 0; });
            }
            static string NormText(string s) { return System.Text.RegularExpressions.Regex.Replace(s ?? "", @"\s+", " ").Trim(); }
        }
        readonly Dictionary<string, Mirror> mirrors = new Dictionary<string, Mirror>(StringComparer.OrdinalIgnoreCase);

        // Where the Claude app keeps its Code sessions. It moved on 22 Oct at 07:13: the app's data went from %APPDATA%\Claude to
        // %LOCALAPPDATA%\Claude-Data\claude_<package id>, leaving only a ".user-data-left.claude_<id>" marker behind, and Squall, still reading the
        // old folder, saw 0 sessions: no live link, so the relay and the work timer drove local stand-ins instead of the real Chief. Every place a
        // sessions folder can be is tried, and the one written to last wins (an app moved back and forth leaves an old copy behind). "Written to
        // last" is the newest session file itself (account\org\*.json): on NTFS a file rewritten in place changes only its own time, and a new
        // file only its org folder's, so the root's and the account folders' times say nothing about use (measured 22 Oct).
        internal static string ClaudeSessionsRoot()
        {
            var cands = new List<string>();
            try
            {
                string data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Claude-Data");
                if (Directory.Exists(data)) foreach (string d in Directory.GetDirectories(data)) cands.Add(Path.Combine(d, "claude-code-sessions"));
            }
            catch { }
            cands.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Claude", "claude-code-sessions"));
            return NewestSessionsRoot(cands);
        }

        // Of these sessions folders, the one whose newest session file is newest; the last one when none exists. Takes the list, so a test can
        // hand it temp folders.
        internal static string NewestSessionsRoot(List<string> cands)
        {
            string best = cands[cands.Count - 1];
            DateTime bestAt = DateTime.MinValue;
            foreach (string c in cands)
            {
                try
                {
                    if (!Directory.Exists(c)) continue;
                    DateTime at = Directory.GetLastWriteTimeUtc(c);
                    foreach (string acct in Directory.GetDirectories(c))
                        foreach (string org in Directory.GetDirectories(acct))
                            foreach (string f in Directory.GetFiles(org, "*.json")) { DateTime s = File.GetLastWriteTimeUtc(f); if (s > at) at = s; }
                    if (at > bestAt) { bestAt = at; best = c; }
                }
                catch { }
            }
            return best;
        }

        List<object> FindDesktopSessions()
        {
            var list = new List<object>();
            string root = ClaudeSessionsRoot();
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (!Directory.Exists(root)) return list;
            // every session the Claude app has, nothing left out (Storm: show all sessions): one with no conversation yet is listed as such,
            // its file is found by Claude Code's own folder naming (every character but letters and digits becomes "-"; the old rule broke
            // on spaces and dots), and a conversation filed under another folder (resumed elsewhere) is looked for by its id
            string projects = Path.Combine(home, ".claude", "projects");
            foreach (string f in Directory.GetFiles(root, "local_*.json", SearchOption.AllDirectories))
            {
                try
                {
                    string t = File.ReadAllText(f);
                    string title = FirstJsonString(t, "title"), cli = FirstJsonString(t, "cliSessionId"), cwd = FirstJsonString(t, "cwd");
                    if (string.IsNullOrEmpty(cwd)) cwd = FirstJsonString(t, "originCwd");
                    string tr = "";
                    if (!string.IsNullOrEmpty(cli))
                    {
                        if (!string.IsNullOrEmpty(cwd)) tr = Path.Combine(projects, ProjectSlug(cwd), cli + ".jsonl");
                        if ((tr.Length == 0 || !File.Exists(tr)) && Directory.Exists(projects))
                        {
                            var found = Directory.GetFiles(projects, cli + ".jsonl", SearchOption.AllDirectories);
                            if (found.Length > 0) tr = found[0];
                        }
                    }
                    var fi = tr.Length > 0 ? new FileInfo(tr) : null;
                    bool exists = fi != null && fi.Exists;
                    list.Add(new Dictionary<string, object> { { "title", title }, { "cliSessionId", cli }, { "cwd", cwd }, { "transcript", tr }, { "exists", exists },
                        { "modified", exists ? MsUtc(fi.LastWriteTimeUtc) : 0 }, { "desktopId", System.IO.Path.GetFileNameWithoutExtension(f) },
                        { "archived", System.Text.RegularExpressions.Regex.IsMatch(t, "\"isArchived\"\\s*:\\s*true") } });
                }
                catch (Exception ex) { Log("session record " + f + ": " + ex.Message); }
            }
            return list;
        }

        static long MsUtc(DateTime utc) { return (long)(utc - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds; }

        static string FirstJsonString(string text, string key)
        {
            var m = System.Text.RegularExpressions.Regex.Match(text, "\"" + key + "\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"");
            if (!m.Success) return "";
            try { return new JavaScriptSerializer().Deserialize<string>("\"" + m.Groups[1].Value + "\""); } catch { return m.Groups[1].Value; }
        }

        void StartMirror(string agent, string path)
        {
            StopMirror(agent);
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) throw new FileNotFoundException("No conversation file for " + agent);
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string full = Path.GetFullPath(path);
            if (!full.StartsWith(Path.Combine(home, ".claude", "projects") + "\\", StringComparison.OrdinalIgnoreCase) || !full.EndsWith(".jsonl", StringComparison.OrdinalIgnoreCase))
                throw new UnauthorizedAccessException("Squall only reads Claude Code conversation files.");
            var m = new Mirror { Agent = agent, Path = full };
            lock (mirrors) mirrors[agent] = m;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    long len = new FileInfo(full).Length;
                    long start = Math.Max(0, len - 16000000);   // images make lines big, so read enough to show a good stretch
                    string text = ReadRange(full, start, len);
                    if (start > 0) { int nl = text.IndexOf('\n'); text = nl >= 0 ? text.Substring(nl + 1) : ""; }
                    m.Offset = len;
                    var entries = new List<object>();
                    foreach (string line in text.Split('\n')) AddMirrorEntries(line, entries, m);
                    entries = TrimMirror(entries, 600, 400);   // Storm: "Squall is missing most of your messages": tool steps went first, now old ones do
                    m.SentKey = m.StatusKey();
                    PostMirror(agent, entries, true, m.Status());
                }
                catch (Exception ex) { Log("mirror start " + agent + ": " + ex.Message); }
                m.Timer = new System.Threading.Timer(__ => PollMirror(m), null, 2000, 2000);   // a backstop every 2 s; the file watcher (WatchMirror) reads a change at once
                WatchMirror(m);
            });
        }

        // The newest messages of a live view: up to `keepText` messages (Storm's, the session's, cards and notices) and the newest `keepTools`
        // tool steps among them; older tool steps go first, since the page folds them into "N steps" anyway
        static List<object> TrimMirror(List<object> entries, int keepText, int keepTools)
        {
            Func<object, bool> isTool = e => { var d = e as Dictionary<string, object>; return d != null && Str(d, "role") == "tool"; };
            int texts = 0, tools = 0, cut = 0;
            for (int i = entries.Count - 1; i >= 0; i--)
            {
                if (isTool(entries[i])) tools++; else texts++;
                if (texts > keepText) { cut = i + 1; break; }
            }
            var kept = entries.Skip(cut).ToList();
            int toolsKept = kept.Count(isTool);
            if (toolsKept <= keepTools) return kept;
            int drop = toolsKept - keepTools;
            return kept.Where(e => !(isTool(e) && drop-- > 0)).ToList();
        }

        // Storm's to-do (19 Oct): the live view's delay spiked to 21 s under CPU load, because it waited for the next 0.3 s tick. A file watcher now
        // reads a session the moment it changes, and the 2 s tick stays as the backstop in case a change is missed.
        void WatchMirror(Mirror m)
        {
            try
            {
                var w = new FileSystemWatcher(System.IO.Path.GetDirectoryName(m.Path), System.IO.Path.GetFileName(m.Path));
                w.NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName;
                FileSystemEventHandler poke = (s, e) => ThreadPool.QueueUserWorkItem(_ => PollMirror(m));
                w.Changed += poke;
                w.Created += poke;
                w.EnableRaisingEvents = true;
                m.Watch = w;
            }
            catch (Exception ex) { Log("mirror watch " + m.Agent + ": " + ex.Message); }
        }

        void PollMirror(Mirror m)
        {
            if (m.Busy) return;
            m.Busy = true;
            try
            {
                long len = new FileInfo(m.Path).Length;
                if (len < m.Offset) { m.Offset = 0; m.Partial = ""; }
                if (len == m.Offset) return;
                string text = m.Partial + ReadRange(m.Path, m.Offset, len);
                m.Offset = len;
                int last = text.LastIndexOf('\n');
                m.Partial = last >= 0 ? text.Substring(last + 1) : text;
                if (last < 0) return;
                var entries = new List<object>();
                foreach (string line in text.Substring(0, last).Split('\n')) AddMirrorEntries(line, entries, m);
                NoteHostLag(entries, File.GetLastWriteTimeUtc(m.Path));
                string key = m.StatusKey();
                if (entries.Count > 0 || key != m.SentKey) { m.SentKey = key; PostMirror(m.Agent, entries, false, m.Status()); }
            }
            catch (Exception ex) { Log("mirror poll " + m.Agent + ": " + ex.Message); }
            finally { m.Busy = false; }
        }

        // where the live view's delay comes from (Laptop's numbers, 19 Oct: spikes up to 21 s while a game ran): the time from a line being
        // written to Squall reading it, logged once a minute beside the page's own "line to page" sample. If this stays small while the page's
        // number spikes, the delay is in getting it to the page, not in reading the file
        readonly List<double> hostLags = new List<double>();
        // file to host: from the conversation file's last write to Squall reading it, which is Squall's own delay. "line to host" counts from
        // the time stamped on the line, and a message is stamped when it STARTS and saved when it ends: on 10-22 one line read 48,055 ms to
        // host and 48,059 ms to the page, so that spike was a long-thinking message being written, not Squall
        readonly List<double> fileLags = new List<double>();
        DateTime hostLagAt = DateTime.UtcNow;
        void NoteHostLag(List<object> entries, DateTime written)
        {
            lock (hostLags)
            {
                double fms = (DateTime.UtcNow - written).TotalMilliseconds;
                if (entries.Count > 0 && fms >= 0 && fms < 600000) fileLags.Add(fms);
                foreach (var e in entries)
                {
                    var d = e as Dictionary<string, object>;
                    DateTime t;
                    if (d != null && DateTime.TryParse(Str(d, "time"), null, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out t))
                    {
                        double ms = (DateTime.UtcNow - t).TotalMilliseconds;
                        if (ms >= 0 && ms < 600000) hostLags.Add(ms);
                    }
                }
                if (hostLags.Count == 0 || (DateTime.UtcNow - hostLagAt).TotalSeconds < 60) return;
                hostLags.Sort();
                Log("mirror: line to host: median " + Math.Round(hostLags[hostLags.Count / 2]) + " ms, 90% " + Math.Round(hostLags[Math.Min(hostLags.Count - 1, (int)(hostLags.Count * 0.9))]) + " ms, " + hostLags.Count + " lines");
                if (fileLags.Count > 0)
                {
                    fileLags.Sort();
                    Log("mirror: file to host: median " + Math.Round(fileLags[fileLags.Count / 2]) + " ms, 90% " + Math.Round(fileLags[Math.Min(fileLags.Count - 1, (int)(fileLags.Count * 0.9))]) + " ms, " + fileLags.Count + " reads");
                }
                hostLags.Clear(); fileLags.Clear(); hostLagAt = DateTime.UtcNow;
            }
        }

        static string ReadRange(string path, long from, long to)
        {
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                fs.Seek(from, SeekOrigin.Begin);
                var buf = new byte[to - from];
                int read = 0;
                while (read < buf.Length) { int n = fs.Read(buf, read, buf.Length - read); if (n <= 0) break; read += n; }
                return Encoding.UTF8.GetString(buf, 0, read);
            }
        }

        void StopMirror(string agent)
        {
            Mirror m;
            lock (mirrors) { if (!mirrors.TryGetValue(agent ?? "", out m)) return; mirrors.Remove(agent); }
            if (m.Timer != null) m.Timer.Dispose();
            if (m.Watch != null) { m.Watch.EnableRaisingEvents = false; m.Watch.Dispose(); }
        }

        void PostMirror(string agent, List<object> entries, bool reset, Dictionary<string, object> status)
        {
            var d = new Dictionary<string, object> { { "event", "mirror" }, { "agent", agent }, { "entries", entries }, { "reset", reset }, { "status", status } };
            try { BeginInvoke(new Action(() => Post(d))); } catch { }
        }

        static readonly System.Text.RegularExpressions.Regex ReminderRx = new System.Text.RegularExpressions.Regex(@"<system-reminder[\s\S]*?</system-reminder>", System.Text.RegularExpressions.RegexOptions.Compiled);
        static readonly System.Text.RegularExpressions.Regex PeerRx = new System.Text.RegularExpressions.Regex("<cross-session-message[^>]*from-name=\"([^\"]*)\"[^>]*>([\\s\\S]*?)</cross-session-message>", System.Text.RegularExpressions.RegexOptions.Compiled);
        // what to call a subagent or workflow in the sidebar: its description, its name, or a workflow script's meta name
        static readonly System.Text.RegularExpressions.Regex MetaNameRx = new System.Text.RegularExpressions.Regex(@"\bname\s*:\s*['""`]([^'""`]+)['""`]", System.Text.RegularExpressions.RegexOptions.Compiled);
        static string RunTitle(string tool, Dictionary<string, object> input)
        {
            string t = Str(input, "description");
            if (t.Length == 0) t = Str(input, "name");
            if (t.Length == 0 && tool == "Workflow") { var mm = MetaNameRx.Match(Str(input, "script")); if (mm.Success) t = mm.Groups[1].Value; }
            if (t.Length == 0) t = tool == "Workflow" ? "Workflow" : "Helper agent";
            return Clip(t.Replace("\r", " ").Replace("\n", " "), 120);
        }
        // Claude Code's own notices in a session ("[Cross-session delivery notice] …", idle notices, system notifications):
        // shown as a small event, never as Storm's message or a queued one
        static bool IsNotice(string t)
        {
            t = (t ?? "").TrimStart();
            return t.StartsWith("[Cross-session delivery notice]") || t.StartsWith("[Cross-session idle notice]") || t.StartsWith("[SYSTEM NOTIFICATION") || t.StartsWith("[MESSAGE FROM NON-USER SOURCE");
        }
        // a Monitor event from a teammate's Squall inbox (tools\squall-inbox-watch.ps1): "<task-notification> … <event>SQUALL[id] from Storm in <chat>: text</event> …"
        static bool IsSquallEvent(string t)
        {
            t = (t ?? "").TrimStart();
            return t.StartsWith("<task-notification") && t.IndexOf("<event>SQUALL[", StringComparison.Ordinal) >= 0;
        }
        static string SquallEventId(string t)
        {
            int a = (t ?? "").IndexOf("<event>SQUALL[", StringComparison.Ordinal);
            if (a < 0) return "";
            a += "<event>SQUALL[".Length;
            int b = t.IndexOf(']', a);
            return b < 0 ? "" : t.Substring(a, b - a);
        }
        static Dictionary<string, object> NoticeEntry(string text, string time)
        {
            string t = text.Trim();
            int close = t.IndexOf(']');
            string body = close > 0 && close < 60 ? t.Substring(close + 1).Trim() : t;
            return new Dictionary<string, object> { { "role", "event" }, { "text", "Notice: " + Clip(body, 220) }, { "time", time } };
        }        // a background subagent or workflow finished: "<task-notification> … <tool-use-id>…</tool-use-id> … <status>completed</status> …"
        static readonly System.Text.RegularExpressions.Regex TaskNoteRx = new System.Text.RegularExpressions.Regex(@"<task-notification>[\s\S]*?</task-notification>", System.Text.RegularExpressions.RegexOptions.Compiled);
        static void TaskNotes(string text, Mirror m, string time)
        {
            foreach (System.Text.RegularExpressions.Match n in TaskNoteRx.Matches(text ?? ""))
            {
                string id = XmlTag(n.Value, "tool-use-id"), st = XmlTag(n.Value, "status").ToLowerInvariant();
                if (id.Length == 0 || st.Length == 0 || st == "running") continue;
                m.FinishRun(id, st == "completed" ? "done" : "failed", time);
            }
        }
        static string XmlTag(string s, string tag)
        {
            int a = s.IndexOf("<" + tag + ">", StringComparison.Ordinal);
            if (a < 0) return "";
            a += tag.Length + 2;
            int b = s.IndexOf("</" + tag + ">", a, StringComparison.Ordinal);
            return b < 0 ? "" : s.Substring(a, b - a).Trim();
        }
        // "/model" output in the transcript: "Set model to `claude-opus-5-5`" (sometimes with color codes around the id)
        static readonly System.Text.RegularExpressions.Regex SetModelRx = new System.Text.RegularExpressions.Regex(@"Set model to(?:\W|\x1b\[[0-9;]*m)*(claude-[a-z0-9][a-z0-9.\-]*)", System.Text.RegularExpressions.RegexOptions.Compiled | System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        // Turns one conversation-file line into chat entries (what Storm typed, what the session wrote, the tools it used,
        // the images it looked at) and keeps track of whether the session is in the middle of a turn.
        // A queued prompt (or queue entry) is plain text, or a list of blocks when it carries an image: text blocks are
        // joined, and images are saved like any other image the session sees.
        string PromptText(object v, List<object> images)
        {
            string s = v as string;
            if (s != null) return s;
            var arr = v as System.Collections.ArrayList;
            if (arr == null) return "";
            var sb = new StringBuilder();
            foreach (object o in arr)
            {
                var b = o as Dictionary<string, object>;
                if (b == null) continue;
                string bt = Str(b, "type");
                if (bt == "text") sb.Append(Str(b, "text")).Append("\n");
                else if (bt == "image" && images != null) { string src = SaveImage(b); if (src != null) images.Add(src); }
            }
            return sb.ToString().Trim();
        }

        // The event a compaction leaves in the live view. Its key is the compaction's uuid, so the page notes each compaction once.
        static Dictionary<string, object> CompactEntry(Dictionary<string, object> d, string time)
        {
            string uuid = Str(d, "uuid");
            return new Dictionary<string, object> { { "role", "event" }, { "text", "The session was summarized to free up memory (compacted)." }, { "time", time }, { "compact", uuid.Length > 0 ? uuid : time } };
        }

        void AddMirrorEntries(string line, List<object> into, Mirror m)
        {
            line = line.Trim();
            if (line.Length == 0 || line[0] != '{') return;
            Dictionary<string, object> d;
            try { d = json.Deserialize<Dictionary<string, object>>(line); } catch { return; }
            if (Bool(d, "isSidechain")) return;
            string type = Str(d, "type"), time = Str(d, "timestamp");
            if (time.Length > 0) m.At = time;
            if (type == "system")
            {
                if (Str(d, "subtype") == "stop_hook_summary") m.SetIdle();   // written when a turn ends
                // Claude Code compacted the conversation: one compaction event, keyed by this line (the summary line after it is the same compaction)
                if (Str(d, "subtype") == "compact_boundary") { m.CompactPending = true; into.Add(CompactEntry(d, time)); }
                return;
            }
            if (type == "queue-operation")
            {
                // enqueue adds a waiting message; dequeue takes the oldest; remove takes a given one (read mid-turn)
                // Claude Code's own notices (a <system-reminder> like "working directory has changed") are stripped first: one that is only a
                // notice never enters the waiting box, where it stuck forever because delivery is matched by text
                string op = Str(d, "operation"), qc = ReminderRx.Replace(PromptText(d.ContainsKey("content") ? d["content"] : null, null), "").Trim();
                // a Monitor event from a teammate's Squall inbox (Storm's message, put in the session's own queue) waits in the box like any message of his
                if (op == "enqueue" && qc.Length > 0 && (!qc.StartsWith("<task-notification") || IsSquallEvent(qc)) && !IsNotice(qc)) { m.Queue.Add(Clip(qc, 1500)); if (m.Queue.Count > 20) m.Queue.RemoveAt(0); }
                // dequeue lines don't say which message they took, so they don't change the queue: delivery is matched by text
                else if (op == "remove" && qc.Length > 0) { int qi = m.Queue.IndexOf(Clip(qc, 1500)); if (qi >= 0) m.Queue.RemoveAt(qi); else m.Delivered(qc); }
                return;
            }
            if (type == "attachment")
            {
                // a message that arrived while the session was busy (from Storm, or from another session)
                var att = d.ContainsKey("attachment") ? d["attachment"] as Dictionary<string, object> : null;
                if (att == null || Str(att, "type") != "queued_command") return;
                var origin = att.ContainsKey("origin") ? att["origin"] as Dictionary<string, object> : null;
                var attImages = new List<object>();
                string prompt = PromptText(att.ContainsKey("prompt") ? att["prompt"] : null, attImages);   // text, or blocks when it carries an image
                m.Delivered(prompt);
                var pm = PeerRx.Match(prompt);
                m.SetWorking(m.Tool, m.Detail, time);
                if (Str(origin, "kind") == "peer" || pm.Success)
                {
                    string from = Str(origin, "name").Length > 0 ? Str(origin, "name") : (pm.Success ? pm.Groups[1].Value : "");
                    string body = Str(origin, "body").Length > 0 ? Str(origin, "body") : (pm.Success ? pm.Groups[2].Value : prompt);
                    into.Add(new Dictionary<string, object> { { "role", "peer" }, { "from", from }, { "text", Clip(body.Trim(), 6000) }, { "time", time } });
                }
                else
                {
                    string text = ReminderRx.Replace(prompt, "").Trim();
                    if (IsNotice(text)) { into.Add(NoticeEntry(text, time)); return; }
                    if (text.StartsWith("<task-notification")) TaskNotes(text, m, time);
                    if ((text.Length > 0 || attImages.Count > 0) && (!text.StartsWith("<task-notification") || IsSquallEvent(text))) into.Add(new Dictionary<string, object> { { "role", "user" }, { "text", Clip(text, 6000) }, { "images", attImages }, { "time", time } });
                }
                return;
            }
            var msg = d.ContainsKey("message") ? d["message"] as Dictionary<string, object> : null;
            object content = msg != null && msg.ContainsKey("content") ? msg["content"] : null;
            // "/model" switched the model: show the new one now, not only after the next reply
            if (type == "user") { var sm = SetModelRx.Match(content as string ?? ""); if (sm.Success) m.Model = sm.Groups[1].Value; }
            if (Bool(d, "isMeta"))
            {
                // A message from another session (Storm via Squall's relay) that starts a turn is written as a meta line.
                // It has been delivered, and the session is working on it now.
                var org = (d.ContainsKey("origin") ? d["origin"] : (msg != null && msg.ContainsKey("origin") ? msg["origin"] : null)) as Dictionary<string, object>;
                if (type == "user" && Str(org, "kind") == "peer")
                {
                    string body = Str(org, "body");
                    if (body.Length == 0) { var pm = PeerRx.Match(content as string ?? ""); if (pm.Success) body = pm.Groups[2].Value; }
                    m.Delivered(body);
                    m.Delivered(content as string ?? "");   // the queue holds the message with its relay wrapper
                    m.SetWorking("", "", time);
                    if (body.Trim().Length > 0) into.Add(new Dictionary<string, object> { { "role", "peer" }, { "from", Str(org, "name") }, { "text", Clip(body.Trim(), 6000) }, { "time", time } });
                }
                return;
            }
            if (msg == null) return;
            if (type == "user")
            {
                string text = content as string;
                var images = new List<object>();
                bool results = false;
                var arr = content as System.Collections.ArrayList;
                if (text == null && arr != null)
                {
                    var sb = new StringBuilder();
                    foreach (object o in arr)
                    {
                        var b = o as Dictionary<string, object>;
                        if (b == null) continue;
                        string bt = Str(b, "type");
                        if (bt == "text") sb.Append(Str(b, "text")).Append("\n");
                        else if (bt == "image") { string src = SaveImage(b); if (src != null) images.Add(src); }
                        else if (bt == "tool_result")
                        {
                            results = true;
                            string[] tool;
                            m.Tools.TryGetValue(Str(b, "tool_use_id"), out tool);
                            m.ToolResult(Str(b, "tool_use_id"), Bool(b, "is_error"), time);
                            // Storm's answer to a question card (or to a plan approval), shown on that card
                            if (tool != null && (tool[0] == "AskUserQuestion" || tool[0] == "ExitPlanMode"))
                                into.Add(new Dictionary<string, object> { { "role", "answer" }, { "id", Str(b, "tool_use_id") }, { "text", Clip(ResultText(b), 3000) }, { "error", Bool(b, "is_error") }, { "time", time } });
                            var inner = b.ContainsKey("content") ? b["content"] as System.Collections.ArrayList : null;
                            if (inner == null) continue;
                            foreach (object io in inner)
                            {
                                var ib = io as Dictionary<string, object>;
                                if (ib == null || Str(ib, "type") != "image") continue;
                                string src = SaveImage(ib);
                                if (src != null) into.Add(new Dictionary<string, object> { { "role", "image" }, { "src", src }, { "tool", tool != null ? tool[0] : "" }, { "detail", tool != null ? tool[1] : "" }, { "time", time } });
                            }
                        }
                    }
                    text = sb.ToString();
                }
                if (text == null) return;
                m.Delivered(text);
                if (results && text.Trim().Length == 0 && images.Count == 0) { m.SetWorking("", "", time); return; }   // tool finished; it's thinking
                var peer = PeerRx.Match(text);
                if (peer.Success)
                {
                    m.SetWorking("", "", time);
                    into.Add(new Dictionary<string, object> { { "role", "peer" }, { "from", peer.Groups[1].Value }, { "text", Clip(peer.Groups[2].Value.Trim(), 6000) }, { "time", time } });
                    return;
                }
                text = ReminderRx.Replace(text, "").Trim();
                if (text.StartsWith("[Request interrupted"))
                {
                    m.SetIdle();
                    into.Add(new Dictionary<string, object> { { "role", "event" }, { "text", "Stopped." }, { "time", time } });
                    return;
                }
                if (text.StartsWith("<command-") || text.StartsWith("<local-command") || text.StartsWith("Caveat:")) return;   // local commands don't start a turn
                if (Bool(d, "isCompactSummary") || text.StartsWith("This session is being continued from a previous conversation"))
                {
                    // the summary written after a compaction: its boundary line already gave the event, so this one only counts when no boundary came before it
                    if (m.CompactPending) m.CompactPending = false;
                    else into.Add(CompactEntry(d, time));
                    return;
                }
                m.SetWorking("", "", time);
                if (IsNotice(text)) { into.Add(NoticeEntry(text, time)); return; }
                if (text.StartsWith("<task-notification")) { TaskNotes(text, m, time); if (!IsSquallEvent(text)) return; }   // a Squall inbox event is Storm's message: the page unwraps it
                if (text.Length == 0 && images.Count == 0) return;
                into.Add(new Dictionary<string, object> { { "role", "user" }, { "text", Clip(text, 6000) }, { "images", images }, { "time", time } });
            }
            else if (type == "assistant")
            {
                var arr = content as System.Collections.ArrayList;
                string stop = Str(msg, "stop_reason"), lastTool = null, lastDetail = "";
                var usage = msg.ContainsKey("usage") ? msg["usage"] as Dictionary<string, object> : null;
                string mdl = Str(msg, "model"); if (mdl.Length > 0 && !mdl.StartsWith("<")) m.Model = mdl;   // "<synthetic>" lines aren't a model
                if (usage != null) m.Ctx = LongOf(usage, "input_tokens") + LongOf(usage, "cache_read_input_tokens") + LongOf(usage, "cache_creation_input_tokens");
                if (arr != null)
                {
                    foreach (object o in arr)
                    {
                        var b = o as Dictionary<string, object>;
                        if (b == null) continue;
                        string bt = Str(b, "type");
                        if (bt == "text")
                        {
                            string t = Str(b, "text").Trim();
                            if (t.Length > 0) into.Add(new Dictionary<string, object> { { "role", "assistant" }, { "text", Clip(t, 12000) }, { "time", time } });
                        }
                        else if (bt == "thinking")
                        {
                            // Claude Code keeps a short summary of each thought, and the Claude app shows those lines; sometimes a reply's words
                            // are only there (Storm, 18 Oct: "Literally not showing the messages"). The short ones show as dim lines; the
                            // long reasoning ones stay out
                            string t = Str(b, "thinking").Trim();
                            if (t.Length > 0 && t.Length <= 450) into.Add(new Dictionary<string, object> { { "role", "thought" }, { "text", t }, { "time", time } });
                        }
                        else if (bt == "tool_use")
                        {
                            var input = b.ContainsKey("input") ? b["input"] as Dictionary<string, object> : null;
                            string name = Str(b, "name"), detail = "";
                            if (input != null)
                                foreach (string k in new[] { "description", "file_path", "path", "pattern", "query", "url", "command", "skill", "prompt", "action" })
                                    if (input.ContainsKey(k) && input[k] != null) { detail = Convert.ToString(input[k]); break; }
                            detail = Clip(detail.Replace("\r", " ").Replace("\n", " "), 160);
                            if (m.Tools.Count > 600) m.Tools.Clear();
                            m.Tools[Str(b, "id")] = new[] { name, detail };
                            lastTool = name; lastDetail = detail;
                            if ((name == "Agent" || name == "Task" || name == "Workflow") && input != null)
                                m.AddRun(Str(b, "id"), name == "Workflow" ? "workflow" : "agent", RunTitle(name, input), Str(input, "subagent_type"), name == "Workflow" || Bool(input, "run_in_background"), time);
                            if (name == "SendMessage" && input != null) into.Add(new Dictionary<string, object> { { "role", "sent" }, { "to", Str(input, "to") }, { "text", Clip(Str(input, "message"), 6000) }, { "time", time } });
                            // questions for Storm and plans waiting for his OK show as cards, not as hidden steps
                            else if (name == "AskUserQuestion" && input != null && input.ContainsKey("questions")) into.Add(new Dictionary<string, object> { { "role", "ask" }, { "id", Str(b, "id") }, { "questions", input["questions"] }, { "time", time } });
                            else if (name == "ExitPlanMode" && input != null) into.Add(new Dictionary<string, object> { { "role", "plan" }, { "id", Str(b, "id") }, { "text", Clip(Str(input, "plan"), 12000) }, { "time", time } });
                            else into.Add(new Dictionary<string, object> { { "role", "tool" }, { "name", name }, { "detail", detail }, { "time", time } });
                        }
                    }
                }
                if (stop.Length > 0 && stop != "tool_use") m.SetIdle();          // end_turn and friends: the turn is over
                else m.SetWorking(lastTool ?? "", lastTool != null ? lastDetail : "", time);
            }
        }

        // Images Storm pastes or drops into a chat go in workspace\shared\images, where every agent (and his real
        // sessions) can open them with Read; the page shows them from https://tempest-files.local/.
        string PasteDir() { return Path.Combine(workDir, "shared", "images"); }

        object SaveUpload(string data, string type, string original)
        {
            string ext = type == "image/png" ? ".png" : type == "image/jpeg" ? ".jpg" : type == "image/gif" ? ".gif" : type == "image/webp" ? ".webp" : null;
            int comma = data.IndexOf(',');
            if (data.StartsWith("data:") && comma > 0) data = data.Substring(comma + 1);
            byte[] bytes = Convert.FromBase64String(data);
            if (bytes.Length > 25 * 1024 * 1024) throw new ArgumentException("That file is over 25 MB.");
            if (ext == null)
            {
                // any other file keeps its own name (after a timestamp) in workspace\shared\files
                string dir = Path.Combine(workDir, "shared", "files");
                Directory.CreateDirectory(dir);
                var sb = new StringBuilder();
                foreach (char c in Path.GetFileName(original ?? "")) sb.Append(char.IsLetterOrDigit(c) || c == '-' || c == '_' || c == '.' || c == ' ' ? c : '_');
                string safe = sb.ToString().Trim().TrimStart('.');
                if (safe.Length == 0) safe = "file";
                if (safe.Length > 80) safe = safe.Substring(safe.Length - 80);
                string fpath = Path.Combine(dir, DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + safe);
                File.WriteAllBytes(fpath, bytes);
                Log("file attached " + Path.GetFileName(fpath) + " (" + (bytes.Length / 1024) + " KB)");
                return new Dictionary<string, object> { { "path", fpath }, { "url", "" }, { "name", safe } };
            }
            Directory.CreateDirectory(PasteDir());
            string name = "paste-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N").Substring(0, 6) + ext;
            string path = Path.Combine(PasteDir(), name);
            File.WriteAllBytes(path, bytes);
            Log("image attached " + name + " (" + (bytes.Length / 1024) + " KB)");
            return new Dictionary<string, object> { { "path", path }, { "url", "https://squall-files.local/" + name }, { "name", name } };
        }

        // Adds a teammate: a new Claude session that Squall runs (its own memory and folder). Writes team.json and the running team.
        // names that belong to Storm, the app or the team chat: no teammate can take them, in any case (the + Teammate form, bot actions and renames all come through here)
        static readonly string[] ReservedNames = { "Storm", "Squall", "Tempest", "Team", "You" };
        static void CheckNotReserved(string name)
        {
            foreach (string r in ReservedNames)
            {
                if (!string.Equals(r, name, StringComparison.OrdinalIgnoreCase)) continue;
                string owner = r == "Storm" ? "Storm" : r == "Team" ? "the team chat" : r == "You" ? "the chat's You label" : "the app";
                throw new ArgumentException("That name is taken by " + owner + ". Pick another name.");
            }
        }

        /// <summary>The project folders a bot can be pointed at (Storm, 2026-10-21: "Make a project selector which picks which project that specific bot
        /// works on"): every folder directly under Documents\Projects, by name. The page saves the pick as the bot's team.json folder.</summary>
        object ProjectList()
        {
            string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Projects");
            var projects = new List<object>();
            if (Directory.Exists(root))
            {
                string[] dirs;
                try { dirs = Directory.GetDirectories(root); } catch (Exception) { dirs = new string[0]; }
                Array.Sort(dirs, StringComparer.OrdinalIgnoreCase);
                foreach (string d in dirs)
                {
                    string name = Path.GetFileName(d);
                    if (name.StartsWith(".")) continue;
                    var item = new Dictionary<string, object>();
                    item["name"] = name;
                    item["path"] = d;
                    projects.Add(item);
                }
            }
            var result = new Dictionary<string, object>();
            result["projects"] = projects;
            return result;
        }

        /// <summary>The Farside notes: every .md or .txt whose file name has "farside" in it, in the vault, the Nimbus crew notes and the EVO folder in
        /// Projects. Storm (2026-10-21): "When I type the word Farside I want the bot to automatically read all notes." The page names these paths in
        /// the prompt when Storm types Farside, and the bot reads each one itself. A file kept twice (same name and size) is listed once.</summary>
        object FarsideNotes()
        {
            string docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            string[] roots = { Path.Combine(docs, "Projects", "Coreshell", "Vault"), Path.Combine(docs, "Projects", "Nimbus", "crew-notes"), Path.Combine(docs, "Projects", "EVO") };
            var paths = new List<object>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string root in roots)
            {
                if (!Directory.Exists(root)) continue;
                string[] files;
                try { files = Directory.GetFiles(root, "*", SearchOption.AllDirectories); } catch (Exception) { continue; }
                foreach (string f in files)
                {
                    string name = Path.GetFileName(f);
                    string ext = Path.GetExtension(f);
                    if (name.IndexOf("farside", StringComparison.OrdinalIgnoreCase) < 0) continue;
                    if (!ext.Equals(".md", StringComparison.OrdinalIgnoreCase) && !ext.Equals(".txt", StringComparison.OrdinalIgnoreCase)) continue;
                    long size = 0;
                    try { size = new FileInfo(f).Length; } catch (Exception) { continue; }
                    if (!seen.Add(name + "|" + size)) continue;
                    paths.Add(f);
                }
            }
            var result = new Dictionary<string, object>();
            result["paths"] = paths;
            return result;
        }

        object TeamAdd(Dictionary<string, object> a)
        {
            string name = Str(a, "name").Trim();
            if (!System.Text.RegularExpressions.Regex.IsMatch(name, @"^[A-Za-z][A-Za-z0-9]{1,19}$"))
                throw new ArgumentException("Use a short name: letters and digits, starting with a letter (2 to 20 characters).");
            CheckNotReserved(name);
            var agents = team != null && team.ContainsKey("agents") ? team["agents"] as System.Collections.IList : null;
            if (agents == null || teamPath == null) throw new InvalidOperationException("team.json has no agents list.");
            foreach (object o in agents)
            {
                var d = o as Dictionary<string, object>;
                if (d != null && string.Equals(Str(d, "name"), name, StringComparison.OrdinalIgnoreCase)) throw new ArgumentException(name + " is already on the team.");
            }
            if (agents.Count >= 12) throw new InvalidOperationException("The team is full (12 teammates).");
            string color = Str(a, "color").Trim();
            if (!System.Text.RegularExpressions.Regex.IsMatch(color, @"^#[0-9A-Fa-f]{6}$")) color = "#A78BFA";
            string role = Str(a, "role").Trim();
            string prompt = Str(a, "prompt").Trim();
            if (prompt.Length > 4000) prompt = prompt.Substring(0, 4000);   // a teammate's prompt is capped, so a bot's command line stays short
            // a new teammate gets what the rest of the team has (Storm, 2 Nov: "Duh bro. Why would you limits Squall bots"): every tool,
            // commands included, in bypass mode, under his rules in CLAUDE.md
            if (prompt.Length == 0)
                prompt = "You are " + name + ", one of Storm's AI team inside his app Squall. Like everyone on the team you're a generalist: research, code, writing, whatever Storm or Chief hands you. You have full access to Storm's PC: you can read and edit files anywhere and run commands (Bash and PowerShell), so do the work yourself instead of handing it off. Follow Storm's rules in C:\\Users\\you\\.claude\\CLAUDE.md: back up a file before you edit it, never force-kill his apps, keep test runs hidden and muted, and no installs, downloads, pushes or settings changes without his yes. Finish with a short report: the result first, then what you changed and what you didn't check.";
            var agent = new Dictionary<string, object>
            {
                { "name", name }, { "role", role.Length > 0 ? role : "Generalist" }, { "color", color }, { "lead", false }, { "memory", true }, { "prompt", prompt },
                { "allowedTools", new System.Collections.ArrayList { "Read", "Glob", "Grep", "Write", "Edit", "Bash", "WebSearch", "WebFetch" } },
                { "permissionMode", "bypassPermissions" }
            };
            agents.Add(agent);
            File.WriteAllText(teamPath, json.Serialize(team), new UTF8Encoding(false));
            Log("team: added " + name);
            return new Dictionary<string, object> { { "name", name } };
        }

        static readonly System.Text.RegularExpressions.Regex BotNameRx = new System.Text.RegularExpressions.Regex(@"^[A-Za-z][A-Za-z0-9]{1,19}$");
        System.Collections.IList TeamAgents()
        {
            var agents = team != null && team.ContainsKey("agents") ? team["agents"] as System.Collections.IList : null;
            if (agents == null || teamPath == null) throw new InvalidOperationException("team.json has no agents list.");
            return agents;
        }
        // scheduled prompts for teammates, kept in team.json: id, name, bot, prompt, time (HH:mm), days (daily, weekdays, weekends), lastRun (yyyy-MM-dd)
        System.Collections.IList Routines()
        {
            object v;
            if (team == null) throw new InvalidOperationException("No team loaded.");
            if (!team.TryGetValue("routines", out v) || !(v is System.Collections.IList)) { v = new System.Collections.ArrayList(); team["routines"] = v; }
            return (System.Collections.IList)v;
        }
        void SaveTeam() { File.WriteAllText(teamPath, json.Serialize(team), new UTF8Encoding(false)); CloseAllWarm(); }   // a warm process keeps the settings it started with

        // Renames a teammate. Its prompt, the other prompts that mention it, its routines and its folder follow the new name.
        object TeamRename(Dictionary<string, object> a)
        {
            string from = Str(a, "from").Trim(), to = Str(a, "to").Trim();
            bool byBot = Bool(a, "byBot");   // a bot's own rename action; Storm's right-click rename leaves it out
            if (!BotNameRx.IsMatch(to)) throw new ArgumentException("Use a short name: letters and digits, starting with a letter (2 to 20 characters).");
            CheckNotReserved(to);
            var agents = TeamAgents();
            Dictionary<string, object> agent = null;
            foreach (object o in agents)
            {
                var d = o as Dictionary<string, object>;
                if (d == null) continue;
                if (string.Equals(Str(d, "name"), from, StringComparison.OrdinalIgnoreCase)) agent = d;
                else if (string.Equals(Str(d, "name"), to, StringComparison.OrdinalIgnoreCase)) throw new ArgumentException(to + " is already on the team.");
            }
            if (agent == null) throw new ArgumentException(from + " isn't on the team.");
            if (byBot && Bool(agent, "lead")) throw new InvalidOperationException(Str(agent, "name") + " can only be renamed by Storm (right-click).");
            from = Str(agent, "name");
            var word = new System.Text.RegularExpressions.Regex(@"\b" + System.Text.RegularExpressions.Regex.Escape(from) + @"\b");
            foreach (object o in agents) { var d = o as Dictionary<string, object>; if (d != null && Str(d, "prompt").Length > 0) d["prompt"] = word.Replace(Str(d, "prompt"), to); }
            if (Str(team, "rules").Length > 0) team["rules"] = word.Replace(Str(team, "rules"), to);
            agent["name"] = to;
            foreach (object o in Routines()) { var r = o as Dictionary<string, object>; if (r != null && string.Equals(Str(r, "bot"), from, StringComparison.OrdinalIgnoreCase)) r["bot"] = to; }
            try
            {
                string fd = Path.Combine(workDir, Safe(from)), td = Path.Combine(workDir, Safe(to));
                if (Directory.Exists(fd) && !Directory.Exists(td)) Directory.Move(fd, td);   // moved, never deleted
            }
            catch (Exception ex) { Log("team rename folder: " + ex.Message); }
            SaveTeam();
            Log("team: renamed " + from + " to " + to);
            return new Dictionary<string, object> { { "name", to } };
        }

        // Takes a teammate off the team (Storm OKs it first in the app). Its folder stays; its routines go with it.
        // "Can write to EVO" on a bot's right-click menu: team.json "vault":"write" lets the bot add and update notes in the vault (see SystemPrompt)
        object TeamVault(Dictionary<string, object> a)
        {
            string name = Str(a, "name");
            var agents = team.ContainsKey("agents") ? team["agents"] as System.Collections.ArrayList : null;
            if (agents == null || teamPath == null) throw new InvalidOperationException("team.json has no agents list.");
            Dictionary<string, object> agent = null;
            foreach (object o in agents) { var ag = o as Dictionary<string, object>; if (ag != null && string.Equals(Str(ag, "name"), name, StringComparison.OrdinalIgnoreCase)) { agent = ag; break; } }
            if (agent == null) throw new InvalidOperationException("There's no teammate called " + name + ".");
            bool write = Bool(a, "write");
            if (write) agent["vault"] = "write"; else agent.Remove("vault");
            SaveTeam();
            return new Dictionary<string, object> { { "name", Str(agent, "name") }, { "vault", write ? "write" : "" } };
        }
        // self-test only: the vault flag as team.json holds it on disk
        string TeamFileVault(string name)
        {
            var disk = json.Deserialize<Dictionary<string, object>>(File.ReadAllText(teamPath, Encoding.UTF8));
            var agents = disk.ContainsKey("agents") ? disk["agents"] as System.Collections.ArrayList : null;
            if (agents == null) return "";
            foreach (object o in agents) { var ag = o as Dictionary<string, object>; if (ag != null && string.Equals(Str(ag, "name"), name, StringComparison.OrdinalIgnoreCase)) return Str(ag, "vault"); }
            return "";
        }

        // a team.json setting of one teammate from the page (the right-click menu's "Long runs" uses maxTurns): a value, or null to remove it
        object TeamSetFlag(Dictionary<string, object> a)
        {
            string name = Str(a, "name"), key = Str(a, "key");
            if (!System.Text.RegularExpressions.Regex.IsMatch(key, @"^[A-Za-z][A-Za-z0-9]{0,30}$")) throw new ArgumentException("That isn't a team setting name.");
            var agents = TeamAgents();
            Dictionary<string, object> agent = null;
            foreach (object o in agents)
            {
                var d = o as Dictionary<string, object>;
                if (d != null && string.Equals(Str(d, "name"), name, StringComparison.OrdinalIgnoreCase)) { agent = d; break; }
            }
            if (agent == null) throw new ArgumentException(name + " isn't on the team.");
            object value = a.ContainsKey("value") ? a["value"] : null;
            if (value == null || (value is string && ((string)value).Length == 0)) agent.Remove(key); else agent[key] = value;
            SaveTeam();
            return new Dictionary<string, object> { { "name", Str(agent, "name") }, { "key", key }, { "value", agent.ContainsKey(key) ? agent[key] : null } };
        }
        // the team as team.json holds it now: the page refreshes its teammates, icons and chats from this, without a reload
        object TeamNow()
        {
            return new Dictionary<string, object> { { "agents", TeamAgents() }, { "routines", Routines() } };
        }
        // self-test only: one teammate, the routines and every name as team.json holds them on disk
        object TeamDisk(string name)
        {
            var disk = json.Deserialize<Dictionary<string, object>>(File.ReadAllText(teamPath, Encoding.UTF8));
            var agents = disk.ContainsKey("agents") ? disk["agents"] as System.Collections.ArrayList : null;
            var names = new System.Collections.ArrayList();
            Dictionary<string, object> found = null;
            if (agents != null)
                foreach (object o in agents)
                {
                    var ag = o as Dictionary<string, object>;
                    if (ag == null) continue;
                    names.Add(Str(ag, "name"));
                    if (string.Equals(Str(ag, "name"), name, StringComparison.OrdinalIgnoreCase)) found = ag;
                }
            object rs;
            var routines = disk.TryGetValue("routines", out rs) && rs is System.Collections.ArrayList ? rs : new System.Collections.ArrayList();
            return new Dictionary<string, object> { { "agent", found }, { "names", names }, { "routines", routines } };
        }

        object TeamRemove(Dictionary<string, object> a)
        {
            string name = Str(a, "name").Trim();
            var agents = TeamAgents();
            Dictionary<string, object> agent = null;
            foreach (object o in agents) { var d = o as Dictionary<string, object>; if (d != null && string.Equals(Str(d, "name"), name, StringComparison.OrdinalIgnoreCase)) agent = d; }
            if (agent == null) throw new ArgumentException(name + " isn't on the team.");
            if (Bool(agent, "lead")) throw new InvalidOperationException(Str(agent, "name") + " leads the team, so it can't be deleted.");
            if (agents.Count <= 2) throw new InvalidOperationException("The team needs at least two members.");
            name = Str(agent, "name");
            StopAgent(name);
            agents.Remove(agent);
            var rs = Routines();
            for (int i = rs.Count - 1; i >= 0; i--) { var r = rs[i] as Dictionary<string, object>; if (r != null && string.Equals(Str(r, "bot"), name, StringComparison.OrdinalIgnoreCase)) rs.RemoveAt(i); }
            SaveTeam();
            Log("team: removed " + name + " (its folder stays)");
            return new Dictionary<string, object> { { "name", name } };
        }

        object RoutineAdd(Dictionary<string, object> a)
        {
            string name = Clip(Str(a, "name").Trim(), 60), bot = Str(a, "bot").Trim(), prompt = Str(a, "prompt").Trim(), time = Str(a, "time").Trim(), days = Str(a, "days").Trim().ToLowerInvariant();
            if (name.Length == 0) name = "Routine";
            if (prompt.Length == 0) throw new ArgumentException("A routine needs something to do.");
            if (!System.Text.RegularExpressions.Regex.IsMatch(time, @"^([01]\d|2[0-3]):[0-5]\d$")) throw new ArgumentException("Use a time like 09:00 (24-hour).");
            if (days != "daily" && days != "weekdays" && days != "weekends") days = "daily";
            var who = FindAgent(bot);
            if (who == null) throw new ArgumentException((bot.Length > 0 ? bot : "That teammate") + " isn't on the team.");
            var rs = Routines();
            if (rs.Count >= 20) throw new InvalidOperationException("There are already 20 routines.");
            string id = "rt" + DateTime.Now.ToString("yyMMddHHmmssfff");
            rs.Add(new Dictionary<string, object> { { "id", id }, { "name", name }, { "bot", Str(who, "name") }, { "prompt", Clip(prompt, 4000) }, { "time", time }, { "days", days }, { "lastRun", "" }, { "by", Clip(Str(a, "by").Trim(), 30) } });
            SaveTeam();
            Log("routine: added " + name + " (" + Str(who, "name") + ", " + days + " at " + time + ")");
            return new Dictionary<string, object> { { "id", id }, { "routines", rs } };
        }
        object RoutineRemove(Dictionary<string, object> a)
        {
            string id = Str(a, "id");
            var rs = Routines();
            for (int i = rs.Count - 1; i >= 0; i--) { var r = rs[i] as Dictionary<string, object>; if (r != null && Str(r, "id") == id) { Log("routine: removed " + Str(r, "name")); rs.RemoveAt(i); } }
            SaveTeam();
            return new Dictionary<string, object> { { "routines", rs } };
        }
        object RoutineRan(Dictionary<string, object> a)
        {
            string id = Str(a, "id"), date = Str(a, "date");
            foreach (object o in Routines()) { var r = o as Dictionary<string, object>; if (r != null && Str(r, "id") == id) r["lastRun"] = date; }
            SaveTeam();
            return true;
        }

        // The Claude app's own scheduled tasks (Storm: "Where are the scheduled tasks?"), read from the app's scheduled-tasks.json files.
        // Read-only: Squall lists them in Routines and never changes them. The self-test reads a fixture instead of the real files.
        object AppTasks()
        {
            var files = new List<string>();
            if (opt.SelfTest)
            {
                string dir = Path.Combine(opt.SelfTestDir, "claude-app");
                Directory.CreateDirectory(dir);
                string fx = Path.Combine(dir, "scheduled-tasks.json");
                if (!File.Exists(fx))
                    File.WriteAllText(fx, "{\"scheduledTasks\":[{\"id\":\"fixture-digest\",\"displayName\":\"Fixture digest\",\"cronExpression\":\"0 22 * * *\",\"enabled\":true,\"lastRunAt\":\"2026-10-17T05:56:43.523Z\"}," +
                        "{\"id\":\"weekday-check\",\"displayName\":\"Weekday check\",\"cronExpression\":\"30 9 * * 1-5\",\"enabled\":false}]}", new UTF8Encoding(false));
                files.Add(fx);
            }
            else
            {
                string root = ClaudeSessionsRoot();
                try { if (Directory.Exists(root)) foreach (string acct in Directory.GetDirectories(root)) foreach (string org in Directory.GetDirectories(acct)) { string f = Path.Combine(org, "scheduled-tasks.json"); if (File.Exists(f)) files.Add(f); } }
                catch (Exception e) { Log("app tasks: " + e.Message); }
            }
            var list = new List<object>();
            var seen = new HashSet<string>();
            foreach (string f in files)
            {
                try
                {
                    var d = json.Deserialize<Dictionary<string, object>>(File.ReadAllText(f, Encoding.UTF8));
                    object v;
                    if (d == null || !d.TryGetValue("scheduledTasks", out v) || !(v is System.Collections.IEnumerable)) continue;
                    foreach (object o in (System.Collections.IEnumerable)v)
                    {
                        var x = o as Dictionary<string, object>;
                        if (x == null || !seen.Add(Str(x, "id"))) continue;
                        object en;
                        string skill = Str(x, "filePath"), about = "";
                        if (skill.Length > 0 && File.Exists(skill))
                            foreach (string ln in File.ReadLines(skill).Take(8)) if (ln.StartsWith("description:")) { about = ln.Substring(12).Trim(); break; }
                        list.Add(new Dictionary<string, object> {
                            { "id", Str(x, "id") }, { "name", Str(x, "displayName").Length > 0 ? Str(x, "displayName") : Str(x, "id") }, { "cron", Str(x, "cronExpression") },
                            { "fireAt", Str(x, "fireAt") }, { "enabled", !x.TryGetValue("enabled", out en) || !(en is bool) || (bool)en }, { "lastRunAt", Str(x, "lastRunAt") }, { "about", about } });
                    }
                }
                catch (Exception e) { Log("app tasks: " + Path.GetFileName(f) + ": " + e.Message); }
            }
            return list;
        }
        // Plan usage, as the Claude Code status line hook writes it (see the usage chip under the send bar). Null until that hook is connected.
        object UsageRead()
        {
            string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Squall", "usage.json");
            return File.Exists(path) ? (object)File.ReadAllText(path, Encoding.UTF8) : null;
        }

        // Plan usage without a bot run. Storm, 30 Nov: the chip under the message box said "Usage: not connected" once the relay (a hidden session whose
        // every run reported the plan's 5-hour and weekly windows) was gone, because only Claude processes Squall runs report them (a rate_limit_event line)
        // and Chief and the other live sessions are not run by Squall any more. So when nothing has reported for a while, the page asks for one probe:
        // a single tiny reply from Haiku with no tools and no saved session (about 100 tokens, $0.0003, about 10 s), and the host hands the page its
        // rate_limit_event as "usageInfo". One probe at a time; never in the self-test or the mock; killed after 40 s.
        int usageProbing;
        object UsageProbe()
        {
            if (opt.SelfTest || opt.Mock || !File.Exists(claudePath)) return false;
            if (Interlocked.Exchange(ref usageProbing, 1) == 1) return false;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    var psi = new ProcessStartInfo(claudePath, "-p \"ok\" --output-format stream-json --verbose --max-turns 1 --model " + SubagentModel + " --tools \"\" --system-prompt \"Reply with the single word ok.\" --no-session-persistence --strict-mcp-config")
                    { WorkingDirectory = workDir, UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true, StandardOutputEncoding = Encoding.UTF8 };
                    using (var p = Process.Start(psi))
                    using (var killer = new System.Threading.Timer(__ => { try { if (!p.HasExited) p.Kill(); } catch { } }, null, 40000, Timeout.Infinite))
                    {
                        try { p.StandardInput.Close(); } catch { }
                        p.ErrorDataReceived += (s, e) => { };
                        p.BeginErrorReadLine();
                        string line;
                        while ((line = p.StandardOutput.ReadLine()) != null)
                        {
                            if (line.IndexOf("\"rate_limit_event\"", StringComparison.Ordinal) < 0) continue;
                            var d = json.Deserialize<Dictionary<string, object>>(line);
                            object info = d != null && d.ContainsKey("rate_limit_info") ? d["rate_limit_info"] : null;
                            if (info != null) try { BeginInvoke(new Action(() => Post(new Dictionary<string, object> { { "event", "usageInfo" }, { "info", info } }))); } catch { }
                        }
                        p.WaitForExit(5000);
                    }
                }
                catch (Exception ex) { Log("usage probe: " + ex.Message); }
                finally { Interlocked.Exchange(ref usageProbing, 0); }
            });
            return true;
        }

        // ---------- Obsidian: a direct connector to the EVO vault. Search, read and append only: nothing is deleted or overwritten. ----------
        // The vault on THIS PC (Storm moved Squall to LIGHTNING on 20 Oct; the laptop's own path was written here before, so the Vault tab and
        // every bot's EVO folder pointed at nothing). The first that holds Claude Memory.md wins: Documents\EVO\Evo (the old path, on the laptop
        // a link to Coreshell's vault), Coreshell's vault (where EVO lives since 19 Oct), then Documents\Projects\EVO\Evo.
        static readonly string VaultRoot = FindVault();
        static string FindVault()
        {
            string docs = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Documents");
            string[] tries = { Path.Combine(docs, "EVO", "Evo"), Path.Combine(docs, "Projects", "Coreshell", "Vault"), Path.Combine(docs, "Projects", "EVO", "Evo") };
            foreach (string t in tries) if (File.Exists(Path.Combine(t, "Claude Memory.md"))) return t;
            return tries[0];
        }

        // Every .md note in the vault, skipping hidden folders (.git, .obsidian, .trash).
        IEnumerable<string> VaultNotes()
        {
            var stack = new Stack<string>();
            stack.Push(Path.GetFullPath(VaultRoot));
            while (stack.Count > 0)
            {
                string d = stack.Pop();
                foreach (string sub in Directory.GetDirectories(d))
                    if (!Path.GetFileName(sub).StartsWith(".", StringComparison.Ordinal)) stack.Push(sub);
                foreach (string f in Directory.GetFiles(d, "*.md")) yield return f;
            }
        }

        // The full path of one note inside the vault. Only .md files, never hidden folders, never outside the vault.
        string VaultPath(string rel)
        {
            string root = Path.GetFullPath(VaultRoot).TrimEnd('\\') + "\\";
            string full = Path.GetFullPath(Path.Combine(root, (rel ?? "").Replace('/', '\\')));
            if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new UnauthorizedAccessException("Only notes inside the vault can be used.");
            foreach (string part in full.Substring(root.Length).Split('\\'))
                if (part.StartsWith(".", StringComparison.Ordinal)) throw new UnauthorizedAccessException("Hidden folders (.git, .obsidian, .trash) are off limits.");
            if (!full.EndsWith(".md", StringComparison.OrdinalIgnoreCase)) throw new UnauthorizedAccessException("Only .md notes.");
            return full;
        }

        object VaultSearch(string query)
        {
            var results = new List<object>();
            string q = (query ?? "").Trim();
            if (q.Length == 0 || !Directory.Exists(VaultRoot)) return results;
            string root = Path.GetFullPath(VaultRoot).TrimEnd('\\') + "\\";
            foreach (string f in VaultNotes())
            {
                string rel = f.Substring(root.Length);
                string snippet = null;
                if (rel.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0)
                {
                    try
                    {
                        if (new FileInfo(f).Length > 2 * 1024 * 1024) continue;
                        string text = File.ReadAllText(f, Encoding.UTF8);
                        int i = text.IndexOf(q, StringComparison.OrdinalIgnoreCase);
                        if (i < 0) continue;
                        int from = Math.Max(0, i - 60);
                        snippet = text.Substring(from, Math.Min(text.Length - from, q.Length + 140)).Replace("\r", " ").Replace("\n", " ");
                    }
                    catch { continue; }
                }
                results.Add(new Dictionary<string, object> { { "path", rel.Replace('\\', '/') }, { "snippet", snippet ?? "" } });
                if (results.Count >= 40) break;
            }
            return results;
        }

        // EVO as a graph for the right sidebar (Storm: "Make it able to show Obsidian inside the app with the graph view on the right sidebar"):
        // every note, the [[links]] between notes, and the color groups and filter from Obsidian's own graph settings. Read-only
        object VaultGraph()
        {
            var nodes = new List<object>(); var edges = new List<object>(); var groups = new List<object>(); string filter = "";
            if (!Directory.Exists(VaultRoot)) return new Dictionary<string, object> { { "nodes", nodes }, { "edges", edges }, { "groups", groups }, { "filter", filter } };
            string root = Path.GetFullPath(VaultRoot).TrimEnd('\\') + "\\";
            var files = VaultNotes().ToList();
            var rels = files.Select(f => f.Substring(root.Length).Replace('\\', '/')).ToList();
            Func<string, string> noExt = s => s.EndsWith(".md", StringComparison.OrdinalIgnoreCase) ? s.Substring(0, s.Length - 3) : s;
            var byName = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < rels.Count; i++)
            {
                string bn = Path.GetFileName(noExt(rels[i]));
                if (!byName.ContainsKey(bn)) byName[bn] = i;   // Obsidian links by the shortest name that's unique
                byName[noExt(rels[i])] = i;
            }
            var seen = new HashSet<long>();
            var link = new System.Text.RegularExpressions.Regex(@"\[\[([^\]\|#\n]+)(?:#[^\]\|\n]*)?(?:\|[^\]\n]*)?\]\]");
            for (int i = 0; i < files.Count; i++)
            {
                string text = "";
                try { if (new FileInfo(files[i]).Length <= 2 * 1024 * 1024) text = File.ReadAllText(files[i], Encoding.UTF8); } catch { }
                foreach (System.Text.RegularExpressions.Match m in link.Matches(text))
                {
                    string target = noExt(m.Groups[1].Value.Trim().Replace('\\', '/'));
                    int j;
                    if (!byName.TryGetValue(target, out j) && !byName.TryGetValue(Path.GetFileName(target), out j)) continue;
                    if (j == i) continue;
                    long key = (long)Math.Min(i, j) * 1000000 + Math.Max(i, j);
                    if (seen.Add(key)) edges.Add(new object[] { Math.Min(i, j), Math.Max(i, j) });
                }
                nodes.Add(new Dictionary<string, object> { { "path", rels[i] }, { "name", Path.GetFileName(noExt(rels[i])) } });
            }
            try
            {
                string gp = Path.Combine(VaultRoot, ".obsidian", "graph.json");
                if (File.Exists(gp))
                {
                    var g = json.Deserialize<Dictionary<string, object>>(File.ReadAllText(gp, Encoding.UTF8));
                    filter = Str(g, "search");
                    object cg;
                    if (g != null && g.TryGetValue("colorGroups", out cg) && cg is System.Collections.IEnumerable)
                        foreach (object o in (System.Collections.IEnumerable)cg)
                        {
                            var d = o as Dictionary<string, object>;
                            if (d == null) continue;
                            var col = d.ContainsKey("color") ? d["color"] as Dictionary<string, object> : null;
                            groups.Add(new Dictionary<string, object> { { "query", Str(d, "query") }, { "rgb", col != null ? Int(col, "rgb", 0) : 0 } });
                        }
                }
            }
            catch (Exception ex) { Log("vault graph settings: " + ex.Message); }
                        var assets = new List<object>();   // pictures and animations notes can embed with ![[name]]
            var dirs = new Stack<string>();
            dirs.Push(Path.GetFullPath(VaultRoot));
            while (dirs.Count > 0 && assets.Count < 2000)
            {
                string d0 = dirs.Pop();
                foreach (string sub in Directory.GetDirectories(d0)) if (!Path.GetFileName(sub).StartsWith(".", StringComparison.Ordinal)) dirs.Push(sub);
                foreach (string f in Directory.GetFiles(d0))
                {
                    string ext = Path.GetExtension(f).ToLowerInvariant();
                    if (ext == ".svg" || ext == ".png" || ext == ".jpg" || ext == ".jpeg" || ext == ".gif" || ext == ".webp") assets.Add(f.Substring(root.Length).Replace('\\', '/'));
                }
            }
            return new Dictionary<string, object> { { "nodes", nodes }, { "edges", edges }, { "groups", groups }, { "filter", filter }, { "files", assets } };
        }

        // the shared to-do list in the right pane (Storm: "I want a visual todo list on the right side"): workspace\shared\todo.json,
        // so Storm, his live sessions and the bots can all keep it
        string TodoPath { get { return Path.Combine(workDir, "shared", "todo.json"); } }
        string TodoRead() { try { return File.Exists(TodoPath) ? File.ReadAllText(TodoPath, Encoding.UTF8) : "{\"items\":[]}"; } catch { return "{\"items\":[]}"; } }
        void TodoSave(object items)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(TodoPath));
            File.WriteAllText(TodoPath, json.Serialize(new Dictionary<string, object> { { "items", items ?? new object[0] }, { "updated", DateTime.Now.ToString("s") } }), new UTF8Encoding(false));
        }

        // ---------- Squall on Storm's phone (Mobile.cs): off until he turns it on in Settings; team.json "mobile": true keeps it on ----------
        MobileServer mobile;
        Dictionary<string, object> mobileSnap = new Dictionary<string, object> { { "chats", new object[0] } };
        object MobileCmd(string what, Dictionary<string, object> a)
        {
            if (what == "snapshot") { var d = a.ContainsKey("data") ? a["data"] as Dictionary<string, object> : null; if (d != null) lock (mobileSnap) mobileSnap = d; return true; }
            if (what == "on")
            {
                if (opt.SelfTest) return MobileState("");
                if (mobile == null) mobile = new MobileServer(webDir, dataDir, () => { lock (mobileSnap) return mobileSnap; },
                    (chat, text) => Post(new Dictionary<string, object> { { "event", "mobileSend" }, { "chat", chat }, { "text", text } }), Log);
                mobile.Start();
                team["mobile"] = true; SaveTeam();
                return MobileState(mobile.NewCode());
            }
            if (what == "off") { if (mobile != null) { mobile.Dispose(); mobile = null; } team["mobile"] = false; SaveTeam(); Log("mobile: off"); return MobileState(""); }
            if (what == "code") return MobileState(mobile != null ? mobile.NewCode() : "");
            if (what == "unpair") { if (mobile != null) mobile.Unpair(); return MobileState(""); }
            return MobileState("");
        }
        Dictionary<string, object> MobileState(string code)
        {
            return new Dictionary<string, object> { { "on", mobile != null && mobile.Running }, { "address", MobileServer.Address() }, { "code", code }, { "paired", mobile != null ? mobile.Paired : 0 } };
        }

        // Squall's update log as a file the bots can read (Storm, 00:16: "bots can read the update log"): workspace\shared\update-log.md,
        // written by the page from its saved updates, newest first. Bots already get the shared folder with --add-dir.
        string UpdateLogPath { get { return Path.Combine(Path.GetDirectoryName(TodoPath), "update-log.md"); } }
        void UpdateLogSave(string text)
        {
            if (text.Length > 200000) text = text.Substring(0, 200000);
            Directory.CreateDirectory(Path.GetDirectoryName(UpdateLogPath));
            File.WriteAllText(UpdateLogPath, text, new UTF8Encoding(false));
        }

        string VaultRead(string rel)
        {
            string full = VaultPath(rel);
            if (new FileInfo(full).Length > 2 * 1024 * 1024) throw new IOException("That note is over 2 MB.");
            return File.ReadAllText(full, Encoding.UTF8);
        }

        // Adds text to the end of a note (the note is created if it's missing). Nothing is removed.
        void VaultAppend(string rel, string text)
        {
            string full = VaultPath(rel);
            string add = (text ?? "").Replace("\r\n", "\n");
            if (add.Trim().Length == 0) throw new ArgumentException("Nothing to add.");
            string prefix = "";
            if (File.Exists(full))
            {
                string old = File.ReadAllText(full, Encoding.UTF8);
                if (old.Length > 0 && !old.EndsWith("\n", StringComparison.Ordinal)) prefix = "\n";
            }
            File.AppendAllText(full, prefix + add + "\n", new UTF8Encoding(false));
            Log("vault append " + rel + " (" + add.Length + " chars)");
        }

        // Shows an attached file in Explorer (only files inside Tempest's workspace).
        // bot tools (Storm, 19 Oct): show a file or folder, a photo of the screen, and the clipboard. The page asks Storm on a card first for
        // the screen and the clipboard; showing a path changes nothing, so it only has to be somewhere in his user folder
        void ShowPath(string path)
        {
            string full = Path.GetFullPath(Environment.ExpandEnvironmentVariables(path ?? ""));
            string home = Path.GetFullPath(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)).TrimEnd('\\') + "\\";
            if (!full.StartsWith(home, StringComparison.OrdinalIgnoreCase)) throw new UnauthorizedAccessException("Only files and folders in Storm's user folder can be shown.");
            if (Directory.Exists(full)) Process.Start("explorer.exe", "\"" + full + "\"");
            else if (File.Exists(full)) Process.Start("explorer.exe", "/select,\"" + full + "\"");
            else throw new FileNotFoundException("There's nothing at " + full);
        }
        string ScreenCapture()
        {
            var b = SystemInformation.VirtualScreen;
            string dir = Path.Combine(workDir, "shared", "images");
            Directory.CreateDirectory(dir);
            string file = Path.Combine(dir, "screen-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".png");
            using (var bmp = new System.Drawing.Bitmap(b.Width, b.Height))
            {
                using (var g = System.Drawing.Graphics.FromImage(bmp)) g.CopyFromScreen(b.Left, b.Top, 0, 0, b.Size);
                bmp.Save(file, System.Drawing.Imaging.ImageFormat.Png);
            }
            Log("screen photo (Storm said yes): " + file);
            return file;
        }

        void RevealFile(string path)
        {
            string full = Path.GetFullPath(path ?? "");
            string root = Path.GetFullPath(workDir).TrimEnd('\\') + "\\";
            if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase) || !File.Exists(full)) throw new FileNotFoundException("Squall only shows files in its workspace.");
            Process.Start("explorer.exe", "/select,\"" + full + "\"");
        }

        // The text of a tool result, whether it's stored as a string or as text blocks.
        static string ResultText(Dictionary<string, object> block)
        {
            object c = block.ContainsKey("content") ? block["content"] : null;
            var s = c as string;
            if (s != null) return s.Trim();
            var arr = c as System.Collections.ArrayList;
            if (arr == null) return "";
            var sb = new StringBuilder();
            foreach (object o in arr) { var d = o as Dictionary<string, object>; if (d != null && Str(d, "type") == "text") sb.Append(Str(d, "text")).Append("\n"); }
            return sb.ToString().Trim();
        }

        // Saves a base64 image block once (named by its hash) and returns the URL the page shows it from.
        string SaveImage(Dictionary<string, object> block)
        {
            try
            {
                var src = block.ContainsKey("source") ? block["source"] as Dictionary<string, object> : null;
                if (src == null || Str(src, "type") != "base64") return null;
                string data = Str(src, "data"), mt = Str(src, "media_type");
                if (data.Length == 0) return null;
                string ext = mt == "image/jpeg" ? ".jpg" : mt == "image/gif" ? ".gif" : mt == "image/webp" ? ".webp" : ".png";
                string name;
                using (var sha = System.Security.Cryptography.SHA1.Create())
                    name = BitConverter.ToString(sha.ComputeHash(Encoding.ASCII.GetBytes(data))).Replace("-", "").Substring(0, 24).ToLowerInvariant() + ext;
                string file = Path.Combine(imgDir, name);
                if (!File.Exists(file)) { Directory.CreateDirectory(imgDir); File.WriteAllBytes(file, Convert.FromBase64String(data)); }
                return "https://squall-img.local/" + name;
            }
            catch (Exception ex) { Log("mirror image: " + ex.Message); return null; }
        }

        // Keeps the image cache under 300 MB (oldest go first). These are Tempest's own copies, not Storm's files.
        void PruneImages()
        {
            try
            {
                var files = new DirectoryInfo(imgDir).GetFiles().OrderBy(f => f.LastWriteTimeUtc).ToList();
                long total = files.Sum(f => f.Length);
                foreach (var f in files) { if (total <= 300L * 1024 * 1024) break; total -= f.Length; try { f.Delete(); } catch { } }
            }
            catch (Exception ex) { Log("image cache: " + ex.Message); }
        }

        static long LongOf(Dictionary<string, object> d, string key)
        {
            object v;
            if (d == null || !d.TryGetValue(key, out v) || v == null) return 0;
            try { return Convert.ToInt64(v); } catch { return 0; }
        }

        static string Clip(string s, int n) { return s == null ? "" : (s.Length <= n ? s : s.Substring(0, n) + " …"); }

        // ---------- sign-in ----------
        object AuthStatus()
        {
            if (opt.Mock) return new Dictionary<string, object> { { "loggedIn", true }, { "authMethod", "demo" } };
            if (!File.Exists(claudePath)) return new Dictionary<string, object> { { "loggedIn", false }, { "authMethod", "none" }, { "error", "Claude Code not found" } };
            try
            {
                var psi = new ProcessStartInfo(claudePath, "auth status") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8, WorkingDirectory = workDir };
                using (var p = Process.Start(psi))
                {
                    var outTask = p.StandardOutput.ReadToEndAsync();
                    var errTask = p.StandardError.ReadToEndAsync();
                    if (!p.WaitForExit(20000)) { try { p.Kill(); } catch { } return new Dictionary<string, object> { { "loggedIn", false }, { "error", "timed out" } }; }
                    string text = outTask.Result.Trim();
                    int brace = text.IndexOf('{');
                    if (brace >= 0)
                    {
                        var d = json.Deserialize<Dictionary<string, object>>(text.Substring(brace));
                        return new Dictionary<string, object> { { "loggedIn", d.ContainsKey("loggedIn") && d["loggedIn"] is bool && (bool)d["loggedIn"] }, { "authMethod", Str(d, "authMethod") } };
                    }
                    return new Dictionary<string, object> { { "loggedIn", p.ExitCode == 0 }, { "authMethod", "" }, { "error", (text + " " + errTask.Result).Trim() } };
                }
            }
            catch (Exception ex) { return new Dictionary<string, object> { { "loggedIn", false }, { "error", ex.Message } }; }
        }

        void SignIn()
        {
            if (!File.Exists(claudePath)) throw new FileNotFoundException("Claude Code isn't installed at " + claudePath);
            var psi = new ProcessStartInfo("cmd.exe", "/k \"title Sign in to Claude for Squall && " + Quote(claudePath) + " auth login\"") { UseShellExecute = true, WorkingDirectory = workDir };
            Process.Start(psi);
        }

        // ---------- demo mode ----------
        void MockRun(AgentRun run, Dictionary<string, object> agent, string prompt)
        {
            string name = run.Agent, sid = "demo-" + name.ToLowerInvariant();
            Action<object> line = o => { if (!run.Stopped) Emit("line", run, json.Serialize(o)); };
            Thread.Sleep(250);
            line(new Dictionary<string, object> { { "type", "system" }, { "subtype", "init" }, { "session_id", sid }, { "model", "demo" } });
            if (prompt.Contains("approval test"))   // self-test: the bot asks to run a command and waits for Storm's answer
            {
                var cmdIn = new Dictionary<string, object> { { "command", "echo squall" }, { "description", "Say squall" } };
                var rule = new Dictionary<string, object> { { "type", "addRules" }, { "rules", new object[] { new Dictionary<string, object> { { "toolName", "Bash" }, { "ruleContent", "echo squall *" } } } }, { "behavior", "allow" }, { "destination", "localSettings" } };
                run.MockAnswered.Reset();
                OnControlRequest(run, json.Serialize(new Dictionary<string, object> { { "type", "control_request" }, { "request_id", "req-" + run.RunId }, { "request", new Dictionary<string, object> {
                    { "subtype", "can_use_tool" }, { "tool_name", "Bash" }, { "display_name", "Bash" }, { "input", cmdIn }, { "description", "Say squall" }, { "permission_suggestions", new object[] { rule } } } } }));
                run.MockAnswered.WaitOne(60000);
                string ans = run.MockDecision ?? "timeout";
                string said = ans == "once" || ans == "always" ? "Ran it with Storm's OK" + (ans == "always" ? " (always allowed from now on)" : "") + ": squall (demo)." : "Storm said no, so I didn't run it (demo).";
                line(new Dictionary<string, object> { { "type", "assistant" }, { "message", new Dictionary<string, object> { { "content", new object[] { new Dictionary<string, object> { { "type", "text" }, { "text", said } } } } } } });
                line(new Dictionary<string, object> { { "type", "result" }, { "subtype", "success" }, { "is_error", false }, { "result", said }, { "session_id", sid }, { "num_turns", 2 }, { "duration_ms", 900 }, { "total_cost_usd", 0 } });
                EmitExit(run, 0);
                return;
            }
            bool lead = Bool(agent, "lead");
            var crew = Crew();
            bool research = crew.IndexOf(name) % 2 == 0;
            int turns = 1;
            if (!lead)
            {
                string tool = research ? "WebSearch" : "Write";
                object input = research ? (object)new Dictionary<string, object> { { "query", "Roblox leaderboard DataStore best practices" } }
                                        : new Dictionary<string, object> { { "file_path", "leaderboard.lua" }, { "content", "-- demo" } };
                line(new Dictionary<string, object> { { "type", "stream_event" }, { "event", new Dictionary<string, object> { { "type", "content_block_start" }, { "index", 0 }, { "content_block", new Dictionary<string, object> { { "type", "tool_use" }, { "id", "t1" }, { "name", tool } } } } } });
                Thread.Sleep(500);
                line(new Dictionary<string, object> { { "type", "assistant" }, { "message", new Dictionary<string, object> { { "content", new object[] { new Dictionary<string, object> { { "type", "tool_use" }, { "id", "t1" }, { "name", tool }, { "input", input } } } } } } });
                Thread.Sleep(700);
                line(new Dictionary<string, object> { { "type", "user" }, { "message", new Dictionary<string, object> { { "content", new object[] { new Dictionary<string, object> { { "type", "tool_result" }, { "tool_use_id", "t1" }, { "content", "ok" } } } } } } });
                turns = 2;
            }
            string reply = MockReply(name, lead, prompt, research, crew);
            line(new Dictionary<string, object> { { "type", "stream_event" }, { "event", new Dictionary<string, object> { { "type", "message_start" } } } });
            string[] words = reply.Split(' ');
            var sb = new StringBuilder();
            for (int i = 0; i < words.Length; i++)
            {
                sb.Append(words[i]).Append(i < words.Length - 1 ? " " : "");
                if (sb.Length > 18 || i == words.Length - 1)
                {
                    line(new Dictionary<string, object> { { "type", "stream_event" }, { "event", new Dictionary<string, object> { { "type", "content_block_delta" }, { "index", 0 }, { "delta", new Dictionary<string, object> { { "type", "text_delta" }, { "text", sb.ToString() } } } } } });
                    sb.Clear();
                    Thread.Sleep(35);
                }
            }
            line(new Dictionary<string, object> { { "type", "assistant" }, { "message", new Dictionary<string, object> { { "content", new object[] { new Dictionary<string, object> { { "type", "text" }, { "text", reply } } } } } } });
            Thread.Sleep(150);
            line(new Dictionary<string, object> { { "type", "result" }, { "subtype", "success" }, { "is_error", false }, { "result", reply }, { "session_id", sid }, { "num_turns", turns }, { "duration_ms", 2400 }, { "total_cost_usd", 0 } });
            EmitExit(run, 0);
        }

        List<string> Crew()
        {
            var list = new List<string>();
            var arr = team.ContainsKey("agents") ? team["agents"] as System.Collections.ArrayList : null;
            if (arr != null)
                foreach (object o in arr)
                {
                    var ag = o as Dictionary<string, object>;
                    if (ag != null && !Bool(ag, "lead")) list.Add(Str(ag, "name"));
                }
            return list;
        }

        // Demo replies, chosen from markers the page puts in its prompts.
        static string MockReply(string name, bool lead, string prompt, bool research, List<string> crew)
        {
            string a = crew.Count > 0 ? crew[0] : "someone", b = crew.Count > 1 ? crew[1] : a;
            if (prompt.Contains("You just woke up from a nap"))   // a nap: do the work Storm left, otherwise back to sleep
                return prompt.Contains("nap test: there is work") ? "Woke up and found work (demo): tidied one note and checked Waiting on Storm." : "sleep";
            if (lead && prompt.Contains("Your teammates replied above"))
                return "**Leaderboard plan is ready (demo).**\n\n- **Saving (" + a + "):** use an OrderedDataStore for the top 10 and a normal DataStore per player, with retries and a save on leave.\n- **Script (" + b + "):** `leaderboard.lua` is in " + b + "'s folder; it updates every 60 s.\n- **Not tested:** this is demo mode, so nothing ran in Roblox.";
            string target = null;
            foreach (string ln in prompt.Split('\n'))
            {
                if (!ln.StartsWith("Storm:")) continue;
                var ask = System.Text.RegularExpressions.Regex.Match(ln, @"\bask @?([A-Za-z][\w-]*)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                if (ask.Success) target = ask.Groups[1].Value;
            }
            if (target != null)
            {
                if (!string.Equals(target, name, StringComparison.OrdinalIgnoreCase) && !prompt.Contains("mentioned you. Answer them"))
                    return "On it. @" + target + ", what do you think about the leaderboard plan?";
                if (string.Equals(target, name, StringComparison.OrdinalIgnoreCase))
                    return "I'd keep it simple (demo): one OrderedDataStore for the top 10, refreshed every minute, and a save when players leave.";
            }
            bool followUp = !prompt.Contains("Team chat");
            if (lead && !followUp)
            {
                if (crew.Count == 0) return "Here's the plan for the leaderboard (demo): save scores in an OrderedDataStore and show the top 10.";
                var tasks = new List<string> { "{\"to\":\"" + a + "\",\"task\":\"Find the safest way to save and rank player scores on Roblox (DataStore vs OrderedDataStore, limits). Short answer with sources.\"}" };
                if (crew.Count > 1) tasks.Add("{\"to\":\"" + b + "\",\"task\":\"Write leaderboard.lua: a server script that tracks Points per player and shows the top 10 on a SurfaceGui. Keep it under 120 lines.\"}");
                return "Here's the plan for the leaderboard. " + a + " checks how Roblox saves scores safely" + (crew.Count > 1 ? ", and " + b + " writes the script." : ".") +
                       "\n\n```squall\n{\"tasks\":[" + string.Join(",", tasks) + "]}\n```";
            }
            if (lead || !prompt.Contains("assigned you:"))
                return "Got it (demo). My quick take: keep it simple, test it in Studio first, and tell me what you want changed.";
            if (research)
                return "**OrderedDataStore** is the right tool for a top-10 board.\n\n- Read it with `GetSortedAsync(false, 10)` and refresh about once a minute to stay under request limits.\n- Keep each player's full data in a normal DataStore and save on `PlayerRemoving`.\n- Sources: Roblox Creator Docs, \"Data Stores\" and \"Ordered Data Stores\" (demo).";
            return "Made `leaderboard.lua` (demo).\n\n- Tracks `Points` in leaderstats and writes to an OrderedDataStore on leave.\n- Shows the top 10 on a SurfaceGui, refreshed every 60 s.\n- Not tested in Roblox Studio.";
        }

        // ---------- state, folders, links ----------
        string StatePath { get { return Path.Combine(dataDir, opt.SelfTest ? "state-selftest.json" : "state.json"); } }

        object LoadState()
        {
            if (opt.SelfTest) return null;
            try { return File.Exists(StatePath) ? json.DeserializeObject(File.ReadAllText(StatePath, Encoding.UTF8)) : null; }
            catch (Exception ex) { Log("state: " + ex.Message); return null; }
        }

        void SaveState(object state)
        {
            if (opt.SelfTest || state == null) return;
            try
            {
                string tmp = StatePath + ".tmp";
                File.WriteAllText(tmp, json.Serialize(state), new UTF8Encoding(false));
                if (File.Exists(StatePath)) File.Replace(tmp, StatePath, null); else File.Move(tmp, StatePath);
            }
            catch (Exception ex) { Log("save state: " + ex.Message); }
        }

        void OpenFolder(string agent)
        {
            string dir = string.IsNullOrEmpty(agent) ? workDir : Path.Combine(workDir, Safe(agent));
            Directory.CreateDirectory(dir);
            Process.Start(new ProcessStartInfo("explorer.exe", Quote(dir)) { UseShellExecute = true });
        }

        void OpenExternal(string url)
        {
            Uri u;
            if (!Uri.TryCreate(url, UriKind.Absolute, out u)) return;
            if (u.Scheme != Uri.UriSchemeHttp && u.Scheme != Uri.UriSchemeHttps) return;
            try { Process.Start(new ProcessStartInfo(u.AbsoluteUri) { UseShellExecute = true }); } catch { }
        }

        void LoadWindow()
        {
            try
            {
                string f = Path.Combine(dataDir, "window.json");
                if (opt.SelfTest || !File.Exists(f)) return;
                var d = json.Deserialize<Dictionary<string, object>>(File.ReadAllText(f));
                var r = new Rectangle(Int(d, "x", Left), Int(d, "y", Top), Int(d, "w", Width), Int(d, "h", Height));
                if (Screen.AllScreens.Any(s => s.Bounds.IntersectsWith(r))) Bounds = r;   // the strip is below the work area, so check the whole screen
                if (Bool(d, "max")) WindowState = FormWindowState.Maximized;
            }
            catch { }
        }

        void SaveWindow()
        {
            try
            {
                Rectangle r = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
                var d = new Dictionary<string, object> { { "x", r.X }, { "y", r.Y }, { "w", r.Width }, { "h", r.Height }, { "max", WindowState == FormWindowState.Maximized } };
                File.WriteAllText(Path.Combine(dataDir, "window.json"), json.Serialize(d));
            }
            catch { }
        }

        // ---------- the strip ----------
        // The window manager docks Squall in the strip below the work area (Nimbus). The page shows its strip layout while the window sits there.
        // Also docked: a window whose middle is below the work area (Storm, 21 Oct: "Not going in the strip", screenshot). On LIGHTNING the strip's
        // body is 194 px tall; Squall's strip minimum was 300, so Nimbus lifted it until its bottom fit, its top went 106 px above the work area,
        // this rule said "not docked", the normal 900 x 340 minimum came back, and Squall sat over the strip in its normal layout.
        internal static bool StripDocked(Rectangle bounds, Rectangle workArea)
        {
            return bounds.Top >= workArea.Bottom - 8 || (bounds.Bottom > workArea.Bottom && bounds.Top + bounds.Height / 2 >= workArea.Bottom);
        }

        // the strip layout is a 44 px bar over the chat; 150 lets it into LIGHTNING's 194 px strip body (Nimbus at 25% of 1080, less its bezel)
        internal const int StripMinHeight = 150;

        void CheckStrip()
        {
            if (WindowState == FormWindowState.Minimized) return;
            bool on = stripForced ?? StripDocked(Bounds, Screen.FromControl(this).WorkingArea);
            if (on == stripNow) return;
            stripNow = on;
            MinimumSize = on ? new Size(420, StripMinHeight) : new Size(900, 340);   // a quarter slot of the strip is about 470 px wide; the normal layout needs 900
            if (!on && !opt.SelfTest && (Width < 900 || Height < 340)) Size = new Size(Math.Max(Width, 900), Math.Max(Height, 340));
            if (pageReady && core != null) Post(new Dictionary<string, object> { { "event", "strip" }, { "on", on } });
        }

        // a test copy's place: wholly left of every screen, so it never shows. The watchdog closes a test copy with any part on a screen.
        Rectangle TestBounds(int w, int h)
        {
            Rectangle vs = SystemInformation.VirtualScreen;
            return new Rectangle(vs.Left - w - 400, vs.Top + 40, w, h);
        }

        // self-test only: the off-screen test window cannot be docked, so the test forces the strip on or off and sets the size.
        // Position and size change in one call, and the window stays off every screen after it.
        Dictionary<string, object> StripTest(Dictionary<string, object> a)
        {
            if (a.ContainsKey("on")) { stripForced = Bool(a, "on"); CheckStrip(); }
            if (a.ContainsKey("width") && a.ContainsKey("height"))
            {
                Rectangle t = TestBounds(Convert.ToInt32(a["width"]), Convert.ToInt32(a["height"]));
                SetBounds(t.X, t.Y, t.Width, t.Height);
            }
            if (Bounds.IntersectsWith(SystemInformation.VirtualScreen)) throw new InvalidOperationException("the test window would be on a screen: refused");
            CheckStrip();
            return new Dictionary<string, object> { { "strip", stripNow }, { "width", Width }, { "height", Height }, { "x", Left } };
        }

        // ---------- self-test ----------
        // Up to 4 chiefs (Storm: "Make it where I can have up to 4 chiefs"). A chief is a teammate with "lead": true: it's pinned with a crown,
        // leads the group chats it's in, and only Storm can rename or delete it. The team always keeps at least one.
        object TeamChief(Dictionary<string, object> a)
        {
            string name = Str(a, "name").Trim();
            bool chief = Bool(a, "chief");
            Dictionary<string, object> agent = null;
            int chiefs = 0;
            foreach (object o in TeamAgents())
            {
                var d = o as Dictionary<string, object>;
                if (d == null) continue;
                if (Bool(d, "lead")) chiefs++;
                if (string.Equals(Str(d, "name"), name, StringComparison.OrdinalIgnoreCase)) agent = d;
            }
            if (agent == null) throw new ArgumentException(name + " isn't on the team.");
            bool was = Bool(agent, "lead");
            if (chief && !was && chiefs >= 4) throw new InvalidOperationException("There can be up to 4 chiefs.");
            if (!chief && was && chiefs <= 1) throw new InvalidOperationException("The team needs at least one chief.");
            agent["lead"] = chief;
            SaveTeam();
            Log("team: " + Str(agent, "name") + (chief ? " is a chief" : " is no longer a chief"));
            return new Dictionary<string, object> { { "name", Str(agent, "name") }, { "lead", chief } };
        }

        // ---------- offline voice: Vosk listens, Piper speaks (Voice.cs). The page sends the mic in 16 kHz chunks ----------
        Voice voice;
        int voiceChunks, voiceSeq;
        bool voiceWhisper;   // a second pass is on (Whisper or Parakeet), and its files are there
        bool voiceParakeet;   // the second pass is Parakeet instead of Whisper
        bool voiceCall;       // a voice call: each phrase is sent the moment it ends, so no second pass (Storm: "make the voice chat send the message faster")
        bool voiceCallWait;   // Settings → Speed: a call's phrase waits up to 1.5 s for Whisper's words before it is sent
        // warm Parakeet per phrase in calls (ParakeetWarm.cs), for phrases up to 8 s (CallParakeetMaxBytes): on the call test (lab\call-accuracy)
        // that took words wrong from 36.6% to 30.4% over five rooms, and 4 to 6 times fewer in fan or game noise. Longer phrases are other voices
        // merged with Storm's, where Parakeet writes the other voices down too, so they stay with Whisper
        const bool CallParakeet = true;
        const int CallParakeetMaxBytes = 16000 * 2 * 8;
        string voiceWords = "";   // the team's names, so Whisper hears them right ("low obsidian" was Vosk's try at a name)
        readonly SemaphoreSlim whisperGate = new SemaphoreSlim(1, 1);   // one Whisper job at a time: two at once fought over the CPU (a 6 s phrase took 10 s, 17 Oct)
        string TtsDir { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Squall", "tts"); } }
        Voice VoiceEngine()
        {
            if (voice != null) return voice;
            string dir = Voice.Find(appDir);
            if (dir == null) throw new FileNotFoundException("The offline voice files aren't installed (a voice folder next to Squall).");
            voice = new Voice(dir) { Busy = GameRunning };
            return voice;
        }
        Task<object> VoiceStartAsync(int rate, string engine)
        {
            var v = VoiceEngine();
            return Task.Run(() =>
            {
                var t0 = DateTime.Now;
                v.Start(rate);   // the first start loads the model (a few seconds)
                bool found = v.HasWhisper, pk = v.HasParakeet;
                voiceParakeet = engine == "parakeet" && pk;
                voiceWhisper = voiceParakeet || (engine == "whisper" || engine == "parakeet") && found;   // Parakeet asked for but not installed: Whisper does the passes
                if (voiceWhisper && found && (!voiceCall || voiceCallWait)) v.StartServer(voiceWords);   // dictation's phrases go to the warm server: about a second each, not 4 to 5 s (with Parakeet on too: it does the final pass)
                // an accurate call (Settings → Speed) writes each phrase with warm Parakeet (Storm: "Make voice calls have more accurate transcription"):
                // on the call test it cut the words a call got wrong from Whisper's level to well under half, at about the same speed
                // off until the call test shows it ahead in every condition: with other people talking in the room it wrote their words down too
                bool warmPk = CallParakeet && voiceCall && voiceCallWait && voiceWhisper && pk;
                if (warmPk) v.StartParakeetWarm(Application.ExecutablePath);
                if (voiceEcho) StartEcho(); else StopEcho();
                Log("voice: listening at " + rate + " Hz with " + (voiceParakeet ? "Vosk + Parakeet" : voiceWhisper ? "Vosk + Whisper" : "Vosk") + (warmPk ? " + warm Parakeet per phrase (" + v.ParakeetNote + ")" : "") + (engine == "parakeet" && !pk ? " (Parakeet isn't installed)" : "") + (engine == "whisper" && !found ? " (Whisper isn't installed)" : "") + " (ready in " + (DateTime.Now - t0).TotalSeconds.ToString("0.0") + " s)");
                return (object)new Dictionary<string, object> { { "whisper", voiceWhisper }, { "whisperFound", found }, { "parakeet", voiceParakeet }, { "parakeetFound", pk } };
            });
        }
        object VoiceAudio(string b64)
        {
            if (voice == null || b64.Length == 0) return new Dictionary<string, object> { { "kind", "off" }, { "text", "" } };
            byte[] pcm = Convert.FromBase64String(b64);
            var ec = echo;
            if (ec != null)
            {
                try { pcm = ec.Process(pcm); EchoReport(ec); }
                catch (Exception e) { Log("echo: stopped after an error: " + e.Message); StopEcho(); }
            }
            // noise cancelling (Denoise.cs) for Vosk only: Vosk hears the cleaned audio to cut phrases, Whisper and Parakeet get the original
            // (cleaning it for them too made Parakeet worse in every room on the call test; for Vosk only it cut fan-noise errors 4.8 -> 2.7%)
            byte[] heard = pcm;
            if (VoiceDenoise)
            {
                if (denoise == null) denoise = new NoiseSuppressor();
                try { heard = denoise.Process(pcm); }
                catch (Exception e) { Log("denoise: off after an error: " + e.Message); VoiceDenoise = false; heard = pcm; }
            }
            string[] r = voice.Feed(heard, pcm);
            voiceChunks++;
            var res = new Dictionary<string, object> { { "kind", r[0] }, { "text", r[1] } };
            if (r[0] == "final")
            {
                byte[] said = voice.TakeUtterance();
                if (r[1].Length > 0) Log("voice: heard \"" + Clip(r[1], 200) + "\"");   // what Vosk heard, for checking accuracy
                int fix = voiceWhisper && (!voiceCall || voiceCallWait) && r[1].Length > 0 && said != null ? WhisperFix(said, voice.UtteranceRate, r[1]) : 0;
                if (fix > 0) res["seq"] = fix;
            }
            else if (r[0] == "noise")
            {
                Log("voice: left out what sounded like noise: \"" + Clip(r[1], 120) + "\"");   // Vosk was unsure of it (its word confidence)
            }
            return res;
        }
        // ---------- Squall's own echo canceller in calls (Echo.cs, Loopback.cs; Storm picked "Our own canceller", 2026-10-18) ----------
        bool voiceEcho;          // this call cleans the mic of the speakers' sound
        Loopback loopback;       // hears what the speakers play
        volatile EchoCanceller echo;
        NoiseSuppressor denoise;            // the mic's noise canceller (Denoise.cs), one per recording
        // Storm, 19 Oct: only voice reaches the speech models. For Vosk only (Whisper and Parakeet keep the original audio): on the full call
        // test the words a call gets wrong fell from 30.4% to 23.6% over five rooms (music+voices 62.8 -> 38.8%, loud 79.3 -> 70.7%, quiet
        // 2.1 -> 0.5%, game 3.2 -> 1.6%, fan 4.8 -> 6.4%; lab\call-accuracy\run-denoise-vosk-full). Cleaning it for every engine made all worse.
        bool VoiceDenoise = true;
        DateTime echoLogAt, echoPostAt;
        void StartEcho()
        {
            try
            {
                if (loopback == null) loopback = new Loopback();
                if (!loopback.Start()) { Log("echo: couldn't hear the speakers, so the call has no echo canceller: " + loopback.Error); echo = null; return; }
                echo = new EchoCanceller(loopback, lastEchoDelay);
                echoLogAt = echoPostAt = DateTime.Now;
                Log("echo: Squall's own echo canceller is on (speakers: " + loopback.Format + ")");
            }
            catch (Exception e) { Log("echo: couldn't start: " + e.Message); echo = null; }
        }
        void StopEcho()
        {
            var ec = echo;
            echo = null;
            if (ec != null) { EchoReport(ec, true); lastEchoDelay = ec.Delay; }   // the next call starts where this one found the speakers
            if (loopback != null) { try { loopback.Stop(); } catch { } }
        }
        // every 10 s of a call (and when it ends): how much speaker sound was taken out, in the log; every 2 s, the number on the call screen
        void EchoReport(EchoCanceller ec, bool final = false)
        {
            var now = DateTime.Now;
            var core = ec.Core;
            if (final || (now - echoLogAt).TotalSeconds >= 10)
            {
                double db = core.TakeErle();
                int all = Math.Max(1, core.FramesAll);
                Log("echo: " + (core.FramesFar > 0 ? "speaker sound cut by " + db.ToString("0.0") + " dB" : "the speakers were quiet") + " (delay " + (ec.Delay / 16.0).ToString("0") + " ms, speakers on " + (100 * core.FramesFar / all) + "% of the time, you talking over them " + (100 * core.FramesTalk / all) + "%" + (core.Resets > 0 ? ", " + core.Resets + " restart(s)" : "") + ")" + (final ? ", call ended" : ""));
                core.FramesAll = core.FramesFar = core.FramesTalk = 0;
                echoLogAt = now;
                lastEchoDb = db;
            }
            if (!final && (now - echoPostAt).TotalSeconds >= 2)
            {
                echoPostAt = now;
                bool on = core.FramesFar > 0 || lastEchoDb > 0;
                try { BeginInvoke((Action)(() => Post(new Dictionary<string, object> { { "event", "echoStats" }, { "on", on }, { "learned", core.Converged }, { "db", Math.Round(lastEchoDb) } }))); } catch { }
            }
        }
        double lastEchoDb;
        int lastEchoDelay;
        // a long message in one or two short sentences, by Haiku with no tools and no connectors (Storm: "a button under each bot message
        // that gives a short summary, so he doesn't have to read long messages"). About 15 s, mostly Claude Code starting
        Task<object> SummarizeAsync(string text)
        {
            text = Clip(text ?? "", 12000);
            if (opt.Mock) { string first = text.Split(new[] { ". " }, 2, StringSplitOptions.None)[0]; return Task.FromResult((object)("In short: " + Clip(first, 140))); }
            if (!File.Exists(claudePath)) throw new FileNotFoundException("Claude Code isn't installed at " + claudePath);
            return Task.Run(() =>
            {
                string cwd = Path.Combine(workDir, "_oneshot");
                Directory.CreateDirectory(cwd);
                var psi = new ProcessStartInfo(claudePath, string.Join(" ", new[] { "-p", "--model", "haiku", "--output-format", "text", "--tools", "", "--strict-mcp-config", "--disable-slash-commands", "--max-turns", "1" }.Select(Quote)))
                {
                    UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
                    StandardOutputEncoding = Encoding.UTF8, WorkingDirectory = cwd
                };
                using (var p = Process.Start(psi))
                {
                    var w = new StreamWriter(p.StandardInput.BaseStream, new UTF8Encoding(false));
                    w.Write("Summarize this message for Storm in one or two short sentences: what it says and anything he needs to do. Plain words, no lists, no preamble.\n\nMessage:\n" + text);
                    w.Close();
                    var outText = p.StandardOutput.ReadToEndAsync();
                    p.StandardError.ReadToEndAsync();
                    if (!p.WaitForExit(60000)) { try { p.Kill(); } catch { } throw new TimeoutException("The summary took too long."); }
                    string s = outText.Result.Trim();
                    if (s.Length == 0) throw new InvalidOperationException("No summary came back.");
                    return (object)Clip(s, 600);
                }
            });
        }
        // the judge bot (Storm, 19 Oct: "a bot that checks the results of a model at the end of its turn and decides if it is high quality
        // enough"; a toggle under the send bar): Haiku, with no tools, reads what Storm asked and the teammate's reply and says PASS or RETRY
        // with its reasons. The page sends a RETRY back to the teammate once
        Task<object> JudgeAsync(string ask, string reply, string bot)
        {
            ask = Clip(ask ?? "", 6000); reply = Clip(reply ?? "", 14000);
            if (opt.Mock) return Task.FromResult((object)new Dictionary<string, object> { { "verdict", reply.Trim().Length < 3 ? "retry" : "pass" }, { "reasons", reply.Trim().Length < 3 ? "The reply is empty." : "" } });
            if (!File.Exists(claudePath)) throw new FileNotFoundException("Claude Code isn't installed at " + claudePath);
            return Task.Run(() =>
            {
                string cwd = Path.Combine(workDir, "_oneshot");
                Directory.CreateDirectory(cwd);
                var psi = new ProcessStartInfo(claudePath, string.Join(" ", new[] { "-p", "--model", "haiku", "--output-format", "text", "--tools", "", "--strict-mcp-config", "--disable-slash-commands", "--max-turns", "1" }.Select(Quote)))
                {
                    UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
                    StandardOutputEncoding = Encoding.UTF8, WorkingDirectory = cwd
                };
                using (var p = Process.Start(psi))
                {
                    var w = new StreamWriter(p.StandardInput.BaseStream, new UTF8Encoding(false));
                    w.Write("You are the judge on Storm's AI team. Storm asked his teammate " + (bot ?? "a teammate") + " for something, and the teammate has finished its turn. " +
                        "Decide whether the reply is high enough quality to hand to Storm: it does what he asked (or says plainly why it can't), it is correct as far as you can tell, " +
                        "it doesn't claim work it didn't show, and it is clear and to the point. Waiting on Storm for a real decision or permission is fine. Be fair, not picky: style alone is never a reason. " +
                        "Answer with PASS or RETRY on the first line, then, for RETRY only, one to three short reasons the teammate can act on, one per line. Nothing else.\n\n" +
                        "What Storm asked:\n" + ask + "\n\nThe teammate's reply:\n" + reply);
                    w.Close();
                    var outText = p.StandardOutput.ReadToEndAsync();
                    p.StandardError.ReadToEndAsync();
                    if (!p.WaitForExit(90000)) { try { p.Kill(); } catch { } throw new TimeoutException("The judge took too long."); }
                    string s = outText.Result.Trim();
                    if (s.Length == 0) throw new InvalidOperationException("The judge said nothing.");
                    var lines = s.Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim().TrimStart('-', '*', ' ')).Where(x => x.Length > 0).ToList();
                    bool retry = lines[0].ToUpperInvariant().Contains("RETRY");
                    return (object)new Dictionary<string, object> { { "verdict", retry ? "retry" : "pass" }, { "reasons", retry ? Clip(string.Join("\n", lines.Skip(1).Take(3)), 800) : "" } };
                }
            });
        }
        // self-test: a voice call end to end. Piper says Storm's two phrases while "the speakers" play another voice through a made-up room
        // (after 6 s of the speakers alone, as when a game is already playing); the chunks go through the echo canceller (with that speaker
        // sound as its reference) or not, then Vosk and Whisper, as a call's do. The page decides what the call sends and scores the words
        Task<object> CallSelfTestAsync(bool useEcho)
        {
            var v = VoiceEngine();
            string dir = Path.Combine(opt.SelfTestDir, "tts");
            return Task.Run(() =>
            {
                const int rate = 16000, lead = rate * 6;
                voiceWords = "Fox Obsidian Squall Storm"; voiceCall = true; voiceCallWait = true; voiceParakeet = false;
                v.Start(rate);
                voiceWhisper = v.HasWhisper;
                v.StartServer(voiceWords);
                Func<byte[], float[]> fl = b => { var f = new float[b.Length / 2]; for (int i = 0; i < f.Length; i++) f[i] = BitConverter.ToInt16(b, i * 2) / 32768f; return f; };
                float[] p1 = fl(v.SayPcm16k("please check the leaderboard script", dir)), p2 = fl(v.SayPcm16k("tell obsidian to update the notes", dir));
                float[] other = fl(v.SayPcm16k("the quick brown fox jumps over the lazy dog, and the music keeps playing in the game tonight while everyone talks", dir));
                int n = lead + rate / 2 + p1.Length + rate * 14 / 10 + p2.Length + rate * 3 / 2;
                var near = new float[n];
                Array.Copy(p1, 0, near, lead + rate / 2, p1.Length);
                Array.Copy(p2, 0, near, lead + rate / 2 + p1.Length + rate * 14 / 10, p2.Length);
                var farS = new float[n + 4096];
                for (int i = 0; i < farS.Length; i++) farS[i] = other[i % other.Length] * 0.7f;
                var r = new Random(5);
                var h = new double[600];
                for (int k = 0; k < h.Length; k++) h[k] = 0.6 * Math.Exp(-k / 120.0) * (k == 0 ? 1 : (r.NextDouble() - 0.5));
                var mic = new float[n];
                for (int i = 0; i < n; i++) { double s = near[i]; for (int k = 0; k < h.Length; k++) { int j = i - 1237 - k; if (j >= 0) s += farS[j] * h[k]; } mic[i] = (float)Math.Max(-1, Math.Min(1, s)); }
                var fake = new SelfTestFar { Sound = farS };
                echo = useEcho ? new EchoCanceller(fake) : null;
                var finals = new List<object>();
                int chunk = 4096;
                for (int fed = 0; fed < n; fed += chunk)
                {
                    int len = Math.Min(chunk, n - fed);
                    fake.Have = fed + len + 1600;
                    var b = new byte[len * 2];
                    for (int i = 0; i < len; i++) { short s = (short)Math.Round(mic[fed + i] * 32767); b[i * 2] = (byte)(s & 0xff); b[i * 2 + 1] = (byte)((s >> 8) & 0xff); }
                    var res = VoiceAudio(Convert.ToBase64String(b)) as Dictionary<string, object>;
                    if (res != null && Convert.ToString(res["kind"]) == "final" && Convert.ToString(res["text"]).Length > 0)
                        finals.Add(new Dictionary<string, object> { { "text", res["text"] }, { "seq", res.ContainsKey("seq") ? res["seq"] : 0 }, { "at", (fed + len) / (double)rate } });
                    Thread.Sleep(15);
                }
                fake.Have = n + 4096 + 1600;
                var tail = VoiceAudio(Convert.ToBase64String(new byte[32000])) as Dictionary<string, object>;   // a second of quiet ends the last phrase
                if (tail != null && Convert.ToString(tail["kind"]) == "final" && Convert.ToString(tail["text"]).Length > 0)
                    finals.Add(new Dictionary<string, object> { { "text", tail["text"] }, { "seq", tail.ContainsKey("seq") ? tail["seq"] : 0 }, { "at", n / (double)rate + 1 } });
                var ec = echo;
                double db = ec != null ? ec.Core.TakeErle() : 0;
                echo = null;
                voiceCall = false;
                return (object)new Dictionary<string, object> { { "finals", finals }, { "lead", lead / (double)rate }, { "echoDb", Math.Round(db, 1) }, { "delay", ec != null ? ec.Delay : 0 } };
            });
        }
        // self-test: a made-up room through the real canceller (speakers 1,200 samples late, a voice over them at the end)
        Task<object> EchoSelfTest()
        {
            return Task.Run(() =>
            {
                const int rate = 16000, n = rate * 10;
                var r = new Random(1);
                var farS = new float[n];
                double env = 0, y1 = 0, y2 = 0; int left = 0; bool on = false;
                for (int i = 0; i < n; i++)
                {
                    if (left <= 0) { on = !on; left = on ? r.Next(1900, 4800) : r.Next(800, 3200); }
                    left--; env += ((on ? 1 : 0) - env) * 0.004;
                    double v = (r.NextDouble() * 2 - 1) + 1.9 * 0.98 * Math.Cos(2 * Math.PI * 700 / rate) * y1 - 0.98 * 0.98 * y2; y2 = y1; y1 = v;
                    farS[i] = (float)(env * 0.03 * v);
                }
                var h = new double[600];   // the room: a direct path, then a decaying tail of reflections
                for (int k = 0; k < h.Length; k++) h[k] = 0.5 * Math.Exp(-k / 120.0) * (k == 0 ? 1 : (r.NextDouble() - 0.5));
                var mic = new float[n];
                for (int i = 0; i < n; i++) { double s = 0; for (int k = 0; k < h.Length; k++) { int j = i - 1237 - k; if (j >= 0) s += farS[j] * h[k]; } mic[i] = (float)s; }
                var far = new SelfTestFar { Sound = farS };
                var ec = new EchoCanceller(far);
                double inE = 0, outE = 0;
                for (int fed = 0; fed + 4096 <= n; fed += 4096)
                {
                    far.Have = fed + 4096 + 1600;
                    var b = new byte[8192];
                    for (int i = 0; i < 4096; i++) { short s = (short)Math.Max(-32768, Math.Min(32767, Math.Round(mic[fed + i] * 32767))); b[i * 2] = (byte)(s & 0xff); b[i * 2 + 1] = (byte)((s >> 8) & 0xff); }
                    var o = ec.Process(b);
                    if (fed >= rate * 7) for (int i = 0; i < o.Length / 2; i++) { double x = mic[fed + i], y = BitConverter.ToInt16(o, i * 2) / 32768.0; inE += x * x; outE += y * y; }
                }
                return (object)new Dictionary<string, object> { { "db", Math.Round(10 * Math.Log10((inE + 1e-12) / (outE + 1e-12)), 1) }, { "delay", ec.Delay }, { "moves", ec.Moves } };
            });
        }
        sealed class SelfTestFar : IFarEnd
        {
            public float[] Sound; public long Have;
            public long Written { get { return Have; } }
            public int Read(long from, float[] dst) { int got = 0; for (int i = 0; i < dst.Length; i++) { long k = from + i; if (k >= 0 && k < Have && k < Sound.Length) { dst[i] = Sound[k]; got++; } else dst[i] = 0; } return got; }
        }

        object VoiceStopNow(string mode)
        {
            StopEcho();
            denoise = null;   // the next recording learns the room's noise afresh
            if (mode == "call" && voice != null) voice.StopParakeetWarm();   // warm Parakeet holds about a gigabyte: it goes when the call ends
            string last = voice != null ? voice.Stop() : "";
            byte[] whole = voice != null ? voice.TakeSession() : null;
            Log("voice: stopped after " + voiceChunks + " chunks" + (last.Length > 0 ? ", last words \"" + Clip(last, 120) + "\"" : ""));
            voiceChunks = 0;
            var res = new Dictionary<string, object> { { "text", last } };
            byte[] said = voice != null ? voice.TakeUtterance() : null;
            bool full = voiceWhisper && mode == "dictate" && whole != null && voice != null && whole.Length >= voice.UtteranceRate * 2;
            int lastFix = voiceWhisper && !full && mode != "call" && last.Length > 0 && said != null ? WhisperFix(said, voice.UtteranceRate, last) : 0;   // the full passes cover the last words too
            if (lastFix > 0) res["seq"] = lastFix;
            // dictation's last passes (Storm: "Make the voice dictation do multiple passes over the audio to be more accurate", then "Make it do 5
            // passes"): three takes on the whole recording, with the sentences around each phrase to go on, and a vote between them
            if (full) res["fullSeq"] = WhisperFull(whole, voice.UtteranceRate);
            return res;
        }
        // Dictation's passes 3 to 5 (Storm: "Make it do 5 passes over the audio"; Vosk live and Whisper per phrase are 1 and 2): three takes on
        // the whole recording, each done differently so they don't all make the same mistake, then a word-by-word vote (Voice.Vote).
        // The page shows each pass and swaps the result in if Storm hasn't edited the box.
        int WhisperFull(byte[] pcm, int rate)
        {
            int seq = ++voiceSeq;
            var v = voice;
            string dir = TtsDir, words = voiceWords;
            bool pk = voiceParakeet;
            Task.Run(() =>
            {
                var t0 = DateTime.Now;
                if (pk)
                {
                    // Parakeet is far more accurate than Whisper base, so its take is the result: a vote with two Whisper takes could outvote it.
                    // The Whisper takes only run when Parakeet gives nothing back
                    try { BeginInvoke((Action)(() => Post(new Dictionary<string, object> { { "event", "voicePass" }, { "seq", seq }, { "pass", 3 }, { "of", 3 } }))); } catch { }
                    string best = "";
                    whisperGate.Wait();
                    try { best = Voice.NameCase(v.Parakeet(pcm, rate, dir), words); } catch (Exception e) { Log("voice: Parakeet failed: " + e.Message); }
                    finally { whisperGate.Release(); }
                    Log("voice: Parakeet's final pass over " + (pcm.Length / 2.0 / rate).ToString("0.0") + " s of audio in " + (DateTime.Now - t0).TotalSeconds.ToString("0.0") + " s: \"" + Clip(best, 200) + "\"");
                    if (best.Trim().Length > 0)
                    {
                        try { BeginInvoke((Action)(() => Post(new Dictionary<string, object> { { "event", "voiceFull" }, { "seq", seq }, { "text", best }, { "by", "Parakeet" } }))); } catch { }
                        return;
                    }
                }
                byte[] louder = Voice.Louder(pcm);
                var takes = new List<KeyValuePair<string, Func<string>>> {
                    new KeyValuePair<string, Func<string>>("beam search with names", () => v.Whisper(pcm, rate, dir, words, "-bs 5")),
                    new KeyValuePair<string, Func<string>>("louder, with names", () => v.Whisper(louder, rate, dir, words)),
                    new KeyValuePair<string, Func<string>>("louder, beam search, no names", () => v.Whisper(louder, rate, dir, "", "-bs 5")) };
                var heard = new List<string>();
                for (int i = 0; i < takes.Count; i++)
                {
                    int pass = 3 + i;
                    try { BeginInvoke((Action)(() => Post(new Dictionary<string, object> { { "event", "voicePass" }, { "seq", seq }, { "pass", pass }, { "of", 5 } }))); } catch { }
                    string text = "";
                    var t1 = DateTime.Now;
                    whisperGate.Wait();
                    try { text = takes[i].Value(); } catch (Exception e) { Log("voice: pass " + pass + " failed: " + e.Message); }
                    finally { whisperGate.Release(); }
                    Log("voice: pass " + pass + " (" + takes[i].Key + ") in " + (DateTime.Now - t1).TotalSeconds.ToString("0.0") + " s: \"" + Clip(text, 200) + "\"");
                    heard.Add(text);
                }
                string voted = Voice.Vote(heard[0], heard[1], heard[2]);
                Log("voice: 5 passes over " + (pcm.Length / 2.0 / rate).ToString("0.0") + " s of audio in " + (DateTime.Now - t0).TotalSeconds.ToString("0.0") + " s; the vote: \"" + Clip(voted, 200) + "\"");
                try { BeginInvoke((Action)(() => Post(new Dictionary<string, object> { { "event", "voiceFull" }, { "seq", seq }, { "text", voted } }))); } catch { }
            });
            return seq;
        }
        // Whisper writes a finished phrase down again in the background; the page swaps Vosk's words for Whisper's when they arrive
        volatile int latestFix;   // the newest phrase sent to Whisper: an older one still waiting for it is passed over
        int WhisperFix(byte[] pcm, int rate, string vosk)
        {
            var v = voice;
            // a call with warm Parakeet takes short phrases too ("yes do it" is a second): Parakeet doesn't invent words for them the way Whisper does
            bool quick = voiceCall && v != null && v.ParakeetWarmOn && pcm != null && pcm.Length <= CallParakeetMaxBytes;
            if (pcm == null || pcm.Length < (quick ? rate * 2 * 3 / 10 : rate * 2)) return 0;   // under a second: Whisper makes words up for a sound this short
            int seq = ++voiceSeq;
            latestFix = seq;
            string dir = TtsDir;
            Task.Run(() =>
            {
                string text = "", by = "Whisper";
                var t0 = DateTime.Now;
                whisperGate.Wait();
                bool stale = false;
                try
                {
                    stale = seq != latestFix;   // phrases came faster than Whisper takes them: a newer one is waiting, so this one would arrive too late
                    // in a call, warm Parakeet writes the phrase (about a second, far fewer wrong words); Whisper takes it when the helper can't
                    string pk = !stale && quick ? v.ParakeetQuick(pcm, rate, voiceWords, 6000) : null;
                    // a take far longer than what Vosk heard has other voices in it: Whisper takes the phrase instead (the rule the call test scored best)
                    Func<string, int> words = s => (s ?? "").Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).Length;
                    if (pk != null && words(pk) > words(vosk) * 1.5 + 2) { Log("voice: Parakeet's take is much longer than Vosk's, so Whisper takes it: \"" + Clip(pk, 120) + "\""); pk = null; }
                    // a take stuck in a loop ("go, go, go, go") is Parakeet writing music down: Whisper takes it (call test, music: 38.8% wrong words to 26.6%)
                    // Parakeet heard nothing in a phrase over a second (loud rooms): Whisper takes it, as the call test scores it, instead of Vosk's guess staying
                    if (pk != null && pk.Trim().Length == 0 && pcm.Length >= rate * 2) pk = null;
                    if (pk != null && Voice.Loops(pk)) { Log("voice: Parakeet's take loops, so Whisper takes it: \"" + Clip(pk, 120) + "\""); pk = null; }
                    if (pk != null) { text = pk; by = "Parakeet"; }
                    // each phrase goes to Whisper (the warm server: about a second), even with Parakeet on: parakeet-cli loads its 638 MiB model
                    // for every run, so outside calls it writes the whole recording down once, at the end
                    // in a call a phrase is only worth so much waiting (the call sends Vosk's words after 6 s): whisper-cli gets 8 s at most,
                    // so one stuck phrase can't hold up the next (a 26.5 s one did, 18 Oct)
                    else if (!stale && pcm.Length >= rate * 2) text = voiceParakeet && !v.HasWhisper ? v.Parakeet(pcm, rate, dir) : v.Whisper(pcm, rate, dir, voiceWords, "", voiceCall ? 8000 : 30000);
                }
                catch (Exception e) { Log("voice: " + (voiceParakeet && !v.HasWhisper ? "Parakeet" : "Whisper") + " failed: " + e.Message); }
                finally { whisperGate.Release(); }
                if (stale) { Log("voice: passed over \"" + Clip(vosk, 120) + "\" for a newer phrase"); return; }
                Log("voice: " + (by == "Parakeet" ? "Parakeet " + (DateTime.Now - t0).TotalSeconds.ToString("0.0") + " s (warm)" : "Whisper " + (DateTime.Now - t0).TotalSeconds.ToString("0.0") + " s" + (v.LastFromServer ? " (warm server)" : " (whisper-cli: " + Clip(v.ServerNote, 90) + ")") + (quick ? " (warm Parakeet: " + Clip(v.ParakeetNote, 80) + ")" : "")) + ": \"" + Clip(text, 200) + "\" (Vosk heard \"" + Clip(vosk, 120) + "\")");
                try { BeginInvoke((Action)(() => Post(new Dictionary<string, object> { { "event", "voiceFix" }, { "seq", seq }, { "text", text }, { "vosk", vosk }, { "by", by } }))); } catch { }   // the window may be closing
            });
            return seq;
        }
        // self-test: warm Parakeet (the helper process, as a call starts it) writes a Piper phrase down
        Task<object> ParakeetWarmTestAsync(string phrase)
        {
            var v = VoiceEngine();
            string dir = Path.Combine(opt.SelfTestDir, "tts");
            return Task.Run(() =>
            {
                if (!v.HasParakeet) return (object)new Dictionary<string, object> { { "skipped", "Parakeet isn't installed" } };
                v.StartParakeetWarm(Application.ExecutablePath);
                byte[] pcm = v.SayPcm16k(phrase, dir);
                var t0 = DateTime.Now;
                string first = v.ParakeetQuick(pcm, 16000, "Fox Obsidian Squall Storm", 8000);   // the model loads with the first phrase
                double load = (DateTime.Now - t0).TotalSeconds;
                t0 = DateTime.Now;
                string heard = v.ParakeetQuick(pcm, 16000, "Fox Obsidian Squall Storm", 8000);
                return (object)new Dictionary<string, object> { { "heard", heard ?? "" }, { "first", first ?? "" }, { "loadSeconds", Math.Round(load, 1) }, { "seconds", Math.Round((DateTime.Now - t0).TotalSeconds, 1) }, { "note", v.ParakeetNote } };
            });
        }
        Task<object> WhisperTestAsync(string phrase)
        {
            var v = VoiceEngine();
            string dir = Path.Combine(opt.SelfTestDir, "tts");
            return Task.Run(() =>
            {
                var t0 = DateTime.Now;
                string heard = v.WhisperRoundTrip(phrase, dir);
                return (object)new Dictionary<string, object> { { "heard", heard }, { "seconds", Math.Round((DateTime.Now - t0).TotalSeconds, 1) } };
            });
        }
        // self-test: the same round trip through the warm server (started here with no team words, as the test's take has none)
        Task<object> WhisperServerTestAsync(string phrase)
        {
            var v = VoiceEngine();
            string dir = Path.Combine(opt.SelfTestDir, "tts");
            return Task.Run(() =>
            {
                v.StartServer("");
                var t0 = DateTime.Now;
                string heard = v.WhisperRoundTrip(phrase, dir);
                return (object)new Dictionary<string, object> { { "heard", heard }, { "seconds", Math.Round((DateTime.Now - t0).TotalSeconds, 1) }, { "server", v.LastFromServer } };
            });
        }
        // what Settings → Voice says about the warm server (Storm's ask: see whether it's on)
        string VoiceStatusText()
        {
            if (voice == null) return "Speech: not started yet. It starts with dictation or a voice call.";
            if (voice.ParakeetWarmOn) return "Speech: Parakeet is loaded for the call, so each phrase is written down carefully in about a second.";
            if (voice.ServerRunning) return "Speech: the warm Whisper server is running, so each phrase takes about a second.";
            if (GameRunning()) return "Speech: the warm server stays off while a game is running; phrases use whisper-cli.";
            return "Speech: the warm server is off. It starts with dictation or a voice call and stops after three quiet minutes.";
        }
        Voice dictVoice;   // the self-test's dictation run (dictationCheck reads its server counts)
        int dictBefore;
        // self-test: dictation's own path, with Piper saying the phrase in place of the microphone. The chunks go through VoiceAudio the way the
        // page's mic chunks do, Vosk finds the phrase, the warm server writes it down (voiceFix events), and the five-pass vote follows at the end
        Task<object> DictationTestAsync(string phrase, bool parakeet)
        {
            var v = VoiceEngine();
            string dir = Path.Combine(opt.SelfTestDir, "tts");
            return Task.Run(() =>
            {
                voiceWords = "Fox Obsidian Squall Storm"; voiceCall = false; voiceCallWait = false; voiceParakeet = parakeet && v.HasParakeet;   // with Parakeet: Whisper per phrase, Parakeet at the end
                v.Start(16000);
                voiceWhisper = v.HasWhisper;
                voiceChunks = 0;
                v.StartServer(voiceWords);
                int before = v.ServerTakes, phrases = 0;
                dictVoice = v; dictBefore = before;   // dictationCheck reads what the server wrote after this, once the page has its words
                byte[] pcm = v.SayPcm16k(phrase, dir);
                for (int off = 0; off < pcm.Length; off += 8000)   // quarter-second chunks, as the page sends them
                {
                    int n = Math.Min(8000, pcm.Length - off);
                    byte[] part = new byte[n];
                    Buffer.BlockCopy(pcm, off, part, 0, n);
                    var r = VoiceAudio(Convert.ToBase64String(part)) as Dictionary<string, object>;
                    if (r != null && r.ContainsKey("seq")) phrases++;
                    Thread.Sleep(40);
                }
                var tail = VoiceAudio(Convert.ToBase64String(new byte[32000])) as Dictionary<string, object>;   // a second of silence ends the last phrase
                if (tail != null && tail.ContainsKey("seq")) phrases++;
                VoiceStopNow("dictate");   // the five-pass vote runs in the background from here
                return (object)new Dictionary<string, object> { { "phrases", phrases }, { "serverTakes", v.ServerTakes - before }, { "note", v.ServerNote }, { "parakeet", voiceParakeet } };
            });
        }
        Task<object> SpeakAsync(string text)
        {
            var v = VoiceEngine();
            string dir = TtsDir;
            return Task.Run(() => (object)new Dictionary<string, object> { { "url", "https://squall-tts.local/" + Path.GetFileName(v.Speak(text, dir)) } });
        }
        Task<object> VoiceTestAsync(string phrase)
        {
            var v = VoiceEngine();
            string dir = Path.Combine(opt.SelfTestDir, "tts");
            return Task.Run(() =>
            {
                var t0 = DateTime.Now;
                string heard = v.RoundTrip(phrase, dir);
                return (object)new Dictionary<string, object> { { "heard", heard }, { "seconds", Math.Round((DateTime.Now - t0).TotalSeconds, 1) } };
            });
        }

        async Task<object> CaptureAsync(string name)
        {
            string safe = Safe(string.IsNullOrEmpty(name) ? "shot" : name);
            string path = Path.Combine(opt.SelfTestDir, safe + ".png");
            var fs = File.Create(path);
            var shot = core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, fs);
            Task closeFile = shot.ContinueWith(t => { try { fs.Dispose(); } catch { } });   // the file closes when the capture ends, stalled or not
            // a capture can stall (seen on 2026.10.17.1352 when the window is minimized): log what the page is doing, then let the test go on
            if (await Task.WhenAny(shot, Task.Delay(15000)) == shot) return path;
            string page = "no answer";
            try
            {
                var js = core.ExecuteScriptAsync("document.readyState + ' ' + Math.round(performance.now())");
                if (await Task.WhenAny(js, Task.Delay(5000)) == js) page = js.Result;
            }
            catch (Exception ex) { page = ex.Message; }
            Log("capture stalled: " + safe + " (page: " + page + ")");
            return path + " (stalled)";
        }

        void WriteSelfTest(string text)
        {
            try { Directory.CreateDirectory(opt.SelfTestDir); File.WriteAllText(Path.Combine(opt.SelfTestDir, "selftest.json"), text, new UTF8Encoding(false)); } catch { }
        }

        // ---------- helpers ----------
        void Log(string msg)
        {
            try
            {
                lock (logLock)
                {
                    // a test instance writes its own log, so its lines never mix into the live app's tempest.log
                    string p = Path.Combine(dataDir, opt != null && opt.SelfTest ? "squall-selftest.log" : "squall.log");
                    var fi = new FileInfo(p);
                    if (fi.Exists && fi.Length > 1024 * 1024) { File.Copy(p, p + ".old", true); File.WriteAllText(p, ""); }
                    File.AppendAllText(p, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + "  " + msg + Environment.NewLine);
                }
            }
            catch { }
        }

        static string Str(Dictionary<string, object> d, string k)
        {
            object v;
            return d != null && d.TryGetValue(k, out v) && v != null ? Convert.ToString(v) : "";
        }

        static int Int(Dictionary<string, object> d, string k, int def)
        {
            object v;
            if (d == null || !d.TryGetValue(k, out v) || v == null) return def;
            try { return Convert.ToInt32(v); } catch { return def; }
        }

        static bool Bool(Dictionary<string, object> d, string k)
        {
            object v;
            return d != null && d.TryGetValue(k, out v) && v is bool && (bool)v;
        }

        static List<string> Strings(Dictionary<string, object> d, string k)
        {
            var list = new List<string>();
            object v;
            if (d == null || !d.TryGetValue(k, out v) || v == null) return list;
            var arr = v as System.Collections.IEnumerable;
            if (arr == null || v is string) { list.Add(Convert.ToString(v)); return list; }
            foreach (object o in arr) if (o != null && Convert.ToString(o).Trim().Length > 0) list.Add(Convert.ToString(o).Trim());
            return list;
        }

        // Windows command-line quoting for one argument.
        public static string Quote(string a)
        {
            if (a.Length > 0 && a.IndexOfAny(new[] { ' ', '\t', '"', '\n', '\r' }) < 0) return a;
            var sb = new StringBuilder("\"");
            int bs = 0;
            foreach (char c in a)
            {
                if (c == '\\') { bs++; continue; }
                if (c == '"') { sb.Append('\\', bs * 2 + 1); sb.Append('"'); bs = 0; continue; }
                sb.Append('\\', bs); bs = 0; sb.Append(c);
            }
            sb.Append('\\', bs * 2);
            sb.Append('"');
            return sb.ToString();
        }
    }
}
