using System;
using System.Drawing;
using System.Net;
using System.Reflection;
using System.Threading;
using System.Windows;
using WF = System.Windows.Forms;

[assembly: AssemblyTitle("NotchBar")]
[assembly: AssemblyProduct("NotchBar")]
[assembly: AssemblyDescription("A notch for Windows")]
[assembly: AssemblyCompany("Akshat Kacodia")]
[assembly: AssemblyCopyright("Copyright 2026 Akshat Kacodia")]
[assembly: AssemblyVersion("1.0.0.0")]

namespace NotchBar
{
    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            if (args.Length > 0 && args[0] == "--uninstall") { Bar.CleanUp(); return; }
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

        // The app's own icon, which is built into the program file.
        static Icon MakeIcon()
        {
            try { var i = Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location); if (i != null) return i; }
            catch (Exception ex) { Log.Error("icon", ex); }
            return SystemIcons.Application;
        }
    }
}
