using System;
using System.Collections.Generic;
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
    // The search page: pinned apps when empty, one ranked list of results while typing.
    partial class Bar
    {
        class Hit
        {
            public string Title, Sub, Glyph, IconPath;
            public Action Run;
            public List<UIElement> Extras = new List<UIElement>();
        }

        TextBox searchBox;
        WrapPanel appPanel;
        List<Hit> hits = new List<Hit>();
        List<string> foundFiles = new List<string>();
        string filesFor = "";
        int selected;
        DispatcherTimer fileDelay;
        DateTime projectsAt = DateTime.MinValue;

        static readonly string[] Defaults = { "File Explorer", "Google Chrome", "Visual Studio Code", "Android Studio", "IntelliJ IDEA", "Terminal",
            "Spotify", "WhatsApp", "Claude", "Notepad", "Calculator", "Settings", "Microsoft Edge", "Photos", "Paint", "Snipping Tool" };

        void AppsReady(List<AppEntry> list)
        {
            apps.All = list;
            if (cfg.Pinned == null && list.Count > 0)
            {
                cfg.Pinned = new List<string>();
                foreach (var d in Defaults)
                {
                    var a = list.FirstOrDefault(x => x.Name.Equals(d, StringComparison.OrdinalIgnoreCase))
                        ?? list.FirstOrDefault(x => x.Name.StartsWith(d, StringComparison.OrdinalIgnoreCase));
                    if (a != null && !cfg.Pinned.Contains(a.Id)) cfg.Pinned.Add(a.Id);
                }
                cfg.Save();
            }
            if (appPanel != null) FillApps();
        }

        void ScanProjects()
        {
            if ((DateTime.UtcNow - projectsAt).TotalMinutes < 10) return;
            projectsAt = DateTime.UtcNow;
            Task.Run(() =>
            {
                try { Finder.ScanProjects(); Log.Write("projects: " + Finder.Projects.Count); }
                catch (Exception ex) { Log.Error("projects", ex); }
            });
        }

        Border SearchBar(TextBox box)
        {
            var row = Ui.Columns("28", "*").Add(Ui.Icon(Ui.Search, 13, Ui.Dim)).Add(box.At(0, 1));
            var bar = new Border();
            bar.Background = Ui.Card; bar.CornerRadius = new CornerRadius(12); bar.Padding = new Thickness(8, 7, 10, 7); bar.Child = row;
            return bar;
        }

        FrameworkElement BuildApps()
        {
            searchBox = Box("Search apps, files and projects, or type a sum");
            fileDelay = new DispatcherTimer();
            fileDelay.Interval = TimeSpan.FromMilliseconds(180);
            fileDelay.Tick += (o, e) => { fileDelay.Stop(); FindFiles(); };
            searchBox.TextChanged += (o, e) => { selected = 0; fileDelay.Stop(); fileDelay.Start(); FillApps(); };
            searchBox.PreviewKeyDown += (o, e) =>
            {
                if (hits.Count == 0) return;
                if (e.Key == Key.Down) selected = Math.Min(selected + 1, hits.Count - 1);
                else if (e.Key == Key.Up) selected = Math.Max(selected - 1, 0);
                else if (e.Key == Key.Enter) { e.Handled = true; hits[selected].Run(); return; }
                else return;
                e.Handled = true;
                PaintSelection();
            };
            appPanel = new WrapPanel();
            FillApps();
            return Ui.Rows("Auto", "*").Add(SearchBar(searchBox)).Add(Ui.Scroll(appPanel, false).M(0, 8, 0, 0).At(1, 0));
        }

        void FindFiles()
        {
            string q = searchBox.Text.Trim();
            if (q.Length < 2) return;
            Task.Run(() =>
            {
                List<string> r;
                try { r = Finder.Files(q); }
                catch (Exception ex) { Log.Error("file search", ex); return; }
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (searchBox.Text.Trim() != q) return;
                    foundFiles = r; filesFor = q;
                    FillApps();
                }));
            });
        }

        // Closes without handing focus back, so whatever is being opened comes to the front.
        void Leave(Action open)
        {
            open();
            searchBox.Text = "";
            CloseBar(false);
        }

        static bool Has(string s, string q) { return s.IndexOf(q, StringComparison.CurrentCultureIgnoreCase) >= 0; }
        static int Rank(string s, string q) { return s.StartsWith(q, StringComparison.CurrentCultureIgnoreCase) ? 0 : Has(s, " " + q) ? 1 : 2; }

        List<Hit> Results(string q)
        {
            var list = new List<Hit>();
            string sum = Logic.Calculate(q);
            if (sum != null)
            {
                var h = new Hit(); h.Title = sum; h.Sub = "Press Enter to copy"; h.Glyph = "=";
                h.Run = () => { Clipboard.SetDataObject(sum, true); searchBox.Text = ""; CloseBar(); };
                list.Add(h);
            }
            foreach (var a in apps.All.Where(x => Has(x.Name, q)).OrderBy(x => Rank(x.Name, q)).ThenBy(x => x.Name.Length).Take(5))
            {
                var app = a;
                var h = new Hit(); h.Title = a.Name; h.Sub = "App"; h.IconPath = AppIndex.ShellPath(a.Id);
                h.Run = () => Leave(() => AppIndex.Launch(app.Id));
                bool pin = cfg.Pinned != null && cfg.Pinned.Contains(a.Id);
                h.Extras.Add(Ui.TextButton(pin ? "Unpin" : "Pin", null, () => TogglePinned(app.Id)));
                list.Add(h);
            }
            foreach (var p in Finder.Projects.Where(x => Has(x.Name, q)).OrderBy(x => Rank(x.Name, q)).ThenBy(x => x.Name.Length).Take(4))
            {
                var pr = p;
                string main = p.Android && Finder.Studio != null ? Finder.Studio : Finder.Code;
                var h = new Hit(); h.Title = p.Name; h.Glyph = Ui.Folder;
                h.Sub = "Project, opens in " + (main == null ? "File Explorer" : main == Finder.Studio ? "Android Studio" : "VS Code");
                h.Run = () => Leave(() => Finder.OpenProject(main, pr.Path));
                if (main != Finder.Code && Finder.Code != null) h.Extras.Add(Ui.TextButton("VS Code", null, () => Leave(() => Finder.OpenProject(Finder.Code, pr.Path))));
                if (main != null) h.Extras.Add(Ui.TextButton("Folder", null, () => Leave(() => Sys.Open(pr.Path, null))));
                list.Add(h);
            }
            if (filesFor == q)
                foreach (var f in foundFiles)
                {
                    string path = f;
                    if (Finder.Projects.Any(p => string.Equals(p.Path, f, StringComparison.OrdinalIgnoreCase))) continue;
                    var h = new Hit(); h.Title = Path.GetFileName(f); h.Sub = Path.GetDirectoryName(f); h.IconPath = f;
                    h.Run = () => Leave(() => Sys.Open(path, null));
                    h.Extras.Add(Ui.TextButton("Show in folder", null, () => Leave(() => Sys.Open("explorer.exe", "/select,\"" + path + "\""))));
                    list.Add(h);
                }
            var web = new Hit(); web.Title = "Search Google for \u201C" + q + "\u201D"; web.Sub = ""; web.Glyph = Ui.Search;
            web.Run = () => Leave(() => Sys.Open("https://www.google.com/search?q=" + Uri.EscapeDataString(q), null));
            list.Add(web);
            return list;
        }

        void FillApps()
        {
            string q = searchBox.Text.Trim();
            appPanel.Children.Clear();
            hits.Clear();
            if (q.Length > 0)
            {
                hits = Results(q);
                foreach (var h in hits) appPanel.Children.Add(HitRow(h));
                selected = Math.Min(selected, hits.Count - 1);
                PaintSelection();
                return;
            }
            foreach (var id in cfg.Pinned ?? new List<string>())
            {
                var a = apps.All.FirstOrDefault(x => x.Id == id);
                if (a != null) appPanel.Children.Add(AppTile(a));
            }
            if (appPanel.Children.Count == 0)
                appPanel.Children.Add(Ui.Text(apps.All.Count == 0 ? "Finding your apps" : "Search for an app, then choose Pin to keep it here.", 13, Ui.Dim, false).M(6, 8, 0, 0));
        }

        void PaintSelection()
        {
            for (int i = 0; i < hits.Count; i++) ((Button)appPanel.Children[i]).Background = i == selected ? Ui.CardHi : Ui.Clear;
            if (selected >= 0 && selected < hits.Count) ((Button)appPanel.Children[selected]).BringIntoView();
        }

        void LoadIcon(Image img, string path)
        {
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            apps.Image(path, 64, true, b => Dispatcher.BeginInvoke(new Action(() => img.Source = b)));
        }

        FrameworkElement HitRow(Hit h)
        {
            FrameworkElement icon;
            if (h.IconPath != null) { var img = new Image(); img.Width = img.Height = 22; LoadIcon(img, h.IconPath); icon = img; }
            else { var t = Ui.Icon(h.Glyph, 15, Ui.White); if (h.Glyph == "=") t.FontFamily = Ui.Font; icon = t; }
            var name = Ui.Text(h.Title, 13, Ui.White, true); name.MaxWidth = 330;
            var text = Ui.Columns("Auto", "*").Add(name).Add(Ui.Text(h.Sub, 11, Ui.Dim, false).M(10, 1, 10, 0).At(0, 1));
            var extras = Ui.Row();
            foreach (var x in h.Extras) { ((FrameworkElement)x).Margin = new Thickness(6, 0, 0, 0); extras.Children.Add(x); }
            extras.Visibility = Visibility.Hidden;
            var g = Ui.Columns("36", "*", "Auto").Add(icon).Add(text.At(0, 1)).Add(extras.At(0, 2));
            g.Width = 716;
            var b = Ui.Button(g, 10, Ui.Clear, null, h.Run);
            b.Height = 36; b.Padding = new Thickness(6, 0, 10, 0);
            b.MouseEnter += (o, e) => extras.Visibility = Visibility.Visible;
            b.MouseLeave += (o, e) => extras.Visibility = Visibility.Hidden;
            return b;
        }

        void TogglePinned(string id)
        {
            if (cfg.Pinned == null) cfg.Pinned = new List<string>();
            if (!cfg.Pinned.Remove(id)) cfg.Pinned.Add(id);
            cfg.Save();
            FillApps();
        }

        FrameworkElement AppTile(AppEntry a)
        {
            var img = new Image(); img.Width = 34; img.Height = 34;
            LoadIcon(img, AppIndex.ShellPath(a.Id));
            var t = Ui.Text(a.Name, 11, Ui.White, false).M(0, 6, 0, 0);
            t.MaxWidth = 80; t.HorizontalAlignment = HorizontalAlignment.Center;
            var b = Ui.Button(Ui.Col(img, t), 12, Ui.Clear, a.Name + "\nRight-click to unpin", () => Leave(() => AppIndex.Launch(a.Id)));
            b.Width = 92; b.Height = 70;
            b.MouseRightButtonUp += (o, e) => { e.Handled = true; TogglePinned(a.Id); };
            return b;
        }
    }
}
