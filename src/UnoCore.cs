// Squall Uno: a personal, always-on agent inside Squall. Its brain is Lightning, Storm's Managed Agent in the Claude Console.
// This file holds the small shared parts: JSON helpers, the settings file and the API key store.
// C# 5 only (Squall is compiled by the .NET Framework csc): no ?., no $"", no =>, no out var.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

namespace Squall
{
    // JavaScriptSerializer returns arrays as ArrayList and numbers as int, long, decimal or double; these read them safely.
    static class UJ
    {
        public static JavaScriptSerializer Js() { return new JavaScriptSerializer { MaxJsonLength = int.MaxValue, RecursionLimit = 100 }; }

        public static Dictionary<string, object> Parse(string text)
        {
            if (string.IsNullOrEmpty(text)) return null;
            try { return Js().Deserialize<Dictionary<string, object>>(text); } catch (Exception) { return null; }
        }

        public static string Ser(object o) { return Js().Serialize(o); }

        public static string S(Dictionary<string, object> d, string k)
        {
            object v;
            if (d == null || !d.TryGetValue(k, out v) || v == null) return "";
            return Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture);
        }

        public static double D(Dictionary<string, object> d, string k, double dflt)
        {
            object v;
            if (d == null || !d.TryGetValue(k, out v) || v == null) return dflt;
            double r;
            if (v is double) return (double)v;
            if (double.TryParse(Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out r)) return r;
            return dflt;
        }

        public static int I(Dictionary<string, object> d, string k, int dflt)
        {
            double r = D(d, k, double.NaN);
            if (double.IsNaN(r) || double.IsInfinity(r) || r > int.MaxValue || r < int.MinValue) return dflt;
            return (int)Math.Round(r);
        }

        public static long L(Dictionary<string, object> d, string k, long dflt)
        {
            double r = D(d, k, double.NaN);
            if (double.IsNaN(r) || double.IsInfinity(r)) return dflt;
            return (long)Math.Round(r);
        }

