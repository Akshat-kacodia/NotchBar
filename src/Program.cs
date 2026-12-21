using System;
using System.Drawing;
using System.Net;
using System.Reflection;
using System.Threading;
using System.Windows;
using WF = System.Windows.Forms;

[assembly: AssemblyTitle("NotchBar")]
[assembly: AssemblyProduct("NotchBar")]
[assembly: AssemblyVersion("1.0.0.0")]

namespace NotchBar
{
    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            bool first;
            using (var mutex = new Mutex(true, "NotchBar.Instance", out first))
            using (var show = new EventWaitHandle(false, EventResetMode.AutoReset, "NotchBar.Show"))
            {
                // Opening the app a second time just drops the bar down.
                if (!first) { show.Set(); return; }
                Log.Start();
                AppDomain.CurrentDomain.UnhandledException += (o, e) => Log.Write("FATAL " + e.ExceptionObject);
                try { Run(show, args.Length > 0 && args[0] == "--startup"); }
                catch (Exception ex)
                {
                    Log.Write("FATAL " + ex);
                    MessageBox.Show("NotchBar could not start.\n\n" + ex.Message, "NotchBar");
                }
            }
        }

        static void Run(EventWaitHandle show, bool quiet)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var app = new Application();
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            app.DispatcherUnhandledException += (o, e) => { Log.Write("ERROR ui: " + e.Exception); e.Handled = true; };

            Settings.MoveOldStartup();
            var bar = new Bar(Settings.Load());
            using (var tray = new WF.NotifyIcon())
            {
                tray.Icon = MakeIcon();
                tray.Text = "NotchBar";
                tray.Visible = true;
                var menu = new WF.ContextMenuStrip();
                menu.Items.Add("Open", null, (o, e) => bar.OpenFor(5, "home"));
                menu.Items.Add("Settings", null, (o, e) => bar.OpenFor(8, "settings"));
                menu.Items.Add("Quit", null, (o, e) => bar.Shutdown());
                tray.ContextMenuStrip = menu;
                tray.MouseClick += (o, e) => { if (e.Button == WF.MouseButtons.Left) bar.OpenFor(5, "home"); };

                bar.Notice += (head, text) => tray.ShowBalloonTip(8000, head, text, WF.ToolTipIcon.None);

                var wait = ThreadPool.RegisterWaitForSingleObject(show, (s, t) =>
                    bar.Dispatcher.BeginInvoke(new Action(() => bar.OpenFor(5, "home"))), null, -1, false);
                bar.Show();
                // Opened by hand: drop down once to show where it lives. At login: stay hidden.
                if (!quiet) bar.Dispatcher.BeginInvoke(new Action(() => bar.OpenFor(5, "home")), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                app.Run();
                wait.Unregister(null);
                tray.Visible = false;
            }
        }

        static Icon MakeIcon()
        {
            using (var b = new Bitmap(32, 32))
            using (var g = Graphics.FromImage(b))
            {
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                using (var frame = new Pen(Color.FromArgb(150, 155, 165), 3)) g.DrawRectangle(frame, 3, 5, 26, 21);
                using (var fill = new SolidBrush(Color.FromArgb(247, 185, 64))) g.FillRectangle(fill, 9, 5, 14, 8);
                return Icon.FromHandle(b.GetHicon());
            }
        }
    }
}
