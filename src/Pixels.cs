using System;

namespace NotchBar
{
    // Enlarges small covers with a cubic filter and a light sharpen, which stays much crisper than plain stretching.
    static class Pixels
    {
        static double Weight(double x)
        {
            x = Math.Abs(x);
            if (x < 1) return (1.5 * x - 2.5) * x * x + 1;
            return x < 2 ? ((-0.5 * x + 2.5) * x - 4) * x + 2 : 0;
        }

        // One direction of the resize. Data is three floats per pixel.
        static float[] Stretch(float[] a, int w, int h, int size, bool across)
        {
            int from = across ? w : h, lines = across ? h : w, ow = across ? size : w;
            var o = new float[size * lines * 3];
            double scale = from / (double)size;
            for (int i = 0; i < size; i++)
            {
                double at = (i + 0.5) * scale - 0.5;
                int first = (int)Math.Floor(at) - 1;
                for (int k = 0; k < lines; k++)
                    for (int c = 0; c < 3; c++)
                    {
                        double s = 0;
                        for (int j = 0; j < 4; j++)
                        {
                            int p = Math.Max(0, Math.Min(from - 1, first + j));
                            s += a[(across ? k * w + p : p * w + k) * 3 + c] * Weight(at - first - j);
                        }
                        o[(across ? k * ow + i : i * ow + k) * 3 + c] = (float)s;
                    }
            }
            return o;
        }

        // Input and output are 4 bytes per pixel: blue, green, red, unused.
        public static byte[] Enlarge(byte[] px, int w, int h, int nw, int nh)
        {
            var a = new float[w * h * 3];
            for (int i = 0; i < w * h; i++) for (int c = 0; c < 3; c++) a[i * 3 + c] = px[i * 4 + c];
            a = Stretch(Stretch(a, w, h, nw, true), nw, h, nh, false);

            // Compare with neighbours about one original pixel away: that is the detail the enlargement softened.
            int r = Math.Max(1, (int)Math.Round(nw / (double)w * 0.6));
            var o = new byte[nw * nh * 4];
            for (int y = 0; y < nh; y++)
                for (int x = 0; x < nw; x++)
                {
                    int l = Math.Max(0, x - r), rr = Math.Min(nw - 1, x + r), u = Math.Max(0, y - r), d = Math.Min(nh - 1, y + r);
                    for (int c = 0; c < 3; c++)
                    {
                        float v = a[(y * nw + x) * 3 + c];
                        float around = (a[(y * nw + l) * 3 + c] + a[(y * nw + rr) * 3 + c] + a[(u * nw + x) * 3 + c] + a[(d * nw + x) * 3 + c]) / 4;
                        float add = Math.Max(-28, Math.Min(28, (v - around) * 0.75f));      // limited, so edges get no halo
                        o[(y * nw + x) * 4 + c] = (byte)Math.Max(0, Math.Min(255, v + add));
                    }
                    o[(y * nw + x) * 4 + 3] = 255;
                }
            return o;
        }
    }
}
