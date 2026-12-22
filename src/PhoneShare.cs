using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace NotchBar
{
    // A tiny web server that offers only the chosen files, encrypted, under a random address, until it is stopped.
    class PhoneShare : IDisposable
    {
        public class Network { public string Name; public IPAddress Address; }

        public readonly string Url;
        public readonly List<string> Files;
        readonly string token;
        readonly byte[] encKey, macKey;
        readonly TcpListener listener;
        readonly HashSet<TcpClient> clients = new HashSet<TcpClient>();
        volatile bool stopped;
        int active;
        long sent, total;

        public volatile bool Reached;           // some device has opened the link
        public volatile string Current;         // file being sent
        public DateTime LastUse = DateTime.UtcNow;
        public event Action<string> Sent;       // full path of a file that has arrived completely
        public event Action<string> Problem;

        public bool Busy { get { return Thread.VolatileRead(ref active) > 0; } }
        public double Progress { get { long t = Interlocked.Read(ref total); return t <= 0 ? 0 : Math.Min(1, Interlocked.Read(ref sent) / (double)t); } }

        public PhoneShare(List<string> files, IPAddress address)
        {
            Files = files;
            var r = new byte[12];
            var key = new byte[32];
            using (var g = RandomNumberGenerator.Create()) { g.GetBytes(r); g.GetBytes(key); }
            token = Convert.ToBase64String(r).Replace('+', '-').Replace('/', '_');
            encKey = Derive(key, "NotchBar enc");
            macKey = Derive(key, "NotchBar mac");
            listener = new TcpListener(address, 0);
            listener.Start();
            Url = "http://" + address + ":" + ((IPEndPoint)listener.LocalEndpoint).Port + "/" + token + "#" + Convert.ToBase64String(key).TrimEnd('=').Replace('+', '-').Replace('/', '_');
            var t = new Thread(Accept);
            t.IsBackground = true;
            t.Start();
        }

        // Real networks a phone could share with this laptop. Wi-Fi first, then the laptop's own hotspot.
        public static List<Network> Networks()
        {
            var list = new List<KeyValuePair<int, Network>>();
            foreach (var n in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (n.OperationalStatus != OperationalStatus.Up || n.NetworkInterfaceType == NetworkInterfaceType.Loopback ||
                    n.NetworkInterfaceType == NetworkInterfaceType.Tunnel || n.NetworkInterfaceType == NetworkInterfaceType.Ppp) continue;
                var p = n.GetIPProperties();
                bool gateway = p.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any));
                foreach (var u in p.UnicastAddresses)
                {
                    if (u.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                    string a = u.Address.ToString();
                    bool hotspot = a == "192.168.137.1";
                    if (a.StartsWith("169.254.") || (!gateway && !hotspot)) continue;
                    var net = new Network(); net.Address = u.Address; net.Name = hotspot ? "Laptop hotspot" : n.Name;
                    int rank = hotspot ? 1 : n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 ? 0 : n.Name.StartsWith("vEthernet") ? 3 : 2;
                    list.Add(new KeyValuePair<int, Network>(rank, net));
                }
            }
            return list.OrderBy(x => x.Key).Select(x => x.Value).ToList();
        }

        void Accept()
        {
            while (!stopped)
            {
                try
                {
                    var c = listener.AcceptTcpClient();
                    lock (clients) { if (stopped || clients.Count >= 16) { c.Close(); continue; } clients.Add(c); }
                    var t = new Thread(() => Serve(c));
                    t.IsBackground = true;
                    t.Start();
                }
                catch (Exception ex) { if (!stopped && Problem != null) Problem("accept: " + ex.Message); if (!stopped) Thread.Sleep(200); }
            }
        }

        void Serve(TcpClient c)
        {
            try
            {
                c.ReceiveTimeout = 10000; c.SendTimeout = 60000;
                using (var s = c.GetStream()) Answer(s);
            }
            catch (IOException) { }                 // the phone went away or paused the download
            catch (ObjectDisposedException) { }
            catch (Exception ex) { if (Problem != null) Problem(ex.GetType().Name + ": " + ex.Message); }
            finally { lock (clients) clients.Remove(c); c.Close(); }
        }

        static string ReadHead(Stream s)
        {
            var b = new StringBuilder();
            while (b.Length < 16384)
            {
                int x = s.ReadByte();
                if (x < 0) return null;
                b.Append((char)x);
                if (x == '\n' && b.Length >= 4 && b.ToString(b.Length - 4, 4) == "\r\n\r\n") return b.ToString();
            }
            return null;
        }

        static void Head(Stream s, string status, string headers)
        {
            var b = Encoding.ASCII.GetBytes("HTTP/1.1 " + status + "\r\nConnection: close\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff\r\n" + headers + "\r\n");
            s.Write(b, 0, b.Length);
        }

        void Answer(Stream s)
        {
            string head = ReadHead(s);
            if (head == null) return;
            var first = head.Split(new[] { "\r\n" }, StringSplitOptions.None)[0].Split(' ');
            if (first.Length != 3 || first[0] != "GET") { Head(s, "405 Method Not Allowed", "Content-Length: 0\r\n"); return; }
            string path = first[1].Split('?')[0], root = "/" + token;
            int index;
            if (path == root || path == root + "/") { Reached = true; LastUse = DateTime.UtcNow; SendBytes(s, Encoding.UTF8.GetBytes(Page), "text/html; charset=utf-8"); return; }
            if (path == root + "/list") { SendBytes(s, Manifest(), "application/octet-stream"); return; }
            if (path.StartsWith(root + "/", StringComparison.Ordinal) &&
                int.TryParse(path.Substring(root.Length + 1), NumberStyles.None, CultureInfo.InvariantCulture, out index) && index < Files.Count)
            {
                LastUse = DateTime.UtcNow;
                SendFile(s, index);
                return;
            }
            Head(s, "404 Not Found", "Content-Length: 0\r\n");
        }

        void SendBytes(Stream s, byte[] d, string type)
        {
            Head(s, "200 OK", "Content-Type: " + type + "\r\nContent-Length: " + d.Length + "\r\n");
            s.Write(d, 0, d.Length);
        }

        // Names and sizes, sealed like a file, so the Wi-Fi does not even see what is shared.
        byte[] Manifest()
        {
            var b = new StringBuilder("[");
            foreach (var f in Files)
            {
                var i = new FileInfo(f);
                if (b.Length > 1) b.Append(',');
                b.Append("{\"n\":\"");
                foreach (char c in i.Name) { if (c == '"' || c == '\\') b.Append('\\').Append(c); else if (c < ' ') b.Append("\\u").Append(((int)c).ToString("x4")); else b.Append(c); }
                b.Append("\",\"s\":").Append(i.Exists ? i.Length : -1).Append('}');
            }
            byte[] json = Encoding.UTF8.GetBytes(b.Append(']').ToString());
            using (var seal = new Sealer(encKey, macKey)) return seal.Seal(ListId, 0, true, json, json.Length);
        }

        void SendFile(Stream s, int index)
        {
            string file = Files[index];
            FileStream f;
            try { f = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); }
            catch (Exception ex)
            {
                if (Problem != null) Problem("open: " + ex.Message);
                Head(s, "404 Not Found", "Content-Length: 0\r\n");
                return;
            }
            using (f)
            using (var seal = new Sealer(encKey, macKey))
            {
                long size = f.Length, count = Math.Max(1, (size + Chunk - 1) / Chunk);
                Head(s, "200 OK", "Content-Type: application/octet-stream\r\nContent-Length: " + (size + 32 * count) + "\r\n");
                Interlocked.Increment(ref active);
                Current = file;
                Interlocked.Exchange(ref total, size); Interlocked.Exchange(ref sent, 0);
                try
                {
                    var buf = new byte[Chunk];
                    for (long j = 0; j < count && !stopped; j++)
                    {
                        int want = (int)Math.Min(Chunk, size - j * Chunk), got = 0, n;
                        while (got < want && (n = f.Read(buf, got, want - got)) > 0) got += n;
                        if (got < want) return;          // the file got shorter while sending: stop, the phone will say so
                        byte[] piece = seal.Seal((uint)index, j, j == count - 1, buf, got);
                        s.Write(piece, 0, piece.Length);
                        Interlocked.Add(ref sent, got);
                        LastUse = DateTime.UtcNow;
                        if (j == count - 1 && Sent != null) Sent(file);
                    }
                }
                finally { Interlocked.Decrement(ref active); }
            }
        }

        // ---- Encryption ----
        // The key is in the part of the link after "#", which the phone's browser never sends over the
        // network, so someone watching the Wi-Fi sees only scrambled bytes. Each file goes in pieces of 1 MB:
        // AES-256 in counter mode, then an HMAC-SHA256 tag over the piece's file, number, "last?" and bytes.
        // The page below checks every tag before it keeps a piece. The Mac version uses the same format.
        const int Chunk = 1048576;
        const uint ListId = 0xFFFFFFFF;

        static byte[] Derive(byte[] key, string label)
        {
            using (var h = new HMACSHA256(key)) return h.ComputeHash(Encoding.ASCII.GetBytes(label));
        }

        sealed class Sealer : IDisposable
        {
            readonly Aes aes = Aes.Create();
            readonly ICryptoTransform block;
            readonly HMACSHA256 mac;
            byte[] counters = new byte[0], stream = new byte[0];

            public Sealer(byte[] encKey, byte[] macKey)
            {
                aes.Mode = CipherMode.ECB; aes.Padding = PaddingMode.None; aes.Key = encKey;
                block = aes.CreateEncryptor();
                mac = new HMACSHA256(macKey);
            }

            public byte[] Seal(uint item, long piece, bool last, byte[] data, int length)
            {
                int blocks = (length + 15) / 16;
                if (counters.Length < blocks * 16) { counters = new byte[blocks * 16]; stream = new byte[blocks * 16]; }
                for (int b = 0; b < blocks; b++)
                {
                    int o = b * 16;
                    Big(counters, o, item); Big(counters, o + 4, (uint)(piece >> 32)); Big(counters, o + 8, (uint)piece); Big(counters, o + 12, (uint)b);
                }
                if (blocks > 0) block.TransformBlock(counters, 0, blocks * 16, stream, 0);
                var result = new byte[length + 32];
                for (int i = 0; i < length; i++) result[i] = (byte)(data[i] ^ stream[i]);
                var head = new byte[13];
                Big(head, 0, item); Big(head, 4, (uint)(piece >> 32)); Big(head, 8, (uint)piece); head[12] = (byte)(last ? 1 : 0);
                mac.Initialize();
                mac.TransformBlock(head, 0, 13, null, 0);
                mac.TransformFinalBlock(result, 0, length);
                Buffer.BlockCopy(mac.Hash, 0, result, length, 32);
                return result;
            }

            static void Big(byte[] b, int o, uint v) { b[o] = (byte)(v >> 24); b[o + 1] = (byte)(v >> 16); b[o + 2] = (byte)(v >> 8); b[o + 3] = (byte)v; }

            public void Dispose() { block.Dispose(); aes.Dispose(); mac.Dispose(); }
        }

        // What the phone opens. It downloads, checks and decrypts the files itself.
        // Written without double quotes so it can sit in this string unchanged; the Mac version has the same page.
        const string Page = @"<!doctype html><html lang=en><head><meta charset=utf-8><meta name=viewport content='width=device-width,initial-scale=1'><meta name=referrer content=no-referrer><title>NotchBar</title>
