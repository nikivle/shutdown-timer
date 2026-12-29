using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;

internal static partial class Verify
{
    [DllImport("user32.dll")] static extern IntPtr GetWindowDpiAwarenessContext(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool AreDpiAwarenessContextsEqual(IntPtr a, IntPtr b);
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr hwnd, int msg, IntPtr w, ref Rectangle rect);

    static void Check(bool ok, string context)
    {
        if (!ok) throw new Exception(context);
        Console.WriteLine("PASS " + context);
    }

    [STAThread]
    static int Main()
    {
        try
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Language.Current = Language.All.Single(l => l.Code == "ru");
            TestTime();
            TestWindow();
            TestFeatures();
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            return 1;
        }
    }

    static void TestTime()
    {
        var now = new DateTimeOffset(2026, 12, 1, 21, 15, 30, TimeSpan.Zero);
        var zone = TimeZoneInfo.Utc;
        Check(Shutdown.Arguments(Shutdown.NextTime(now, new TimeSpan(21, 16, 0), zone) - now) == "/s /f /t 30", "clock today");
        Check(Shutdown.Arguments(Shutdown.NextTime(now, TimeSpan.Zero, zone) - now) == "/s /f /t 9870", "midnight");
        Check(Shutdown.NextTime(now, new TimeSpan(20, 0, 0), zone).Day == 2, "clock tomorrow");
        Check(Shutdown.NextTime(now, new TimeSpan(21, 15, 0), zone).Day == 2, "current minute rolls over");
        var eastern = TimeZoneInfo.FindSystemTimeZoneById("Eastern Standard Time");
        var fall = new DateTimeOffset(2025, 11, 2, 1, 45, 0, TimeSpan.FromHours(-4));
        Check((Shutdown.NextTime(fall, new TimeSpan(1, 30, 0), eastern) - fall).TotalMinutes == 45, "repeated time");
        var spring = new DateTimeOffset(2025, 3, 9, 1, 50, 0, TimeSpan.FromHours(-5));
        var monday = new WeekPlan(1, 0, true, false);
        Check(monday.Next(now, zone).Day == 7, "next Monday at midnight");
        Check(monday.Next(now, zone, new DateTime(2026, 12, 7)).Day == 14, "skip one week");
        var skipped = new WeekPlan(1, 0, true, false, new DateTime(2026, 12, 14));
        Check(WeekPlan.Parse(skipped.Command("timer.exe")).Next(now, zone).Day == 21,
            "consecutive weekly skips survive restart");
        var parsed = WeekPlan.Parse(monday.Command(@"C:\Test Files\Clock.exe"));
        Check(parsed.Days == 1 && parsed.Minute == 0 && parsed.Warn && !parsed.Awake, "saved settings");
        Check(WeekPlan.Parse("\"a.exe\" --weekly 0 1440 0 0") == null, "invalid schedule rejected");
        Check(Deadline.Check(now, now.AddSeconds(60), false, true, false) == DueAction.Warn, "minute alert");
        Check(Deadline.Check(now, now.AddSeconds(50), true, true, true) == DueAction.Wait, "alert only once");
        Check(Deadline.Check(now, now.AddSeconds(20), true, false, false) == DueAction.Wait, "alert disabled");
        Check(Deadline.Check(now, now, true, false, false) == DueAction.Fire, "weekly due");
        Check(Deadline.Check(now, now.AddSeconds(-32), true, true, true) == DueAction.Missed, "late resume");
        Check(Deadline.Check(now, now, false, true, false) == DueAction.Missed, "never duplicate one-time shutdown");
        Check(Shutdown.NextTime(spring, new TimeSpan(2, 30, 0), eastern).Day == 10, "skipped time");
    }

    static void TestScreens(TimerWindow window)
    {
        int[][] screens = {
            new[] { 800, 600, 100 }, new[] { 1024, 768, 125 }, new[] { 1280, 720, 150 },
            new[] { 1366, 768, 150 }, new[] { 1920, 1080, 200 }, new[] { 2560, 1440, 125 },
            new[] { 2560, 1440, 150 }, new[] { 3440, 1440, 175 }, new[] { 3840, 2160, 200 },
            new[] { 3840, 2160, 250 }, new[] { 3840, 2160, 300 }, new[] { 1080, 1920, 150 }
        };
        using (var alert = new WarningWindow())
        {
            alert.Countdown.Text = "До выключения 60 сек.";
            alert.Stop.Text = "Пропустить это выключение";
            alert.StartPosition = FormStartPosition.Manual;
            alert.ShowInTaskbar = false;
            alert.Location = window.Location;
            IntPtr handle = alert.Handle;
            foreach (int[] screen in screens)
            {
                int dpi = screen[2] * 96 / 100;
                var work = new Rectangle(-10000, -10000, screen[0], screen[1] - 48 * screen[2] / 100);
                var edge = new Point(work.Right - 10, work.Bottom - 10);
                window.FitToScreen(dpi, work, edge);
                alert.FitToScreen(dpi, work, edge);
                Check(work.Contains(window.Bounds) && work.Contains(alert.Bounds),
                    String.Format("{0}x{1} at {2}% with taskbar", screen[0], screen[1], screen[2]));
                foreach (var mode in window.Controls.OfType<RadioButton>().ToArray())
                {
                    mode.Checked = true;
                    CheckLayout(window);
                }
                CheckLayout(alert);
                if (screen[0] >= 2560 && Screen.PrimaryScreen.Bounds.Height >= 551 * dpi / 96 && window.ClientSize.Width != 452 * dpi / 96)
                    throw new Exception("Unexpected downscaling on a large display");
            }
            window.Controls.OfType<RadioButton>().Single(b => b.Text == "Интервал").Checked = true;
        }
    }

    static void CheckLayout(Form form)
    {
        var items = form.Controls.Cast<Control>().Where(c => c.Visible || form is WarningWindow || form is PreferencesWindow).ToArray();
        foreach (Control item in items)
        {
            if (!form.ClientRectangle.Contains(item.Bounds) ||
                items.Any(other => item != other && item.Bounds.IntersectsWith(other.Bounds)))
                throw new Exception("Clipped or overlapping control: " + item.Text + " " + item.Bounds + " client " + form.ClientRectangle);
            if (item is NumericUpDown) continue;
            Size measured = TextRenderer.MeasureText(item.Text, item.Font, new Size(item.Width, Int32.MaxValue),
                item is Label ? TextFormatFlags.WordBreak : TextFormatFlags.SingleLine);
            if (measured.Width > item.Width || measured.Height > item.Height)
                throw new Exception("Clipped text: " + item.Text);
        }
    }

    static void TestWindow()
    {
        var commands = new List<string>();
        int code = 0;
        WeekPlan saved = null;
        bool held = false;
        using (var window = new TimerWindow(args => { commands.Add(args); return Task.FromResult(code); }, p => saved = p, on => { held = on; return true; }))
        {
            window.ShowInTaskbar = false;
            window.StartPosition = FormStartPosition.Manual;
            window.Location = new Point(-10000, -10000);
            window.Show();
            Application.DoEvents();
            var controls = window.Controls.Cast<Control>().ToArray();
            var footer = controls.OfType<LinkLabel>().Single();
            var profile = footer.Links[0];
            Check(footer.Links.Count == 1 && (string)profile.LinkData == "https://github.com/nikivle" &&
                footer.Text.Substring(profile.Start, profile.Length) == "@nikivle", "GitHub profile link");
            var start = controls.OfType<Button>().Single(b => b.Text == "Запустить таймер");
            var hours = controls.OfType<NumericUpDown>().Single(x => x.Maximum == 999);
            var minutes = controls.OfType<NumericUpDown>().Single(x => x.AccessibleName == "Минуты");
            var at = controls.OfType<RadioButton>().Single(x => x.Text == "Точное время");
            var status = controls.Single(c => c.AccessibleName == "Состояние таймера");
            var clock = controls.OfType<NumericUpDown>().Single(x => x.Maximum == 23);
            var clockMinute = controls.OfType<NumericUpDown>().Single(x => x.AccessibleName == "Точное время · Минуты");
            var warn = controls.OfType<CheckBox>().Single(c => c.Text.StartsWith("Предупредить"));
            var awake = controls.OfType<CheckBox>().Single(c => c.Text.StartsWith("Не давать"));
            Check(AreDpiAwarenessContextsEqual(GetWindowDpiAwarenessContext(window.Handle), new IntPtr(-4)), "Per-Monitor V2");
            TestScreens(window);
            Check(Language.All.Count == 13, "13 languages");
            foreach (Language lang in Language.All)
            {
                window.ChangeLanguage(lang);
                foreach (int scale in new[] { 96, 120, 144, 192 })
                {
                    var desktop = new Rectangle(-10000, -10000, 2560, 1350);
                    window.FitToScreen(scale, desktop, desktop.Location);
                    foreach (var mode in controls.OfType<RadioButton>())
                    {
                        mode.Checked = true;
                        CheckLayout(window);
                    }
                }
                Check(window.Text == Language.Get("App") && Language.Get("Days").Split(' ').Length == 7,
                    "localized controls: " + lang.Code);
            }
            window.ChangeLanguage(Language.All.Single(l => l.Code == "ru"));
            controls.OfType<RadioButton>().Single(b => b.Text == "Интервал").Checked = true;
            foreach (int dpi in new int[] { 120, 144, 168, 192, 240, 96 })
            {
                var rect = new Rectangle(window.Left, window.Top, window.Right, window.Bottom);
                SendMessage(window.Handle, 0x02E0, new IntPtr((dpi << 16) | dpi), ref rect);
                Application.DoEvents();
                Check(window.ClientSize.Width <= 452 * dpi / 96 && controls.All(c => window.ClientRectangle.Contains(c.Bounds)), "layout at DPI " + dpi);
                Check(controls.OfType<Button>().All(b => TextRenderer.MeasureText(b.Text, b.Font).Width + 4 <= b.Width), "button widths");
            }
            Check(commands.Count == 0, "no scheduling on startup");
            hours.Value = minutes.Value = 0;
            start.PerformClick();
            Check(commands.Count == 0 && !start.Enabled, "zero blocked");
            awake.Checked = true;
            Check(!held && warn.Checked, "no idle block without timer");
            hours.Value = 1;
            minutes.Value = 20;
            start.PerformClick();
            Check(held, "timer requests power");
            window.ChangeLanguage(Language.All.Single(l => l.Code == "en"));
            Check(start.Text == "Timer running" && commands.Count == 1 && held, "language switch preserves running timer");
            window.ChangeLanguage(Language.All.Single(l => l.Code == "ru"));
            awake.Checked = false;
            Check(!held, "live sleep toggle");
            awake.Checked = true;
            window.Close();
            Check(!window.Visible && !window.IsDisposed, "background mode");
            window.Show();
            Check(commands.Single() == "/s /f /t 4800" && status.Text.Contains("Окно можно закрыть"), "duration");
            start.PerformClick();
            Check(commands.Count == 1 && !start.Enabled && controls.Any(c => c.Text.StartsWith("Осталось")), "countdown and double click");
            window.Execute("/a", null);
            Check(!held && commands.Last() == "/a" && status.Text.Contains("отменено") && start.Enabled, "cancel");
            at.Checked = true;
            Check(clock.Visible && !hours.Visible && !minutes.Visible, "clock mode");
            controls.OfType<Button>().Single(b => b.Text == "00:00").PerformClick();
            Check(clock.Value == 0 && clockMinute.Value == 0 && commands.Count == 2, "midnight preset");
            var next = DateTime.Now.AddMinutes(3);
            clock.Value = next.Hour;
            clockMinute.Value = next.Minute;
            start.PerformClick();
            int seconds = int.Parse(commands.Last().Substring("/s /f /t ".Length));
            Check(seconds >= 119 && seconds <= 180, "clock button");
            code = 1116;
            window.Execute("/a", null);
            Check(status.Text.Contains("выключения нет") && start.Enabled, "no pending shutdown");
            controls.OfType<RadioButton>().Single(x => x.Text == "Интервал").Checked = true;
            int count = commands.Count;
            foreach (int duration in new int[] { 15, 30, 60, 120 })
            {
                string label = duration < 60 ? duration + " мин" : (duration / 60) + " ч";
                controls.OfType<Button>().Single(b => b.Text == label).PerformClick();
                Check(commands.Count == count && hours.Visible && hours.Value * 60 + minutes.Value == duration, "preset " + duration);
            }
            window.ApplyTheme(false);
            Check(window.BackColor == Color.White, "light theme");
            window.ApplyTheme(true);
            Check(window.BackColor.GetBrightness() < 0.25f, "dark theme");
            var weekly = controls.OfType<RadioButton>().Single(x => x.Text == "По графику");
            weekly.Checked = true;
            var days = controls.OfType<CheckBox>().Where(c => c.Appearance == Appearance.Button).ToArray();
            foreach (var day in days) day.Checked = false;
            Check(!start.Enabled && days.Length == 7, "empty selection");
            days[0].Checked = true;
            Check(start.Enabled, "valid schedule");
            window.EnablePlan(new WeekPlan(31, 1380, false, true));
            Check(held && start.Text == "Пропустить раз" && !days[0].Enabled, "weekly running");
            awake.Checked = false;
            Check(!held && saved != null && !saved.Awake && !saved.Warn, "weekly toggles saved");
            window.SkipOnce();
            var reloaded = WeekPlan.Parse(saved.Command(@"C:\Timer.exe"));
            Check(reloaded.SkipThrough.HasValue && reloaded.Next(DateTimeOffset.Now, TimeZoneInfo.Local).Date > reloaded.SkipThrough,
                "skipped occurrence survives restart");
            window.DisablePlan();
            Check(saved == null && !held && days[0].Enabled && commands.Count == count, "weekly removal");
            controls.OfType<RadioButton>().Single(x => x.Text == "Интервал").Checked = true;
            code = 1190;
            start.PerformClick();
            Check(commands.Last() == "/s /f /t 7200" && status.Text.Contains("уже") && start.Enabled, "existing shutdown");
            code = 0;
            window.EnablePlan(new WeekPlan(127, 123, false, false));
            var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            typeof(TimerWindow).GetField("planned", flags).SetValue(window, DateTimeOffset.Now.AddSeconds(-1));
            var tick = typeof(TimerWindow).GetMethod("Tick", flags);
            int before = commands.Count;
            tick.Invoke(window, null);
            tick.Invoke(window, null);
            Check(commands.Count == before + 1 && commands.Last() == "/s /f /t 0", "weekly fires once through mock");
            window.DisablePlan();
        }
    }
}
