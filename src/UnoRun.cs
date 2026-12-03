// Squall Uno: pc_run, one command on Storm's PC.
// Storm, 4 Nov 2026, picked "Running commands on your PC" on the card "Which of Lightning's limits should I fix?"; the card said "The biggest change. I would build it only
// with a yes on every command." So EVERY command asks him first on a card (Run once / Deny) that shows the exact command and the folder, and nothing is remembered between
// commands. Some commands are refused before any card, because one wrong "yes" there costs too much or goes round another of Squall's rules: security software and services,
// the registry, disks and boot, shutting down, accounts, the firewall and other settings, start-up items and scheduled tasks, running as administrator, deleting (pc_files
// puts things in the Recycle Bin instead), closing his programs, hidden or encoded code, the places pc_files never opens, Squall itself, and anything that looks like a secret.
// The command runs hidden (no window, no input) in Windows PowerShell, in the folder Lightning names; it is stopped at its time limit or when Storm presses Stop; the output (the
// last OutputKeep characters, secrets cut out) and the exit code go back to Lightning. Plain code: the tests run it with a fake "ask" in a temp folder. C# 5 only.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Squall
{
    class UnoRun
    {
        public const int TimeoutDefault = 60, TimeoutMax = 600, CommandMax = 4000, OutputKeep = 20000, CardCommandChars = 1500;
        public int TimeoutMin = 5;                                                     // the tests shorten it
        public string Shell = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell\\v1.0\\powershell.exe");
        // the command goes into a .ps1 here and runs with -File (an -EncodedCommand line is what security software treats as malware: the first unit run of this tool was frozen
        // and killed by the PC's protection, 4 Nov 2026 21:12); the file is deleted when the command ends. The engine puts it under Squall's own local folder.
        public string ScriptDir = Path.Combine(Path.GetTempPath(), "squall-uno-commands");
        public Action<string> Log = s => { };

        readonly UnoFileGuard guard;
        readonly Func<Dictionary<string, object>, string> ask;                        // a card for Storm; blocks; returns allow or deny
        readonly object gate = new object();
        Process running;                                                               // the command running now
        bool busy;                                                                     // one command at a time (from the card to the end of the run)
        volatile bool halted;

        public UnoRun(UnoFileGuard guard, Func<Dictionary<string, object>, string> ask) { this.guard = guard; this.ask = ask; }

        // Storm pressed Stop: a running command is stopped, and no command runs again until he sends his next message
        public void Stop()
        {
            halted = true;
            Process p;
            lock (gate) p = running;
            if (p != null) KillTree(p);
        }
        public void NewTask() { halted = false; }
        public bool Busy { get { lock (gate) return busy; } }

        // ---------- what is never run ----------
        const RegexOptions RO = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
        static Regex R(string p) { return new Regex(p, RO); }
        // a short command word (rm, del, kill ...) only counts where a command starts: the start, after ; | & ( { or a new line, or after a space
        const string At = @"(?:^|[;|&({\r\n\s])";
        const string End = @"(?=[\s;|&)}]|$)";

        static readonly KeyValuePair<Regex, string>[] Refused =
        {
            new KeyValuePair<Regex, string>(R(@"\b(?:Set|Add|Remove)-MpPreference\b|\bMpCmdRun\b|\bWinDefend\b|\bnorton\b|windows\s+defender|\bSecurityHealth|\b(?:Stop|Set|Remove|New|Suspend|Restart|Start)-Service\b|\bsc(?:\.exe)?\s+(?:stop|start|config|delete|create|pause|failure)\b|\bnet(?:\.exe)?\s+(?:stop|start)\b"),
                "Lightning never touches security software or Windows services. Ask Storm to do that himself."),
            new KeyValuePair<Regex, string>(R(@"\breg(?:\.exe)?\s+(?:add|delete|import|load|unload|restore|copy|save)\b|\bregedit|\b(?:Set|New|Remove|Rename|Clear|Copy|Move)-ItemProperty\b|\b(?:Set|New|Remove|Rename|Clear|Copy|Move)-Item\b[^\r\n;|]*(?:\bHK(?:LM|CU|CR|U|CC):|Registry::|\bHKEY_)"),
                "Lightning does not change the Windows registry. Ask Storm to do that himself."),
            new KeyValuePair<Regex, string>(R(@"\b(?:bcdedit|bcdboot|diskpart|vssadmin|wbadmin|Format-Volume|Clear-Disk|Initialize-Disk|Set-Disk|Remove-Partition|New-Partition|Resize-Partition|Repair-Volume|Optimize-Volume|defrag|chkdsk)\b|\bcipher(?:\.exe)?\s+/w|\bformat(?:\.com)?\s+[a-z]:|\bsfc(?:\.exe)?\s+/|\bdism(?:\.exe)?\s+/"),
                "Lightning never touches disks, partitions, boot or system repair. Ask Storm to do that himself."),
            new KeyValuePair<Regex, string>(R(@"\b(?:shutdown(?:\.exe)?|logoff|Restart-Computer|Stop-Computer|Suspend-Computer)\b|rundll32[^\r\n]*(?:LockWorkStation|SetSuspendState)"),
                "Lightning never shuts down, restarts, locks or logs off his PC."),
            new KeyValuePair<Regex, string>(R(@"\bnet(?:\.exe)?\s+(?:user|localgroup|accounts|share)\b|\b(?:New|Set|Remove|Enable|Disable|Rename)-Local(?:User|Group)\b|\bAdd-LocalGroupMember\b|\bnetsh\b|\b(?:New|Set|Remove|Enable|Disable)-NetFirewall|\bSet-ExecutionPolicy\b|\bgpedit|\bsecpol|\bgpupdate\b|\bpowercfg\b|\bw32tm\b|\bSet-(?:Date|TimeZone|Culture|WinSystemLocale|WinUserLanguageList|NetIPAddress|DnsClientServerAddress|NetAdapter\w*|MpPreference)\b|\b(?:Disable|Enable)-NetAdapter\b|\bsetx\b|\[(?:System\.)?Environment\]::SetEnvironmentVariable"),
                "That changes his PC's settings (accounts, the firewall, policies, power, network, time, environment variables): those are his. Ask Storm to do that himself."),
            new KeyValuePair<Regex, string>(R(@"\bschtasks\b|\b(?:Register|Set|Enable|Disable|Unregister)-ScheduledTask\b|Start Menu\\Programs\\Startup|\bshell:(?:common\s*)?startup\b|CurrentVersion\\Run(?:Once)?\b|\bNew-Service\b"),
                "Lightning never adds start-up items, scheduled tasks or services."),
            new KeyValuePair<Regex, string>(R(@"-Verb\s+['""]?RunAs\b|\brunas(?:\.exe)?\b|\bgsudo\b|" + At + @"sudo" + End),
                "Lightning never runs anything as administrator."),
            new KeyValuePair<Regex, string>(R(@"\b(?:Remove-Item|Clear-Content|Clear-RecycleBin)\b|" + At + @"(?:rm|rmdir|rd|del|erase|ri)" + End + @"|\[(?:System\.)?IO\.(?:File|Directory)\]::Delete|\.Delete\s*\("),
                "Deleting from a command skips the Recycle Bin, so it is not done here. Use pc_files delete (it goes to the Recycle Bin), or ask Storm."),
            new KeyValuePair<Regex, string>(R(@"\b(?:Stop-Process|taskkill|tskill)\b|\bwmic\b[^\r\n]*\bdelete\b|" + At + @"(?:kill|spps)" + End + @"|\.Kill\s*\("),
                "Lightning never closes or kills his programs. Ask Storm to close it himself."),
            new KeyValuePair<Regex, string>(R(@"\b(?:powershell|pwsh)(?:\.exe)?\b[^\r\n]*\s-(?:e|ec|en|enc|enco|encod|encode|encoded|encodedc\w*)\b|FromBase64String|\bInvoke-Expression\b|" + At + @"iex(?=[\s(]|$)|\bDownloadString\b|\bDownloadFile\b|\bAdd-Type\b|\bInvoke-Command\b|\bNew-PSSession\b|\bEnter-PSSession\b"),
                "Hidden, encoded, downloaded or remote code is not run: write the whole command out so Storm can read exactly what runs on the card."),
            new KeyValuePair<Regex, string>(R(@"\.ssh\b|\bid_(?:rsa|ed25519|ecdsa|dsa)\b|Login Data|Local State|logins\.json|key4\.db|cookies\.sqlite|\bCookies\b|wallet\.dat|\\Microsoft\\(?:Credentials|Protect|Crypto|Vault)\b|\b(?:keepass|bitwarden|1password|lastpass|dashlane)|\.kdbx\b|\.pem\b|\.pfx\b|\.p12\b|\.ppk\b|uno-key\.bin|\.git-credentials|\.npmrc\b|\.pypirc\b|\.netrc\b|\.aws\b|\.azure\b|\.gnupg\b|\.kube\b|\bcredentials(?:\.json)?\b|\.env\b|\\User Data\b|\btdata\b|\bcmdkey\b|\bvaultcmd\b|StoredCredential|\bmimikatz|\bConvertFrom-SecureString\b|\bGet-Credential\b"),
                UnoFileGuard.OffLimits + " Commands cannot go there either."),
            new KeyValuePair<Regex, string>(R(@"(?:%APPDATA%|%LOCALAPPDATA%|\$env:(?:APPDATA|LOCALAPPDATA))\\Squall\b|\\\.claude\b|(?:^|[\s'""])\.claude\b|\bSquall\.exe\b"),
                "Commands do not touch Squall itself or the Claude settings that run code. Ask Storm to do that himself."),
        };

        // things the card says out loud, so a "yes" is never given without knowing
        static readonly KeyValuePair<Regex, string>[] Flags =
        {
            new KeyValuePair<Regex, string>(R(@"\b(?:winget|choco|scoop|msiexec|Install-Module|Install-Package|Install-Script|Add-AppxPackage)\b|\b(?:pip3?|npm|pnpm|yarn|cargo|gem|go|bun)\s+(?:install|i|add)\b|\bdotnet\s+(?:tool\s+install|add\s+package)\b|\bsetup\.exe\b|\.msi\b"),
                "It installs software."),
            new KeyValuePair<Regex, string>(R(@"\b(?:Invoke-WebRequest|iwr|Invoke-RestMethod|irm|curl(?:\.exe)?|wget|Start-BitsTransfer|bitsadmin|ssh|scp|sftp|ftp)\b|Net\.WebClient|HttpClient|\bgit\s+(?:clone|pull|fetch|submodule)\b|https?://"),
                "It uses the internet (it may download something)."),
            new KeyValuePair<Regex, string>(R(@"\bgit\s+push\b|\bnpm\s+publish\b|\bgh\s+(?:pr|release|repo|issue|gist)\s+create\b|\bnuget\s+push\b|\bdotnet\s+nuget\s+push\b|\btwine\s+upload\b"),
                "It sends something out (a push or a publish)."),
        };

        // why this command is never run, or null
        public string Refusal(string command)
        {
            foreach (var kv in Refused) if (kv.Key.IsMatch(command)) return kv.Value;
            foreach (string own in new[] { guard.SquallDir, string.IsNullOrEmpty(guard.AppData) ? "" : Path.Combine(guard.AppData, "Squall"), string.IsNullOrEmpty(guard.LocalAppData) ? "" : Path.Combine(guard.LocalAppData, "Squall") })
                if (!string.IsNullOrEmpty(own) && own.Length > 3 && command.IndexOf(own.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase) >= 0)
                    return "Commands do not touch Squall itself or the Claude settings that run code. Ask Storm to do that himself.";
            if (UnoGuard.SecretLike(command)) return "That command holds something that looks like a secret (a key, a card number), so it is not run.";
            return null;
        }

        public static List<string> FlagsOf(string command)
        {
            var l = new List<string>();
            foreach (var kv in Flags) if (kv.Key.IsMatch(command)) l.Add(kv.Value);
            return l;
        }

        // the folder to run in: his user folder when none is given; never an off-limits place or a place pc_files may not change
        bool Folder(string given, out string cwd, out string why)
        {
            cwd = ""; why = "";
            if (string.IsNullOrEmpty((given ?? "").Trim()))
            {
                cwd = guard.Profile;
                if (string.IsNullOrEmpty(cwd) || !Directory.Exists(cwd)) { why = "Give cwd: the folder to run the command in."; return false; }
                return true;
            }
            string full, real;
            if (!guard.Resolve(given, out full, out real, out why)) return false;
            if (!Directory.Exists(real)) { why = File.Exists(real) ? "cwd must be a folder, not a file." : "That folder is not there."; return false; }
            if (guard.ReadOnlyPlace(real) || guard.ReadOnlyPlace(full)) { why = "Commands do not run in that place (programs, start-up items, code settings, Squall itself). Use a folder of his own, like a project folder."; return false; }
            cwd = real;
            return true;
        }

        static ToolOutcome Fail(string text) { return ToolOutcome.Fail(text); }

        static string OneLine(string s, int max) { return UJ.Clip(Regex.Replace(s ?? "", @"\s+", " ").Trim(), max); }

        public ToolOutcome Run(Dictionary<string, object> input)
        {
            if (halted) return Fail("Storm pressed Stop. Do not run commands again until he asks you to.");
            string command = (UJ.S(input, "command") ?? "").Trim();
            if (command.Length == 0) return Fail("pc_run needs command: the PowerShell command to run, written out in full.");
            if (command.Length > CommandMax) return Fail("Keep a command to " + CommandMax.ToString("N0", CultureInfo.InvariantCulture) + " characters or less.");
            string why = Refusal(command);
            if (why != null) return Fail(why);
            string cwd;
            if (!Folder(UJ.S(input, "cwd"), out cwd, out why)) return Fail(why);
            int timeout = UJ.I(input, "timeout", TimeoutDefault);
            if (timeout < TimeoutMin) timeout = TimeoutMin;
            if (timeout > TimeoutMax) timeout = TimeoutMax;
            lock (gate)
            {
                if (busy) return Fail("A command is still running. One command at a time: wait for it to finish.");
                busy = true;
            }
            try
            {
                var card = new StringBuilder();
                card.Append("Folder: ").Append(cwd).Append("\nCommand:\n").Append(command.Length > CardCommandChars ? command.Substring(0, CardCommandChars) + " … (" + command.Length.ToString("N0", CultureInfo.InvariantCulture) + " characters in all)" : command);
                card.Append("\n\nIt runs hidden in Windows PowerShell (no window) and is stopped after ").Append(timeout).Append(" s.");
                foreach (string f in FlagsOf(command)) card.Append("\n").Append(f);
                string a = ask == null ? "deny" : ask(UJ.Obj("kind", "run", "title", "Run a command?", "text", card.ToString()));
                if (a != "allow") return Fail("Storm said no to running that command. Do not run it again or another way round; ask him what he wants instead.");
                if (halted) return Fail("Storm pressed Stop. Do not run commands again until he asks you to.");
                return Execute(command, cwd, timeout);
            }
            finally { lock (gate) { busy = false; running = null; } }
        }

        ToolOutcome Execute(string command, string cwd, int timeout)
        {
            // the command as written, then its exit code: a program's own code, or 1 when the last PowerShell step failed
            string script = "$ProgressPreference = 'SilentlyContinue'\r\n[Console]::OutputEncoding = [System.Text.Encoding]::UTF8\r\n" + command + "\r\n$squallOk = $?\r\nif ($LASTEXITCODE) { exit $LASTEXITCODE }\r\nif (-not $squallOk) { exit 1 }\r\n";
            string file;
            try
            {
                Directory.CreateDirectory(ScriptDir);
                file = Path.Combine(ScriptDir, "run-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + "-" + Guid.NewGuid().ToString("N").Substring(0, 6) + ".ps1");
                File.WriteAllText(file, script, new UTF8Encoding(true));   // with a BOM: Windows PowerShell reads a file without one in the old code page
            }
            catch (Exception ex) { return Fail("The command could not be prepared: " + ex.Message); }
            try { return Execute(command, cwd, timeout, file); }
            finally { try { File.Delete(file); } catch (Exception) { } }
        }

        ToolOutcome Execute(string command, string cwd, int timeout, string file)
        {
            var psi = new ProcessStartInfo(Shell, "-NoProfile -NonInteractive -ExecutionPolicy Bypass -File \"" + file + "\"")
            {
                UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden, WorkingDirectory = cwd,
                RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true,
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
            };
            var buf = new StringBuilder();
            long total = 0;
            object ob = new object();
            DataReceivedEventHandler take = (s, e) =>
            {
                if (e.Data == null) return;
                lock (ob)
                {
                    buf.Append(e.Data).Append('\n');
                    total += e.Data.Length + 1;
                    if (buf.Length > OutputKeep * 2) buf.Remove(0, buf.Length - OutputKeep);
                }
            };
            var p = new Process { StartInfo = psi };
            p.OutputDataReceived += take;
            p.ErrorDataReceived += take;
            var sw = Stopwatch.StartNew();
            try { p.Start(); }
            catch (Exception ex) { return Fail("The command could not start: " + ex.Message); }
            lock (gate) running = p;
            Log("uno pc_run: started in " + cwd + ": " + OneLine(command, 120));
            try { p.StandardInput.Close(); } catch (Exception) { }
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();
            bool ended = p.WaitForExit(timeout * 1000);
            if (!ended) KillTree(p);
            try { p.WaitForExit(5000); } catch (Exception) { }
            sw.Stop();
            string secs = sw.Elapsed.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture);
            string output;
            long seen;
            lock (ob) { output = buf.ToString(); seen = total; }
            bool cut = seen > OutputKeep;
            if (output.Length > OutputKeep) output = output.Substring(output.Length - OutputKeep);
            int removed;
            output = UnoRedact.Redact(output, out removed).TrimEnd('\n', '\r');
            string tail = (output.Length > 0 ? output : "(no output)") + (removed > 0 ? "\n[" + UnoRedact.Note(removed) + " from this output.]" : "");
            string cutNote = cut ? " The output was long: this is its last " + OutputKeep.ToString("N0", CultureInfo.InvariantCulture) + " characters (of " + seen.ToString("N0", CultureInfo.InvariantCulture) + ")." : "";
            if (halted)
            {
                Log("uno pc_run: stopped by Storm after " + secs + " s");
                return Fail("Storm pressed Stop, so the command was stopped after " + secs + " s. Do not run commands again until he asks you to." + cutNote + "\n" + tail);
            }
            if (!ended)
            {
                Log("uno pc_run: timed out after " + timeout + " s");
                return Fail("It was still running after " + timeout + " s, so it was stopped." + cutNote + "\n" + tail);
            }
            int code = 0;
            try { code = p.ExitCode; } catch (Exception) { }
            Log("uno pc_run: exit " + code + " after " + secs + " s");
            var o = ToolOutcome.Ok("Exit code " + code + " after " + secs + " s." + cutNote + "\n" + tail);
            o.Line = "Ran " + OneLine(command, 60) + " (exit " + code + ", " + secs + " s)";
            return o;
        }

        // stops the command and everything it started (only ever the command's own process tree)
        static void KillTree(Process p)
        {
            try
            {
                if (p.HasExited) return;
                var k = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "taskkill.exe"), "/PID " + p.Id + " /T /F")
                { UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden, RedirectStandardOutput = true, RedirectStandardError = true };
                using (var kp = Process.Start(k)) { if (kp != null) kp.WaitForExit(10000); }
            }
            catch (Exception) { }
            try { if (!p.HasExited) p.Kill(); } catch (Exception) { }
        }
    }
}
