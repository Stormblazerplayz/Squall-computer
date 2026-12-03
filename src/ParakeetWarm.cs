using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Squall
{
    // Parakeet kept loaded for voice calls (Storm, 19 Oct 2026: "Make voice calls have more accurate transcription and test it").
    // parakeet-cli loads its 638 MiB model for every phrase (2.8 to 4.4 s a phrase on the laptop), so a small helper process keeps it loaded:
    // Squall's own exe started as "Squall.exe --parakeet-host <engine dir> <model> <threads>" (ParakeetHost below). A phrase then takes about
    // a second, like the warm Whisper server. Like that server the helper sits in Squall's job object (it ends with Squall), stops after three
    // quiet minutes, and doesn't run while a game is running (Storm: nothing may slow a game); whatever it can't take goes to Whisper.
    sealed class ParakeetWarm : IDisposable
    {
        const int IdleMs = 180000;   // three minutes without a phrase
        readonly string exe, dllDir, model;
        readonly int threads;
        readonly object gate = new object();
        Process proc;
        StreamWriter input;
        StreamReader output;
        ManualResetEventSlim ready = new ManualResetEventSlim(false);
        bool broken;
        Timer idle;
        public string Note = "";    // why the last take didn't come from the helper (the self-test and the log read it)
        public Func<bool> Busy;     // true while a game is running

        public ParakeetWarm(string exe, string dllDir, string model, int threads) { this.exe = exe; this.dllDir = dllDir; this.model = model; this.threads = threads; }

        public bool Running { get { lock (gate) { return proc != null && !proc.HasExited && !broken; } } }

        // starts the helper (the model loads in the background, about 2 s); one that is already running is kept
        public void Start()
        {
            lock (gate)
            {
                if (Running) { Touch(); return; }
                if (Busy != null && Busy()) { Note = "a game is running, so Parakeet isn't kept loaded"; return; }
                Stop();
                var psi = new ProcessStartInfo(exe, "--parakeet-host \"" + dllDir + "\" \"" + model + "\" " + threads)
                {
                    UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = dllDir,
                    RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8
                };
                proc = Process.Start(psi);
                WhisperServer.Enclose(proc);
                proc.ErrorDataReceived += (s, e) => { };   // drained, so the helper never waits on a full pipe
                proc.BeginErrorReadLine();
                input = proc.StandardInput;
                input.AutoFlush = true;
                output = proc.StandardOutput;
                ready.Reset(); broken = false;
                var started = proc;
                Task.Run(() =>
                {
                    string first = null;
                    try { first = output.ReadLine(); } catch { }
                    lock (gate)
                    {
                        if (proc != started) return;
                        if (first == "READY") { ready.Set(); Note = "loaded, pid " + started.Id; }
                        else { broken = true; Note = "the helper didn't load Parakeet: " + (first ?? "it exited"); }
                    }
                });
                Note = "starting, pid " + proc.Id;
                Touch();
            }
        }

        // the words of one phrase (16 kHz mono 16-bit), or null when the helper can't take it now (then Whisper does)
        public string Transcribe(byte[] pcm, int timeoutMs)
        {
            if (Busy != null && Busy()) { Stop(); Note = "a game is running, so the helper is stopped and Whisper takes the phrase"; return null; }
            if (pcm == null || pcm.Length < 16000 * 2 * 3 / 10) { Note = "under 0.3 s of audio"; return null; }
            var t0 = DateTime.Now;
            if (!ready.Wait(3000)) { Note = "Parakeet wasn't loaded yet"; return null; }   // the model loads in about 2 s; a first phrase waits that long
            lock (gate)
            {
                if (!Running) { Note = "the helper isn't running"; return null; }
                try
                {
                    input.WriteLine(Convert.ToBase64String(pcm));
                    var read = output.ReadLineAsync();
                    int left = Math.Max(500, timeoutMs - (int)(DateTime.Now - t0).TotalMilliseconds);
                    if (!read.Wait(left)) { broken = true; Note = "no answer in " + timeoutMs / 1000.0 + " s"; KillLocked(); return null; }   // out of step now: start fresh next time
                    string line = read.Result;
                    if (line == null) { broken = true; Note = "the helper exited"; return null; }
                    Touch();
                    if (line.StartsWith("OK ")) return line.Substring(3).Trim();
                    if (line == "OK") return "";
                    Note = "helper: " + line;
                    return null;
                }
                catch (Exception e) { broken = true; Note = "helper failed: " + e.Message; KillLocked(); return null; }
            }
        }

        public void Stop() { lock (gate) KillLocked(); }
        void KillLocked()
        {
            if (idle != null) { idle.Dispose(); idle = null; }
            if (proc != null)
            {
                try { input.Close(); } catch { }   // the helper ends when its input closes
                try { if (!proc.WaitForExit(300)) proc.Kill(); } catch { }
                try { proc.Dispose(); } catch { }
            }
            proc = null; input = null; output = null; ready.Reset();
        }
        public void Dispose() { Stop(); }
        void Touch()
        {
            if (idle == null) idle = new Timer(delegate (object o) { Stop(); }, null, IdleMs, Timeout.Infinite);
            else idle.Change(IdleMs, Timeout.Infinite);
        }
    }

    // The helper's side: "Squall.exe --parakeet-host <engine dir> <model> <threads>". parakeet.dll has the same C API as whisper.cpp; the
    // structs passed by value are bigger than 8 bytes, which 64-bit Windows passes as a pointer to a copy, so the library's own default
    // structs (the *_by_ref functions) can be handed over as they are. Protocol: one line in (base64 PCM), one line out ("OK <words>" or "ERR <why>").
    static class ParakeetHost
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool SetDllDirectory(string path);
        [DllImport("ggml.dll", CallingConvention = CallingConvention.Cdecl)] static extern void ggml_backend_load_all();
        [DllImport("parakeet.dll", CallingConvention = CallingConvention.Cdecl)] static extern IntPtr parakeet_context_default_params_by_ref();
        [DllImport("parakeet.dll", CallingConvention = CallingConvention.Cdecl)] static extern IntPtr parakeet_init_from_file_with_params(byte[] path, IntPtr cparams);
        [DllImport("parakeet.dll", CallingConvention = CallingConvention.Cdecl)] static extern IntPtr parakeet_full_default_params_by_ref(int strategy);
        [DllImport("parakeet.dll", CallingConvention = CallingConvention.Cdecl)] static extern int parakeet_full(IntPtr ctx, IntPtr fparams, float[] samples, int n);
        [DllImport("parakeet.dll", CallingConvention = CallingConvention.Cdecl)] static extern int parakeet_full_n_segments(IntPtr ctx);
        [DllImport("parakeet.dll", CallingConvention = CallingConvention.Cdecl)] static extern IntPtr parakeet_full_get_segment_text(IntPtr ctx, int i);
        [DllImport("parakeet.dll", CallingConvention = CallingConvention.Cdecl)] static extern void parakeet_free(IntPtr ctx);

        public static int Run(string dllDir, string model, int threads)
        {
            var stdout = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true };
            var stdin = new StreamReader(Console.OpenStandardInput(), Encoding.ASCII);
            IntPtr ctx = IntPtr.Zero;
            try
            {
                SetDllDirectory(dllDir);
                Environment.CurrentDirectory = dllDir;   // ggml finds its CPU engine (ggml-cpu-*.dll for this processor) beside the program or here
                ggml_backend_load_all();
                ctx = parakeet_init_from_file_with_params(Encoding.UTF8.GetBytes(model + "\0"), parakeet_context_default_params_by_ref());
            }
            catch (Exception e) { stdout.WriteLine("ERR " + e.Message); return 2; }
            if (ctx == IntPtr.Zero) { stdout.WriteLine("ERR the model didn't load"); return 2; }
            stdout.WriteLine("READY");
            string line;
            while ((line = stdin.ReadLine()) != null)
            {
                try
                {
                    byte[] pcm = Convert.FromBase64String(line.Trim());
                    var f = new float[pcm.Length / 2];
                    for (int i = 0; i < f.Length; i++) f[i] = BitConverter.ToInt16(pcm, i * 2) / 32768f;
                    IntPtr fp = parakeet_full_default_params_by_ref(0);
                    if (threads > 0 && Marshal.ReadInt32(fp, 4) == 4) Marshal.WriteInt32(fp, 4, threads);   // n_threads follows the strategy, as in whisper.cpp (its default is 4)
                    if (parakeet_full(ctx, fp, f, f.Length) != 0) { stdout.WriteLine("ERR Parakeet couldn't write that down"); continue; }
                    var sb = new StringBuilder();
                    int ns = parakeet_full_n_segments(ctx);
                    for (int i = 0; i < ns; i++)
                    {
                        IntPtr p = parakeet_full_get_segment_text(ctx, i);
                        int n = 0; while (Marshal.ReadByte(p, n) != 0) n++;
                        var b = new byte[n]; Marshal.Copy(p, b, 0, n);
                        sb.Append(Encoding.UTF8.GetString(b));
                    }
                    stdout.WriteLine("OK " + sb.ToString().Replace('\r', ' ').Replace('\n', ' ').Trim());
                }
                catch (Exception e) { stdout.WriteLine("ERR " + e.Message.Replace('\r', ' ').Replace('\n', ' ')); }
            }
            parakeet_free(ctx);
            return 0;
        }
    }
}
