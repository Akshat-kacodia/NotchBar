using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace NotchBar
{
    partial class Bar
    {
        // Everything that changes over time on the visible panel.
        void Refresh()
        {
            if (!open) return;
            UpdateBeat();
            if (tab == "home") { RefreshMedia(); RefreshLaptop(); RefreshToday(); }
            if (tab == "focus") RefreshFocus();
            if (tab == "music") RefreshMusic();
            if (tab == "controls") RefreshControls();
            if (tab == "record") RefreshRecord();
            if (tab == "send") RefreshSend();
        }

        void OnOpened()
        {
            Refresh();
            if (tab == "controls") LoadLevels();
            if (tab == "home" && songTitle != null) { songTitle.Run(); songArtist.Run(); }
            if (tab == "music") { mTitle.Run(); mArtist.Run(); }
            if (tab == "files") FillFiles();
            if (tab == "calendar") FillCalendar();
            if ((DateTime.UtcNow - weatherAt).TotalMinutes > 30) LoadWeather();
            ScanProjects();
        }

        static string Clock(TimeSpan t)
        {
            return t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss");
        }

        // ---------- Home ----------

        TextBlock wIcon, wText, wTemp, wRange, laptopIcon, laptopText, todayHead, todayText;
        TextBox notesBox;

        FrameworkElement BuildHome()
        {
            // Weather
            wIcon = Ui.Icon(Ui.Cloud, 14, Ui.White).M(0, 0, 8, 0);
            wText = Ui.Text("Loading weather", 12, Ui.Dim, false);
            wTemp = Ui.Text("--°", 24, Ui.White, true);
            wRange = Ui.Text("", 11, Ui.Dim, false).M(10, 6, 0, 0);
            var weather = Ui.MakeCard(Ui.Col(Ui.Row(wIcon, wText), Ui.Row(wTemp, wRange)), 13);
            ShowWeather();

            // Battery, CPU and the actions used most
            laptopIcon = Ui.Icon(Ui.BatteryGlyph, 14, Ui.White).M(0, 0, 8, 0);
            laptopText = Ui.Text("", 12, Ui.Dim, false);
            var quick = Ui.Row(
                Quick(Ui.Camera, "Screenshot", () => { CloseBar(); Later(350, () => Sys.Open("ms-screenclip:", null)); }, 11),
                Quick(Ui.Record, "Record the screen", () => Show("record"), 11),
                Quick(Ui.Letters, "Copy text from the screen", CopyScreenText, 11),
                Quick(Ui.Download, "Show your latest download", ShowLatestDownload, 0));
            quick.VerticalAlignment = VerticalAlignment.Bottom;
            var laptop = Ui.MakeCard(new Grid().Add(Ui.Row(laptopIcon, laptopText).Top()).Add(quick), 13);

            // Notes and today
            notesBox = Box("Jot something down");
            notesBox.AcceptsReturn = true; notesBox.TextWrapping = TextWrapping.Wrap;
            notesBox.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            notesBox.Text = cfg.Notes ?? "";
            notesBox.LostKeyboardFocus += (o, e) => SaveNotes();
            var notes = Ui.MakeCard(Ui.Rows("Auto", "*")
                .Add(Ui.Row(Ui.Icon(Ui.Note, 13, Ui.White).M(0, 0, 8, 0), Ui.Text("Notes", 12, Ui.Dim, false)))
                .Add(notesBox.M(0, 6, 0, 0).At(1, 0)), 13);
            todayHead = Ui.Text("", 12, Ui.Dim, false);
            todayText = Ui.Text("", 13, Ui.White, true);
            var today = Ui.Button(Ui.Col(todayHead, todayText), 16, Ui.Card, "Open calendar", () => Show("calendar"));
            today.Padding = new Thickness(13, 9, 13, 10);
            today.HorizontalContentAlignment = HorizontalAlignment.Left;

            var mid = Ui.Rows("*", "10", "*").Add(weather).Add(laptop.At(2, 0));
            var right = Ui.Rows("*", "10", "Auto").Add(notes).Add(today.At(2, 0));
            return Ui.Columns("310", "10", "*", "10", "*").Add(BuildMusic()).Add(mid.At(0, 2)).Add(right.At(0, 4));
        }

        void SaveNotes()
        {
            if (notesBox == null || notesBox.Text == (cfg.Notes ?? "")) return;
            cfg.Notes = notesBox.Text;
            cfg.Save();
        }

        int laptopTick;

        static Button Quick(string glyph, string tip, Action click, double gap)
        {
            return Ui.IconButton(glyph, 36, 15, Ui.CardHi, tip, click).M(0, 0, gap, 0);
        }

        void RefreshLaptop()
        {
            if (laptopText == null || laptopTick++ % 3 != 0) return;
            bool charging;
            int battery = Sys.Battery(out charging);
            laptopIcon.Text = charging ? Ui.Bolt : Ui.BatteryGlyph;
            laptopIcon.Foreground = battery < 0 || charging || battery > 20 ? (charging ? Ui.Green : Ui.White) : Ui.Red;
            laptopText.Text = (battery >= 0 ? battery + "%   " : "") + "CPU " + Sys.Cpu() + "%   RAM " + Sys.Ram() + "%";
        }

        // ---------- Weather ----------

        WeatherInfo weather;
        bool weatherFailed;
        DateTime weatherAt = DateTime.MinValue;

        void StartWeather()
        {
            LoadWeather();
            var t = new DispatcherTimer();
            t.Interval = TimeSpan.FromMinutes(3);
            t.Tick += (o, e) => { if (weatherFailed || (DateTime.UtcNow - weatherAt).TotalMinutes > 30) LoadWeather(); };
            t.Start();
        }

        void LoadWeather()
        {
            weatherAt = DateTime.UtcNow;
            double lat = cfg.Lat, lon = cfg.Lon;
            Task.Run(() =>
            {
                WeatherInfo w = null;
                try { w = Weather.Get(lat, lon); } catch (Exception ex) { Log.Error("weather", ex); }
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (lat != cfg.Lat || lon != cfg.Lon) return;
                    weatherFailed = w == null;
                    if (w != null) weather = w;
                    ShowWeather();
                }));
            });
        }

        void ShowWeather()
        {
            if (wText == null) return;
            if (weather == null) { wText.Text = weatherFailed ? "Weather unavailable" : "Loading weather"; return; }
            wText.Text = Weather.Describe(weather.Code) + ", " + cfg.City;
            wTemp.Text = weather.Temp + "°";
            wRange.Text = "High " + weather.High + "°, low " + weather.Low + "°";
            wIcon.Text = WeatherGlyph();
        }

        string WeatherGlyph()
        {
            if (weather == null) return Ui.Cloud;
            return weather.Code >= 95 ? Ui.Bolt : weather.Code >= 51 ? Ui.Drop : weather.Code >= 3 ? Ui.Cloud : weather.Day ? Ui.Sun : Ui.Moon;
        }

        // ---------- Calendar ----------

        DateTime month, day;
        Grid monthGrid;
        TextBlock monthName, dayName;
        StackPanel planList;
        TextBox planBox;

        static string DayKey(DateTime d) { return d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture); }

        void RefreshToday()
        {
            if (todayHead == null) return;
            todayHead.Text = DateTime.Now.ToString("dddd, d MMMM");
            var all = PlansOn(DateTime.Today);
            var plans = all.Where(p => When(p) == null || When(p).Value > DateTime.Now.AddMinutes(-15)).ToList();
            todayText.Text = all.Count == 0 ? "No plans today" : plans.Count == 0 ? "All done for today" : plans[0].Text + (plans.Count > 1 ? "  +" + (plans.Count - 1) : "");
        }

        FrameworkElement BuildCalendar()
        {
            day = DateTime.Today; month = new DateTime(day.Year, day.Month, 1);
            monthName = Ui.Text("", 13, Ui.White, true).M(6, 0, 0, 0);
            var nav = Ui.Row(
                Ui.TextButton("Today", null, () => { day = DateTime.Today; month = new DateTime(day.Year, day.Month, 1); FillCalendar(); }),
                Ui.IconButton(Ui.Left, 26, 11, Ui.Clear, "Previous month", () => { month = month.AddMonths(-1); FillCalendar(); }),
                Ui.IconButton(Ui.Right, 26, 11, Ui.Clear, "Next month", () => { month = month.AddMonths(1); FillCalendar(); }));
            nav.HorizontalAlignment = HorizontalAlignment.Right;
            monthGrid = new Grid().M(0, 2, 0, 0);
            for (int i = 0; i < 7; i++) monthGrid.ColumnDefinitions.Add(new ColumnDefinition());
            for (int i = 0; i < 7; i++) monthGrid.RowDefinitions.Add(new RowDefinition());
            var left = Ui.MakeCard(Ui.Rows("Auto", "*").Add(new Grid().Add(monthName).Add(nav)).Add(monthGrid.At(1, 0)), 8);

            dayName = Ui.Text("", 13, Ui.White, true);
            planList = Ui.Col();
            planBox = Box("Try 5pm Call mum, then press Enter");
            planBox.KeyDown += (o, e) =>
            {
                if (e.Key != Key.Enter || planBox.Text.Trim().Length == 0) return;
                AddPlan(planBox.Text.Trim());
                planBox.Text = "";
                FillCalendar();
            };
            var entry = new Border(); entry.Background = Ui.CardHi; entry.CornerRadius = new CornerRadius(10); entry.Padding = new Thickness(10, 6, 10, 6); entry.Child = planBox;
            var right = Ui.MakeCard(Ui.Rows("Auto", "*", "Auto").Add(dayName).Add(Ui.Scroll(planList, false).M(0, 8, 0, 8).At(1, 0)).Add(entry.At(2, 0)), 14);
            FillCalendar();
            return Ui.Columns("*", "10", "*").Add(left).Add(right.At(0, 2));
        }

        void FillCalendar()
        {
            monthName.Text = month.ToString("MMMM yyyy");
            dayName.Text = day.ToString("dddd, d MMMM");
            monthGrid.Children.Clear();
            var names = new[] { "Mo", "Tu", "We", "Th", "Fr", "Sa", "Su" };
            for (int i = 0; i < 7; i++)
            {
                var t = Ui.Text(names[i], 11, Ui.Dim, false);
                t.HorizontalAlignment = HorizontalAlignment.Center;
                monthGrid.Children.Add(t.At(0, i));
            }
            var first = month.AddDays(-(((int)month.DayOfWeek + 6) % 7));
            for (int i = 0; i < 42; i++)
            {
                var d = first.AddDays(i);
                if (d.Month != month.Month) continue;
                bool isToday = d == DateTime.Today, has = cfg.Plans.Any(p => p.Date == DayKey(d));
                var txt = Ui.Text(d.Day.ToString(), 12, isToday ? Ui.Panel : has ? Ui.Amber : Ui.White, isToday || has);
                txt.HorizontalAlignment = HorizontalAlignment.Center;
                var b = Ui.Button(txt, 8, isToday ? Ui.White : d == day ? Ui.CardHi : Ui.Clear, null, () => { day = d; FillCalendar(); });
                b.Margin = new Thickness(3, 0, 3, 0);
                monthGrid.Children.Add(b.At(1 + i / 7, i % 7));
            }
            planList.Children.Clear();
            foreach (var p in PlansOn(day))
            {
                var plan = p;
                var t = Ui.Text(p.Text, 13, Ui.White, false);
                t.ToolTip = p.Text;
                planList.Children.Add(Ui.Columns("*", "Auto").Add(t).Add(
                    Ui.IconButton(Ui.Close, 24, 9, Ui.Clear, "Remove plan", () => { RemovePlan(plan); FillCalendar(); }).At(0, 1)));
            }
            if (planList.Children.Count == 0) planList.Children.Add(Ui.Text("Nothing planned", 12, Ui.Dim, false));
        }

        // ---------- Files ----------

        StackPanel fileRow;
        bool draggingOut;

        FrameworkElement BuildFiles()
        {
            fileRow = Ui.Row();
            var icon = Ui.Icon(Ui.Upload, 20, Ui.White);
            var label = Ui.Text("Drop files here", 13, Ui.White, true).M(0, 8, 0, 10);
            label.HorizontalAlignment = HorizontalAlignment.Center;
            var act = Ui.Row(Ui.TextButton("Choose files", null, ChooseFiles).M(0, 0, 8, 0),
                Ui.TextButton("Clear", "Empties the shelf. Your files are not deleted.", () => { cfg.Files.Clear(); cfg.Save(); FillFiles(); }));
            act.HorizontalAlignment = HorizontalAlignment.Center;
            var col = Ui.Col(icon, label, act);
            col.VerticalAlignment = VerticalAlignment.Center;
            var edge = new System.Windows.Shapes.Rectangle();
            edge.RadiusX = edge.RadiusY = 16; edge.Stroke = Ui.CardHi; edge.StrokeThickness = 1.5; edge.StrokeDashArray = new DoubleCollection(new double[] { 4, 3 });
            FillFiles();
            return Ui.Columns("*", "10", "220").Add(Ui.Scroll(fileRow, true))
                .Add(Ui.Rows("*", "8", "48").Add(new Grid().Add(edge).Add(col)).Add(SendTarget().At(2, 0)).At(0, 2));
        }

        void ChooseFiles()
        {
            var d = new Microsoft.Win32.OpenFileDialog();
            d.Multiselect = true;
            hold = true;
            try { if (d.ShowDialog() == true) AddFiles(d.FileNames); }
            finally { hold = false; keepUntil = DateTime.UtcNow.AddSeconds(3); }
        }

        void AddFiles(string[] paths)
        {
            if (paths == null) return;
            foreach (var p in paths)
            {
                cfg.Files.RemoveAll(x => string.Equals(x, p, StringComparison.OrdinalIgnoreCase));
                cfg.Files.Insert(0, p);
            }
            cfg.Save();
            FillFiles();
        }

        static string SizeText(long b)
        {
            if (b < 1024) return b + " B";
            if (b < 1024 * 1024) return (b / 1024.0).ToString("0") + " KB";
            if (b < 1024L * 1024 * 1024) return (b / 1048576.0).ToString("0.0") + " MB";
            return (b / 1073741824.0).ToString("0.0") + " GB";
        }

        void FillFiles()
        {
            if (fileRow == null) return;
            fileRow.Children.Clear();
            foreach (var f in cfg.Files.ToList()) fileRow.Children.Add(FileTile(f));
            if (cfg.Files.Count == 0)
            {
                var t = Ui.Text("Park files here while you work.\nDrag them back out into any app or folder.", 13, Ui.Dim, false);
                t.Margin = new Thickness(6, 0, 0, 0);
                fileRow.Children.Add(t);
            }
        }

        FrameworkElement FileTile(string path)
        {
            bool dir = Directory.Exists(path), there = dir || File.Exists(path);
            var img = new Image(); img.Width = 84; img.Height = 84; img.Stretch = Stretch.Uniform; img.Margin = new Thickness(0, 12, 0, 8);
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            string name = Path.GetFileName(path.TrimEnd('\\'));
            if (name.Length == 0) name = path;
            string ext = Path.GetExtension(path).TrimStart('.').ToUpperInvariant();
            string info = "Missing";
            try { info = dir ? "Folder" : there ? (ext.Length > 0 ? ext + ", " : "") + SizeText(new FileInfo(path).Length) : "Missing"; } catch { }
            var col = Ui.Col(img, Ui.Text(name, 12, Ui.White, true), Ui.Text(info, 11, Ui.Dim, false));
            var remove = Ui.IconButton(Ui.Close, 22, 9, Ui.Solid, "Remove from shelf", () => { cfg.Files.Remove(path); cfg.Save(); FillFiles(); });
            remove.HorizontalAlignment = HorizontalAlignment.Right; remove.VerticalAlignment = VerticalAlignment.Top;
            remove.Visibility = Visibility.Hidden;
            var phone = Ui.IconButton(Ui.Phone, 22, 10, Ui.Solid, "Send to phone", () => SendToPhone(new[] { path }));
            phone.HorizontalAlignment = HorizontalAlignment.Left; phone.VerticalAlignment = VerticalAlignment.Top;
            phone.Visibility = Visibility.Hidden;
            var card = Ui.MakeCard(new Grid().Add(col).Add(remove).Add(phone), 10);
            card.Width = 122; card.Margin = new Thickness(0, 0, 8, 0); card.ToolTip = path; card.Cursor = Cursors.Hand;
            card.MouseEnter += (o, e) => { remove.Visibility = Visibility.Visible; if (there && !dir) phone.Visibility = Visibility.Visible; };
            card.MouseLeave += (o, e) => remove.Visibility = phone.Visibility = Visibility.Hidden;
            if (there) apps.Image(path, 168, false, b => Dispatcher.BeginInvoke(new Action(() => img.Source = b)));

            Point start = new Point(); bool pressed = false;
            card.MouseLeftButtonDown += (o, e) => { start = e.GetPosition(this); pressed = true; };
            card.MouseLeave += (o, e) => { if (Mouse.LeftButton != MouseButtonState.Pressed) pressed = false; };
            card.MouseMove += (o, e) =>
            {
                if (!pressed || e.LeftButton != MouseButtonState.Pressed || !there) return;
                var d = e.GetPosition(this) - start;
                if (Math.Abs(d.X) < 5 && Math.Abs(d.Y) < 5) return;
                pressed = false; draggingOut = true;
                try
                {
                    var data = new DataObject();
                    var list = new StringCollection(); list.Add(path);
                    data.SetFileDropList(list);
                    DragDrop.DoDragDrop(card, data, DragDropEffects.Copy | DragDropEffects.Link);
                }
                catch (Exception ex) { Log.Error("drag out", ex); }
                finally { draggingOut = false; }
            };
            card.MouseLeftButtonUp += (o, e) => { if (pressed && there) Sys.Open(path, null); pressed = false; };
            return card;
        }

        // ---------- Controls ----------

        Slider volume, bright;
        TextBlock volIcon, volText, brightText, stats;
        bool settingLevels, awake;
        int statTick;
        readonly List<Action> tileStates = new List<Action>();

        FrameworkElement BuildControls()
        {
            volume = new Slider(); volume.Maximum = 100;
            bright = new Slider(); bright.Minimum = 1; bright.Maximum = 100;
            volIcon = Ui.Icon(Ui.Vol, 16, Ui.White);
            volText = Ui.Text("", 12, Ui.Dim, false); brightText = Ui.Text("", 12, Ui.Dim, false);
            volText.HorizontalAlignment = brightText.HorizontalAlignment = HorizontalAlignment.Right;
            volume.ValueChanged += (o, e) => { volText.Text = (int)e.NewValue + "%"; if (!settingLevels) Volume.Level = e.NewValue / 100; };
            bright.ValueChanged += (o, e) => { brightText.Text = (int)e.NewValue + "%"; if (!settingLevels) Brightness.Set((int)e.NewValue); };
            var mute = Ui.Button(volIcon, 14, Ui.Clear, "Mute", () => { Volume.Muted = !Volume.Muted; ReadVolume(); });
            mute.Width = mute.Height = 28;
            var sun = Ui.Icon(Ui.Sun, 16, Ui.White);
            stats = Ui.Text("", 12, Ui.Dim, false);
            stats.HorizontalAlignment = HorizontalAlignment.Center;
            var card = Ui.MakeCard(Ui.Rows("*", "*", "Auto")
                .Add(Ui.Columns("32", "*", "44").Add(mute).Add(volume.M(6, 0, 0, 0).At(0, 1)).Add(volText.At(0, 2)))
                .Add(Ui.Columns("32", "*", "44").Add(sun).Add(bright.M(6, 0, 0, 0).At(0, 1)).Add(brightText.At(0, 2)).At(1, 0))
                .Add(stats.M(0, 8, 0, 0).At(2, 0)), 16);

            var tiles = new System.Windows.Controls.Primitives.UniformGrid();
            tiles.Columns = 5; tiles.Rows = 2;
            Tile(tiles, Ui.Moon, "Dark mode", () => Sys.DarkMode, () => Sys.DarkMode = !Sys.DarkMode);
            Tile(tiles, Ui.Coffee, "Stay awake", () => awake, () =>
            {
                awake = !awake;
                Native.SetThreadExecutionState(awake ? 0x80000003 : 0x80000000);
            });
            Tile(tiles, Ui.Camera, "Screenshot", null, () => { CloseBar(); Later(350, () => Sys.Open("ms-screenclip:", null)); });
            Tile(tiles, Ui.Record, "Record", null, () => Show("record"));
            Tile(tiles, Ui.Lock, "Lock", null, () => { CloseBar(); Native.LockWorkStation(); });
            Tile(tiles, Ui.Wifi, "Wi-Fi", null, () => Sys.Open("ms-settings:network-wifi", null));
            Tile(tiles, Ui.Bluetooth, "Bluetooth", null, () => Sys.Open("ms-settings:bluetooth", null));
            Tile(tiles, Ui.Desktop, "Desktop", null, () =>
            {
                Native.keybd_event(0x5B, 0, 0, IntPtr.Zero); Native.Key(0x44); Native.keybd_event(0x5B, 0, 2, IntPtr.Zero);
            });
            Tile(tiles, Ui.Film, "Recordings", null, () => { Directory.CreateDirectory(RecordDir); Sys.Open(RecordDir, null); });
            Tile(tiles, Ui.Power, "Power", null, () => Sys.Open("ms-settings:powersleep", null));
            LoadLevels();
            return Ui.Columns("296", "6", "*").Add(card).Add(tiles.At(0, 2));
        }

        void Later(int ms, Action a)
        {
            var t = new DispatcherTimer();
            t.Interval = TimeSpan.FromMilliseconds(ms);
            t.Tick += (o, e) => { t.Stop(); a(); };
            t.Start();
        }

        void Tile(Panel p, string glyph, string name, Func<bool> state, Action click)
        {
            var i = Ui.Icon(glyph, 18, Ui.White);
            var t = Ui.Text(name, 12, Ui.White, false).M(0, 8, 0, 0);
            t.HorizontalAlignment = HorizontalAlignment.Center;
            Button b = null;
            Action paint = () =>
            {
                bool on = state != null && state();
                b.Background = on ? Ui.White : Ui.Card;
                i.Foreground = t.Foreground = on ? Ui.Panel : Ui.White;
            };
            b = Ui.Button(Ui.Col(i, t), 16, Ui.Card, name, () => { click(); paint(); });
            b.Margin = new Thickness(4, p.Children.Count < 5 ? 0 : 4, 4, p.Children.Count < 5 ? 4 : 0);
            paint();
            if (state != null) tileStates.Add(paint);
            p.Children.Add(b);
        }

        void ReadVolume()
        {
            double v = Volume.Level;
            settingLevels = true;
            if (v >= 0) volume.Value = Math.Round(v * 100); else volText.Text = "None";
            settingLevels = false;
            volume.IsEnabled = v >= 0;
            volIcon.Text = Volume.Muted ? Ui.Mute : Ui.Vol;
        }

        void LoadLevels()
        {
            if (volume == null) return;
            ReadVolume();
            foreach (var p in tileStates) p();
            Task.Run(() =>
            {
                int b = Brightness.Read();
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    settingLevels = true;
                    bright.IsEnabled = b >= 0;
                    if (b >= 0) bright.Value = b; else brightText.Text = "N/A";
                    settingLevels = false;
                }));
            });
        }

        void RefreshControls()
        {
            if (stats == null) return;
            if (Mouse.LeftButton != MouseButtonState.Pressed) ReadVolume();
            if (statTick++ % 3 != 0) return;
            bool charging;
            int bat = Sys.Battery(out charging);
            stats.Text = "CPU " + Sys.Cpu() + "%     RAM " + Sys.Ram() + "%" + (bat >= 0 ? "     Battery " + bat + "%" + (charging ? ", charging" : "") : "");
        }

        // ---------- Settings ----------

        FrameworkElement BuildSettings()
        {
            var status = Ui.Text("", 11, Ui.Dim, false);
            var city = Box("City"); city.Text = cfg.City;
            Action find = () =>
            {
                string q = city.Text.Trim();
                if (q.Length == 0) return;
                status.Text = "Looking up " + q;
                Task.Run(() =>
                {
                    string name = null; double la = 0, lo = 0; bool ok = false, err = false;
                    try { ok = Weather.Find(q, out name, out la, out lo); } catch (Exception ex) { err = true; Log.Error("city", ex); }
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        if (!ok) { status.Text = err ? "Couldn't connect. Try again." : "No city by that name"; return; }
                        cfg.City = name; cfg.Lat = la; cfg.Lon = lo; cfg.Save();
                        city.Text = name; status.Text = "Weather set to " + name;
                        weather = null;
                        LoadWeather();
                    }));
                });
            };
            city.KeyDown += (o, e) => { if (e.Key == Key.Enter) find(); };
            var cityBox = new Border(); cityBox.Background = Ui.CardHi; cityBox.CornerRadius = new CornerRadius(10); cityBox.Padding = new Thickness(10, 5, 10, 5); cityBox.Child = city;
            var cityRow = Ui.Columns("90", "*", "Auto").Add(Ui.Text("Weather city", 12, Ui.White, false)).Add(cityBox.At(0, 1)).Add(Ui.TextButton("Set", null, find).M(8, 0, 0, 0).At(0, 2));

            var left = Ui.MakeCard(Ui.Col(
                cityRow, status.M(90, 2, 0, 6),
                Choice("Opens from", new[] { "Centre", "Half", "Full" }, new[] { 35, 50, 100 }, () => cfg.Trigger, v => cfg.Trigger = v),
                Choice("After focus", new[] { "Break", "Repeat", "Stop" }, new[] { 1, 2, 0 }, () => !cfg.FocusBreaks ? 0 : cfg.FocusRepeat ? 2 : 1, v => { cfg.FocusBreaks = v > 0; cfg.FocusRepeat = v == 2; }),
                Choice("Remind before", new[] { "5 min", "10 min", "30 min" }, new[] { 5, 10, 30 }, () => cfg.RemindBefore, v => cfg.RemindBefore = v)), 14);
            var right = Ui.MakeCard(Ui.Col(
                Switch("Start with Windows", () => Settings.RunAtStartup, v => Settings.RunAtStartup = v),
                Switch("Pill for music and timer", () => cfg.ShowPill, v => cfg.ShowPill = v),
                Switch("Song and charger pop-ups", () => cfg.Popups, v => cfg.Popups = v),
                Switch("Frosted glass", () => cfg.Glass, v => { cfg.Glass = v; if (!v) Ui.Animate(glass, OpacityProperty, 0, 200, 0); else if (glass.Background != null) Ui.Animate(glass, OpacityProperty, 1, 200, 0); }),
                Switch("Hide in fullscreen apps", () => cfg.PauseInFullscreen, v => cfg.PauseInFullscreen = v),
                Quit()), 14);
            var reset = Ui.IconButton(Ui.Reset, 26, 11, Ui.CardHi, "Reset widget positions", () => { cfg.Spots.Clear(); cfg.Save(); foreach (var w in widgets.Values) w.Place(); });
            var desk = Ui.MakeCard(Ui.Col(
                Switch("Dock", () => cfg.Dock, v => { cfg.Dock = v; UpdateDock(); }),
                Switch("Desktop clock", () => cfg.WidgetClock, v => { cfg.WidgetClock = v; UpdateWidget(); }),
                Switch("Weather", () => cfg.WidgetWeather, v => { cfg.WidgetWeather = v; UpdateWidget(); }),
                Switch("Next plan", () => cfg.WidgetPlan, v => { cfg.WidgetPlan = v; UpdateWidget(); }),
                Switch("Lock in place", () => cfg.WidgetLock, v => { cfg.WidgetLock = v; UpdateWidget(); }),
                Ui.Columns("*", "Auto").Add(Choice(null, new[] { "S", "M", "L" }, new[] { 75, 100, 130 }, () => cfg.WidgetSize, v => { cfg.WidgetSize = v; UpdateWidget(); })).Add(reset.At(0, 1))), 14);
            return Ui.Columns("*", "10", "228", "10", "178").Add(left).Add(right.At(0, 2)).Add(desk.At(0, 4));
        }

        FrameworkElement Quit()
        {
            var b = Ui.TextButton("Quit NotchBar", null, Shutdown);
            var keys = Ui.Text(hotkey ?? "", 12, Ui.Dim, false);
            keys.ToolTip = "Opens search from anywhere";
            return Ui.Columns("*", "Auto").Add(keys).Add(b.At(0, 1)).M(0, 6, 0, 0);
        }

        FrameworkElement Choice(string label, string[] names, int[] values, Func<int> get, Action<int> set)
        {
            var row = Ui.Row();
            Action paint = null;
            for (int i = 0; i < names.Length; i++)
            {
                int v = values[i];
                row.Children.Add(Ui.TextButton(names[i], null, () => { set(v); cfg.Save(); paint(); }).M(0, 0, 6, 0));
            }
            paint = () =>
            {
                for (int i = 0; i < values.Length; i++)
                {
                    var b = (Button)row.Children[i];
                    bool on = values[i] == get();
                    b.Background = on ? Ui.White : Ui.CardHi;
                    ((TextBlock)b.Content).Foreground = on ? Ui.Panel : Ui.White;
                }
            };
            paint();
            return Ui.Columns(label == null ? "0" : "90", "*").Add(Ui.Text(label ?? "", 12, Ui.White, false)).Add(row.At(0, 1)).M(0, 4, 0, label == null ? 0 : 4);
        }

        FrameworkElement Switch(string label, Func<bool> get, Action<bool> set)
        {
            var knob = new Border(); knob.Width = knob.Height = 14; knob.CornerRadius = new CornerRadius(7);
            Button b = null;
            Action paint = () =>
            {
                bool on = get();
                knob.HorizontalAlignment = on ? HorizontalAlignment.Right : HorizontalAlignment.Left;
                knob.Background = on ? Ui.Panel : Ui.Dim;
                b.Background = on ? Ui.White : Ui.CardHi;
            };
            b = Ui.Button(knob, 10, Ui.CardHi, label, () => { set(!get()); cfg.Save(); paint(); });
            b.Width = 38; b.Height = 20; b.Padding = new Thickness(3);
            b.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            paint();
            return Ui.Columns("*", "Auto").Add(Ui.Text(label, 12, Ui.White, false)).Add(b.At(0, 1)).M(0, 3, 0, 3);
        }
    }
}
