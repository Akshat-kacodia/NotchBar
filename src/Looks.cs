using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace NotchBar
{
    // Colours and textures computed from pixels.
    static class Paint
    {
        // Blurred, darkened copy of what is behind the panel. Brightness is capped so white text always reads.
        public static BitmapSource Glass(byte[] px, int w, int h, int coverW, int coverH, float cap = 60)
        {
            // The pill sits in the captured area, so paint over it with the pixels just below.
            if (coverH > 0 && coverH < h)
                for (int y = 0; y < coverH; y++)
                    for (int x = Math.Max(0, (w - coverW) / 2); x < Math.Min(w, (w + coverW) / 2); x++)
                        Array.Copy(px, (coverH * w + x) * 4, px, (y * w + x) * 4, 4);

            var a = new float[w * h * 3];
            for (int i = 0; i < w * h; i++) for (int c = 0; c < 3; c++) a[i * 3 + c] = px[i * 4 + c];
            for (int pass = 0; pass < 3; pass++) a = Box(Box(a, w, h, 4, true), w, h, 4, false);

            float peak = 1;
            for (int i = 0; i < w * h; i++) peak = Math.Max(peak, Luma(a, i));
            float gain = Math.Min(cap / 97f, cap / peak);
            var o = new byte[w * h * 4];
            for (int i = 0; i < w * h; i++)
            {
                float l = Luma(a, i);
                for (int c = 0; c < 3; c++) o[i * 4 + c] = (byte)Math.Max(0, Math.Min(cap + 50, (l + (a[i * 3 + c] - l) * 1.5f) * gain + 6));
            }
            var b = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr32, null, o, w * 4);
            b.Freeze();
            return b;
        }

        static float Luma(float[] a, int i) { return a[i * 3] * 0.114f + a[i * 3 + 1] * 0.587f + a[i * 3 + 2] * 0.299f; }

        static float[] Box(float[] a, int w, int h, int r, bool across)
        {
            var o = new float[a.Length];
            int n = across ? w : h, lines = across ? h : w, step = across ? 3 : w * 3, line = across ? w * 3 : 3;
            for (int k = 0; k < lines; k++)
                for (int i = 0; i < n; i++)
                    for (int c = 0; c < 3; c++)
                    {
                        float s = 0;
                        for (int d = -r; d <= r; d++) s += a[k * line + Math.Max(0, Math.Min(n - 1, i + d)) * step + c];
                        o[k * line + i * step + c] = s / (2 * r + 1);
                    }
            return o;
        }

        // Fine grain: gives the frosted look and hides colour banding.
        public static Brush Grain()
        {
            const int n = 96;
            var rnd = new Random(7);
            var px = new byte[n * n * 4];
            for (int i = 0; i < n * n; i++)
            {
                byte alpha = (byte)rnd.Next(0, 11);
                px[i * 4] = px[i * 4 + 1] = px[i * 4 + 2] = alpha;   // premultiplied white
                px[i * 4 + 3] = alpha;
            }
            var b = new ImageBrush(BitmapSource.Create(n, n, 96, 96, PixelFormats.Pbgra32, null, px, n * 4));
            b.TileMode = TileMode.Tile; b.ViewportUnits = BrushMappingMode.Absolute; b.Viewport = new Rect(0, 0, n, n);
            b.Freeze();
            return b;
        }

        // The cover's most colourful tone, brightened. White for black-and-white covers.
        public static Color Accent(byte[] px)
        {
            double r = 0, g = 0, b = 0, total = 0;
            for (int i = 0; i + 3 < px.Length; i += 4)
            {
                double hi = Math.Max(px[i], Math.Max(px[i + 1], px[i + 2])), lo = Math.Min(px[i], Math.Min(px[i + 1], px[i + 2]));
                double weight = (hi - lo) * (hi - lo);
                b += px[i] * weight; g += px[i + 1] * weight; r += px[i + 2] * weight; total += weight;
            }
            if (total < px.Length / 4 * 300) return Colors.White;
            double k = 240 / Math.Max(1, Math.Max(r, Math.Max(g, b)));
            return Color.FromRgb(Lift(r * k), Lift(g * k), Lift(b * k));
        }

        // Keeps deep blues and reds visible on black.
        static byte Lift(double v) { return (byte)Math.Min(255, 60 + v * 0.8); }

        public static Color Accent(BitmapSource art)
        {
            try
            {
                var s = new FormatConvertedBitmap(new TransformedBitmap(art, new ScaleTransform(24.0 / art.PixelWidth, 24.0 / art.PixelHeight)), PixelFormats.Bgr32, null, 0);
                var px = new byte[s.PixelWidth * s.PixelHeight * 4];
                s.CopyPixels(px, s.PixelWidth * 4, 0);
                return Accent(px);
            }
            catch { return Colors.White; }
        }
    }

    // Little bars that follow the loudness of whatever is playing.
    class SoundBars : StackPanel
    {
        static readonly double[] Speed = { 7.1, 9.7, 6.2, 11.3, 8.4 }, Phase = { 0, 1.9, 4.1, 2.7, 5.5 }, Weight = { 0.7, 1, 0.85, 0.95, 0.65 };
        readonly double max;
        readonly double[] now = new double[5];

        public SoundBars(double height)
        {
            max = height;
            Orientation = Orientation.Horizontal; Height = height; VerticalAlignment = VerticalAlignment.Center;
            for (int i = 0; i < 5; i++)
            {
                var b = new Border();
                b.Width = 3; b.Height = 3; b.CornerRadius = new CornerRadius(1.5); b.Background = Ui.White;
                b.Margin = new Thickness(i == 0 ? 0 : 2, 0, 0, 0); b.VerticalAlignment = VerticalAlignment.Center;
                Children.Add(b);
            }
        }

        public void Tint(Brush brush) { foreach (Border b in Children) b.Background = brush; }

        public void Step(double level, double seconds)
        {
            for (int i = 0; i < 5; i++)
            {
                double target = level * Weight[i] * (0.62 + 0.38 * Math.Sin(seconds * Speed[i] + Phase[i]));
                now[i] += (target - now[i]) * (target > now[i] ? 0.65 : 0.25);
                ((Border)Children[i]).Height = 3 + (max - 3) * Math.Max(0, Math.Min(1, now[i]));
            }
        }
    }

    // The pill, its pop-ups, the glass and the album glow.
    partial class Bar
    {
        const double PopW = 310, PopH = 48;

        Border glass, glow, idleArt, popArt;
        SoundBars pillBars, homeBars;
        TextBlock pillText, pillIcon, popIcon, popTitle, popSub;
        Grid idle, pop;
        string pillState;
        DateTime popUntil = DateTime.MinValue;
        DispatcherTimer beat;
        double loudest = 0.05;
        BitmapSource colouredArt;
        string lastSong;
        bool mediaSeen, watched, lastPlugged, lowShown;
        string lastDevice;

        // Borders that always match the panel's size while it animates.
        Border Layer(Brush background)
        {
            var b = new Border();
            b.Background = background; b.CornerRadius = new CornerRadius(0, 0, 24, 24);
            b.HorizontalAlignment = HorizontalAlignment.Center; b.VerticalAlignment = VerticalAlignment.Top;
            b.IsHitTestVisible = false;
            b.SetBinding(WidthProperty, new Binding("Width") { Source = island });
            b.SetBinding(HeightProperty, new Binding("Height") { Source = island });
            return b;
        }

        void BuildLayers(Grid root)
        {
            glass = Layer(null); glass.Opacity = 0;
            RenderOptions.SetBitmapScalingMode(glass, BitmapScalingMode.HighQuality);
            var grain = Layer(Paint.Grain());
            grain.SetBinding(OpacityProperty, new Binding("Opacity") { Source = glass });
            glow = Layer(null); glow.Opacity = 0;
            var edge = Layer(null);
            edge.BorderBrush = new SolidColorBrush(Color.FromArgb(34, 255, 255, 255)); edge.BorderThickness = new Thickness(1, 0, 1, 1);
            edge.SetBinding(OpacityProperty, new Binding("Opacity") { Source = full });
            root.Add(glass).Add(grain).Add(glow).Add(edge);
        }

        Panel BuildPill()
        {
            pillIcon = Ui.Icon(Ui.Music, 12, Ui.Dim);
            idleArt = new Border(); idleArt.Width = idleArt.Height = 20; idleArt.CornerRadius = new CornerRadius(6); idleArt.Child = pillIcon;
            pillText = Ui.Text("", 12, Ui.White, true);
            pillBars = new SoundBars(16);
            idle = Ui.Columns("30", "*", "Auto").Add(idleArt).Add(pillText.M(4, 0, 10, 0).At(0, 1)).Add(pillBars.At(0, 2));
            idleArt.HorizontalAlignment = HorizontalAlignment.Left;
            idle.Width = PillW - 26; idle.Height = PillH;
            idle.HorizontalAlignment = HorizontalAlignment.Center; idle.VerticalAlignment = VerticalAlignment.Top;

            popIcon = Ui.Icon(Ui.Music, 16, Ui.White);
            popArt = new Border(); popArt.Width = popArt.Height = 32; popArt.CornerRadius = new CornerRadius(8); popArt.Child = popIcon;
            popArt.HorizontalAlignment = HorizontalAlignment.Left;
            popTitle = Ui.Text("", 13, Ui.White, true);
            popSub = Ui.Text("", 11, Ui.Dim, false);
            var words = Ui.Col(popTitle, popSub);
            words.VerticalAlignment = VerticalAlignment.Center;
            pop = Ui.Columns("44", "*").Add(popArt).Add(words.At(0, 1));
            pop.Width = PopW - 32; pop.Height = PopH; pop.Opacity = 0;
            pop.HorizontalAlignment = HorizontalAlignment.Center; pop.VerticalAlignment = VerticalAlignment.Top;

            beat = new DispatcherTimer(DispatcherPriority.Render);
            beat.Interval = TimeSpan.FromMilliseconds(42);
            beat.Tick += (o, e) => { try { Beat(); } catch (Exception ex) { beat.Stop(); Log.Error("sound bars", ex); } };
            // Lies over the tabs while the bar is open, so it must never catch clicks.
            var both = new Grid().Add(idle).Add(pop);
            both.IsHitTestVisible = false;
            return both;
        }

        // ---------- Glass ----------

        void TakeGlass(Native.RECT m)
        {
            if (!cfg.Glass) { glass.Background = null; Ui.Animate(glass, OpacityProperty, 0, 1, 0); return; }
            try
            {
                int w = (int)(W * scale), h = (int)(H * scale), sw = 98, sh = 33;
                var r = new Native.RECT();
                r.Left = (m.Left + m.Right - w) / 2; r.Top = m.Top; r.Right = r.Left + w; r.Bottom = r.Top + h;
                var px = Native.Grab(r, sw, sh);
                if (px == null) return;
                bool cover = island.ActualHeight > 1;
                var b = new ImageBrush(Paint.Glass(px, sw, sh, cover ? (int)((island.ActualWidth + 60) / 8) : 0, cover ? (int)((island.ActualHeight + 36) / 8) : 0));
                b.Stretch = Stretch.Fill;
                glass.Background = b;
                Ui.Animate(glass, OpacityProperty, 1, 260, 40);
            }
            catch (Exception ex) { Log.Error("glass", ex); }
        }

        // ---------- Music colour and motion ----------

        void OnMedia(MediaInfo i)
        {
            now = i;
            if (colouredArt != i.Art)
            {
                colouredArt = i.Art;
                Brush b = Ui.White;
                if (i.Art != null)
                {
                    var c = Paint.Accent(i.Art);
                    b = new SolidColorBrush(c); b.Freeze();
                    var g = new RadialGradientBrush(Color.FromArgb(120, (byte)(c.R * 0.6), (byte)(c.G * 0.6), (byte)(c.B * 0.6)), Color.FromArgb(0, c.R, c.G, c.B));
                    g.Center = g.GradientOrigin = new Point(0.12, 0.35); g.RadiusX = 0.62; g.RadiusY = 1.15;
                    glow.Background = g;
                }
                pillBars.Tint(b);
                if (homeBars != null) homeBars.Tint(b);
                if (open) Ui.Animate(glow, OpacityProperty, i.Art != null ? 1 : 0, 400, 0);
            }
            string song = i.Has ? i.Title + "|" + i.Artist : null;
            if (mediaSeen && song != null && i.Playing && song != lastSong) Pop(Ui.Music, i.Title, i.Artist.Length > 0 ? i.Artist : i.App, true);
            else if (popIsSong && i.Art != null) SetArt(popArt, popIcon, i.Art);
            if (i.Playing || !mediaSeen) lastSong = song;
            mediaSeen = true;
            if (open) RefreshMedia();
        }

        static void SetArt(Border box, TextBlock fallback, BitmapSource art)
        {
            if (art == null) { box.Background = null; fallback.Visibility = Visibility.Visible; return; }
            var old = box.Background as ImageBrush;
            if (old == null || old.ImageSource != art) { var b = new ImageBrush(art); b.Stretch = Stretch.UniformToFill; box.Background = b; }
            fallback.Visibility = Visibility.Hidden;
        }

        // The bars redraw only while something is playing and they are on screen.
        void UpdateBeat()
        {
            bool on = now.Playing && now.Has && ((open && tab == "home") || (!open && pillState == "idle" && !RecordBusy));
            if (on == beat.IsEnabled) return;
            if (on) { beat.Start(); return; }
            beat.Stop();
            Volume.CloseMeter();
            for (int i = 0; i < 12; i++) { pillBars.Step(0, 0); if (homeBars != null) homeBars.Step(0, 0); }
        }

        void Beat()
        {
            double peak = Volume.Peak();
            // Scale to the recent loudest moment so quiet and loud tracks both fill the bars.
            loudest = Math.Max(0.02, Math.Max(peak, loudest * 0.995));
            double level = peak < 0.001 ? 0 : Math.Pow(peak / loudest, 1.4), t = Environment.TickCount / 1000.0;
            if (open) { if (homeBars != null) homeBars.Step(level, t); }
            else pillBars.Step(level, t);
        }

        // ---------- Pop-ups ----------

        bool popIsSong;

        void Pop(string glyph, string head, string sub, bool song)
        {
            if (!cfg.Popups || open) return;
            if (Native.FullscreenApp(Native.Monitor(CentreOf(monitor)))) return;
            popIsSong = song;
            popIcon.Text = glyph;
            SetArt(popArt, popIcon, song ? now.Art : null);
            popSub.Visibility = string.IsNullOrEmpty(sub) ? Visibility.Collapsed : Visibility.Visible;
            popTitle.Text = head; popSub.Text = sub ?? "";
            popUntil = DateTime.UtcNow.AddMilliseconds(2800);
            UpdatePill();
        }

        void UpdatePill()
        {
            if (open) return;
            bool timer = focusEnd != null || focusLeft != null;
            string want = DateTime.UtcNow < popUntil ? "pop" : RecordBusy || (cfg.ShowPill && (timer || (now.Has && now.Playing))) ? "idle" : "none";
            if (want != "none" && Native.FullscreenApp(Native.Monitor(CentreOf(monitor)))) want = "none";
            media.Active = cfg.ShowPill || cfg.Popups;
            if (RecordBusy)
            {
                SetArt(idleArt, pillIcon, null);
                pillIcon.Text = Ui.Record; pillIcon.Foreground = Ui.Red;
                pillText.Text = RecordText();
            }
            else if (timer)
            {
                SetArt(idleArt, pillIcon, null);
                pillIcon.Text = Ui.Timer; pillIcon.Foreground = onBreak ? Ui.Green : Ui.Amber;
                pillText.Text = Clock(FocusRemaining()) + (focusEnd == null ? "  paused" : onBreak ? "  break" : string.IsNullOrEmpty(cfg.FocusTask) ? "" : "  " + cfg.FocusTask);
            }
            else
            {
                SetArt(idleArt, pillIcon, now.Art);
                pillIcon.Text = Ui.Music; pillIcon.Foreground = Ui.Dim; pillText.Text = now.Title;
            }
            pillBars.Visibility = now.Has && now.Playing && !RecordBusy ? Visibility.Visible : Visibility.Collapsed;
            if (pillState != want)
            {
                pillState = want;
                if (want == "none")
                {
                    Ui.Animate(island, WidthProperty, PillW, 240, 0);
                    Ui.Animate(island, HeightProperty, 0, 240, 0);
                }
                else
                {
                    Ui.Spring(island, WidthProperty, want == "pop" ? PopW : PillW, 380);
                    Ui.Spring(island, HeightProperty, want == "pop" ? PopH : PillH, 380);
                }
                Ui.Animate(pill, OpacityProperty, want == "none" ? 0 : 1, 140, 0);
                Ui.Animate(idle, OpacityProperty, want == "idle" ? 1 : 0, 140, want == "idle" ? 80 : 0);
                Ui.Animate(pop, OpacityProperty, want == "pop" ? 1 : 0, 140, want == "pop" ? 80 : 0);
            }
            UpdateBeat();
        }

        // Notices output device and charger changes. Volume is left to Windows, which shows its own.
        void Watch()
        {
            string device = Volume.DeviceId();
            bool plugged;
            int battery = Sys.Battery(out plugged);
            if (watched)
            {
                if (device != null && device != lastDevice)
                {
                    string name = Volume.DeviceName();
                    if (!string.IsNullOrEmpty(name)) Pop(Ui.Headphones, name, "Sound output", false);
                }
                if (battery >= 0 && plugged != lastPlugged)
                    Pop(plugged ? Ui.Bolt : Ui.BatteryGlyph, plugged ? "Charger connected" : "On battery", battery + "% charged", false);
                else if (battery >= 0 && battery <= 20 && !plugged && !lowShown)
                {
                    lowShown = true;
                    Pop(Ui.BatteryGlyph, "Battery low", battery + "% left", false);
                }
            }
            if (plugged || battery > 25) lowShown = false;
            if (device != null) lastDevice = device;
            lastPlugged = plugged; watched = true;
            if (pillState == "pop") UpdatePill();
        }
    }
}
