using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace NotchBar
{
    partial class Bar
    {
        class ClipItem { public string Text, File; public BitmapSource Image; public DateTime At; public bool Pinned; }

        // History stays in memory because clipboard text can be private. Only items the user pins are written to disk.
        readonly List<ClipItem> clips = new List<ClipItem>();
        WrapPanel clipPanel;
        TextBox clipSearch;
        DateTime ignoreClipboard = DateTime.MinValue;

        static string PinDir { get { return Path.Combine(Log.Dir, "pins"); } }

        void LoadPins()
        {
            foreach (var p in cfg.Clips)
            {
                var c = new ClipItem(); c.Pinned = true; c.At = DateTime.Now; c.Text = p.Text; c.File = p.File;
                if (p.File != null)
                {
                    try
                    {
                        string path = Path.Combine(PinDir, p.File);
                        byte[] raw = File.ReadAllBytes(path), png = Vault.Open(raw);
                        if (!Vault.IsLocked(raw)) Vault.Save(path, png);     // pinned by an older version: lock it now
                        var b = new BitmapImage();
                        b.BeginInit(); b.CacheOption = BitmapCacheOption.OnLoad; b.StreamSource = new MemoryStream(png); b.EndInit();
                        b.Freeze();
                        c.Image = b;
                    }
                    catch (Exception ex) { Log.Error("pinned image", ex); continue; }
                }
                clips.Add(c);
            }
        }

        void SavePins()
        {
            cfg.Clips = clips.Where(c => c.Pinned).Select(c => { var p = new PinnedClip(); p.Text = c.Text; p.File = c.File; return p; }).ToList();
            cfg.Save();
        }

        void PinClip(ClipItem c)
        {
            if (!c.Pinned && c.Image != null)
            {
                Directory.CreateDirectory(PinDir);
                string name = Guid.NewGuid().ToString("N") + ".png";
                using (var f = new MemoryStream())
                {
                    var enc = new PngBitmapEncoder();
                    enc.Frames.Add(BitmapFrame.Create(c.Image));
                    enc.Save(f);
                    Vault.Save(Path.Combine(PinDir, name), f.ToArray());
                }
                c.File = name;
            }
            else if (c.Pinned && c.File != null)
            {
                try { File.Delete(Path.Combine(PinDir, c.File)); } catch (Exception ex) { Log.Error("unpin", ex); }
                c.File = null;
            }
            c.Pinned = !c.Pinned;
            SavePins();
            FillClips();
        }

        void ReadClipboard()
        {
            if (DateTime.UtcNow < ignoreClipboard) return;
            try
            {
                var d = Clipboard.GetDataObject();
                if (d == null || IsPrivate(d)) return;
                var c = new ClipItem();
                if (d.GetDataPresent(DataFormats.UnicodeText))
                {
                    c.Text = d.GetData(DataFormats.UnicodeText) as string;
                    if (string.IsNullOrWhiteSpace(c.Text) || c.Text.Length > 500000) return;
                    var old = clips.FirstOrDefault(x => x.Text == c.Text);
                    if (old != null) { clips.Remove(old); c = old; }
                }
                else if (Clipboard.ContainsImage())
                {
                    var img = Clipboard.GetImage();
                    if (img == null) return;
                    // Clipboard bitmaps often arrive with an empty alpha channel, so drop it.
                    var flat = new WriteableBitmap(new FormatConvertedBitmap(img, PixelFormats.Bgr32, null, 0));
                    flat.Freeze();
                    c.Image = flat;
                    // Some apps announce one copy several times.
                    clips.RemoveAll(x => !x.Pinned && x.Image != null && x.Image.PixelWidth == flat.PixelWidth && x.Image.PixelHeight == flat.PixelHeight && (DateTime.Now - x.At).TotalSeconds < 2);
                    foreach (var o in clips.Where(x => x.Image != null && !x.Pinned).Skip(5).ToList()) clips.Remove(o);
                }
                else return;
                c.At = DateTime.Now;
                clips.Insert(0, c);
                foreach (var o in clips.Where(x => !x.Pinned).Skip(40).ToList()) clips.Remove(o);
                if (clipPanel != null) FillClips();
            }
            catch (Exception ex) { Log.Error("clipboard", ex); }
        }

        // Password managers mark their copies with these formats.
        static bool IsPrivate(IDataObject d)
        {
            if (d.GetDataPresent("ExcludeClipboardContentFromMonitorProcessing", false) || d.GetDataPresent("Clipboard Viewer Ignore", false)) return true;
            if (!d.GetDataPresent("CanIncludeInClipboardHistory", false)) return false;
            var s = d.GetData("CanIncludeInClipboardHistory", false) as Stream;
            return s != null && s.ReadByte() == 0;
        }

        FrameworkElement BuildClipboard()
        {
            clipPanel = new WrapPanel();
            clipSearch = Box("Search what you copied. Click an item to paste it.");
            clipSearch.TextChanged += (o, e) => FillClips();
            clipSearch.KeyDown += (o, e) =>
            {
                var first = Matching().FirstOrDefault();
                if (e.Key == Key.Enter && first != null) { e.Handled = true; Paste(first); }
            };
            FillClips();
            var clear = Ui.TextButton("Clear", "Removes everything except pinned items", () => { clips.RemoveAll(c => !c.Pinned); FillClips(); }).M(8, 0, 0, 0);
            var head = Ui.Columns("*", "Auto").Add(SearchBar(clipSearch)).Add(clear.At(0, 1));
            return Ui.Rows("Auto", "*").Add(head).Add(Ui.Scroll(clipPanel, false).M(0, 8, 0, 0).At(1, 0));
        }

        List<ClipItem> Matching()
        {
            string q = clipSearch.Text.Trim();
            return clips.Where(c => q.Length == 0 || (c.Text != null ? Has(c.Text, q) : Has("image", q))).OrderBy(c => c.Pinned ? 0 : 1).ToList();
        }

        void Copy(ClipItem c)
        {
            ignoreClipboard = DateTime.UtcNow.AddMilliseconds(600);
            if (c.Image != null) Clipboard.SetImage(c.Image); else Clipboard.SetDataObject(c.Text, true);
        }

        void Paste(ClipItem c)
        {
            Copy(c);
            clipSearch.Text = "";
            if (pinned) ReturnFocus(); else CloseBar();
            // Give the app underneath a moment to become active again. The desktop and taskbar are never pasted into.
            Later(150, () =>
            {
                var h = Native.GetForegroundWindow();
                if (h == IntPtr.Zero || h == hwnd || Native.IsShell(h)) return;
                Native.keybd_event(0x11, 0, 0, IntPtr.Zero);
                Native.Key(0x56);
                Native.keybd_event(0x11, 0, 2, IntPtr.Zero);
            });
        }

        void FillClips()
        {
            clipPanel.Children.Clear();
            foreach (var c in Matching())
            {
                var clip = c;
                FrameworkElement view;
                if (c.Image != null)
                {
                    var im = new Image(); im.Source = c.Image; im.Height = 34; im.MaxWidth = 90; im.Margin = new Thickness(0, 0, 10, 0);
                    RenderOptions.SetBitmapScalingMode(im, BitmapScalingMode.HighQuality);
                    view = Ui.Row(im, Ui.Text("Image, " + c.Image.PixelWidth + " \u00D7 " + c.Image.PixelHeight, 12, Ui.White, false));
                }
                else
                {
                    string s = c.Text.Length > 300 ? c.Text.Substring(0, 300) : c.Text;
                    view = Ui.Text(string.Join(" ", s.Split((char[])null, StringSplitOptions.RemoveEmptyEntries)), 13, Ui.White, false);
                }
                FrameworkElement mark;
                if (c.Pinned) mark = Ui.Icon(Ui.Pin, 12, Ui.Amber); else mark = Ui.Text(c.At.ToString("t"), 11, Ui.Dim, false);
                mark.HorizontalAlignment = HorizontalAlignment.Right;
                var actions = Ui.Row(
                    Ui.IconButton(Ui.CopyGlyph, 28, 13, Ui.CardHi, "Copy without pasting", () => Copy(clip)).M(0, 0, 6, 0),
                    Ui.IconButton(c.Pinned ? Ui.Unpin : Ui.Pin, 28, 13, Ui.CardHi, c.Pinned ? "Unpin" : "Pin, and keep after a restart", () => PinClip(clip)));
                actions.Visibility = Visibility.Hidden;
                var row = Ui.Columns("*", "10", "62").Add(view).Add(mark.At(0, 2)).Add(actions.At(0, 2));
                row.Width = 326;
                var b = Ui.Button(row, 12, Ui.Card, null, () => Paste(clip));
                b.Height = 46; b.Padding = new Thickness(12, 0, 12, 0); b.Margin = new Thickness(0, 0, 8, 6);
                b.MouseEnter += (o, e) => { actions.Visibility = Visibility.Visible; mark.Visibility = Visibility.Hidden; };
                b.MouseLeave += (o, e) => { actions.Visibility = Visibility.Hidden; mark.Visibility = Visibility.Visible; };
                clipPanel.Children.Add(b);
            }
            if (clipPanel.Children.Count == 0)
                clipPanel.Children.Add(Ui.Text(clips.Count > 0 ? "Nothing matches." : "Things you copy from now on will appear here.", 13, Ui.Dim, false).M(6, 8, 0, 0));
        }
    }
}
