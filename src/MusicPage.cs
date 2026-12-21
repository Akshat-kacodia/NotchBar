using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace NotchBar
{
    // Lyrics that move by themselves, with the current line bright and centred.
    class LyricsView : Canvas
    {
        readonly StackPanel panel = new StackPanel();
        readonly TranslateTransform move = new TranslateTransform();
        List<LyricLine> lines = new List<LyricLine>();
        bool timed;
        int current = -1;
        double top;
        DateTime handsOff = DateTime.MinValue;      // the user scrolled, so leave it alone for a while
        public event Action<TimeSpan> Clicked;

        public LyricsView()
        {
            ClipToBounds = true; Background = Brushes.Transparent;
            panel.RenderTransform = move;
            Children.Add(panel);
            var fade = new LinearGradientBrush(); fade.StartPoint = new Point(0, 0); fade.EndPoint = new Point(0, 1);
            fade.GradientStops.Add(new GradientStop(Colors.Transparent, 0)); fade.GradientStops.Add(new GradientStop(Colors.Black, 0.2));
            fade.GradientStops.Add(new GradientStop(Colors.Black, 0.8)); fade.GradientStops.Add(new GradientStop(Colors.Transparent, 1));
            OpacityMask = fade;
            SizeChanged += (o, e) => { panel.Width = ActualWidth; Dispatcher.BeginInvoke(new Action(() => Centre(true)), DispatcherPriority.Loaded); };
            MouseWheel += (o, e) =>
            {
                e.Handled = true;
                handsOff = DateTime.UtcNow.AddSeconds(4);
                Slide(top + e.Delta * 0.6, 160);
            };
        }

        public void Set(LyricMatch m)
        {
            lines = m.Lines; timed = m.Timed; current = -1; handsOff = DateTime.MinValue;
            panel.Children.Clear();
            foreach (var l in lines)
            {
                var line = l;
                var t = Ui.Text(l.Text.Length > 0 ? l.Text : timed ? "\u266A" : " ", timed ? 18 : 15, Ui.White, timed);
                t.TextWrapping = TextWrapping.Wrap; t.TextTrimming = TextTrimming.None;
                t.Margin = new Thickness(0, timed ? 5 : 2, 10, timed ? 5 : 2);
                t.Opacity = timed ? 0.38 : 0.92;
                if (timed)
                {
                    t.Cursor = Cursors.Hand; t.Background = Brushes.Transparent;
                    t.MouseLeftButtonUp += (o, e) => { handsOff = DateTime.MinValue; if (Clicked != null) Clicked(line.At); };
                }
                panel.Children.Add(t);
            }
            Dispatcher.BeginInvoke(new Action(() => Centre(true)), DispatcherPriority.Loaded);
        }

        public void Follow(TimeSpan at)
        {
            if (!timed || lines.Count == 0) return;
            int i = lines.FindLastIndex(l => l.At <= at);
            bool back = handsOff != DateTime.MinValue && DateTime.UtcNow > handsOff;
            if (i == current && !back) return;
            if (back) handsOff = DateTime.MinValue;
            if (i != current)
            {
                if (current >= 0 && current < panel.Children.Count) Ui.Animate((FrameworkElement)panel.Children[current], OpacityProperty, 0.38, 260, 0);
                current = i;
                if (i >= 0) Ui.Animate((FrameworkElement)panel.Children[i], OpacityProperty, 1, 200, 0);
            }
            if (handsOff == DateTime.MinValue) Centre(false);
        }

        void Centre(bool jump)
        {
            if (panel.Children.Count == 0 || ActualHeight < 1) return;
            double y = 0;
            if (timed)
            {
                var slot = LayoutInformation.GetLayoutSlot((FrameworkElement)panel.Children[Math.Max(0, current)]);
                y = ActualHeight / 2 - (slot.Top + slot.Height / 2);
            }
            else y = 14;
            Slide(y, jump ? 1 : 420);
        }

        void Slide(double y, int ms)
        {
            // Timed lyrics may rest anywhere from first line centred to last line centred; plain ones stay within their ends.
            double least = timed ? ActualHeight / 2 - panel.ActualHeight : Math.Min(14, ActualHeight - panel.ActualHeight - 14);
            top = Math.Max(least, Math.Min(timed ? ActualHeight / 2 : 14, y));
            var a = new System.Windows.Media.Animation.DoubleAnimation(top, TimeSpan.FromMilliseconds(ms));
            var ease = new System.Windows.Media.Animation.CubicEase(); ease.EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut;
            a.EasingFunction = ease;
            move.BeginAnimation(TranslateTransform.YProperty, a);
        }
    }

    // The Music tab: only for music apps such as Spotify, with full controls and lyrics.
    partial class Bar
    {
        Fader mCover, mBack;
        SlidingText mTitle, mArtist;
        TextBlock mPlay, mNow, mLeft, mNote;
        Slider mSeek;
        bool mSeeking;
        Button mShuffle, mRepeat, mBackTen, mOnTen, mOther, mEarlier, mLater, mSwitch;
        Panel mTools;
        LyricsView mLyrics;
        System.Windows.Media.Imaging.BitmapSource mArt;
        DispatcherTimer lyricClock;

        string lyricSong;
        List<LyricMatch> matches = new List<LyricMatch>();
        int matchIndex;
        double lyricShift;      // seconds; positive shows lines earlier

        MediaInfo tune = new MediaInfo();       // what the music app is playing, which may differ from "now"

        // A music app is playing, paused, or simply open.
        bool MusicHere { get { return tune.Has || tune.App.Length > 0; } }

        void OnTune(MediaInfo i)
        {
            tune = i;
            tabs["music"].Visibility = MusicHere ? Visibility.Visible : Visibility.Collapsed;
            if (open && tab == "music") RefreshMusic();
        }

        FrameworkElement BuildMusicPage()
        {
            const double size = 76;
            mArt = null; lyricSong = null;
            mCover = new Fader(10, size); mBack = new Fader(16, 0);
            var plate = new Border(); plate.CornerRadius = new CornerRadius(10); plate.Background = Ui.CardHi;
            var art = new Grid().Add(plate).Add(Ui.Icon(Ui.Music, 24, Ui.Dim)).Add(mCover);
            art.Width = art.Height = size;
            var artButton = Ui.Button(art, 10, Ui.Clear, "Open the music app", () => OpenPlayer(tune));
            mTitle = new SlidingText(16, Ui.White, true); mArtist = new SlidingText(12.5, Ui.Dim, false);
            var names = Ui.Col(mTitle, mArtist); names.VerticalAlignment = VerticalAlignment.Center;

            mSeek = new Slider(); mSeek.Maximum = 1;
            mSeek.PreviewMouseLeftButtonDown += (o, e) => mSeeking = true;
            mSeek.PreviewMouseLeftButtonUp += (o, e) => Dispatcher.BeginInvoke(new Action(() => { mSeeking = false; if (tune.Length > TimeSpan.Zero) SeekTo(TimeSpan.FromTicks((long)(tune.Length.Ticks * mSeek.Value))); }), DispatcherPriority.Background);
            mNow = Ui.Text("", 11, Ui.Dim, false); mLeft = Ui.Text("", 11, Ui.Dim, false); mLeft.HorizontalAlignment = HorizontalAlignment.Right;

            mPlay = Ui.Icon(Ui.Play, 15, Ui.Panel);
            var play = Ui.Button(mPlay, 18, Ui.White, "Play or pause", () =>
            {
                tune.Position = tune.Now(); tune.At = DateTime.UtcNow; tune.Playing = !tune.Playing;
                RefreshMusic();
                media.Music("TryTogglePlayPauseAsync");
            }).M(5, 0, 5, 0);
            play.Width = play.Height = 36;
            mShuffle = Ui.IconButton(Ui.Shuffle, 30, 14, Ui.Clear, "Shuffle", () => { tune.Shuffle = !tune.Shuffle; media.Music("TryChangeShuffleActiveAsync", tune.Shuffle); RefreshMusic(); });
            mRepeat = Ui.IconButton(Ui.RepeatAll, 30, 14, Ui.Clear, "Repeat", () => { tune.Repeat = tune.Repeat == 0 ? 2 : tune.Repeat == 2 ? 1 : 0; media.Music("TryChangeAutoRepeatModeAsync", tune.Repeat); RefreshMusic(); });
            mBackTen = Skip("-10", "Back 10 seconds", -10); mOnTen = Skip("+10", "Forward 10 seconds", 10);
            var keys = Ui.Row(mShuffle, mBackTen, Ui.IconButton(Ui.Prev, 32, 15, Ui.Clear, "Previous", () => media.Music("TrySkipPreviousAsync")), play,
                Ui.IconButton(Ui.Next, 32, 15, Ui.Clear, "Next", () => media.Music("TrySkipNextAsync")), mOnTen, mRepeat);
            keys.HorizontalAlignment = HorizontalAlignment.Center; keys.VerticalAlignment = VerticalAlignment.Bottom;
            var left = Ui.Rows("Auto", "Auto", "*")
                .Add(Ui.Columns("Auto", "13", "*").Add(artButton).Add(names.At(0, 2)))
                .Add(Ui.Col(mSeek, new Grid().Add(mNow).Add(mLeft)).M(0, 6, 0, 0).At(1, 0)).Add(keys.At(2, 0));

            mLyrics = new LyricsView();
            mLyrics.Clicked += t => SeekTo(t - TimeSpan.FromSeconds(lyricShift));
            mNote = Ui.Text("", 14, Ui.Dim, false); mNote.TextWrapping = TextWrapping.Wrap;
            mOther = Ui.TextButton("Wrong lyrics?", "Try the next match", () => { matchIndex = (matchIndex + 1) % matches.Count; lyricShift = 0; ShowMatch(); });
            mEarlier = Ui.TextButton("Too late", "Show lines half a second sooner", () => ShiftLyrics(0.5));
            mLater = Ui.TextButton("Too early", "Show lines half a second later", () => ShiftLyrics(-0.5));
            mSwitch = Ui.TextButton("", "Lyrics come from lrclib.net, which receives the song's title and artist", () => { cfg.Lyrics = !cfg.Lyrics; cfg.Save(); lyricSong = null; EnsureLyrics(); });
            mTools = Ui.Row(mOther.M(0, 0, 5, 0), mEarlier.M(0, 0, 5, 0), mLater.M(0, 0, 5, 0), mSwitch);
            mTools.HorizontalAlignment = HorizontalAlignment.Right; mTools.VerticalAlignment = VerticalAlignment.Bottom; mTools.Visibility = Visibility.Hidden;
            foreach (Button b in mTools.Children) b.Background = Ui.Solid;
            var right = new Grid().Add(mLyrics).Add(mNote).Add(mTools);
            right.Background = Brushes.Transparent;
            right.MouseEnter += (o, e) => mTools.Visibility = Visibility.Visible;
            right.MouseLeave += (o, e) => mTools.Visibility = !cfg.Lyrics ? Visibility.Visible : Visibility.Hidden;

            var g = Ui.Columns("290", "24", "*").Add(left).Add(right.At(0, 2));
            g.Margin = new Thickness(14, 12, 14, 10);
            if (lyricClock == null)
            {
                lyricClock = new DispatcherTimer(DispatcherPriority.Background);
                lyricClock.Interval = TimeSpan.FromMilliseconds(120);
                lyricClock.Tick += (o, e) => { if (!open || tab != "music" || !tune.Playing) lyricClock.Stop(); else FollowLyrics(); };
            }
            RefreshMusic();
            return Ui.MakeCard(new Grid().Add(mBack).Add(g), 0);
        }

        Button Skip(string text, string tip, int seconds)
        {
            var b = Ui.Button(Ui.Text(text, 11, Ui.White, true), 15, Ui.Clear, tip, () => SeekTo(tune.Now() + TimeSpan.FromSeconds(seconds)));
            ((TextBlock)b.Content).HorizontalAlignment = HorizontalAlignment.Center;
            b.Width = 34; b.Height = 30;
            return b;
        }

        void SeekTo(TimeSpan t)
        {
            if (t < TimeSpan.Zero) t = TimeSpan.Zero;
            if (tune.Length > TimeSpan.Zero && t > tune.Length) t = tune.Length;
            tune.Position = t; tune.At = DateTime.UtcNow;
            media.Music("TryChangePlaybackPositionAsync", t.Ticks);
            FollowLyrics();
            RefreshMusic();
        }

        void FollowLyrics() { if (mLyrics != null) mLyrics.Follow(tune.Now() + TimeSpan.FromSeconds(lyricShift)); }

        void ShiftLyrics(double s) { lyricShift += s; FollowLyrics(); }

        static void Lit(Button b, bool on)
        {
            b.Background = on ? Ui.White : Ui.Clear;
            ((TextBlock)b.Content).Foreground = on ? Ui.Panel : Ui.White;
        }

        void RefreshMusic()
        {
            if (mTitle == null || tab != "music") return;
            mTitle.Text = tune.Has ? tune.Title : MusicHere ? tune.App + " is open" : "No music app open";
            mArtist.Text = !tune.Has ? MusicHere ? "Press play there and the song appears here" : "Open Spotify or another music app" : tune.Artist + (tune.Album.Length > 0 && tune.Album != tune.Title ? "  \u2022  " + tune.Album : "");
            mPlay.Text = tune.Playing ? Ui.Pause : Ui.Play;
            if (mArt != tune.Art) { mArt = tune.Art; mCover.Set(tune.Art); mBack.Set(tune.Art == null ? null : Backdrop(tune.Art)); }
            var pos = tune.Now();
            bool timed = tune.Has && tune.Length > TimeSpan.Zero;
            mSeek.IsEnabled = timed; mSeek.Opacity = timed ? 1 : 0.4;
            if (!mSeeking) mSeek.Value = timed ? pos.TotalSeconds / tune.Length.TotalSeconds : 0;
            mNow.Text = timed ? Clock(pos) : ""; mLeft.Text = timed ? "-" + Clock(tune.Length - pos) : "";
            // Buttons appear only when the player supports them.
            mShuffle.Visibility = tune.CanShuffle ? Visibility.Visible : Visibility.Collapsed;
            mRepeat.Visibility = tune.CanRepeat ? Visibility.Visible : Visibility.Collapsed;
            mBackTen.Visibility = mOnTen.Visibility = timed && tune.CanSeek ? Visibility.Visible : Visibility.Collapsed;
            ((TextBlock)mRepeat.Content).Text = tune.Repeat == 1 ? Ui.RepeatOne : Ui.RepeatAll;
            Lit(mShuffle, tune.Shuffle); Lit(mRepeat, tune.Repeat != 0);
            EnsureLyrics();
            FollowLyrics();
            if (tune.Playing && open && !lyricClock.IsEnabled) lyricClock.Start();
        }

        // ---------- Finding lyrics ----------

        void LyricNote(string text)
        {
            mNote.Text = text;
            mNote.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Hidden;
            mLyrics.Visibility = text.Length > 0 ? Visibility.Hidden : Visibility.Visible;
            bool lines = text.Length == 0, timed = lines && matches.Count > 0 && matches[matchIndex].Timed;
            mOther.Visibility = matches.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
            mEarlier.Visibility = mLater.Visibility = timed ? Visibility.Visible : Visibility.Collapsed;
            ((TextBlock)mSwitch.Content).Text = cfg.Lyrics ? "Turn off lyrics" : "Turn on lyrics";
            if (!cfg.Lyrics) mTools.Visibility = Visibility.Visible;
        }

        void EnsureLyrics()
        {
            string song = tune.Has ? tune.Title + "\n" + tune.Artist + "\n" + cfg.Lyrics : "";
            if (song == lyricSong) return;
            lyricSong = song; matches = new List<LyricMatch>(); matchIndex = 0; lyricShift = 0;
            if (!tune.Has) { LyricNote("Lyrics will appear here."); return; }
            if (!cfg.Lyrics) { LyricNote("Lyrics are off."); return; }
            LyricNote("Looking for lyrics");
            // The length often arrives a moment after the title, and helps to pick the right version.
            Later(900, () =>
            {
                if (song != lyricSong) return;
                if (tune.Length.TotalMinutes > 15) { LyricNote("This looks too long to be a song, so no lyrics were looked up."); return; }
                if (tune.Title.StartsWith("Advertisement", StringComparison.OrdinalIgnoreCase) || (tune.Artist.Length == 0 && tune.App == "Spotify")) { LyricNote("Lyrics will be back after the ad."); return; }
                string title = tune.Title, artist = tune.Artist, album = tune.Album; double seconds = tune.Length.TotalSeconds;
                Task.Run(() =>
                {
                    List<LyricMatch> found = null;
                    try { found = Lyrics.Find(title, artist, album, seconds); Log.Write("lyrics: " + found.Count + " match(es)" + (found.Count > 0 ? ", best " + found[0].Score.ToString("0.0") + (found[0].Timed ? ", timed" : ", plain") : "") + ", song " + (int)seconds + "s"); }
                    catch (Exception ex) { Log.Error("lyrics", ex); }
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        if (song != lyricSong) return;
                        if (found == null) { LyricNote("Lyrics couldn't be loaded. Trying again shortly."); Later(15000, () => { if (song == lyricSong && open && tab == "music") lyricSong = null; }); return; }
                        matches = found;
                        if (found.Count == 0) LyricNote("No lyrics found for this one."); else ShowMatch();
                    }));
                });
            });
        }

        void ShowMatch()
        {
            var m = matches[matchIndex];
            if (m.Instrumental && !m.Lines.Any(l => l.Text.Length > 0)) { LyricNote("This one is instrumental."); return; }
            mLyrics.Set(m);
            LyricNote("");
            FollowLyrics();
        }
    }
}
