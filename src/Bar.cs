using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;

namespace NotchBar
{
    // The window itself: when it opens and closes, the pill, and the tab strip. Panels live in Panels.cs.
    partial class Bar : Window
    {
        const double W = 780, H = 262, PillW = 230, PillH = 32, Shadow = 28;

        readonly Settings cfg;
        readonly MediaService media = new MediaService();
        readonly AppIndex apps = new AppIndex();
        MediaInfo now = new MediaInfo();

        IntPtr hwnd, previousWindow;
        double scale = 1;
        Border island;
        Grid full, body;
        Panel pill;
        TextBlock title;
        readonly Dictionary<string, Button> tabs = new Dictionary<string, Button>();
        readonly Dictionary<string, FrameworkElement> pages = new Dictionary<string, FrameworkElement>();
        Button pinButton, searchButton;
        Window dropStrip;

        bool open, pinned, hold, waitForLeave, dragging;
        string tab = "home";
        DateTime? hoverSince, leaveSince;
        DateTime keepUntil = DateTime.MinValue;
        Native.RECT monitor;

        public Bar(Settings s)
        {
            cfg = s;
            Title = "NotchBar";
            WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent;
            ShowInTaskbar = false; ShowActivated = false; Topmost = true; ResizeMode = ResizeMode.NoResize;
            Width = W + Shadow * 2; Height = H + Shadow; UseLayoutRounding = true;
            FontFamily = Ui.Font;
            Application.Current.Resources.MergedDictionaries.Add(Ui.Res);
            BuildShell();
            AllowDrop = true;
            DragEnter += OnDragOver; DragOver += OnDragOver; Drop += OnDrop;
            SourceInitialized += OnReady;
            KeyDown += (o, e) => { if (e.Key == Key.Escape) { waitForLeave = true; CloseBar(); } };
        }

        void BuildShell()
        {
            title = Ui.Text("Home", 15, Ui.White, true);

            var strip = Ui.Row();
            strip.Background = null;
            AddTab(strip, "home", "Home", Ui.Home, BuildHome);
            AddTab(strip, "calendar", "Calendar", Ui.Calendar, BuildCalendar);
            AddTab(strip, "files", "Files", Ui.Folder, BuildFiles);
            AddTab(strip, "clipboard", "Clipboard", Ui.Paste, BuildClipboard);
            AddTab(strip, "controls", "Controls", Ui.Sliders, BuildControls);
            AddTab(strip, "music", "Music", Ui.Music, BuildMusicPage);
            tabs["music"].Visibility = Visibility.Collapsed;      // until something plays
            AddTab(strip, "focus", "Focus", Ui.Timer, BuildFocus);
            var stripBox = new Border();
            stripBox.Background = Ui.Card; stripBox.CornerRadius = new CornerRadius(16); stripBox.Padding = new Thickness(3);
            stripBox.HorizontalAlignment = HorizontalAlignment.Center; stripBox.Child = strip;

            pinButton = Ui.IconButton(Ui.Pin, 30, 14, Ui.Clear, "Keep open", TogglePin);
            var right = Ui.Row(
                searchButton = Ui.IconButton(Ui.Search, 30, 14, Ui.Clear, "Search apps, files and projects", () => { Show("apps"); FocusBox(searchBox); }),
                pinButton,
                Ui.IconButton(Ui.Gear, 30, 14, Ui.Clear, "Settings", () => Show("settings")));
            right.HorizontalAlignment = HorizontalAlignment.Right;
            pages["settings"] = null;
            builders["apps"] = BuildApps;      // opened by the search button and the shortcut
            builders["record"] = BuildRecord;
            builders["send"] = BuildSend;
            builders["agent"] = BuildAgent;

            var head = Ui.Columns("*", "Auto", "*").Add(title.At(0, 0)).Add(stripBox.At(0, 1)).Add(right.At(0, 2));
            body = new Grid().M(0, 10, 0, 0);
            full = Ui.Rows("34", "*").Add(head).Add(body.At(1, 0));
            full.Width = W - 32; full.Height = H - 24; full.Margin = new Thickness(16, 8, 16, 16);
            full.HorizontalAlignment = HorizontalAlignment.Center; full.VerticalAlignment = VerticalAlignment.Top;
            full.Opacity = 0; full.IsHitTestVisible = false;

            pill = BuildPill();
            pill.HorizontalAlignment = HorizontalAlignment.Center; pill.VerticalAlignment = VerticalAlignment.Top;

            var inner = new Grid().Add(full).Add(pill);
            inner.ClipToBounds = true;
            island = new Border();
            island.Background = Ui.Clear; island.CornerRadius = new CornerRadius(0, 0, 24, 24);
            island.HorizontalAlignment = HorizontalAlignment.Center; island.VerticalAlignment = VerticalAlignment.Top;
            island.Width = PillW; island.Height = 0; island.Child = inner;
            var root = new Grid();
            // The shadow is a separate element so text inside the panel stays sharp.
            var shade = new Border();
            shade.Background = Ui.Panel; shade.CornerRadius = island.CornerRadius;
            shade.HorizontalAlignment = HorizontalAlignment.Center; shade.VerticalAlignment = VerticalAlignment.Top;
            shade.SetBinding(WidthProperty, new System.Windows.Data.Binding("Width") { Source = island });
            shade.SetBinding(HeightProperty, new System.Windows.Data.Binding("Height") { Source = island });
            var fx = new DropShadowEffect(); fx.BlurRadius = 24; fx.ShadowDepth = 4; fx.Direction = 270; fx.Opacity = 0.45;
            shade.Effect = fx;
            root.Add(shade);
            BuildLayers(root);
            root.Add(island);
            Content = root;
        }

