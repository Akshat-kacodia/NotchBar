using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace NotchBar
{
    // The page with the QR code, and everything that starts or ends sharing with a phone.
    partial class Bar
    {
        PhoneShare share;
        int networkIndex;
        DateTime shareStarted;
        string sentName, shareNote;
        TextBlock sendStatus;

        void SendToPhone(IEnumerable<string> paths)
        {
            var all = paths.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var files = all.Where(File.Exists).ToList();
            shareNote = files.Count < all.Count ? (all.Any(Directory.Exists) ? "Folders can't be sent. Zip them first." : "Some files are missing.") : null;
            StopSharing();
            if (files.Count > 0) StartSharing(files);
            pages["send"] = null;
            Show("send");
        }

        void StartSharing(List<string> files)
        {
            var nets = PhoneShare.Networks();
            if (nets.Count == 0) { shareNote = "Connect this laptop to Wi-Fi first."; return; }
            var net = nets[networkIndex % nets.Count];
            try
            {
                share = new PhoneShare(files, net.Address);
                share.Sent += f => Dispatcher.BeginInvoke(new Action(() =>
                {
                    sentName = Path.GetFileName(f);
                    RefreshSend();
                    if (!open) Pop(Ui.Phone, "Sent to your phone", sentName, false);
                }));
                share.Problem += p => Log.Write("phone share: " + p);
                shareStarted = DateTime.UtcNow; sentName = null;
                Log.Write("phone share on, " + files.Count + " file(s), network " + net.Name);
            }
            catch (Exception ex) { Log.Error("phone share", ex); share = null; shareNote = "Sharing could not start. " + ex.Message; }
        }

        void StopSharing()
        {
            if (share == null) return;
            share.Dispose();
            share = null;
            Log.Write("phone share off");
        }

        // The link never outlives its use by much.
        void CheckShare()
        {
            if (share == null || share.Busy || (DateTime.UtcNow - share.LastUse).TotalMinutes < 10) return;
            StopSharing();
            shareNote = "Sharing stopped after 10 minutes without use.";
            if (tab == "send") { pages["send"] = null; if (open) Show("send"); }
        }

        FrameworkElement SendTarget()
        {
            var icon = Ui.Icon(Ui.Phone, 18, Ui.White).M(0, 0, 10, 0);
            var row = Ui.Row(icon, Ui.Text("Send to phone", 13, Ui.White, true));
            row.HorizontalAlignment = HorizontalAlignment.Center;
            var b = Ui.Button(row, 16, Ui.Card, "Drop a file here, or click to send everything on the shelf", () => { if (cfg.Files.Count > 0) SendToPhone(cfg.Files.ToList()); else ChooseToSend(); });
            b.AllowDrop = true;
            DragEventHandler over = (o, e) =>
            {
                bool ok = e.Data.GetDataPresent(DataFormats.FileDrop);
                e.Effects = ok ? DropEffect(e) : DragDropEffects.None;
                b.Background = ok ? Ui.CardHi : Ui.Card;
                e.Handled = true;
            };
            b.DragEnter += over; b.DragOver += over;
            b.DragLeave += (o, e) => b.Background = Ui.Card;
            b.Drop += (o, e) =>
            {
                e.Handled = true; b.Background = Ui.Card;
                var f = e.Data.GetData(DataFormats.FileDrop) as string[];
                e.Effects = DropEffect(e);
                // Let the drag finish before the page changes underneath it.
                if (f != null) Dispatcher.BeginInvoke(new Action(() => SendToPhone(f)));
            };
            return b;
        }

        void ChooseToSend()
        {
            var d = new Microsoft.Win32.OpenFileDialog();
            d.Multiselect = true;
            string[] picked = null;
            hold = true;
            try { if (d.ShowDialog() == true) picked = d.FileNames; }
            finally { hold = false; keepUntil = DateTime.UtcNow.AddSeconds(3); }
            if (picked != null) SendToPhone(picked);
        }

        static FrameworkElement QrImage(string text)
        {
            var m = Qr.Encode(text);
            int n = m.GetLength(0), w = n + 8;      // four squares of white all round, as the standard asks
            var px = new byte[w * w];
            for (int y = 0; y < w; y++) for (int x = 0; x < w; x++)
                px[y * w + x] = (byte)(y >= 4 && x >= 4 && y < n + 4 && x < n + 4 && m[y - 4, x - 4] ? 0 : 255);
            var i = new Image();
            i.Source = BitmapSource.Create(w, w, 96, 96, PixelFormats.Gray8, null, px, w);
            i.Width = i.Height = w * 4; i.Stretch = Stretch.Fill;
            RenderOptions.SetBitmapScalingMode(i, BitmapScalingMode.NearestNeighbor);
            var b = new Border();
            b.Background = Brushes.White; b.CornerRadius = new CornerRadius(10); b.Padding = new Thickness(3); b.Child = i;
            b.VerticalAlignment = VerticalAlignment.Center;
            return b;
        }

        FrameworkElement BuildSend()
        {
            sendStatus = null;
            if (share == null)
            {
                var msg = Ui.Col(Ui.Text(shareNote ?? "Nothing is being shared.", 15, Ui.White, true), Ui.TextButton("Back to files", null, () => Show("files")).M(0, 14, 0, 0));
                ((FrameworkElement)msg.Children[1]).HorizontalAlignment = HorizontalAlignment.Left;
                msg.VerticalAlignment = VerticalAlignment.Center;
                return Ui.MakeCard(msg, 24);
            }
            var nets = PhoneShare.Networks();
            string name = share.Files.Count == 1 ? Path.GetFileName(share.Files[0]) : share.Files.Count + " files";
            long size = 0;
            foreach (var f in share.Files) try { size += new FileInfo(f).Length; } catch { }
            var head = Ui.Text(name, 16, Ui.White, true); head.ToolTip = string.Join("\n", share.Files.Select(Path.GetFileName).Take(12));
            sendStatus = Ui.Text("", 13, Ui.Amber, true).M(0, 8, 0, 0);
            sendStatus.TextWrapping = TextWrapping.Wrap;
            var hint = Ui.Text("Scan with your phone's camera. The phone must be on the same Wi-Fi as this laptop." + (shareNote == null ? "" : " " + shareNote), 12, Ui.Dim, false).M(0, 6, 0, 0);
            hint.TextWrapping = TextWrapping.Wrap;
            var buttons = Ui.Row(Ui.TextButton("Stop sharing", null, () => { StopSharing(); shareNote = null; Show("files"); }).M(0, 0, 8, 0),
                Ui.TextButton("Hide", "Closes the bar. The link keeps working.", CloseBar).M(0, 0, 8, 0));
            if (nets.Count > 1)
                buttons.Children.Add(Ui.TextButton("Try another network", "Now using " + nets[networkIndex % nets.Count].Name, () => { networkIndex++; SendToPhone(share.Files.ToList()); }));
            buttons.VerticalAlignment = VerticalAlignment.Bottom;
            var text = Ui.Rows("Auto", "Auto", "Auto", "Auto", "*").Add(head).Add(Ui.Text(SizeText(size), 12, Ui.Dim, false).At(1, 0)).Add(hint.At(2, 0)).Add(sendStatus.At(3, 0)).Add(buttons.At(4, 0));
            RefreshSend();
            return Ui.Columns("Auto", "12", "*").Add(QrImage(share.Url)).Add(Ui.MakeCard(text, 16).At(0, 2));
        }

        void RefreshSend()
        {
            if (sendStatus == null || share == null) return;
            sendStatus.Foreground = Ui.Amber;
            if (share.Busy) sendStatus.Text = "Sending " + Path.GetFileName(share.Current ?? "") + ", " + (int)(share.Progress * 100) + "%";
            else if (sentName != null) { sendStatus.Text = "Sent " + sentName; sendStatus.Foreground = Ui.Green; }
            else if (share.Reached) sendStatus.Text = "Your phone is connected";
            else if ((DateTime.UtcNow - shareStarted).TotalSeconds < 25) sendStatus.Text = "Waiting for your phone";
            else sendStatus.Text = "Not opening? Check the Wi-Fi, and allow NotchBar in Windows Firewall.";
        }
    }
}
