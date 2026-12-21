using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace NotchBar
{
    // Pure text rules, kept apart from the UI so they are easy to test.
    static class Logic
    {
        static readonly Regex Colon = new Regex(@"(?<![\d:])(\d{1,2}):([0-5]\d)(?![\d:])\s*(am|pm)?\b", RegexOptions.IgnoreCase);
        static readonly Regex Hour = new Regex(@"(?<![\d:.])(1[0-2]|0?[1-9])\s*(am|pm)\b", RegexOptions.IgnoreCase);

        // "10:00 Design review", "call mum 5pm", "gym at 6:30 pm". Null when the plan has no time.
        public static TimeSpan? PlanTime(string text)
        {
            var m = Colon.Match(text);
            int h, min = 0; string half;
            if (m.Success) { h = int.Parse(m.Groups[1].Value); min = int.Parse(m.Groups[2].Value); half = m.Groups[3].Value; }
            else
            {
                m = Hour.Match(text);
                if (!m.Success) return null;
                h = int.Parse(m.Groups[1].Value); half = m.Groups[2].Value;
            }
            if (half.Length > 0)
            {
                if (h < 1 || h > 12) return null;
                h = h % 12 + (half.ToLowerInvariant() == "pm" ? 12 : 0);
            }
            if (h > 23) return null;
            return new TimeSpan(h, min, 0);
        }

        // Dock magnification: maps a distance from the mouse to its enlarged distance. The point under the mouse never moves.
        public static double Swell(double d, double reach, double growth)
        {
            double a = Math.Min(Math.Abs(d), reach);
            double v = a + growth * (a / 2 + reach / (2 * Math.PI) * Math.Sin(Math.PI * a / reach)) + (Math.Abs(d) - a);
            return d < 0 ? -v : v;
        }

        public static readonly string[] Sites = { "YouTube", "Instagram", "X", "Reddit", "Netflix", "Facebook", "Discord" };

        public static bool IsBrowser(string exe)
        {
            return exe != null && Regex.IsMatch(exe, @"\\(chrome|msedge|firefox|brave|opera|vivaldi)\.exe$", RegexOptions.IgnoreCase);
        }

        // Part of an app id or program name, and what to call it.
        static readonly string[,] MusicApps = {
            { "spotify", "Spotify" }, { "applemusic", "Apple Music" }, { "itunes", "iTunes" }, { "amazonmusic", "Amazon Music" }, { "amazon music", "Amazon Music" },
            { "tidal", "TIDAL" }, { "deezer", "Deezer" }, { "jiosaavn", "JioSaavn" }, { "saavn", "JioSaavn" }, { "gaana", "Gaana" }, { "qobuz", "Qobuz" },
            { "zunemusic", "Media Player" }, { "musicbee", "MusicBee" }, { "foobar2000", "foobar2000" }, { "aimp", "AIMP" }, { "winamp", "Winamp" },
            { "cinhimbnkkaeohfgghhklpknlkffjgod", "YouTube Music" } };

        public static string MusicName(string id)
        {
            string l = (id ?? "").ToLowerInvariant();
            for (int i = 0; i < MusicApps.GetLength(0); i++) if (l.Contains(MusicApps[i, 0])) return MusicApps[i, 1];
            return "";
        }

        // The Start menu name catches installed web apps, whose ids say nothing. Plain browsers and YouTube never count.
        public static bool IsMusicApp(string id, string name)
        {
            return MusicName(id).Length > 0 || name != null && (MusicName(name).Length > 0 || Regex.IsMatch(name, @"\bmusic\b", RegexOptions.IgnoreCase));
        }

        public static string RunningMusicApp()
        {
            string found = "";
            foreach (var p in System.Diagnostics.Process.GetProcesses())
                using (p) if (found.Length == 0) { string n = p.ProcessName; if (!n.StartsWith("Microsoft.Media", StringComparison.OrdinalIgnoreCase) && !n.Contains("Helper")) found = MusicName(n); }
            return found;
        }

        // Which blocked site a browser window's title belongs to. Titles end with the site's name, then the browser's.
        public static string Site(string title, List<string> blocked)
        {
            if (title == null) return null;
            title = Regex.Replace(title, @"^\(\d+\+?\) ", "");      // unread count
            foreach (var s in blocked)
            {
                string n = Regex.Escape(s);
                string p = s == "X" ? @" / X( |$)" : s == "Reddit" ? @"(: r/\w+|\bReddit\b)( |$)" : "(^|[-|] )" + n + @"( [-|\u2014]|$)|\u2022 " + n + @"\b|^" + n + @"\b";
                if (Regex.IsMatch(title, p)) return s;
            }
            return null;
        }

        // Sums such as "12*(3+4)", "2^10" or "18% * 2500". Null when the text is not a sum.
        public static string Calculate(string s)
        {
            if (!Regex.IsMatch(s, @"^[\d\s.,+\-*/x×÷^%()]+$") || !Regex.IsMatch(s, @"[\d)%]\s*[+\-*/x×÷^%]")) return null;
            try
            {
                var p = new Parser(s.Replace(",", "").Replace(" ", "").Replace('x', '*').Replace('×', '*').Replace('÷', '/'));
                double v = p.All();
                if (double.IsNaN(v) || double.IsInfinity(v)) return null;
                return v.ToString("0.##########", CultureInfo.InvariantCulture);
            }
            catch (FormatException) { return null; }
        }

        class Parser
        {
            readonly string s; int i;
            public Parser(string text) { s = text; }
            char C { get { return i < s.Length ? s[i] : '\0'; } }
            public double All() { double v = Sum(); if (i < s.Length) throw new FormatException(); return v; }
            double Sum()
            {
                double v = Product();
                while (C == '+' || C == '-') { if (s[i++] == '+') v += Product(); else v -= Product(); }
                return v;
            }
            double Product()
            {
                double v = Sign();
                while (C == '*' || C == '/') { if (s[i++] == '*') v *= Sign(); else v /= Sign(); }
                return v;
            }
            double Sign()
            {
                if (C == '-') { i++; return -Sign(); }
                if (C == '+') { i++; return Sign(); }
                double v = Atom();
                if (C == '^') { i++; return Math.Pow(v, Sign()); }
                return v;
            }
            double Atom()
            {
                double v;
                if (C == '(') { i++; v = Sum(); if (C != ')') throw new FormatException(); i++; }
                else
                {
                    int a = i;
                    while (char.IsDigit(C) || C == '.') i++;
                    v = double.Parse(s.Substring(a, i - a), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);
                }
                while (C == '%') { i++; v /= 100; }
                return v;
            }
        }
    }
}
