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
    // A tiny web server that offers only the chosen files, under a random address, until it is stopped.
    class PhoneShare : IDisposable
    {
        public class Network { public string Name; public IPAddress Address; }

        public readonly string Url;
        public readonly List<string> Files;
        readonly string token;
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
            using (var g = RandomNumberGenerator.Create()) g.GetBytes(r);
            token = Convert.ToBase64String(r).Replace('+', '-').Replace('/', '_');
            listener = new TcpListener(address, 0);
            listener.Start();
            Url = "http://" + address + ":" + ((IPEndPoint)listener.LocalEndpoint).Port + "/" + token;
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
            var lines = head.Split(new[] { "\r\n" }, StringSplitOptions.None);
            var first = lines[0].Split(' ');
            bool get = first[0] == "GET";
            if (first.Length != 3 || (!get && first[0] != "HEAD")) { Head(s, "405 Method Not Allowed", "Content-Length: 0\r\n"); return; }
            string path = first[1].Split('?')[0], root = "/" + token;
            int index = -1;
            if (path == root) index = Files.Count == 1 ? 0 : -2;
            else if (path.StartsWith(root + "/", StringComparison.Ordinal) &&
                (!int.TryParse(path.Substring(root.Length + 1), NumberStyles.None, CultureInfo.InvariantCulture, out index) || index >= Files.Count)) index = -1;
            if (index == -1) { Head(s, "404 Not Found", "Content-Length: 0\r\n"); return; }
            Reached = true; LastUse = DateTime.UtcNow;
            if (index == -2) { SendList(s, get); return; }

            string range = lines.Where(l => l.StartsWith("Range:", StringComparison.OrdinalIgnoreCase)).Select(l => l.Substring(6).Trim()).FirstOrDefault();
            SendFile(s, Files[index], range, get);
        }

        void SendList(Stream s, bool body)
        {
            var b = new StringBuilder("<!DOCTYPE html><html><head><meta charset=utf-8><meta name=viewport content='width=device-width,initial-scale=1'><title>NotchBar</title>" +
                "<style>body{font:17px system-ui,sans-serif;background:#101114;color:#f5f5f7;margin:0;padding:24px}a{display:block;background:#24262c;color:inherit;text-decoration:none;border-radius:16px;padding:18px;margin:12px 0;overflow-wrap:anywhere}small{color:#bcbfc7;display:block;margin-top:4px}</style></head><body><h2>Tap a file to download it</h2>");
            for (int i = 0; i < Files.Count; i++)
            {
                var f = new FileInfo(Files[i]);
                b.Append("<a href='/" + token + "/" + i + "'>" + WebUtility.HtmlEncode(f.Name) + "<small>" + (f.Exists ? (f.Length / 1048576.0).ToString("0.0", CultureInfo.InvariantCulture) + " MB" : "No longer available") + "</small></a>");
            }
            var d = Encoding.UTF8.GetBytes(b.Append("</body></html>").ToString());
            Head(s, "200 OK", "Content-Type: text/html; charset=utf-8\r\nContent-Length: " + d.Length + "\r\n");
            if (body) s.Write(d, 0, d.Length);
        }

        static string MimeOf(string path)
        {
            switch (Path.GetExtension(path).ToLowerInvariant())
            {
                case ".apk": return "application/vnd.android.package-archive";
                case ".mp4": return "video/mp4";
                case ".pdf": return "application/pdf";
                case ".jpg": case ".jpeg": return "image/jpeg";
                case ".png": return "image/png";
                case ".zip": return "application/zip";
                default: return "application/octet-stream";
            }
        }

        // Understands "bytes=a-b", "bytes=a-" and "bytes=-n". Anything else is answered with the whole file.
        static bool Range(string r, long size, out long from, out long to)
        {
            from = 0; to = size - 1;
            if (r == null || !r.StartsWith("bytes=") || r.Contains(",")) return false;
            var p = r.Substring(6).Split('-');
            long a, b;
            if (p.Length != 2) return false;
            if (p[0].Length == 0)
            {
                if (!long.TryParse(p[1], NumberStyles.None, CultureInfo.InvariantCulture, out b) || b == 0) return false;
                from = Math.Max(0, size - b);
                return true;
            }
            if (!long.TryParse(p[0], NumberStyles.None, CultureInfo.InvariantCulture, out a)) return false;
            from = a;
            if (p[1].Length > 0) { if (!long.TryParse(p[1], NumberStyles.None, CultureInfo.InvariantCulture, out b)) { from = 0; return false; } to = Math.Min(b, size - 1); }
            return true;
        }

        void SendFile(Stream s, string file, string wanted, bool body)
        {
            FileStream f;
            try { f = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); }
            catch (Exception ex)
            {
                if (Problem != null) Problem("open: " + ex.Message);
                Head(s, "404 Not Found", "Content-Length: 0\r\n");
                return;
            }
            using (f)
            {
                long size = f.Length, from, to;
                bool part = Range(wanted, size, out from, out to);
                if (part && (from >= size || to < from)) { Head(s, "416 Range Not Satisfiable", "Content-Range: bytes */" + size + "\r\nContent-Length: 0\r\n"); return; }
                Head(s, part ? "206 Partial Content" : "200 OK",
                    "Content-Type: " + MimeOf(file) + "\r\nAccept-Ranges: bytes\r\nContent-Length: " + (to - from + 1) + "\r\n" +
                    (part ? "Content-Range: bytes " + from + "-" + to + "/" + size + "\r\n" : "") +
                    "Content-Disposition: attachment; filename*=UTF-8''" + Uri.EscapeDataString(Path.GetFileName(file)) + "\r\n");
                if (!body) return;
                Interlocked.Increment(ref active);
                Current = file;
                Interlocked.Exchange(ref total, size); Interlocked.Exchange(ref sent, from);
                try
                {
                    f.Position = from;
                    var buf = new byte[131072];
                    long left = to - from + 1;
                    while (left > 0 && !stopped)
                    {
                        int n = f.Read(buf, 0, (int)Math.Min(buf.Length, left));
                        if (n == 0) break;
                        s.Write(buf, 0, n);
                        left -= n;
                        Interlocked.Add(ref sent, n);
                        LastUse = DateTime.UtcNow;
                    }
                    if (left == 0 && to == size - 1 && Sent != null) Sent(file);
                }
                finally { Interlocked.Decrement(ref active); }
            }
        }

        public void Dispose()
        {
            stopped = true;
            listener.Stop();
            lock (clients) foreach (var c in clients.ToList()) c.Close();
        }
    }
}
