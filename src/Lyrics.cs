using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace NotchBar
{
    class LyricLine { public TimeSpan At; public string Text; }

    class LyricMatch
    {
        public string Track, Artist;
        public double Length;
        public bool Instrumental, Timed;
        public List<LyricLine> Lines = new List<LyricLine>();
        public double Score;
    }

    // Finds lyrics on LRCLIB (lrclib.net), a free community database. Only the song's title and artist are sent.
    static class Lyrics
    {
        const RegexOptions I = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
        const string Junk = @"official|lyrics?|lyrical|videos?|audio|visuali[sz]er|4k|8k|hd|hq|uhd|remaster(ed)?( \d{4})?|full (song|video)|m/?v|out now|explicit";

        // Turns a video title into something that names only the song (and often the artist).
        public static string Clean(string title)
        {
            string s = title ?? "";
            s = Regex.Replace(s, @"[\(\[][^\)\]]*\b(" + Junk + @")\b[^\)\]]*[\)\]]", " ", I);
            s = Regex.Replace(s, @"^\s*((full|official|lyrical|lyric|video|audio|song)\s*)+[:|\-\u2013]\s*", "", I);
            var parts = Regex.Split(s, @"\s*[|\u2022]\s*").Where(p => p.Trim().Length > 0).ToArray();
            if (parts.Length > 0) s = parts[0];
            s = Regex.Replace(s, @"\s*[-\u2013:]?\s*\b((full|official|music|lyrical|lyric)\s+)+(video|audio|song)(\s+song)?\b.*$", "", I);
            s = Regex.Replace(s, @"#\w+", " ");
            s = Regex.Replace(s, @"\s+", " ").Trim(' ', '-', ':', '"', '\u2013');
            return s.Length > 0 ? s : (title ?? "").Trim();
        }

        public static string CleanArtist(string artist)
        {
            string s = Regex.Replace(artist ?? "", @"\s*-\s*Topic$|VEVO$|\s+Official$", "", I);
            return s.Trim();
        }

        static string Key(string s)
        {
            var b = new StringBuilder();
            foreach (char c in (s ?? "").Normalize(NormalizationForm.FormD).ToLowerInvariant())
            {
                var k = CharUnicodeInfo.GetUnicodeCategory(c);
                if (char.IsLetterOrDigit(c) || k == UnicodeCategory.SpacingCombiningMark) b.Append(c);
            }
            return b.ToString();
        }

        // "[01:02.50] text", with several times on one line allowed.
        public static List<LyricLine> Parse(string lrc)
        {
            var list = new List<LyricLine>();
            foreach (var raw in (lrc ?? "").Split('\n'))
            {
                var m = Regex.Match(raw.Trim(), @"^((?:\[\d{1,3}:\d{1,2}(?:[.:]\d{1,3})?\]\s*)+)(.*)$");
                if (!m.Success) continue;
                foreach (Match t in Regex.Matches(m.Groups[1].Value, @"\[(\d{1,3}):(\d{1,2})(?:[.:](\d{1,3}))?\]"))
                {
                    double sec = int.Parse(t.Groups[1].Value) * 60 + int.Parse(t.Groups[2].Value) +
                        (t.Groups[3].Success ? double.Parse("0." + t.Groups[3].Value, CultureInfo.InvariantCulture) : 0);
                    list.Add(new LyricLine { At = TimeSpan.FromSeconds(sec), Text = Regex.Replace(m.Groups[2].Value, @"<\d+:\d+(\.\d+)?>\s*", "").Trim() });
                }
            }
            return list.OrderBy(x => x.At).ToList();
        }

        // How well a result fits. Below zero means it is some other song.
        public static double Rate(LyricMatch r, string title, string artist, double seconds)
        {
            string all = Key(title + artist), name = Key(r.Track);
            // A result's own title may carry extras, such as "(feat. ...)" or "(From ...)".
            string shorter = Key(Regex.Replace(r.Track ?? "", @"[\(\[].*$|\s+-\s+.*$", ""));
            bool named = name.Length > 1 && all.Contains(name) || shorter.Length > 1 && all.Contains(shorter);
            if (!named) return -1;
            double s = 3 + Math.Min(1, shorter.Length / 12.0);
            foreach (var one in Regex.Split(r.Artist ?? "", @"\s*(?:,|&|;|\bfeat\.?|\bft\.?|\bx\b)\s*", I))
                if (Key(one).Length > 2 && all.Contains(Key(one))) { s += 3; break; }
            double off = seconds > 0 && r.Length > 0 ? Math.Abs(seconds - r.Length) : 20;
            s += off <= 3 ? 3 : off <= 12 ? 1.5 : off > 90 ? -2 : 0;
            if (r.Timed) s += 1.5;
            return s;
        }

        static T Fetch<T>(string path) where T : class
        {
            var q = (HttpWebRequest)WebRequest.Create("https://lrclib.net/api/" + path);
            q.UserAgent = "NotchBar/1.0 (personal Windows notch)";
            q.Timeout = q.ReadWriteTimeout = 9000;
            try
            {
                using (var a = q.GetResponse())
                using (var r = new StreamReader(a.GetResponseStream(), Encoding.UTF8))
                {
                    var js = new JavaScriptSerializer(); js.MaxJsonLength = int.MaxValue;
                    return js.Deserialize<T>(r.ReadToEnd());
                }
            }
            catch (WebException ex)
            {
                var a = ex.Response as HttpWebResponse;
                if (a != null && a.StatusCode == HttpStatusCode.NotFound) return null;     // simply not in the database
                throw;
            }
        }

        static object At(Dictionary<string, object> d, string k) { object o; return d.TryGetValue(k, out o) ? o : null; }

        public static List<LyricMatch> Read(List<Dictionary<string, object>> found)
        {
            var list = new List<LyricMatch>();
            foreach (var d in found ?? new List<Dictionary<string, object>>())
            {
                var m = new LyricMatch();
                m.Track = At(d, "trackName") as string ?? At(d, "name") as string ?? ""; m.Artist = At(d, "artistName") as string ?? "";
                m.Length = At(d, "duration") == null ? 0 : Convert.ToDouble(At(d, "duration"), CultureInfo.InvariantCulture);
                m.Instrumental = At(d, "instrumental") is bool && (bool)At(d, "instrumental");
                m.Lines = Parse(At(d, "syncedLyrics") as string);
                m.Timed = m.Lines.Count > 1;
                if (!m.Timed) m.Lines = ((At(d, "plainLyrics") as string) ?? "").Split('\n').Select(x => new LyricLine { Text = x.Trim() }).ToList();
                if (m.Instrumental || m.Lines.Any(l => l.Text.Length > 0)) list.Add(m);
            }
            return list;
        }

        static string Field(string name, string value) { return name + "=" + Uri.EscapeDataString(value); }

        // The song's own name, without "- 2011 Remaster" or "(feat. ...)".
        public static string Core(string title)
        {
            string s = Regex.Replace(title ?? "", @"\s*[\(\[]\s*(feat|ft|with|from)\b[^\)\]]*[\)\]]", "", I);
            s = Regex.Replace(s, @"\s+[-\u2013]\s+[^-\u2013]*\b(remaster(ed)?|remix(ed)?|mono|stereo|version|edit|mix|live|from|soundtrack|bonus track)\b.*$", "", I);
            s = Clean(s);
            return s.Trim().Length > 0 ? s.Trim() : title;
        }

        public static string FirstArtist(string artist) { return Regex.Split(CleanArtist(artist), @"\s*[,;]\s*|\s+(?:feat\.?|ft\.?)\s+", I)[0].Trim(); }

        // Best first. Empty when nothing convincing was found. Throws when the service cannot be reached.
        public static List<LyricMatch> Find(string title, string artist, string album, double seconds)
        {
            string a = CleanArtist(artist), one = FirstArtist(artist), core = Core(title);
            var good = new List<LyricMatch>();
            Action<List<Dictionary<string, object>>, double> take = (found, extra) =>
            {
                foreach (var m in Read(found))
                {
                    m.Score = Rate(m, title, a, seconds) + extra;
                    // The artist is known for certain here, so a stranger's song must at least match in length.
                    bool same = one.Length == 0 || Key(m.Artist).Contains(Key(one)) || Key(a).Contains(Key(m.Artist)) && Key(m.Artist).Length > 2;
                    if (m.Score >= 0 && (same || (seconds > 0 && Math.Abs(seconds - m.Length) <= 3))) good.Add(m);
                }
            };
            // An exact request first: same title, artist, album and length.
            if (a.Length > 0 && seconds > 0)
            {
                var hit = Fetch<Dictionary<string, object>>("get?" + Field("track_name", title) + "&" + Field("artist_name", a) + "&" + Field("album_name", album ?? "") + "&duration=" + (int)Math.Round(seconds));
                if (hit != null) take(new List<Dictionary<string, object>> { hit }, 4);
            }
            if (!good.Any(m => m.Timed))
            {
                var tries = new List<string>();
                if (one.Length > 0) tries.Add(Field("track_name", core) + "&" + Field("artist_name", one));
                tries.Add(Field("q", (core + " " + one).Trim()));
                foreach (var q in tries)
                {
                    take(Fetch<List<Dictionary<string, object>>>("search?" + q), 0);
                    if (good.Any(m => m.Timed && m.Score >= 7)) break;
                }
            }
            return good.OrderByDescending(m => m.Score).GroupBy(m => string.Join("\n", m.Lines.Take(6).Select(l => l.Text))).Select(g => g.First()).Take(8).ToList();
        }
    }
}