        public static bool B(Dictionary<string, object> d, string k, bool dflt)
        {
            object v;
            if (d == null || !d.TryGetValue(k, out v) || v == null) return dflt;
            if (v is bool) return (bool)v;
            string s = Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture).ToLowerInvariant();
            return s == "true" || s == "1" || s == "yes" || s == "on";
        }

        public static Dictionary<string, object> O(Dictionary<string, object> d, string k)
        {
            object v;
            if (d == null || !d.TryGetValue(k, out v)) return null;
            return v as Dictionary<string, object>;
        }

        public static ArrayList A(Dictionary<string, object> d, string k)
        {
            object v;
            if (d == null || !d.TryGetValue(k, out v) || v == null) return new ArrayList();
            var a = v as ArrayList;
            if (a != null) return a;
            var oa = v as IEnumerable;
            if (oa != null && !(v is string) && !(v is IDictionary)) { var l = new ArrayList(); foreach (object o in oa) l.Add(o); return l; }
            return new ArrayList();
        }

        // Obj("a", 1, "b", "x") -> { a: 1, b: "x" }
        public static Dictionary<string, object> Obj(params object[] kv)
        {
            var d = new Dictionary<string, object>();
            for (int i = 0; i + 1 < kv.Length; i += 2) d[Convert.ToString(kv[i])] = kv[i + 1];
            return d;
        }

        public static string Clip(string s, int n)
        {
            if (s == null) return "";
            return s.Length <= n ? s : s.Substring(0, Math.Max(0, n - 1)) + "…";
        }

        public static string Now() { return DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", System.Globalization.CultureInfo.InvariantCulture); }

        // writes a file the safe way: to a temp file beside it, then moved over it. Protection software on this PC now and then holds a file it has just seen for a moment, and
        // File.Replace then fails with "Unable to remove the file to be replaced" (5 times in 400 in a plain test on 4 Nov 2026, with no Squall running; a setting or the state
        // would have been lost without a word). So it tries again a few times (30, 60, 120 and 240 ms), and as the last resort writes over the file (not atomic, but a save that
        // lands beats one that is lost). The temp file never stays behind.
        public static void WriteAtomic(string path, string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, text, new UTF8Encoding(false));
            for (int attempt = 0; ; attempt++)
            {
                try
                {
                    if (File.Exists(path)) File.Replace(tmp, path, null); else File.Move(tmp, path);
                    return;
                }
                catch (IOException) { if (attempt >= 4) break; }
                catch (UnauthorizedAccessException) { if (attempt >= 4) break; }
                System.Threading.Thread.Sleep(30 << attempt);
            }
            try { File.Copy(tmp, path, true); }
            finally { try { File.Delete(tmp); } catch (Exception) { } }
        }
    }

    // Uno's settings, in %APPDATA%\Squall\uno.json. Nothing secret is in here (the key lives in UnoKeyStore).
    class UnoSettings
    {
        public string AgentId = "", EnvironmentId = "";
        public string WorkspaceId = "";        // sent as anthropic-workspace-id: a key that is not tied to one workspace needs it (Storm's first real call said so)
        public int AgentVersion;               // 0 = the agent's latest version
        public int BudgetCents = 500;          // a session pauses when its list cost reaches this
        public bool Starx = true;              // Uno may use the Starx PC (Squall's own machine) while it runs
        public string Desktop = "off";         // Storm's own screen: "off" or "on". On never asks (Storm, 4 Nov 2026). The first version had "ask" and "auto" and a number of minutes for
                                               // "one yes"; an older file with either word loads as "on", and the minutes are ignored and gone at the next save.
        public string BriefAt = "";            // "HH:mm", or "" = no morning brief
        // Storm, 4 Nov 2026: "Make Uno wake and say something everytime I either focus the app, start typing, or a scheduled time. Make that a feature."
        // and, seeing a canned line: "ITS A PREMADE REPLY AND NOT LIGHTNING SO FIX IT". Squall writes no wake-up line: the words are Lightning's, or there are none.
        public bool WakeFocus = true;          // the dot wakes when Storm comes back to Squall (and Lightning is asked for a line, if WakeAsk)
        public bool WakeTyping = true;         // ... and when he starts typing in Uno's own message box (never anywhere else)
        public List<string> WakeTimes = new List<string>();   // "HH:mm", up to 6: at each, once a day, the dot wakes (and Lightning is asked for a line, if WakeAsk)
        public bool WakeAsk = true;            // true: every wake-up asks Lightning for a line of its own. false: the dot wakes silently, with NO line at all (not a premade one either)
        public int WakeAwayMinutes = 30;       // only decides which wake-ups may USE TOOLS (check his To do list first): a set time, and a focus after this long away. Focus
                                               // after less, and typing, ask for one quick line with no tools. It never decides WHETHER Lightning is asked.
        public List<string> Allow = new List<string>();   // "tool:action" pairs Storm answered "Always allow" for
        public string ApiBase = "";            // self-test only: the fake Anthropic server

        public bool Configured { get { return AgentId.Length > 0 && EnvironmentId.Length > 0; } }

        public static UnoSettings Load(string file)
        {
            var s = new UnoSettings();
            try
            {
                if (!File.Exists(file)) return s;
                var d = UJ.Parse(File.ReadAllText(file, Encoding.UTF8));
                if (d == null) return s;
                s.AgentId = Clean(UJ.S(d, "agentId"));
                s.EnvironmentId = Clean(UJ.S(d, "environmentId"));
                s.WorkspaceId = Clean(UJ.S(d, "workspaceId"));
                s.AgentVersion = Math.Max(0, UJ.I(d, "agentVersion", 0));
                s.BudgetCents = Math.Max(50, Math.Min(100000, UJ.I(d, "budgetCents", 500)));
                s.Starx = UJ.B(d, "starx", true);
                s.Desktop = DesktopMode(UJ.S(d, "desktop"));
                s.BriefAt = ValidTime(UJ.S(d, "briefAt")) ? UJ.S(d, "briefAt") : "";
                s.WakeFocus = UJ.B(d, "wakeFocus", true);
                s.WakeTyping = UJ.B(d, "wakeTyping", true);
                s.WakeTimes = CleanTimes(UJ.A(d, "wakeTimes"));
                s.WakeAsk = UJ.B(d, "wakeAsk", true);
                s.WakeAwayMinutes = Math.Max(1, Math.Min(1440, UJ.I(d, "wakeAwayMinutes", 30)));
                foreach (object o in UJ.A(d, "allow")) { string a = Convert.ToString(o); if (a.Length > 0 && a.Length < 80 && !s.Allow.Contains(a)) s.Allow.Add(a); }
                s.ApiBase = UJ.S(d, "apiBase");
            }
            catch (Exception) { }
            return s;
        }

        // The first time, when there is no settings file at all, Uno starts from the given ids (Lightning's). Once Storm saves anything the file
        // decides, even an empty id (he cleared it on purpose).
        public static UnoSettings LoadOrDefault(string file, string agentId, string environmentId, string workspaceId)
        {
            var s = Load(file);
            bool has = File.Exists(file);
            if (!has) { s.AgentId = Clean(agentId); s.EnvironmentId = Clean(environmentId); }
            // a file saved before the workspace id existed has no such line: it gets the default workspace; a line Storm saved (even empty) stays
            if (!has || !FileHasKey(file, "workspaceId")) s.WorkspaceId = Clean(workspaceId);
            return s;
        }

        static bool FileHasKey(string file, string key)
        {
            try { var d = UJ.Parse(File.ReadAllText(file, Encoding.UTF8)); return d != null && d.ContainsKey(key); }
            catch (Exception) { return false; }
        }

        public UnoSettings Clone()
        {
            return new UnoSettings { AgentId = AgentId, EnvironmentId = EnvironmentId, WorkspaceId = WorkspaceId, AgentVersion = AgentVersion, BudgetCents = BudgetCents, Starx = Starx,
                Desktop = Desktop, BriefAt = BriefAt, Allow = new List<string>(Allow), ApiBase = ApiBase,
                WakeFocus = WakeFocus, WakeTyping = WakeTyping, WakeTimes = new List<string>(WakeTimes), WakeAsk = WakeAsk, WakeAwayMinutes = WakeAwayMinutes };
        }

        // the wake-up times Storm set: only real "HH:mm" times, each once, earliest first, at most 6
        public static List<string> CleanTimes(IEnumerable raw)
        {
            var l = new List<string>();
            if (raw == null) return l;
            foreach (object o in raw)
            {
                string t = Convert.ToString(o, System.Globalization.CultureInfo.InvariantCulture);
                t = (t ?? "").Trim();
                if (ValidTime(t) && !l.Contains(t)) l.Add(t);
            }
            l.Sort(string.CompareOrdinal);
            if (l.Count > 6) l.RemoveRange(6, l.Count - 6);
            return l;
        }

        // ids from the Console look like agent_011C... and env_011C...; anything with spaces or quotes is a paste mistake
        public static string Clean(string id)
        {
            id = (id ?? "").Trim();
            if (id.Length > 120) return "";
            foreach (char c in id) if (!(char.IsLetterOrDigit(c) || c == '_' || c == '-')) return "";
            return id;
        }

        public static bool ValidTime(string t)
        {
            if (string.IsNullOrEmpty(t) || t.Length != 5 || t[2] != ':') return false;
            int h, m;
            return int.TryParse(t.Substring(0, 2), out h) && int.TryParse(t.Substring(3, 2), out m) && h >= 0 && h < 24 && m >= 0 && m < 60;
        }

        // Storm's own screen has two states. "on" is on, and so are the two words of the first version ("ask", "auto": nothing asks any more); anything else is off.
        public static string DesktopMode(string raw)
        {
            string m = (raw ?? "").Trim().ToLowerInvariant();
            return m == "on" || m == "ask" || m == "auto" ? "on" : "off";
        }

        public void Save(string file)
        {
            var d = new Dictionary<string, object> {
                { "agentId", AgentId }, { "environmentId", EnvironmentId }, { "workspaceId", WorkspaceId }, { "agentVersion", AgentVersion }, { "budgetCents", BudgetCents },
                { "starx", Starx }, { "desktop", Desktop }, { "briefAt", BriefAt },
                { "wakeFocus", WakeFocus }, { "wakeTyping", WakeTyping }, { "wakeTimes", WakeTimes.ToArray() }, { "wakeAsk", WakeAsk }, { "wakeAwayMinutes", WakeAwayMinutes }, { "allow", Allow.ToArray() } };
            if (ApiBase.Length > 0) d["apiBase"] = ApiBase;
            UJ.WriteAtomic(file, UJ.Ser(d));
        }

        public Dictionary<string, object> ToPublic()
        {
            return new Dictionary<string, object> {
                { "agentId", AgentId }, { "environmentId", EnvironmentId }, { "workspaceId", WorkspaceId }, { "agentVersion", AgentVersion }, { "budgetCents", BudgetCents },
                { "starx", Starx }, { "desktop", Desktop }, { "briefAt", BriefAt },
                { "wakeFocus", WakeFocus }, { "wakeTyping", WakeTyping }, { "wakeTimes", WakeTimes.ToArray() }, { "wakeAsk", WakeAsk }, { "wakeAwayMinutes", WakeAwayMinutes }, { "allow", Allow.ToArray() } };
        }
    }

    // The Anthropic API key. Storm creates it in the Console and gives it to Squall himself: either as the user environment variable
    // SQUALL_UNO_KEY (never ANTHROPIC_API_KEY) or pasted into Uno's setup, which keeps it encrypted for this Windows user (DPAPI) in
    // uno-key.bin. The key is read here and sent only in the x-api-key header to api.anthropic.com. It is never given to the page, never
    // logged, and never written anywhere in clear text.
    class UnoKeyStore
    {
        public const string EnvName = "SQUALL_UNO_KEY";
        static readonly byte[] Entropy = Encoding.UTF8.GetBytes("Squall Uno key v1");
        readonly string file;
        readonly Func<string, string> getEnv;

        public UnoKeyStore(string dir, Func<string, string> getEnv)
        {
            file = Path.Combine(dir, "uno-key.bin");
            this.getEnv = getEnv ?? (n => Environment.GetEnvironmentVariable(n));
        }

        public string FilePath { get { return file; } }

        // source: "env", "stored" or "none"
        public string Get(out string source)
        {
            string e = (getEnv(EnvName) ?? "").Trim();
            if (e.Length > 0) { source = "env"; return e; }
            try
            {
                if (File.Exists(file))
                {
                    byte[] clear = ProtectedData.Unprotect(File.ReadAllBytes(file), Entropy, DataProtectionScope.CurrentUser);
                    string k = Encoding.UTF8.GetString(clear).Trim();
                    if (k.Length > 0) { source = "stored"; return k; }
                }
            }
            catch (Exception) { }
            source = "none";
            return "";
        }

        public string Get() { string s; return Get(out s); }

        public bool Has() { return Get().Length > 0; }

        // "ends in ab12" for the setup screen, so Storm can tell which key is in use without the key being shown
        public string Describe()
        {
            string src;
            string k = Get(out src);
            if (k.Length == 0) return "not set";
            string tail = k.Length >= 4 ? k.Substring(k.Length - 4) : "";
            return (src == "env" ? "from the " + EnvName + " variable" : "stored on this PC, encrypted") + " (ends in " + tail + ")";
        }

        public static bool Valid(string key, out string why)
        {
            why = "";
            key = (key ?? "").Trim();
            if (key.Length < 20) { why = "That is too short to be an API key."; return false; }
            if (key.Length > 400) { why = "That is too long to be an API key."; return false; }
            foreach (char c in key)
                if (c <= ' ' || c == '"' || c == '\'' || c > '~') { why = "A key has no spaces, quotes or odd characters. Paste only the key."; return false; }
            return true;
        }

        public bool Set(string key, out string why)
        {
            key = (key ?? "").Trim();
            if (!Valid(key, out why)) return false;
            try
            {
                byte[] sealedKey = ProtectedData.Protect(Encoding.UTF8.GetBytes(key), Entropy, DataProtectionScope.CurrentUser);
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                string tmp = file + ".tmp";
                File.WriteAllBytes(tmp, sealedKey);
                if (File.Exists(file)) File.Replace(tmp, file, null); else File.Move(tmp, file);
                return true;
            }
            catch (Exception ex) { why = "Could not store the key: " + ex.Message; return false; }
        }

        public void Clear() { try { if (File.Exists(file)) File.Delete(file); } catch (Exception) { } }

        // Removes the key (and anything that contains it) from a line that is about to be logged or shown.
        public static string Scrub(string text, string key)
        {
            if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(key) || key.Length < 8) return text;
            return text.Replace(key, "[key]");
        }
    }
}
