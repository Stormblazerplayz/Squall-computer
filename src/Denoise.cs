// Squall's own noise suppressor for the microphone (Storm, 19 Oct: "Just noise cancel so noise except voice reaches the model in the first
// place"). No downloads: a spectral noise gate in plain C#. Each 32 ms frame goes through an FFT; the steady background (fans, hum, a game's
// constant sound) is learned per frequency from the quietest recent moments, and every frequency is turned down by how much of it is that
// background. Voice rises above its own noise floor, so it passes; what stays at the floor is cut by up to 18 dB. It can't tell your voice
// from someone else's: other people talking get through, like any noise filter. Mono 16-bit PCM in, the same length out, 32 ms later.
using System;
using System.Collections.Generic;

namespace Squall
{
    sealed class NoiseSuppressor
    {
        const int N = 512, Hop = 256;           // 32 ms frames with half overlap at 16 kHz
        const double Floor = 0.125;             // at most -18 dB on pure noise: deeper cuts make speech sound watery
        const double Over = 1.6;                // over-subtraction: a bit more than the measured noise
        readonly double[] win = new double[N], re = new double[N], im = new double[N];
        readonly double[] power = new double[N / 2 + 1], noise = new double[N / 2 + 1], gain = new double[N / 2 + 1];
        readonly double[] inBuf = new double[N], olaBuf = new double[N];
        int inFill = N - Hop, frames;
        readonly Queue<short> outQ = new Queue<short>();
        public int Frames { get { return frames; } }

        public NoiseSuppressor()
        {
            for (int i = 0; i < N; i++) win[i] = Math.Sqrt(0.5 - 0.5 * Math.Cos(2 * Math.PI * i / N));   // root-Hann: analysis x synthesis sums to 1 at half overlap
            for (int k = 0; k <= N / 2; k++) gain[k] = 1;
            for (int i = 0; i < N - Hop; i++) outQ.Enqueue(0);   // the 16 ms of latency the overlap needs, so every call returns as much as it got
        }

        // PCM16 little-endian in, PCM16 out, same number of bytes
        public byte[] Process(byte[] pcm)
        {
            int n = pcm.Length / 2;
            for (int i = 0; i < n; i++)
            {
                inBuf[inFill++] = (short)(pcm[2 * i] | (pcm[2 * i + 1] << 8)) / 32768.0;
                if (inFill == N) { Frame(); Array.Copy(inBuf, Hop, inBuf, 0, N - Hop); inFill = N - Hop; }
            }
            var o = new byte[n * 2];
            for (int i = 0; i < n; i++)
            {
                short s = outQ.Count > 0 ? outQ.Dequeue() : (short)0;
                o[2 * i] = (byte)(s & 0xff); o[2 * i + 1] = (byte)((s >> 8) & 0xff);
            }
            return o;
        }

        void Frame()
        {
            for (int i = 0; i < N; i++) { re[i] = inBuf[i] * win[i]; im[i] = 0; }
            Fft(re, im, false);
            frames++;
            for (int k = 0; k <= N / 2; k++)
            {
                double p = re[k] * re[k] + im[k] * im[k];
                power[k] = frames == 1 ? p : 0.7 * power[k] + 0.3 * p;
                // the noise floor: follows the power down at once, and up only slowly (about +3 dB a second), so speech never becomes "noise"
                if (frames <= 10) noise[k] = frames == 1 ? power[k] : Math.Min(noise[k], power[k]) * 1.02 + power[k] * 0.01;
                else noise[k] = power[k] < noise[k] ? power[k] : noise[k] * 1.011;
                double g = power[k] > 1e-12 ? 1 - Over * noise[k] / power[k] : 0;
                if (g < Floor) g = Floor;
                // the voice band (Storm: "cut out everything that is not voice"): rumble under 85 Hz and hiss over 7.5 kHz are cut to the floor
                double hz = k * 16000.0 / N;
                if (hz < 85 || hz > 7500) g = Floor;
                gain[k] = 0.55 * gain[k] + 0.45 * g;   // smooth over time: no warbling "musical noise"
            }
            for (int k = 0; k <= N / 2; k++)
            {
                re[k] *= gain[k]; im[k] *= gain[k];
                if (k > 0 && k < N / 2) { re[N - k] = re[k]; im[N - k] = -im[k]; }   // keep the spectrum conjugate-symmetric
            }
            Fft(re, im, true);
            for (int i = 0; i < N; i++) olaBuf[i] += re[i] * win[i];
            for (int i = 0; i < Hop; i++)
            {
                double v = olaBuf[i] * 32768.0;
                outQ.Enqueue((short)(v > 32767 ? 32767 : v < -32768 ? -32768 : Math.Round(v)));
            }
            Array.Copy(olaBuf, Hop, olaBuf, 0, N - Hop);
            Array.Clear(olaBuf, N - Hop, Hop);
        }

        // in-place radix-2 FFT; the inverse divides by N
        static void Fft(double[] re, double[] im, bool inverse)
        {
            int n = re.Length;
            for (int i = 1, j = 0; i < n; i++)
            {
                int bit = n >> 1;
                for (; (j & bit) != 0; bit >>= 1) j ^= bit;
                j ^= bit;
                if (i < j) { double t = re[i]; re[i] = re[j]; re[j] = t; t = im[i]; im[i] = im[j]; im[j] = t; }
            }
            for (int len = 2; len <= n; len <<= 1)
            {
                double ang = 2 * Math.PI / len * (inverse ? 1 : -1);
                double wr = Math.Cos(ang), wi = Math.Sin(ang);
                for (int i = 0; i < n; i += len)
                {
                    double cr = 1, ci = 0;
                    for (int j = 0; j < len / 2; j++)
                    {
                        int a = i + j, b = i + j + len / 2;
                        double xr = re[b] * cr - im[b] * ci, xi = re[b] * ci + im[b] * cr;
                        re[b] = re[a] - xr; im[b] = im[a] - xi; re[a] += xr; im[a] += xi;
                        double t = cr * wr - ci * wi; ci = cr * wi + ci * wr; cr = t;
                    }
                }
            }
            if (inverse) for (int i = 0; i < n; i++) { re[i] /= n; im[i] /= n; }
        }
    }
}
