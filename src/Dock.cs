using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace NotchBar
{
    // An open window and the app it belongs to: an app id from the Start menu, or the program's path when no app matches.
    class OpenWindow { public IntPtr Handle; public string App, Name, Exe; public bool IsPath; }

    static class OpenWindows
    {
        delegate bool EnumProc(IntPtr h, IntPtr l);
        [StructLayout(LayoutKind.Sequential)] struct PropKey { public Guid Id; public uint Pid; }
        [StructLayout(LayoutKind.Sequential)] struct PropValue { public ushort Type, R1, R2, R3; public IntPtr P, P2; }
        [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IStore { void GetCount(out uint n); void GetAt(uint i, out PropKey k); [PreserveSig] int GetValue(ref PropKey k, out PropValue v); }

        [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc f, IntPtr l);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")] public static extern bool ShowWindowAsync(IntPtr h, int cmd);
        [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h, uint cmd);
        [DllImport("user32.dll")] static extern int GetWindowTextLength(IntPtr h);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int a, out int v, int size);
        [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int a, out Native.RECT v, int size);
        [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageName(IntPtr p, uint flags, StringBuilder s, ref uint n);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern int GetApplicationUserModelId(IntPtr p, ref uint n, StringBuilder s);
        [DllImport("shell32.dll")] static extern int SHGetPropertyStoreForWindow(IntPtr h, ref Guid iid, out IStore store);
        [DllImport("ole32.dll")] static extern int PropVariantClear(ref PropValue v);

        class Known { public OpenWindow Win; public DateTime First, Checked; public uint Pid; }
        static readonly Dictionary<IntPtr, Known> known = new Dictionary<IntPtr, Known>();
        static readonly Dictionary<string, string> descriptions = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        // Every window the taskbar would show, front to back. Called from one background thread only.
        public static List<OpenWindow> List(List<AppEntry> apps, List<string> pinned)
        {
            var handles = new List<IntPtr>();
            EnumWindows((h, l) => { if (Counts(h)) handles.Add(h); return true; }, IntPtr.Zero);
            foreach (var gone in known.Keys.Except(handles).ToList()) known.Remove(gone);
            var list = new List<OpenWindow>();
            foreach (var h in handles)
            {
                Known k;
                uint pid;
                GetWindowThreadProcessId(h, out pid);
                if (!known.TryGetValue(h, out k) || k.Pid != pid) known[h] = k = new Known { First = DateTime.UtcNow, Pid = pid };
                // Apps can name themselves a moment after their window appears, so look again for a while.
                bool young = (k.Checked - k.First).TotalSeconds < 8 && (DateTime.UtcNow - k.Checked).TotalSeconds > 1;
                if (k.Checked == DateTime.MinValue || young) { k.Win = Identify(h, pid, apps, pinned); k.Checked = DateTime.UtcNow; }
                if (k.Win != null) list.Add(k.Win);
            }
            return list;
        }

        // A fresh look at every open window, from any thread.
        public static List<OpenWindow> Snapshot(List<AppEntry> apps, List<string> pinned)
        {
            var list = new List<OpenWindow>();
            EnumWindows((h, l) => { if (Counts(h)) { var w = WhoIs(h, apps, pinned); if (w != null) list.Add(w); } return true; }, IntPtr.Zero);
            return list;
        }

        // For one window, from any thread.
        public static OpenWindow WhoIs(IntPtr h, List<AppEntry> apps, List<string> pinned)
        {
            uint pid;
            GetWindowThreadProcessId(h, out pid);
            return Identify(h, pid, apps, pinned);
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
        public static string TitleOf(IntPtr h) { var s = new StringBuilder(512); GetWindowText(h, s, 512); return s.ToString(); }

        // Keeps the given windows directly above the desktop and below everything else, moving them only when they are
        // out of place. Win+D raises the desktop over other windows, so its position has to be checked, not assumed.
        public static void SitOnDesktop(List<IntPtr> mine)
        {
            var order = new List<IntPtr>();
            EnumWindows((h, l) => { if (IsWindowVisible(h)) order.Add(h); return true; }, IntPtr.Zero);
            int desk = order.FindIndex(IsDesktop);
            if (desk < 0) return;
            bool moved = false;
            // If Windows keeps undoing the move, try only now and then rather than flicker.
            if (retries > 10 && ++retries % 25 != 0) return;
            foreach (var w in mine)
            {
                int at = order.IndexOf(w);
                if (at < 0) continue;
                bool good = at < desk;
                for (int i = at + 1; i < desk && good; i++) good = mine.Contains(order[i]) || !Counts(order[i]);
                if (good) continue;
                int above = desk - 1;
                while (above >= 0 && mine.Contains(order[above])) above--;
                moved = Moving = true;
                try { Native.SetWindowPos(w, above >= 0 ? order[above] : IntPtr.Zero, 0, 0, 0, 0, 0x13); }
                finally { Moving = false; }
            }
            if (!moved) retries = 0;
            else if (++retries == 11) Log.Write("desktop widgets are being pushed out of place");
        }

        public static bool Moving;
        static int retries;

        static bool IsDesktop(IntPtr h)
        {
            var sb = new StringBuilder(32);
            GetClassName(h, sb, 32);
            string c = sb.ToString();
            return c == "Progman" || c == "WorkerW";
        }
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);

        public static void Forget() { known.Clear(); }

        static bool Counts(IntPtr h)
        {
            if (!IsWindowVisible(h) || GetWindowTextLength(h) == 0) return false;
            int ex = Native.GetWindowLong(h, Native.GWL_EXSTYLE);
            bool forced = (ex & 0x40000) != 0;
            if (!forced && ((ex & (Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE)) != 0 || GetWindow(h, 4) != IntPtr.Zero)) return false;
            int cloaked;
            if (DwmGetWindowAttribute(h, 14, out cloaked, 4) == 0 && cloaked != 0) return false;
            return !Native.IsShell(h);
        }

        public static bool Covers(IntPtr h, Native.RECT area)
        {
            if (IsIconic(h)) return false;
            Native.RECT r;
            if (DwmGetWindowAttribute(h, 9, out r, 16) != 0 && !Native.GetWindowRect(h, out r)) return false;
            return r.Left < area.Right && r.Right > area.Left && r.Top < area.Bottom && r.Bottom > area.Top;
        }

        static string WindowId(IntPtr h)
        {
            IStore s;
            var iid = typeof(IStore).GUID;
            if (SHGetPropertyStoreForWindow(h, ref iid, out s) != 0 || s == null) return null;
            try
            {
                var k = new PropKey(); k.Id = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"); k.Pid = 5;
                PropValue v;
                if (s.GetValue(ref k, out v) != 0) return null;
                try { return v.Type == 31 ? Marshal.PtrToStringUni(v.P) : null; }
                finally { PropVariantClear(ref v); }
            }
            finally { Marshal.ReleaseComObject(s); }
        }

        static OpenWindow Identify(IntPtr h, uint pid, List<AppEntry> apps, List<string> pinned)
        {
            string id = null, exe = null;
            try { id = WindowId(h); } catch { }
            IntPtr p = OpenProcess(0x1000, false, pid);
            if (p != IntPtr.Zero)
            {
                try
                {
                    uint n = 1024; var sb = new StringBuilder(1024);
                    if (QueryFullProcessImageName(p, 0, sb, ref n)) exe = sb.ToString();
                    n = 512; sb = new StringBuilder(512);
                    if (id == null && GetApplicationUserModelId(p, ref n, sb) == 0) id = sb.ToString();
                }
                finally { CloseHandle(p); }
            }
            var w = new OpenWindow(); w.Handle = h; w.Exe = exe;
            AppEntry a = id == null ? null : apps.FirstOrDefault(x => Same(x.Id, id));
            string file = exe == null ? "" : System.IO.Path.GetFileName(exe);
            if (a == null && Same(file, "explorer.exe")) a = apps.FirstOrDefault(x => Same(x.Id, "Microsoft.Windows.Explorer"));
            if (a == null && exe != null)
                a = apps.Where(x => Same(x.Exe, exe)).OrderBy(x => pinned.Contains(x.Id) ? 0 : 1).ThenBy(x => x.Name.Length).FirstOrDefault();
            if (a == null && exe != null)
            {
                string d = Describe(exe);
                a = apps.FirstOrDefault(x => Same(x.Name, d));
            }
            if (a != null) { w.App = a.Id; w.Name = a.Name; return w; }
            if (exe == null || Same(file, "ApplicationFrameHost.exe")) return null;
            w.App = exe; w.Name = Describe(exe); w.IsPath = true;
            return w;
        }

        static bool Same(string a, string b) { return string.Equals(a, b, StringComparison.OrdinalIgnoreCase); }

        static string Describe(string exe)
        {
            string d;
            lock (descriptions) if (descriptions.TryGetValue(exe, out d)) return d;
            try { d = FileVersionInfo.GetVersionInfo(exe).FileDescription; } catch { }
            if (string.IsNullOrWhiteSpace(d)) d = System.IO.Path.GetFileNameWithoutExtension(exe);
            lock (descriptions) return descriptions[exe] = d.Trim();
        }
    }

    class Dock : Window
    {
        const double Cell = 58, IconSize = 46, Plate = 64, Gap = 8, Tall = 212, Side = 120, Reach = 150, Growth = 0.62, DividerCell = 18;

        class Item
        {
            public string App, Name; public bool IsPath, Divider, Pinned;
            public double Left, Width;      // resting place
            public double Pos;              // slides towards Left while icons make room for a drag
            public double X1, X2;           // where it is right now
            public Image Icon; public Ellipse Dot, Badge; public Rectangle Line;
            public DateTime Bounce = DateTime.MinValue;
        }

        readonly Settings cfg;
        readonly AppIndex apps;
        readonly Canvas canvas = new Canvas();
        readonly TranslateTransform shift = new TranslateTransform();
        readonly Border plate, grain, label;
        readonly TextBlock labelText;
        readonly List<Item> items = new List<Item>();
        readonly List<string> extraOrder = new List<string>();
        readonly DispatcherTimer poll = new DispatcherTimer(DispatcherPriority.Input);
        readonly object gate = new object();

        List<OpenWindow> windows = new List<OpenWindow>();
        Native.RECT area;               // guarded by gate, read by the watcher
        List<string> pinnedCopy = new List<string>();
        volatile bool covered = true, stopped;
        string signature = "";
        Native.MONITORINFO screen;
        IntPtr hwnd;
        double scale = 1, baseLeft, baseRight, grow, slide = 1, lift, liftTo, mouse;
        bool hover, shown, peek, running;
        DateTime? edgeSince, awaySince;
        int pressed = -1;
        long lastFrame;
        double cell = Cell;

        // Dragging an icon
        Item drag;
        bool dragToPins, removing;
        Point press, dragAt;

        // Apps that flashed on the taskbar for attention, and when
        readonly Dictionary<string, DateTime> attention = new Dictionary<string, DateTime>();
        uint shellMessage;
        DockMenu menu;

        [DllImport("user32.dll")] static extern bool RegisterShellHookWindow(IntPtr h);
        [DllImport("user32.dll")] static extern bool DeregisterShellHookWindow(IntPtr h);
        [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);

        public Dock(Settings s, AppIndex index)
        {
            cfg = s; apps = index;
            Title = "NotchBar dock";
            WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent; ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false; ShowActivated = false; Topmost = true; FontFamily = Ui.Font;
            WindowStartupLocation = WindowStartupLocation.Manual;
            Width = 400; Height = Tall;

            plate = new Border();
            plate.CornerRadius = new CornerRadius(20); plate.Height = Plate;
            plate.BorderBrush = new SolidColorBrush(Color.FromArgb(46, 255, 255, 255)); plate.BorderThickness = new Thickness(1);
            plate.Background = Ui.Panel;
            RenderOptions.SetBitmapScalingMode(plate, BitmapScalingMode.HighQuality);
            grain = new Border();
            grain.CornerRadius = plate.CornerRadius; grain.Height = Plate; grain.Background = Paint.Grain(); grain.IsHitTestVisible = false;
            labelText = Ui.Text("", 13, Ui.White, true);
            label = new Border();
            label.Background = Ui.Solid; label.CornerRadius = new CornerRadius(8); label.Padding = new Thickness(11, 5, 11, 6); label.Child = labelText;
            label.IsHitTestVisible = false; label.Visibility = Visibility.Hidden;
            Canvas.SetTop(plate, Tall - Gap - Plate); Canvas.SetTop(grain, Tall - Gap - Plate);
            canvas.RenderTransform = shift;
            Content = canvas;

            SourceInitialized += (o, e) =>
            {
                hwnd = new WindowInteropHelper(this).Handle;
                scale = HwndSource.FromHwnd(hwnd).CompositionTarget.TransformToDevice.M11;
                Native.SetWindowLong(hwnd, Native.GWL_EXSTYLE, Native.GetWindowLong(hwnd, Native.GWL_EXSTYLE) | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE);
                // Windows tells this window when an app flashes on the taskbar and when a window comes forward.
                shellMessage = Native.RegisterWindowMessage("SHELLHOOK");
                HwndSource.FromHwnd(hwnd).AddHook(ShellHook);
                RegisterShellHookWindow(hwnd);
                Rebuild();
                var t = new Thread(WatchWindows);
                t.IsBackground = true;
                t.Start();
                poll.Interval = TimeSpan.FromMilliseconds(40);
                poll.Tick += (a, b) => { try { Poll(); } catch (Exception ex) { poll.Stop(); Log.Error("dock", ex); } };
                poll.Start();
            };
            MouseLeftButtonDown += (o, e) =>
            {
                pressed = Under();
                if (pressed < 0) return;
                press = e.GetPosition(canvas);
                CaptureMouse();
            };
            MouseMove += (o, e) =>
            {
                if (pressed < 0 || e.LeftButton != System.Windows.Input.MouseButtonState.Pressed) return;
                var at = e.GetPosition(canvas);
                if (drag == null && (Math.Abs(at.X - press.X) > 6 || Math.Abs(at.Y - press.Y) > 6)) StartDrag(items[pressed]);
                if (drag == null) return;
                dragAt = at;
                MoveDrag();
                StartFrames();
            };
            MouseLeftButtonUp += (o, e) =>
            {
                bool dragged = drag != null;
                if (dragged) EndDrag();
                ReleaseMouseCapture();
                int i = Under();
                if (!dragged && i >= 0 && i == pressed) try { Click(items[i]); } catch (Exception ex) { Log.Error("dock click", ex); }
                pressed = -1;
            };
            LostMouseCapture += (o, e) => { if (drag != null) EndDrag(); };
            MouseRightButtonUp += (o, e) =>
            {
                int i = Under();
                if (i >= 0) try { ShowMenu(items[i]); } catch (Exception ex) { Log.Error("dock menu", ex); }
            };
            Closed += (o, e) => { stopped = true; poll.Stop(); StopFrames(); if (hwnd != IntPtr.Zero) DeregisterShellHookWindow(hwnd); if (menu != null) menu.Close(); };
        }

        // ---------- What is open ----------

        void WatchWindows()
        {
            string lastErr = null;
            int appCount = -1;
            while (!stopped)
            {
                try
                {
                    Native.RECT a; List<string> pins;
                    lock (gate) { a = area; pins = pinnedCopy; }
                    var all = apps.All;
                    if (all.Count != appCount) { appCount = all.Count; OpenWindows.Forget(); }
                    if (all.Count > 0)
                    {
                        var list = OpenWindows.List(all, pins);
                        covered = a.Right == 0 || list.Any(w => OpenWindows.Covers(w.Handle, a));
                        if (!stopped) Dispatcher.BeginInvoke(new Action(() => { windows = list; Sync(); }));
                    }
                }
                catch (Exception ex) { if (lastErr != ex.Message) Log.Error("dock windows", ex); lastErr = ex.Message; }
                Thread.Sleep(300);
            }
        }

        void Sync()
        {
            if (stopped) return;
            var pins = cfg.Pinned ?? new List<string>();
            var extra = windows.Select(w => w.App).Distinct().Where(x => !pins.Contains(x)).ToList();
            // Keep apps where they first appeared instead of reshuffling as windows change order.
            extraOrder.RemoveAll(x => !extra.Contains(x));
            foreach (var x in extra) if (!extraOrder.Contains(x)) extraOrder.Add(x);
            string sig = string.Join("|", pins) + "||" + string.Join("|", extraOrder) + "||" + apps.All.Count;
            if (sig != signature && drag == null) { signature = sig; Rebuild(); }
            foreach (var gone in attention.Keys.Where(a => !windows.Any(w => w.App == a)).ToList()) { attention.Remove(gone); ShowBadges(); }
            foreach (var i in items)
                if (i.Dot != null) i.Dot.Visibility = windows.Any(w => w.App == i.App) ? Visibility.Visible : Visibility.Hidden;
        }

        void Rebuild()
        {
            var bounce = items.Where(i => i.App != null).ToDictionary(i => i.App, i => i.Bounce);
            var icons = items.Where(i => i.Icon != null && i.Icon.Source != null).ToDictionary(i => i.App, i => i.Icon.Source);
            var pins = (cfg.Pinned ?? new List<string>()).Distinct().ToList();
            lock (gate) pinnedCopy = pins;
            items.Clear(); pressed = -1;
            foreach (var id in pins)
            {
                var a = apps.All.FirstOrDefault(x => x.Id == id);
                if (a != null) items.Add(new Item { App = id, Name = a.Name, Pinned = true });
            }
            if (items.Count > 0 && extraOrder.Count > 0) items.Add(new Item { Divider = true });
            foreach (var x in extraOrder)
            {
                var w = windows.FirstOrDefault(y => y.App == x);
                if (w != null) items.Add(new Item { App = x, Name = w.Name, IsPath = w.IsPath });
            }

            var p = new Native.POINT();
            screen = Native.Monitor(p);
            double sw = (screen.rcMonitor.Right - screen.rcMonitor.Left) / scale, sh = (screen.rcMonitor.Bottom - screen.rcMonitor.Top) / scale;
            int n = items.Count(i => !i.Divider);
            cell = Math.Min(Cell, (sw - 2 * Side - 40) / Math.Max(1, n));
            double total = items.Sum(i => i.Divider ? DividerCell : cell);
            Width = total + 2 * Side + 16;
            Left = screen.rcMonitor.Left / scale + (sw - Width) / 2;
            Top = screen.rcMonitor.Top / scale + sh - Tall;
            baseLeft = Side + 8; baseRight = baseLeft + total;

            canvas.Children.Clear();
            canvas.Children.Add(plate); canvas.Children.Add(grain);
            double x0 = baseLeft;
            foreach (var i in items)
            {
                i.Left = i.Pos = x0; i.Width = i.Divider ? DividerCell : cell; x0 += i.Width;
                if (i.Divider)
                {
                    i.Line = new Rectangle(); i.Line.Width = 1; i.Line.Height = 36; i.Line.Fill = Ui.CardHi;
                    Canvas.SetTop(i.Line, Tall - Gap - Plate / 2 - 18);
                    canvas.Children.Add(i.Line);
                    continue;
                }
                DateTime b; ImageSource old;
                if (bounce.TryGetValue(i.App, out b)) i.Bounce = b;
                i.Icon = new Image(); i.Icon.Stretch = Stretch.Uniform;
                RenderOptions.SetBitmapScalingMode(i.Icon, BitmapScalingMode.HighQuality);
                if (icons.TryGetValue(i.App, out old)) i.Icon.Source = old;
                else
                {
                    var img = i.Icon;
                    apps.Image(i.IsPath ? i.App : AppIndex.ShellPath(i.App), 128, true, s => Dispatcher.BeginInvoke(new Action(() => img.Source = s)));
                }
                i.Dot = new Ellipse(); i.Dot.Width = i.Dot.Height = 4; i.Dot.Fill = Ui.White; i.Dot.Visibility = Visibility.Hidden;
                Canvas.SetTop(i.Dot, Tall - Gap - 8);
                i.Badge = new Ellipse(); i.Badge.Width = i.Badge.Height = 13; i.Badge.Fill = Ui.Red;
                i.Badge.Stroke = Ui.Panel; i.Badge.StrokeThickness = 1.5; i.Badge.IsHitTestVisible = false;
                i.Badge.Visibility = attention.ContainsKey(i.App) ? Visibility.Visible : Visibility.Hidden;
                canvas.Children.Add(i.Icon); canvas.Children.Add(i.Dot); canvas.Children.Add(i.Badge);
            }
            canvas.Children.Add(label);
            Arrange();
        }

        // ---------- Showing and hiding ----------

        void Poll()
        {
            if (items.Count == 0) return;
            var fresh = Native.Monitor(new Native.POINT()).rcMonitor;
            if (fresh.Right != screen.rcMonitor.Right || fresh.Bottom != screen.rcMonitor.Bottom) Rebuild();
            var m = screen.rcMonitor;
            Native.POINT p;
            Native.GetCursorPos(out p);
            double x = p.X / scale - Left, y = p.Y / scale - Top;
            bool here = p.X >= m.Left && p.X < m.Right && p.Y >= m.Top && p.Y < m.Bottom;

            // Sit above the taskbar whenever it is on screen, including while an auto-hidden one is raised.
            liftTo = 0;
            IntPtr tray = Native.FindWindow("Shell_TrayWnd", null);
            Native.RECT t;
            if (tray != IntPtr.Zero && Native.GetWindowRect(tray, out t) && t.Top > (m.Top + m.Bottom) / 2 && t.Top < m.Bottom - 6)
                liftTo = Math.Min(80, (m.Bottom - t.Top) / scale);
            lock (gate)
            {
                area.Left = (int)((Left + baseLeft - 8) * scale); area.Right = (int)((Left + baseRight + 8) * scale);
                area.Bottom = m.Bottom - (int)((liftTo + Gap) * scale); area.Top = area.Bottom - (int)(Plate * scale);
            }

            double top = Tall - Gap - Plate - lift - (hover ? 26 : 0);
            bool column = here && x >= Math.Min(baseLeft, PlateLeft()) - 12 && x <= Math.Max(baseRight, PlateRight()) + 12;
            // The taskbar strip below does not count, so its window previews are not blocked for long.
            bool over = shown && column && y >= top && (y <= Tall - lift + 2 || p.Y >= m.Bottom - 2);
            // Windows may refuse to give the menu focus, so a click elsewhere closes it here too.
            if (menu != null && Native.MouseDown() && menu.IsLoaded)
            {
                double ml = menu.Left * scale, mt = menu.Top * scale;
                if (p.X < ml || p.X > ml + menu.ActualWidth * scale || p.Y < mt || p.Y > mt + menu.ActualHeight * scale) menu.Close();
            }
            bool busy = drag != null || menu != null;
            if (busy) { over = true; peek = peek || covered; awaySince = null; }
            // An app asking for attention bounces a few times, then keeps its badge until you look at it.
            foreach (var i in items)
            {
                DateTime since;
                if (i.App != null && attention.TryGetValue(i.App, out since) && (DateTime.UtcNow - since).TotalSeconds < 8 && (DateTime.UtcNow - i.Bounce).TotalSeconds > 2.4)
                { i.Bounce = DateTime.UtcNow; StartFrames(); }
            }
            bool full = cfg.PauseInFullscreen && Native.FullscreenApp(screen);

            if (!shown && column && p.Y >= m.Bottom - 2 && !Native.MouseDown())
            {
                if (edgeSince == null) edgeSince = DateTime.UtcNow;
                if ((DateTime.UtcNow - edgeSince.Value).TotalMilliseconds > 180) peek = true;
            }
            else edgeSince = null;
            if (peek)
            {
                if (over || !shown) awaySince = null;
                else if (awaySince == null) awaySince = DateTime.UtcNow;
                else if ((DateTime.UtcNow - awaySince.Value).TotalMilliseconds > 400) { peek = false; awaySince = null; }
            }
            if (full) peek = false;

            bool want = !full && (!covered || peek);
            if (want != shown)
            {
                shown = want;
                if (want && slide > 0.98) TakeGlass();
                if (want) Native.SetWindowPos(hwnd, (IntPtr)(-1), 0, 0, 0, 0, 0x13);
            }
            // Only over the plate itself, not over the taskbar strip below it.
            hover = busy ? drag != null || hover : over && y <= Tall - lift + 2;
            if (hover) mouse = Math.Max(baseLeft, Math.Min(baseRight, x));
            if (hover || !Settled()) StartFrames();
        }

        bool Settled()
        {
            return drag == null && items.All(i => Math.Abs(i.Pos - i.Left) < 0.3)
                && Math.Abs(grow - (hover ? 1 : 0)) < 0.004 && Math.Abs(slide - (shown ? 0 : 1)) < 0.004 && Math.Abs(lift - liftTo) < 0.3
                && !items.Any(i => (DateTime.UtcNow - i.Bounce).TotalSeconds < 1);
        }

        void TakeGlass()
        {
            if (!cfg.Glass) { plate.Background = Ui.Panel; grain.Visibility = Visibility.Hidden; return; }
            try
            {
                Native.RECT r;
                lock (gate) r = area;
                int w = Math.Max(20, (int)((r.Right - r.Left) / scale / 8)), h = 12;
                var px = Native.Grab(r, w, h);
                if (px == null) return;
                var b = new ImageBrush(Paint.Glass(px, w, h, 0, 0)); b.Stretch = Stretch.Fill;
                plate.Background = b;
                grain.Visibility = Visibility.Visible;
            }
            catch (Exception ex) { Log.Error("dock glass", ex); }
        }

        // ---------- Motion ----------

        void StartFrames()
        {
            if (running) return;
            running = true; lastFrame = Stopwatch.GetTimestamp();
            CompositionTarget.Rendering += Frame;
        }

        void StopFrames()
        {
            if (!running) return;
            running = false;
            CompositionTarget.Rendering -= Frame;
        }

        void Frame(object o, EventArgs e)
        {
            long now = Stopwatch.GetTimestamp();
            double dt = Math.Min(0.05, (now - lastFrame) / (double)Stopwatch.Frequency);
            lastFrame = now;
            double fast = 1 - Math.Exp(-dt * 20), slow = 1 - Math.Exp(-dt * 13);
            grow += ((hover ? 1 : 0) - grow) * fast;
            slide += ((shown ? 0 : 1) - slide) * slow;
            lift += (liftTo - lift) * slow;
            foreach (var i in items) i.Pos += (i.Left - i.Pos) * fast;
            if (hover)
            {
                Native.POINT p;
                Native.GetCursorPos(out p);
                mouse = Math.Max(baseLeft, Math.Min(baseRight, p.X / scale - Left));
            }
            bool done = Settled();
            if (done) { grow = hover ? 1 : 0; slide = shown ? 0 : 1; lift = liftTo; foreach (var i in items) i.Pos = i.Left; }
            Arrange();
            if (done && !hover) StopFrames();
        }

        double At(double x) { return mouse + Logic.Swell(x - mouse, Reach, Growth * grow); }
        double PlateLeft() { return At(baseLeft) - 8; }
        double PlateRight() { return At(baseRight) + 8; }

        void Arrange()
        {
            shift.Y = slide * (Plate + Gap + lift + 40) - lift;
            double l = PlateLeft(), r = PlateRight(), floor = Tall - Gap - 12;
            plate.Width = grain.Width = Math.Max(0, r - l);
            Canvas.SetLeft(plate, l); Canvas.SetLeft(grain, l);
            Item named = null;
            foreach (var i in items)
            {
                i.X1 = At(i.Pos); i.X2 = At(i.Pos + i.Width);
                double c = (i.X1 + i.X2) / 2;
                if (i.Divider) { Canvas.SetLeft(i.Line, c); i.Line.Visibility = i.Width > 1 ? Visibility.Visible : Visibility.Hidden; continue; }
                double size = Math.Max(1, (i.X2 - i.X1) * IconSize / Cell);
                double t = (DateTime.UtcNow - i.Bounce).TotalSeconds;
                double jump = t < 0.9 ? Math.Abs(Math.Sin(t / 0.45 * Math.PI)) * 20 * (1 - t / 1.4) : 0;
                double left = c - size / 2, top = floor - size - jump;
                if (i == drag)
                {
                    // The icon follows the pointer; its old spot stays open where it will land.
                    size = IconSize * 1.15;
                    left = dragAt.X - size / 2; top = dragAt.Y - size / 2;
                }
                i.Icon.Width = i.Icon.Height = size;
                i.Icon.Opacity = i == drag && removing ? 0.4 : 1;
                Canvas.SetLeft(i.Icon, left); Canvas.SetTop(i.Icon, top);
                Canvas.SetLeft(i.Dot, c - 2);
                i.Dot.Opacity = i == drag ? 0 : 1;
                Canvas.SetLeft(i.Badge, left + size - 11); Canvas.SetTop(i.Badge, top - 2);
                if (hover && drag == null && menu == null && mouse >= i.X1 && mouse < i.X2) named = i;
            }
            if (drag != null && removing) named = drag;
            if (named == null) { label.Visibility = Visibility.Hidden; return; }
            labelText.Text = named == drag ? "Remove from Dock" : named.Name;
            label.Measure(new Size(400, 60));
            double over = named == drag ? Canvas.GetTop(drag.Icon) : floor - named.Icon.Height;
            Canvas.SetLeft(label, (named == drag ? dragAt.X : (named.X1 + named.X2) / 2) - label.DesiredSize.Width / 2);
            Canvas.SetTop(label, over - label.DesiredSize.Height - 8);
            label.Visibility = Visibility.Visible;
        }

        // ---------- Clicks ----------

        int Under()
        {
            Native.POINT p;
            Native.GetCursorPos(out p);
            double x = p.X / scale - Left;
            return items.FindIndex(i => !i.Divider && x >= i.X1 && x < i.X2);
        }

        // Opens the app, brings it forward, steps through its windows, or minimises its only one.
        void Click(Item i)
        {
            if (attention.Remove(i.App)) ShowBadges();
            var mine = windows.Where(w => w.App == i.App).Select(w => w.Handle).ToList();
            if (mine.Count == 0)
            {
                i.Bounce = DateTime.UtcNow;
                StartFrames();
                AppIndex.Launch(i.App);
                return;
            }
            IntPtr front = Native.GetForegroundWindow();
            if (mine.Contains(front))
            {
                if (mine.Count == 1) { OpenWindows.ShowWindowAsync(front, 6); return; }
                Raise(mine[mine.Count - 1]);   // the one furthest back, so repeated clicks visit them all
                return;
            }
            Raise(mine[0]);
        }

        // ---------- Dragging ----------

        void StartDrag(Item i)
        {
            if (menu != null) menu.Close();
            drag = i;
            dragToPins = i.Pinned;
            Panel.SetZIndex(i.Icon, 10); Panel.SetZIndex(i.Badge, 11);
        }

        // Moves the dragged app into the slot under the pointer, on whichever side of the divider it is.
        void MoveDrag()
        {
            var divider = items.FirstOrDefault(i => i.Divider);
            if (divider != null) dragToPins = dragAt.X < (divider.X1 + divider.X2) / 2;
            removing = (drag.Pinned || dragToPins) && dragAt.Y < Tall - Gap - Plate - 60;
            var rest = items.Where(i => !i.Divider && i != drag).ToList();
            var pins = rest.Where(i => i.Pinned).ToList();
            var open = rest.Where(i => !i.Pinned).ToList();
            var side = dragToPins ? pins : open;
            side.Insert(side.Count(i => (i.X1 + i.X2) / 2 < dragAt.X), drag);
            items.Clear();
            items.AddRange(pins);
            if (divider != null) { divider.Width = pins.Count > 0 && open.Count > 0 ? DividerCell : 0; items.Add(divider); }
            items.AddRange(open);
            double x0 = baseLeft;
            foreach (var i in items) { i.Left = x0; x0 += i.Width; }
            baseRight = x0;
        }

        void EndDrag()
        {
            var d = drag;
            drag = null;
            Panel.SetZIndex(d.Icon, 0); Panel.SetZIndex(d.Badge, 0);
            bool remove = removing;
            removing = false;
            d.Pinned = dragToPins && !remove;
            var old = cfg.Pinned ?? new List<string>();
            var pins = items.Where(i => !i.Divider && i.Pinned).Select(i => i.App).ToList();
            // Pins the dock cannot show right now, such as an app that is being updated, keep their place.
            pins.AddRange(old.Where(id => !pins.Contains(id) && id != d.App && !items.Any(i => i.App == id)));
            if (!pins.SequenceEqual(old))
            {
                if (d.IsPath && d.Pinned) { d.Pinned = false; pins.Remove(d.App); }      // only Start menu apps can be kept
                cfg.Pinned = pins;
                cfg.Save();
            }
            extraOrder.Clear();
            extraOrder.AddRange(items.Where(i => !i.Divider && !pins.Contains(i.App) && windows.Any(w => w.App == i.App)).Select(i => i.App));
            signature = "";
            Sync();
            StartFrames();
        }

        // ---------- Attention ----------

        IntPtr ShellHook(IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled)
        {
            if (shellMessage == 0 || (uint)msg != shellMessage) return IntPtr.Zero;
            try
            {
                int code = w.ToInt32();
                if (code != 0x8006 && code != 4 && code != 0x8004) return IntPtr.Zero;     // flash, activated, activated full screen
                if (code != 0x8006 && attention.Count == 0) return IntPtr.Zero;
                List<string> pins;
                lock (gate) pins = pinnedCopy;
                var who = OpenWindows.WhoIs(l, apps.All, pins);
                if (who == null || who.App == null) return IntPtr.Zero;
                if (code == 0x8006)
                {
                    if (Native.GetForegroundWindow() == l || attention.ContainsKey(who.App)) return IntPtr.Zero;
                    attention[who.App] = DateTime.UtcNow;
                }
                else if (!attention.Remove(who.App)) return IntPtr.Zero;
                ShowBadges();
                StartFrames();
            }
            catch (Exception ex) { Log.Error("dock attention", ex); }
            return IntPtr.Zero;
        }

        void ShowBadges()
        {
            foreach (var i in items)
                if (i.Badge != null) i.Badge.Visibility = attention.ContainsKey(i.App) ? Visibility.Visible : Visibility.Hidden;
        }

        // ---------- Right-click menu ----------

        void ShowMenu(Item i)
        {
            if (menu != null) menu.Close();
            var mine = windows.Where(w => w.App == i.App).ToList();
            var entry = i.IsPath ? null : apps.All.FirstOrDefault(a => a.Id == i.App);
            string exe = i.IsPath ? i.App : mine.Select(w => w.Exe).FirstOrDefault(x => x != null) ?? (entry != null ? entry.Exe : null);

            var m = new DockMenu();
            m.Head(i.Name);
            foreach (var w in mine.Take(8))
            {
                var h = w.Handle;
                string title = OpenWindows.TitleOf(h);
                m.Item(title.Length > 0 ? title : i.Name, () => Raise(h));
            }
            if (mine.Count > 0) m.Line();
            Action launch = () => { if (i.IsPath) Sys.Open(i.App, null); else AppIndex.Launch(i.App); };
            m.Item(mine.Count > 0 ? "New window" : "Open", () => { i.Bounce = DateTime.UtcNow; StartFrames(); launch(); });
            if (i.Pinned) m.Item("Remove from Dock", () => SetPinned(i, false));
            else if (!i.IsPath) m.Item("Keep in Dock", () => SetPinned(i, true));
            if (exe != null && File.Exists(exe)) m.Item("Show in File Explorer", () => Sys.Open("explorer.exe", "/select,\"" + exe + "\""));
            if (mine.Count > 0)
            {
                m.Line();
                m.Item(mine.Count == 1 ? "Close window" : "Close " + mine.Count + " windows", () =>
                {
                    // The same as pressing the window's X, so apps can still ask to save.
                    foreach (var w in mine) PostMessage(w.Handle, 0x0010, IntPtr.Zero, IntPtr.Zero);
                });
            }
            menu = m;
            m.Closed += (o, e) => { if (menu == m) menu = null; };
            double c = (i.X1 + i.X2) / 2;
            m.Open(Left + c, Top + shift.Y + Tall - Gap - 12 - i.Icon.Height - 10);
        }

        void SetPinned(Item i, bool on)
        {
            var pins = cfg.Pinned ?? new List<string>();
            pins.Remove(i.App);
            if (on)
            {
                // At the end of the kept apps, in the order they appear now.
                pins.Add(i.App);
            }
            cfg.Pinned = pins;
            cfg.Save();
            if (!on && !extraOrder.Contains(i.App) && windows.Any(w => w.App == i.App)) extraOrder.Insert(0, i.App);
            signature = "";
            Sync();
        }

        public static void Raise(IntPtr h)
        {
            if (OpenWindows.IsIconic(h)) OpenWindows.ShowWindowAsync(h, 9);
            Native.SetForegroundWindow(h);
        }
    }

    // A small dark menu above a dock icon. Clicking anywhere else closes it.
    class DockMenu : Window
    {
        readonly StackPanel list = new StackPanel();

        public DockMenu()
        {
            WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent;
            ShowInTaskbar = false; Topmost = true; ResizeMode = ResizeMode.NoResize; FontFamily = Ui.Font;
            SizeToContent = SizeToContent.WidthAndHeight;
            var box = new Border();
            box.Background = Ui.Panel; box.CornerRadius = new CornerRadius(12); box.Padding = new Thickness(5);
            box.BorderBrush = new SolidColorBrush(Color.FromArgb(46, 255, 255, 255)); box.BorderThickness = new Thickness(1);
            box.MinWidth = 190; box.MaxWidth = 340; box.Margin = new Thickness(10);
            box.Child = list;
            var fx = new System.Windows.Media.Effects.DropShadowEffect(); fx.BlurRadius = 18; fx.ShadowDepth = 3; fx.Direction = 270; fx.Opacity = 0.5;
            box.Effect = fx;
            Content = box;
            Deactivated += (o, e) => Close();
            KeyDown += (o, e) => { if (e.Key == System.Windows.Input.Key.Escape) Close(); };
        }

        public void Head(string text)
        {
            list.Children.Add(Ui.Text(text, 11, Ui.Dim, true).M(10, 4, 10, 4));
        }

        public void Item(string text, Action act)
        {
            var b = Ui.Button(Ui.Text(text, 13, Ui.White, false), 7, Ui.Clear, null, () => { Close(); act(); });
            b.HorizontalContentAlignment = HorizontalAlignment.Left;
            b.Padding = new Thickness(10, 5, 10, 6);
            b.MouseEnter += (o, e) => b.Background = Ui.CardHi;
            b.MouseLeave += (o, e) => b.Background = Ui.Clear;
            list.Children.Add(b);
        }

        public void Line()
        {
            var r = new Rectangle(); r.Height = 1; r.Fill = Ui.Line; r.Margin = new Thickness(8, 4, 8, 4);
            list.Children.Add(r);
        }

        // Centred above the given point, kept on screen.
        public void Open(double x, double bottom)
        {
            Left = -10000; Top = -10000;
            Show();
            UpdateLayout();
            Left = Math.Max(SystemParameters.VirtualScreenLeft, x - ActualWidth / 2);
            Top = bottom - ActualHeight + 10;
            Activate();
        }
    }

    partial class Bar
    {
        Dock dock;

        void UpdateDock()
        {
            if (cfg.Dock == (dock != null)) return;
            if (cfg.Dock) { dock = new Dock(cfg, apps); dock.Show(); Log.Write("dock on"); }
            else { dock.Close(); dock = null; Log.Write("dock off"); }
        }
    }
}
