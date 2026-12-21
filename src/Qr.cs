using System;
using System.Collections.Generic;
using System.Text;

namespace NotchBar
{
    // Makes QR codes for short text (byte mode, medium error correction, versions 1 to 10: up to 213 bytes).
    static class Qr
    {
        static readonly int[] EccPerBlock = { 0, 10, 16, 26, 18, 24, 16, 18, 22, 22, 26 }, Blocks = { 0, 1, 1, 1, 2, 2, 4, 4, 4, 5, 5 };

        static int RawBits(int v)
        {
            int r = (16 * v + 128) * v + 64;
            if (v >= 2) { int a = v / 7 + 2; r -= (25 * a - 10) * a - 55; if (v >= 7) r -= 36; }
            return r;
        }

        // True means a dark square.
        public static bool[,] Encode(string text)
        {
            byte[] data = Encoding.UTF8.GetBytes(text);
            int v = 1, capacity = 0;
            for (; v <= 10; v++)
            {
                capacity = RawBits(v) / 8 - EccPerBlock[v] * Blocks[v];
                if (4 + (v < 10 ? 8 : 16) + data.Length * 8 <= capacity * 8) break;
            }
            if (v > 10) throw new ArgumentException("Text is too long for this QR code");

            var bits = new List<bool>();
            Action<int, int> put = (value, n) => { for (int i = n - 1; i >= 0; i--) bits.Add(((value >> i) & 1) != 0); };
            put(4, 4); put(data.Length, v < 10 ? 8 : 16);
            foreach (byte b in data) put(b, 8);
            put(0, Math.Min(4, capacity * 8 - bits.Count));
            put(0, (8 - bits.Count % 8) % 8);
            for (int pad = 0xEC; bits.Count < capacity * 8; pad ^= 0xEC ^ 0x11) put(pad, 8);
            var words = new byte[capacity];
            for (int i = 0; i < bits.Count; i++) if (bits[i]) words[i >> 3] |= (byte)(0x80 >> (i & 7));

            var q = new Grid(v);
            q.Draw(Interleave(words, v));
            return q.Best();
        }

        static byte[] Interleave(byte[] data, int v)
        {
            int blocks = Blocks[v], ecc = EccPerBlock[v], raw = RawBits(v) / 8, shortBlocks = blocks - raw % blocks, shortLen = raw / blocks - ecc;
            byte[] divisor = Divisor(ecc);
            var parts = new List<byte[]>(); var checks = new List<byte[]>();
            for (int i = 0, k = 0; i < blocks; i++)
            {
                var d = new byte[shortLen + (i < shortBlocks ? 0 : 1)];
                Array.Copy(data, k, d, 0, d.Length); k += d.Length;
                parts.Add(d); checks.Add(Remainder(d, divisor));
            }
            var o = new List<byte>();
            for (int i = 0; i <= shortLen; i++) foreach (var d in parts) if (i < d.Length) o.Add(d[i]);
            for (int i = 0; i < ecc; i++) foreach (var c in checks) o.Add(c[i]);
            return o.ToArray();
        }

        static byte Multiply(int x, int y)
        {
            int z = 0;
            for (int i = 7; i >= 0; i--) { z = (z << 1) ^ ((z >> 7) * 0x11D); z ^= ((y >> i) & 1) * x; }
            return (byte)z;
        }

        static byte[] Divisor(int degree)
        {
            var r = new byte[degree];
            r[degree - 1] = 1;
            int root = 1;
            for (int i = 0; i < degree; i++)
            {
                for (int j = 0; j < degree; j++) { r[j] = Multiply(r[j], root); if (j + 1 < degree) r[j] ^= r[j + 1]; }
                root = Multiply(root, 2);
            }
            return r;
        }

        static byte[] Remainder(byte[] data, byte[] divisor)
        {
            var r = new byte[divisor.Length];
            foreach (byte b in data)
            {
                int f = b ^ r[0];
                Array.Copy(r, 1, r, 0, r.Length - 1); r[r.Length - 1] = 0;
                for (int i = 0; i < r.Length; i++) r[i] ^= Multiply(divisor[i], f);
            }
            return r;
        }

        class Grid
        {
            readonly int v, n;
            readonly bool[,] m, fixedCell;     // [row, column]