        readonly Dictionary<string, Func<FrameworkElement>> builders = new Dictionary<string, Func<FrameworkElement>>();

        void AddTab(Panel strip, string id, string name, string glyph, Func<FrameworkElement> build)
        {
            builders[id] = build;
            var b = Ui.Button(Ui.Icon(glyph, 14, Ui.Dim), 13, Ui.Clear, name, () => Show(id));
            b.Width = 38; b.Height = 26;
            tabs[id] = b;
            strip.Children.Add(b);
        }

        public void Show(string id)
        {
            tab = id;
            FrameworkElement page;
            if (!pages.TryGetValue(id, out page) || page == null)
                pages[id] = page = id == "settings" ? BuildSettings() : id == "reminder" ? BuildReminder() : builders[id]();
            body.Children.Clear();
            body.Children.Add(page);
            title.Text = id == "apps" ? "Search" : id == "agent" ? "Claude Code" : char.ToUpper(id[0]) + id.Substring(1);
            foreach (var t in tabs)
            {
                t.Value.Background = t.Key == id ? Ui.White : Ui.Clear;
                ((TextBlock)t.Value.Content).Foreground = t.Key == id ? Ui.Panel : Ui.Dim;
            }
            page.Opacity = 0;
            Ui.Animate(page, OpacityProperty, 1, 180, 0);
            Refresh();
        }

        void TogglePin()
        {
            pinned = !pinned;
            var i = (TextBlock)pinButton.Content;
            i.Text = pinned ? Ui.Unpin : Ui.Pin;
            i.Foreground = pinned ? Ui.Amber : Ui.White;
            pinButton.ToolTip = pinned ? "Unpin" : "Keep open";
        }

