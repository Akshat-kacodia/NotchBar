using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Media;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace NotchBar
{
    // Focus sessions: timer, breaks, blocking, background sound, and a record of time spent.
    partial class Bar
    {
        DateTime? focusEnd;      // running
        TimeSpan? focusLeft;     // paused
        TimeSpan focusLength;    // full length of the session or break in progress
        bool onBreak;
        int cycle;               // sessions finished in this run, for the long break
        int stopped;             // times a distraction was closed this session
        string siteSeen; DateTime siteSince;
        IntPtr guardWindow; OpenWindow guardApp;

        bool FocusActive { get { return focusEnd != null || focusLeft != null; } }

        int NextBreak(int finished) { return finished > 0 && finished % 4 == 0 ? 15 : cfg.FocusMinutes >= 50 ? 10 : 5; }

        TimeSpan FocusRemaining()
        {
            if (focusEnd != null) { var t = focusEnd.Value - DateTime.UtcNow; return t > TimeSpan.Zero ? TimeSpan.FromSeconds(Math.Ceiling(t.TotalSeconds)) : TimeSpan.Zero; }
            return focusLeft ?? TimeSpan.FromMinutes(cfg.FocusMinutes);
        }

        void StartFocus()
        {
            onBreak = false; stopped = 0; focusLeft = null;
            focusLength = TimeSpan.FromMinutes(cfg.FocusMinutes);
            focusEnd = DateTime.UtcNow + focusLength;
            string t = (cfg.FocusTask ?? "").Trim();
            if (t.Length > 0)
            {
                cfg.FocusRecent.RemoveAll(x => x.Equals(t, StringComparison.OrdinalIgnoreCase));
                cfg.FocusRecent.Insert(0, t);
                if (cfg.FocusRecent.Count > 6) cfg.FocusRecent.RemoveRange(6, cfg.FocusRecent.Count - 6);
                cfg.Save();
            }
            RefreshFocus();
        }

        void PauseFocus()
        {
            if (focusEnd != null) { focusLeft = FocusRemaining(); focusEnd = null; }
            else if (focusLeft != null) { focusEnd = DateTime.UtcNow + focusLeft.Value; focusLeft = null; }
            RefreshFocus();
        }

        void ExtendFocus()
        {
            var five = TimeSpan.FromMinutes(5);
            if (focusEnd != null) focusEnd += five; else if (focusLeft != null) focusLeft += five; else return;
            focusLength += five;
            RefreshFocus();
        }

        // Ends the session or break. A stopped session still counts once it reaches five minutes.
        void EndFocus()
        {
            if (FocusActive && !onBreak)
            {
                int done = (int)(focusLength - FocusRemaining()).TotalMinutes;
                if (done >= 5) Credit(done, false);
            }
            focusEnd = null; focusLeft = null; onBreak = false; cycle = 0;
            RefreshFocus();
        }

        void Credit(int minutes, bool finished)
        {
            string k = DayKey(DateTime.Today), t = (cfg.FocusTask ?? "").Trim();
            FocusDay d;
            if (!cfg.FocusLog.TryGetValue(k, out d)) cfg.FocusLog[k] = d = new FocusDay();
            d.Minutes += minutes;
            if (finished) d.Sessions++;
            if (t.Length > 0)
            {
                if (d.Tasks == null) d.Tasks = new Dictionary<string, int>();
                int m; d.Tasks.TryGetValue(t, out m);
                d.Tasks[t] = m + minutes;
            }
            cfg.Save();
        }

        void TickTimer()
        {
            SyncSound();
            GuardFocus();
            if (focusEnd == null || DateTime.UtcNow < focusEnd.Value) return;
            string head, text;
            focusEnd = null; focusLeft = null;
            if (onBreak)
            {
                onBreak = false;
                head = "Break over"; text = "Ready for another session?";
                if (cfg.FocusRepeat) { StartFocus(); text = "The next session has started."; }
            }
            else
            {
                int before = MinutesOn(DateTime.Today);
                Credit((int)Math.Round(focusLength.TotalMinutes), true);
                cycle++;
                bool goal = before < cfg.FocusGoal && MinutesOn(DateTime.Today) >= cfg.FocusGoal;
                head = goal ? "Daily goal reached" : "Session finished"; text = "Well done.";
                if (cfg.FocusBreaks)
                {
                    int b = NextBreak(cycle);
                    onBreak = true;
                    focusLength = TimeSpan.FromMinutes(b);
                    focusEnd = DateTime.UtcNow + focusLength;
                    text = "Take a " + b + " minute break.";
                }
            }
            SystemSounds.Exclamation.Play();
            Tell(head, text);
            RefreshFocus();
            Native.POINT p;
            Native.GetCursorPos(out p);
            if (!Native.FullscreenApp(Native.Monitor(p))) OpenFor(6, "focus");
        }

        // ---------- Blocking ----------

        int BlockedCount { get { return cfg.BlockedApps.Count + cfg.BlockedSites.Count; } }

        void GuardFocus()
        {
            if (focusEnd == null || onBreak || !cfg.FocusBlock || BlockedCount == 0) { siteSeen = null; return; }
            IntPtr h = Native.GetForegroundWindow();
            if (h == IntPtr.Zero || h == hwnd || Native.IsShell(h)) { siteSeen = null; return; }
            if (h != guardWindow || guardApp == null) { guardWindow = h; guardApp = OpenWindows.WhoIs(h, apps.All, cfg.Pinned ?? new List<string>()); }
            if (guardApp == null) return;
            if (cfg.BlockedApps.Contains(guardApp.App)) { Hide(h, guardApp.Name); return; }

            string site = Logic.IsBrowser(guardApp.Exe) ? Logic.Site(OpenWindows.TitleOf(h), cfg.BlockedSites) : null;
            if (site == null) { siteSeen = null; return; }
            // Closing a tab could lose work, so there is time to switch away before the browser is minimised.
            if (site != siteSeen) { siteSeen = site; siteSince = DateTime.UtcNow; Pop(Ui.Timer, site + " is blocked", "Switch tabs, or the browser will be minimised", false); }
            else if ((DateTime.UtcNow - siteSince).TotalSeconds > 6) { siteSeen = null; Hide(h, site); }
        }

        void Hide(IntPtr h, string name)
        {
            stopped++;
            OpenWindows.ShowWindowAsync(h, 6);
            Pop(Ui.Timer, name + " is blocked", "Until " + focusEnd.Value.ToLocalTime().ToString("t"), false);
        }

        // ---------- Background sound ----------

        static readonly string[] Sounds = { "Off", "Rain", "Brown noise" };
        SoundPlayer player;
        string playing = "";
        DateTime previewUntil = DateTime.MinValue;

        // Plays only while a session is running, or briefly when a sound is chosen.
        void SyncSound()
        {
            bool on = (focusEnd != null && !onBreak) || DateTime.UtcNow < previewUntil;
            string want = on && cfg.FocusSound != "Off" ? cfg.FocusSound ?? "" : "";
            if (want == playing) return;
            playing = want;
            if (player != null) { player.Stop(); player.Dispose(); player = null; }
            if (want.Length == 0) return;
            Task.Run(() =>
            {
                try
                {
                    var p = new SoundPlayer(new MemoryStream(Noise.Wav(want, 40)));
                    p.Load();
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        if (playing != want || player != null) { p.Dispose(); return; }
                        player = p;
                        p.PlayLooping();
                    }));
                }
                catch (Exception ex) { Log.Error("focus sound", ex); }
            });
        }

        void NextSound()
        {
            int i = Array.IndexOf(Sounds, cfg.FocusSound ?? "Off");
            cfg.FocusSound = Sounds[(i + 1) % Sounds.Length];
            cfg.Save();
            previewUntil = DateTime.UtcNow.AddSeconds(5);
            SyncSound();
        }

        // ---------- The page ----------

        Ellipse fRing;
        TextBlock fClock, fState, fToday, fGoal, fStreak, fTop, fDetail;
        Border fGoalFill, fMiddle;
        TextBox fTask;
        StackPanel fWeek;
        bool choosing;
        string fShown;

        FrameworkElement BuildFocus()
        {
            // Nothing is blocked until the switch is on. This is only a sensible starting list.
            if (!cfg.FocusSetup)
            {
                cfg.FocusSetup = true;
                if (BlockedCount == 0) cfg.BlockedSites.AddRange(new[] { "Instagram", "X", "Reddit", "Facebook", "Netflix" });
                cfg.Save();
            }
            const double size = 150, line = 9;
            var track = new Ellipse(); track.Width = track.Height = size; track.Stroke = Ui.CardHi; track.StrokeThickness = line;
            fRing = new Ellipse(); fRing.Width = fRing.Height = size; fRing.StrokeThickness = line; fRing.StrokeDashCap = PenLineCap.Round;
            fRing.RenderTransformOrigin = new Point(0.5, 0.5); fRing.RenderTransform = new RotateTransform(-90);
            fClock = Ui.Text("", 32, Ui.White, true); fState = Ui.Text("", 11, Ui.Dim, false);
            fClock.HorizontalAlignment = fState.HorizontalAlignment = HorizontalAlignment.Center;
            var centre = Ui.Col(fClock, fState); centre.VerticalAlignment = VerticalAlignment.Center;
            var ring = Ui.MakeCard(new Grid().Add(track).Add(fRing).Add(centre), 14);

            fMiddle = new Border(); fMiddle.Background = Ui.Card; fMiddle.CornerRadius = new CornerRadius(16); fMiddle.Padding = new Thickness(14);
            fShown = null; choosing = false;

            fToday = Ui.Text("", 24, Ui.White, true);
            fGoal = Ui.Text("", 12, Ui.Dim, false).M(6, 6, 0, 0);
            var goal = Ui.Button(Ui.Row(fToday, fGoal), 6, Ui.Clear, "Click to change your daily goal", () =>
            {
                var g = new[] { 30, 60, 120, 180, 240, 360 };
                cfg.FocusGoal = g[(Array.IndexOf(g, cfg.FocusGoal) + 1) % g.Length];
                cfg.Save(); RefreshFocus();
            });
            goal.HorizontalAlignment = HorizontalAlignment.Left;
            fGoalFill = new Border(); fGoalFill.Background = Ui.Amber; fGoalFill.CornerRadius = new CornerRadius(2.5); fGoalFill.HorizontalAlignment = HorizontalAlignment.Left; fGoalFill.Width = 0;
            var bar = new Border(); bar.Background = Ui.CardHi; bar.CornerRadius = new CornerRadius(2.5); bar.Height = 5; bar.Width = 144; bar.Child = fGoalFill; bar.HorizontalAlignment = HorizontalAlignment.Left;
            fStreak = Ui.Text("", 12, Ui.Dim, false); fTop = Ui.Text("", 12, Ui.Dim, false);
            fWeek = Ui.Row(); fWeek.Height = 48; fWeek.VerticalAlignment = VerticalAlignment.Bottom;
            var right = Ui.MakeCard(Ui.Rows("Auto", "Auto", "Auto", "Auto", "*")
                .Add(goal).Add(bar.M(0, 5, 0, 7).At(1, 0)).Add(fStreak.At(2, 0)).Add(fTop.At(3, 0)).Add(fWeek.At(4, 0)), 14);
            RefreshFocus();
            return Ui.Columns("178", "10", "*", "10", "172").Add(ring).Add(fMiddle.At(0, 2)).Add(right.At(0, 4));
        }

        // Before a session: what, how long, and what to keep away.
        FrameworkElement SetupView()
        {
            fDetail = null;
            fTask = Box("What will you work on?");
            fTask.Text = cfg.FocusTask ?? "";
            fTask.LostKeyboardFocus += (o, e) => SaveTask();
            fTask.KeyDown += (o, e) => { if (e.Key == System.Windows.Input.Key.Enter) { e.Handled = true; SaveTask(); StartFocus(); } };
            var task = new Border(); task.Background = Ui.CardHi; task.CornerRadius = new CornerRadius(10); task.Padding = new Thickness(11, 6, 11, 7); task.Child = fTask;

            // Today's plans first, then recent work.
            var ideas = Ui.Row(); ideas.Height = 26;
            foreach (var t in PlansOn(DateTime.Today).Select(p => p.Text).Concat(cfg.FocusRecent).Distinct(StringComparer.OrdinalIgnoreCase).Where(x => x != cfg.FocusTask).Take(5))
            {
                string text = t;
                var b = Ui.TextButton(t, "Work on this", () => { fTask.Text = text; SaveTask(); });
                ((TextBlock)b.Content).MaxWidth = 130;
                ideas.Children.Add(b.M(0, 0, 6, 0));
            }
            if (ideas.Children.Count == 0) ideas.Children.Add(Ui.Text("Today's plans and recent work will appear here.", 12, Ui.Dim, false));

            var start = Ui.Button(Ui.Text("Start", 14, Ui.Panel, true), 17, Ui.White, "Start the session", () => { SaveTask(); StartFocus(); });
            start.Width = 88; start.Height = 34; start.HorizontalAlignment = HorizontalAlignment.Right;
            var length = Choice(null, new[] { "15", "25", "50", "90" }, new[] { 15, 25, 50, 90 }, () => cfg.FocusMinutes, v => { cfg.FocusMinutes = v; RefreshFocus(); });

            Button block = null, sound = null;
            block = Ui.TextButton("Block distractions", "Minimises the apps and sites you chose", () => { cfg.FocusBlock = !cfg.FocusBlock; cfg.Save(); PaintToggle(block, cfg.FocusBlock); });
            PaintToggle(block, cfg.FocusBlock);
            var choose = Ui.TextButton("Choose", "Pick what gets blocked", () => { choosing = true; RefreshFocus(); });
            sound = Ui.TextButton("", "Background sound while you focus", () => { NextSound(); PaintSound(sound); });
            PaintSound(sound);
            return Ui.Rows("Auto", "Auto", "*", "Auto").Add(task).Add(Ui.Scroll(ideas, true).M(0, 7, 0, 0).At(1, 0))
                .Add(new Grid().Add(length).Add(start).At(2, 0))
                .Add(Ui.Row(block.M(0, 0, 6, 0), choose.M(0, 0, 6, 0), sound).At(3, 0));
        }

        void PaintSound(Button b)
        {
            string s = cfg.FocusSound ?? "Off";
            ((TextBlock)b.Content).Text = s == "Off" ? "Sound off" : s;
            PaintToggle(b, s != "Off");
        }

        // During a session or break: as little as possible.
        FrameworkElement WorkView()
        {
            bool paused = focusEnd == null;
            fTask = null;
            string name = onBreak ? "Rest your eyes and stretch" : string.IsNullOrEmpty(cfg.FocusTask) ? "Stay with one thing" : cfg.FocusTask;
            var title = Ui.Text(name, 19, Ui.White, true); title.ToolTip = name;
            fDetail = Ui.Text("", 12, Ui.Dim, false).M(0, 3, 0, 0);
            fDetail.TextWrapping = TextWrapping.Wrap;

            // Four dots, one for each session before the long break.
            var dots = Ui.Row();
            int done = onBreak && cycle % 4 == 0 ? 4 : cycle % 4;
            for (int i = 0; i < 4; i++)
            {
                var d = new Ellipse(); d.Width = d.Height = 9; d.Margin = new Thickness(0, 0, 6, 0);
                d.Fill = i < done ? Ui.Amber : Ui.CardHi;
                if (i == done && !onBreak) { d.Stroke = Ui.Amber; d.StrokeThickness = 1.5; }
                dots.Children.Add(d);
            }
            int next = NextBreak(cycle + 1);
            dots.Children.Add(Ui.Text(onBreak ? done + " of 4 done" : cfg.FocusBreaks ? next + " min break next" : "No break after this", 12, Ui.Dim, false).M(4, 0, 0, 0));
            dots.VerticalAlignment = VerticalAlignment.Center;

            var main = Ui.TextButton(onBreak ? "Skip break" : paused ? "Resume" : "Pause", null, () => { if (onBreak) StartFocus(); else PauseFocus(); });
            PaintToggle(main, true);
            Button sound = null;
            sound = Ui.TextButton("", "Background sound while you focus", () => { NextSound(); PaintSound(sound); });
            PaintSound(sound);
            var row = Ui.Row(main.M(0, 0, 6, 0), Ui.TextButton("+5 min", null, ExtendFocus).M(0, 0, 6, 0),
                Ui.TextButton("End", onBreak ? "End the break and stop" : "Stop now. Five minutes or more still count.", EndFocus).M(0, 0, 6, 0));
            if (!onBreak) row.Children.Add(sound);
            return Ui.Rows("Auto", "Auto", "*", "Auto").Add(title).Add(fDetail.At(1, 0)).Add(dots.At(2, 0)).Add(row.At(3, 0));
        }

        FrameworkElement ChooseView()
        {
            fTask = null; fDetail = null;
            var sites = new WrapPanel();
            foreach (var s in Logic.Sites)
            {
                string site = s;
                Button b = null;
                b = Ui.TextButton(site, null, () => { Flip(cfg.BlockedSites, site); PaintToggle(b, cfg.BlockedSites.Contains(site)); });
                b.Margin = new Thickness(0, 0, 5, 5);
                PaintToggle(b, cfg.BlockedSites.Contains(site));
                sites.Children.Add(b);
            }
            var icons = new WrapPanel();
            foreach (var id in (cfg.Pinned ?? new List<string>()).Union(cfg.BlockedApps))
            {
                var a = apps.All.FirstOrDefault(x => x.Id == id);
                if (a == null) continue;
                var img = new Image(); img.Width = img.Height = 24;
                LoadIcon(img, AppIndex.ShellPath(a.Id));
                Button b = null;
                Action paint = () => { bool on = cfg.BlockedApps.Contains(a.Id); b.Background = on ? Ui.White : Ui.Clear; img.Opacity = on ? 1 : 0.55; };
                b = Ui.Button(img, 9, Ui.Clear, a.Name, () => { Flip(cfg.BlockedApps, a.Id); paint(); });
                b.Width = b.Height = 34; b.Margin = new Thickness(0, 0, 3, 3);
                paint();
                icons.Children.Add(b);
            }
            var done = Ui.TextButton("Done", null, () => { choosing = false; RefreshFocus(); });
            done.HorizontalAlignment = HorizontalAlignment.Right;
            return Ui.Rows("Auto", "*").Add(new Grid().Add(Ui.Text("Highlighted ones are blocked", 12, Ui.Dim, false)).Add(done))
                .Add(Ui.Scroll(Ui.Col(sites, icons), false).M(0, 8, 0, 0).At(1, 0));
        }

        void SaveTask()
        {
            if (fTask == null) return;
            string t = fTask.Text.Trim();
            if (t == (cfg.FocusTask ?? "")) return;
            cfg.FocusTask = t;
            cfg.Save();
        }

        void Flip(List<string> list, string x) { if (!list.Remove(x)) { list.Add(x); cfg.FocusBlock = true; } cfg.Save(); }

        static void PaintToggle(Button b, bool on)
        {
            b.Background = on ? Ui.White : Ui.CardHi;
            ((TextBlock)b.Content).Foreground = on ? Ui.Panel : Ui.White;
        }

        static string Span(int minutes) { return minutes < 60 ? minutes + "m" : minutes / 60 + "h" + (minutes % 60 == 0 ? "" : " " + minutes % 60 + "m"); }

        int MinutesOn(DateTime d) { FocusDay f; return cfg.FocusLog.TryGetValue(DayKey(d), out f) ? f.Minutes : 0; }

        void RefreshFocus()
        {
            if (fClock == null || tab != "focus") return;
            bool on = focusEnd != null;
            Brush tone = onBreak ? Ui.Green : on ? Ui.Amber : Ui.White;
            var left = FocusRemaining();

            // The middle is rebuilt only when the situation changes, so typing is never interrupted.
            string view = FocusActive ? "work" + onBreak + on + cycle : choosing ? "choose" : "setup";
            if (view != fShown)
            {
                fShown = view;
                if (FocusActive) choosing = false;
                fMiddle.Child = FocusActive ? WorkView() : choosing ? ChooseView() : SetupView();
            }

            fClock.Text = Clock(left); fClock.Foreground = tone;
            fState.Text = onBreak ? "break" : on ? "left" : FocusActive ? "paused" : "minutes";
            double part = FocusActive && focusLength > TimeSpan.Zero ? Math.Min(1, left.TotalSeconds / focusLength.TotalSeconds) : 1;
            double round = Math.PI * (fRing.Width - fRing.StrokeThickness) / fRing.StrokeThickness;
            fRing.Stroke = FocusActive ? tone : Ui.CardHi;
            fRing.StrokeDashArray = part >= 1 ? null : new DoubleCollection(new[] { Math.Max(0.01, part * round), round * 2 });
            if (fDetail != null && FocusActive)
            {
                string until = on ? "Until " + focusEnd.Value.ToLocalTime().ToString("t") : "Paused. Nothing is blocked.";
                if (!onBreak && on && cfg.FocusBlock && BlockedCount > 0)
                    until += stopped == 0 ? ". Blocking " + BlockedCount + "." : ". Distractions stopped: " + stopped + ".";
                fDetail.Text = until;
            }

            int today = MinutesOn(DateTime.Today), streak = 0;
            // Today only adds to the streak, it does not break it until the day is over.
            for (var d = today > 0 ? DateTime.Today : DateTime.Today.AddDays(-1); MinutesOn(d) > 0; d = d.AddDays(-1)) streak++;
            fToday.Text = Span(today);
            fGoal.Text = "of " + Span(cfg.FocusGoal);
            fGoalFill.Width = 144.0 * Math.Min(1, today / (double)Math.Max(1, cfg.FocusGoal));
            fGoalFill.Background = today >= cfg.FocusGoal ? Ui.Green : Ui.Amber;
            fStreak.Text = streak == 0 ? "Start a streak today" : streak + " day streak";
            FocusDay fd;
            var top = cfg.FocusLog.TryGetValue(DayKey(DateTime.Today), out fd) && fd.Tasks != null && fd.Tasks.Count > 0 ? fd.Tasks.OrderByDescending(x => x.Value).First() : new KeyValuePair<string, int>(null, 0);
            fTop.Text = top.Key == null ? "" : Span(top.Value) + " on " + top.Key;
            fTop.ToolTip = top.Key == null ? null : string.Join("\n", fd.Tasks.OrderByDescending(x => x.Value).Select(x => Span(x.Value) + "  " + x.Key));

            int best = Math.Max(60, Enumerable.Range(0, 7).Max(i => MinutesOn(DateTime.Today.AddDays(-i))));
            fWeek.Children.Clear();
            for (int i = 6; i >= 0; i--)
            {
                var d = DateTime.Today.AddDays(-i);
                int m = MinutesOn(d);
                var b = new Border();
                b.Width = 14; b.Height = 4 + 28.0 * m / best; b.CornerRadius = new CornerRadius(3);
                b.Background = m == 0 ? Ui.CardHi : i == 0 ? Ui.Amber : Ui.White;
                var letter = Ui.Text(d.ToString("ddd").Substring(0, 1), 10, i == 0 ? Ui.White : Ui.Dim, false);
                letter.HorizontalAlignment = HorizontalAlignment.Center;
                var c = Ui.Col(b, letter); c.VerticalAlignment = VerticalAlignment.Bottom; c.Margin = new Thickness(0, 0, 7.5, 0);
                c.ToolTip = d.ToString("dddd") + ": " + Span(m);
                fWeek.Children.Add(c);
            }
        }
    }
}
