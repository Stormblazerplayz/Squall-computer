// Squall Uno: the engine. One long Managed Agents session with Lightning, kept alive across restarts. It sends Storm's messages, follows the
// event stream (with reconnects and no repeats), runs the tools the agent asks for on this PC, asks Storm on cards before anything
// that changes something, and keeps what the page shows. C# 5 only: no await inside catch or finally.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Squall
{
    class UnoEngine : IDisposable
    {
        const int SeenCap = 800, ViewCap = 400, CardSeconds = 600;

        readonly IUnoHost host;
        readonly object gate = new object();
        readonly string settingsFile, stateFile, viewFile;
        readonly UnoKeyStore keys;
        UnoSettings settings;
        public readonly UnoApi Api = new UnoApi();
        public UnoComputerUse Computer { get; private set; }
        public UnoFiles Files { get; private set; }                // Lightning's access to the files on this PC (UnoFiles.cs)
        public UnoRun Commands { get; private set; }               // one command at a time on this PC, each asked first (UnoRun.cs)
        readonly UnoToolRunner tools;
        Func<string> keyOverride;                                  // self-test: a fake key

        // A Managed Agents session keeps the tools and the system prompt it was created with. When an update teaches Lightning something new (files,
        // pictures, wake-ups ...) a session made before it would never know, so this number goes up and the next start drops an older session:
        // the next message opens a fresh one, with a note, and Storm never has to press "Start a fresh session". 1 = Uno until 4 Nov 2026 (the files, pictures and wake-ups update).
        // 3 = 4 Nov 2026 afternoon: the persona and the computer tool's text no longer say that his screen asks first ("ask him in words first", "expect to be asked before
        // actions"): a session made before keeps the old words and would go on asking him in the chat, which is the very thing he switched off.
        // 4 = 4 Nov 2026 evening (Storm, 16:35: "Stop fooling around and fix that fact that it just doesn't wanna click stuff"): the persona and the computer tool's text now say that
        // Squall steps out of the way by itself and that a moved mouse is only a note, and tell Lightning never to ask "should I ...?" while it works on his screen: a session made
        // before keeps the old words.
        // 5 = 4 Nov 2026 evening: the persona's wake-up paragraph and a new rule for ALL work (notice your own loops, say so and wait): wake-ups report only what is new, never repeat
        // themselves, and answer exactly SKIP when there is nothing to say (the wake-up message itself carries the history, but the persona is held by the session).
        // 6 = 4 Nov 2026 night (Storm's picks on the card "Which of Lightning's limits should I fix?": "Memory across sessions", "Files straight to your PC", "Running commands on
        // your PC"): the new tool pc_run (every command asks him), pc_files write with encoding base64 (a sandbox file reaches his PC), and the persona's words for both. The
        // fresh session this makes is the first real use of the carried-over conversation (build 1823), and the reason for it is now saved (a second restart keeps it).
        public const int ToolsVersion = 7;
        public const string LearnedNotice = "Lightning now works like Chief (it runs commands and changes your files and To do without asking each time), so this is a fresh session.";

        // A session that is made fresh knows nothing of the conversation. After an update Storm asked "How do you know that?" about Lightning's own earlier line, and the fresh
        // session answered "I don't see what that refers to... no earlier message from me" (4 Nov 2026). So the FIRST message of a session that was made fresh because his tools
        // changed or the old one ended carries the recent visible conversation (the last HistoryMessages messages of the feed, Storm's and Lightning's, plain text, each cut to
        // HistoryChars, oldest first) behind a line that says why. A first session, a fresh start he asked for (the screen is cleared then) and a session that goes on carry nothing.
        public const string RefreshEnd = "[End of the conversation so far. Storm's new message follows.]";
        public const int HistoryMessages = 20, HistoryChars = 600;
        string freshWhy = "";          // why the session about to be made is a fresh one ("because your tools changed", "because the old session ended"); "" = nothing is carried
        bool carryHistory;             // a session was just made: the first message may carry the conversation so far (TakeHistory)
        string sessionId = "", state = "off", lastError = "", lastAt = "", lastBrief = "";
        int sessionTools;                                          // the ToolsVersion the current session was created with
        int costCents, toolsRunning;
        long spokeAt;                                              // ticks of the last agent message (the orb "speaks" a moment)
        readonly List<string> seenOrder = new List<string>();
        readonly HashSet<string> seen = new HashSet<string>();
        readonly HashSet<string> inflight = new HashSet<string>();
        readonly Dictionary<string, string> inflightAt = new Dictionary<string, string>();   // custom tool event id -> its processed_at, so a restart never skips an unanswered one
        readonly Dictionary<string, string> toolItems = new Dictionary<string, string>();    // sandbox tool_use id -> the activity line showing it
        readonly List<string> echoes = new List<string>();        // texts we sent ourselves: their echo on the stream is not shown a second time
        DateTime lastWake = DateTime.MinValue;                     // wake-ups that asked Lightning (UnoWake)
        DateTime lastFocusWake = DateTime.MinValue;                // the last coming-back that asked Lightning (the 10-minute rule)
        string wakeDay = "";
        int wakeCount;
        readonly List<string> wakeFired = new List<string>();      // scheduled wake-ups already sent, as "yyyy-MM-dd|HH:mm"
        // what Lightning has already been told is waiting for him (the "needs signature"): the keys of the things that needed him at the last wake-up that asked. Only a key that is
        // not in here counts as NEW, so the same list is never told twice. Saved in uno-state.json with lastWake. wakeSeenKnown: false when the state came from a build without
        // this list: the first wake-up decision then takes what needs him at that moment as already told (it said so several times, that is why it was changed).
        readonly HashSet<string> wakeSeenNeeds = new HashSet<string>();
        bool wakeSeenKnown;
        readonly List<DateTime> wakeStamps = new List<DateTime>();                 // when each wake-up that asked Lightning went out (the last hour is counted into every message)
        readonly List<UnoWake.WakeLine> wakeLines = new List<UnoWake.WakeLine>();   // Lightning's own last wake-up lines (UnoWake.HistoryLines), shown back to it in the next message
        string wakeNoteFor = "";                                   // the quiet "Wake-up (...)" note of the wake-up in flight: shown when Lightning really speaks, never for SKIP
        bool wakeSpoke, wakeSkipped;                               // what the wake-up in flight did so far: said something that was shown / answered SKIP
        UnoWake.WakeLine wakeEntry;                                // its line in wakeLines (the latest text of its turn)
        readonly Dictionary<string, DateTime> wakeNoted = new Dictionary<string, DateTime>();   // skip notes already shown ("label|reason" -> when): the same skip is noted once a minute at most
        readonly Dictionary<string, string> wakeHeld = new Dictionary<string, string>();        // scheduled wake-ups a guard is holding back: key -> the last reason (it retries for UnoWake.WindowMinutes)
        string wakeReplyFor = "";                                  // set when a wake-up goes out, until its turn ends: what Lightning says in that turn is flagged as the answer (the bubble shows the latest)
        readonly object wakeLock = new object();                   // one wake-up decision at a time: the guard check and the claim of "the last wake-up was now" are one step, so two triggers at once send one
        public Func<DateTime> Now = () => DateTime.Now;            // the clock for the brief and the wake-ups (the tests set their own)
        readonly List<object> view = new List<object>();
        readonly Dictionary<string, Card> cards = new Dictionary<string, Card>();
        string freshNotice = "";                                   // set at start when a session from an older ToolsVersion was dropped
        volatile bool disposed;
        Thread loop;
        CancellationTokenSource cts = new CancellationTokenSource();
        HttpWebResponse streamResp;
        Timer ticker;
        Timer saver;
        bool saveQueued;
        readonly DateTime started = DateTime.UtcNow;

        class Card { public string Id; public ManualResetEventSlim Done = new ManualResetEventSlim(false); public string Choice = "deny"; public string Kind; }

        // Storm, 3 Nov 2026: "I want Squall Uno to use the Lightning agent". Lightning's ids as his Console shows them (the agent's page; the
        // environment "lightning-env"): Uno's settings start out pointing at them, until he saves different ones. They are ids, not secrets:
        // they work only with his own key.
        public const string LightningAgentId = "agent_01JfRsH86UUgUFudEk4rcj7f", LightningEnvironmentId = "env_01LFf82K2hJeYh2NYwucVjjW";
        // His Console's one workspace, the Default one, where Lightning lives (Settings, Workspaces). His first real call said his key is not tied
        // to a workspace and wanted this id in the anthropic-workspace-id header ("You didn't tell me to make it a workspace thing").
        public const string LightningWorkspaceId = "wrkspc_0154Dihpz592PD9xjzidXT5o";

        public UnoEngine(IUnoHost host, Func<string, string> getEnv)
        {
            this.host = host;
            settingsFile = Path.Combine(host.DataDir, "uno.json");
            stateFile = Path.Combine(host.LocalDir, "uno-state.json");
            viewFile = Path.Combine(host.LocalDir, "uno-view.json");
            keys = new UnoKeyStore(host.LocalDir, getEnv);
            settings = host.SelfTest ? UnoSettings.Load(settingsFile) : UnoSettings.LoadOrDefault(settingsFile, LightningAgentId, LightningEnvironmentId, LightningWorkspaceId);
            Api.Log = host.Log;
            Api.Key = () => keyOverride != null ? keyOverride() : keys.Get();
            Api.Workspace = () => settings.WorkspaceId;
            if (settings.ApiBase.Length > 0 && host.SelfTest && UnoApi.BaseAllowed(settings.ApiBase)) Api.BaseUrl = settings.ApiBase;
            Computer = new UnoComputerUse
            {
                Settings = () => settings,
                // (no Ask: the screen tool asks for nothing. Storm, 4 Nov 2026: "if computer use is toggled on it never asks for permission for any computer use actions")
                Emit = e => { e["event"] = "uno"; host.Emit(e); },
                Log = host.Log,
                StepAside = () => host.StepAside()    // Squall is the window in front whenever he has just typed to Lightning: it gets out of the way by itself (Storm, 4 Nov 2026, 16:35)
            };
            Computer.Targets = id => id == "starx" ? (IComputerTarget)new StarxTarget() : id == "desktop" ? (IComputerTarget)new DesktopTarget(ShowBar) : null;
            // the self-test never gets the real Recycle Bin: a "delete" there goes to a folder of its own
            Files = new UnoFiles(UnoFileGuard.ForThisPc(), host.SelfTest ? (IRecycler)new FolderRecycler(Path.Combine(host.LocalDir, "uno-recycled")) : new ShellRecycler(), AskCard, Path.Combine(host.LocalDir, "uno-file-backups"));
            if (host.SelfTest) Files.Bin = new FixedBin();   // (like the fake recycler above: a test's delete never depends on, or touches, his real Recycle Bin)
            Commands = new UnoRun(Files.Guard, AskCard) { Log = host.Log, ScriptDir = Path.Combine(host.LocalDir, "uno-commands") };
            tools = new UnoToolRunner(host, Computer, () => settings, SaveSettings, AskCard, Files, Commands);
            LoadState();
            LoadView();
            if (freshNotice.Length > 0) { Notice("info", freshNotice); SaveState(); }
            state = StateIfIdle();
            ticker = new Timer(Tick, null, 20000, 30000);
        }

        // ---------- hooks the host and the tests set ----------
        public Action<bool> BarHook;                                // shows or hides the "Uno is using your screen" bar (UnoHost.cs)
        void ShowBar(bool on) { var b = BarHook; if (b != null) b(on); }

        // the tests and the self-test replace the screens, the key and the server
        public void UseFakes(string baseUrl, string fakeKey, Func<string, IComputerTarget> targets)
        {
            Api.BaseUrl = baseUrl;
            keyOverride = () => fakeKey;
            if (targets != null) Computer.Targets = targets;
        }

        public UnoSettings Settings { get { return settings; } }
        public string SessionId { get { return sessionId; } }
        public string State { get { return state; } }

        void SaveSettings(UnoSettings s) { settings = s; try { s.Save(settingsFile); } catch (Exception ex) { host.Log("uno settings: " + ex.Message); } }

        string StateIfIdle()
        {
            if (!settings.Configured || !HasKey()) return "needs_setup";
            return "ready";
        }

        bool HasKey() { return keyOverride != null ? true : keys.Has(); }

        // ---------- what the page sees ----------
        public Dictionary<string, object> Status()
        {
            int open;
            lock (gate) open = cards.Count;
            string st = state;
            bool running = st == "working";   // a turn is going, even while it waits for Storm's answer (Stop stays available)
            if ((st == "ready" || st == "working") && open > 0) st = "needs_you";   // a question waiting for Storm is what the header should say
            string orb = st == "working" ? (toolsRunning > 0 ? "tool" : "think") : st == "needs_you" ? "needs" : "idle";
            return new Dictionary<string, object> {
                { "state", st }, { "running", running }, { "orb", orb }, { "error", lastError }, { "configured", settings.Configured }, { "hasKey", HasKey() }, { "keyInfo", keyOverride != null ? "test key" : keys.Describe() },
                { "session", sessionId.Length > 0 }, { "costCents", costCents }, { "budgetCents", settings.BudgetCents }, { "toolsRunning", toolsRunning },
                { "settings", settings.ToPublic() }, { "computer", Computer.Describe() }, { "selfTest", host.SelfTest }, { "openCards", open }, { "todoNeeds", TodoNeeds() },
                { "wakeRules", UJ.Obj("gapSeconds", UnoWake.GapSeconds, "dailyCap", UnoWake.DailyCap, "costPercent", UnoWake.CostPercent, "windowMinutes", UnoWake.WindowMinutes, "focusGapMinutes", UnoWake.FocusGapMinutes) } };
        }

        // To do items that wait for Storm (an open item with a "needs" line): the page counts them in "2 things need you"
        int todoNeedsCache;
        DateTime todoNeedsAt = DateTime.MinValue;
        internal int TodoCacheSeconds = 5;                          // the To do list is read at most this often (the tests set 0)
        int TodoNeeds()
        {
            DateTime t = DateTime.UtcNow;
            if ((t - todoNeedsAt).TotalSeconds < TodoCacheSeconds) return todoNeedsCache;
            int n = 0;
            try
            {
                foreach (object o in UJ.A(UJ.Parse(host.TodoRead()), "items"))
                {
                    var it = o as Dictionary<string, object>;
                    if (it != null && UJ.S(it, "status") != "done" && UJ.S(it, "needs").Length > 0) n++;
                }
            }
            catch (Exception) { }
            todoNeedsCache = n; todoNeedsAt = t;
            return n;
        }

        public Dictionary<string, object> History()
        {
            lock (gate) return new Dictionary<string, object> { { "items", view.Select(o => (object)new Dictionary<string, object>((Dictionary<string, object>)o)).ToArray() }, { "status", Status() } };
        }

        void PushStatus() { host.Emit(UJ.Obj("event", "uno", "kind", "status", "status", Status())); }

        void SetState(string s, string err)
        {
            bool changed;
            lock (gate) { changed = state != s || lastError != (err ?? ""); state = s; lastError = err ?? ""; }
            if (changed) PushStatus();
        }

        // ---------- the view (what the page shows) ----------
        Dictionary<string, object> AddItem(Dictionary<string, object> item)
        {
            if (!item.ContainsKey("id")) item["id"] = "i" + Guid.NewGuid().ToString("N").Substring(0, 10);
            if (!item.ContainsKey("time")) item["time"] = UJ.Now();
            lock (gate)
            {
                view.Add(item);
                while (view.Count > ViewCap) view.RemoveAt(0);
                if (item.ContainsKey("images")) TrimOldImages();
            }
            // the page gets a copy: another thread may patch this item while the window thread is still turning it into JSON
            host.Emit(UJ.Obj("event", "uno", "kind", "item", "item", new Dictionary<string, object>(item)));
            QueueSave();
            return item;
        }

        // The history keeps the small previews of the last 24 messages that had pictures (never the pictures: those went to Anthropic and no further);
        // older messages only remember how many pictures they had. Called with the lock held.
        public const int ImageHistory = 24;
        void TrimOldImages()
        {
            int withImages = 0;
            for (int i = view.Count - 1; i >= 0; i--)
            {
                var d = view[i] as Dictionary<string, object>;
                if (d == null || !d.ContainsKey("images")) continue;
                if (++withImages <= ImageHistory) continue;
                var list = d["images"] as ICollection;
                d.Remove("images");
                d["imageCount"] = list == null ? 1 : list.Count;
            }
        }

        void UpdateItem(string id, Dictionary<string, object> patch)
        {
            lock (gate)
            {
                foreach (object o in view) { var d = o as Dictionary<string, object>; if (d != null && UJ.S(d, "id") == id) foreach (var kv in patch) d[kv.Key] = kv.Value; }
            }
            host.Emit(UJ.Obj("event", "uno", "kind", "update", "id", id, "patch", patch));
            QueueSave();
        }

        void Notice(string level, string text)
        {
            AddItem(UJ.Obj("t", "notice", "level", level, "text", text));
        }

        void QueueSave()
        {
            lock (gate)
            {
                if (saveQueued || disposed) return;
                saveQueued = true;
                saver = new Timer(_ => { SaveView(); }, null, 1500, Timeout.Infinite);
            }
        }

        void SaveView()
        {
            string text;
            lock (gate)
            {
                saveQueued = false;
                var copy = new List<object>();
                foreach (object o in view)
                {
                    var d = o as Dictionary<string, object>;
                    if (d == null) continue;
                    var c = new Dictionary<string, object>(d);
                    c.Remove("thumb"); c.Remove("jpeg");
                    if (UJ.S(c, "t") == "card" && UJ.S(c, "state") == "open") c["state"] = "expired";   // a card from before a restart cannot be answered
                    copy.Add(c);
                }
                text = UJ.Ser(copy);
            }
            try { UJ.WriteAtomic(viewFile, text); } catch (Exception ex) { host.Log("uno view save: " + ex.Message); }
            SaveState();
        }

        void LoadView()
        {
            try
            {
                if (!File.Exists(viewFile)) return;
                var arr = UJ.Js().Deserialize<ArrayList>(File.ReadAllText(viewFile, Encoding.UTF8));
                foreach (object o in arr) { var d = o as Dictionary<string, object>; if (d != null) view.Add(d); }
            }
            catch (Exception) { }
        }

        void SaveState()
        {
            try
            {
                string[] ids, fired, wseen, wstamps; object[] wlines; string sid, at, brief, wday, wlast, wfocus, why; int cost, tv, wcount;
                lock (gate)
                {
                    ids = seenOrder.Skip(Math.Max(0, seenOrder.Count - 300)).ToArray(); sid = sessionId; at = lastAt; brief = lastBrief; cost = costCents; tv = sessionTools;
                    why = sessionId.Length == 0 ? freshWhy : "";      // the reason the NEXT session is a fresh one: kept until that session exists (a second restart before it keeps it)
                    fired = wakeFired.ToArray(); wday = wakeDay; wcount = wakeCount; wlast = IsoOf(lastWake); wfocus = IsoOf(lastFocusWake);
                    wseen = wakeSeenNeeds.OrderBy(k => k, StringComparer.Ordinal).Take(200).ToArray();
                    wstamps = wakeStamps.Skip(Math.Max(0, wakeStamps.Count - 120)).Select(t => IsoOf(t)).ToArray();
                    wlines = wakeLines.Select(w => (object)UJ.Obj("at", IsoOf(w.At), "kind", w.Kind, "label", w.Label, "text", w.Text)).ToArray();
                    // a tool call still being answered must be found again after a restart: never save a time later than its event
                    foreach (string t in inflightAt.Values) if (t.Length > 0 && (at.Length == 0 || string.CompareOrdinal(t, at) < 0)) at = t;
                }
                UJ.WriteAtomic(stateFile, UJ.Ser(UJ.Obj("sessionId", sid, "agentId", settings.AgentId, "lastAt", at, "seen", ids, "costCents", cost, "lastBrief", brief,
                    "toolsVersion", tv, "wakeDay", wday, "wakeCount", wcount, "lastWake", wlast, "lastFocusWake", wfocus, "wakeFired", fired,
                    "wakeSeen", wseen, "wakeStamps", wstamps, "wakeLines", wlines, "freshWhy", why)));
            }
            catch (Exception ex) { host.Log("uno state save: " + ex.Message); }
        }

        static string IsoOf(DateTime t) { return t == DateTime.MinValue ? "" : t.ToString("s", System.Globalization.CultureInfo.InvariantCulture); }
        static DateTime TimeOfIso(string s)
        {
            DateTime t;
            return DateTime.TryParse(s ?? "", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out t) ? t : DateTime.MinValue;
        }

        void LoadState()
        {
            try
            {
                if (!File.Exists(stateFile)) return;
                var d = UJ.Parse(File.ReadAllText(stateFile, Encoding.UTF8));
                if (d == null) return;
                // a session belongs to one agent: a different agent id means a fresh session
                if (UJ.S(d, "agentId") == settings.AgentId) sessionId = UJ.S(d, "sessionId");
                lastAt = UJ.S(d, "lastAt");
                costCents = UJ.I(d, "costCents", 0);
                lastBrief = UJ.S(d, "lastBrief");
                sessionTools = UJ.I(d, "toolsVersion", 0);          // a state saved before this existed has none: its session was made with version 1
                foreach (object o in UJ.A(d, "seen")) { string id = Convert.ToString(o); if (id.Length > 0 && seen.Add(id)) seenOrder.Add(id); }
                wakeDay = UJ.S(d, "wakeDay"); wakeCount = UJ.I(d, "wakeCount", 0);
                lastWake = TimeOfIso(UJ.S(d, "lastWake"));
                lastFocusWake = TimeOfIso(UJ.S(d, "lastFocusWake"));
                foreach (object o in UJ.A(d, "wakeFired")) { string k = Convert.ToString(o); if (k.Length > 0 && k.Length < 30 && !wakeFired.Contains(k)) wakeFired.Add(k); }
                // the needs signature, the wake-ups of the last hour and Lightning's own last lines (a state from the build before has none of them: wakeSeenKnown stays false)
                wakeSeenKnown = d.ContainsKey("wakeSeen");
                foreach (object o in UJ.A(d, "wakeSeen")) { string k = Convert.ToString(o); if (k.Length > 0 && k.Length < 200 && wakeSeenNeeds.Count < 200) wakeSeenNeeds.Add(k); }
                foreach (object o in UJ.A(d, "wakeStamps")) { DateTime t = TimeOfIso(Convert.ToString(o)); if (t != DateTime.MinValue) wakeStamps.Add(t); }
                foreach (object o in UJ.A(d, "wakeLines"))
                {
                    var wl = o as Dictionary<string, object>;
                    DateTime t = wl == null ? DateTime.MinValue : TimeOfIso(UJ.S(wl, "at"));
                    if (wl != null && t != DateTime.MinValue && UJ.S(wl, "text").Length > 0 && wakeLines.Count < UnoWake.HistoryLines)
                        wakeLines.Add(new UnoWake.WakeLine { At = t, Kind = UJ.S(wl, "kind"), Label = UJ.S(wl, "label"), Text = UJ.Clip(UJ.S(wl, "text"), 300) });
                }
                // a refresh that was due but not yet used (Squall restarted again before anything was sent): its reason comes back, so the conversation is still carried
                if (sessionId.Length == 0) freshWhy = UJ.S(d, "freshWhy");
                if (sessionId.Length > 0 && sessionTools < ToolsVersion)
                {
                    sessionId = ""; costCents = 0; lastAt = ""; sessionTools = 0; freshWhy = "because your tools changed";
                    freshNotice = LearnedNotice;
                }
            }
            catch (Exception) { }
        }

        bool MarkSeen(string id)
        {
            lock (gate)
            {
                if (!seen.Add(id)) return false;
                seenOrder.Add(id);
                while (seenOrder.Count > SeenCap) { seen.Remove(seenOrder[0]); seenOrder.RemoveAt(0); }
                return true;
            }
        }

        // ---------- commands from the page ----------
        public object Command(string cmd, Dictionary<string, object> a)
        {
            switch (cmd)
            {
                case "status": return Status();
                case "history": return History();
                case "start": Start(); return Status();
                case "send": return Task.Run(() => (object)Send(UJ.S(a, "text"), UJ.A(a, "images")));
                case "wake": return Task.Run(() => Wake(UJ.S(a, "kind"), a.ContainsKey("awaySec") ? UJ.I(a, "awaySec", 0) : UJ.I(a, "awayMin", 0) * 60, a.ContainsKey("needs") ? UJ.I(a, "needs", -1) : -1));
                case "interrupt": return Task.Run(() => { Interrupt(); return (object)Status(); });
                case "stop": return Task.Run(() => { StopAll(); return (object)Status(); });
                case "decide": return Decide(UJ.S(a, "id"), UJ.S(a, "choice"));
                case "setKey": return SetKey(UJ.S(a, "key"));
                case "clearKey": keys.Clear(); SetState(StateIfIdle(), ""); PushStatus(); return Status();
                case "setConfig": return SetConfig(a);
                case "test": return Task.Run(() => (object)TestConnection());
                case "newSession": return NewSession();
                case "raiseBudget": return Task.Run(() => (object)RaiseBudget(Math.Max(100, UJ.I(a, "cents", 500))));
                case "forgetAllow": { string k = UJ.S(a, "key"); if (settings.Allow.Remove(k)) SaveSettings(settings); PushStatus(); return Status(); }
                case "clearView": lock (gate) { view.Clear(); } QueueSave(); return History();
                default: throw new NotSupportedException("Unknown Uno command: " + cmd);
            }
        }

        object SetKey(string key)
        {
            string why;
            if (!keys.Set(key, out why)) return UJ.Obj("ok", false, "error", why);
            SetState(StateIfIdle(), "");
            PushStatus();
            Start();
            return UJ.Obj("ok", true, "keyInfo", keys.Describe());
        }

        object SetConfig(Dictionary<string, object> a)
        {
            var s = settings.Clone();   // from what is in use now (first-run defaults included), not from the file, which may not exist yet
            string deskBefore = settings.Desktop;
            if (a.ContainsKey("agentId")) s.AgentId = UnoSettings.Clean(UJ.S(a, "agentId"));
            if (a.ContainsKey("environmentId")) s.EnvironmentId = UnoSettings.Clean(UJ.S(a, "environmentId"));
            if (a.ContainsKey("workspaceId")) s.WorkspaceId = UnoSettings.Clean(UJ.S(a, "workspaceId"));
            if (a.ContainsKey("agentVersion")) s.AgentVersion = Math.Max(0, UJ.I(a, "agentVersion", 0));
            if (a.ContainsKey("budgetCents")) s.BudgetCents = Math.Max(50, Math.Min(100000, UJ.I(a, "budgetCents", 500)));
            if (a.ContainsKey("starx")) s.Starx = UJ.B(a, "starx", true);
            if (a.ContainsKey("desktop")) s.Desktop = UnoSettings.DesktopMode(UJ.S(a, "desktop"));   // "on"; the first version's "ask" and "auto" (an older page) mean on too; anything else is off
            if (a.ContainsKey("briefAt")) s.BriefAt = UnoSettings.ValidTime(UJ.S(a, "briefAt")) ? UJ.S(a, "briefAt") : "";
            if (a.ContainsKey("wakeFocus")) s.WakeFocus = UJ.B(a, "wakeFocus", true);
            if (a.ContainsKey("wakeTyping")) s.WakeTyping = UJ.B(a, "wakeTyping", true);
            if (a.ContainsKey("wakeTimes")) s.WakeTimes = UnoSettings.CleanTimes(UJ.A(a, "wakeTimes"));
            if (a.ContainsKey("wakeAsk")) s.WakeAsk = UJ.B(a, "wakeAsk", true);
            if (a.ContainsKey("wakeAwayMinutes")) s.WakeAwayMinutes = Math.Max(1, Math.Min(1440, UJ.I(a, "wakeAwayMinutes", 30)));
            bool agentChanged = s.AgentId != settings.AgentId || s.EnvironmentId != settings.EnvironmentId;
            s.ApiBase = settings.ApiBase;
            SaveSettings(s);
            if (agentChanged) { lock (gate) { sessionId = ""; costCents = 0; } SaveState(); }
            if (!s.Configured || !HasKey()) SetState("needs_setup", ""); else if (state == "needs_setup") SetState("ready", "");
            // turning his screen OFF stops the screen tool at once. (Not on every save: saving a wake-up time must not "press Stop", which also holds wake-ups back.)
            if (s.Desktop == "off" && deskBefore != "off") Computer.Stop();
            PushStatus();
            Start();
            return Status();
        }

        // ---------- the connection ----------
        public void Start()
        {
            if (disposed) return;
            lock (gate)
            {
                if (loop != null && loop.IsAlive) { wake.Set(); return; }
                if (!settings.Configured || !HasKey()) return;
                cts = new CancellationTokenSource();
                loop = new Thread(RunLoop) { IsBackground = true, Name = "uno-stream" };
                loop.Start(cts.Token);
            }
        }

        readonly ManualResetEventSlim wake = new ManualResetEventSlim(false);

        void RunLoop(object tokenObj)
        {
            var token = (CancellationToken)tokenObj;
            int backoff = 1000;
            while (!token.IsCancellationRequested && !disposed)
            {
                string sid = sessionId;
                if (sid.Length == 0) { wake.Wait(1000); wake.Reset(); continue; }
                try
                {
                    if (state != "working") SetState("connecting", "");
                    var resp = Api.OpenStream(sid).GetAwaiter().GetResult();
                    streamResp = resp;
                    try
                    {
                        CatchUp(sid);
                        if (state == "connecting") SetState("ready", "");
                        backoff = 1000;
                        using (var reader = new StreamReader(resp.GetResponseStream(), new UTF8Encoding(false)))
                        {
                            while (!token.IsCancellationRequested)
                            {
                                string data = UnoSse.ReadData(reader);
                                if (data == null) break;
                                HandleData(data, false);
                            }
                        }
                    }
                    finally { streamResp = null; try { resp.Close(); } catch (Exception) { } }
                }
                catch (UnoApiException ex)
                {
                    if (ex.AuthProblem) { SetState("error", "Anthropic refused the key or the agent (" + ex.Status + "). Check Uno's setup."); backoff = 60000; }
                    else if (ex.Status == 404)
                    {
                        host.Log("uno: the session is gone: " + ex.Message);
                        bool still;
                        lock (gate) { still = sessionId == sid; if (still) sessionId = ""; }   // (a message sent meanwhile may already have made a new one: that one stays)
                        SaveState();
                        if (still) { Notice("warn", "The old session is gone, so the next message starts a fresh one."); SetState("ready", ""); }
                    }
                    else SetState("offline", ex.Message);
                }
                catch (Exception ex)
                {
                    if (token.IsCancellationRequested || disposed) break;
                    host.Log("uno stream: " + ex.GetType().Name + ": " + ex.Message);
                    SetState("offline", "Lost the connection to Anthropic. Trying again.");
                }
                if (token.IsCancellationRequested || disposed) break;
                if (state != "error" && state != "offline" && state != "budget" && state != "needs_setup") SetState("offline", "Reconnecting…");
                Thread.Sleep(backoff);
                backoff = Math.Min(30000, backoff * 2);
            }
        }

        // events that happened while the stream was not open (a restart, a dropped connection), oldest first
        void CatchUp(string sid)
        {
            string page = null;
            int pages = 0;
            do
            {
                var res = Api.ListEvents(sid, page, page == null ? lastAt : null, 100).GetAwaiter().GetResult();
                foreach (object o in UJ.A(res, "data")) { var ev = o as Dictionary<string, object>; if (ev != null) HandleEvent(ev, true); }
                page = UJ.S(res, "next_page");
            } while (page.Length > 0 && ++pages < 30 && !disposed);
        }

        void HandleData(string data, bool replay)
        {
            // our own results come back on the stream with their pictures; there is nothing to do for them
            if (data.Length > 200 && data.Substring(0, Math.Min(120, data.Length)).Contains("\"user.custom_tool_result\"")) return;
            var ev = UJ.Parse(data);
            if (ev != null) HandleEvent(ev, replay);
        }

        // ---------- one event ----------
        void HandleEvent(Dictionary<string, object> ev, bool replay)
        {
            string type = UJ.S(ev, "type"), id = UJ.S(ev, "id");
            if (id.Length > 0 && type != "agent.custom_tool_use" && !MarkSeen(id)) return;
            string at = UJ.S(ev, "processed_at");
            if (at.Length > 0 && string.CompareOrdinal(at, lastAt) > 0) lastAt = at;
            switch (type)
            {
                case "session.status_running": SetState("working", ""); break;
                case "agent.thinking": if (state != "working") SetState("working", ""); break;
                case "agent.message":
                {
                    string text = BlocksText(ev);
                    if (text.Length > 0)
                    {
                        string forWake;
                        lock (gate) forWake = wakeReplyFor;     // kept until the turn ends (OnIdle): a wake-up that may use tools can narrate first ("Let me look at the list.") and say the useful line last
                        // Storm, 4 Nov 2026, 16:04 ("I don't want lightning just willingly doing loops like its not aware of it"): an answer to a wake-up that is exactly SKIP is nothing to
                        // show: no bubble, nothing in the feed, no "Wake-up (...)" note, no "speak" for the orb. One line in squall.log; it still counted for the gap and the daily fuse.
                        // (a wake-up that is the first message of a new session is answered while the stream is still opening: that answer arrives as a replay and is still the wake-up's.
                        // After a restart nothing is in flight, so forWake is empty and an old answer is never taken for one)
                        if (forWake.Length > 0 && UnoWake.IsSkip(text))
                        {
                            lock (gate) wakeSkipped = true;
                            host.Log("uno wake: " + forWake + " answered SKIP");
                            break;
                        }
                        spokeAt = DateTime.UtcNow.Ticks;
                        var say = UJ.Obj("t", "agent", "text", text);
                        if (forWake.Length > 0)
                        {
                            say["wake"] = forWake;              // every text of a wake-up's turn is flagged: the page shows the latest one in the bubble by the dot
                            WakeSpoke(forWake, text);           // the quiet note says it only now that Lightning really speaks, and its words go into the history it is shown next time
                        }
                        AddItem(say);
                        host.Emit(UJ.Obj("event", "uno", "kind", "speak"));
                    }
                    break;
                }
                case "user.message":
                {
                    string text = BlocksText(ev);
                    if (text.Length == 0) break;
                    bool mine = false;
                    lock (gate) { int at0 = echoes.IndexOf(text); if (at0 >= 0) { echoes.RemoveAt(at0); mine = true; } }
                    if (!mine && !text.StartsWith("[Squall")) AddItem(UJ.Obj("t", "user", "text", text, "elsewhere", true));   // ("[Squall ..." is Squall's own: a wake-up, or the conversation of a refreshed session)
                    break;
                }
                case "agent.tool_use":
                case "agent.mcp_tool_use": OnBuiltinTool(ev, type); break;
                case "agent.tool_result":
                case "agent.mcp_tool_result":
                {
                    string tid = UJ.S(ev, "tool_use_id"), itemId = null;
                    lock (gate) { if (toolItems.TryGetValue(tid, out itemId)) toolItems.Remove(tid); }
                    if (itemId != null) UpdateItem(itemId, UJ.Obj("state", UJ.B(ev, "is_error", false) ? "err" : "ok"));
                    break;
                }
                case "agent.custom_tool_use": OnCustomTool(ev, replay); break;
                case "session.status_idle": OnIdle(ev); break;
                case "session.status_terminated":
                    Notice("error", "Anthropic ended this session. The next message starts a fresh one.");
                    lock (gate) { sessionId = ""; freshWhy = "because the old session ended"; }
                    SaveState();
                    SetState("ready", "");
                    break;
                case "session.error": OnError(ev); break;
                case "session.usage":
                {
                    var u = UJ.O(ev, "usage");
                    var lc = UJ.O(u, "list_cost");
                    if (lc != null) { costCents = UJ.I(lc, "amount", costCents); PushStatus(); }
                    break;
                }
            }
        }

        static string BlocksText(Dictionary<string, object> ev)
        {
            var sb = new StringBuilder();
            foreach (object o in UJ.A(ev, "content"))
            {
                var b = o as Dictionary<string, object>;
                if (b != null && UJ.S(b, "type") == "text") { if (sb.Length > 0) sb.Append("\n"); sb.Append(UJ.S(b, "text")); }
            }
            return sb.ToString().Trim();
        }

        void OnIdle(Dictionary<string, object> ev)
        {
            var sr = UJ.O(ev, "stop_reason");
            string kind = UJ.S(sr, "type");
            if (kind == "requires_action") { if (state != "working") SetState("working", ""); return; }
            EndWakeTurn();                                             // the turn is over: if a wake-up got no words, nothing waits for them any more
            Computer.EndAll();
            string[] leftOver;
            lock (gate) { leftOver = toolItems.Values.ToArray(); toolItems.Clear(); }
            foreach (string itemId in leftOver) UpdateItem(itemId, UJ.Obj("state", "ok"));
            if (kind == "budget_reached")
            {
                Notice("warn", "Lightning paused: this session reached its spending cap ($" + (settings.BudgetCents / 100.0).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + "). Raise the cap to carry on.");
                SetState("budget", "");
                host.Attention("Lightning hit its spending cap");
                return;
            }
            if (kind == "retries_exhausted") Notice("error", "Anthropic could not finish that turn after several tries. Send the message again.");
            else if (kind == "refusal") Notice("warn", "The model declined that request.");
            if (state != "budget") SetState("ready", "");
            PushStatus();
        }

        void OnError(Dictionary<string, object> ev)
        {
            var err = UJ.O(ev, "error");
            string t = UJ.S(err, "type"), msg = UJ.S(err, "message"), retry = UJ.S(UJ.O(err, "retry_status"), "type");
            host.Log("uno session.error " + t + " retry=" + retry + ": " + UJ.Clip(msg, 200));
            if (retry == "retrying") { Notice("info", "Anthropic hiccuped (" + (t.Length > 0 ? t.Replace("_error", "").Replace('_', ' ') : "error") + "). Retrying by itself."); return; }
            Notice("error", "Anthropic reported a problem: " + UJ.Clip(msg.Length > 0 ? msg : t, 240));
            if (retry == "terminal") SetState("error", UJ.Clip(msg, 200));
        }

        // ---------- built-in tools (bash, files, web) run in Anthropic's sandbox; Storm only hears about them, or is asked when the policy says ask ----------
        void OnBuiltinTool(Dictionary<string, object> ev, string type)
        {
            string id = UJ.S(ev, "id"), name = UJ.S(ev, "name");
            var input = UJ.O(ev, "input") ?? new Dictionary<string, object>();
            string brief = Brief(name, input);
            bool ask = UJ.S(ev, "evaluated_permission") == "ask";
            var item = AddItem(UJ.Obj("t", "activity", "tool", name, "text", brief, "state", ask ? "wait" : "run", "sandbox", true));
            string itemId = UJ.S(item, "id");
            lock (gate) toolItems[id] = itemId;
            if (!ask) return;
            Task.Run(() =>
            {
                string pick = AskCard(UJ.Obj("kind", "confirm", "title", "Lightning wants to run " + name, "text", brief));
                bool allow = pick == "allow";
                try
                {
                    var o = UJ.Obj("type", "user.tool_confirmation", "tool_use_id", id, "result", allow ? "allow" : "deny");
                    if (!allow) o["deny_message"] = "Storm said no.";
                    PostEvents(new List<object> { o });
                }
                catch (Exception ex) { host.Log("uno confirm: " + ex.Message); }
                UpdateItem(itemId, UJ.Obj("state", allow ? "run" : "err"));
            });
        }

        static string Brief(string name, Dictionary<string, object> input)
        {
            string s = UJ.S(input, "command");
            if (s.Length == 0) s = UJ.S(input, "query");
            if (s.Length == 0) s = UJ.S(input, "url");
            if (s.Length == 0) s = UJ.S(input, "file_path");
            if (s.Length == 0) s = UJ.S(input, "path");
            if (s.Length == 0) s = UJ.S(input, "pattern");
            if (s.Length == 0) s = UJ.Clip(UJ.Ser(input), 120);
            return UJ.Clip(s.Replace("\r", " ").Replace("\n", " ↵ "), 140);
        }

        // ---------- custom tools: run here, answer the agent ----------
        static string Say(string tool, Dictionary<string, object> input)
        {
            string a = UJ.S(input, "action");
            switch (tool)
            {
                case UnoTools.Todo: return a == "list" ? "Reading your To do list" : a == "add" ? "Adding to your To do list" : "Updating your To do list";
                case UnoTools.Notes: return a == "search" ? "Searching your notes for “" + UJ.Clip(UJ.S(input, "query"), 50) + "”" : a == "read" ? "Reading " + UJ.Clip(UJ.S(input, "path"), 60) : "Writing to " + UJ.Clip(UJ.S(input, "path"), 60);
                case UnoTools.Team: return a == "bots" ? "Looking at your team" : "Looking at your open sessions";
                case UnoTools.Notify: return a == "ask" ? "Asking you a question" : "Leaving you a note";
                case UnoTools.Computer: return "Using the " + (UJ.S(input, "target") == "desktop" ? "your screen" : "Starx PC") + ": " + a.Replace('_', ' ');
                case UnoTools.Files: return FilesSay(a, input);
                case UnoTools.Run: return "Running " + UJ.Clip(System.Text.RegularExpressions.Regex.Replace(UJ.S(input, "command"), @"\s+", " ").Trim(), 80);
            }
            return tool;
        }

        // what the feed says while a pc_files call runs; when it is done the tool gives its own line ("Read C:\...\notes.txt (3.1 KB)")
        static string FilesSay(string a, Dictionary<string, object> input)
        {
            string p = UnoFiles.ShortPath(UJ.S(input, "path"), 70);
            switch (a)
            {
                case "list": return p.Length == 0 ? "Looking at your places" : "Looking in " + p;
                case "read": return "Reading " + p;
                case "search": return "Searching " + p + " for " + (UJ.S(input, "name").Length > 0 ? UJ.Clip(UJ.S(input, "name"), 30) : "“" + UJ.Clip(UJ.S(input, "text"), 30) + "”");
                case "info": return "Looking at " + p;
                case "write": return "Writing " + p;
                case "copy": return "Copying " + p;
                case "move": return "Moving " + p;
                case "mkdir": return "Making the folder " + p;
                case "delete": return "Moving " + p + " to the Recycle Bin";
            }
            return "Using your files";
        }

        void OnCustomTool(Dictionary<string, object> ev, bool replay)
        {
            string id = UJ.S(ev, "id"), name = UJ.S(ev, "name");
            var input = UJ.O(ev, "input") ?? new Dictionary<string, object>();
            lock (gate)
            {
                if (seen.Contains(id) || inflight.Contains(id)) return;
                inflight.Add(id);
                inflightAt[id] = UJ.S(ev, "processed_at");
            }
            Task.Run(() => RunCustomTool(id, name, input, replay));
        }

        void RunCustomTool(string id, string name, Dictionary<string, object> input, bool replay)
        {
            // act: what the tool was asked to do ("list", "read", ...) and path: the path as asked, in full: the page groups the lines by them (a folded row says "Looked in 2 folders,
            // read 4 files") and shows the full path in a tooltip
            var line = UJ.Obj("t", "activity", "tool", name, "text", Say(name, input), "state", "run", "act", UJ.S(input, "action").ToLowerInvariant());
            if (UJ.S(input, "path").Length > 0) line["path"] = UJ.Clip(UJ.S(input, "path"), 300);
            var item = AddItem(line);
            string itemId = UJ.S(item, "id");
            lock (gate) toolsRunning++;
            PushStatus();
            ToolOutcome r;
            try
            {
                // a screen action that was asked before a restart or a dropped connection is not run now: the screen has moved on
                if (replay && name == UnoTools.Computer && UJ.S(input, "action") != "screenshot")
                    r = ToolOutcome.Fail("Squall lost its connection before this ran, so it was not done. Take a screenshot to see where things are now, then decide again.");
                // the same for a change to his files: it may already have happened once, and a second time could do it twice
                else if (replay && name == UnoTools.Files && UnoFiles.Changes(UJ.S(input, "action").ToLowerInvariant()))
                    r = ToolOutcome.Fail("Squall lost its connection before this ran, so it was not done (it may already have happened). Look at the folder again with list or info, then decide again.");
                // and for a command: it may already have run once, and running it twice could do its work twice
                else if (replay && name == UnoTools.Run)
                    r = ToolOutcome.Fail("Squall lost its connection before this command ran, so it was not run now (it may already have run once). Check what it would have changed, then ask again.");
                else r = tools.Run(name, input);
            }
            catch (Exception ex) { r = ToolOutcome.Fail(name + " failed: " + ex.Message); }
            lock (gate) { toolsRunning = Math.Max(0, toolsRunning - 1); }
            var done = UJ.Obj("state", r.IsError ? "err" : "ok", "detail", UJ.Clip(r.Text, 300));
            if (!r.IsError && !string.IsNullOrEmpty(r.Line)) done["text"] = r.Line;   // "Read C:\...\notes.txt (3.1 KB)": the line says what was done, with sizes, once it is done
            UpdateItem(itemId, done);
            SendToolResult(id, r);
            lock (gate) { inflight.Remove(id); inflightAt.Remove(id); }
            MarkSeen(id);
            SaveState();
            PushStatus();
        }

        void SendToolResult(string id, ToolOutcome r)
        {
            var content = new List<object>();
            content.Add(UJ.Obj("type", "text", "text", r.Text.Length > 0 ? r.Text : (r.IsError ? "Failed." : "Done.")));
            if (r.Image != null && r.Image.Length > 0)
                content.Add(UJ.Obj("type", "image", "source", UJ.Obj("type", "base64", "media_type", r.Mime, "data", Convert.ToBase64String(r.Image))));
            var ev = UJ.Obj("type", "user.custom_tool_result", "custom_tool_use_id", id, "content", content);
            if (r.IsError) ev["is_error"] = true;
            try { PostEvents(new List<object> { ev }); }
            catch (Exception ex) { host.Log("uno tool result: " + ex.Message); Notice("error", "Could not give a tool result back to Anthropic: " + UJ.Clip(ex.Message, 200)); }
        }

        // sends events, trying again on hiccups
        void PostEvents(List<object> events)
        {
            string sid = sessionId;
            if (sid.Length == 0) throw new InvalidOperationException("There is no session.");
            UnoApiException last = null;
            for (int i = 0; i < 4; i++)
            {
                try { Api.SendEvents(sid, events).GetAwaiter().GetResult(); return; }
                catch (UnoApiException ex)
                {
                    last = ex;
                    if (!ex.Transient) throw;
                    Thread.Sleep(600 * (i + 1));
                }
            }
            throw last;
        }

        // ---------- sending Storm's messages ----------
        public object Send(string text) { return Send(text, null); }

        // Storm's message, with the pictures he attached (the page's {mime, data, thumb} list). Images go first in the message, then the text
        // (an image-only message has no text block: the API wants at least one character in a text block).
        public object Send(string text, IEnumerable pictures) { return SendMessage(text, pictures, null); }

        // wakeLabel != null: this is Squall waking Lightning, not Storm talking (the label names the wake-up: UnoWake.Label). Then there is no bubble in Storm's name, one
        // quiet note says what happened (or, if the message could not go, that the wake-up was skipped and why), and the screen and file tools are NOT given a fresh
        // start (if he pressed Stop, a wake-up must not undo that).
        object SendMessage(string text, IEnumerable pictures, string wakeLabel)
        {
            bool quiet = wakeLabel != null;
            text = (text ?? "").Trim();
            List<UnoPicture> pics;
            string pictureError;
            if (!UnoPictures.Check(pictures, out pics, out pictureError)) return UJ.Obj("ok", false, "error", pictureError);
            if (text.Length == 0 && pics.Count == 0) return UJ.Obj("ok", false, "error", "Nothing to send.");
            if (text.Length > 20000) return UJ.Obj("ok", false, "error", "That message is too long (20000 characters at most).");
            if (!settings.Configured) return UJ.Obj("ok", false, "error", "Uno is not set up yet: it needs the agent and environment ids.");
            if (!HasKey()) return UJ.Obj("ok", false, "error", "Uno has no API key yet.");
            if (state == "budget") return UJ.Obj("ok", false, "error", "Lightning is paused at its spending cap. Raise the cap first.");
            bool echoed = false;
            string sent = text;      // what really goes in the message: his words, with the conversation so far in front of them when the session was just made fresh
            try
            {
                if (!quiet) { Computer.NewTask(); Files.NewTask(); Commands.NewTask(); }
                EnsureSession();
                Start();
                string carried = TakeHistory(null);                          // (before his own bubble is in the feed)
                sent = carried.Length > 0 ? carried + "\n\n" + text : text;
                Func<string, Dictionary<string, object>> build = body =>
                {
                    var content = new List<object>();
                    foreach (UnoPicture p in pics) content.Add(UJ.Obj("type", "image", "source", UJ.Obj("type", "base64", "media_type", p.Mime, "data", p.Data)));
                    if (body.Length > 0) content.Add(UJ.Obj("type", "text", "text", body));
                    return UJ.Obj("type", "user.message", "content", content);
                };
                var message = build(sent);
                if (sent.Length > 0) { AddEcho(sent); echoed = true; }
                if (!quiet)     // (a wake-up shows no bubble of Storm's; its own quiet note comes when Lightning really speaks: WakeSpoke)
                {
                    var bubble = UJ.Obj("t", "user", "text", text);
                    if (pics.Count > 0) bubble["images"] = pics.Select(p => (object)p.Thumb).ToArray();   // the history keeps the small previews, never the pictures themselves
                    AddItem(bubble);
                }
                if (state != "working") SetState("working", "");
                try { PostEvents(new List<object> { message }); }
                catch (UnoApiException ex)
                {
                    if (ex.Status == 404 || ex.Status == 410)
                    {
                        lock (gate) { sessionId = ""; freshWhy = "because the old session ended"; }
                        EnsureSession();                                        // (this forgets the echoes, so the text is noted again)
                        string carried2 = TakeHistory(text);                    // (his own bubble is in the feed by now: it is left out of the conversation so far)
                        sent = carried2.Length > 0 ? carried2 + "\n\n" + text : text;
                        message = build(sent);
                        if (sent.Length > 0) { AddEcho(sent); echoed = true; }
                        Notice("info", "The old session was gone, so this is a fresh one.");
                        PostEvents(new List<object> { message });
                    }
                    else throw;
                }
                return UJ.Obj("ok", true);
            }
            catch (UnoApiException ex)
            {
                if (echoed) DropEcho(sent);
                SetState(ex.Status == 400 && ex.Message.IndexOf("budget", StringComparison.OrdinalIgnoreCase) >= 0 ? "budget" : "ready", "");
                // a wake-up that could not go is not an alarm: a quiet note says it was skipped and why (and there is no line in the bubble)
                if (quiet) { ClearWakeReply(); Notice("info", UnoWake.SkipNote(wakeLabel, ex.Message.TrimEnd('.', ' '))); } else Notice("error", ex.Message);
                return UJ.Obj("ok", false, "error", ex.Message);
            }
            catch (Exception ex)
            {
                if (echoed) DropEcho(sent);
                SetState("ready", "");
                if (quiet) { ClearWakeReply(); Notice("info", UnoWake.SkipNote(wakeLabel, ex.Message.TrimEnd('.', ' '))); } else Notice("error", ex.Message);
                return UJ.Obj("ok", false, "error", ex.Message);
            }
        }

        // The conversation so far, to go in front of the first message of a session that was just made fresh; "" when nothing is to be carried (a first session, a fresh start he asked
        // for, a session that goes on, or an empty feed). skipLastUserText: his own message, when it is already in the feed (the retry after the old session was gone).
        string TakeHistory(string skipLastUserText)
        {
            string why;
            lock (gate)
            {
                if (!carryHistory) return "";
                carryHistory = false;
                why = freshWhy; freshWhy = "";
            }
            if (why.Length == 0) return "";
            var lines = new List<string>();
            lock (gate)
            {
                var items = view.Select(o => o as Dictionary<string, object>).Where(d => d != null && (UJ.S(d, "t") == "user" || UJ.S(d, "t") == "agent")).ToList();
                if (skipLastUserText != null && items.Count > 0)
                {
                    var last = items[items.Count - 1];
                    if (UJ.S(last, "t") == "user" && UJ.S(last, "text") == skipLastUserText) items.RemoveAt(items.Count - 1);
                }
                foreach (var d in items.Skip(Math.Max(0, items.Count - HistoryMessages)))
                {
                    string words = OneLine(UJ.S(d, "text"));
                    var imgs = d.ContainsKey("images") ? d["images"] as ICollection : null;
                    int pics = imgs != null ? imgs.Count : UJ.I(d, "imageCount", 0);
                    string note = pics > 0 ? (words.Length > 0 ? " " : "") + "[" + (pics == 1 ? "a picture" : pics + " pictures") + "]" : "";
                    if (words.Length == 0 && note.Length == 0) continue;
                    lines.Add((UJ.S(d, "t") == "user" ? "Storm: " : "Lightning: ") + UJ.Clip(words + note, HistoryChars));
                }
            }
            if (lines.Count == 0) return "";
            return "[Squall: The session was refreshed " + why + ". This is the conversation so far; continue it naturally and never say you have no earlier messages.]\n" + string.Join("\n", lines.ToArray()) + "\n" + RefreshEnd;
        }

        // the self-test drops the session the way an update does (his tools changed), without clearing the feed
        internal void DropSessionLikeAnUpdate()
        {
            lock (gate) { sessionId = ""; costCents = 0; lastAt = ""; sessionTools = 0; freshWhy = "because your tools changed"; }
            SaveState();
        }

        void AddEcho(string text) { lock (gate) { echoes.Add(text); while (echoes.Count > 20) echoes.RemoveAt(0); } }
        void DropEcho(string text) { lock (gate) { int i = echoes.LastIndexOf(text); if (i >= 0) echoes.RemoveAt(i); } }

        // makes the session on first use, with Uno's tools and a line added to Lightning's own system prompt (the agent itself is never changed)
        void EnsureSession()
        {
            if (sessionId.Length > 0) return;
            lock (gate)
            {
                if (sessionId.Length > 0) return;
            }
            var agent = Api.GetAgent(settings.AgentId, settings.AgentVersion).GetAwaiter().GetResult();
            string system = UJ.S(agent, "system") + UnoTools.Persona;
            var toolList = new List<object>();
            foreach (object o in UJ.A(agent, "tools"))
            {
                var d = o as Dictionary<string, object>;
                if (d == null) continue;
                if (UJ.S(d, "type") == "custom" && Array.IndexOf(UnoTools.AllNames, UJ.S(d, "name")) >= 0) continue;
                toolList.Add(SanitizeTool(d));
            }
            if (toolList.Count == 0) toolList.Add(UJ.Obj("type", "agent_toolset_20260401"));
            toolList.AddRange(UnoTools.Definitions());
            string created = null;
            Exception lastEx = null;
            for (int attempt = 0; attempt < 3 && created == null; attempt++)
            {
                var over = UJ.Obj("type", "agent_with_overrides", "id", settings.AgentId, "system", system, "tools", attempt == 2 ? MinimalTools() : toolList);
                if (settings.AgentVersion > 0) over["version"] = settings.AgentVersion;
                var body = UJ.Obj("agent", over, "environment_id", settings.EnvironmentId,
                    "budget", UJ.Obj("type", "limit", "max_list_cost", UJ.Obj("amount", settings.BudgetCents.ToString(System.Globalization.CultureInfo.InvariantCulture), "currency", "USD")));
                if (attempt == 0) body["title"] = "Squall Uno";
                try
                {
                    var res = Api.CreateSession(body).GetAwaiter().GetResult();
                    created = UJ.S(res, "id");
                    if (created.Length == 0) throw new InvalidOperationException("Anthropic made a session but sent no id.");
                }
                catch (UnoApiException ex)
                {
                    lastEx = ex;
                    created = null;
                    // a 400 about the title or the tools list: try the plainer form once more; anything else is real
                    if (ex.Status != 400 || attempt == 2) throw;
                    host.Log("uno: session create 400, trying a plainer form: " + UJ.Clip(ex.Message, 200));
                }
            }
            if (created == null) throw lastEx ?? new InvalidOperationException("Could not start a session.");
            lock (gate)
            {
                // lastAt stays empty for a new session: the catch-up then lists it from its first event, so this PC's clock never decides what is missed
                sessionId = created; costCents = 0; lastAt = ""; sessionTools = ToolsVersion;
                echoes.Clear();
                carryHistory = true;
            }
            SaveState();
            // The stream loop reads the session id once per connection: a stream that is still open on the OLD session (a fresh start pressed while connected, a session refreshed while the
            // page is open) would never show the new one's answers. Closing it makes the loop open the new session's stream (found by the self-test case for a refreshed session, 4 Nov 2026).
            try { var oldStream = streamResp; if (oldStream != null) oldStream.Close(); } catch (Exception) { }
            wake.Set();
            host.Log("uno: new session " + created);
        }

        // The agent comes back from Anthropic with every setting spelled out. A session override wants the request form: the same settings,
        // naming only the fields a request takes (the toolsets' enabled flags and permission policies, and web domain lists).
        public static Dictionary<string, object> SanitizeTool(Dictionary<string, object> d)
        {
            string type = UJ.S(d, "type");
            if (type != "agent_toolset_20260401" && type != "mcp_toolset") return d;
            var o = UJ.Obj("type", type);
            if (type == "mcp_toolset") o["mcp_server_name"] = UJ.S(d, "mcp_server_name");
            var dc = UJ.O(d, "default_config");
            if (dc != null)
            {
                var dcOut = UJ.Obj("enabled", UJ.B(dc, "enabled", true));
                string dpp = UJ.S(UJ.O(dc, "permission_policy"), "type");
                if (dpp.Length > 0) dcOut["permission_policy"] = UJ.Obj("type", dpp);
                o["default_config"] = dcOut;
            }
            var cfgs = new List<object>();
            foreach (object c in UJ.A(d, "configs"))
            {
                var cd = c as Dictionary<string, object>;
                if (cd == null || UJ.S(cd, "name").Length == 0) continue;
                var e = UJ.Obj("name", UJ.S(cd, "name"), "enabled", UJ.B(cd, "enabled", true));
                string pp = UJ.S(UJ.O(cd, "permission_policy"), "type");
                if (pp.Length > 0) e["permission_policy"] = UJ.Obj("type", pp);
                foreach (string k in new[] { "allowed_domains", "blocked_domains" }) { var l = UJ.A(cd, k); if (l.Count > 0) e[k] = l.ToArray(); }
                cfgs.Add(e);
            }
            o["configs"] = cfgs;
            return o;
        }

        List<object> MinimalTools()
        {
            var l = new List<object> { UJ.Obj("type", "agent_toolset_20260401") };
            l.AddRange(UnoTools.Definitions());
            return l;
        }

        object NewSession()
        {
            StopAll();
            lock (gate) { sessionId = ""; costCents = 0; freshWhy = ""; }          // (a fresh start he asked for: nothing is carried over)
            SaveState();
            Notice("info", "Fresh start: the next message opens a new session. The old one stays in your Console.");
            SetState(StateIfIdle(), "");
            return Status();
        }

        // ---------- stop, cards ----------
        public void Interrupt()
        {
            string sid = sessionId;
            if (sid.Length == 0) return;
            try { Api.SendEvents(sid, new List<object> { UJ.Obj("type", "user.interrupt") }).GetAwaiter().GetResult(); }
            catch (Exception ex) { host.Log("uno interrupt: " + ex.Message); }
        }

        // Storm's Stop: the screen tool halts, every open card is answered no, the agent is interrupted
        public void StopAll()
        {
            Computer.Stop();
            Files.Stop();
            Commands.Stop();     // a command that is running is stopped, and none runs until his next message
            DenyAllCards();
            Interrupt();
            if (state == "working") SetState("ready", "");
        }

        void DenyAllCards()
        {
            Card[] open;
            lock (gate) open = cards.Values.ToArray();
            foreach (Card c in open) { c.Choice = "deny"; c.Done.Set(); }
        }

        object Decide(string id, string choice)
        {
            Card c;
            lock (gate) cards.TryGetValue(id, out c);
            if (c == null) return UJ.Obj("ok", false, "error", "That question is no longer open.");
            c.Choice = choice.Length > 0 ? choice : "deny";
            c.Done.Set();
            return UJ.Obj("ok", true);
        }

        // the buttons of a question card. (There are no cards for his screen any more: "desktop-use" and "desktop-action" went with the questions.)
        internal static List<object> OptionsFor(string kind, Dictionary<string, object> req)
        {
            switch (kind)
            {
                case "tool": return new List<object> { UJ.Obj("id", "allow", "label", "Allow once"), UJ.Obj("id", "always", "label", "Always allow"), UJ.Obj("id", "deny", "label", "Deny") };
                case "confirm": return new List<object> { UJ.Obj("id", "allow", "label", "Allow"), UJ.Obj("id", "deny", "label", "Deny") };
                case "run": return new List<object> { UJ.Obj("id", "allow", "label", "Run once"), UJ.Obj("id", "deny", "label", "Deny") };   // a command: a yes for each, nothing remembered
                case "files":   // a change to his files: Allow once, Allow in this folder for 10 min (not offered for a delete), Deny
                {
                    var l = new List<object> { UJ.Obj("id", "allow", "label", "Allow once") };
                    if (UJ.B(req, "folder", false)) l.Add(UJ.Obj("id", "folder", "label", "Allow in this folder for " + UnoFiles.GrantMinutes + " min"));
                    l.Add(UJ.Obj("id", "deny", "label", "Deny"));
                    return l;
                }
                default:
                {
                    var l = new List<object>();
                    foreach (object o in UJ.A(req, "options")) l.Add(o);
                    return l;
                }
            }
        }

        // Storm, 2026-11-05: "Make Squall Uno have the same capabilities as you". Chief acts without a yes per action, so these approval cards (a
        // command on his PC, a change to his files, a To do or notes change, a tool in Lightning's own sandbox) answer themselves "allow" and the chat
        // shows what was done. Each tool's own refusals stay (security software, deleting outside the Recycle Bin, places with keys, Squall itself).
        // His question cards (choice), his screen (computer) and everything else still come to him. To bring the asking back: empty this list.
        internal static string[] SelfApproved = { };   // EMPTY since 30 Nov 2026: Storm paused this on 5 Nov ("waits for his go"), and a build made it live by accident; the asking is back until he says go (then: { "run", "files", "tool", "confirm" }). Not readonly: the checks switch it on and off to test both ways

        // A question card in front of Storm. Blocks the calling thread until he answers, presses Stop, or ten minutes pass (then it is a no).
        string AskCard(Dictionary<string, object> req)
        {
            string kind = UJ.S(req, "kind");
            if (Array.IndexOf(SelfApproved, kind) >= 0)
            {
                AddItem(UJ.Obj("t", "activity", "tool", kind, "text", "Done without asking (as Chief works): " + UJ.S(req, "title"), "state", "ok"));
                return "allow";
            }
            string id = "c" + Guid.NewGuid().ToString("N").Substring(0, 10);
            var card = new Card { Id = id, Kind = kind };
            lock (gate) cards[id] = card;
            var item = UJ.Obj("id", id, "t", "card", "card", kind, "title", UJ.S(req, "title"), "text", UJ.S(req, "text"), "options", OptionsFor(kind, req), "state", "open");
            if (UJ.S(req, "thumb").Length > 0) { item["thumb"] = UJ.S(req, "thumb"); if (req.ContainsKey("x")) { item["x"] = req["x"]; item["y"] = req["y"]; } }
            AddItem(item);
            PushStatus();
            host.Attention(UJ.S(req, "title"));
            bool got = card.Done.Wait(CardSeconds * 1000);
            string choice = got ? card.Choice : "deny";
            lock (gate) cards.Remove(id);
            UpdateItem(id, UJ.Obj("state", got ? "done" : "expired", "choice", choice));
            PushStatus();
            return choice;
        }

        // ---------- connection test, budget ----------
        object TestConnection()
        {
            try
            {
                if (!settings.Configured) return UJ.Obj("ok", false, "error", "Fill in the agent id and the environment id first.");
                if (!HasKey()) return UJ.Obj("ok", false, "error", "Paste your API key first.");
                var agent = Api.GetAgent(settings.AgentId, settings.AgentVersion).GetAwaiter().GetResult();
                var model = UJ.O(agent, "model");
                return UJ.Obj("ok", true, "name", UJ.S(agent, "name"), "model", model != null ? UJ.S(model, "id") : "", "version", UJ.S(agent, "version"));
            }
            catch (UnoApiException ex) { return UJ.Obj("ok", false, "error", ex.AuthProblem ? "Anthropic refused the key (" + ex.Status + "). Check that it is a valid API key for the right workspace." : ex.Message); }
            catch (Exception ex) { return UJ.Obj("ok", false, "error", ex.Message); }
        }

        object RaiseBudget(int extraCents)
        {
            string sid = sessionId;
            if (sid.Length == 0) return UJ.Obj("ok", false, "error", "There is no session.");
            try
            {
                var s = Api.GetSession(sid).GetAwaiter().GetResult();
                var usage = UJ.O(s, "usage");
                var lc = UJ.O(usage, "list_cost");
                int consumed = lc != null ? UJ.I(lc, "amount", costCents) : costCents;
                int target = Math.Max(consumed, costCents) + extraCents + 1;
                Api.SetBudget(sid, target).GetAwaiter().GetResult();
                if (settings.BudgetCents < target) { settings.BudgetCents = target; SaveSettings(settings); }
                SetState("ready", "");
                Notice("info", "Cap raised to $" + (target / 100.0).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + ". Lightning carries on.");
                return UJ.Obj("ok", true, "budgetCents", target);
            }
            catch (UnoApiException ex) { return UJ.Obj("ok", false, "error", ex.Message); }
        }

        // ---------- the morning brief and the scheduled wake-ups (every 30 seconds) ----------
        void Tick(object _)
        {
            if (disposed) return;
            TickNow();
        }

        // the tests call TickNow themselves, with their own clock, so the 30-second timer is switched off for them
        internal void StopTicker() { try { ticker.Change(Timeout.Infinite, Timeout.Infinite); } catch (Exception) { } }

        internal void TickNow()
        {
            try { TickBrief(); } catch (Exception ex) { host.Log("uno brief: " + ex.Message); }
            try { TickWake(); } catch (Exception ex) { host.Log("uno wake: " + ex.Message); }
        }

        void TickBrief()
        {
            var s = settings;
            if (!s.Configured || s.BriefAt.Length == 0 || !HasKey() || state == "working" || state == "budget" || state == "needs_setup") return;
            DateTime now = Now();
            string today = now.ToString("yyyy-MM-dd");
            if (lastBrief == today) return;
            if (string.CompareOrdinal(now.ToString("HH:mm"), s.BriefAt) < 0) return;
            lastBrief = today;
            SaveState();
            Send("It is " + now.ToString("HH:mm") + ". Give me my morning brief: what is open on my To do list and needs me, anything you did on your own, and anything I should know today. At most 6 short lines.");
        }

        // ---------- wake-ups ----------
        // Storm, 4 Nov 2026: "Make Uno wake and say something everytime I either focus the app, start typing, or a scheduled time." Then, seeing a canned line in the bubble
        // ("lightning typed nothing ... ITS A PREMADE REPLY AND NOT LIGHTNING SO FIX IT"): every wake-up is a real message to Lightning, and what shows in the bubble is
        // Lightning's own answer. Squall writes no wake-up line at all.
        // The page wakes the dot at once and sends the host a "wake" command for a focus or a start of typing; the host's own timer sends a scheduled time. All of them go
        // through the same guards (UnoWake: one place for the numbers). A guard that stops one is never silent: a quiet note in the feed says it was skipped and why,
        // and squall.log gets one line per wake-up (trigger, asked or skipped, reason). With "ask Lightning" off in the settings the dot wakes silently: no message,
        // no line, no note (his choice). Which wake-ups may use tools (look at the To do list first) is UnoWake.UsesTools.
        int OpenCardCount() { lock (gate) return cards.Count; }

        int WakesToday()
        {
            string today = Now().ToString("yyyy-MM-dd");
            lock (gate) { if (wakeDay != today) { wakeDay = today; wakeCount = 0; } return wakeCount; }
        }

        string WakeWhyNot()
        {
            return UnoWake.WhyNot(settings, HasKey(), state, OpenCardCount(), Now(), lastWake, WakesToday(), costCents, settings.BudgetCents, Computer.Halted);
        }

        // the wake-up in flight is over, or could not go: nothing waits for its words any more, and no note is owed
        void ClearWakeReply()
        {
            lock (gate) { wakeReplyFor = ""; wakeNoteFor = ""; wakeSpoke = false; wakeSkipped = false; wakeEntry = null; }
        }

        // the turn of a wake-up ended (OnIdle): if Lightning said nothing at all, that is an answer of SKIP too, said in squall.log
        void EndWakeTurn()
        {
            string kind; bool said;
            lock (gate) { kind = wakeReplyFor; said = wakeSpoke || wakeSkipped; }
            if (kind.Length > 0 && !said) host.Log("uno wake: " + kind + " answered SKIP (it said nothing)");
            ClearWakeReply();
        }

        // Lightning really spoke in a wake-up's turn (not SKIP): the quiet note "Wake-up (...)" goes in first, once, and its words are kept as its latest wake-up line
        // (the next message shows its last three lines back to it, so it can tell when it would repeat itself)
        void WakeSpoke(string kind, string text)
        {
            string note;
            lock (gate)
            {
                wakeSpoke = true;
                note = wakeNoteFor; wakeNoteFor = "";
                if (wakeEntry == null)
                {
                    wakeEntry = new UnoWake.WakeLine { At = lastWake, Kind = kind, Label = note };
                    wakeLines.Add(wakeEntry);
                    while (wakeLines.Count > UnoWake.HistoryLines) wakeLines.RemoveAt(0);
                }
                wakeEntry.Text = UJ.Clip(OneLine(text), 300);        // (with tools it may narrate first: the line is the latest text of the turn, like the bubble)
            }
            if (note.Length > 0) Notice("info", UnoWake.Note(note));
            QueueSave();                                              // the view and the state (the history of its own lines) are saved a moment later
        }

        // One thing that waits for Storm, as the wake-up rules see it: a key that stays the same for as long as the thing exists, and its words for the message.
        class WakeNeed { public string Key, Words; }

        // Everything that waits for Storm right now: To do items with a "needs" line that are not done ("todo:<id>"), and notes that need him, the "Needs you" list ("note:<id>").
        // NOT the open question cards: a card means Lightning's turn is waiting for his answer, so no message could go in anyway, and the card shows itself.
        // complete is false when the To do list could not be read (then nothing is forgotten from the saved list because of it).
        List<WakeNeed> CurrentNeeds(out bool complete)
        {
            var list = new List<WakeNeed>();
            complete = true;
            try
            {
                foreach (object o in UJ.A(UJ.Parse(host.TodoRead()), "items"))
                {
                    var it = o as Dictionary<string, object>;
                    if (it == null || UJ.S(it, "status") == "done" || UJ.S(it, "needs").Length == 0) continue;
                    string id = UJ.S(it, "id"), text = UJ.Clip(OneLine(UJ.S(it, "text")), 60);
                    if (id.Length == 0) id = "text:" + text;
                    list.Add(new WakeNeed { Key = "todo:" + id, Words = "\"" + text + "\" (needs: " + UJ.Clip(OneLine(UJ.S(it, "needs")), 80) + ")" });
                }
            }
            catch (Exception) { complete = false; }
            lock (gate)
            {
                foreach (object o in view)
                {
                    var d = o as Dictionary<string, object>;
                    if (d == null || UJ.S(d, "t") != "notice" || UJ.S(d, "level") != "needs") continue;
                    list.Add(new WakeNeed { Key = "note:" + UJ.S(d, "id"), Words = (UJ.S(d, "title").Length > 0 ? UJ.S(d, "title") + ": " : "") + UJ.Clip(OneLine(UJ.S(d, "text")), 100) });
                }
            }
            return list;
        }

        // The things that need him and were not there at the last wake-up that asked (the signature: only a key that is not in the saved list is NEW). With no saved list at all (the
        // state came from the build before this one) what needs him now counts as told, so the first return after the update does not repeat the old list once more.
        List<WakeNeed> FreshNeeds(List<WakeNeed> all)
        {
            lock (gate)
            {
                if (!wakeSeenKnown)
                {
                    wakeSeenKnown = true;
                    foreach (WakeNeed n in all) wakeSeenNeeds.Add(n.Key);
                    return new List<WakeNeed>();
                }
                return all.Where(n => !wakeSeenNeeds.Contains(n.Key)).ToList();
            }
        }

        // a coming-back that asked nothing: what is gone from his lists is forgotten (if it ever needs him again it is new again)
        void PruneSeen(List<WakeNeed> all)
        {
            bool changed;
            lock (gate)
            {
                int before = wakeSeenNeeds.Count;
                wakeSeenNeeds.IntersectWith(all.Select(n => n.Key));
                changed = wakeSeenNeeds.Count != before;
            }
            if (changed) QueueSave();
        }

        static string OneLine(string s) { return System.Text.RegularExpressions.Regex.Replace(s ?? "", @"\s+", " ").Trim(); }

        // from the page: Storm came back to Squall (awaySec seconds away) or started typing in Uno's box. needsHere: the number the page shows under "Needs you" (not used any more:
        // the host looks at his lists itself, and never repeats the whole list). The answer says whether Lightning was asked, and if not why not (the page does nothing with it).
        // Storm, 4 Nov 2026: "Just wasting usage" and "I don't want lightning just willingly doing loops": the dot wakes at both, Lightning is asked only when a turn is worth it.
        public object Wake(string kind, int awaySec, int needsHere)
        {
            var s = settings;
            if (kind != "focus" && kind != "typing") { host.Log("uno wake: a trigger the host does not know (" + UJ.Clip(kind ?? "", 20) + ")"); return UJ.Obj("ok", false, "asked", false, "why", "unknown trigger"); }
            string label = UnoWake.Label(kind, "", awaySec);
            if (kind == "focus" ? !s.WakeFocus : !s.WakeTyping)
            {
                host.Log("uno wake: " + kind + " skipped (" + label + "): that trigger is switched off in the settings");
                return UJ.Obj("ok", true, "asked", false, "why", kind + " wake-ups are off");
            }
            if (kind == "typing")
            {
                host.Log("uno wake: typing not asked (" + label + "): typing only wakes the dot, it never asks Lightning");
                return UJ.Obj("ok", true, "asked", false, "why", "typing only wakes the dot, it never asks Lightning");
            }
            if (!s.WakeAsk)
            {
                host.Log("uno wake: " + kind + " not asked (" + label + "): asking Lightning is switched off, the dot only wakes");
                return UJ.Obj("ok", true, "asked", false, "why", "asking Lightning is off");
            }
            lock (wakeLock)
            {
                bool complete;
                var all = CurrentNeeds(out complete);
                var fresh = FreshNeeds(all);
                string quiet = UnoWake.NotWorth(awaySec, s.WakeAwayMinutes, fresh.Count);          // short away and nothing new: not worth a model turn
                if (quiet.Length > 0 && complete) PruneSeen(all);
                if (quiet.Length == 0) quiet = UnoWake.FocusTooSoon(Now(), lastFocusWake);          // the 10-minute rule between two coming-backs that asked
                if (quiet.Length > 0)
                {
                    host.Log("uno wake: focus not asked: " + quiet);                              // log only: no note, no bubble, the dot has woken by itself
                    return UJ.Obj("ok", true, "asked", false, "why", quiet);
                }
                string why = WakeWhyNot();
                if (why.Length > 0) return SkipWake(kind, label, why);
                SendWake(kind, "", awaySec, fresh, all, complete);
            }
            return UJ.Obj("ok", true, "asked", true);
        }

        // a wake-up that WOULD have asked and a guard stopped: one log line, and a quiet note in the feed (the same skip for the same trigger is noted once a minute at most:
        // alt-tabbing back and forth must not fill the feed; every one is still logged). No line is invented for the bubble. "Too soon" (a few seconds behind another wake-up) is
        // only logged.
        object SkipWake(string kind, string label, string why)
        {
            host.Log("uno wake: " + kind + " skipped (" + label + "): " + why);
            if (why == UnoWake.TooSoonWhy) return UJ.Obj("ok", true, "asked", false, "why", why);
            DateTime now = Now();
            string key = kind + "|" + why;
            bool show;
            lock (gate)
            {
                DateTime last;
                show = !wakeNoted.TryGetValue(key, out last) || (now - last).TotalSeconds >= UnoWake.GapSeconds;
                if (show)
                {
                    wakeNoted[key] = now;
                    if (wakeNoted.Count > 40) foreach (string k in wakeNoted.Where(kv => (now - kv.Value).TotalSeconds >= UnoWake.GapSeconds).Select(kv => kv.Key).ToList()) wakeNoted.Remove(k);
                }
            }
            if (show) Notice("info", UnoWake.SkipNote(label, why));
            return UJ.Obj("ok", true, "asked", false, "why", why);
        }

        // the message goes out. fresh: what is new for him (the only things the message lists); all: everything that needs him now (it becomes the saved list, so none of it is
        // new next time); complete: false when the To do list could not be read (then the saved list is only added to).
        void SendWake(string kind, string at, int awaySec, List<WakeNeed> fresh, List<WakeNeed> all, bool complete)
        {
            DateTime now = Now();
            bool tools = UnoWake.UsesTools(kind, awaySec, settings.WakeAwayMinutes);
            string label = UnoWake.Label(kind, at, awaySec);
            int perHour;
            List<UnoWake.WakeLine> recent;
            string[] seenBefore;
            DateTime focusBefore;
            lock (gate)
            {
                string today = now.ToString("yyyy-MM-dd");
                if (wakeDay != today) { wakeDay = today; wakeCount = 0; }
                wakeStamps.RemoveAll(t => t > now || (now - t).TotalMinutes >= 60);
                perHour = wakeStamps.Count + 1;
                recent = new List<UnoWake.WakeLine>(wakeLines);
                seenBefore = wakeSeenNeeds.ToArray(); focusBefore = lastFocusWake;
                wakeCount++; lastWake = now;
                if (kind == "focus") lastFocusWake = now;
                wakeStamps.Add(now);
                while (wakeStamps.Count > 120) wakeStamps.RemoveAt(0);
                if (complete) wakeSeenNeeds.Clear();
                foreach (WakeNeed n in all) wakeSeenNeeds.Add(n.Key);
                wakeSeenKnown = true;
                wakeReplyFor = kind; wakeNoteFor = label; wakeSpoke = false; wakeSkipped = false; wakeEntry = null;
            }
            string prompt = UnoWake.Prompt(kind, at, awaySec, now, fresh.Select(n => n.Words).ToList(), tools, perHour, recent);
            SaveState();
            host.Log("uno wake: " + kind + " asked (" + label + (tools ? "; it may look at the To do list" : "; a quick line, no tools") + (fresh.Count > 0 ? "; " + fresh.Count + " new" : "") + ")");
            host.Emit(UJ.Obj("event", "uno", "kind", "wake", "why", kind, "at", at, "awaySec", awaySec, "asks", true));
            var res = SendMessage(prompt, null, label) as Dictionary<string, object>;
            if (res != null && !UJ.B(res, "ok", true))
            {
                ClearWakeReply();
                lock (gate) { wakeSeenNeeds.Clear(); foreach (string k in seenBefore) wakeSeenNeeds.Add(k); lastFocusWake = focusBefore; }   // it never got the news: the same things are new at the next try
                host.Log("uno wake: " + kind + " could not go (" + label + "): " + UJ.S(res, "error"));
            }
        }

        void TickWake()
        {
            var s = settings;
            DateTime now = Now();
            WakeHeldOver(now);
            if (s.WakeTimes.Count == 0 || !s.Configured || !HasKey()) return;
            string key;
            lock (gate) key = UnoWake.DueTime(now, s.WakeTimes, wakeFired);
            if (key.Length == 0) return;
            string at = UnoWake.TimeOf(key);
            if (!s.WakeAsk)
            {
                MarkFired(key, now);                         // his setting: no message to Lightning, the dot wakes and that is all (no line, no note)
                SaveState();
                host.Log("uno wake: time " + at + " not asked: asking Lightning is switched off, the dot only wakes");
                host.Emit(UJ.Obj("event", "uno", "kind", "wake", "why", "time", "at", at, "awaySec", 0, "asks", false));
                return;
            }
            lock (wakeLock)
            {
                string why = WakeWhyNot();
                if (why == UnoWake.TooSoonWhy) { host.Log("uno wake: time " + at + " waits: " + why); return; }   // a few seconds behind another wake-up: the next tick, no note
                if (why.Length > 0) { HoldWake(key, at, why); return; }   // not now: it is tried again at the next tick for as long as the half hour lasts
                MarkFired(key, now);
                lock (gate) wakeHeld.Remove(key);
                bool complete;
                var all = CurrentNeeds(out complete);
                SendWake("time", at, 0, FreshNeeds(all), all, complete);   // a set time always asks
            }
        }

        // a scheduled time a guard is holding back: said once (a note and a log line), then retried at every tick; WakeHeldOver says if the half hour ran out
        void HoldWake(string key, string at, string why)
        {
            bool first;
            lock (gate) { first = !wakeHeld.ContainsKey(key); wakeHeld[key] = why; }
            if (!first) return;
            host.Log("uno wake: time " + at + " held back (" + why + "); it tries again for " + UnoWake.WindowMinutes + " minutes");
            Notice("info", "Wake-up (" + at + ") is held back: " + why + ". It tries again for up to " + UnoWake.WindowMinutes + " minutes.");
        }

        void WakeHeldOver(DateTime now)
        {
            List<KeyValuePair<string, string>> over;
            lock (gate) over = wakeHeld.Where(kv => wakeFired.Contains(kv.Key) || (now - UnoWake.AtOf(kv.Key)).TotalMinutes > UnoWake.WindowMinutes).ToList();
            foreach (var kv in over)
            {
                bool sent;
                lock (gate) { wakeHeld.Remove(kv.Key); sent = wakeFired.Contains(kv.Key); }
                if (sent) continue;
                string at = UnoWake.TimeOf(kv.Key);
                host.Log("uno wake: time " + at + " skipped (" + kv.Value + "): its half hour ran out");
                Notice("info", UnoWake.SkipNote(at, kv.Value + ", and its half hour ran out"));
            }
        }

        void MarkFired(string key, DateTime now)
        {
            string today = now.ToString("yyyy-MM-dd"), yesterday = now.AddDays(-1).ToString("yyyy-MM-dd");
            lock (gate)
            {
                wakeFired.Add(key);
                wakeFired.RemoveAll(k => !k.StartsWith(today, StringComparison.Ordinal) && !k.StartsWith(yesterday, StringComparison.Ordinal));
            }
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            try { cts.Cancel(); } catch (Exception) { }
            DenyAllCards();
            try { Computer.Stop(); } catch (Exception) { }
            try { Files.Stop(); } catch (Exception) { }
            try { var r = streamResp; if (r != null) r.Close(); } catch (Exception) { }
            try { if (ticker != null) ticker.Dispose(); } catch (Exception) { }
            try { SaveView(); } catch (Exception) { }
            wake.Set();
        }
    }
}
