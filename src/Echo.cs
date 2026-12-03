using System;
using System.Collections.Generic;

namespace Squall
{
    // Squall's own echo canceller for voice calls (Storm picked "Our own canceller", 2026-10-18). The browser's echo cancellation only
    // knows what Squall itself plays, so game, Discord and video sound from the speakers reached the mic. This one hears the speakers
    // (Loopback.cs), finds how late that sound reaches the mic (DelayFinder), learns the room's echo with an adaptive filter (EchoCore)
    // and subtracts it, then turns what's left down while only the speakers are sounding. All at 16 kHz mono, in 16 ms frames.

    // where the speaker sound comes from: Loopback in Squall, a made-up signal in the tests
    interface IFarEnd
    {
        long Written { get; }
        int Read(long from, float[] dst);
    }

    // In-place radix-2 FFT on complex numbers (re, im); inverse = true runs it backwards and divides by n
    static class Fft
    {
        static readonly Dictionary<int, double[]> cosT = new Dictionary<int, double[]>(), sinT = new Dictionary<int, double[]>();
        static readonly Dictionary<int, int[]> revT = new Dictionary<int, int[]>();
        public static void Run(double[] re, double[] im, bool inverse)
        {
            int n = re.Length;
            double[] cs, sn; int[] rev;
            lock (cosT)
            {
                if (!cosT.TryGetValue(n, out cs))
                {
                    int bits = 0; while ((1 << bits) < n) bits++;
                    if ((1 << bits) != n) throw new ArgumentException("FFT size must be a power of two.");
                    cs = new double[n / 2]; sn = new double[n / 2]; rev = new int[n];
                    for (int k = 0; k < n / 2; k++) { cs[k] = Math.Cos(2 * Math.PI * k / n); sn[k] = Math.Sin(2 * Math.PI * k / n); }
                    for (int i = 0; i < n; i++) { int r = 0; for (int b = 0; b < bits; b++) if ((i & (1 << b)) != 0) r |= 1 << (bits - 1 - b); rev[i] = r; }
                    cosT[n] = cs; sinT[n] = sn; revT[n] = rev;
                }
                sn = sinT[n]; rev = revT[n];
            }
            for (int i = 0; i < n; i++)
            {
                int j = rev[i];
                if (j > i) { double t = re[i]; re[i] = re[j]; re[j] = t; t = im[i]; im[i] = im[j]; im[j] = t; }
            }
            for (int size = 2; size <= n; size <<= 1)
            {
                int half = size >> 1, step = n / size;
                for (int start = 0; start < n; start += size)
                    for (int k = 0; k < half; k++)
                    {
                        double wr = cs[k * step], wi = inverse ? sn[k * step] : -sn[k * step];
                        int a = start + k, b = a + half;
                        double tr = re[b] * wr - im[b] * wi, ti = re[b] * wi + im[b] * wr;
                        re[b] = re[a] - tr; im[b] = im[a] - ti;
                        re[a] += tr; im[a] += ti;
                    }
            }
            if (inverse) for (int i = 0; i < n; i++) { re[i] /= n; im[i] /= n; }
        }
    }

    // How late the speaker sound shows up in the mic: the peak of their cross-correlation, sharpened so the direct path stands out (GCC-PHAT)
    static class DelayFinder
    {
        public const int Window = 32768;   // about two seconds of each
        // mic[n] holds far[n - lag] (plus other sound): returns lag in samples, between minLag and maxLag. sharpness: the peak against
        // the average (above about 8 the match is real; music or silence give low numbers)
        public static int Find(float[] mic, float[] far, int minLag, int maxLag, out double sharpness)
        {
            int n = Window * 2;
            var ar = new double[n]; var ai = new double[n]; var br = new double[n]; var bi = new double[n];
            for (int i = 0; i < Window && i < mic.Length && i < far.Length; i++) { ar[i] = mic[i]; br[i] = far[i]; }
            Fft.Run(ar, ai, false); Fft.Run(br, bi, false);
            for (int k = 0; k < n; k++)
            {
                double cr = ar[k] * br[k] + ai[k] * bi[k], ci = ai[k] * br[k] - ar[k] * bi[k];   // mic times conj(far)
                double mag = Math.Sqrt(cr * cr + ci * ci) + 1e-12;
                ar[k] = cr / mag; ai[k] = ci / mag;
            }
            Fft.Run(ar, ai, true);
            int best = 0; double peak = double.MinValue, sum = 0; int cnt = 0;
            for (int lag = minLag; lag <= maxLag; lag++)
            {
                double v = ar[lag >= 0 ? lag : n + lag];
                sum += Math.Abs(v); cnt++;
                if (v > peak) { peak = v; best = lag; }
            }
            sharpness = peak / (sum / Math.Max(1, cnt) + 1e-12);
            return best;
        }
    }