        void OnReady(object sender, EventArgs e)
        {
            hwnd = new WindowInteropHelper(this).Handle;
            var src = HwndSource.FromHwnd(hwnd);
            scale = src.CompositionTarget.TransformToDevice.M11;
            src.AddHook(Hook);
            SetClickThrough(true);
            Native.AddClipboardFormatListener(hwnd);
            var p = new Native.POINT();
            PlaceOn(Native.Monitor(p).rcMonitor);
            MakeDropStrip();
            LoadPins();
            RegisterKeys();
            StartAgents();
            explorerRestarted = Native.RegisterWindowMessage("TaskbarCreated");
            Show("home");

            var poll = new DispatcherTimer(DispatcherPriority.Input);
            poll.Interval = TimeSpan.FromMilliseconds(40);
            poll.Tick += (o, a) => { try { Poll(); } catch (Exception ex) { Log.Error("poll", ex); } };
            poll.Start();
            var slow = new DispatcherTimer();
            slow.Interval = TimeSpan.FromMilliseconds(500);
            slow.Tick += (o, a) => { try { TickTimer(); CheckPlans(); Refresh(); UpdatePill(); UpdateWidget(); UpdateDock(); CheckShare(); } catch (Exception ex) { Log.Error("tick", ex); } };
            slow.Start();

            string watchError = null;
            var watch = new DispatcherTimer();
            watch.Interval = TimeSpan.FromMilliseconds(200);
            watch.Tick += (o, a) => { try { Watch(); SettleWidgets(); } catch (Exception ex) { if (watchError != ex.Message) Log.Error("watch", ex); watchError = ex.Message; } };
            watch.Start();

            media.IsMusicApp = id => { var a = apps.All.FirstOrDefault(x => x.Id.Equals(id, StringComparison.OrdinalIgnoreCase)); return Logic.IsMusicApp(id, a == null ? null : a.Name); };
            media.MusicChanged += i => Dispatcher.BeginInvoke(new Action(() => OnTune(i)));
            media.Changed += i => Dispatcher.BeginInvoke(new Action(() => OnMedia(i)));
            media.Start();
            StartWeather();
            apps.Scan(list => Dispatcher.BeginInvoke(new Action(() => AppsReady(list))));
            Log.Write("ready, scale " + scale);
        }

        void SetClickThrough(bool on)
        {
            int x = Native.GetWindowLong(hwnd, Native.GWL_EXSTYLE) | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE;
            x = on ? x | Native.WS_EX_TRANSPARENT : x & ~Native.WS_EX_TRANSPARENT;
            Native.SetWindowLong(hwnd, Native.GWL_EXSTYLE, x);
        }

        IntPtr Hook(IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled)
        {
            if (msg == 0x031D) Dispatcher.BeginInvoke(new Action(ReadClipboard), DispatcherPriority.Background);
            // Restarting Explorer takes the desktop, and anything attached to it, away.
            if (explorerRestarted != 0 && msg == (int)explorerRestarted) Dispatcher.BeginInvoke(new Action(DropWidget));
            if (msg == 0x0312) { handled = true; Dispatcher.BeginInvoke(w == (IntPtr)2 ? new Action(ToggleRecording) : ToggleSearch); }
            return IntPtr.Zero;
        }

        string hotkey;

        // Another app may already own a shortcut, so take the first one that is free.
        void RegisterKeys()
        {
            var names = new[] { "Ctrl+Alt+Space", "Ctrl+Alt+Home", "Ctrl+Alt+B" };
            var codes = new uint[] { 0x20, 0x24, 0x42 };
            for (int i = 0; i < codes.Length && hotkey == null; i++)
                if (Native.RegisterHotKey(hwnd, 1, 0x4003, codes[i])) hotkey = names[i];
            if (Native.RegisterHotKey(hwnd, 2, 0x4003, 0x52)) recordKey = "Ctrl+Alt+R";
            if (hotkey != null) searchButton.ToolTip = "Search apps, files and projects (" + hotkey + ")";
            Log.Write("shortcut: " + (hotkey ?? "none free") + ", recording: " + (recordKey ?? "taken"));
        }

        void ToggleSearch()
        {
            if (open && tab == "apps" && IsActive) { CloseBar(); return; }
            OpenFor(3, "apps");
            FocusBox(searchBox);
        }

        void PlaceOn(Native.RECT m)
        {
            monitor = m;
            int w = (int)Math.Round(Width * scale), h = (int)Math.Round(Height * scale);
            Native.SetWindowPos(hwnd, (IntPtr)(-1), m.Left + (m.Right - m.Left - w) / 2, m.Top, w, h, 0x10);
        }

