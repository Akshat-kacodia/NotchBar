using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace NotchBar
{
    // One piece of the desktop: sits on the wallpaper behind every window and can be dragged.
    class DesktopWidget : Window
    {
        [StructLayout(LayoutKind.Sequential)] struct WINDOWPOS { public IntPtr hwnd, after; public int x, y, cx, cy; public uint flags; }

        // Almost invisible, but enough for Windows to treat the whole area as part of the widget.
        static readonly Brush Idle = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)), Hover = new SolidColorBrush(Color.FromArgb(60, 12, 12, 16));

        readonly Settings cfg;
        readonly string id;
        readonly Func<Point> home;      // default top centre
        readonly Border frame;
        IntPtr hwnd;
        bool dragging, locked;
        Native.POINT grab;
        Point from;
        double scale = 1;

        public DesktopWidget(Settings s, string name, FrameworkElement view, Func<Point> defaultSpot)
        {
            cfg = s; id = name; home = defaultSpot;
            Title = "NotchBar " + name;
            WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent; ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false; ShowActivated = false; SizeToContent = SizeToContent.WidthAndHeight;
            WindowStartupLocation = WindowStartupLocation.Manual;
            FontFamily = Ui.Font; Cursor = Cursors.SizeAll;

            frame = new Border();
            frame.CornerRadius = new CornerRadius(24); frame.Padding = new Thickness(10); frame.Background = Idle; frame.Child = view;
            Content = frame;

            MouseEnter += (o, e) => frame.Background = Hover;
            MouseLeave += (o, e) => { if (!dragging) frame.Background = Idle; };
            MouseLeftButtonDown += (o, e) =>
            {
                Native.GetCursorPos(out grab);
                from = new Point(Left, Top);
                dragging = CaptureMouse();
            };
            MouseMove += (o, e) =>
            {
                if (!dragging) return;
                Native.POINT p;
                Native.GetCursorPos(out p);
                double x = from.X + (p.X - grab.X) / scale, centre = SystemParameters.PrimaryScreenWidth / 2;
                if (Math.Abs(x + ActualWidth / 2 - centre) < 10) x = centre - ActualWidth / 2;   // snaps to the middle
                Left = x; Top = from.Y + (p.Y - grab.Y) / scale;
            };
            MouseLeftButtonUp += (o, e) => { if (dragging) ReleaseMouseCapture(); };
            LostMouseCapture += (o, e) =>
            {
                if (!dragging) return;
                dragging = false;
                if (!IsMouseOver) frame.Background = Idle;
                if (Math.Abs(Left - from.X) < 1 && Math.Abs(Top - from.Y) < 1) return;
                var spot = new Spot(); spot.X = Left + ActualWidth / 2; spot.Y = Top;
                cfg.Spots[id] = spot;
                Place();
                cfg.Save();
            };
            SizeChanged += (o, e) => { if (!dragging) Place(); };
            SourceInitialized += (o, e) =>
            {
                hwnd = new WindowInteropHelper(this).Handle;
                var src = HwndSource.FromHwnd(hwnd);
                scale = src.CompositionTarget.TransformToDevice.M11;
                src.AddHook(Hook);
                locked = !cfg.WidgetLock;
                Lock(cfg.WidgetLock);
            };
        }

        // Locked widgets let every click through to the desktop icons underneath.
        void Lock(bool on)
        {
            if (locked == on) return;
            locked = on;
            int x = Native.GetWindowLong(hwnd, Native.GWL_EXSTYLE) | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE;
            x = on ? x | Native.WS_EX_TRANSPARENT : x & ~Native.WS_EX_TRANSPARENT;
            Native.SetWindowLong(hwnd, Native.GWL_EXSTYLE, x);
            frame.Background = Idle;
        }

        IntPtr Hook(IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled)
        {
            // Nothing but SitOnDesktop may change the stacking order.
            if (msg == 0x46 && !OpenWindows.Moving)
            {
                var p = (WINDOWPOS)Marshal.PtrToStructure(l, typeof(WINDOWPOS));
                p.flags |= 4u;
                Marshal.StructureToPtr(p, l, false);
            }
            return IntPtr.Zero;
        }

        public IntPtr Handle { get { return hwnd; } }

        // Anchored by its top centre, so it stays put when its text changes width.
        public void Place()
        {
            Spot s;
            Point c = cfg.Spots.TryGetValue(id, out s) && s != null ? new Point(s.X, s.Y) : home();
            double l = SystemParameters.VirtualScreenLeft, t = SystemParameters.VirtualScreenTop;
            Left = Math.Max(l, Math.Min(l + SystemParameters.VirtualScreenWidth - ActualWidth, c.X - ActualWidth / 2));
            Top = Math.Max(t, Math.Min(t + SystemParameters.VirtualScreenHeight - ActualHeight, c.Y));
        }

        public void Tick()
        {
            if (dragging) return;
            Lock(cfg.WidgetLock);
            var s = frame.LayoutTransform as ScaleTransform;
            double k = cfg.WidgetSize / 100.0;
            if (s == null || s.ScaleX != k) { frame.LayoutTransform = new ScaleTransform(k, k); Place(); }
        }
    }

    partial class Bar
    {
        readonly Dictionary<string, DesktopWidget> widgets = new Dictionary<string, DesktopWidget>();
        TextBlock deskDate, deskClock, deskIcon, deskWeather, deskPlan;
        uint explorerRestarted;

        static void Put(TextBlock t, string s) { if (t.Text != s) t.Text = s; }

        static FrameworkElement TagBox(params UIElement[] items)
        {
            var b = new Border();
            b.Background = new SolidColorBrush(Color.FromArgb(120, 12, 12, 16)); b.CornerRadius = new CornerRadius(18);
            b.Padding = new Thickness(15, 8, 16, 9); b.Child = Ui.Row(items);
            return b;
        }

        FrameworkElement ClockView()
        {
            deskDate = Ui.Text("", 24, Ui.White, true);
            deskClock = Ui.Text("", 136, Ui.White, true).M(0, -20, 0, -12);
            deskClock.TextTrimming = TextTrimming.None;
            deskDate.HorizontalAlignment = deskClock.HorizontalAlignment = HorizontalAlignment.Center;
            var col = Ui.Col(deskDate, deskClock);
            // A fixed width keeps the window from resizing, and visibly jumping, when the minute changes.
            col.Width = 400;
            var s = new DropShadowEffect(); s.BlurRadius = 18; s.ShadowDepth = 1; s.Direction = 270; s.Opacity = 0.5;
            col.Effect = s;
            return col;
        }

        FrameworkElement WeatherView()
        {
            deskIcon = Ui.Icon(Ui.Cloud, 16, Ui.White).M(0, 0, 9, 0);
            deskWeather = Ui.Text("", 15, Ui.White, true);
            return TagBox(deskIcon, deskWeather);
        }

        FrameworkElement PlanView()
        {
            deskPlan = Ui.Text("", 15, Ui.White, true);
            deskPlan.MaxWidth = 340;
            return TagBox(Ui.Icon(Ui.Calendar, 15, Ui.Amber).M(0, 0, 9, 0), deskPlan);
        }

        // Until moved, the three sit in a column near the top centre.
        Point DeskHome(double below)
        {
            return new Point(SystemParameters.PrimaryScreenWidth / 2, SystemParameters.PrimaryScreenHeight * 0.13 + below * cfg.WidgetSize / 100.0);
        }

        // Shows, refreshes or removes the desktop widgets to match the settings.
        void UpdateWidget()
        {
            string plan = NextPlan();
            if (Wanted("clock", cfg.WidgetClock, ClockView, 0))
            {
                var now = DateTime.Now;
                bool half = CultureInfo.CurrentCulture.DateTimeFormat.ShortTimePattern.Contains("t");
                Put(deskClock, now.ToString(half ? "h:mm" : "HH:mm"));
                Put(deskDate, now.ToString("dddd, d MMMM"));
            }
            if (Wanted("weather", cfg.WidgetWeather && weather != null, WeatherView, 205))
            {
                Put(deskIcon, WeatherGlyph());
                Put(deskWeather, weather.Temp + "°  " + Weather.Describe(weather.Code));
            }
            if (Wanted("plan", cfg.WidgetPlan && plan != null, PlanView, 258)) Put(deskPlan, plan);
            foreach (var w in widgets.Values) if (!w.IsVisible) w.Show();
            SettleWidgets();
        }

        void SettleWidgets() { if (widgets.Count > 0) OpenWindows.SitOnDesktop(widgets.Values.Select(w => w.Handle).ToList()); }

        bool Wanted(string id, bool want, Func<FrameworkElement> view, double below)
        {
            DesktopWidget w;
            bool have = widgets.TryGetValue(id, out w);
            if (!want) { if (have) { widgets.Remove(id); Shut(w); } return false; }
            if (!have) widgets[id] = w = new DesktopWidget(cfg, id, view(), () => DeskHome(below));
            w.Tick();
            return true;
        }

        static void Shut(DesktopWidget w) { try { w.Close(); } catch (Exception ex) { Log.Error("widget close", ex); } }

        void DropWidget()
        {
            foreach (var w in widgets.Values.ToList()) Shut(w);
            widgets.Clear();
        }

        // The next timed plan today, otherwise today's first untimed one.
        string NextPlan()
        {
            var all = PlansOn(DateTime.Today);
            var p = all.FirstOrDefault(x => When(x) != null && When(x).Value > DateTime.Now) ?? all.FirstOrDefault(x => When(x) == null);
            return p == null ? null : p.Text;
        }
    }
}