    // The adaptive filter: 256 ms of echo in 16 partitions of 16 ms, updated in the frequency domain each frame. How fast it learns
    // follows the way Speex's echo canceller (open source, BSD) does it: it estimates how much of what's left is still echo (the "leak":
    // how closely the leftover rises and falls with the echo estimate), so it learns fast while only echo is there and holds still while
    // Storm talks over the speakers, without a separate talk detector. Partitions that hold more of the echo learn faster (proportionate).
    // Inside, samples are on the 16-bit scale (Speex's constants are set for that).
    sealed class EchoCore
    {
        public const int N = 256, M = 16, K = 2 * N;
        const double Scale = 32768;
        const double K2 = (double)K * K;   // Speex's FFT is scaled by 1/K and this one isn't, so its small constants on spectra are K² larger here
        readonly double[][] xr = new double[M][], xi = new double[M][], wr = new double[M][], wi = new double[M][];
        readonly double[] xPrev = new double[N], yr = new double[K], yi = new double[K], er = new double[K], ei = new double[K], tr = new double[K], ti = new double[K];
        readonly double[] power = new double[N + 1], eh = new double[N + 1], yh = new double[N + 1], rate = new double[N + 1], prop = new double[M];
        readonly double[] err = new double[N], echo = new double[N];
        int p, count, bad;
        double pey = 1, pyy = 1, sumAdapt, gate = 1, leak, erleS;
        bool adapted;
        const double MinLeak = 0.005;
        // stats for the log: echo removed over the speaker-only frames since the last read, and how the frames went
        double statMic, statOut; public int FramesFar, FramesTalk, FramesAll, Resets;
        public EchoCore()
        {
            for (int m = 0; m < M; m++) { xr[m] = new double[K]; xi[m] = new double[K]; wr[m] = new double[K]; wi[m] = new double[K]; }
            Reset();
        }
        public void Reset()
        {
            for (int m = 0; m < M; m++) { Array.Clear(wr[m], 0, K); Array.Clear(wi[m], 0, K); prop[m] = 0.8 / M; }
            Array.Clear(power, 0, power.Length); Array.Clear(eh, 0, eh.Length); Array.Clear(yh, 0, yh.Length);
            pey = 1; pyy = 1; sumAdapt = 0; adapted = false; gate = 1; leak = 0; erleS = 0; bad = 0;
        }
        // echo removed in dB over the speaker-only frames since the last call (0 when there were none)
        public double TakeErle()
        {
            double d = statMic > 1e-9 && statOut > 1e-12 ? 10 * Math.Log10(statMic / statOut) : 0;
            statMic = statOut = 0;
            return d;
        }
        public bool Converged { get { return erleS > 4; } }
        public double Leak { get { return leak; } }

