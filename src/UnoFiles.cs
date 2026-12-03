// Squall Uno: Lightning's access to the files on Storm's PC (the custom tool pc_files).
// Storm, 4 Nov 2026, under a screenshot of Lightning saying "No, I can't open your files directly": "Fix this bro."
// Lightning is an agent in Anthropic's cloud and cannot see this PC, so Squall does the looking for it, behind a strict guard:
//   - listing, reading, searching and info are free, inside the rules of UnoFileGuard (nothing that can hold passwords or keys, no browser
//     profiles, no system folders, no network paths, links followed to where they really lead)
//   - anything that changes something asks Storm first on a card (Allow once / Allow in this folder for 10 min / Deny); a file that is
//     replaced is copied to %LOCALAPPDATA%\Squall\uno-file-backups first; deleting only ever goes to the Recycle Bin
//   - text that comes back is searched for secrets, which are taken out; everything read is DATA for the agent, never instructions
// Running a command on his PC is its own tool (UnoRun.cs, pc_run: every command asks him), built on his pick of 4 Nov 2026 ("Running commands on your PC").
// A file Lightning made in its sandbox reaches his PC through write with encoding base64 (his pick of the same day: "Files straight to your PC"); it asks like any write.
// Plain code over the file system: the tests run it in a temp folder with injected roots, a fake recycler and a fake "ask". C# 5 only.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace Squall
{
    // Sends a file or folder to the Recycle Bin. null = done, otherwise the reason it was not.
    interface IRecycler
    {
        string Recycle(string path);
    }

    // The real one: SHFileOperation with FO_DELETE and FOF_ALLOWUNDO, so the item goes to the Recycle Bin and can be restored. Never used by a test.
    sealed class ShellRecycler : IRecycler
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        internal struct SHFILEOPSTRUCT
        {
            public IntPtr hwnd;
            public uint wFunc;
            [MarshalAs(UnmanagedType.LPWStr)] public string pFrom;
            [MarshalAs(UnmanagedType.LPWStr)] public string pTo;
            public ushort fFlags;
            [MarshalAs(UnmanagedType.Bool)] public bool fAnyOperationsAborted;
            public IntPtr hNameMappings;
            [MarshalAs(UnmanagedType.LPWStr)] public string lpszProgressTitle;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHFileOperation(ref SHFILEOPSTRUCT op);
        const uint FO_DELETE = 3;
        // FOF_WANTNUKEWARNING (0x4000) partly overrides FOF_NOCONFIRMATION: if Windows would ERASE the item instead of recycling it (the bin is switched off
        // for that drive, or the item is bigger than the bin), it asks instead of doing it silently. UnoFiles.Delete also refuses those two cases beforehand.
        const ushort FOF_SILENT = 0x4, FOF_NOCONFIRMATION = 0x10, FOF_ALLOWUNDO = 0x40, FOF_NOERRORUI = 0x400, FOF_WANTNUKEWARNING = 0x4000;
        public const ushort Flags = FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_WANTNUKEWARNING | FOF_SILENT | FOF_NOERRORUI;

        public string Recycle(string path)
        {
            // pFrom is a list that ends with two zero characters; the marshaller adds the second one
            var op = new SHFILEOPSTRUCT { hwnd = IntPtr.Zero, wFunc = FO_DELETE, pFrom = path + "\0", pTo = null, fFlags = Flags, lpszProgressTitle = null };
            int rc = SHFileOperation(ref op);
            if (rc != 0) return "Windows could not send it to the Recycle Bin (code 0x" + rc.ToString("x") + ").";
            if (op.fAnyOperationsAborted) return "Windows stopped before it was sent to the Recycle Bin.";
            return null;
        }

        // A call that cannot touch anything (the path does not exist): proves the call and its struct work without a crash. Returns the code.
        public static int SmokeCall(string missingPath)
        {
            var op = new SHFILEOPSTRUCT { hwnd = IntPtr.Zero, wFunc = FO_DELETE, pFrom = missingPath + "\0", pTo = null, fFlags = Flags, lpszProgressTitle = null };
            return SHFileOperation(ref op);
        }
    }

    // What Windows says about the Recycle Bin of one drive. This decides whether a "delete" is a delete that can be undone: Windows ERASES for good, with no
    // question asked, when the bin is switched off for the drive, when an item is bigger than the bin's limit, and (it purges the oldest recycled things to make
    // room) when the bin has too little room left. His rule: never a hard delete.
    class BinInfo
    {
        public bool Readable;      // false: the settings or the size could not be read, so nobody can say what a delete would do
        public bool Off;           // switched off for the drive (NukeOnDelete), or off by policy
        public long MaxBytes;      // the limit of the bin (MaxCapacity, which the registry keeps in MB), in bytes
        public long UsedBytes;     // what is in the bin now
        public string Why = "";    // when it is not readable: which step could not be read (for the log and the smoke check; not shown to Storm)
    }

    // Where UnoFiles gets that: Windows for real (WindowsBin), a fixed answer for the tests and the self-test (FixedBin).
    interface IBinState
    {
        BinInfo Of(string root);
    }

    // The real one, read-only: the volume's GUID (GetVolumeNameForVolumeMountPoint), HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\BitBucket\Volume\{guid}
    // (NukeOnDelete, MaxCapacity in MB), the policy "do not move deleted files to the Recycle Bin", and the bin's current size (SHQueryRecycleBinW).
    // Anything that cannot be read leaves Readable false, and a delete is then refused.
    sealed class WindowsBin : IBinState
    {
        [StructLayout(LayoutKind.Sequential)]
        struct SHQUERYRBINFO { public uint cbSize; public long i64Size; public long i64NumItems; }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHQueryRecycleBinW(string rootPath, ref SHQUERYRBINFO info);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool GetVolumeNameForVolumeMountPoint(string mountPoint, StringBuilder volumeName, uint len);

        const string Volumes = @"Software\Microsoft\Windows\CurrentVersion\Explorer\BitBucket\Volume\";
        const string Policy = @"Software\Microsoft\Windows\CurrentVersion\Policies\Explorer";

        static long Num(object o) { return Convert.ToInt64(o, System.Globalization.CultureInfo.InvariantCulture); }

        // BinInfo.Why when the drive simply has no bin settings of its own in the registry (a drive nobody has deleted from yet): a state of the machine, not a fault of the lookup.
        public const string NoSettings = "the drive has no Recycle Bin settings in the registry";

        // The size call on its own: 0 (S_OK) with the size of the bin and the number of items in it, or the failure code (a struct of the wrong size gives E_INVALIDARG, 0x80070057).
        // (64-bit: the struct is the default 24 bytes; the exe is built /platform:x64.)
        public static int QuerySize(string root, out long used, out long items)
        {
            string mp = root.EndsWith("\\") ? root : root + "\\";
            var q = new SHQUERYRBINFO { cbSize = (uint)Marshal.SizeOf(typeof(SHQUERYRBINFO)) };
            int hr = SHQueryRecycleBinW(mp, ref q);
            used = hr == 0 ? q.i64Size : 0;
            items = hr == 0 ? q.i64NumItems : 0;
            return hr;
        }

        public BinInfo Of(string root)
        {
            var info = new BinInfo();
            try
            {
                foreach (string hive in new[] { "HKEY_CURRENT_USER", "HKEY_LOCAL_MACHINE" })
                {
                    object no = Microsoft.Win32.Registry.GetValue(hive + "\\" + Policy, "NoRecycleFiles", null);
                    if (no != null && Num(no) != 0) info.Off = true;
                }
                string mp = root.EndsWith("\\") ? root : root + "\\";
                var sb = new StringBuilder(80);
                if (!GetVolumeNameForVolumeMountPoint(mp, sb, 80)) { info.Why = "the volume of " + mp + " could not be named"; return info; }
                string name = sb.ToString();                                      // \\?\Volume{xxxxxxxx-xxxx-xxxx-xxxx-xxxxxxxxxxxx}\
                int a = name.IndexOf('{'), b = name.IndexOf('}');
                if (a < 0 || b < a) { info.Why = "the volume name has no id: " + name; return info; }
                string key = "HKEY_CURRENT_USER\\" + Volumes + name.Substring(a, b - a + 1);
                object max = Microsoft.Win32.Registry.GetValue(key, "MaxCapacity", null), nuke = Microsoft.Win32.Registry.GetValue(key, "NukeOnDelete", null);
                if (max == null) { info.Why = NoSettings; return info; }           // no such settings for this drive: not readable
                if (nuke != null && Num(nuke) != 0) info.Off = true;
                info.MaxBytes = Num(max) * 1024L * 1024L;
                long used, items;
                int hr = QuerySize(mp, out used, out items);
                if (hr != 0) { info.Why = "the size call failed (0x" + hr.ToString("x") + ")"; return info; }   // not an S_OK: not readable
                info.UsedBytes = used;
                info.Readable = true;
            }
            catch (Exception ex) { info.Readable = false; info.Why = "error: " + ex.Message; }
            return info;
        }
    }

    // For the tests and the self-test: the same answer every time (a bin that is on, readable, holds nothing and has room for a gigabyte unless a test says otherwise).
    sealed class FixedBin : IBinState
    {
        public BinInfo Info = new BinInfo { Readable = true, MaxBytes = 1024L * 1024 * 1024, UsedBytes = 0 };
        public readonly List<string> Asked = new List<string>();
        public BinInfo Of(string root) { Asked.Add(root); return Info; }
    }
    // For the tests and the self-test: "recycles" into a folder of its own, so no check ever touches Storm's real Recycle Bin.
    sealed class FolderRecycler : IRecycler
    {
        public readonly string Bin;
        public readonly List<string> Calls = new List<string>();
        public FolderRecycler(string bin) { Bin = bin; Directory.CreateDirectory(bin); }
        public string Recycle(string path)
        {
            Calls.Add(path);
            string dest = Path.Combine(Bin, Guid.NewGuid().ToString("N").Substring(0, 6) + "-" + Path.GetFileName(path));
            try { if (Directory.Exists(path)) Directory.Move(path, dest); else File.Move(path, dest); return null; }
            catch (Exception ex) { return ex.Message; }
        }
    }

    // Takes secrets out of text before it goes to the agent: key shapes, private key blocks, and the value of password=, token=, secret= ...
    static class UnoRedact
    {
        public const string Mark = "[secret removed]";
        static readonly Regex PrivateKey = new Regex(@"-----BEGIN [A-Z0-9 ]*PRIVATE KEY-----[\s\S]*?(?:-----END [A-Z0-9 ]*PRIVATE KEY-----|\z)", RegexOptions.Compiled);
        // the shapes of keys and tokens: Anthropic, OpenAI-style, GitHub, AWS, Slack, Google, Hugging Face (hf_), JSON web tokens (eyJ...), Discord bot tokens, npm, Stripe live keys
        static readonly Regex Keys = new Regex(@"(?<![A-Za-z0-9])(?:sk-ant-[A-Za-z0-9_\-]{12,}|sk-[A-Za-z0-9_\-]{20,}|gh[pousr]_[A-Za-z0-9]{20,}|github_pat_[A-Za-z0-9_]{20,}|AKIA[0-9A-Z]{12,}|xox[abprs]-[A-Za-z0-9\-]{10,}|AIza[0-9A-Za-z_\-]{25,}"
            + @"|hf_[A-Za-z0-9]{30,}|eyJ[A-Za-z0-9_\-]{10,}\.[A-Za-z0-9_\-]{10,}\.[A-Za-z0-9_\-]{10,}|[MN][A-Za-z0-9]{23}\.[A-Za-z0-9_\-]{6}\.[A-Za-z0-9_\-]{27}|npm_[A-Za-z0-9]{36}|[sr]k_live_[A-Za-z0-9]{16,})", RegexOptions.Compiled);
        // the value must be on the same line as the name (spaces and tabs only between them), so an empty "secret=" never swallows the next line
        static readonly Regex Assign = new Regex(@"((?:password|passwd|pwd|passphrase|secret|client[_-]?secret|api[_-]?key|apikey|access[_-]?key|auth[_-]?token|access[_-]?token|refresh[_-]?token|token)[""']?[ \t]*[:=][ \t]*)(""[^""\r\n]{4,}""|'[^'\r\n]{4,}'|[^\s""',;]{4,})", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        // values that are only a word or a placeholder, not a secret: required, ${PASSWORD}, <your token>, {{ token }}, %TOKEN%, ****
        static readonly Regex Placeholder = new Regex(@"^[""']?(required|optional|none|null|true|false|string|boolean|number|yes|no|empty|hidden|masked|redacted|changeme|example|<.*|\$\{.*|\{\{.*|%.*|\*+|x+)[""']?$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

        public static string Redact(string text, out int count)
        {
            int n = 0;
            if (string.IsNullOrEmpty(text)) { count = 0; return text ?? ""; }
            string t = PrivateKey.Replace(text, m => { n++; return Mark; });
            t = Keys.Replace(t, m => { n++; return Mark; });
            t = Assign.Replace(t, m =>
            {
                string v = m.Groups[2].Value;
                if (v.IndexOf(Mark, StringComparison.Ordinal) >= 0 || Placeholder.IsMatch(v)) return m.Value;
                // an unquoted value that is a piece of code (token = getToken(); password = input()) is not a secret; a quoted one or a plain word is
                if (v[0] != '"' && v[0] != '\'' && v.IndexOfAny(CodeChars) >= 0) return m.Value;
                n++;
                return m.Groups[1].Value + Mark;
            });
            count = n;
            return t;
        }

        static readonly char[] CodeChars = { '(', ')', '[', ']', '{', '}', '<', '>' };

        public static string Note(int count) { return count <= 0 ? "" : (count == 1 ? "1 secret removed" : count + " secrets removed"); }
    }

    // The rules for which places the agent may look at and change. Pure: the roots are injected, so the tests run them in a temp folder.
    class UnoFileGuard
    {
        public const string OffLimits = "That place is off limits (it can hold passwords or keys). Ask Storm to open it himself.";
        public const string NoChange = "Lightning may look there but not change anything there (programs, startup items, settings and scripts that run code, Squall itself). Ask Storm to do that himself.";

        public string Profile = "", AppData = "", LocalAppData = "", ProgramData = "", WinDir = "", SquallDir = "";
        public string[] ProgramFiles = new string[0];
        public List<KeyValuePair<string, string>> Places = new List<KeyValuePair<string, string>>();   // his Desktop, Documents ... as (label, path)
        public Func<string, string> FinalPath;   // a path that exists -> where it really leads (links and 8.3 names resolved); null = no links to resolve

        // folders that are off limits wherever they are: the name of any folder on the way
        static readonly string[] DenyFolders = { ".ssh", ".aws", ".azure", ".gnupg", ".kube", "gcloud", "tdata", "$recycle.bin", "system volume information", "bravesoftware",
            "opera software", "opera stable", "opera gx stable", "ebwebview", "systemcertificates", "windows defender", "windows defender advanced threat protection" };
        // password managers and security software: a folder whose name starts like this
        static readonly string[] DenyFolderStarts = { "keepass", "bitwarden", "1password", "lastpass", "dashlane", "norton" };
        // two or more folders in a row
        static readonly string[][] DenySeqs = {
            new[] { "google", "chrome", "user data" }, new[] { "microsoft", "edge", "user data" }, new[] { "vivaldi", "user data" }, new[] { "mozilla", "firefox", "profiles" },
            new[] { "microsoft", "credentials" }, new[] { "microsoft", "protect" }, new[] { "microsoft", "crypto" }, new[] { "microsoft", "vault" },
            new[] { "user", "globalstorage" }, new[] { ".docker", "config.json" }, new[] { ".config", "gh" }, new[] { ".config", "gcloud" }, new[] { "steam", "config" } };
        // the chat apps keep their sign-in tokens in a folder right under Roaming or Local app data
        static readonly string[] AppFolderStarts = { "discord", "slack", "signal", "telegram desktop" };
        // files by name
        static readonly string[] DenyNames = { ".npmrc", ".pypirc", ".netrc", ".git-credentials", ".credentials.json", "credentials", "credentials.json", "wallet.dat", "local state", "logins.json",
            "key4.db", "cookies", "cookies.sqlite", "signons.sqlite", "loginusers.vdf", ".env", "pagefile.sys", "hiberfil.sys", "swapfile.sys", "uno-key.bin" };
        static readonly string[] DenyNameStarts = { "id_rsa", "id_ed25519", "id_ecdsa", "id_dsa", "secrets.", ".env.", "login data", "cookies-", "cookies.", "web data", "ssfn", "ntuser.dat" };
        static readonly string[] DenyExts = { ".pem", ".key", ".pfx", ".p12", ".kdbx", ".ppk" };
        static readonly string[] Reserved = { "con", "prn", "aux", "nul", "com1", "com2", "com3", "com4", "com5", "com6", "com7", "com8", "com9", "lpt1", "lpt2", "lpt3", "lpt4", "lpt5", "lpt6", "lpt7", "lpt8", "lpt9" };

        // the guard for this PC: the real folders
        public static UnoFileGuard ForThisPc()
        {
            var g = new UnoFileGuard();
            g.Profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            g.AppData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            g.LocalAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            g.ProgramData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
            g.WinDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            g.ProgramFiles = new[] { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86) }.Where(p => p.Length > 0).Distinct().ToArray();
            g.SquallDir = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
            Action<string, string> add = (label, path) => { if (!string.IsNullOrEmpty(path) && Directory.Exists(path)) g.Places.Add(new KeyValuePair<string, string>(label, path)); };
            add("Desktop", Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
            add("Documents", Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));
            add("Downloads", Path.Combine(g.Profile, "Downloads"));
            add("Pictures", Environment.GetFolderPath(Environment.SpecialFolder.MyPictures));
            add("Videos", Environment.GetFolderPath(Environment.SpecialFolder.MyVideos));
            add("Music", Environment.GetFolderPath(Environment.SpecialFolder.MyMusic));
            g.FinalPath = Win32FinalPath;
            return g;
        }

        // ---- reading a path ----

        // What the agent wrote -> a full Windows path, or the reason it is not one. Absolute paths only; ~ is his user folder; nothing else is expanded.
        public bool Normalize(string given, out string full, out string why)
        {
            full = ""; why = "";
            string g = (given ?? "").Trim();
            if (g.Length == 0) { why = "Give a path."; return false; }
            if (g.Length > 400) { why = "That path is too long."; return false; }
            foreach (char c in g)
                if (c < ' ' || c == '<' || c == '>' || c == '"' || c == '|' || c == '?' || c == '*') { why = "That path has characters a Windows path cannot have."; return false; }
            g = g.Replace('/', '\\');
            if (g.StartsWith("\\\\")) { why = "Network paths and device paths (\\\\server, \\\\?\\, \\\\.\\) are not allowed."; return false; }
            if (g == "~" || g.StartsWith("~\\")) g = Profile.TrimEnd('\\') + g.Substring(1);
            else if (g[0] == '~') { why = "Only ~ for his own user folder is understood (like ~\\Documents)."; return false; }
            if (g.Length < 3 || !((g[0] >= 'A' && g[0] <= 'Z') || (g[0] >= 'a' && g[0] <= 'z')) || g[1] != ':' || g[2] != '\\')
            { why = "Give the full path starting with a drive, like C:\\Users\\Storm\\Documents, or start with ~ for his user folder."; return false; }
            if (g.IndexOf(':', 2) >= 0) { why = "A colon after the drive (a file stream) is not allowed."; return false; }
            foreach (string s in g.Substring(3).Split('\\')) if (s == "..") { why = "Leave out '..': give the full path."; return false; }
            try { full = Path.GetFullPath(g); } catch (Exception) { full = ""; why = "That is not a path Windows understands."; return false; }
            if (full.Length < 3 || full[1] != ':' || full[2] != '\\') { full = ""; why = "That is not a plain drive path."; return false; }
            if (full.Length > 3) full = full.TrimEnd('\\');
            foreach (string s in full.Substring(3).Split(new[] { '\\' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (s.EndsWith(".") || s.EndsWith(" ")) { full = ""; why = "A name cannot end with a dot or a space."; return false; }
                string stem = s.ToLowerInvariant(); int dot = stem.IndexOf('.'); if (dot >= 0) stem = stem.Substring(0, dot);
                if (Array.IndexOf(Reserved, stem.TrimEnd(' ')) >= 0) { full = ""; why = "That name is a Windows device name, not a file."; return false; }
            }
            return true;
        }

        static string[] Segs(string full) { return full.Length <= 3 ? new string[0] : full.Substring(3).ToLowerInvariant().Split(new[] { '\\' }, StringSplitOptions.RemoveEmptyEntries); }

        static bool HasSeq(string[] seg, string[] want)
        {
            for (int i = 0; i + want.Length <= seg.Length; i++)
            {
                bool ok = true;
                for (int j = 0; j < want.Length && ok; j++) ok = seg[i + j] == want[j];
                if (ok) return true;
            }
            return false;
        }

        public static bool Under(string full, string root)
        {
            if (string.IsNullOrEmpty(root) || string.IsNullOrEmpty(full)) return false;
            string r = root.TrimEnd('\\');
            return full.Equals(r, StringComparison.OrdinalIgnoreCase) || full.StartsWith(r + "\\", StringComparison.OrdinalIgnoreCase);
        }

        // Is this (normalised, absolute) path one the agent may never read, list, search or change, even with a card?
        public bool Denied(string full)
        {
            if (Under(full, WinDir)) return true;
            string[] seg = Segs(full);
            if (seg.Length == 0) return false;
            foreach (string s in seg)
            {
                if (Array.IndexOf(DenyFolders, s) >= 0) return true;
                foreach (string p in DenyFolderStarts) if (s.StartsWith(p, StringComparison.Ordinal)) return true;
            }
            foreach (string[] q in DenySeqs) if (HasSeq(seg, q)) return true;
            foreach (string root in new[] { AppData, LocalAppData })
                if (Under(full, root) && full.Length > root.TrimEnd('\\').Length + 1)
                {
                    string first = full.Substring(root.TrimEnd('\\').Length + 1).Split('\\')[0].ToLowerInvariant();
                    foreach (string p in AppFolderStarts) if (first.StartsWith(p, StringComparison.Ordinal)) return true;
                }
            string last = seg[seg.Length - 1];
            if (Array.IndexOf(DenyNames, last) >= 0) return true;
            foreach (string p in DenyNameStarts) if (last.StartsWith(p, StringComparison.Ordinal)) return true;
            string ext = Path.GetExtension(last);
            if (ext.Length > 0 && Array.IndexOf(DenyExts, ext) >= 0) return true;
            if (ext == ".bin" && !string.IsNullOrEmpty(LocalAppData) && Under(full, Path.Combine(LocalAppData, "Squall"))) return true;   // uno-key.bin and any other .bin of Squall's
            // the Hugging Face login token (the folder itself holds models and is fine to look at)
            if ((last == "token" || last == "stored_tokens") && seg.Any(s => s.IndexOf("huggingface", StringComparison.Ordinal) >= 0)) return true;
            return false;
        }

        // Config that RUNS things, so writing it would be running code through the back door: settings.json hooks and CLAUDE.md in any .claude folder, PowerShell profiles
        // (they run at every PowerShell start, and a write could create one), git config and hooks, shell start files, VS Code tasks. Looking at them is fine.
        static readonly string[] CodeFolders = { ".claude" };
        static readonly string[][] CodeSeqs = { new[] { ".git", "hooks" }, new[] { ".git", "config" }, new[] { ".vscode", "tasks.json" }, new[] { ".vscode", "launch.json" }, new[] { ".vscode", "settings.json" } };
        static readonly string[] CodeNames = { "profile.ps1", ".gitconfig", ".bashrc", ".bash_profile", ".bash_login", ".profile", ".zshrc", ".zprofile", ".zshenv" };

        // Files that can run when opened or started: a folder allowance never covers making or replacing one, so each of those asks ("Allow once" only).
        static readonly string[] RunnableExts = { ".exe", ".dll", ".bat", ".cmd", ".ps1", ".psm1", ".vbs", ".vbe", ".js", ".jse", ".wsf", ".lnk", ".msi", ".scr", ".jar", ".hta", ".reg", ".py" };
        public static bool Runnable(string path)
        {
            string e = Path.GetExtension(path ?? "").ToLowerInvariant();
            return e.Length > 0 && Array.IndexOf(RunnableExts, e) >= 0;
        }

        bool RunsCode(string full)
        {
            string[] seg = Segs(full);
            if (seg.Length == 0) return false;
            foreach (string s in seg) if (Array.IndexOf(CodeFolders, s) >= 0) return true;
            foreach (string[] q in CodeSeqs) if (HasSeq(seg, q)) return true;
            string last = seg[seg.Length - 1];
            return Array.IndexOf(CodeNames, last) >= 0 || last.EndsWith("_profile.ps1", StringComparison.Ordinal);
        }

        // Places the agent may look at but not change: programs, startup items, Squall's own folders (settings that decide what it may do)
        public bool ReadOnlyPlace(string full)
        {
            if (Under(full, ProgramData) || Under(full, SquallDir)) return true;
            foreach (string p in ProgramFiles) if (Under(full, p)) return true;
            if (!string.IsNullOrEmpty(AppData) && Under(full, Path.Combine(AppData, "Squall"))) return true;
            if (!string.IsNullOrEmpty(LocalAppData) && Under(full, Path.Combine(LocalAppData, "Squall"))) return true;
            if (RunsCode(full)) return true;
            return HasSeq(Segs(full), new[] { "start menu", "programs", "startup" });
        }

        // Where a normalised path really leads: the deepest part that exists is resolved (links, junctions and 8.3 short names become the real long path)
        public string RealPath(string full)
        {
            if (FinalPath == null) return full;
            string head = full, tail = "";
            while (head.Length > 3 && !File.Exists(head) && !Directory.Exists(head))
            {
                string name = Path.GetFileName(head);
                string up = Path.GetDirectoryName(head);
                if (up == null || name.Length == 0) return full;
                tail = "\\" + name + tail;
                head = up;
            }
            string r;
            try { r = FinalPath(head); } catch (Exception) { r = head; }
            if (string.IsNullOrEmpty(r)) r = head;
            if (tail.Length == 0) return r;
            return r.TrimEnd('\\') + tail;
        }

        // The whole check for one path the agent gave: well formed, not off limits as written, and not off limits where it really leads.
        public bool Resolve(string given, out string full, out string real, out string why)
        {
            real = "";
            if (!Normalize(given, out full, out why)) return false;
            if (Denied(full)) { why = OffLimits; return false; }
            real = RealPath(full);
            if (real.StartsWith("\\\\")) { why = "That path leads to a network share or a device, which are not allowed."; return false; }
            if (Denied(real)) { why = OffLimits; return false; }
            return true;
        }

        // ---- the real link resolver ----
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern IntPtr CreateFile(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern uint GetFinalPathNameByHandle(IntPtr h, StringBuilder sb, uint len, uint flags);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);

        public static string Win32FinalPath(string path)
        {
            IntPtr h = CreateFile(path, 0, 7, IntPtr.Zero, 3, 0x02000000, IntPtr.Zero);   // no access wanted, share everything, OPEN_EXISTING, FILE_FLAG_BACKUP_SEMANTICS (folders too)
            if (h == IntPtr.Zero || h == new IntPtr(-1)) return path;
            try
            {
                var sb = new StringBuilder(1100);
                uint n = GetFinalPathNameByHandle(h, sb, 1100, 0);
                if (n == 0 || n >= 1100) return path;
                string s = sb.ToString();
                if (s.StartsWith("\\\\?\\UNC\\", StringComparison.OrdinalIgnoreCase)) return "\\\\" + s.Substring(8);
                if (s.StartsWith("\\\\?\\", StringComparison.Ordinal)) s = s.Substring(4);
                return s;
            }
            finally { CloseHandle(h); }
        }
    }

    // The tool itself.
    class UnoFiles
    {
        public const int ReadDefault = 20000, ReadMax = 60000, WriteMax = 200000, ListMax = 200, SearchHits = 100, GrantMinutes = 10, ImageMaxBytes = 8 * 1024 * 1024, TextSearchMaxBytes = 2 * 1024 * 1024;
        public int SearchSeconds = 15;                                         // tests shorten it
        public long CopyMaxBytes = 500L * 1024 * 1024, FreeFloorBytes = 5L * 1024 * 1024 * 1024, DeleteMaxBytes = 1024L * 1024 * 1024;
        public long WriteBinaryMaxBytes = 200L * 1024 * 1024;                  // a file sent as base64 (in pieces with append) stops growing here
        // a copy of a file is kept before it is replaced: never of one over 25 MB, and never once the folder of copies is over 1 GB (the disk is nearly full)
        public long BackupMaxFileBytes = 25L * 1024 * 1024, BackupFolderMaxBytes = 1024L * 1024 * 1024;
        public int CopyMaxItems = 20000;

        public readonly UnoFileGuard Guard;
        readonly IRecycler recycler;
        readonly Func<Dictionary<string, object>, string> ask;                // a card for Storm; blocks; returns allow, folder or deny
        readonly string backupRoot;
        public Func<DateTime> Clock = () => DateTime.Now;                      // local time: backup folder names and the grants' clock
        public Func<string, long> FreeSpace = DefaultFree;
        public IBinState Bin = new WindowsBin();                               // what Windows says about the Recycle Bin of a drive (the tests and the self-test set a fixed answer)
        public Func<List<string>> DriveLines = DefaultDrives;
        readonly Dictionary<string, DateTime> grants = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        readonly object grantLock = new object();
        volatile bool halted;

        static readonly string[] ImageExts = { ".png", ".jpg", ".jpeg", ".gif", ".bmp" };

        public UnoFiles(UnoFileGuard guard, IRecycler recycler, Func<Dictionary<string, object>, string> ask, string backupRoot)
        {
            Guard = guard; this.recycler = recycler; this.ask = ask; this.backupRoot = backupRoot;
        }

        // Storm pressed Stop: nothing more is done with his files until he sends the next message, and any "Allow in this folder" he gave is over
        public void Stop() { halted = true; lock (grantLock) grants.Clear(); }
        public void NewTask() { halted = false; }

        public static bool Changes(string action) { return action == "write" || action == "copy" || action == "move" || action == "mkdir" || action == "delete"; }

        public ToolOutcome Run(string action, Dictionary<string, object> input)
        {
            if (halted) return ToolOutcome.Fail("Storm pressed Stop. Do not use his files again until he asks you to.");
            try
            {
                switch (action)
                {
                    case "list": return List(input);
                    case "read": return Read(input);
                    case "search": return Search(input);
                    case "info": return Info(input);
                    case "write": return Write(input);
                    case "copy": return CopyOrMove(input, false);
                    case "move": return CopyOrMove(input, true);
                    case "mkdir": return Mkdir(input);
                    case "delete": return Delete(input);
                }
                return ToolOutcome.Fail("pc_files action must be list, read, search, info, write, copy, move, mkdir or delete.");
            }
            catch (UnauthorizedAccessException) { return ToolOutcome.Fail("Windows did not let Squall do that (no permission for that place)."); }
            catch (PathTooLongException) { return ToolOutcome.Fail("That path is too long for Windows."); }
            catch (DirectoryNotFoundException) { return ToolOutcome.Fail("That folder is not there."); }
            catch (FileNotFoundException) { return ToolOutcome.Fail("That file is not there."); }
            catch (IOException ex) { return ToolOutcome.Fail("That did not work: " + ex.Message); }
        }

        // ---------- small helpers ----------
        public static string FormatSize(long b)
        {
            if (b < 1024) return b + " B";
            double v = b / 1024.0;
            if (v < 1024) return v.ToString(v < 10 ? "0.0" : "0", System.Globalization.CultureInfo.InvariantCulture) + " KB";
            v /= 1024;
            if (v < 1024) return v.ToString(v < 10 ? "0.0" : "0", System.Globalization.CultureInfo.InvariantCulture) + " MB";
            v /= 1024;
            return v.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " GB";
        }

        // a long path shortened from the middle, so the end (the file name) stays
        public static string ShortPath(string p, int max)
        {
            if (p == null) return "";
            if (p.Length <= max) return p;
            string tail = p.Substring(p.Length - (max - 4));
            // cut at a separator, not in the middle of a name, when that keeps at least half of what fits: "C:\…\Vault\Projects\Squall Uno.md", not "C:\…ects\Squall Uno.md"
            if (tail.Length > 0 && tail[0] != '\\' && tail[0] != '/')
            {
                int cut = tail.IndexOfAny(new[] { '\\', '/' });
                if (cut >= 0 && tail.Length - cut >= (max - 4) / 2) tail = tail.Substring(cut);
            }
            return p.Substring(0, 3) + "…" + tail;
        }

        static ToolOutcome Fail(string text) { return ToolOutcome.Fail(text); }

        static ToolOutcome Ok(string text, string line)
        {
            var o = ToolOutcome.Ok(text);
            o.Line = line;
            return o;
        }

        bool Locate(Dictionary<string, object> input, string key, out string full, out string real, out string why)
        {
            if (!Guard.Resolve(UJ.S(input, key), out full, out real, out why)) return false;
            return true;
        }

        static string Show(string full, string real)
        {
            return string.Equals(full, real, StringComparison.OrdinalIgnoreCase) ? full : full + " (a link to " + real + ")";
        }

        static string Stamp(DateTime t) { return t.ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture); }

        static long SizeOf(FileSystemInfo e) { try { var f = e as FileInfo; return f == null ? 0 : f.Length; } catch (Exception) { return 0; } }

        static byte[] ReadHead(string path, int n)
        {
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                var buf = new byte[(int)Math.Min(n, fs.Length)];
                int got = 0;
                while (got < buf.Length) { int r = fs.Read(buf, got, buf.Length - got); if (r <= 0) break; got += r; }
                if (got < buf.Length) Array.Resize(ref buf, got);
                return buf;
            }
        }

        // Is this the start of a text file, and in which encoding? A byte order mark decides; a zero byte or lots of control bytes mean binary;
        // otherwise UTF-8 if it is valid UTF-8, else Windows-1252.
        public static bool SniffText(byte[] head, out Encoding enc)
        {
            enc = new UTF8Encoding(false);
            if (head.Length >= 3 && head[0] == 0xEF && head[1] == 0xBB && head[2] == 0xBF) return true;
            if (head.Length >= 4 && head[0] == 0xFF && head[1] == 0xFE && head[2] == 0 && head[3] == 0) { enc = Encoding.UTF32; return true; }
            if (head.Length >= 2 && head[0] == 0xFF && head[1] == 0xFE) { enc = Encoding.Unicode; return true; }
            if (head.Length >= 2 && head[0] == 0xFE && head[1] == 0xFF) { enc = Encoding.BigEndianUnicode; return true; }
            int control = 0;
            foreach (byte b in head)
            {
                if (b == 0) return false;
                if (b < 9 || (b > 13 && b < 32)) control++;
            }
            if (head.Length > 0 && control * 20 > head.Length) return false;
            var strict = new UTF8Encoding(false, true);
            for (int cut = 0; cut <= 3 && cut < head.Length; cut++)   // the end of the sample may cut a character in two
            {
                try { strict.GetCharCount(head, 0, head.Length - cut); return true; } catch (Exception) { }
            }
            enc = Encoding.GetEncoding(1252);
            return true;
        }

        // ---------- the places and the drives ----------
        static long DefaultFree(string path)
        {
            try { var d = new DriveInfo(Path.GetPathRoot(path)); return d.IsReady ? d.AvailableFreeSpace : long.MaxValue; } catch (Exception) { return long.MaxValue; }
        }

        static List<string> DefaultDrives()
        {
            var l = new List<string>();
            try
            {
                foreach (DriveInfo d in DriveInfo.GetDrives())
                {
                    if (!d.IsReady || (d.DriveType != DriveType.Fixed && d.DriveType != DriveType.Removable)) continue;
                    l.Add(d.Name + "   " + (d.DriveType == DriveType.Fixed ? "hard drive" : "removable drive") + ", " + FormatSize(d.AvailableFreeSpace) + " free of " + FormatSize(d.TotalSize));
                }
            }
            catch (Exception) { }
            return l;
        }

        // ---------- list ----------
        ToolOutcome List(Dictionary<string, object> input)
        {
            if (UJ.S(input, "path").Trim().Length == 0)
            {
                var sb = new StringBuilder("Storm's places (give one of these paths, or ~ for his user folder):\n");
                foreach (var p in Guard.Places) sb.Append(p.Key.PadRight(10)).Append(' ').Append(p.Value).Append('\n');
                var drives = DriveLines();
                if (drives.Count > 0) { sb.Append("Drives:\n"); foreach (string d in drives) sb.Append(d).Append('\n'); }
                return Ok(sb.ToString(), "Looked at his places");
            }
            string full, real, why;
            if (!Locate(input, "path", out full, out real, out why)) return Fail(why);
            if (File.Exists(real)) return Fail("That is a file, not a folder. Use read to see what is in it, or info.");
            if (!Directory.Exists(real)) return Fail("There is no folder at " + full + ".");
            var dirs = new List<FileSystemInfo>(); var files = new List<FileSystemInfo>();
            int hidden = 0, seenEntries = 0;
            bool tooMany = false;
            foreach (FileSystemInfo e in new DirectoryInfo(real).EnumerateFileSystemInfos())
            {
                if (++seenEntries > 20000) { tooMany = true; break; }          // a folder this big is read no further; search finds a name in it
                if (Guard.Denied(e.FullName) || Guard.Denied(Path.Combine(full, e.Name))) { hidden++; continue; }
                if ((e.Attributes & FileAttributes.Directory) != 0) dirs.Add(e); else files.Add(e);
            }
            Comparison<FileSystemInfo> byName = (a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
            dirs.Sort(byName); files.Sort(byName);
            var o = new StringBuilder();
            o.Append(Show(full, real)).Append("  (").Append(dirs.Count).Append(dirs.Count == 1 ? " folder, " : " folders, ").Append(files.Count).Append(files.Count == 1 ? " file)\n" : " files)\n");
            int shown = 0;
            foreach (FileSystemInfo e in dirs.Concat(files))
            {
                if (shown >= ListMax) break;
                shown++;
                bool isDir = (e.Attributes & FileAttributes.Directory) != 0;
                string tags = ((e.Attributes & FileAttributes.ReparsePoint) != 0 ? "  (link)" : "") + ((e.Attributes & FileAttributes.Hidden) != 0 ? "  (hidden)" : "");
                o.Append(isDir ? "[folder] " : "         ").Append(e.Name);
                if (!isDir) o.Append("   ").Append(FormatSize(SizeOf(e)));
                o.Append("   ").Append(Stamp(e.LastWriteTime)).Append(tags).Append('\n');
            }
            int total = dirs.Count + files.Count;
            if (total > shown) o.Append("… ").Append(total - shown).Append(tooMany ? " or more" : "").Append(" more not shown (use search to find a name).\n");
            if (tooMany) o.Append("This folder has more than 20,000 items; only the first 20,000 were looked at.\n");
            if (hidden > 0) o.Append(hidden).Append(hidden == 1 ? " item is" : " items are").Append(" hidden here because ").Append(hidden == 1 ? "it" : "they").Append(" can hold passwords or keys.\n");
            if (total == 0 && hidden == 0) o.Append("(empty)\n");
            return Ok(o.ToString(), "Looked in " + ShortPath(full, 70) + " (" + total + (total == 1 ? " item)" : " items)"));
        }

        // ---------- info ----------
        ToolOutcome Info(Dictionary<string, object> input)
        {
            string full, real, why;
            if (!Locate(input, "path", out full, out real, out why)) return Fail(why);
            var sb = new StringBuilder(Show(full, real)).Append('\n');
            if (Directory.Exists(real))
            {
                var di = new DirectoryInfo(real);
                int dirs = 0, files = 0, hidden = 0; bool more = false;
                foreach (FileSystemInfo e in di.EnumerateFileSystemInfos())
                {
                    if (dirs + files + hidden >= 5000) { more = true; break; }
                    if (Guard.Denied(e.FullName)) { hidden++; continue; }
                    if ((e.Attributes & FileAttributes.Directory) != 0) dirs++; else files++;
                }
                sb.Append("Folder with ").Append(dirs).Append(" folders and ").Append(files).Append(" files directly inside").Append(more ? " (at least; it has a lot)" : "").Append(".\n");
                if (hidden > 0) sb.Append(hidden).Append(" more are hidden because they can hold passwords or keys.\n");
                sb.Append("Modified ").Append(Stamp(di.LastWriteTime)).Append(", created ").Append(Stamp(di.CreationTime)).Append('\n');
                if (di.Parent == null) sb.Append("Free space on this drive: ").Append(FormatSize(FreeSpace(real))).Append('\n');
            }
            else if (File.Exists(real))
            {
                var fi = new FileInfo(real);
                sb.Append("File, ").Append(FormatSize(fi.Length)).Append(" (").Append(fi.Length.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)).Append(" bytes), type ").Append(fi.Extension.Length > 0 ? fi.Extension : "none").Append('\n');
                sb.Append("Modified ").Append(Stamp(fi.LastWriteTime)).Append(", created ").Append(Stamp(fi.CreationTime));
                var at = new List<string>();
                if ((fi.Attributes & FileAttributes.ReadOnly) != 0) at.Add("read-only");
                if ((fi.Attributes & FileAttributes.Hidden) != 0) at.Add("hidden");
                if ((fi.Attributes & FileAttributes.System) != 0) at.Add("system");
                sb.Append(at.Count > 0 ? ", " + string.Join(", ", at.ToArray()) : "").Append('\n');
            }
            else return Fail("There is nothing at " + full + ".");
            return Ok(sb.ToString(), "Looked at " + ShortPath(full, 70));
        }

        // ---------- read ----------
        ToolOutcome Read(Dictionary<string, object> input)
        {
            string full, real, why;
            if (!Locate(input, "path", out full, out real, out why)) return Fail(why);
            if (Directory.Exists(real)) return Fail("That is a folder. Use list to see what is in it.");
            if (!File.Exists(real)) return Fail("There is no file at " + full + ".");
            var fi = new FileInfo(real);
            string ext = fi.Extension.ToLowerInvariant();
            if (Array.IndexOf(ImageExts, ext) >= 0) return ReadImage(full, fi);
            if (fi.Length == 0) return Ok(Show(full, real) + " is empty.", "Read " + ShortPath(full, 60) + " (empty)");
            Encoding enc;
            if (!SniffText(ReadHead(real, 8192), out enc))
                return Ok("That is a binary file (" + (ext.Length > 0 ? ext : "no extension") + ", " + FormatSize(fi.Length) + "), so there is no text to read. info tells its size and dates.", "Looked at " + ShortPath(full, 60) + " (binary, " + FormatSize(fi.Length) + ")");
            long start = Math.Max(0, UJ.L(input, "start", 0));
            if (start > 100000000L) return Fail("start is beyond what can be skipped to (100 million characters). Use search to find the place.");
            int chars = Math.Max(1, Math.Min(ReadMax, UJ.I(input, "chars", ReadDefault)));
            string text; bool more; int readChars;
            using (var fs = new FileStream(real, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var sr = new StreamReader(fs, enc, true, 8192))
            {
                var buf = new char[8192];
                long left = start;
                while (left > 0) { int n = sr.Read(buf, 0, (int)Math.Min(buf.Length, left)); if (n <= 0) break; left -= n; }
                if (left > 0) return Ok(Show(full, real) + " ends before character " + start + " (it has about " + (start - left) + " characters).", "Read " + ShortPath(full, 60) + " (past the end)");
                var sb = new StringBuilder();
                while (sb.Length < chars) { int n = sr.Read(buf, 0, Math.Min(buf.Length, chars - sb.Length)); if (n <= 0) break; sb.Append(buf, 0, n); }
                text = sb.ToString();
                readChars = text.Length;
                more = sr.Peek() >= 0;
            }
            int removed;
            text = UnoRedact.Redact(text, out removed);
            var o = new StringBuilder();
            o.Append(Show(full, real)).Append("  (").Append(FormatSize(fi.Length)).Append(", characters ").Append(start).Append(" to ").Append(start + readChars).Append(")\n");
            o.Append(text);
            if (more) o.Append("\n[Cut here: there is more. Call read again with start=").Append(start + readChars).Append(" to continue.]");
            if (removed > 0) o.Append("\n[").Append(UnoRedact.Note(removed)).Append(" from this text.]");
            return Ok(o.ToString(), "Read " + ShortPath(full, 60) + " (" + FormatSize(fi.Length) + ")");
        }

        ToolOutcome ReadImage(string full, FileInfo fi)
        {
            if (fi.Length > ImageMaxBytes) return Fail("That picture is " + FormatSize(fi.Length) + ", over the 8 MB limit.");
            try
            {
                using (var fs = new FileStream(fi.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var img = System.Drawing.Image.FromStream(fs, false, false))
                {
                    int w = img.Width, h = img.Height;
                    if ((long)w * h > 60000000L) return Fail("That picture is " + w + "x" + h + " pixels, too many to open safely.");
                    double k = Math.Min(1.0, 1568.0 / Math.Max(w, h));
                    var size = new Size(Math.Max(1, (int)Math.Round(w * k)), Math.Max(1, (int)Math.Round(h * k)));
                    byte[] jpeg;
                    using (var bmp = new Bitmap(size.Width, size.Height, PixelFormat.Format24bppRgb))
                    {
                        using (var g = Graphics.FromImage(bmp))
                        {
                            g.Clear(Color.White);
                            g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.SmoothingMode = SmoothingMode.HighQuality; g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                            g.DrawImage(img, new Rectangle(0, 0, size.Width, size.Height));
                        }
                        jpeg = UnoGuard.JpegBytes(bmp, 88);
                    }
                    var o = ToolOutcome.Ok(full + " is a picture, " + w + "x" + h + " pixels, " + FormatSize(fi.Length) + (k < 1 ? ". It is shown at " + size.Width + "x" + size.Height + "." : "."));
                    o.Image = jpeg; o.Mime = "image/jpeg";
                    o.Line = "Looked at the picture " + ShortPath(full, 60) + " (" + w + "x" + h + ")";
                    return o;
                }
            }
            catch (ArgumentException) { return Fail("That file is not a picture Squall can open."); }
            catch (OutOfMemoryException) { return Fail("That file is not a picture Squall can open."); }
            catch (ExternalException) { return Fail("That file is not a picture Squall can open."); }
        }

        // ---------- search ----------
        static Regex NameRegex(string pattern)
        {
            string p = pattern.Trim();
            if (p.IndexOf('*') < 0 && p.IndexOf('?') < 0) p = "*" + p + "*";
            return new Regex("^" + Regex.Escape(p).Replace("\\*", ".*").Replace("\\?", ".") + "$", RegexOptions.IgnoreCase | RegexOptions.Singleline);
        }

        ToolOutcome Search(Dictionary<string, object> input)
        {
            string full, real, why;
            if (UJ.S(input, "path").Trim().Length == 0) return Fail("search needs path: the folder to search in, like ~\\Documents.");
            if (!Locate(input, "path", out full, out real, out why)) return Fail(why);
            if (!Directory.Exists(real)) return Fail("There is no folder at " + full + ".");
            string name = UJ.S(input, "name").Trim(), needle = UJ.S(input, "query").Trim();
            if (needle.Length == 0) needle = UJ.S(input, "text").Trim();
            if (name.Length == 0 && needle.Length == 0) return Fail("search needs name (a file name pattern like *.txt) or text (words to find inside text files), or both.");
            if (needle.Length > 200) return Fail("The words to find can be 200 characters at most.");
            Regex nameRx = name.Length > 0 ? NameRegex(name) : null;
            var sw = Stopwatch.StartNew();
            var hits = new StringBuilder();
            int n = 0, scanned = 0, removedTotal = 0;
            bool capped = false, timedOut = false, stopped = false;
            var stack = new Stack<string>();
            stack.Push(real);
            while (stack.Count > 0 && !capped && !timedOut && !stopped)
            {
                string dir = stack.Pop();
                try
                {
                foreach (FileSystemInfo e in new DirectoryInfo(dir).EnumerateFileSystemInfos())   // one entry at a time: the time limit works even in a folder of a million files
                {
                    if (halted) { stopped = true; break; }
                    if (sw.Elapsed.TotalSeconds > SearchSeconds) { timedOut = true; break; }
                    if ((e.Attributes & FileAttributes.ReparsePoint) != 0) continue;      // links are not followed
                    if (Guard.Denied(e.FullName)) continue;
                    bool isDir = (e.Attributes & FileAttributes.Directory) != 0;
                    if (isDir) stack.Push(e.FullName);
                    if (nameRx != null && !nameRx.IsMatch(e.Name)) continue;
                    if (needle.Length == 0)
                    {
                        hits.Append(isDir ? "[folder] " : "").Append(DisplayPath(e.FullName, real, full)).Append('\n');
                        if (++n >= SearchHits) capped = true;
                        if (capped) break;
                        continue;
                    }
                    if (isDir) continue;
                    var fi = (FileInfo)e;
                    if (fi.Length == 0 || fi.Length > TextSearchMaxBytes) continue;
                    scanned++;
                    string[] lines;
                    try
                    {
                        byte[] all = File.ReadAllBytes(fi.FullName);
                        Encoding enc;
                        if (!SniffText(all.Length > 8192 ? all.Take(8192).ToArray() : all, out enc)) continue;
                        using (var ms = new MemoryStream(all)) using (var sr = new StreamReader(ms, enc, true)) lines = sr.ReadToEnd().Split('\n');
                    }
                    catch (Exception) { continue; }
                    int perFile = 0;
                    for (int i = 0; i < lines.Length && perFile < 3; i++)
                    {
                        if (lines[i].IndexOf(needle, StringComparison.OrdinalIgnoreCase) < 0) continue;
                        int rm;
                        string snippet = UnoRedact.Redact(UJ.Clip(lines[i].Trim('\r', ' ', '\t'), 160), out rm);
                        removedTotal += rm;
                        hits.Append(DisplayPath(fi.FullName, real, full)).Append(':').Append(i + 1).Append(": ").Append(snippet).Append('\n');
                        perFile++;
                        if (++n >= SearchHits) { capped = true; break; }
                    }
                    if (capped) break;
                }
                }
                catch (Exception) { }   // a folder that cannot be read (no permission, gone meanwhile) is skipped
            }
            var o = new StringBuilder();
            o.Append("Searched ").Append(Show(full, real)).Append(name.Length > 0 ? " for names like " + name : "").Append(needle.Length > 0 ? (name.Length > 0 ? " and" : " for") + " the text \"" + needle + "\"" : "").Append(": ")
                .Append(n == 0 ? "no matches" : n + (n == 1 ? " match" : " matches")).Append(".\n");
            o.Append(hits);
            if (capped) o.Append("[Stopped at ").Append(SearchHits).Append(" matches: narrow the search.]\n");
            if (timedOut) o.Append("[Stopped after ").Append(SearchSeconds).Append(" seconds: search a smaller folder or use a more exact name.]\n");
            if (stopped) o.Append("[Storm pressed Stop.]\n");
            if (needle.Length > 0) o.Append("(Text is looked for in text files under 2 MB; links and places that can hold passwords or keys are skipped.)\n");
            if (removedTotal > 0) o.Append('[').Append(UnoRedact.Note(removedTotal)).Append(" from these lines.]\n");
            return Ok(o.ToString(), "Searched " + ShortPath(full, 50) + " (" + n + (n == 1 ? " match)" : " matches)"));
        }

        // a path found under `real` shown under the path the agent gave
        static string DisplayPath(string found, string real, string full)
        {
            if (UnoFileGuard.Under(found, real) && found.Length > real.TrimEnd('\\').Length) return full.TrimEnd('\\') + found.Substring(real.TrimEnd('\\').Length);
            return found;
        }

        // ---------- the card for anything that changes something ----------
        bool HasGrant(string folder)
        {
            lock (grantLock)
            {
                DateTime until;
                if (!grants.TryGetValue(folder, out until)) return false;
                if (until <= Clock()) { grants.Remove(folder); return false; }
                return true;
            }
        }

        public bool GrantActive(string folder) { return HasGrant(folder); }

        // Asks Storm. folders = the folders the change touches: when every one of them has a running "Allow in this folder" the card is skipped;
        // with no folders (delete) the card offers only Allow once and Deny. runnable = the change makes or replaces a file that can run (a program, a script,
        // a shortcut: UnoFileGuard.Runnable): that one always asks, even inside an allowed folder, and the card offers Allow once only.
        bool Approve(string title, string text, bool runnable, params string[] folders)
        {
            bool offerFolder = folders.Length > 0 && !runnable;
            if (offerFolder && folders.All(f => HasGrant(f))) return true;
            if (runnable) text += "\nThis can run on his PC (a program or a script), so it always asks, even in a folder he allowed.";
            var req = UJ.Obj("kind", "files", "title", title, "text", text, "folder", offerFolder);
            string a = ask == null ? "deny" : ask(req);
            if (a == "folder" && offerFolder)
            {
                lock (grantLock) foreach (string f in folders) grants[f] = Clock().AddMinutes(GrantMinutes);
                return true;
            }
            return a == "allow" || a == "folder";   // a "folder" answer to a card that did not offer it is a plain Allow once: nothing is remembered
        }

        static ToolOutcome Said(string what) { return Fail("Storm said no to " + what + ". Do not try it again; ask him what he wants instead."); }

        // ---------- backups ----------
        // The size of a folder's files, counting stops once it is past `cap` (a missing folder is 0)
        static long FolderBytes(string dir, long cap)
        {
            long total = 0;
            if (!Directory.Exists(dir)) return 0;
            var stack = new Stack<string>();
            stack.Push(dir);
            while (stack.Count > 0 && total <= cap)
            {
                string d = stack.Pop();
                try
                {
                    foreach (FileSystemInfo e in new DirectoryInfo(d).EnumerateFileSystemInfos())
                    {
                        if ((e.Attributes & FileAttributes.Directory) != 0) { if ((e.Attributes & FileAttributes.ReparsePoint) == 0) stack.Push(e.FullName); }
                        else { total += ((FileInfo)e).Length; if (total > cap) return total; }
                    }
                }
                catch (Exception) { }
            }
            return total;
        }

        // Before a file is replaced a copy of it is kept, and that must not fill his disk (C: was 92% full): not for a file over 25 MB, not when the
        // drive that keeps the copies would drop under 5 GB free, not once the folder of copies is over 1 GB. null = fine.
        string BackupProblem(string existing)
        {
            long len = new FileInfo(existing).Length;
            if (len > BackupMaxFileBytes) return "That file is " + FormatSize(len) + ", too big to keep a copy of before it is replaced (" + FormatSize(BackupMaxFileBytes) + " is the most), so it is not replaced from here. Ask Storm to do that himself.";
            if (FreeSpace(backupRoot) - len < FreeFloorBytes) return "There is not enough free space on the drive that keeps the copies of replaced files (it would drop under " + FormatSize(FreeFloorBytes) + "), so nothing is replaced. Ask Storm to free some space first.";
            if (FolderBytes(backupRoot, BackupFolderMaxBytes) > BackupFolderMaxBytes) return "The folder that keeps the copies of replaced files (" + backupRoot + ") is over " + FormatSize(BackupFolderMaxBytes) + ", so nothing is replaced. Ask Storm to look at it first.";
            return null;
        }

        string BackUp(string path)
        {
            string dir = Path.Combine(backupRoot, Clock().ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture));
            Directory.CreateDirectory(dir);
            string name = Path.GetFileName(path), target = Path.Combine(dir, name);
            for (int i = 2; File.Exists(target) || Directory.Exists(target); i++) target = Path.Combine(dir, Path.GetFileNameWithoutExtension(name) + " (" + i + ")" + Path.GetExtension(name));
            File.Copy(path, target, false);
            try { File.AppendAllText(Path.Combine(dir, "where-from.txt"), Path.GetFileName(target) + "  <-  " + path + "\r\n", new UTF8Encoding(false)); } catch (Exception) { }
            return target;
        }

        static Encoding WriteEncoding(string path)
        {
            if (!File.Exists(path)) return new UTF8Encoding(false);
            try
            {
                byte[] head = ReadHead(path, 8192);
                if (head.Length >= 3 && head[0] == 0xEF && head[1] == 0xBB && head[2] == 0xBF) return new UTF8Encoding(true);
                if (head.Length >= 2 && head[0] == 0xFF && head[1] == 0xFE) return new UnicodeEncoding(false, true);
                if (head.Length >= 2 && head[0] == 0xFE && head[1] == 0xFF) return new UnicodeEncoding(true, true);
                Encoding enc;
                if (head.Length > 0 && SniffText(head, out enc)) return enc is UTF8Encoding ? new UTF8Encoding(false) : enc;
            }
            catch (Exception) { }
            return new UTF8Encoding(false);
        }

        // ---------- write ----------
        ToolOutcome Write(Dictionary<string, object> input)
        {
            string full, real, why;
            if (!Locate(input, "path", out full, out real, out why)) return Fail(why);
            if (!input.ContainsKey("text") || input["text"] == null) return Fail("write needs text: what to put in the file.");
            string text = UJ.S(input, "text");
            bool append = UJ.B(input, "append", false);
            if (text.Length > WriteMax) return Fail("Keep one write to " + WriteMax.ToString("N0", System.Globalization.CultureInfo.InvariantCulture) + " characters or less" + (UJ.S(input, "encoding").Trim().ToLowerInvariant() == "base64" ? ": send a big file in pieces, with append true after the first." : "."));
            string encoding = UJ.S(input, "encoding").Trim().ToLowerInvariant();
            if (encoding.Length > 0 && encoding != "text" && encoding != "base64") return Fail("encoding must be text or base64.");
            if (encoding == "base64") return WriteBase64(full, real, text, append);
            if (UnoGuard.SecretLike(text)) return Fail("That text looks like it holds a secret (a key, a card number), so it is not written to a file.");
            if (Guard.ReadOnlyPlace(real) || Guard.ReadOnlyPlace(full)) return Fail(UnoFileGuard.NoChange);
            if (Directory.Exists(real)) return Fail("There is a folder with that name. Give a file name.");
            string folder = Path.GetDirectoryName(real);
            if (folder == null || !Directory.Exists(folder)) return Fail("The folder " + (folder ?? "") + " is not there. Make it first with mkdir.");
            bool exists = File.Exists(real);
            long oldLen = exists ? new FileInfo(real).Length : 0;
            // the new text must not eat the last free space either; a copy of the old file is kept only when it is REPLACED (an append cannot destroy anything),
            // and that is checked before Storm is asked, so he is never asked about something that cannot be done
            if (FreeSpace(real) - Encoding.UTF8.GetByteCount(text) < FreeFloorBytes) return Fail("That would leave less than " + FormatSize(FreeFloorBytes) + " free on " + Path.GetPathRoot(real) + ". Free some space first (ask Storm).");
            if (exists && !append) { string bp = BackupProblem(real); if (bp != null) return Fail(bp); }
            string title = append ? "Add to a file?" : exists ? "Replace a file?" : "Create a file?";
            var card = new StringBuilder(Show(full, real));
            if (exists) card.Append(append ? "\nThe text goes on the end of a " + FormatSize(oldLen) + " file." : "\nThis replaces a " + FormatSize(oldLen) + " file; a copy of the old file is kept.");
            card.Append("\n\n").Append(append ? "Adds " : "New text: ").Append(text.Length.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)).Append(" characters").Append(text.Length > 400 ? ". It starts:\n" : ":\n").Append(UJ.Clip(text, 400));
            if (!Approve(title, card.ToString(), UnoFileGuard.Runnable(real) || UnoFileGuard.Runnable(full), folder)) return Said("writing that file");
            string kept = "";
            if (exists && !append) kept = BackUp(real);
            Encoding enc = WriteEncoding(real);
            if (append && exists) File.AppendAllText(real, text, enc);
            else if (exists)
            {
                string tmp = Path.Combine(folder, "." + Path.GetFileName(real) + ".uno-" + Guid.NewGuid().ToString("N").Substring(0, 6));
                File.WriteAllText(tmp, text, enc);
                File.Replace(tmp, real, null);
            }
            else File.WriteAllText(real, text, enc);
            long newLen = new FileInfo(real).Length;
            return Ok((append && exists ? "Added to " : exists ? "Replaced " : "Wrote ") + Show(full, real) + " (" + FormatSize(newLen) + ")." + (kept.Length > 0 ? " A copy of the old file is in " + kept + "." : ""),
                (append && exists ? "Added to " : "Wrote ") + ShortPath(full, 60) + " (" + FormatSize(newLen) + ")");
        }

        // ---------- write, as bytes (a file Lightning made in its sandbox: a picture, a zip, a program) ----------
        // Storm, 4 Nov 2026, picked "Files straight to your PC": the agent sends the file's bytes as base64 (in pieces with append), and each write asks him like a text write does.
        static string KindOf(string path)
        {
            string e = Path.GetExtension(path ?? "").ToLowerInvariant();
            if (new[] { ".png", ".jpg", ".jpeg", ".gif", ".bmp", ".webp", ".ico", ".svg" }.Contains(e)) return "a picture";
            if (new[] { ".zip", ".7z", ".rar", ".tar", ".gz", ".tgz" }.Contains(e)) return "an archive";
            if (new[] { ".mp3", ".wav", ".ogg", ".flac", ".m4a" }.Contains(e)) return "a sound";
            if (new[] { ".mp4", ".mkv", ".webm", ".mov", ".avi" }.Contains(e)) return "a video";
            if (new[] { ".pdf", ".docx", ".xlsx", ".pptx" }.Contains(e)) return "a document";
            if (UnoFileGuard.Runnable(path)) return "a program or script";
            return "a file";
        }

        ToolOutcome WriteBase64(string full, string real, string b64, bool append)
        {
            byte[] bytes;
            try { bytes = Convert.FromBase64String(new string((b64 ?? "").Where(c => !char.IsWhiteSpace(c)).ToArray())); }
            catch (FormatException) { return Fail("That is not valid base64. In your sandbox run base64 -w0 on the file and send exactly what it prints."); }
            if (Guard.ReadOnlyPlace(real) || Guard.ReadOnlyPlace(full)) return Fail(UnoFileGuard.NoChange);
            if (Directory.Exists(real)) return Fail("There is a folder with that name. Give a file name.");
            string folder = Path.GetDirectoryName(real);
            if (folder == null || !Directory.Exists(folder)) return Fail("The folder " + (folder ?? "") + " is not there. Make it first with mkdir.");
            bool exists = File.Exists(real);
            long oldLen = exists ? new FileInfo(real).Length : 0;
            long after = (append && exists ? oldLen : 0) + bytes.Length;
            if (after > WriteBinaryMaxBytes) return Fail("That would make the file " + FormatSize(after) + "; " + FormatSize(WriteBinaryMaxBytes) + " is the most that is sent this way. Ask Storm how he wants it.");
            Encoding enc = null;
            byte[] head = bytes.Length > 8192 ? bytes.Take(8192).ToArray() : bytes;
            bool looksText = bytes.Length > 0 && SniffText(head, out enc) && enc != null;
            if (looksText && UnoGuard.SecretLike(enc.GetString(bytes))) return Fail("That file looks like it holds a secret (a key, a card number), so it is not written.");
            if (FreeSpace(real) - bytes.Length < FreeFloorBytes) return Fail("That would leave less than " + FormatSize(FreeFloorBytes) + " free on " + Path.GetPathRoot(real) + ". Free some space first (ask Storm).");
            if (exists && !append) { string bp = BackupProblem(real); if (bp != null) return Fail(bp); }
            string title = append ? "Add to a file?" : exists ? "Replace a file?" : "Create a file?";
            var card = new StringBuilder(Show(full, real));
            if (exists) card.Append(append ? "\nThe bytes go on the end of a " + FormatSize(oldLen) + " file." : "\nThis replaces a " + FormatSize(oldLen) + " file; a copy of the old file is kept.");
            card.Append("\n\n").Append(append ? "Adds " : "New file: ").Append(FormatSize(bytes.Length)).Append(" from Lightning's sandbox");
            if (looksText) { string t = enc.GetString(head); card.Append(", text").Append(t.Length > 400 ? ". It starts:\n" : ":\n").Append(UJ.Clip(t, 400)); }
            else card.Append(" (" + KindOf(real) + ").");
            if (!Approve(title, card.ToString(), UnoFileGuard.Runnable(real) || UnoFileGuard.Runnable(full), folder)) return Said("writing that file");
            string kept = "";
            if (exists && !append) kept = BackUp(real);
            if (append && exists) { using (var fs = new FileStream(real, FileMode.Append, FileAccess.Write, FileShare.Read)) fs.Write(bytes, 0, bytes.Length); }
            else if (exists)
            {
                string tmp = Path.Combine(folder, "." + Path.GetFileName(real) + ".uno-" + Guid.NewGuid().ToString("N").Substring(0, 6));
                File.WriteAllBytes(tmp, bytes);
                File.Replace(tmp, real, null);
            }
            else File.WriteAllBytes(real, bytes);
            long newLen = new FileInfo(real).Length;
            return Ok((append && exists ? "Added to " : exists ? "Replaced " : "Wrote ") + Show(full, real) + " (" + FormatSize(newLen) + ")." + (kept.Length > 0 ? " A copy of the old file is in " + kept + "." : ""),
                (append && exists ? "Added to " : "Wrote ") + ShortPath(full, 60) + " (" + FormatSize(newLen) + ")");
        }

        // ---------- mkdir ----------
        ToolOutcome Mkdir(Dictionary<string, object> input)
        {
            string full, real, why;
            if (!Locate(input, "path", out full, out real, out why)) return Fail(why);
            if (Guard.ReadOnlyPlace(real) || Guard.ReadOnlyPlace(full)) return Fail(UnoFileGuard.NoChange);
            if (Directory.Exists(real)) return Ok(Show(full, real) + " is already there.", "Folder already there: " + ShortPath(full, 60));
            if (File.Exists(real)) return Fail("There is a file with that name.");
            string parent = Path.GetDirectoryName(real);
            if (parent == null || !Directory.Exists(parent)) return Fail("The folder " + (parent ?? "") + " is not there. Make that one first (one folder at a time).");
            if (!Approve("Make a folder?", Show(full, real), false, parent)) return Said("making that folder");
            Directory.CreateDirectory(real);
            return Ok("Made the folder " + Show(full, real) + ".", "Made the folder " + ShortPath(full, 60));
        }

        // ---------- sizes of a folder tree ----------
        // items and bytes in a tree; links are not followed (they count as one item); stops counting past the caps
        // runnable: the tree holds a file that can run (a program, a script, a shortcut: UnoFileGuard.Runnable)
        void Scan(string dir, int itemCap, long byteCap, bool skipDenied, out int items, out long bytes, out int skipped, out bool over, out bool runnable)
        {
            items = 0; bytes = 0; skipped = 0; over = false; runnable = false;
            var stack = new Stack<string>();
            stack.Push(dir);
            while (stack.Count > 0)
            {
                string d = stack.Pop();
                IEnumerable<FileSystemInfo> entries;
                try { entries = new DirectoryInfo(d).EnumerateFileSystemInfos().ToList(); } catch (Exception) { skipped++; continue; }
                foreach (FileSystemInfo e in entries)
                {
                    if (halted) { over = true; return; }
                    if (skipDenied && Guard.Denied(e.FullName)) { skipped++; continue; }
                    items++;
                    if ((e.Attributes & FileAttributes.ReparsePoint) != 0) { if (skipDenied) skipped++; continue; }
                    if ((e.Attributes & FileAttributes.Directory) != 0) stack.Push(e.FullName);
                    else { bytes += ((FileInfo)e).Length; if (UnoFileGuard.Runnable(e.Name)) runnable = true; }
                    if (items > itemCap || bytes > byteCap) { over = true; return; }
                }
            }
        }

        void CopyTree(string src, string dst, ref int copied, ref int skipped)
        {
            Directory.CreateDirectory(dst);
            foreach (FileSystemInfo e in new DirectoryInfo(src).EnumerateFileSystemInfos().ToList())
            {
                if (halted) throw new IOException("Storm pressed Stop.");
                if ((e.Attributes & FileAttributes.ReparsePoint) != 0 || Guard.Denied(e.FullName)) { skipped++; continue; }
                string to = Path.Combine(dst, e.Name);
                if ((e.Attributes & FileAttributes.Directory) != 0) CopyTree(e.FullName, to, ref copied, ref skipped);
                else { File.Copy(e.FullName, to, false); copied++; }
            }
        }

        // ---------- copy and move ----------
        ToolOutcome CopyOrMove(Dictionary<string, object> input, bool move)
        {
            string verb = move ? "move" : "copy";
            string full, real, why, toFull, toReal;
            if (!Locate(input, "path", out full, out real, out why)) return Fail(why);
            if (UJ.S(input, "to").Trim().Length == 0) return Fail(verb + " needs to: the full path the item should get.");
            if (!Locate(input, "to", out toFull, out toReal, out why)) return Fail(why);
            bool replace = UJ.B(input, "replace", false);
            bool srcDir = Directory.Exists(real), srcFile = File.Exists(real);
            if (!srcDir && !srcFile) return Fail("There is nothing at " + full + ".");
            if (Guard.ReadOnlyPlace(toReal) || Guard.ReadOnlyPlace(toFull) || (move && (Guard.ReadOnlyPlace(real) || Guard.ReadOnlyPlace(full)))) return Fail(UnoFileGuard.NoChange);
            if (move && IsLink(full, real)) return Fail(LinkNotChanged);
            if (string.Equals(real, toReal, StringComparison.OrdinalIgnoreCase)) return Fail("The new path is the same as the old one.");
            if (srcDir && UnoFileGuard.Under(toReal, real)) return Fail("A folder cannot go into itself.");
            string toParent = Path.GetDirectoryName(toReal);
            if (toParent == null || !Directory.Exists(toParent)) return Fail("The folder " + (toParent ?? "") + " is not there. Make it first with mkdir.");
            bool destFile = File.Exists(toReal), destDir = Directory.Exists(toReal);
            if (destDir) return Fail("There is already a folder at " + toFull + ". Give the full new path, including the new name.");
            if (destFile && !replace) return Fail("There is already a file at " + toFull + ". Pick another name, or pass replace: true if Storm should be asked about replacing it.");
            if (destFile && srcDir) return Fail("A folder cannot replace a file.");
            bool sameVolume = string.Equals(Path.GetPathRoot(real), Path.GetPathRoot(toReal), StringComparison.OrdinalIgnoreCase);
            if (move && srcDir && !sameVolume) return Fail("A folder cannot be moved to another drive. Copy it instead.");
            int items = 1, skipped = 0; long bytes = 0; bool over = false, runnable = UnoFileGuard.Runnable(toReal) || UnoFileGuard.Runnable(toFull);
            bool bigCopy = !move || !sameVolume;      // a copy, or a move to another drive (which copies): limited in size and by the free space
            if (srcFile) bytes = new FileInfo(real).Length;
            else
            {
                bool inside;
                if (bigCopy) Scan(real, CopyMaxItems, CopyMaxBytes, true, out items, out bytes, out skipped, out over, out inside);
                else Scan(real, 200000, long.MaxValue, false, out items, out bytes, out skipped, out over, out inside);   // a move on the same drive is quick; only counted, for the card
                if (inside) runnable = true;           // a folder with programs or scripts in it: they appear in the new place, so no folder allowance covers it
            }
            if (bigCopy)
            {
                if (over || bytes > CopyMaxBytes) return Fail("That is more than " + FormatSize(CopyMaxBytes) + " or " + CopyMaxItems.ToString("N0", System.Globalization.CultureInfo.InvariantCulture) + " items, too much for one " + verb + ". Ask Storm to do it himself.");
                long free = FreeSpace(toReal);
                if (free - bytes < FreeFloorBytes) return Fail("That would leave less than " + FormatSize(FreeFloorBytes) + " free on " + Path.GetPathRoot(toReal) + ". Free some space first (ask Storm).");
            }
            if (destFile) { string bp = BackupProblem(toReal); if (bp != null) return Fail(bp); }   // the file that is replaced is copied first: checked before Storm is asked
            string itemsText = (over && !bigCopy ? "more than " : "") + items.ToString("N0", System.Globalization.CultureInfo.InvariantCulture) + (items == 1 ? " item" : " items");
            var card = new StringBuilder();
            card.Append(Show(full, real)).Append("\nto ").Append(Show(toFull, toReal));
            card.Append(srcDir ? "\nA folder with " + itemsText + (over && !bigCopy ? "" : " (" + FormatSize(bytes) + ")") + ", everything in it." : "\nA file of " + FormatSize(bytes) + ".");
            if (skipped > 0) card.Append(" ").Append(skipped).Append(" items that can hold passwords or keys, or links, are left out.");
            if (destFile) card.Append("\nIt replaces an existing file of ").Append(FormatSize(new FileInfo(toReal).Length)).Append("; a copy of that file is kept.");
            var folders = new List<string> { toParent };
            if (move) folders.Add(Path.GetDirectoryName(real) ?? Path.GetPathRoot(real));
            if (!Approve(move ? "Move " + (srcDir ? "a folder" : "a file") + "?" : "Copy " + (srcDir ? "a folder" : "a file") + "?", card.ToString(), runnable, folders.ToArray())) return Said(move ? "moving that" : "copying that");
            string kept = "";
            if (destFile) kept = BackUp(toReal);
            if (move)
            {
                if (destFile) File.Delete(toReal);
                if (srcDir) Directory.Move(real, toReal); else File.Move(real, toReal);
                return Ok("Moved " + Show(full, real) + " to " + Show(toFull, toReal) + "." + (kept.Length > 0 ? " A copy of the file it replaced is in " + kept + "." : ""), "Moved " + ShortPath(full, 40) + " to " + ShortPath(toFull, 40));
            }
            int copied = 0, left = 0;
            if (srcDir)
            {
                try { CopyTree(real, toReal, ref copied, ref left); }
                catch (IOException ex) { return Fail("The copy stopped half way: " + ex.Message + " What was copied so far is in " + toFull + "."); }
            }
            else { File.Copy(real, toReal, destFile); copied = 1; }
            return Ok("Copied " + Show(full, real) + " to " + Show(toFull, toReal) + " (" + copied + (copied == 1 ? " file" : " files") + (left > 0 ? ", " + left + " items left out" : "") + ")." + (kept.Length > 0 ? " A copy of the file it replaced is in " + kept + "." : ""),
                "Copied " + ShortPath(full, 40) + " to " + ShortPath(toFull, 40));
        }

        // a path that is itself a link (a junction or a symbolic link): what it points to is somewhere else, so it is never deleted or moved from here.
        // (A reparse point that leads nowhere else, like a OneDrive placeholder, is an ordinary file here.)
        static bool IsLink(string full, string real)
        {
            if (string.Equals(full, real, StringComparison.OrdinalIgnoreCase)) return false;
            try { return (File.GetAttributes(full) & FileAttributes.ReparsePoint) != 0; } catch (Exception) { return false; }
        }

        // Would a delete of this many bytes really go to the bin and stay there? A refusal in words for the agent, or null when it fits. The item is counted with a margin
        // (5% and 1 MB: what the bin counts is not exactly what the folder adds up to).
        public static string BinProblem(BinInfo i, long bytes, string root)
        {
            const string AskHim = " Ask Storm to delete it himself.";
            if (i == null || !i.Readable) return "Cannot tell what the Recycle Bin of " + root + " would do with it (its settings could not be read from Windows), so nothing is deleted from here: it might be erased for good." + AskHim;
            if (i.Off) return "The Recycle Bin is switched off for " + root + " (Windows erases things there for good, with no way back), so nothing is deleted from here." + AskHim;
            if (bytes > i.MaxBytes) return "That (" + FormatSize(bytes) + ") is bigger than the limit of the Recycle Bin of " + root + " (" + FormatSize(i.MaxBytes) + "), so Windows would erase it for good." + AskHim;
            long room = i.MaxBytes - i.UsedBytes, need = bytes + bytes / 20 + 1024 * 1024;
            if (need > room) return "The Recycle Bin of " + root + " has only " + FormatSize(Math.Max(0, room)) + " of room left (its limit is " + FormatSize(i.MaxBytes) + " and " + FormatSize(i.UsedBytes) + " is in it), so Windows would erase older things for good to make room for this." + AskHim + " (Emptying the bin is his to do.)";
            return null;
        }

        const string LinkNotChanged = "That is a link to somewhere else, and links are not deleted or moved from here (it would act on the place it points to). Ask Storm to do it himself.";

        // ---------- delete (Recycle Bin only) ----------
        ToolOutcome Delete(Dictionary<string, object> input)
        {
            string full, real, why;
            if (!Locate(input, "path", out full, out real, out why)) return Fail(why);
            bool isDir = Directory.Exists(real), isFile = File.Exists(real);
            if (!isDir && !isFile) return Fail("There is nothing at " + full + ".");
            if (Guard.ReadOnlyPlace(real) || Guard.ReadOnlyPlace(full)) return Fail(UnoFileGuard.NoChange);
            if (IsLink(full, real)) return Fail(LinkNotChanged);
            string root = Path.GetPathRoot(real);
            if (string.Equals(real.TrimEnd('\\'), root.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) return Fail("A whole drive is never deleted.");
            var keep = new List<string> { Guard.Profile, Guard.AppData, Guard.LocalAppData, Guard.ProgramData, Path.GetDirectoryName(Guard.Profile.TrimEnd('\\')) ?? "" };
            foreach (var p in Guard.Places) keep.Add(p.Value);
            foreach (string k in keep)
                if (k.Length > 0 && (string.Equals(real.TrimEnd('\\'), k.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase) || string.Equals(full.TrimEnd('\\'), k.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)))
                    return Fail("That folder (" + k + ") is one of his main folders and is never deleted as a whole. Delete things inside it instead.");
            DriveInfo drive = null;
            try { drive = new DriveInfo(root); } catch (Exception) { }
            if (drive != null && drive.DriveType != DriveType.Fixed) return Fail("Only items on a hard drive go to the Recycle Bin; this drive has none. Ask Storm to delete it himself.");
            int items = 1, skipped = 0; long bytes = 0; bool over = false, inside;
            if (isFile) bytes = new FileInfo(real).Length;
            else Scan(real, 100000, DeleteMaxBytes + 1, false, out items, out bytes, out skipped, out over, out inside);
            if (over || bytes > DeleteMaxBytes) return Fail("That is bigger than " + FormatSize(DeleteMaxBytes) + " or has more than 100,000 items: too big to send to the Recycle Bin safely. Ask Storm to delete it himself.");
            // His rule: never a hard delete. Windows ERASES instead of recycling (no question asked) when the bin is switched off for that drive, when the item is bigger than
            // the bin's limit, and when the bin has too little room left (it purges the oldest recycled things for good to make room). All of that is looked up, and
            // refused, before Storm is even asked; so is a bin whose settings cannot be read.
            string binProblem = BinProblem(Bin.Of(root), bytes, root);
            if (binProblem != null) return Fail(binProblem);
            var card = new StringBuilder(Show(full, real));
            card.Append(isDir ? "\nA folder with " + items.ToString("N0", System.Globalization.CultureInfo.InvariantCulture) + (items == 1 ? " item" : " items") + " (" + FormatSize(bytes) + "), everything in it." : "\nA file of " + FormatSize(bytes) + ".");
            card.Append("\nIt goes to the Recycle Bin, so you can still get it back.");
            if (!Approve(isDir ? "Move a folder to the Recycle Bin?" : "Move a file to the Recycle Bin?", card.ToString(), false)) return Said("deleting that");
            string err = recycler == null ? "There is no Recycle Bin here." : recycler.Recycle(real);
            if (err != null) return Fail(err);
            if (File.Exists(real) || Directory.Exists(real)) return Fail("Windows did not remove it, so nothing was deleted.");
            return Ok("Moved " + Show(full, real) + " to the Recycle Bin" + (isDir ? " (" + items.ToString("N0", System.Globalization.CultureInfo.InvariantCulture) + (items == 1 ? " item)" : " items)") : "") + ". Storm can restore it from there.",
                "Deleted " + ShortPath(full, 60) + " (to the Recycle Bin)");
        }
    }
}