            public Grid(int version)
            {
                v = version; n = v * 4 + 17; m = new bool[n, n]; fixedCell = new bool[n, n];
                for (int i = 0; i < n; i++) { Fix(6, i, i % 2 == 0); Fix(i, 6, i % 2 == 0); }
                Finder(3, 3); Finder(n - 4, 3); Finder(3, n - 4);
                if (v >= 2)
                {
                    int count = v / 7 + 2, step = count == 2 ? 0 : (v * 4 + count * 2 + 1) / (count * 2 - 2) * 2;
                    var at = new int[count];
                    at[0] = 6;
                    for (int i = count - 1, p = n - 7; i >= 1; i--, p -= step) at[i] = p;
                    for (int i = 0; i < count; i++)
                        for (int j = 0; j < count; j++)
                            if (!(i == 0 && j == 0) && !(i == 0 && j == count - 1) && !(i == count - 1 && j == 0))
                                for (int dy = -2; dy <= 2; dy++) for (int dx = -2; dx <= 2; dx++)
                                    Fix(at[i] + dy, at[j] + dx, Math.Max(Math.Abs(dx), Math.Abs(dy)) != 1);
                }
                Format(0);
                if (v >= 7)
                {
                    int rem = v;
                    for (int i = 0; i < 12; i++) rem = (rem << 1) ^ ((rem >> 11) * 0x1F25);
                    int bits = v << 12 | rem;
                    for (int i = 0; i < 18; i++) { bool b = ((bits >> i) & 1) != 0; Fix(i / 3, n - 11 + i % 3, b); Fix(n - 11 + i % 3, i / 3, b); }
                }
            }

            void Fix(int y, int x, bool dark) { m[y, x] = dark; fixedCell[y, x] = true; }

            void Finder(int cy, int cx)
            {
                for (int dy = -4; dy <= 4; dy++) for (int dx = -4; dx <= 4; dx++)
                {
                    int d = Math.Max(Math.Abs(dx), Math.Abs(dy)), y = cy + dy, x = cx + dx;
                    if (y >= 0 && y < n && x >= 0 && x < n) Fix(y, x, d != 2 && d != 4);
                }
            }

            void Format(int mask)
            {
                int data = mask, rem = data;            // medium correction is code 0
                for (int i = 0; i < 10; i++) rem = (rem << 1) ^ ((rem >> 9) * 0x537);
                int bits = (data << 10 | rem) ^ 0x5412;
                Func<int, bool> b = i => ((bits >> i) & 1) != 0;
                for (int i = 0; i <= 5; i++) Fix(i, 8, b(i));
                Fix(7, 8, b(6)); Fix(8, 8, b(7)); Fix(8, 7, b(8));
                for (int i = 9; i < 15; i++) Fix(8, 14 - i, b(i));
                for (int i = 0; i < 8; i++) Fix(8, n - 1 - i, b(i));
                for (int i = 8; i < 15; i++) Fix(n - 15 + i, 8, b(i));
                Fix(n - 8, 8, true);
            }

            public void Draw(byte[] data)
            {
                int i = 0;
                for (int right = n - 1; right >= 1; right -= 2)
                {
                    if (right == 6) right = 5;
                    for (int k = 0; k < n; k++)
                        for (int j = 0; j < 2; j++)
                        {
                            int x = right - j, y = ((right + 1) & 2) == 0 ? n - 1 - k : k;
                            if (fixedCell[y, x] || i >= data.Length * 8) continue;
                            m[y, x] = ((data[i >> 3] >> (7 - (i & 7))) & 1) != 0;
                            i++;
                        }
                }
            }

            void Mask(int k)
            {
                for (int y = 0; y < n; y++) for (int x = 0; x < n; x++)
                {
                    bool f;
                    switch (k)
                    {
                        case 0: f = (x + y) % 2 == 0; break;
                        case 1: f = y % 2 == 0; break;
                        case 2: f = x % 3 == 0; break;
                        case 3: f = (x + y) % 3 == 0; break;
                        case 4: f = (x / 3 + y / 2) % 2 == 0; break;
                        case 5: f = x * y % 2 + x * y % 3 == 0; break;
                        case 6: f = (x * y % 2 + x * y % 3) % 2 == 0; break;
                        default: f = ((x + y) % 2 + x * y % 3) % 2 == 0; break;
                    }
                    if (f && !fixedCell[y, x]) m[y, x] = !m[y, x];
                }
            }

            // Runs, 2x2 blocks and overall balance: enough to avoid patterns that are hard to scan.
            int Penalty()
            {
                int p = 0, dark = 0;
                for (int a = 0; a < n; a++)
                    for (int way = 0; way < 2; way++)
                        for (int b = 1, run = 1; b <= n; b++)
                        {
                            bool same = b < n && (way == 0 ? m[a, b] == m[a, b - 1] : m[b, a] == m[b - 1, a]);
                            if (same) { run++; continue; }
                            if (run >= 5) p += run - 2;
                            run = 1;
                        }
                for (int y = 0; y < n; y++) for (int x = 0; x < n; x++)
                {
                    if (m[y, x]) dark++;
                    if (y + 1 < n && x + 1 < n && m[y, x] == m[y, x + 1] && m[y, x] == m[y + 1, x] && m[y, x] == m[y + 1, x + 1]) p += 3;
                }
                return p + Math.Abs(dark * 20 - n * n * 10) / (n * n) * 10;
            }

            public bool[,] Best()
            {
                int best = 0, low = int.MaxValue;
                for (int k = 0; k < 8; k++)
                {
                    Mask(k); Format(k);
                    int p = Penalty();
                    if (p < low) { low = p; best = k; }
                    Mask(k);
                }
                Mask(best); Format(best);
                return m;
            }
        }
    }
}