        // one frame: N mic samples and the N speaker samples that line up with them; writes N cleaned samples
        public void Process(float[] mic, int mo, float[] far, int fo, float[] dst, int dof)
        {
            count++;
            p = (p + 1) % M;
            double[] ar = xr[p], ai = xi[p];
            double sxx = 0;
            for (int i = 0; i < N; i++) { double x = far[fo + i] * Scale; ar[i] = xPrev[i]; ar[N + i] = x; xPrev[i] = x; sxx += x * x; }
            Array.Clear(ai, 0, K);
            Fft.Run(ar, ai, false);
            // the echo the filter expects, and what's left of the mic without it
            Array.Clear(yr, 0, K); Array.Clear(yi, 0, K);
            for (int m = 0; m < M; m++)
            {
                int q = (p - m + M) % M;
                double[] br = xr[q], bi = xi[q], bw = wr[m], bwi = wi[m];
                for (int k = 0; k < K; k++) { yr[k] += br[k] * bw[k] - bi[k] * bwi[k]; yi[k] += br[k] * bwi[k] + bi[k] * bw[k]; }
            }
            Fft.Run(yr, yi, true);
            double sdd = 0, see = 0, syy = 0, sey = 0;
            for (int i = 0; i < N; i++) { double d = mic[mo + i] * Scale, y = yr[N + i], e = d - y; err[i] = e; echo[i] = y; sdd += d * d; see += e * e; syy += y * y; sey += e * y; }
            FramesAll++;
            bool far1 = sxx > N * 1100.0;   // the speakers are playing (about -60 dB or louder)
            if (far1) FramesFar++;
            // the filter blew up: more out than in for 50 frames in a row (0.8 s; one frame alone happens whenever the mic goes quiet
            // while the filter is still learning), or numbers gone bad. Start over and pass the mic through for this frame
            if (double.IsNaN(see) || double.IsInfinity(see)) bad = 50;
            else if (see > 4 * sdd + N * 10000.0) bad++;
            else bad = 0;
            if (bad >= 50)
            {
                Resets++; bad = 0;
                for (int m = 0; m < M; m++) { Array.Clear(wr[m], 0, K); Array.Clear(wi[m], 0, K); }
                adapted = false; sumAdapt = 0;
                for (int i = 0; i < N; i++) err[i] = mic[mo + i] * Scale;
                see = sdd;
            }
            // spectra of the leftover (E), the echo estimate (Y) and the speaker sound (X) for the learning rate
            Array.Clear(er, 0, N); Array.Clear(ei, 0, K); Array.Clear(tr, 0, N); Array.Clear(ti, 0, K);
            for (int i = 0; i < N; i++) { er[N + i] = err[i]; tr[N + i] = echo[i]; }
            Fft.Run(er, ei, false);
            Fft.Run(tr, ti, false);
            const double ss = 0.35 / M, specAvg = (double)N / 16000;
            double pe = 0, py = 0;
            for (int k = 0; k <= N; k++)
            {
                double rf = er[k] * er[k] + ei[k] * ei[k], yf = tr[k] * tr[k] + ti[k] * ti[k], xf = ar[k] * ar[k] + ai[k] * ai[k];
                double a = count < 45 ? 1.0 / count : ss;   // a plain average for the first frames, so the step isn't huge while it warms up
                power[k] = (1 - a) * power[k] + K2 + a * xf;
                double dE = rf - eh[k], dY = yf - yh[k];
                pe += dE * dY; py += dY * dY;
                eh[k] = (1 - specAvg) * eh[k] + specAvg * rf;
                yh[k] = (1 - specAvg) * yh[k] + specAvg * yf;
                rate[k] = rf;   // kept for the per-bin step below
            }
            // how much of the leftover is still echo: a running regression of leftover power on echo-estimate power
            double beta0 = 2.0 * N / 16000, betaMax = 0.5 * N / 16000;
            double alpha = Math.Min(beta0 * syy, betaMax * see) / (see + 1e-9);
            pey = (1 - alpha) * pey + alpha * pe;
            pyy = (1 - alpha) * pyy + alpha * py;
            if (pyy < 1) pyy = 1;
            if (pey < MinLeak * pyy) pey = MinLeak * pyy;
            if (pey > pyy) pey = pyy;
            leak = pey / pyy;
            double rer = (1e-4 * sxx + 3 * leak * syy) / (see + 1e-9);   // the leftover that's echo, as a share of the leftover
            double floorRer = sey * sey / (1 + see * syy);
            if (rer < floorRer) rer = floorRer;
            if (rer > 0.5) rer = 0.5;
            if (!adapted && sumAdapt > M && leak * syy > 0.03 * syy) adapted = true;
            double frameRate = 0;
            if (adapted)
                for (int k = 0; k <= N; k++)
                {
                    double e = rate[k] + K2, r = leak * (tr[k] * tr[k] + ti[k] * ti[k]);
                    if (r > 0.5 * e) r = 0.5 * e;
                    r = 0.7 * r + 0.3 * rer * e;
                    rate[k] = r / (e * (power[k] + 10 * K2));
                }
            else
            {
                if (sxx > N * 1000.0 / 64) { frameRate = 0.25 * Math.Min(sxx, see) / (see + 1e-9); }
                for (int k = 0; k <= N; k++) rate[k] = frameRate / (power[k] + 10 * K2);
                sumAdapt += frameRate;
            }
            // learn: each partition moves by rate x conj(X) x E, scaled by its share of the echo
            AdjustProp();
            for (int m = 0; m < M; m++)
            {
                int q = (p - m + M) % M;
                double[] br = xr[q], bi = xi[q], bw = wr[m], bwi = wi[m];
                double pm = prop[m];
                for (int k = 0; k < K; k++)
                {
                    double g = rate[k <= N ? k : K - k] * pm;
                    bw[k] += g * (br[k] * er[k] + bi[k] * ei[k]);
                    bwi[k] += g * (br[k] * ei[k] - bi[k] * er[k]);
                }
                // keep partition 0 and one other a true 256-sample filter each frame (Speex's alternating update)
                if (m == 0 || (count % (M - 1)) == m - 1) Constrain(m);
            }
            // what's left of the echo is turned down while only the speakers sound; Storm's voice (or no speaker sound) keeps full level.
            // "Learned" here is measured: the mic over the leftover, smoothed over speaker-only frames, above 4 (6 dB). Storm is talking
            // when the leftover is far bigger than what that cut would leave of the echo
            bool learned = erleS > 4;
            bool talk = far1 && learned && see > 4 * (syy / erleS) + N * 400.0;
            if (far1 && !talk && sdd > N * 1100.0) erleS = 0.97 * erleS + 0.03 * Math.Min(1000, sdd / (see + 1));
            if (talk) FramesTalk++;
            double target = far1 && learned && !talk ? 0.35 : 1.0;
            for (int i = 0; i < N; i++)
            {
                gate += (target - gate) * (target < gate ? 0.02 : 0.15);   // quick to open for his voice, slow to close
                dst[dof + i] = (float)Math.Max(-1, Math.Min(1, err[i] * gate / Scale));
            }
            if (far1 && !talk) { statMic += sdd / (Scale * Scale); double eo = 0; for (int i = 0; i < N; i++) eo += dst[dof + i] * (double)dst[dof + i]; statOut += eo; }
        }
        void Constrain(int m)
        {
            Array.Copy(wr[m], tr, K); Array.Copy(wi[m], ti, K);
            Fft.Run(tr, ti, true);
            for (int i = N; i < K; i++) { tr[i] = 0; ti[i] = 0; }
            Fft.Run(tr, ti, false);
            Array.Copy(tr, wr[m], K); Array.Copy(ti, wi[m], K);
        }
        // each partition's share of the learning: more where the echo is (its filter energy), summing to 0.99
        void AdjustProp()
        {
            double sum = 0;
            for (int m = 0; m < M; m++)
            {
                double s = 0;
                double[] bw = wr[m], bwi = wi[m];
                for (int k = 0; k <= N; k++) s += bw[k] * bw[k] + bwi[k] * bwi[k];
                prop[m] = Math.Sqrt(s);
            }
            double max = 0;
            for (int m = 0; m < M; m++) if (prop[m] > max) max = prop[m];
            for (int m = 0; m < M; m++) { prop[m] += 0.1 * max + 1; sum += prop[m]; }
            for (int m = 0; m < M; m++) prop[m] = 0.99 * prop[m] / sum;
        }
    }