        void Poll()
        {
            Native.POINT p;
            Native.GetCursorPos(out p);
            if (open) { ShowStrip(false, monitor); PollOpen(p); return; }

            var mi = Native.Monitor(p);
            var m = mi.rcMonitor;
            double half = (m.Right - m.Left) * cfg.Trigger / 200.0;
            bool atTop = p.Y <= m.Top + 1 && Math.Abs(p.X - (m.Left + m.Right) / 2.0) <= half;
            // A drag starts somewhere else and arrives at the top; a click on the top edge does not.
            if (!Native.MouseDown()) dragging = false; else if (!atTop) dragging = true;
            if (!atTop) { hoverSince = null; waitForLeave = false; ShowStrip(false, m); return; }
            if (waitForLeave) return;

            // With the button held, only a real file drag may open the bar. The strip receives that drag.
            if (Native.MouseDown())
            {
                hoverSince = null;
                if (dragging && !dropStrip.IsVisible && !Native.MovingWindow()) ShowStrip(true, m);
                return;
            }
            ShowStrip(false, m);
            if (hoverSince == null) hoverSince = DateTime.UtcNow;
            if ((DateTime.UtcNow - hoverSince.Value).TotalMilliseconds < 140) return;
            if (cfg.PauseInFullscreen && Native.FullscreenApp(mi)) return;
            OpenBar(m, null);
        }

        void PollOpen(Native.POINT p)
        {
            double cx = (monitor.Left + monitor.Right) / 2.0, hw = (W / 2 + 14) * scale;
            bool inside = Math.Abs(p.X - cx) <= hw && p.Y >= monitor.Top && p.Y <= monitor.Top + (H + 14) * scale;
            bool typing = IsActive && Keyboard.FocusedElement is TextBox;
            if (inside) keepUntil = DateTime.MinValue;
            // The code must stay on screen while the mouse is left alone and the phone is scanning it.
            bool scanning = tab == "send" && share != null;
            if (inside || pinned || hold || typing || scanning || AgentWaiting || DateTime.UtcNow < keepUntil || (Native.MouseDown() && Mouse.Captured != null)) { leaveSince = null; return; }
            if (leaveSince == null) leaveSince = DateTime.UtcNow;
            if ((DateTime.UtcNow - leaveSince.Value).TotalMilliseconds > 320) CloseBar();
        }

