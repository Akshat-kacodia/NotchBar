using System;
using System.IO;

namespace NotchBar
{
    // Makes calm background sound on the laptop itself, as a WAV that loops without a seam.
    static class Noise
    {
        const int Rate = 44100;

        public static byte[] Wav(string kind, int seconds)
        {
            int n = Rate * seconds, blend = Rate * 2;
            var left = Channel(kind, n + blend, 11);
            var right = Channel(kind, n + blend, 29);
            var pcm = new short[n * 2];
            for (int i = 0; i < n; i++)
            {
                pcm[i * 2] = Sample(left, i, n, blend);
                pcm[i * 2 + 1] = Sample(right, i, n, blend);
            }
            var m = new MemoryStream();
            var w = new BinaryWriter(m);
            w.Write(0x46464952); w.Write(36 + pcm.Length * 2); w.Write(0x45564157);
            w.Write(0x20746D66); w.Write(16); w.Write((short)1); w.Write((short)2); w.Write(Rate); w.Write(Rate * 4); w.Write((short)4); w.Write((short)16);
            w.Write(0x61746164); w.Write(pcm.Length * 2);
            var bytes = new byte[pcm.Length * 2];
            Buffer.BlockCopy(pcm, 0, bytes, 0, bytes.Length);
            w.Write(bytes);
            return m.ToArray();
        }

        // The start fades in over what would have come after the end, so the join cannot be heard.
        static short Sample(double[] a, int i, int n, int blend)
        {
            double v = a[i];
            if (i < blend)
            {
                double t = i / (double)blend * Math.PI / 2;
                v = a[i] * Math.Sin(t) + a[n + i] * Math.Cos(t);
            }
            return (short)Math.Max(-32000, Math.Min(32000, v * 32767));
        }

        static double[] Channel(string kind, int n, int seed)
        {
            var r = new Random(seed);
            var a = new double[n];
            double brown = 0, low = 0, body = 0, swell = 0;
            bool rain = kind == "Rain";
            for (int i = 0; i < n; i++)
            {
                double white = r.NextDouble() * 2 - 1;
                if (!rain)
                {
                    brown = brown * 0.996 + white * 0.06;
                    low += (brown - low) * 0.014;       // removes the rumble speakers cannot play
                    a[i] = brown - low;
                }
                else
                {
                    body += (white - body) * 0.28;
                    low += (body - low) * 0.035;
                    swell += (r.NextDouble() - 0.5 - swell) * 0.00002;
                    a[i] = (body - low) * (1 + swell * 60);
                }
            }
            if (rain)
                // Single drops: short, soft and scattered.
                for (int d = 0; d < n / Rate * 26; d++)
                {
                    int at = r.Next(n - 3000), len = 500 + r.Next(1500);
                    double f = 900 + r.NextDouble() * 2600, g = 0.10 + r.NextDouble() * 0.35;
                    for (int i = 0; i < len; i++) a[at + i] += Math.Sin(i * f * 2 * Math.PI / Rate) * g * Math.Exp(-6.0 * i / len) * Math.Min(1, i / 40.0);
                }
            double sum = 0;
            foreach (double v in a) sum += v * v;
            double k = (rain ? 0.035 : 0.07) / Math.Sqrt(sum / n);
            for (int i = 0; i < n; i++) a[i] *= k;
            return a;
        }
    }
}
