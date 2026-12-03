using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace Squall
{
    // Offline voice, open-source engines bundled in voice\ (Storm: "stop using windows stuff"; "Download both and use Vosk first"):
    // Vosk turns speech into text and Whisper writes it down again more carefully. Piper only speaks in the voice self-test (Storm didn't
    // like it reading replies aloud). Nothing goes to the internet.
    class Voice : IDisposable
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool SetDllDirectory(string path);
        [DllImport("libvosk.dll", CallingConvention = CallingConvention.Cdecl)] static extern void vosk_set_log_level(int level);
        [DllImport("libvosk.dll", CallingConvention = CallingConvention.Cdecl)] static extern IntPtr vosk_model_new(byte[] path);
        [DllImport("libvosk.dll", CallingConvention = CallingConvention.Cdecl)] static extern void vosk_model_free(IntPtr model);
        [DllImport("libvosk.dll", CallingConvention = CallingConvention.Cdecl)] static extern IntPtr vosk_recognizer_new(IntPtr model, float rate);
        [DllImport("libvosk.dll", CallingConvention = CallingConvention.Cdecl)] static extern void vosk_recognizer_free(IntPtr rec);
        [DllImport("libvosk.dll", CallingConvention = CallingConvention.Cdecl)] static extern int vosk_recognizer_accept_waveform(IntPtr rec, byte[] data, int length);
        [DllImport("libvosk.dll", CallingConvention = CallingConvention.Cdecl)] static extern IntPtr vosk_recognizer_result(IntPtr rec);
        [DllImport("libvosk.dll", CallingConvention = CallingConvention.Cdecl)] static extern IntPtr vosk_recognizer_partial_result(IntPtr rec);
        [DllImport("libvosk.dll", CallingConvention = CallingConvention.Cdecl)] static extern IntPtr vosk_recognizer_final_result(IntPtr rec);
        [DllImport("libvosk.dll", CallingConvention = CallingConvention.Cdecl)] static extern void vosk_recognizer_set_words(IntPtr rec, int words);

        readonly string root;   // the voice folder, holding vosk\, piper\ and whisper\
        readonly object gate = new object();
        IntPtr model = IntPtr.Zero, rec = IntPtr.Zero;
        MemoryStream utter = new MemoryStream();   // the phrase being heard, kept for Whisper
        byte[] lastUtter;
        int utterRate = 16000;
        WhisperServer server;   // whisper.cpp's server, kept warm for dictation's phrases (WhisperServer.cs)
        public bool LastFromServer;   // the last Whisper take came from the warm server (the self-test checks it)
        public int ServerTakes;       // how many takes the warm server has written down (the self-test checks it)
        public string ServerNote { get { return server == null ? "no server object (StartServer returned early)" : server.Note; } }
        public bool ServerRunning { get { return server != null && server.Running; } }   // Settings → Voice shows it
        MemoryStream session = new MemoryStream();   // everything heard since Start: the last pass goes over all of it when dictation ends

        public Voice(string voiceDir) { root = voiceDir; }

        // the voice folder beside Squall, else the staging copy's (next\voice), else one level up (a build folder)
        public static string Find(string appDir)
        {
            foreach (string c in new[] { Path.Combine(appDir, "voice"), Path.Combine(appDir, "next", "voice"), Path.GetFullPath(Path.Combine(appDir, "..", "voice")) })
                if (Directory.Exists(Path.Combine(c, "vosk"))) return c;
            return null;
        }
        static string FirstDir(string dir, string pattern) { if (!Directory.Exists(dir)) return null; var d = Directory.GetDirectories(dir, pattern); return d.Length > 0 ? d[0] : null; }
        static string FirstFile(string dir, string pattern) { if (!Directory.Exists(dir)) return null; var f = Directory.GetFiles(dir, pattern); return f.Length > 0 ? f[0] : null; }

        // loads the speech model once (a few seconds); later calls return at once
        public void Load()
        {
            lock (gate)
            {
                if (model != IntPtr.Zero) return;
                string lib = FirstDir(Path.Combine(root, "vosk"), "vosk-win64*"), mdl = FirstDir(Path.Combine(root, "vosk"), "vosk-model*");
                if (lib == null || mdl == null) throw new FileNotFoundException("The offline voice engine (Vosk) isn't in " + root + ".");
                SetDllDirectory(lib);
                vosk_set_log_level(-1);
                model = vosk_model_new(Encoding.UTF8.GetBytes(mdl + "\0"));
                if (model == IntPtr.Zero) throw new InvalidOperationException("The Vosk speech model didn't load.");
            }
        }

        public void Start(float rate)
        {
            Load();
            lock (gate)
            {
                if (rec != IntPtr.Zero) vosk_recognizer_free(rec);
                rec = vosk_recognizer_new(model, rate);
                if (rec != IntPtr.Zero) vosk_recognizer_set_words(rec, 1);   // word confidences, so noise can be told apart from speech
                utter.SetLength(0); lastUtter = null; utterRate = (int)rate; session.SetLength(0);
            }
        }

        // feeds 16-bit mono PCM; returns { "final", text } when a phrase has ended, else { "partial", text so far }
        public string[] Feed(byte[] pcm) { return Feed(pcm, pcm); }
        // keep: the audio kept for Whisper and Parakeet. With the noise canceller, Vosk (which cuts the phrases) hears the cleaned audio
        // while the accurate engines get the original: they handle noise well, and the canceller's traces made them worse
        public string[] Feed(byte[] pcm, byte[] keep)
        {
            lock (gate)
            {
                if (rec == IntPtr.Zero) return new[] { "off", "" };
                int done = vosk_recognizer_accept_waveform(rec, pcm, pcm.Length);
                utter.Write(keep, 0, keep.Length);
                session.Write(keep, 0, keep.Length);
                int smax = utterRate * 2 * 120;   // at most the last 2 minutes
                if (session.Length > smax) { byte[] all0 = session.ToArray(); session.SetLength(0); session.Write(all0, all0.Length - smax, smax); }
                int max = utterRate * 2 * 30;   // at most the last 30 s of one phrase
                if (utter.Length > max) { byte[] all = utter.ToArray(); utter.SetLength(0); utter.Write(all, all.Length - max, max); }
                if (done != 0) { lastUtter = utter.ToArray(); utter.SetLength(0); }
                if (done == 0) return new[] { "partial", Field(Utf8(vosk_recognizer_partial_result(rec)), "partial") };
                string json = Utf8(vosk_recognizer_result(rec));
                string heard = Field(json, "text"), conf = MeanConf(json);
                // Vosk is unsure of it: noise (a cough, a chair, the TV) is left out rather than typed into the box or sent
                if (heard.Length > 0 && conf.Length > 0 && double.Parse(conf, CultureInfo.InvariantCulture) < NoiseConf) return new[] { "noise", heard + " (" + conf + ")" };
                return new[] { "final", heard };
            }
        }

        // ends listening; returns whatever was still being heard
        public string Stop()
        {
            lock (gate)
            {
                if (rec == IntPtr.Zero) return "";
                string json = Utf8(vosk_recognizer_final_result(rec));
                string t = Field(json, "text"), conf = MeanConf(json);
                if (t.Length > 0 && conf.Length > 0 && double.Parse(conf, CultureInfo.InvariantCulture) < NoiseConf) t = "";   // the last words were noise
                lastUtter = utter.ToArray(); utter.SetLength(0);
                vosk_recognizer_free(rec); rec = IntPtr.Zero;
                return t;
            }
        }

        // reads text aloud with Piper into a new WAV file in outDir; returns its path
        public string Speak(string text, string outDir)
        {
            string exe = Path.Combine(root, "piper", "piper", "piper.exe"), voice = FirstFile(Path.Combine(root, "piper"), "*.onnx");
            if (!File.Exists(exe) || voice == null) throw new FileNotFoundException("The offline voice (Piper) isn't in " + root + ".");
            Directory.CreateDirectory(outDir);
            foreach (string old in Directory.GetFiles(outDir, "say-*.wav")) { try { if (File.GetCreationTime(old) < DateTime.Now.AddHours(-1)) File.Delete(old); } catch { } }   // Squall's own scratch sound files
            string wav = Path.Combine(outDir, "say-" + DateTime.Now.ToString("HHmmss") + "-" + Guid.NewGuid().ToString("N").Substring(0, 6) + ".wav");
            var psi = new ProcessStartInfo(exe, "--model \"" + voice + "\" --output_file \"" + wav + "\"")
            {
                UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetDirectoryName(exe),
                RedirectStandardInput = true, RedirectStandardError = true, RedirectStandardOutput = true
            };
            using (var p = Process.Start(psi))
            {
                byte[] line = Encoding.UTF8.GetBytes(text.Replace("\r", " ").Replace("\n", " ") + "\n");   // one line is one utterance, in UTF-8
                p.StandardInput.BaseStream.Write(line, 0, line.Length);
                p.StandardInput.Close();
                p.StandardOutput.ReadToEnd(); p.StandardError.ReadToEnd();
                if (!p.WaitForExit(60000)) { try { p.Kill(); } catch { } throw new TimeoutException("Piper took too long."); }
            }
            if (!File.Exists(wav)) throw new InvalidOperationException("Piper didn't make a sound file.");
            return wav;
        }

        // the audio of the phrase that just ended (or that Stop cut off), handed out once
        public byte[] TakeUtterance() { lock (gate) { var b = lastUtter; lastUtter = null; return b; } }
        public int UtteranceRate { get { return utterRate; } }
        public byte[] TakeSession() { lock (gate) { var b = session.ToArray(); session.SetLength(0); return b; } }

        // Whisper (whisper.cpp, bundled in voice\whisper): writes a finished phrase down again, more accurately than Vosk's small model
        string WhisperExe { get { return Path.Combine(root, "whisper", "Release", "whisper-cli.exe"); } }
        string WhisperModel { get { return FirstFile(Path.Combine(root, "whisper"), "ggml-*.bin"); } }
        public bool HasWhisper { get { return File.Exists(WhisperExe) && WhisperModel != null; } }
        // dictation starts the warm server with the team's names; it stops on its own after three quiet minutes, or with Squall
        string WhisperServerExe { get { return Path.Combine(root, "whisper", "Release", "whisper-server.exe"); } }
        public void StartServer(string words)
        {
            if (!HasWhisper || !File.Exists(WhisperServerExe)) return;
            if (Busy != null && Busy()) return;   // a game is running: the server doesn't start (Storm: nothing may slow a game)
            lock (gate) { if (server == null) server = new WhisperServer(WhisperServerExe, WhisperModel) { Busy = Busy }; }
            server.Start(words);
        }
        public Func<bool> Busy;   // set by Squall: true while a game is running
        public string Whisper(byte[] pcm, int rate, string tmpDir, string words = "", string extra = "", int timeoutMs = 30000)
        {
            if (!HasWhisper) throw new FileNotFoundException("Whisper isn't in " + root + ".");
            pcm = TrimSilence(pcm, rate);
            if (pcm == null || rate != 16000 || pcm.Length < rate * 2 * 3 / 10) return "";   // Whisper takes 16 kHz; under 0.3 s there's nothing to write down
            // a phrase for the warm server: about a second, the model already loaded (whisper-cli below loads it every time)
            LastFromServer = false;
            var srv = server;
            string fast = string.IsNullOrEmpty(extra) && srv != null ? srv.Transcribe(pcm, rate, words) : null;
            if (fast != null)
            {
                LastFromServer = true;
                ServerTakes++;
                string quick = Tidy(fast);
                return IsPromptEcho(quick, words) ? "" : quick;
            }
            // the server failed or stopped (not for a game): start it again in the background, so the next phrase is quick again
            // (before, a failure sent every phrase to whisper-cli until the next call or dictation)
            if (srv != null && string.IsNullOrEmpty(extra) && !srv.Running && !(Busy != null && Busy()))
                System.Threading.ThreadPool.QueueUserWorkItem(delegate { try { srv.Start(words); } catch { } });
            Directory.CreateDirectory(tmpDir);
            string wav = Path.Combine(tmpDir, "heard-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".wav");
            WriteWav(wav, pcm, rate);
            try
            {
                int ctx = Math.Min(1500, (int)Math.Ceiling(pcm.Length / 2.0 / rate * 50) + 100);   // Whisper always encodes a 30 s window (1500); sized to the phrase it's 2.6 s faster on a short one
                var psi = new ProcessStartInfo(WhisperExe, "-m \"" + WhisperModel + "\" -f \"" + wav + "\" -l en -nt -np -ac " + ctx + " -t " + Math.Max(2, Math.Min(8, Environment.ProcessorCount / 2)) + (string.IsNullOrWhiteSpace(words) ? "" : " --prompt \"" + words.Replace("\"", "").Replace("\\", "") + "\"") + (string.IsNullOrWhiteSpace(extra) ? "" : " " + extra.Trim()))
                {
                    UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetDirectoryName(WhisperExe),
                    RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8
                };
                using (var p = Process.Start(psi))
                {
                    GentleInGames(p);
                    p.StandardError.ReadToEndAsync();   // drained so Whisper never blocks on a full pipe
                    var read = p.StandardOutput.ReadToEndAsync();
                    if (!p.WaitForExit(timeoutMs)) { try { p.Kill(); } catch { } throw new TimeoutException("Whisper took longer than " + timeoutMs / 1000 + " s."); }
                    string text = Tidy(read.Result);
                    return IsPromptEcho(text, words) ? "" : text;
                }
            }
            finally { try { File.Delete(wav); } catch { } }   // Squall's own scratch file
        }
        // Parakeet TDT 0.6B v3 (NVIDIA, via whisper.cpp's parakeet-cli, bundled in voice\whisper): far more accurate than Whisper base, with punctuation.
        // The model file goes in voice\parakeet\ once Storm OKs the download (Storm: "Please find a better voice dictation model")
        string ParakeetExe { get { return Path.Combine(root, "whisper", "Release", "parakeet-cli.exe"); } }
        string ParakeetModel { get { return FirstFile(Path.Combine(root, "parakeet"), "ggml-parakeet-*.bin"); } }
        public bool HasParakeet { get { return File.Exists(ParakeetExe) && ParakeetModel != null; } }
        // Parakeet kept loaded for voice calls (ParakeetWarm.cs): each phrase in about a second instead of 2.8 to 4.4 s. Measured on the laptop
        // (lab\call-accuracy, 19 Oct): its words beat Whisper base's in every condition, at about the same speed
        ParakeetWarm warm;
        public void StartParakeetWarm(string exe)
        {
            if (!HasParakeet || !File.Exists(Path.Combine(root, "whisper", "Release", "parakeet.dll"))) return;
            if (Busy != null && Busy()) return;   // a game is running: nothing stays loaded (Storm: nothing may slow a game)
            lock (gate) { if (warm == null) warm = new ParakeetWarm(exe, Path.Combine(root, "whisper", "Release"), ParakeetModel, Math.Max(2, Math.Min(8, Environment.ProcessorCount / 2))) { Busy = Busy }; }
            warm.Start();
        }
        public bool ParakeetWarmOn { get { var w = warm; return w != null && w.Running; } }
        public void StopParakeetWarm() { var w = warm; if (w != null) w.Stop(); }   // the call ended: its memory goes back at once
        public string ParakeetNote { get { var w = warm; return w == null ? "not started" : w.Note; } }
        // a run of 1 to 4 words said 3 times or more in a row ("go go go", "a little bit of a little bit of a little bit of"): the engine is stuck on music
        public static bool Loops(string s)
        {
            var w = new List<string>();
            foreach (var x in System.Text.RegularExpressions.Regex.Split((s ?? "").ToLowerInvariant(), "[^a-z0-9']+")) if (x.Length > 0) w.Add(x);
            for (int n = 1; n <= 4; n++)
                for (int i = 0; i + 3 * n <= w.Count; i++)
                {
                    bool same = true;
                    for (int k = 0; k < n && same; k++) same = w[i + k] == w[i + n + k] && w[i + k] == w[i + 2 * n + k];
                    if (same) return true;
                }
            return false;
        }
        // a call's phrase through warm Parakeet, with the team's names capitalized; null when the helper can't take it (Whisper does then).
        // (LoudOnly below isn't used yet: on the call test it helped only with a loud game and voices, and wasn't measured in quieter rooms)
        public string ParakeetQuick(byte[] pcm, int rate, string words, int timeoutMs)
        {
            var w = warm;
            if (w == null || rate != 16000) return null;
            pcm = TrimSilence(pcm, rate);
            if (pcm == null || pcm.Length < rate * 2 * 3 / 10) return "";
            string t = w.Transcribe(pcm, timeoutMs);
            return t == null ? null : NameCase(Tidy(t), words);
        }
        public string Parakeet(byte[] pcm, int rate, string tmpDir)
        {
            if (!HasParakeet) throw new FileNotFoundException("Parakeet isn't in " + root + ".");
            pcm = TrimSilence(pcm, rate);
            if (pcm == null || rate != 16000 || pcm.Length < rate * 2 * 3 / 10) return "";
            Directory.CreateDirectory(tmpDir);
            string wav = Path.Combine(tmpDir, "heard-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".wav");
            WriteWav(wav, pcm, rate);
            try
            {
                var psi = new ProcessStartInfo(ParakeetExe, "-m \"" + ParakeetModel + "\" -f \"" + wav + "\" -np -t " + Math.Max(2, Math.Min(8, Environment.ProcessorCount / 2)))
                {
                    UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetDirectoryName(ParakeetExe),
                    RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8
                };
                using (var p = Process.Start(psi))
                {
                    GentleInGames(p);
                    p.StandardError.ReadToEndAsync();
                    string text = p.StandardOutput.ReadToEnd();
                    if (!p.WaitForExit(30000)) { try { p.Kill(); } catch { } throw new TimeoutException("Parakeet took too long."); }
                    return Tidy(text);
                }
            }
            finally { try { File.Delete(wav); } catch { } }
        }
        // a speech run that starts while a game is running gets below-normal priority, so the game keeps the CPU it needs
        void GentleInGames(Process p)
        {
            try { if (Busy != null && Busy()) p.PriorityClass = ProcessPriorityClass.BelowNormal; } catch { }
        }
        // Parakeet writes names in lower case ("squall"), so the team's names get their capitals back. Names that are everyday words too
        // (chip, fox, laptop, storm, tide, chief) are left alone: "my laptop" isn't the bot
        static readonly HashSet<string> EverydayWords = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "chip", "fox", "laptop", "storm", "tide", "chief" };
        public static string NameCase(string text, string words)
        {
            if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(words)) return text ?? "";
            foreach (string raw in words.Split(new[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string w = raw.Trim();
                if (w.Length < 3 || EverydayWords.Contains(w)) continue;
                text = System.Text.RegularExpressions.Regex.Replace(text, @"\b" + System.Text.RegularExpressions.Regex.Escape(w) + @"\b", w, System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            }
            return text;
        }
        // A quiet recording brought up to a steady level (peak at 90%, at most 6 times louder), for one of dictation's takes
        public static byte[] Louder(byte[] pcm)
        {
            if (pcm == null || pcm.Length < 2) return pcm;
            int peak = 1;
            for (int i = 0; i + 1 < pcm.Length; i += 2) { int s = Math.Abs((int)BitConverter.ToInt16(pcm, i)); if (s > peak) peak = s; }
            double gain = Math.Min(6.0, 0.9 * 32767 / peak);
            if (gain <= 1.05) return pcm;
            var outp = new byte[pcm.Length];
            for (int i = 0; i + 1 < pcm.Length; i += 2)
            {
                int s = (int)Math.Round(BitConverter.ToInt16(pcm, i) * gain);
                short v = (short)Math.Max(-32768, Math.Min(32767, s));
                outp[i] = (byte)(v & 0xff); outp[i + 1] = (byte)((v >> 8) & 0xff);
            }
            return outp;
        }

        // Dictation's vote (Storm: "Make it do 5 passes over the audio"): three takes on the whole recording, lined up word by word.
        // A word the other two takes agree on replaces the first take's, a word both leave out is dropped, and words both add are kept;
        // anything else goes with the first take (beam search with the team's names, the most careful one).
        public static string Vote(string a, string b, string c)
        {
            string[] A = Words(a), B = Words(b), C = Words(c);
            if (A.Length == 0) return B.Length > 0 ? string.Join(" ", B) : string.Join(" ", C);
            if (B.Length == 0 || C.Length == 0) return string.Join(" ", A);   // a take that heard nothing doesn't get a vote
            Lined ab = Align(A, B), ac = Align(A, C);
            var outp = new List<string>();
            for (int i = 0; i <= A.Length; i++)
            {
                if (ab.Ins[i].Count > 0 && SameWords(ab.Ins[i], ac.Ins[i])) outp.AddRange(ab.Ins[i]);   // both other takes heard these words here
                if (i == A.Length) break;
                string wb = ab.Sub[i], wc = ac.Sub[i];
                if (wb == null && wc == null) continue;   // both left the first take's word out
                if (wb != null && wc != null && Norm(wb) == Norm(wc) && Norm(wb) != Norm(A[i])) { outp.Add(wb); continue; }   // both heard another word
                outp.Add(A[i]);
            }
            return string.Join(" ", outp);
        }
        class Lined { public string[] Sub; public List<string>[] Ins; }   // per word of the first take: the word lined up with it (null: none), and words before it
        static string[] Words(string s) { return (s ?? "").Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries); }
        static string Norm(string w) { var sb = new StringBuilder(); foreach (char ch in w ?? "") if (char.IsLetterOrDigit(ch)) sb.Append(char.ToLowerInvariant(ch)); return sb.ToString(); }
        static bool SameWords(List<string> x, List<string> y)
        {
            if (x.Count != y.Count) return false;
            for (int i = 0; i < x.Count; i++) if (Norm(x[i]) != Norm(y[i])) return false;
            return true;
        }
        // the cheapest way to turn x into a (edit distance over words, case and punctuation ignored), read back word by word
        static Lined Align(string[] a, string[] x)
        {
            int n = a.Length, m = x.Length;
            string[] na = a.Select(Norm).ToArray(), nx = x.Select(Norm).ToArray();
            var d = new int[n + 1, m + 1];
            for (int i = 0; i <= n; i++) d[i, 0] = i;
            for (int j = 0; j <= m; j++) d[0, j] = j;
            for (int i = 1; i <= n; i++)
                for (int j = 1; j <= m; j++)
                    d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + (na[i - 1] == nx[j - 1] ? 0 : 1));
            var r = new Lined { Sub = new string[n], Ins = new List<string>[n + 1] };
            for (int i = 0; i <= n; i++) r.Ins[i] = new List<string>();
            int ii = n, jj = m;
            while (ii > 0 || jj > 0)
            {
                if (ii > 0 && jj > 0 && d[ii, jj] == d[ii - 1, jj - 1] + (na[ii - 1] == nx[jj - 1] ? 0 : 1)) { r.Sub[ii - 1] = x[jj - 1]; ii--; jj--; }
                else if (ii > 0 && d[ii, jj] == d[ii - 1, jj] + 1) { r.Sub[ii - 1] = null; ii--; }
                else { r.Ins[ii].Insert(0, x[jj - 1]); jj--; }
            }
            return r;
        }

        // Whisper makes words up for silence at the edges of a clip (the stray "Aú" and "Okay. Yeah." in the logs came from the quiet before and
        // after a phrase), so the quiet is cut from both ends, keeping 0.3 s either side for the soft start and end of a word
        public static byte[] TrimSilence(byte[] pcm, int rate)
        {
            if (pcm == null || pcm.Length < 2 || rate <= 0) return pcm;
            int n = pcm.Length / 2, win = Math.Max(1, rate / 50);   // 20 ms windows
            int windows = (n + win - 1) / win;
            var rms = new double[windows];
            double peak = 0;
            for (int w = 0; w < windows; w++)
            {
                double sum = 0; int count = 0;
                for (int i = w * win; i < Math.Min(n, (w + 1) * win); i++) { double s = BitConverter.ToInt16(pcm, i * 2); sum += s * s; count++; }
                rms[w] = count == 0 ? 0 : Math.Sqrt(sum / count);
                if (rms[w] > peak) peak = rms[w];
            }
            double threshold = Math.Max(120, peak * 0.05);   // about 26 dB under the loudest part
            int first = -1, last = -1;
            for (int w = 0; w < windows; w++) if (rms[w] >= threshold) { if (first < 0) first = w; last = w; }
            if (first < 0) return new byte[0];   // nothing but quiet: there's nothing to write down
            int pad = rate * 3 / 10;
            int start = Math.Max(0, first * win - pad), end = Math.Min(n, (last + 1) * win + pad);
            var kept = new byte[(end - start) * 2];
            Buffer.BlockCopy(pcm, start * 2, kept, 0, kept.Length);
            return kept;
        }
        // Only the loud parts of a call's phrase (Storm is at the mic; voices from a game, Discord or a video are quieter): 20 ms frames more than
        // 14 dB under the phrase's loud stretch (its 95th-percentile frame, so one click doesn't set the level) are cut, short gaps inside his words
        // are kept, and the kept parts are joined with 0.15 s of quiet. On the call test, other voices in the room had made Parakeet write their
        // words down as his (lab\call-accuracy)
        public static byte[] LoudOnly(byte[] pcm, int rate)
        {
            if (pcm == null || pcm.Length < 4 || rate <= 0) return pcm;
            int n = pcm.Length / 2, win = Math.Max(1, rate / 50), frames = (n + win - 1) / win;
            var rms = new double[frames];
            for (int w = 0; w < frames; w++) { double sum = 0; int c = 0; for (int i = w * win; i < Math.Min(n, (w + 1) * win); i++) { double s = BitConverter.ToInt16(pcm, i * 2); sum += s * s; c++; } rms[w] = c == 0 ? 0 : Math.Sqrt(sum / c); }
            var sorted = (double[])rms.Clone(); Array.Sort(sorted);
            double thr = sorted[Math.Min(sorted.Length - 1, (int)(sorted.Length * 0.95))] * Math.Pow(10, -14 / 20.0);
            var keep = new bool[frames];
            for (int w = 0; w < frames; w++) keep[w] = rms[w] >= thr;
            for (int w = 0, last = -1; w < frames; w++) { if (!keep[w]) continue; if (last >= 0 && w - last <= 15) for (int k = last + 1; k < w; k++) keep[k] = true; last = w; }   // gaps up to 0.3 s stay
            var padded = (bool[])keep.Clone();
            for (int w = 0; w < frames; w++) if (keep[w]) for (int k = Math.Max(0, w - 8); k <= Math.Min(frames - 1, w + 8); k++) padded[k] = true;   // 0.16 s around each part
            var outp = new MemoryStream();
            byte[] quiet = new byte[rate * 2 * 15 / 100];
            bool inRun = false;
            for (int w = 0; w < frames; w++)
            {
                if (padded[w]) { int a = w * win, b = Math.Min(n, (w + 1) * win); outp.Write(pcm, a * 2, (b - a) * 2); inRun = true; }
                else if (inRun) { outp.Write(quiet, 0, quiet.Length); inRun = false; }
            }
            return outp.ToArray();
        }
        // Whisper marks silence and noise in brackets ([BLANK_AUDIO], (music)); keep only the words
        public static string CleanWhisper(string s)
        {
            s = System.Text.RegularExpressions.Regex.Replace(s ?? "", @"\[[^\]]*\]|\([^)]*\)|\*[^*]*\*", " ");
            return System.Text.RegularExpressions.Regex.Replace(s, @"\s+", " ").Trim();
        }
        // what a take says, cleaned: the brackets go, and a sentence it repeats right after itself is kept once
        // ("Hello, what's next? Hello, what's next?" is how Whisper stutters on quiet audio)
        public static string Tidy(string s)
        {
            string clean = CleanWhisper(s);
            var outp = new List<string>();
            foreach (string part in System.Text.RegularExpressions.Regex.Split(clean, @"(?<=[.!?])\s+"))
            {
                string t = part.Trim();
                if (t.Length == 0 || (outp.Count > 0 && Norm(outp[outp.Count - 1]) == Norm(t))) continue;
                outp.Add(t);
            }
            return string.Join(" ", outp);
        }
        // Whisper hands the names it was given as a hint back as the words when the audio is noise ("Fox, Obsidian, Squall, Visex"):
        // a take that is mostly those names is dropped
        public static bool IsPromptEcho(string text, string words)
        {
            string[] t = Words(text), p = Words(words);
            if (t.Length < 2 || p.Length == 0) return false;
            var names = new HashSet<string>(p.Select(Norm));
            return t.Count(w => names.Contains(Norm(w))) >= Math.Ceiling(t.Length * 0.7);
        }
        // Vosk's average word confidence for a finished phrase ("" when the result has no words); below NoiseConf it's noise
        public const double NoiseConf = 0.45;
        public static string MeanConf(string json)
        {
            double sum = 0; int n = 0, i = 0;
            while ((i = json.IndexOf("\"conf\"", i, StringComparison.Ordinal)) >= 0)
            {
                int colon = json.IndexOf(':', i);
                if (colon < 0) break;
                int e = colon + 1;
                while (e < json.Length && (char.IsDigit(json[e]) || json[e] == '.' || json[e] == ' ')) e++;
                double v;
                if (double.TryParse(json.Substring(colon + 1, e - colon - 1).Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v)) { sum += v; n++; }
                i = e;
            }
            return n == 0 ? "" : (sum / n).ToString("0.00", CultureInfo.InvariantCulture);
        }
        static void WriteWav(string path, byte[] pcm, int rate)
        {
            using (var f = new BinaryWriter(File.Create(path)))
            {
                f.Write(Encoding.ASCII.GetBytes("RIFF")); f.Write(36 + pcm.Length); f.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
                f.Write(16); f.Write((short)1); f.Write((short)1); f.Write(rate); f.Write(rate * 2); f.Write((short)2); f.Write((short)16);
                f.Write(Encoding.ASCII.GetBytes("data")); f.Write(pcm.Length); f.Write(pcm);
            }
        }
        static byte[] ReadWav(string wav, out int rate)
        {
            byte[] all = File.ReadAllBytes(wav);
            rate = 22050; int dataAt = -1, dataLen = 0;
            for (int i = 12; i + 8 <= all.Length; )
            {
                string id = Encoding.ASCII.GetString(all, i, 4); int len = BitConverter.ToInt32(all, i + 4);
                if (id == "fmt ") rate = BitConverter.ToInt32(all, i + 12);
                if (id == "data") { dataAt = i + 8; dataLen = Math.Min(len, all.Length - dataAt); break; }
                i += 8 + len + (len & 1);
            }
            if (dataAt < 0) throw new InvalidOperationException("The sound file has no audio.");
            var data = new byte[dataLen]; Buffer.BlockCopy(all, dataAt, data, 0, dataLen);
            return data;
        }
        // Piper speaks at 22 kHz and Whisper listens at 16 kHz: a simple linear resample is enough for a test phrase
        static byte[] To16k(byte[] pcm, int rate)
        {
            if (rate == 16000) return pcm;
            int n = pcm.Length / 2, m = (int)((long)n * 16000 / rate);
            var o = new byte[m * 2];
            for (int i = 0; i < m; i++)
            {
                double x = (double)i * rate / 16000; int a = (int)x; double f = x - a;
                int s0 = BitConverter.ToInt16(pcm, Math.Min(a, n - 1) * 2), s1 = BitConverter.ToInt16(pcm, Math.Min(a + 1, n - 1) * 2);
                short v = (short)Math.Round(s0 + (s1 - s0) * f);
                o[i * 2] = (byte)(v & 0xff); o[i * 2 + 1] = (byte)((v >> 8) & 0xff);
            }
            return o;
        }
        // self-test: Piper says a phrase and Whisper writes it down (a real offline round trip, no microphone)
        // self-test: Piper says a phrase as 16 kHz PCM, the way the microphone sends it
        public byte[] SayPcm16k(string phrase, string outDir)
        {
            int rate;
            byte[] pcm = ReadWav(Speak(phrase, outDir), out rate);
            return To16k(pcm, rate);
        }
        public string WhisperRoundTrip(string phrase, string outDir)
        {
            int rate;
            byte[] pcm = ReadWav(Speak(phrase, outDir), out rate);
            return Whisper(To16k(pcm, rate), 16000, outDir);
        }
        // self-test: Piper says a phrase, and the same Vosk recognizer hears it back (a real offline round trip, no microphone)
        public string RoundTrip(string phrase, string outDir)
        {
            string wav = Speak(phrase, outDir);
            byte[] all = File.ReadAllBytes(wav);
            int rate = 22050, dataAt = -1, dataLen = 0;
            for (int i = 12; i + 8 <= all.Length; )
            {
                string id = Encoding.ASCII.GetString(all, i, 4); int len = BitConverter.ToInt32(all, i + 4);
                if (id == "fmt ") rate = BitConverter.ToInt32(all, i + 12);
                if (id == "data") { dataAt = i + 8; dataLen = Math.Min(len, all.Length - dataAt); break; }
                i += 8 + len + (len & 1);
            }
            if (dataAt < 0) throw new InvalidOperationException("Piper's sound file has no audio.");
            Start(rate);
            var heard = new StringBuilder();
            for (int off = 0; off < dataLen; off += 8000)
            {
                int n = Math.Min(8000, dataLen - off);
                var chunk = new byte[n]; Buffer.BlockCopy(all, dataAt + off, chunk, 0, n);
                string[] r = Feed(chunk);
                if (r[0] == "final" && r[1].Length > 0) heard.Append(r[1]).Append(' ');
            }
            heard.Append(Stop());
            return heard.ToString().Trim();
        }

        static string Utf8(IntPtr p)
        {
            if (p == IntPtr.Zero) return "";
            int n = 0; while (Marshal.ReadByte(p, n) != 0) n++;
            var b = new byte[n]; Marshal.Copy(p, b, 0, n);
            return Encoding.UTF8.GetString(b);
        }
        // Vosk answers with tiny JSON objects like {"text" : "hello"}: pull one string field out
        static string Field(string json, string key)
        {
            int i = json.IndexOf("\"" + key + "\"", StringComparison.Ordinal); if (i < 0) return "";
            i = json.IndexOf(':', i); if (i < 0) return "";
            int a = json.IndexOf('"', i + 1); if (a < 0) return "";
            int b = json.IndexOf('"', a + 1); if (b < 0) return "";
            return json.Substring(a + 1, b - a - 1);
        }

        public void Dispose()
        {
            if (server != null) server.Dispose();
            if (warm != null) warm.Dispose();
            lock (gate)
            {
                if (rec != IntPtr.Zero) { vosk_recognizer_free(rec); rec = IntPtr.Zero; }
                if (model != IntPtr.Zero) { vosk_model_free(model); model = IntPtr.Zero; }
            }
        }
    }
}
