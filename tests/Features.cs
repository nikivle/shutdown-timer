using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

internal static partial class Verify
{
    private const BindingFlags Fields = BindingFlags.Instance | BindingFlags.NonPublic;

    private static DateTimeOffset? Planned(TimerWindow w)
    {
        return (DateTimeOffset?)typeof(TimerWindow).GetField("planned", Fields).GetValue(w);
    }

    private static void TickAt(TimerWindow w, int seconds)
    {
        typeof(TimerWindow).GetField("planned", Fields).SetValue(w, DateTimeOffset.Now.AddSeconds(seconds));
        typeof(TimerWindow).GetMethod("Tick", Fields).Invoke(w, null);
    }

    static void TestFeatures()
    {
        var now = DateTimeOffset.Now;
        foreach (int lead in Preferences.Leads)
        {
            Check(Deadline.Check(now, now.AddSeconds(lead), false, true, false, lead) == DueAction.Warn &&
                Deadline.Check(now, now.AddSeconds(lead + 1), false, true, false, lead) == DueAction.Wait,
                "warning boundary " + lead);
        }
        var custom = new Preferences(600, new[] { 1, 25, 90, 1440 });
        Check(Preferences.Parse(custom.Serialize()).Serialize() == "600,1,25,90,1440", "custom intervals round trip");
        Check(new[] { "", "abc", "30,1,2,3,1441", "300,0,3,4,5", "5,1,2,3,4" }.All(
            raw => Preferences.Parse(raw).Serialize() == "60,15,30,60,120"), "invalid preferences fall back to defaults");
        Check(TaskbarProgress.Percent(now, now.AddSeconds(10), now.AddSeconds(40)) == 25 &&
            TaskbarProgress.Percent(now, now.AddSeconds(55), now.AddSeconds(40)) == 100, "taskbar progress clamped");
        Check(Updates.ReadVersion("https://github.com/nikivle/shutdown-timer/releases/tag/v1.10.0") >
            new Version("1.9.0"), "numeric update comparison");
        foreach (string location in new[] { null, "https://example.org/v2.0.0", "https://github.com/nikivle/shutdown-timer/releases/tag/v2.0.0-rc" })
        {
            bool rejected = false;
            try { Updates.ReadVersion(location); }
            catch (FormatException) { rejected = true; }
            Check(rejected, "reject unexpected update location");
        }

        const string legacy = "\"C:\\Program Files\\timer.exe\" --weekly 31 1410 1 0 20270105";
        Check(WeekPlan.Parse(legacy).Command(@"C:\Program Files\timer.exe") == legacy, "1.2 plan compatibility");
        Check(WeekPlan.Parse("\"x\" --weekly 31 1410 1 0 action=9") == null, "unknown action rejected");
        TestOptions();
        var commands = new List<string>();
        WeekPlan saved = null;
        using (var w = new TimerWindow(c => { commands.Add(c); return Task.FromResult(0); }, p => saved = p, p => true))
        using (var menu = new ContextMenuStrip())
        {
            w.Opacity = 0;
            w.ShowInTaskbar = false;
            w.Show();
            var labels = w.Controls.OfType<Button>();
            var start = labels.Single(b => b.Text == Language.Get("Start"));
            var warn = w.Controls.OfType<CheckBox>().Single(b => b.Text.StartsWith("Предупредить"));
            w.ApplyPreferences(custom);
            Check(labels.Any(b => b.Text == "90 мин") && labels.Any(b => b.Text == "24 ч"), "custom shortcuts in main window");
            warn.Checked = false;
            w.SetAction(TimerAction.Restart);
            w.PopulateTray(menu);
            menu.Items.Cast<ToolStripItem>().Single(m => m.Text.EndsWith("25 мин")).PerformClick();
            Check(commands.Single() == "/r /f /t 1500", "tray starts a forced restart");
            var old = Planned(w);
            w.SetAction(TimerAction.Sleep);
            w.PopulateTray(menu);
            menu.Items.Cast<ToolStripItem>().Single(m => m.Text == "+15 мин").PerformClick();
            Check(commands[1] == "/a" && commands[2].StartsWith("/r /f /t ") &&
                Math.Abs(Int32.Parse(commands[2].Split(' ').Last()) - 2400) <= 2 &&
                Planned(w) == old.Value.AddMinutes(15), "tray extends the original action and deadline");
            w.Close();
            Check(!w.IsDisposed && !w.Visible, "tray remains available without warning or sleep prevention");
            w.RestoreWindow();
            w.Execute("/a", null);
            w.SetAction(TimerAction.Shutdown);
            warn.Checked = true;
            labels.Single(b => b.Text == "1 мин").PerformClick();
            start.PerformClick();
            var popup = Application.OpenForms.OfType<WarningWindow>().Single();
            old = Planned(w);
            popup.Extend[0].PerformClick();
            Check(Planned(w) == old.Value.AddMinutes(5) && !Application.OpenForms.OfType<WarningWindow>().Any() &&
                commands.Last().StartsWith("/s /f /t "), "warning +5 does not instantly reopen a ten-minute warning");
            TickAt(w, 50);
            Application.OpenForms.OfType<WarningWindow>().Single().Stop.PerformClick();
            Check(Planned(w) == null && commands.Last() == "/a", "warning cancels native timer");
            warn.Checked = false;
            var expected = new[] { "/s /f /t 0", "/r /f /t 0", "sleep", "/h", "lock" };
            foreach (TimerAction action in Enum.GetValues(typeof(TimerAction)))
            {
                int before = commands.Count;
                if (!Actions.NativeTimer(action))
                {
                    w.SetAction(action);
                    start.PerformClick();
                    old = Planned(w);
                    w.Extend(30);
                    Check(commands.Count == before && Planned(w) == old.Value.AddMinutes(30), "local extension " + action);
                    w.PopulateTray(menu);
                    menu.Items.Cast<ToolStripItem>().Single(m => m.Text == Language.Get("Cancel")).PerformClick();
                    Check(commands.Count == before && Planned(w) == null, "local cancel leaves Windows timers alone " + action);
                    start.PerformClick();
                    TickAt(w, -1);
                    Check(commands.Count == ++before && commands.Last() == expected[(int)action] && Planned(w) == null, "one-time " + action);
                }
                var plan = new WeekPlan(127, (DateTime.Now.Hour + 2) % 24 * 60, false, false, null, action);
                w.EnablePlan(plan);
                old = Planned(w);
                w.Extend(15);
                Check(Planned(w) == old.Value.AddMinutes(15) && commands.Count == before, "single weekly extension " + action);
                w.SkipOnce();
                var reload = WeekPlan.Parse(saved.Command("timer.exe"));
                Check(reload.Action == action && reload.SkipThrough == old.Value.Date && reload.Minute == plan.Minute,
                    "skip preserves next weekly time and action " + action);
                TickAt(w, -1);
                Check(commands.Count == before + 1 && commands.Last() == expected[(int)action], "weekly " + action);
                w.DisablePlan();
                w.Controls.OfType<RadioButton>().Single(b => b.Text == Language.Get("Delay")).Checked = true;
            }
            TestLocalizedFeatures(w);
        }
    }

