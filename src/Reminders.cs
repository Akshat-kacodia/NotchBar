using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace NotchBar
{
    // Plans that contain a time ("10:00 Design review", "call at 5pm") drop the bar down before they start and again when they start.
    partial class Bar
    {
        readonly List<Plan> due = new List<Plan>();
        readonly Dictionary<Plan, DateTime> snoozed = new Dictionary<Plan, DateTime>();
        DateTime planCheck = DateTime.MinValue;

        public event Action<string, string> Notice;

        static DateTime? When(Plan p)
        {
            DateTime d;
            var t = Logic.PlanTime(p.Text ?? "");
            if (t == null || !DateTime.TryParseExact(p.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out d)) return null;
            return d + t.Value;
        }

        // Untimed plans first, then by time.
        List<Plan> PlansOn(DateTime d)
        {
            return cfg.Plans.Where(p => p.Date == DayKey(d)).OrderBy(p => When(p) ?? DateTime.MinValue).ToList();
        }

        void AddPlan(string text)
        {
            var p = new Plan(); p.Date = DayKey(day); p.Text = text;
            var w = When(p);
            if (w != null)
            {
                // Inside the early window already: only the alert at the start still makes sense.
                if (w.Value <= DateTime.Now) p.Alerted = 2;
                else if (w.Value <= DateTime.Now.AddMinutes(cfg.RemindBefore)) p.Alerted = 1;
            }
            cfg.Plans.Add(p);
            cfg.Save();
        }

        void RemovePlan(Plan p)
        {
            cfg.Plans.Remove(p); due.Remove(p); snoozed.Remove(p);
            cfg.Save();
        }

        void CheckPlans()
        {
            var now = DateTime.Now;
            if ((now - planCheck).Duration().TotalSeconds < 5) return;
            planCheck = now;
            var fresh = new List<Plan>();
            foreach (var p in cfg.Plans)
            {
                DateTime until;
                if (snoozed.TryGetValue(p, out until))
                {
                    if (now < until) continue;
                    snoozed.Remove(p); fresh.Add(p);
                    var start = When(p);
                    if (start != null && now >= start.Value) p.Alerted = 2;
                    continue;
                }
                if (p.Alerted >= 2) continue;
                var w = When(p);
                if (w == null) continue;
                if (now >= w.Value)
                {
                    p.Alerted = 2;
                    // Still worth showing if the laptop was asleep at the time, but not hours later.
                    if ((now - w.Value).TotalMinutes <= 30) fresh.Add(p);
                }
                else if (p.Alerted == 0 && now >= w.Value.AddMinutes(-cfg.RemindBefore)) { p.Alerted = 1; fresh.Add(p); }
            }
            if (fresh.Count == 0) return;
            cfg.Save();
            due.RemoveAll(p => !fresh.Contains(p) && (When(p) ?? now) < now.AddMinutes(-30));
            foreach (var p in fresh) if (!due.Contains(p)) due.Add(p);
            System.Media.SystemSounds.Exclamation.Play();
            if (Notice != null) Notice(Until(fresh[0]), string.Join("\n", fresh.Select(p => p.Text)));
            Native.POINT c;
            Native.GetCursorPos(out c);
            bool typing = open && IsActive && Keyboard.FocusedElement is TextBox;
            if (typing || Native.FullscreenApp(Native.Monitor(c))) return;
            pages["reminder"] = null;
            OpenFor(15, "reminder");
        }

        static string Until(Plan p)
        {
            var w = When(p);
            if (w == null) return "Reminder";
            int m = (int)Math.Ceiling((w.Value - DateTime.Now).TotalMinutes);
            if (m > 0) return m == 1 ? "In 1 minute" : "In " + m + " minutes";
            return m >= -1 ? "Starting now" : "Started " + -m + " minutes ago";
        }

        FrameworkElement BuildReminder()
        {
            var col = Ui.Col();
            foreach (var p in due.ToList())
            {
                var plan = p;
                var title = Ui.Text(p.Text, 18, Ui.White, true);
                title.ToolTip = p.Text;
                var text = Ui.Col(Ui.Text(Until(p), 12, Ui.Amber, true), title);
                Action done = () => { due.Remove(plan); pages["reminder"] = null; if (due.Count > 0) Show("reminder"); else CloseBar(); };
                var acts = Ui.Row(
                    Ui.TextButton("Snooze 5 min", null, () => { snoozed[plan] = DateTime.Now.AddMinutes(5); done(); }).M(10, 0, 8, 0),
                    Ui.TextButton("Dismiss", null, done));
                col.Children.Add(Ui.MakeCard(Ui.Columns("*", "Auto").Add(text).Add(acts.At(0, 1)), 16).M(0, 0, 0, 8));
            }
            return Ui.Scroll(col, false);
        }
    }
}
