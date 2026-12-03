using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace Squall
{
    // whisper.cpp's own server, bundled in voice\whisper (Storm: "Bro you gotta fix the dictation now"). The model stays loaded between phrases,
    // so a short phrase takes about a second, where a fresh whisper-cli run loads the model every time and took 4 to 5 s. The server is started
    // with a 6-second audio window (its encoder works on 6 s, not 30), so only phrases up to MaxSeconds come to it; longer audio, and any other
    // team words, still go to whisper-cli. It stops after three minutes without a phrase, and with Squall.
    class WhisperServer : IDisposable
    {
        public const double MaxSeconds = 7.5;   // a phrase includes the silence around it, so the limit leaves room for that
        const int AudioCtx = 400;      // 8 seconds at 50 units a second
        const int IdleMs = 180000;     // three minutes without a phrase
        readonly string exe, model;
        readonly object gate = new object();
        Process proc;
        int port;
        string words = "";             // the team words the server was started with: its hint
        bool broken;                   // a request failed: whisper-cli takes over until the next start
        string brokenWhy = "";
        System.Threading.Timer idle;
        public string Note = "";       // why the last start or take went to whisper-cli (the self-test reads it)
        public Func<bool> Busy;        // true while a game is running: the server doesn't run then (Storm: nothing may slow a game)

        public WhisperServer(string exe, string model) { this.exe = exe; this.model = model; }

        public bool Running { get { lock (gate) { return proc != null && !proc.HasExited && !broken; } } }

        // starts the server with these team words as its hint; a server already running with the same words is kept
        public void Start(string teamWords)
        {
            lock (gate)
            {
                teamWords = teamWords ?? "";
                if (Running && words == teamWords) { Touch(); return; }
                Stop();
                port = FreePort();
                string args = "-m \"" + model + "\" -l en -nt -nf -mc 0 -ac " + AudioCtx + " -bs 5 -t " + Math.Max(2, Math.Min(8, Environment.ProcessorCount / 2)) +
                    " --host 127.0.0.1 --port " + port + (teamWords.Length == 0 ? "" : " --prompt \"" + teamWords.Replace("\"", "").Replace("\\", "") + "\"");
                var psi = new ProcessStartInfo(exe, args) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetDirectoryName(exe), RedirectStandardOutput = true, RedirectStandardError = true };
                proc = Process.Start(psi);
                Enclose(proc);
                proc.OutputDataReceived += (s, e) => { };   // drained, so the server never waits on a full pipe
                proc.ErrorDataReceived += (s, e) => { };
                proc.BeginOutputReadLine();
                proc.BeginErrorReadLine();
                words = teamWords;
                Note = "started, pid " + proc.Id + ", port " + port + (teamWords.Length == 0 ? "" : ", words \"" + teamWords + "\"");
                Touch();
            }
        }

        // the words of a short phrase, written down by the running server; null when it isn't running, its words differ, or the phrase is too long for it
        public string Transcribe(byte[] pcm, int rate, string teamWords)
        {
            if (Busy != null && Busy()) { Stop(); Note = "a game is running, so the server is stopped and whisper-cli takes the phrase"; return null; }
            if (pcm == null || rate != 16000) { Note = "not 16 kHz audio"; return null; }
            if (pcm.Length > MaxSeconds * rate * 2) { Note = "a " + (pcm.Length / (rate * 2.0)).ToString("0.0") + " s phrase is longer than the server takes (" + MaxSeconds + " s)"; return null; }
            int p;
            lock (gate)
            {
                if (proc == null) { Note = "no server running"; return null; }
                if (proc.HasExited) { Note = "server exited (code " + proc.ExitCode + ")"; return null; }
                if (broken) { Note = "broken: " + brokenWhy; return null; }
                if (words != (teamWords ?? "")) { Note = "words differ: server \"" + words + "\", take \"" + (teamWords ?? "") + "\""; return null; }
                p = port;
            }
            if (!WaitUp(p)) { Note = "not listening on port " + p + " after 2.5 s"; return null; }
            try
            {
                string boundary = "squall" + Guid.NewGuid().ToString("N");
                byte[] data = Form(WavBytes(pcm, rate), boundary);
                var req = (HttpWebRequest)WebRequest.Create("http://127.0.0.1:" + p + "/inference");
                req.Method = "POST";
                req.ContentType = "multipart/form-data; boundary=" + boundary;
                req.ContentLength = data.Length;
                req.Timeout = 8000;
                req.ReadWriteTimeout = 8000;
                req.Proxy = null;
                req.KeepAlive = false;
                using (var rs = req.GetRequestStream()) rs.Write(data, 0, data.Length);
                string json;
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8)) json = sr.ReadToEnd();
                Touch();
                var d = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(json);
                object text;
                return d != null && d.TryGetValue("text", out text) && text != null ? Convert.ToString(text) : "";
            }
            catch (Exception e)
            {
                lock (gate) { broken = true; brokenWhy = e.Message; }   // whisper-cli takes the phrases until the next start
                Note = "request failed: " + e.Message;
                return null;
            }
        }

        // ends the server now (Squall closing, or the words changed)
        public void Stop()
        {
            lock (gate)
            {
                if (idle != null) { idle.Dispose(); idle = null; }
                if (proc != null)
                {
                    try { if (!proc.HasExited) proc.Kill(); } catch (Exception) { }
                    try { proc.Dispose(); } catch (Exception) { }
                }
                proc = null; words = ""; broken = false;
            }
        }

        public void Dispose() { Stop(); }

        // every use pushes the three-minute idle stop back
        void Touch()
        {
            lock (gate)
            {
                if (idle == null) idle = new System.Threading.Timer(delegate (object o) { Stop(); }, null, IdleMs, Timeout.Infinite);
                else idle.Change(IdleMs, Timeout.Infinite);
            }
        }

        // A Windows job object with kill-on-close: the server is inside it, so it ends with Squall even if Squall crashes and never closes it.
        // The job is never closed by Squall; the system closes it when Squall's process ends
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateJobObject(IntPtr attributes, string name);
        [DllImport("kernel32.dll")] static extern bool SetInformationJobObject(IntPtr job, int infoClass, IntPtr info, uint length);
        [DllImport("kernel32.dll")] static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
        static IntPtr job = IntPtr.Zero;
        internal static void Enclose(Process p)   // the warm Parakeet helper uses the same job (ParakeetWarm.cs)
        {
            try
            {
                if (job == IntPtr.Zero)
                {
                    const int size = 144;   // JOBOBJECT_EXTENDED_LIMIT_INFORMATION on 64-bit Windows (Squall is 64-bit)
                    job = CreateJobObject(IntPtr.Zero, null);
                    var info = new byte[size];
                    BitConverter.GetBytes(0x2000u).CopyTo(info, 16);   // JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE, in LimitFlags
                    IntPtr buf = Marshal.AllocHGlobal(size);
                    try { Marshal.Copy(info, 0, buf, size); SetInformationJobObject(job, 9, buf, (uint)size); }   // 9: JobObjectExtendedLimitInformation
                    finally { Marshal.FreeHGlobal(buf); }
                }
                AssignProcessToJobObject(job, p.Handle);
            }
            catch (Exception) { }   // best effort: the idle stop and Squall's own exit still end the server
        }

        static int FreePort()
        {
            var l = new TcpListener(IPAddress.Loopback, 0);
            l.Start();
            int p = ((IPEndPoint)l.LocalEndpoint).Port;
            l.Stop();
            return p;
        }

        // whether the server accepts connections yet (it binds its port once the model has loaded); waits up to 2.5 s for it
        static bool WaitUp(int p)
        {
            DateTime until = DateTime.Now.AddMilliseconds(2500);
            while (true)
            {
                try { using (var c = new TcpClient("127.0.0.1", p)) return true; }
                catch (SocketException) { }
                if (DateTime.Now > until) return false;
                Thread.Sleep(100);
            }
        }

        static byte[] Form(byte[] wav, string boundary)
        {
            var ms = new MemoryStream();
            byte[] head = Encoding.UTF8.GetBytes("--" + boundary + "\r\nContent-Disposition: form-data; name=\"file\"; filename=\"phrase.wav\"\r\nContent-Type: audio/wav\r\n\r\n");
            ms.Write(head, 0, head.Length);
            ms.Write(wav, 0, wav.Length);
            byte[] tail = Encoding.UTF8.GetBytes("\r\n--" + boundary + "\r\nContent-Disposition: form-data; name=\"response_format\"\r\n\r\njson\r\n--" + boundary + "--\r\n");
            ms.Write(tail, 0, tail.Length);
            return ms.ToArray();
        }

        // 16 kHz mono 16-bit PCM with its RIFF header
        static byte[] WavBytes(byte[] pcm, int rate)
        {
            var ms = new MemoryStream();
            using (var f = new BinaryWriter(ms))
            {
                f.Write(Encoding.ASCII.GetBytes("RIFF")); f.Write(36 + pcm.Length); f.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
                f.Write(16); f.Write((short)1); f.Write((short)1); f.Write(rate); f.Write(rate * 2); f.Write((short)2); f.Write((short)16);
                f.Write(Encoding.ASCII.GetBytes("data")); f.Write(pcm.Length); f.Write(pcm);
            }
            return ms.ToArray();
        }
    }
}