    static void TestOptions()
    {
        Preferences saved = null;
        int calls = 0;
        using (var window = new PreferencesWindow(new Preferences(), p => saved = p, () => {
            Interlocked.Increment(ref calls);
            return new Version("99.0.0");
        }))
        {
            window.Opacity = 0;
            window.Show();
            var fields = window.Controls.OfType<NumericUpDown>().ToArray();
            var lead = window.Controls.OfType<ComboBox>().Single();
            var buttons = window.Controls.OfType<Button>();
            Check(calls == 0, "settings open offline");
            window.CheckVersion();
            var until = DateTime.UtcNow.AddSeconds(5);
            var result = window.Controls.OfType<LinkLabel>().Single();
            while (!result.Text.Contains("99.0.0") && DateTime.UtcNow < until) { Application.DoEvents(); Thread.Sleep(5); }
            Check(calls == 1 && result.LinkArea.Length > 0, "manual async update link");
            fields[0].Value = 93;
            lead.SelectedIndex = 2;
            buttons.Single(b => b.Text == Language.Get("Reset")).PerformClick();
            Check(fields[0].Value == 15 && lead.SelectedIndex == 1 && saved == null, "reset pending settings");
            fields[0].Value = 93;
            lead.SelectedIndex = 0;
            buttons.Single(b => b.Text == Language.Get("Save")).PerformClick();
            Check(saved.Presets[0] == 93 && saved.Lead == 30, "save quick intervals and lead");
        }
    }

    static void TestLocalizedFeatures(TimerWindow w)
    {
        using (var popup = new WarningWindow())
        using (var options = new PreferencesWindow(new Preferences(), p => {}, () => null))
        {
            popup.ShowInTaskbar = false;
            IntPtr x = popup.Handle, y = options.Handle;
            foreach (var lang in Language.All)
            {
                w.ChangeLanguage(lang);
                options.Localize();
                popup.Stop.Text = Language.Get("Cancel");
                foreach (int dpi in new[] { 96, 144, 192, 288 })
                {
                    var desktop = new Rectangle(-10000, -10000, 3840, 2050);
                    w.FitToScreen(dpi, desktop, desktop.Location);
                    options.FitToScreen(dpi, desktop, desktop.Location);
                    popup.FitToScreen(dpi, desktop, desktop.Location);
                    CheckLayout(options);
                    foreach (TimerAction action in Enum.GetValues(typeof(TimerAction)))
                    {
                        w.SetAction(action);
                        popup.Localize(action);
                        popup.ShowSeconds(599);
                        CheckLayout(w);
                        CheckLayout(popup);
                    }
                }
                Check(true, "localized actions, warnings and preferences " + lang.Code);
            }
        }
    }
}
