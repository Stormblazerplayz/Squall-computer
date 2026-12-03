using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace Squall
{
    // Hears what the speakers play: Windows' loopback capture of the default output, in shared mode, so it never changes what plays.
    // Squall's own echo handling needs it. The browser's echo cancellation only knows the sound Squall itself plays, and in a call
    // Squall plays nothing, so game and app sound reached the mic untouched (Storm: "Echo cancelation is not working at all").
    // The sound comes out as 16 kHz mono in a ring of the last RingSeconds. Windows sends no packets while nothing plays, so silence
    // is filled in and the ring keeps step with the clock (a mic chunk and the speaker sound from the same moment line up).
    sealed class Loopback : IDisposable, IFarEnd
    {
        public const int Rate = 16000;
        public const int RingSeconds = 10;
        const long TicksPerSecond = 10000000;   // the clock and Windows' packet times are in 100 ns units
        readonly float[] ring = new float[Rate * RingSeconds];
        readonly object gate = new object();
        long written;          // samples written since Start
        long untilTicks;       // the clock time the ring is filled up to
        Thread thread;
        volatile bool running;
        public string Format { get; private set; }   // for example "48000 Hz, 2 ch, float32"
        public string Error { get; private set; }
        public float Peak { get; private set; }      // the loudest sample of the latest packet (0 to 1)
        public long Written { get { lock (gate) return written; } }

        // starts capturing on its own thread; false (with Error set) if there are no speakers or Windows refuses
        public bool Start()
        {
            if (running) return true;
            Error = null;
            var ready = new ManualResetEvent(false);
            running = true;
            thread = new Thread(() => Run(ready)) { IsBackground = true, Name = "Squall loopback" };
            thread.SetApartmentState(ApartmentState.MTA);   // the audio objects want a free-threaded apartment
            thread.Start();
            if (!ready.WaitOne(3000)) Error = "The speakers didn't answer in 3 s.";
            if (Error != null) { running = false; return false; }
            return true;
        }
        public void Stop()
        {
            running = false;
            var t = thread;
            if (t != null && t != Thread.CurrentThread) t.Join(1000);
            thread = null;
        }
        public void Dispose() { Stop(); }

        // the newest count samples (zeros where nothing was captured yet)
        public float[] Last(int count)
        {
            var dst = new float[count];
            lock (gate) CopyOut(written - count, dst);
            return dst;
        }
        // samples [from, from + dst.Length) by their number since Start; returns how many were still in the ring
        public int Read(long from, float[] dst)
        {
            lock (gate) return CopyOut(from, dst);
        }
        int CopyOut(long from, float[] dst)
        {
            int got = 0;
            for (int i = 0; i < dst.Length; i++)
            {
                long k = from + i;
                if (k < 0 || k >= written || k < written - ring.Length) { dst[i] = 0; continue; }
                dst[i] = ring[k % ring.Length]; got++;
            }
            return got;
        }
        void Append(float[] buf, int n)
        {
            lock (gate)
                for (int i = 0; i < n; i++) { ring[written % ring.Length] = buf[i]; written++; }
        }

        static long Now() { return (long)(Stopwatch.GetTimestamp() * ((double)TicksPerSecond / Stopwatch.Frequency)); }
        static void Check(int hr, string what) { if (hr < 0) throw new InvalidOperationException(what + " failed (0x" + hr.ToString("X8") + ")."); }
        static readonly Guid FloatFormat = new Guid("00000003-0000-0010-8000-00aa00389b71");
        static readonly Guid PcmFormat = new Guid("00000001-0000-0010-8000-00aa00389b71");

        void Run(ManualResetEvent ready)
        {
            object enumerator = null, device = null, clientObj = null, captureObj = null;
            IntPtr fmt = IntPtr.Zero;
            bool started = false;
            try
            {
                enumerator = Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")));
                IMMDevice dev;
                Check(((IMMDeviceEnumerator)enumerator).GetDefaultAudioEndpoint(0, 1, out dev), "Finding the speakers");   // eRender, eMultimedia
                device = dev;
                Guid iidClient = typeof(IAudioClient).GUID;
                Check(dev.Activate(ref iidClient, 23, IntPtr.Zero, out clientObj), "Opening the speakers");   // CLSCTX_ALL
                var client = (IAudioClient)clientObj;
                Check(client.GetMixFormat(out fmt), "Reading the speaker format");
                int tag = (ushort)Marshal.ReadInt16(fmt, 0), channels = (ushort)Marshal.ReadInt16(fmt, 2), rate = Marshal.ReadInt32(fmt, 4), bits = (ushort)Marshal.ReadInt16(fmt, 14);
                bool isFloat = tag == 3, isPcm = tag == 1;
                if (tag == 0xFFFE) { var sub = (Guid)Marshal.PtrToStructure(IntPtr.Add(fmt, 24), typeof(Guid)); isFloat = sub == FloatFormat; isPcm = sub == PcmFormat; }
                if (!(isFloat && bits == 32) && !(isPcm && (bits == 16 || bits == 32))) throw new NotSupportedException("The speakers use a format Squall can't read (" + bits + "-bit).");
                Format = rate + " Hz, " + channels + " ch, " + (isFloat ? "float" : "int") + bits;
                Check(client.Initialize(0, 0x00020000, 2000000, 0, fmt, IntPtr.Zero), "Starting the loopback");   // shared, AUDCLNT_STREAMFLAGS_LOOPBACK, 200 ms
                Guid iidCapture = typeof(IAudioCaptureClient).GUID;
                Check(client.GetService(ref iidCapture, out captureObj), "Opening the capture");
                var capture = (IAudioCaptureClient)captureObj;
                Check(client.Start(), "Starting the capture");
                started = true;
                lock (gate) { untilTicks = Now(); }
                ready.Set();

                var rs = new Resampler16k(rate, channels);
                float[] frames = new float[0], outBuf = new float[0];
                short[] s16 = new short[0];
                int[] s32 = new int[0];
                while (running)
                {
                    Thread.Sleep(10);
                    bool any = false;
                    uint next;
                    while (running && capture.GetNextPacketSize(out next) == 0 && next > 0)
                    {
                        IntPtr data; uint n, flags; ulong devPos, qpc;
                        if (capture.GetBuffer(out data, out n, out flags, out devPos, out qpc) != 0) break;
                        int count = (int)n * channels;
                        if (frames.Length < count) frames = new float[count];
                        if ((flags & 2) != 0 || data == IntPtr.Zero) Array.Clear(frames, 0, count);   // AUDCLNT_BUFFERFLAGS_SILENT
                        else if (isFloat) Marshal.Copy(data, frames, 0, count);
                        else if (bits == 16) { if (s16.Length < count) s16 = new short[count]; Marshal.Copy(data, s16, 0, count); for (int i = 0; i < count; i++) frames[i] = s16[i] / 32768f; }
                        else { if (s32.Length < count) s32 = new int[count]; Marshal.Copy(data, s32, 0, count); for (int i = 0; i < count; i++) frames[i] = s32[i] / 2147483648f; }
                        capture.ReleaseBuffer(n);
                        any = true;
                        long start = (long)qpc, skip = 0, gap = 0;
                        lock (gate)
                        {
                            if (start > untilTicks + TicksPerSecond / 200) gap = start - untilTicks;                    // nothing played for a while: silence first
                            else if (start < untilTicks) skip = Math.Min((long)n, (untilTicks - start) * rate / TicksPerSecond);   // silence was filled in ahead of this packet
                            untilTicks = Math.Max(untilTicks, start + (long)n * TicksPerSecond / rate);
                        }
                        if (gap > 0) Feed(rs, null, (int)Math.Min(rate * RingSeconds, gap * rate / TicksPerSecond), ref outBuf);
                        float peak = 0;
                        for (int i = (int)skip * channels; i < count; i++) { float a = Math.Abs(frames[i]); if (a > peak) peak = a; }
                        Peak = peak;
                        if (skip < n) Feed(rs, frames, (int)(n - skip), ref outBuf, (int)skip * channels);
                    }
                    if (!any)
                    {
                        // Windows sends nothing while nothing plays: fill silence up to a little before now (a late packet still fits after it)
                        long now = Now(), upTo = now - TicksPerSecond * 3 / 100, gap = 0;
                        lock (gate) { if (upTo - untilTicks > TicksPerSecond * 6 / 100) { gap = upTo - untilTicks; untilTicks = upTo; } }
                        if (gap > 0) { Peak = 0; Feed(rs, null, (int)Math.Min(rate * RingSeconds, gap * rate / TicksPerSecond), ref outBuf); }
                    }
                }
            }
            catch (Exception e) { Error = e.Message; ready.Set(); }
            finally
            {
                if (started) try { ((IAudioClient)clientObj).Stop(); } catch { }
                if (fmt != IntPtr.Zero) Marshal.FreeCoTaskMem(fmt);
                foreach (object o in new[] { captureObj, clientObj, device, enumerator }) if (o != null) try { Marshal.ReleaseComObject(o); } catch { }
                running = false;
            }
        }
        // n frames (interleaved from offset, or silence when frames is null) through the resampler into the ring
        void Feed(Resampler16k rs, float[] frames, int n, ref float[] outBuf, int offset = 0)
        {
            int need = n * Rate / Math.Max(1, rs.InRate) + 4;
            if (outBuf.Length < need) outBuf = new float[need];
            int got = rs.Process(frames, offset, n, outBuf);
            Append(outBuf, got);
        }
    }

    // Any rate, any number of channels, to 16 kHz mono: the channels are averaged, a low-pass keeps what's under about 7 kHz (no aliasing),
    // and the output is read between input samples (linear). It keeps its place across calls, so packets join without clicks.
    sealed class Resampler16k
    {
        public readonly int InRate, Channels;
        readonly float[] taps, hist;
        int hpos;
        long inIndex;          // input frames seen
        double nextOut;        // where the next output sample falls, in input frames
        readonly double step;  // input frames per output sample
        float prevY;
        public Resampler16k(int inRate, int channels)
        {
            InRate = inRate; Channels = Math.Max(1, channels);
            step = inRate / (double)Loopback.Rate;
            int n = inRate > Loopback.Rate ? 63 : 1;
            taps = new float[n]; hist = new float[n];
            if (n == 1) { taps[0] = 1; return; }
            double fc = 7200.0 / inRate, sum = 0;   // cutoff as a fraction of the input rate
            for (int i = 0; i < n; i++)
            {
                double x = i - (n - 1) / 2.0;
                double sinc = x == 0 ? 2 * fc : Math.Sin(2 * Math.PI * fc * x) / (Math.PI * x);
                double w = 0.54 - 0.46 * Math.Cos(2 * Math.PI * i / (n - 1));   // Hamming window
                taps[i] = (float)(sinc * w); sum += taps[i];
            }
            for (int i = 0; i < n; i++) taps[i] = (float)(taps[i] / sum);
        }
        // frames: interleaved input (null for silence), n frames from offset; writes 16 kHz mono to dst and returns how many
        public int Process(float[] frames, int offset, int n, float[] dst)
        {
            int got = 0;
            for (int f = 0; f < n; f++)
            {
                float mono = 0;
                if (frames != null) { int b = offset + f * Channels; for (int c = 0; c < Channels; c++) mono += frames[b + c]; mono /= Channels; }
                hist[hpos] = mono;
                hpos = (hpos + 1) % hist.Length;
                double y = 0;
                for (int t = 0; t < taps.Length; t++) y += taps[t] * hist[(hpos + t) % hist.Length];
                float fy = (float)y;
                // output samples that fall between the previous input frame and this one
                while (nextOut <= inIndex && got < dst.Length)
                {
                    double frac = 1 - (inIndex - nextOut);   // 0 at the previous frame, 1 at this one
                    dst[got++] = (float)(prevY + (fy - prevY) * Math.Max(0, Math.Min(1, frac)));
                    nextOut += step;
                }
                prevY = fy;
                inIndex++;
            }
            return got;
        }
    }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out IntPtr devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice endpoint);
    }
    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object iface);
    }
    [ComImport, Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioClient
    {
        [PreserveSig] int Initialize(int shareMode, int streamFlags, long bufferDuration, long periodicity, IntPtr format, IntPtr sessionGuid);
        [PreserveSig] int GetBufferSize(out uint frames);
        [PreserveSig] int GetStreamLatency(out long latency);
        [PreserveSig] int GetCurrentPadding(out uint frames);
        [PreserveSig] int IsFormatSupported(int shareMode, IntPtr format, out IntPtr closest);
        [PreserveSig] int GetMixFormat(out IntPtr format);
        [PreserveSig] int GetDevicePeriod(out long defaultPeriod, out long minimumPeriod);
        [PreserveSig] int Start();
        [PreserveSig] int Stop();
        [PreserveSig] int Reset();
        [PreserveSig] int SetEventHandle(IntPtr handle);
        [PreserveSig] int GetService(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object service);
    }
    [ComImport, Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioCaptureClient
    {
        [PreserveSig] int GetBuffer(out IntPtr data, out uint frames, out uint flags, out ulong devicePosition, out ulong qpcPosition);
        [PreserveSig] int ReleaseBuffer(uint frames);
        [PreserveSig] int GetNextPacketSize(out uint frames);
    }
}