    // The live part: lines the mic chunks up with the speaker sound, keeps the delay right, and cleans each chunk before Vosk and Whisper hear it
    sealed class EchoCanceller
    {
        const int N = EchoCore.N;
        readonly IFarEnd far;
        public readonly EchoCore Core = new EchoCore();
        long baseIdx = long.MinValue, micCount;   // mic sample i lines up with speaker sample baseIdx + i - Delay
        public int Delay { get; private set; }
        public double LastSharpness { get; private set; }
        readonly List<float> pending = new List<float>();
        readonly float[] micHist = new float[DelayFinder.Window], farHist = new float[DelayFinder.Window];   // the last two seconds, for the delay
        int histPos, histFill, sinceCheck, candidate = int.MinValue;
        readonly float[] farFrame = new float[N], farZero = new float[N], outFrame = new float[N], micFrame = new float[N];
        public int Checks, Moves;
        // startDelay: where the last call found the speaker sound (the same speakers and mic put it in about the same place), so a new call
        // starts in the right place instead of learning blind for its first few seconds
        public EchoCanceller(IFarEnd far, int startDelay = 0) { this.far = far; Delay = startDelay; }

        // 16-bit mono at 16 kHz in, the same out (cleaned); the last few samples wait for the next chunk to make a whole frame
        public byte[] Process(byte[] pcm)
        {
            int n = pcm.Length / 2;
            if (baseIdx == long.MinValue) baseIdx = far.Written - n - 800;   // this chunk ended about now; a little more for the trip from the mic
            for (int i = 0; i < n; i++) pending.Add(BitConverter.ToInt16(pcm, i * 2) / 32768f);
            int frames = pending.Count / N;
            var outBytes = new byte[frames * N * 2];
            for (int f = 0; f < frames; f++)
            {
                for (int i = 0; i < N; i++) micFrame[i] = pending[f * N + i];
                far.Read(baseIdx + micCount - Delay, farFrame);
                Core.Process(micFrame, 0, farFrame, 0, outFrame, 0);
                far.Read(baseIdx + micCount, farZero);   // the speaker sound with no delay, for finding the delay
                for (int i = 0; i < N; i++)
                {
                    micHist[histPos] = micFrame[i]; farHist[histPos] = farZero[i];
                    histPos = (histPos + 1) % micHist.Length;
                    short s = (short)Math.Max(-32768, Math.Min(32767, Math.Round(outFrame[i] * 32767)));
                    outBytes[(f * N + i) * 2] = (byte)(s & 0xff); outBytes[(f * N + i) * 2 + 1] = (byte)((s >> 8) & 0xff);
                }
                histFill = Math.Min(micHist.Length, histFill + N);
                micCount += N;
                sinceCheck += N;
            }
            pending.RemoveRange(0, frames * N);
            if (histFill == micHist.Length && sinceCheck >= 16000 * 2) { sinceCheck = 0; CheckDelay(); }
            return outBytes;
        }
        // every two seconds: where is the speaker sound in the mic? A clear answer twice in a row moves the filter there
        void CheckDelay()
        {
            var m = new float[micHist.Length]; var x = new float[farHist.Length];
            double ex = 0;
            for (int i = 0; i < m.Length; i++) { int k = (histPos + i) % m.Length; m[i] = micHist[k]; x[i] = farHist[k]; ex += x[i] * (double)x[i]; }
            if (ex < m.Length * 1e-6) return;   // the speakers were quiet: nothing to line up
            double sharp;
            int lag = DelayFinder.Find(m, x, -4000, 12000, out sharp);
            Checks++;
            LastSharpness = sharp;
            if (sharp < 8) { candidate = int.MinValue; return; }
            // the echo already starts in the first 64 ms of the filter's 256 ms (room for its tail): it handles that, so nothing moves
            // (a move means learning again)
            if (lag - Delay >= 32 && lag - Delay <= 1024) { candidate = int.MinValue; return; }
            int want = lag - 320;   // 20 ms early, so the start of the echo stays inside the filter when the next chunks arrive a little earlier or later
            if (candidate != int.MinValue && Math.Abs(candidate - want) <= 64) { Delay = want; Core.Reset(); Moves++; candidate = int.MinValue; }
            else candidate = want;
        }
    }
}
