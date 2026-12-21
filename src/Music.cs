using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace NotchBar
{
    // Two stacked pictures that cross-fade when the picture changes.
    class Fader : Grid
    {
        readonly Border[] layers = { new Border(), new Border() };
        int front;
        readonly double box;

        // With a box size, wide pictures such as video thumbnails are shown whole instead of cropped square.
        public Fader(double radius, double boxSize)
        {
            box = boxSize;
            foreach (var b in layers) { b.CornerRadius = new CornerRadius(radius); b.Opacity = 0; Children.Add(b); }
            RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
            IsHitTestVisible = false;
        }

        public void Set(ImageSource picture)
        {
            var old = layers[front];
            front = 1 - front;
            var now = layers[front];
            if (picture != null)
            {
                var b = new ImageBrush(picture); b.Stretch = Stretch.UniformToFill;
                now.Background = b;
                double shape = picture.Width / Math.Max(1, picture.Height);
                bool wide = box > 0 && shape > 1.2;
                now.Width = wide ? box : double.NaN;
                now.Height = wide ? Math.Round(box / shape) : double.NaN;
                Ui.Animate(now, OpacityProperty, 1, 550, 0);
            }
            Ui.Animate(old, OpacityProperty, 0, 550, picture == null ? 0 : 120);
        }
    }

    // One line of text that slides along to show its end when it does not fit, twice, then rests.
    class SlidingText : Canvas
    {
        readonly TextBlock text;
        readonly TranslateTransform move = new TranslateTransform();
        double shownWidth;

        public SlidingText(double size, Brush color, bool bold)
        {
            text = Ui.Text("", size, color, bold);
            text.TextTrimming = TextTrimming.None;
            text.RenderTransform = move;
            Children.Add(text);
            ClipToBounds = true; Height = Math.Ceiling(size * 1.45); Background = Brushes.Transparent;
            SizeChanged += (o, e) => { if (ActualWidth != shownWidth) Run(); };
            MouseEnter += (o, e) => Run();
        }

        public string Text
        {
            get { return text.Text; }
            set { if (text.Text == value) return; text.Text = value; Run(); }
        }

        public void Run()
        {
            shownWidth = ActualWidth;
            move.BeginAnimation(TranslateTransform.XProperty, null);
            text.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            double hidden = text.DesiredSize.Width - ActualWidth;
            if (ActualWidth < 1 || hidden < 2) return;
            double go = Math.Max(1, hidden / 32);
            var a = new DoubleAnimationUsingKeyFrames();
            double t = 0;
            Action<double, double> to = (x, seconds) => { t += seconds; a.KeyFrames.Add(new LinearDoubleKeyFrame(x, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(t)))); };
            to(0, 0); to(0, 1.6); to(-hidden, go); to(-hidden, 1.6); to(0, 0.6); to(0, 1);
            a.RepeatBehavior = new RepeatBehavior(2);
            Timeline.SetDesiredFrameRate(a, 40);
            move.BeginAnimation(TranslateTransform.XProperty, a);
        }
    }

    partial class Bar
    {
        Fader cover, coverGlow;
        TextBlock artIcon, songApp, timeNow, timeLeft, playIcon;
        SlidingText songTitle, songArtist;
        Slider seek;
        bool seeking;
        BitmapSource shownArt;

        FrameworkElement BuildMusic()
        {
            const double size = 118;
            cover = new Fader(12, size); coverGlow = new Fader(16, 0);
            shownArt = null;
            artIcon = Ui.Icon(Ui.Music, 30, Ui.Dim);
            var plate = new Border(); plate.CornerRadius = new CornerRadius(12); plate.Background = Ui.CardHi;
            var art = new Grid().Add(plate).Add(artIcon).Add(cover);
            art.Width = art.Height = size;
            var artButton = Ui.Button(art, 12, Ui.Clear, "Open the app that is playing", () => OpenPlayer(now));
            artButton.VerticalAlignment = VerticalAlignment.Top;

            songTitle = new SlidingText(15, Ui.White, true);
            songArtist = new SlidingText(12.5, Ui.Dim, false);
            songApp = Ui.Text("", 11, Ui.Dim, false);
            homeBars = new SoundBars(18);
            homeBars.HorizontalAlignment = HorizontalAlignment.Left;
            if (now.Art != null) homeBars.Tint(new SolidColorBrush(Paint.Accent(now.Art)));

            playIcon = Ui.Icon(Ui.Play, 15, Ui.Panel);
            var play = Ui.Button(playIcon, 19, Ui.White, "Play or pause", () =>
            {
                if (now.Has) { now.Position = now.Now(); now.At = DateTime.UtcNow; now.Playing = !now.Playing; RefreshMedia(); }
                media.Toggle();
            }).M(9, 0, 9, 0);
            play.Width = play.Height = 38;
            var buttons = Ui.Row(Ui.IconButton(Ui.Prev, 36, 16, Ui.Clear, "Previous", media.Previous), play, Ui.IconButton(Ui.Next, 36, 16, Ui.Clear, "Next", media.Next));
            buttons.HorizontalAlignment = HorizontalAlignment.Left; buttons.VerticalAlignment = VerticalAlignment.Bottom;
            var info = Ui.Rows("Auto", "Auto", "*", "Auto").Add(songTitle).Add(songArtist.At(1, 0))
                .Add(Ui.Columns("Auto", "*").Add(homeBars).Add(songApp.M(9, 0, 0, 0).At(0, 1)).At(2, 0)).Add(buttons.At(3, 0));
            info.Height = size;

            seek = new Slider(); seek.Maximum = 1;
            seek.PreviewMouseLeftButtonDown += (o, e) => seeking = true;
            seek.PreviewMouseLeftButtonUp += (o, e) => Dispatcher.BeginInvoke(new Action(() =>
            {
                seeking = false;
                if (now.Length <= TimeSpan.Zero) return;
                var t = TimeSpan.FromTicks((long)(now.Length.Ticks * seek.Value));
                now.Position = t; now.At = DateTime.UtcNow;
                media.Seek(t);
            }), DispatcherPriority.Background);
            timeNow = Ui.Text("", 11, Ui.Dim, false);
            timeLeft = Ui.Text("", 11, Ui.Dim, false);
            timeLeft.HorizontalAlignment = HorizontalAlignment.Right;

            var g = Ui.Rows("Auto", "*")
                .Add(Ui.Columns("Auto", "14", "*").Add(artButton).Add(info.At(0, 2)))
                .Add(Ui.Col(seek, new Grid().Add(timeNow).Add(timeLeft)).M(0, 10, 0, 0).At(1, 0));
            g.Margin = new Thickness(13, 13, 13, 8);
            return Ui.MakeCard(new Grid().Add(coverGlow).Add(g), 0);
        }

        void RefreshMedia()
        {
            if (songTitle == null || tab != "home") return;
            songTitle.Text = now.Has ? now.Title : "Nothing playing";
            songArtist.Text = now.Has ? now.Artist : "Play something to see it here";
            songApp.Text = now.Has ? now.App : "";
            homeBars.Visibility = now.Has ? Visibility.Visible : Visibility.Collapsed;
            playIcon.Text = now.Playing ? Ui.Pause : Ui.Play;
            if (shownArt != now.Art)
            {
                shownArt = now.Art;
                cover.Set(now.Art);
                coverGlow.Set(now.Art == null ? null : Backdrop(now.Art));
            }
            var pos = now.Now();
            bool timed = now.Has && now.Length > TimeSpan.Zero;
            seek.IsEnabled = timed;
            seek.Opacity = timed ? 1 : 0.4;
            if (!seeking) seek.Value = timed ? pos.TotalSeconds / now.Length.TotalSeconds : 0;
            timeNow.Text = timed ? Clock(pos) : "";
            timeLeft.Text = timed ? "-" + Clock(now.Length - pos) : "";
        }

        // The cover, blurred until only its colours are left, and dark enough for white text.
        static BitmapSource Backdrop(BitmapSource art)
        {
            try
            {
                const double n = 40;
                var s = new FormatConvertedBitmap(new TransformedBitmap(art, new ScaleTransform(n / art.PixelWidth, n / art.PixelHeight)), PixelFormats.Bgr32, null, 0);
                var px = new byte[s.PixelWidth * s.PixelHeight * 4];
                s.CopyPixels(px, s.PixelWidth * 4, 0);
                return Paint.Glass(px, s.PixelWidth, s.PixelHeight, 0, 0, 82);
            }
            catch (Exception ex) { Log.Error("cover backdrop", ex); return null; }
        }

        // Brings forward the window that is playing, or starts the app again if it has none.
        void OpenPlayer(MediaInfo m)
        {
            if (!m.Has && m.App.Length == 0) return;
            string id = m.AppId ?? "", friendly = m.App, song = m.Title;
            var all = apps.All; var pins = cfg.Pinned ?? new List<string>();
            Task.Run(() =>
            {
                List<OpenWindow> mine;
                try { mine = OpenWindows.Snapshot(all, pins).Where(w => Plays(w, id, friendly)).ToList(); }
                catch (Exception ex) { Log.Error("find player", ex); mine = new List<OpenWindow>(); }
                // With several browser windows, the one showing the song is the right one.
                var best = mine.FirstOrDefault(w => song.Length > 0 && OpenWindows.TitleOf(w.Handle).IndexOf(song, StringComparison.OrdinalIgnoreCase) >= 0) ?? mine.FirstOrDefault();
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    var app = all.FirstOrDefault(a => a.Id.Equals(id, StringComparison.OrdinalIgnoreCase)) ??
                        (friendly.Length > 0 ? all.FirstOrDefault(a => a.Name.EndsWith(friendly, StringComparison.OrdinalIgnoreCase)) : null);
                    if (best != null) { CloseBar(false); Dock.Raise(best.Handle); }
                    else if (app != null) { AppIndex.Launch(app.Id); CloseBar(false); }
                    else Log.Write("no window found for player " + id);
                }));
            });
        }

        static bool Plays(OpenWindow w, string id, string friendly)
        {
            string file = w.Exe == null ? "" : Path.GetFileName(w.Exe);
            return id.Length > 0 && (w.App.Equals(id, StringComparison.OrdinalIgnoreCase) || file.Equals(id, StringComparison.OrdinalIgnoreCase))
                || friendly.Length > 0 && w.Name != null && w.Name.EndsWith(friendly, StringComparison.OrdinalIgnoreCase);
        }
    }
}