        void MakeDropStrip()
        {
            dropStrip = new Window();
            dropStrip.WindowStyle = WindowStyle.None; dropStrip.AllowsTransparency = true;
            dropStrip.Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0));
            dropStrip.ShowInTaskbar = false; dropStrip.ShowActivated = false; dropStrip.Topmost = true;
            dropStrip.ResizeMode = ResizeMode.NoResize; dropStrip.AllowDrop = true;
            dropStrip.Height = 5; dropStrip.Top = -100;
            DragEventHandler enter = (o, e) =>
            {
                if (!e.Data.GetDataPresent(DataFormats.FileDrop)) { e.Effects = DragDropEffects.None; e.Handled = true; return; }
                e.Effects = DropEffect(e); e.Handled = true;
                if (!open) OpenBar(monitor, "files");
            };
            dropStrip.DragEnter += enter; dropStrip.DragOver += enter;
            dropStrip.Drop += OnDrop;
            // Alt+F4 would close it for good, and dragging to the top would stop working.
            dropStrip.Closing += delegate(object sender, System.ComponentModel.CancelEventArgs e) { e.Cancel = true; };
        }

        void ShowStrip(bool on, Native.RECT m)
        {
            if (!on) { if (dropStrip.IsVisible) dropStrip.Hide(); return; }
            monitor = m;
            double w = (m.Right - m.Left) * cfg.Trigger / 100.0;
            dropStrip.Width = w / scale;
            dropStrip.Left = ((m.Left + m.Right) / 2.0 - w / 2) / scale;
            dropStrip.Top = m.Top / scale;
            dropStrip.Show();
        }

        public void OpenBar(Native.RECT m, string page)
        {
            if (open) return;
            open = true; hoverSince = leaveSince = null;
            popUntil = DateTime.MinValue;
            if (recorder != null) HideFromCapture(false);
            TakeGlass(m);
            PlaceOn(m);
            if (!IsVisible) base.Show();
            SetClickThrough(false);
            if (page == null && RecordBusy) page = "record";
            if (page != null) Show(page);
            else if (tab == "settings" || tab == "reminder" || tab == "apps" || (tab == "music" && !MusicHere) || (tab == "agent" && asks.Count == 0)) Show("home");
            island.Height = Math.Max(island.ActualHeight, 0);
            full.IsHitTestVisible = true;
            Ui.Animate(island, WidthProperty, W, 300, 0);
            Ui.Animate(island, HeightProperty, H, 300, 0);
            Ui.Animate(full, OpacityProperty, 1, 200, 60);
            Ui.Animate(pill, OpacityProperty, 0, 80, 0);
            Ui.Animate(glow, OpacityProperty, now.Art != null ? 1 : 0, 300, 60);
            media.Active = true;
            OnOpened();
        }

        // For the tray icon, a second launch, and the end of a focus session.
        public void OpenFor(int seconds, string page)
        {
            Native.POINT p;
            Native.GetCursorPos(out p);
            keepUntil = DateTime.UtcNow.AddSeconds(seconds);
            if (open) Show(page); else OpenBar(Native.Monitor(p).rcMonitor, page);
        }

        void ReturnFocus()
        {
            Keyboard.ClearFocus();
            if (previousWindow != IntPtr.Zero && Native.GetForegroundWindow() == hwnd) Native.SetForegroundWindow(previousWindow);
            previousWindow = IntPtr.Zero;
        }

        void CloseBar() { CloseBar(true); }

        void CloseBar(bool giveFocusBack)
        {
            if (!open) return;
            if (recorder != null) HideFromCapture(true);
            open = false; leaveSince = null; keepUntil = DateTime.MinValue;
            if (pinned) TogglePin();
            SaveNotes();
            if (giveFocusBack) ReturnFocus(); else { Keyboard.ClearFocus(); previousWindow = IntPtr.Zero; }
            full.IsHitTestVisible = false;
            SetClickThrough(true);
            Ui.Animate(full, OpacityProperty, 0, 110, 0);
            Ui.Animate(glass, OpacityProperty, 0, 160, 0);
            Ui.Animate(glow, OpacityProperty, 0, 160, 0);
            pillState = null;
            UpdatePill();
        }

        static Native.POINT CentreOf(Native.RECT r)
        {
            var p = new Native.POINT(); p.X = (r.Left + r.Right) / 2; p.Y = (r.Top + r.Bottom) / 2;
            return p;
        }

        // The bar never takes focus on ordinary clicks, so typing boxes ask for it explicitly.
        void FocusBox(TextBox box)
        {
            var f = Native.GetForegroundWindow();
            if (f != hwnd) previousWindow = f;
            Activate();
            Dispatcher.BeginInvoke(new Action(() => { box.Focus(); Keyboard.Focus(box); }), DispatcherPriority.Input);
        }

        TextBox Box(string hint)
        {
            var b = new TextBox();
            b.Tag = hint; b.FontFamily = Ui.Font;
            b.PreviewMouseLeftButtonDown += (o, e) => { if (!IsActive || !b.IsKeyboardFocused) FocusBox(b); };
            return b;
        }

        static DragDropEffects DropEffect(DragEventArgs e)
        {
            return (e.AllowedEffects & DragDropEffects.Link) != 0 ? DragDropEffects.Link : DragDropEffects.Copy;
        }

        void OnDragOver(object o, DragEventArgs e)
        {
            bool files = e.Data.GetDataPresent(DataFormats.FileDrop) && !draggingOut;
            e.Effects = files ? DropEffect(e) : DragDropEffects.None;
            if (files && tab != "files") Show("files");
            e.Handled = true;
        }

        void OnDrop(object o, DragEventArgs e)
        {
            e.Handled = true;
            if (draggingOut || !e.Data.GetDataPresent(DataFormats.FileDrop)) return;
            // Link, never Move: the shelf only remembers where files are.
            e.Effects = DropEffect(e);
            AddFiles((string[])e.Data.GetData(DataFormats.FileDrop));
        }

        public void Shutdown()
        {
            SaveNotes();
            cfg.Save();
            // Finish the file properly, or the video could not be played.
            if (recorder != null) { recorder.Stop(); recorder.Wait(15000); }
            Native.SetThreadExecutionState(0x80000000);
            Native.RemoveClipboardFormatListener(hwnd);
            // Time already spent is not lost by quitting mid-session.
            EndFocus();
            if (player != null) player.Stop();
            StopSharing();
            StopAgents();
            Native.UnregisterHotKey(hwnd, 1);
            Native.UnregisterHotKey(hwnd, 2);
            Application.Current.Shutdown();
        }
    }
}