<style>
body{margin:0;background:#101114;color:#f5f5f7;font:17px/1.45 system-ui,-apple-system,'Segoe UI',sans-serif;padding:28px 20px}
h1{font-size:22px;margin:0 0 6px}p{color:#b9bcc6;margin:0 0 16px}.ok{color:#8fd19e;font-size:14px}
.f{display:block;box-sizing:border-box;width:100%;text-align:left;background:#24262c;color:inherit;border:0;border-radius:16px;padding:18px;margin:12px 0;font:inherit;overflow-wrap:anywhere;text-decoration:none}
.f small{display:block;color:#b9bcc6;margin-top:4px;font-size:14px}
.f.save{background:#f5f5f7;color:#111;font-weight:600;text-align:center}
.bar{height:6px;border-radius:3px;background:#3a3d45;margin-top:12px;overflow:hidden}.bar i{display:block;height:100%;width:0;background:#fff}
</style></head><body>
<h1>Files from NotchBar</h1><p class=ok>Encrypted from the computer to this phone. Nobody else on the Wi-Fi can read them.</p>
<div id=list><p>Opening...</p></div>
<script>
(function () {
  'use strict';
  // Format (the same on Windows and Mac): the key K is in the part of the link after #, which
  // browsers never send over the network. Each file is sent in pieces of 1 MB. A piece is
  // AES-256-CTR(encKey) followed by HMAC-SHA256(macKey, item, piece number, last?, ciphertext).
  var CHUNK = 1048576, LIST = 0xFFFFFFFF;
  var list = document.getElementById('list');
  function say(t) { list.innerHTML = ''; var p = document.createElement('p'); p.textContent = t; list.appendChild(p); }

  // ---------- AES-256 (encryption only, for counter mode) ----------
  var S = new Uint8Array(256), T = [new Uint32Array(256), new Uint32Array(256), new Uint32Array(256), new Uint32Array(256)];
  (function () {
    var d = [], th = [], x, xi, x2, s, t, i;
    for (i = 0; i < 256; i++) th[(d[i] = i << 1 ^ (i >> 7) * 283) ^ i] = i;
    for (x = xi = 0; !S[x]; x ^= x2 || 1, xi = th[xi] || 1) {
      s = xi ^ xi << 1 ^ xi << 2 ^ xi << 3 ^ xi << 4;
      s = s >> 8 ^ s & 255 ^ 99;
      S[x] = s;
      x2 = d[x];
      t = d[s] * 0x101 ^ s * 0x1010100;
      for (i = 0; i < 4; i++) T[i][x] = t = t << 24 ^ t >>> 8;
    }
  })();
  function expand(key) {
    var w = new Uint32Array(60), i, t, rcon = 1;
    for (i = 0; i < 8; i++) w[i] = key[4 * i] << 24 | key[4 * i + 1] << 16 | key[4 * i + 2] << 8 | key[4 * i + 3];
    for (i = 8; i < 60; i++) {
      t = w[i - 1];
      if (i % 8 === 0 || i % 8 === 4) {
        t = S[t >>> 24] << 24 ^ S[t >> 16 & 255] << 16 ^ S[t >> 8 & 255] << 8 ^ S[t & 255];
        if (i % 8 === 0) { t = t << 8 ^ t >>> 24 ^ rcon << 24; rcon = rcon << 1 ^ (rcon >> 7) * 283; }
      }
      w[i] = w[i - 8] ^ t;
    }
    return w;
  }
  var T0 = T[0], T1 = T[1], T2 = T[2], T3 = T[3], out = new Uint32Array(4);
  function block(k, a, b, c, d) {
    a ^= k[0]; b ^= k[1]; c ^= k[2]; d ^= k[3];
    var a2, b2, c2, i, n = 4;
    for (i = 0; i < 13; i++) {
      a2 = T0[a >>> 24] ^ T1[b >> 16 & 255] ^ T2[c >> 8 & 255] ^ T3[d & 255] ^ k[n];
      b2 = T0[b >>> 24] ^ T1[c >> 16 & 255] ^ T2[d >> 8 & 255] ^ T3[a & 255] ^ k[n + 1];
      c2 = T0[c >>> 24] ^ T1[d >> 16 & 255] ^ T2[a >> 8 & 255] ^ T3[b & 255] ^ k[n + 2];
      d = T0[d >>> 24] ^ T1[a >> 16 & 255] ^ T2[b >> 8 & 255] ^ T3[c & 255] ^ k[n + 3];
      n += 4; a = a2; b = b2; c = c2;
    }
    for (i = 0; i < 4; i++) {
      out[i] = S[a >>> 24] << 24 ^ S[b >> 16 & 255] << 16 ^ S[c >> 8 & 255] << 8 ^ S[d & 255] ^ k[n++];
      a2 = a; a = b; b = c; c = d; d = a2;
    }
    return out;
  }
  function ctr(k, id, j, ct) {
    var p = new Uint8Array(ct.length), hi = Math.floor(j / 4294967296) >>> 0, lo = j >>> 0, b, o, q, w;
    for (b = 0, o = 0; o < ct.length; b++, o += 16) {
      w = block(k, id, hi, lo, b);
      for (q = 0; q < 16 && o + q < ct.length; q++) p[o + q] = ct[o + q] ^ (w[q >> 2] >>> (24 - 8 * (q & 3))) & 255;
    }
    return p;
  }

  // ---------- SHA-256 and HMAC ----------
  var KK = new Uint32Array([0x428a2f98, 0x71374491, 0xb5c0fbcf, 0xe9b5dba5, 0x3956c25b, 0x59f111f1, 0x923f82a4, 0xab1c5ed5, 0xd807aa98, 0x12835b01, 0x243185be, 0x550c7dc3, 0x72be5d74, 0x80deb1fe, 0x9bdc06a7, 0xc19bf174, 0xe49b69c1, 0xefbe4786, 0x0fc19dc6, 0x240ca1cc, 0x2de92c6f, 0x4a7484aa, 0x5cb0a9dc, 0x76f988da, 0x983e5152, 0xa831c66d, 0xb00327c8, 0xbf597fc7, 0xc6e00bf3, 0xd5a79147, 0x06ca6351, 0x14292967, 0x27b70a85, 0x2e1b2138, 0x4d2c6dfc, 0x53380d13, 0x650a7354, 0x766a0abb, 0x81c2c92e, 0x92722c85, 0xa2bfe8a1, 0xa81a664b, 0xc24b8b70, 0xc76c51a3, 0xd192e819, 0xd6990624, 0xf40e3585, 0x106aa070, 0x19a4c116, 0x1e376c08, 0x2748774c, 0x34b0bcb5, 0x391c0cb3, 0x4ed8aa4a, 0x5b9cca4f, 0x682e6ff3, 0x748f82ee, 0x78a5636f, 0x84c87814, 0x8cc70208, 0x90befffa, 0xa4506ceb, 0xbef9a3f7, 0xc67178f2]);
  var W = new Uint32Array(64);
  function sha256(m) {
    var n = m.length, len = ((n + 9 + 63) >> 6) << 6, x = new Uint8Array(len), h = new Uint32Array([0x6a09e667, 0xbb67ae85, 0x3c6ef372, 0xa54ff53a, 0x510e527f, 0x9b05688c, 0x1f83d9ab, 0x5be0cd19]);
    x.set(m); x[n] = 0x80;
    var bits = n * 8; x[len - 4] = bits >>> 24 & 255; x[len - 3] = bits >>> 16 & 255; x[len - 2] = bits >>> 8 & 255; x[len - 1] = bits & 255;
    var hb = Math.floor(n / 536870912); x[len - 8] = hb >>> 24 & 255; x[len - 7] = hb >>> 16 & 255; x[len - 6] = hb >>> 8 & 255; x[len - 5] = hb & 255;
    for (var o = 0; o < len; o += 64) {
      var i, a, b, c, d, e, f, g, k, t1, t2;
      for (i = 0; i < 16; i++) W[i] = x[o + 4 * i] << 24 | x[o + 4 * i + 1] << 16 | x[o + 4 * i + 2] << 8 | x[o + 4 * i + 3];
      for (i = 16; i < 64; i++) {
        a = W[i - 15]; b = W[i - 2];
        W[i] = ((a >>> 7 | a << 25) ^ (a >>> 18 | a << 14) ^ a >>> 3) + W[i - 16] + ((b >>> 17 | b << 15) ^ (b >>> 19 | b << 13) ^ b >>> 10) + W[i - 7];
      }
      a = h[0]; b = h[1]; c = h[2]; d = h[3]; e = h[4]; f = h[5]; g = h[6]; k = h[7];
      for (i = 0; i < 64; i++) {
        t1 = k + ((e >>> 6 | e << 26) ^ (e >>> 11 | e << 21) ^ (e >>> 25 | e << 7)) + (e & f ^ ~e & g) + KK[i] + W[i] | 0;
        t2 = ((a >>> 2 | a << 30) ^ (a >>> 13 | a << 19) ^ (a >>> 22 | a << 10)) + (a & b ^ a & c ^ b & c) | 0;
        k = g; g = f; f = e; e = d + t1 | 0; d = c; c = b; b = a; a = t1 + t2 | 0;
      }
      h[0] += a; h[1] += b; h[2] += c; h[3] += d; h[4] += e; h[5] += f; h[6] += g; h[7] += k;
    }
    var r = new Uint8Array(32);
    for (var q = 0; q < 32; q++) r[q] = h[q >> 2] >>> (24 - 8 * (q & 3)) & 255;
    return r;
  }
  function hmac(key, parts) {
    var k = new Uint8Array(64), i, n = 0, o;
    k.set(key.length > 64 ? sha256(key) : key);
    for (i = 0; i < parts.length; i++) n += parts[i].length;
    var inner = new Uint8Array(64 + n);
    for (i = 0; i < 64; i++) inner[i] = k[i] ^ 0x36;
    for (i = 0, o = 64; i < parts.length; o += parts[i].length, i++) inner.set(parts[i], o);
    var outer = new Uint8Array(96);
    for (i = 0; i < 64; i++) outer[i] = k[i] ^ 0x5c;
    outer.set(sha256(inner), 64);
    return sha256(outer);
  }
  function ascii(s) { var a = new Uint8Array(s.length); for (var i = 0; i < s.length; i++) a[i] = s.charCodeAt(i); return a; }

  // ---------- Opening pieces ----------
  var h = location.hash.replace(/^#/, '');
  if (!/^[A-Za-z0-9_-]{43}$/.test(h)) { say('Scan the code on your computer again to open these files.'); return; }
  var bin = atob(h.replace(/-/g, '+').replace(/_/g, '/') + '='), K = new Uint8Array(32);
  for (var i = 0; i < 32; i++) K[i] = bin.charCodeAt(i);
  var encKey = expand(hmac(K, [ascii('NotchBar enc')])), macKey = hmac(K, [ascii('NotchBar mac')]);
  try { history.replaceState(null, '', location.pathname); } catch (e) { }

  function open(id, j, last, piece) {
    var n = piece.length - 32;
    if (n < 0) throw new Error('short');
    var ct = piece.subarray(0, n), tag = piece.subarray(n), head = new Uint8Array(13), hi = Math.floor(j / 4294967296);
    head[0] = id >>> 24; head[1] = id >>> 16 & 255; head[2] = id >>> 8 & 255; head[3] = id & 255;
    head[4] = hi >>> 24 & 255; head[5] = hi >>> 16 & 255; head[6] = hi >>> 8 & 255; head[7] = hi & 255;
    head[8] = j >>> 24 & 255; head[9] = j >>> 16 & 255; head[10] = j >>> 8 & 255; head[11] = j & 255; head[12] = last ? 1 : 0;
    var want = hmac(macKey, [head, ct]), diff = 0;
    for (var q = 0; q < 32; q++) diff |= want[q] ^ tag[q];
    if (diff) throw new Error('changed');
    return ctr(encKey, id, j, ct);
  }
  window.NotchBarOpen = open;   // used by the tests

  var base = location.pathname.replace(/\/+$/, '');
  fetch(base + '/list', { cache: 'no-store' }).then(function (r) {
    if (!r.ok) throw new Error('gone');
    return r.arrayBuffer();
  }).then(function (b) {
    var files;
    try { files = JSON.parse(new TextDecoder().decode(open(LIST, 0, true, new Uint8Array(b)))); }
    catch (e) { say('This link does not match. Scan the code on your computer again.'); return; }
    list.innerHTML = '';
    files.forEach(function (f, n) { list.appendChild(item(f, n)); });
  }).catch(function () { say('These files are no longer shared. Send them again from your computer.'); });

  function size(b) { return b < 1048576 ? Math.max(1, Math.round(b / 1024)) + ' KB' : (b / 1048576).toFixed(1) + ' MB'; }
  function item(f, n) {
    var b = document.createElement('button'), name = document.createElement('span'), small = document.createElement('small');
    b.className = 'f'; name.textContent = f.n; b.appendChild(name); b.appendChild(small);
    if (f.s < 0) { small.textContent = 'No longer available'; b.disabled = true; return b; }
    small.textContent = size(f.s) + ', tap to download';
    b.onclick = function () { get(f, n, b, small); };
    return b;
  }
  var types = { mp4: 'video/mp4', mov: 'video/quicktime', jpg: 'image/jpeg', jpeg: 'image/jpeg', png: 'image/png', gif: 'image/gif', pdf: 'application/pdf', apk: 'application/vnd.android.package-archive', zip: 'application/zip', txt: 'text/plain' };

  function get(f, n, b, small) {
    b.disabled = true;
    var bar = document.createElement('div'), fill = document.createElement('i');
    bar.className = 'bar'; bar.appendChild(fill); b.appendChild(bar);
    var count = Math.max(1, Math.ceil(f.s / CHUNK)), j = 0, have = 0, queue = [], parts = [];
    function need() { return (j < count - 1 ? CHUNK : f.s - j * CHUNK) + 32; }
    function take(len) {
      var p = new Uint8Array(len), o = 0;
      while (o < len) {
        var c = queue[0], k = Math.min(c.length, len - o);
        p.set(c.subarray(0, k), o); o += k;
        if (k === c.length) queue.shift(); else queue[0] = c.subarray(k);
      }
      have -= len;
      return p;
    }
    function eat(bytes) {
      if (bytes && bytes.length) { queue.push(bytes); have += bytes.length; }
      while (j < count && have >= need()) {
        parts.push(open(n, j, j === count - 1, take(need())));
        j++;
        fill.style.width = Math.round(100 * j / count) + '%';
        small.textContent = 'Downloading, ' + Math.round(100 * j / count) + '%';
      }
    }
    function done() {
      if (j !== count || have !== 0) throw new Error('short');
      var ext = (f.n.split('.').pop() || '').toLowerCase();
      var url = URL.createObjectURL(new Blob(parts, { type: types[ext] || 'application/octet-stream' }));
      var a = document.createElement('a');
      a.className = 'f save'; a.href = url; a.download = f.n; a.textContent = 'Save ' + f.n;
      b.replaceWith(a);
      try { a.click(); } catch (e) { }
    }
    fetch(base + '/' + n, { cache: 'no-store' }).then(function (r) {
      if (!r.ok) throw new Error('gone');
      if (!r.body || !r.body.getReader) return r.arrayBuffer().then(function (x) { eat(new Uint8Array(x)); done(); });
      var reader = r.body.getReader();
      return (function pump() {
        return reader.read().then(function (x) { if (x.done) { done(); return; } eat(x.value); return pump(); });
      })();
    }).catch(function (e) {
      small.textContent = e && e.message === 'changed'
        ? 'Stopped: the file was changed on the way. Try again on a network you trust.'
        : 'The download stopped. Tap to try again.';
      bar.remove(); b.disabled = false;
    });
  }
})();
</script></body></html>";

        public void Dispose()
        {
            stopped = true;
            listener.Stop();
            lock (clients) foreach (var c in clients.ToList()) c.Close();
        }
    }
}
