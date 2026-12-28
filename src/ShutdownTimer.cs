using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using System.Reflection;
using Microsoft.Win32;
using System.Threading;
using Timer = System.Windows.Forms.Timer;
using System.Threading.Tasks;

[assembly: AssemblyTitle("Shutdown Timer")]
[assembly: AssemblyCopyright("Copyright (c) 2026 nikivle")]
[assembly: AssemblyCompany("nikivle")]
[assembly: AssemblyProduct("Shutdown Timer")]
[assembly: AssemblyVersion("1.2.0.0")]
[assembly: AssemblyFileVersion("1.2.0.0")]

internal static class Shutdown
{
    internal static DateTimeOffset NextTime(DateTimeOffset now, TimeSpan clock, TimeZoneInfo zone)
    {
        return new WeekPlan(127, (int)clock.TotalMinutes, false, false).Next(now, zone);
    }

    internal static string Arguments(TimeSpan delay)
    {
        int seconds = (int)Math.Ceiling(delay.TotalSeconds);
        if (seconds < 1) throw new ArgumentException(Language.Get("Minimum"));
        return "/s /f /t " + seconds.ToString(CultureInfo.InvariantCulture);
    }

    internal static int Run(string arguments)
    {
        var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "shutdown.exe"), arguments);
        info.UseShellExecute = false;
        info.CreateNoWindow = true;
        using (Process process = Process.Start(info))
        {
            process.WaitForExit();
            return process.ExitCode;
        }
    }
}

internal sealed class ClockField : NumericUpDown
{
    protected override void UpdateEditText()
    {
        Text = Value.ToString("00", CultureInfo.InvariantCulture);
    }
}

internal abstract class ScaledWindow : Form
{
    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left, Top, Right, Bottom;
    }

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    private readonly Size designSize;
    private int dpi;
    protected Font bodyFont, timeFont;

    protected ScaledWindow(int width, int height)
    {
        designSize = new Size(width, height);
        AutoScaleMode = AutoScaleMode.None;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = designSize;
    }

    protected int Px(int units)
    {
        return (units * dpi + 48) / 96;
    }

    protected void Place(Control control, int x, int y, int width, int height)
    {
        control.Bounds = Rectangle.FromLTRB(Px(x), Px(y), Px(x + width), Px(y + height));
    }

    protected abstract void LayoutContent(int scale);

    internal void FitToScreen(int requestedDpi, Rectangle work, Point origin)
    {
        if (requestedDpi <= 0 || work.IsEmpty || WindowState != FormWindowState.Normal) return;
        // Leave room for the native frame and caption, even during a monitor change.
        int frameWidth = Math.Max(Width - ClientSize.Width, (16 * requestedDpi + 95) / 96);
        int frameHeight = Math.Max(Height - ClientSize.Height, (40 * requestedDpi + 95) / 96);
        Size limit = SystemInformation.MaxWindowTrackSize;
        int maxX = (Math.Min(work.Width, limit.Width) - frameWidth) * 96 / designSize.Width;
        int maxY = (Math.Min(work.Height, limit.Height) - frameHeight) * 96 / designSize.Height;
        int scale = Math.Max(1, Math.Min(requestedDpi, Math.Min(maxX, maxY)));
        if (scale != dpi)
        {
            SuspendLayout();
            dpi = scale;
            Font previousBody = bodyFont, previousTime = timeFont;

            bodyFont = new Font("Segoe UI", 14f * dpi / 96, GraphicsUnit.Pixel);
            timeFont = new Font("Segoe UI Semibold", 20f * dpi / 96, GraphicsUnit.Pixel);
            Font = bodyFont;
            ClientSize = new Size(Px(designSize.Width), Px(designSize.Height));
            LayoutContent(dpi);
            ResumeLayout(true);
            if (previousBody != null) previousBody.Dispose();
            if (previousTime != null) previousTime.Dispose();
            Invalidate(true);
        }
        Location = new Point(Math.Max(work.Left, Math.Min(origin.X, work.Right - Width)),
            Math.Max(work.Top, Math.Min(origin.Y, work.Bottom - Height)));
    }

    private void RefreshDisplay()
    {
        if (!IsHandleCreated || IsDisposed) return;
        FitToScreen((int)GetDpiForWindow(Handle), Screen.FromHandle(Handle).WorkingArea, Location);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        RefreshDisplay();
    }

    protected override void OnResizeEnd(EventArgs e)
    {
        base.OnResizeEnd(e);
        RefreshDisplay();
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (Visible) RefreshDisplay();
    }

    protected override void WndProc(ref Message message)
    {
        const int DpiChanged = 0x02E0, DisplayChanged = 0x007E, SettingChanged = 0x001A;
        if (message.Msg == DpiChanged && message.LParam != IntPtr.Zero)
        {
            NativeRect suggested = (NativeRect)Marshal.PtrToStructure(message.LParam, typeof(NativeRect));
            Rectangle bounds = Rectangle.FromLTRB(suggested.Left, suggested.Top, suggested.Right, suggested.Bottom);
            FitToScreen(message.WParam.ToInt32() & 0xffff, Screen.FromRectangle(bounds).WorkingArea, bounds.Location);
            message.Result = IntPtr.Zero;
            return;
        }
        base.WndProc(ref message);
        if (message.Msg == DisplayChanged || (message.Msg == SettingChanged && message.WParam.ToInt64() == 47))
            RefreshDisplay();
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (!disposing) return;
        if (bodyFont != null) bodyFont.Dispose();
        if (timeFont != null) timeFont.Dispose();
    }
}

internal sealed class WarningWindow : ScaledWindow
{
    internal readonly Label Countdown = new Label { TextAlign = ContentAlignment.MiddleCenter };
    internal readonly Button Stop = new Button { FlatStyle = FlatStyle.Flat, ForeColor = Color.White };
    private readonly Label message = new Label {
        Text = Language.Get("Note"),
        TextAlign = ContentAlignment.MiddleCenter
    };

    internal WarningWindow() : base(380, 175)
    {
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        TopMost = true;
        Stop.FlatAppearance.BorderSize = 0;
        Controls.AddRange(new Control[] { Countdown, message, Stop });
        Localize();
    }

    internal void Localize()
    {
        message.Text = Language.Get("Note");
        RightToLeft = Language.Rtl ? RightToLeft.Yes : RightToLeft.No;
    }

    protected override void LayoutContent(int scale)
    {
        Countdown.Font = timeFont;
        Place(Countdown, 10, 10, 360, 40);
        Place(message, 16, 50, 348, 54);
        Place(Stop, 36, 113, 308, 42);
    }
}

internal sealed class TimerWindow : ScaledWindow
{
    private readonly Button languages = new Button();
    private const string ProfileUrl = "https://github.com/nikivle";
    private readonly LinkLabel version = new LinkLabel {
        Text = "v1.2.0   ·   @nikivle", TextAlign = ContentAlignment.MiddleRight,
        LinkBehavior = LinkBehavior.HoverUnderline, AccessibleDescription = ProfileUrl
    };
    private readonly RadioButton after = new RadioButton();
    private readonly RadioButton at = new RadioButton();
    private readonly NumericUpDown hours = new NumericUpDown();
    private readonly NumericUpDown minutes = new NumericUpDown();
    private readonly NumericUpDown clockHour = new ClockField();
    private readonly NumericUpDown clockMinute = new ClockField();
    private readonly Label colon = new Label();
    private readonly RadioButton weekly = new RadioButton();
    private readonly CheckBox[] days = new CheckBox[7];
    private readonly CheckBox warn = new CheckBox();
    private readonly CheckBox awake = new CheckBox();
    private readonly Action<WeekPlan> save;
    private readonly Func<bool, bool> requestPower;
    private WeekPlan plan;
    private bool notified, holding, dark, updating;
    private NotifyIcon tray;
    private WarningWindow popup;
    private DateTime? lastOccurrence;
    private Color surface, primary;
    private readonly Label hourUnit = new Label();
    private readonly Label minuteUnit = new Label();
    private readonly Label clockUnit = new Label();
    private readonly Label title = new Label();
    private readonly Label preview = new Label();
    private readonly Label status = new Label();
    private readonly Label note = new Label();
    private readonly Button start = new Button();
    private readonly Button cancel = new Button();
    private readonly Button[] presets = new Button[4];
    private readonly int[] intervals = { 15, 30, 60, 120 };
    private readonly int[] eveningHours = { 22, 23, 0, 1 };
    private readonly Timer refresh = new Timer { Interval = 1000 };
    private readonly Func<string, Task<int>> run;
    private Color ink = Color.FromArgb(21, 37, 63);
    private Color accent = Color.FromArgb(25, 85, 187);
    private Color muted = Color.FromArgb(74, 92, 117);
    private Color border = Color.FromArgb(202, 213, 229);
    private Color tint = Color.FromArgb(232, 241, 255);
    private readonly Icon timerIcon;
    private readonly Bitmap mark;
    private Font headingFont, smallFont;
    private DateTimeOffset? planned;
    private DateTimeOffset? previewTarget;
    private DateTime previewMinute;
    private bool busy;

    internal TimerWindow(Func<string, Task<int>> command, Action<WeekPlan> persist, Func<bool, bool> power) : base(452, 511)
    {
        run = command;
        save = persist;
        requestPower = power;
        SuspendLayout();
        timerIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        using (Stream stream = typeof(TimerWindow).Assembly.GetManifestResourceStream("mark.png"))
        using (Image source = Image.FromStream(stream))
            mark = new Bitmap(source);
        Icon = timerIcon;
        Text = Language.Get("App");
        ForeColor = ink;
        BackColor = Color.White;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        DoubleBuffered = true;

        AddLabel(title, "", ink);
        AddMode(after, "");
        AddMode(at, "");
        AddMode(weekly, "");
        hours.Maximum = 999;
        minutes.Maximum = 59;
        minutes.Value = 30;
        hours.TextAlign = minutes.TextAlign = HorizontalAlignment.Center;
        clockHour.Maximum = 23;
        clockHour.Value = 23;
        clockMinute.Maximum = 59;
        clockHour.TextAlign = clockMinute.TextAlign = HorizontalAlignment.Center;
        Controls.AddRange(new Control[] { hours, minutes, clockHour, clockMinute });
        AddLabel(hourUnit, Language.Get("H"), muted);
        AddLabel(minuteUnit, Language.Get("M"), muted);
        AddLabel(colon, ":", ink);
        colon.TextAlign = ContentAlignment.MiddleCenter;
        AddLabel(clockUnit, Language.Get("Local"), muted);
        for (int i = 0; i < days.Length; i++)
        {
            var day = new CheckBox { Appearance = Appearance.Button,
                TextAlign = ContentAlignment.MiddleCenter, FlatStyle = FlatStyle.Flat, Checked = i < 5 };
            day.CheckedChanged += delegate { UpdatePreview(); };
            days[i] = day;
            Controls.Add(day);
        }

        for (int i = 0; i < intervals.Length; i++)
        {
            int index = i;
            Button preset = new Button();
            presets[i] = preset;
            AddButton(preset, "");
            preset.Click += delegate {
                if (after.Checked)
                {
                    hours.Value = intervals[index] / 60;
                    minutes.Value = intervals[index] % 60;
                }
                else
                {
                    clockHour.Value = eveningHours[index];
                    clockMinute.Value = 0;
                }
                UpdatePreview();
            };
        }

        AddLabel(preview, "", accent);
        warn.Checked = true;
        Controls.AddRange(new Control[] { warn, awake });
        warn.CheckedChanged += delegate { OptionsChanged(); };
        awake.CheckedChanged += delegate { OptionsChanged(); };
        AddLabel(note, Language.Get("Note"), muted);
        AddButton(start, Language.Get("Start"));
        start.ForeColor = Color.White;
        start.BackColor = accent;
        start.FlatAppearance.BorderSize = 0;
        start.FlatAppearance.MouseOverBackColor = Color.FromArgb(20, 68, 155);
        start.Click += delegate { Schedule(); };
        AddButton(cancel, Language.Get("Cancel"));
        cancel.Click += delegate { CancelCurrent(); };
        AddLabel(status, "", muted);
        foreach (Control item in Controls)
            if (item is ButtonBase) item.Paint += DrawInactive;
        status.AccessibleName = Language.Get("Status");
        AcceptButton = start;
        after.CheckedChanged += delegate { UpdatePreview(); };
        at.CheckedChanged += delegate { UpdatePreview(); };
        hours.ValueChanged += delegate { UpdatePreview(); };
        minutes.ValueChanged += delegate { UpdatePreview(); };
        clockHour.ValueChanged += delegate { UpdatePreview(); };
        clockMinute.ValueChanged += delegate { UpdatePreview(); };
        weekly.CheckedChanged += delegate { UpdatePreview(); };
        AddButton(languages, "");
        languages.Click += delegate { ShowLanguages(); };
        version.Links.Clear();
        int handleStart = version.Text.IndexOf('@');
        version.Links.Add(handleStart, version.Text.Length - handleStart, ProfileUrl);
        version.LinkClicked += delegate {
            try
            {
                using (Process browser = Process.Start(new ProcessStartInfo(ProfileUrl) { UseShellExecute = true })) { }
            }
            catch (Win32Exception ex)
            {
                MessageBox.Show(this, ex.Message + Environment.NewLine + ProfileUrl, Text,
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        };
        Controls.Add(version);
        after.Checked = true;
        ChangeLanguage(Language.Current);
        ApplyTheme(SystemDark());
        refresh.Tick += delegate { Tick(); };
        refresh.Start();
        ResumeLayout(false);
    }

    private void ShowLanguages()
    {
        var menu = new ContextMenuStrip { Font = bodyFont, BackColor = surface, ForeColor = ink };
        foreach (Language lang in Language.All)
        {
            var option = new ToolStripMenuItem(lang.ToString()) { Checked = lang == Language.Current };
            option.Click += delegate {
                ChangeLanguage(lang);
                try { Language.Save(); }
                catch (Exception ex) { status.Text = Language.Get("Error") + " · " + ex.Message; }
            };
            menu.Items.Add(option);
        }
        menu.Closed += delegate { BeginInvoke(new Action(menu.Dispose)); };
        menu.Show(languages, Point.Empty, ToolStripDropDownDirection.AboveRight);
    }

    internal void ChangeLanguage(Language value)
    {
        Language.Current = value;
        languages.Text = value + "   ▾";
        languages.AccessibleName = Language.Get("Language");
        Text = Language.Get("App");
        if (tray != null) tray.Text = Text;
        title.Text = Language.Get("Title");
        after.Text = Language.Get("Delay");
        at.Text = Language.Get("Exact");
        weekly.Text = Language.Get("Weekly");
        hourUnit.Text = Language.Get("H");
        minuteUnit.Text = Language.Get("M");
        hours.AccessibleName = Language.Get("Hours");
        minutes.AccessibleName = Language.Get("Minutes");
        clockHour.AccessibleName = at.Text + " · " + hours.AccessibleName;
        clockMinute.AccessibleName = at.Text + " · " + minutes.AccessibleName;
        clockUnit.Text = Language.Get("Local");
        string[] names = Language.Get("Days").Split(' ');
        for (int i = 0; i < days.Length; i++)
        {
            days[i].Text = names[i];
            days[i].RightToLeft = Language.Rtl ? RightToLeft.Yes : RightToLeft.No;
        }
        if (IsHandleCreated) ArrangeDays();
        warn.Text = Language.Get("Warn");
        note.Text = Language.Get("Note");
        status.AccessibleName = Language.Get("Status");
        foreach (Control control in Controls)
            if (control != version && !(control is NumericUpDown) && control != languages)
                control.RightToLeft = Language.Rtl ? RightToLeft.Yes : RightToLeft.No;
        if (popup != null)
        {
            popup.Text = Text;
            popup.Localize();
            popup.Stop.Text = Language.Get(plan == null ? "Cancel" : "SkipAlert");
        }
        UpdatePreview();
        if (planned.HasValue)
        {
            status.Text = plan != null ? Language.Get("Active") : ScheduledText(planned.Value);
            Tick();
        }
    }

    private static string ScheduledText(DateTimeOffset time)
    {
        return time.ToString("dd.MM.yyyy · HH:mm:ss", CultureInfo.InvariantCulture) + "  " + Language.Get("Close");
    }

    private void DrawInactive(object sender, PaintEventArgs e)
    {
        var item = (ButtonBase)sender;
        if (!dark || item.Enabled || item == warn || item == awake) return;
        Rectangle rect = item.ClientRectangle;
        rect.Inflate(-1, -1);
        using (var brush = new SolidBrush(item.BackColor)) e.Graphics.FillRectangle(brush, rect);
        TextRenderer.DrawText(e.Graphics, item.Text, item.Font, rect, muted,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
    }

    private void AddLabel(Label label, string text, Color color)
    {
        label.Text = text;
        label.ForeColor = color;
        label.TextAlign = ContentAlignment.MiddleLeft;
        Controls.Add(label);
    }

    private void AddMode(RadioButton mode, string text)
    {
        mode.Text = text;
        mode.Appearance = Appearance.Button;
        mode.TextAlign = ContentAlignment.MiddleCenter;
        mode.FlatStyle = FlatStyle.Flat;
        mode.FlatAppearance.CheckedBackColor = tint;
        Controls.Add(mode);
    }

    private void AddButton(Button button, string text)
    {
        button.Text = text;
        button.FlatStyle = FlatStyle.Flat;
        button.FlatAppearance.BorderColor = border;
        button.BackColor = Color.White;
        Controls.Add(button);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        CaptionTheme(Handle, dark);
    }

    protected override void WndProc(ref Message message)
    {
        if (message.Msg == 0x1A && IsHandleCreated && !IsDisposed)
        {
            bool current = SystemDark();
            if (current != dark) ApplyTheme(current);
        }
        base.WndProc(ref message);
    }

    protected override void LayoutContent(int scale)
    {
        Font previousHeading = headingFont, previousSmall = smallFont;
        headingFont = new Font("Segoe UI Semibold", 23f * scale / 96, GraphicsUnit.Pixel);
        smallFont = new Font("Segoe UI", 13f * scale / 96, GraphicsUnit.Pixel);
        title.Font = headingFont;
        hours.Font = minutes.Font = clockHour.Font = clockMinute.Font = colon.Font = preview.Font = timeFont;
        status.Font = note.Font = smallFont;
        Place(title, 23, 15, 354, 38);
        Place(after, 26, 64, 126, 37);
        Place(at, 159, 64, 134, 37);
        Place(weekly, 300, 64, 126, 37);
        Place(hours, 26, 119, 88, 36);
        Place(hourUnit, 116, 119, 39, 32);
        Place(minutes, 156, 119, 78, 36);
        Place(minuteUnit, 240, 119, 60, 32);
        Place(clockHour, 26, 119, 74, 36);
        Place(colon, 100, 117, 26, 36);
        Place(clockMinute, 126, 119, 74, 36);
        Place(clockUnit, 208, 119, 218, 32);
        for (int i = 0; i < presets.Length; i++)
            Place(presets[i], 26 + i * 102, 167, 94, 33);
        ArrangeDays();
        Place(preview, 24, 212, 406, 34);
        Place(warn, 27, 251, 400, 26);
        Place(awake, 27, 280, 400, 26);
        Place(note, 24, 312, 406, 43);
        Place(start, 26, 366, 190, 42);
        Place(cancel, 226, 366, 200, 42);
        Place(status, 24, 411, 406, 53);
        Place(languages, 26, 464, 182, 32);
        Place(version, 220, 465, 206, 30);
        foreach (CheckBox day in days) day.Font = smallFont;
        if (previousHeading != null) previousHeading.Dispose();
        if (previousSmall != null) previousSmall.Dispose();
    }

    private void ArrangeDays()
    {
        int x = 26;
        for (int i = 0; i < days.Length; i++)
        {
            int width = 52;
            if (Language.Current.Code == "ur") width = i == 3 ? 70 : 49;
            Place(days[i], Language.Rtl ? 452 - x - width : x, 167, width, 33);
            x += width + 6;
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        e.Graphics.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
        e.Graphics.DrawImage(mark, new Rectangle(Px(392), Px(18), Px(34), Px(34)));
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    private static void CaptionTheme(IntPtr handle, bool enabled)
    {
        int value = enabled ? 1 : 0;
        if (DwmSetWindowAttribute(handle, 20, ref value, 4) != 0)
            DwmSetWindowAttribute(handle, 19, ref value, 4);
    }

    private static bool SystemDark()
    {
        return !SystemInformation.HighContrast && Object.Equals(Registry.GetValue(
            @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
            "AppsUseLightTheme", 1), 0);
    }

    internal void ApplyTheme(bool night)
    {
        dark = night;
        surface = night ? Color.FromArgb(27, 32, 43) : Color.White;
        ink = night ? Color.FromArgb(238, 243, 252) : Color.FromArgb(21, 37, 63);
        muted = night ? Color.FromArgb(186, 198, 219) : Color.FromArgb(74, 92, 117);
        primary = night ? Color.FromArgb(43, 101, 199) : Color.FromArgb(25, 85, 187);
        accent = night ? Color.FromArgb(136, 188, 255) : primary;
        border = night ? Color.FromArgb(77, 91, 112) : Color.FromArgb(202, 213, 229);
        tint = night ? Color.FromArgb(37, 60, 94) : Color.FromArgb(232, 241, 255);
        BackColor = surface;
        ForeColor = title.ForeColor = colon.ForeColor = ink;
        note.ForeColor = status.ForeColor = hourUnit.ForeColor = minuteUnit.ForeColor = clockUnit.ForeColor = muted;
        preview.ForeColor = accent;
        foreach (Control control in Controls)
        {
            var input = control as NumericUpDown;
            if (input != null)
            {
                input.BackColor = night ? Color.FromArgb(42, 49, 64) : surface;
                input.ForeColor = ink;
            }
            var button = control as ButtonBase;
            if (button != null)
            {
                button.BackColor = surface;
                button.ForeColor = ink;
                button.FlatAppearance.BorderColor = border;
                button.FlatAppearance.CheckedBackColor = tint;
                button.FlatAppearance.MouseOverBackColor = tint;
            }
        }
        languages.BackColor = night ? tint : Color.FromArgb(240, 244, 250);
        languages.ForeColor = ink;
        version.ForeColor = muted;
        version.LinkColor = version.ActiveLinkColor = version.VisitedLinkColor = accent;
        start.ForeColor = Color.White;
        start.FlatAppearance.MouseOverBackColor = Color.FromArgb(30, 77, 161);
        if (IsHandleCreated) CaptionTheme(Handle, night);
        UpdatePreview();
    }

    private int DayMask()
    {
        int result = 0;
        for (int i = 0; i < days.Length; i++)
            if (days[i].Checked) result |= 1 << i;
        return result;
    }

    private WeekPlan Selection()
    {
        return new WeekPlan(weekly.Checked ? DayMask() : 127, (int)clockHour.Value * 60 +
            (int)clockMinute.Value, warn.Checked, awake.Checked);
    }

    private DateTimeOffset Target(DateTimeOffset now)
    {
        if (after.Checked)
            return now.AddHours((int)hours.Value).AddMinutes((int)minutes.Value).ToLocalTime();
        return Selection().Next(now, TimeZoneInfo.Local);
    }

    private static string When(DateTimeOffset now, DateTimeOffset target)
    {
        int daysAhead = (target.Date - now.Date).Days;
        string day = daysAhead == 0 ? Language.Get("Today") : daysAhead == 1 ? Language.Get("Tomorrow") : target.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);
        return day + " · " + target.ToString("HH:mm", CultureInfo.InvariantCulture);
    }

    private void SelectStyle(ButtonBase button, bool selected)
    {
        button.BackColor = selected ? tint : surface;
        button.ForeColor = selected ? accent : ink;
        button.FlatAppearance.BorderColor = selected ? accent : border;
    }

    private void UpdatePreview()
    {
        if (updating || (!after.Checked && !at.Checked && !weekly.Checked)) return;
        bool duration = after.Checked;
        bool repeat = weekly.Checked;
        bool editing = !busy && !planned.HasValue;
        after.Enabled = at.Enabled = weekly.Enabled = editing;
        hours.Enabled = minutes.Enabled = clockHour.Enabled = clockMinute.Enabled = editing;
        hours.Visible = minutes.Visible = hourUnit.Visible = minuteUnit.Visible = duration;
        clockHour.Visible = clockMinute.Visible = colon.Visible = clockUnit.Visible = !duration;
        SelectStyle(after, duration);
        SelectStyle(at, at.Checked);
        SelectStyle(weekly, repeat);
        foreach (CheckBox day in days)
        {
            day.Visible = repeat;
            day.Enabled = editing;
            SelectStyle(day, day.Checked);
        }
        for (int i = 0; i < presets.Length; i++)
        {
            presets[i].Visible = !repeat;
            presets[i].Enabled = editing;
            int value = intervals[i];
            string interval = value < 60 ? value + " " + Language.Get("M") : (value / 60) + " " + Language.Get("H");
            presets[i].Text = duration ? interval : eveningHours[i].ToString("00") + ":00";
            SelectStyle(presets[i], duration ? hours.Value * 60 + minutes.Value == value
                : clockHour.Value == eveningHours[i] && clockMinute.Value == 0);
        }
        awake.Text = repeat ? Language.Get("Keep") : Language.Get("Awake");
        languages.Enabled = warn.Enabled = awake.Enabled = !busy;
        cancel.Text = repeat ? Language.Get("Disable") : Language.Get("Cancel");
        cancel.Enabled = !busy && (!repeat || plan != null);
        start.Text = repeat ? (plan == null ? Language.Get("Enable") : Language.Get("Skip"))
            : planned.HasValue ? Language.Get("Running") : Language.Get("Start");
        DateTimeOffset now = DateTimeOffset.Now;
        previewMinute = now.LocalDateTime.AddTicks(-(now.Ticks % TimeSpan.TicksPerMinute));
        bool valid = repeat ? DayMask() != 0 : !duration || hours.Value + minutes.Value > 0;
        start.Enabled = !busy && valid && (!planned.HasValue || repeat);
        start.BackColor = start.Enabled ? primary : tint;
        AcceptButton = plan == null ? start : null;
        if (planned.HasValue)
        {
            if (repeat) preview.Text = When(now, planned.Value);
            return;
        }
        previewTarget = valid ? Target(now) : (DateTimeOffset?)null;
        preview.Text = valid ? When(now, previewTarget.Value) :
            repeat ? Language.Get("Choose") : Language.Get("Minimum");
        status.Text = repeat ? Language.Get("WeeklyHint")
            : warn.Checked || awake.Checked ? Language.Get("Tray")
            : Language.Get("Close");
    }

    private bool Persist(WeekPlan value)
    {
        try { save(value); return true; }
        catch (Exception ex)
        {
            MessageBox.Show(this, Language.Get("Error") + " · " + ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
            return false;
        }
    }

    private void OptionsChanged()
    {
        if (updating) return;
        if (plan != null)
        {
            var changed = new WeekPlan(plan.Days, plan.Minute, warn.Checked, awake.Checked, plan.SkipThrough);
            if (Persist(changed)) plan = changed;
            else
            {
                updating = true;
                warn.Checked = plan.Warn;
                awake.Checked = plan.Awake;
                updating = false;
            }
        }
        if (!warn.Checked) CloseWarning();
        notified = false;
        UpdatePreview();
        UpdateBackground();
        Tick();
    }

    internal void EnablePlan(WeekPlan value)
    {
        updating = true;
        weekly.Checked = true;
        clockHour.Value = value.Minute / 60;
        clockMinute.Value = value.Minute % 60;
        for (int i = 0; i < days.Length; i++) days[i].Checked = (value.Days & (1 << i)) != 0;
        warn.Checked = value.Warn;
        awake.Checked = value.Awake;
        updating = false;
        plan = value;
        NextOccurrence(null);
    }

    private void NextOccurrence(DateTime? skip)
    {
        CloseWarning();
        lastOccurrence = skip;
        planned = plan.Next(DateTimeOffset.Now, TimeZoneInfo.Local, skip);
        notified = false;
        UpdatePreview();
        status.Text = Language.Get("Active");
        UpdateBackground();
    }

    internal void SkipOnce()
    {
        if (plan == null || busy) return;
        var changed = new WeekPlan(plan.Days, plan.Minute, plan.Warn, plan.Awake, planned.Value.Date);
        if (!Persist(changed)) return;
        plan = changed;
        NextOccurrence(null);
        status.Text = Language.Get("Skipped");
    }

    private void Schedule()
    {
        if (busy) return;
        if (plan != null)
        {
            DateTimeOffset current = planned.Value;
            if (Confirm(Language.Get("ConfirmSkip") + "\r\n" + current.ToString("dd.MM · HH:mm")) && planned == current)
                SkipOnce();
            return;
        }
        if (planned.HasValue || (weekly.Checked && DayMask() == 0)) return;
        DateTimeOffset now = DateTimeOffset.Now;
        DateTimeOffset target = Target(now);
        if (target <= now || (!after.Checked && target != previewTarget))
        {
            UpdatePreview();
            status.Text = Language.Get("Changed");
            return;
        }
        if (weekly.Checked)
        {
            var selected = Selection();
            string detail = target.ToString("dd.MM.yyyy · HH:mm") + "\r\n\r\n" + Language.Get("ConfirmStart")
                + "\r\n\r\n" + Language.Get("Note");
            if (selected.Awake) detail += "\r\n\r\n" + Language.Get("Keep");
            if (Confirm(detail) && Persist(selected)) EnablePlan(selected);
            return;
        }
        Execute(Shutdown.Arguments(target - now), target);
    }

    private bool Confirm(string message)
    {
        return MessageBox.Show(this, message, Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question,
            MessageBoxDefaultButton.Button2) == DialogResult.Yes;
    }

    private void CancelCurrent()
    {
        if (busy) return;
        if (plan != null)
        {
            if (Confirm(Language.Get("ConfirmOff"))) DisablePlan();
        }
        else if (Confirm(Language.Get("ConfirmCancel")))
            Execute("/a", null);
    }

    internal void DisablePlan()
    {
        if (!Persist(null)) return;
        plan = null;
        planned = null;
        CloseWarning();
        UpdatePreview();
        UpdateBackground();
        status.Text = Language.Get("Off");
    }

    internal async void Execute(string arguments, DateTimeOffset? target)
    {
        if (busy) return;
        busy = true;
        UpdatePreview();
        string result;
        try
        {
            int code = await run(arguments);
            if (IsDisposed) return;
            if (code == 0 || code == 1116)
            {
                CloseWarning();
                notified = false;
                planned = code == 0 ? target : null;
                result = code == 1116 ? Language.Get("None") :
                    target.HasValue ? ScheduledText(target.Value) : Language.Get("Cancelled");
            }
            else if (code == 1190 || code == 1115)
                result = Language.Get("Already");
            else result = Language.Get("Error") + " Windows " + code + ". " + new Win32Exception(code).Message;
        }
        catch (Exception ex) { result = Language.Get("Error") + " · " + ex.Message; }
        finally { busy = false; }
        UpdatePreview();
        status.Text = result;
        UpdateBackground();
        Tick();
        if (!Visible && !planned.HasValue) Close();
    }

    private async void FireWeekly()
    {
        busy = true;
        CloseWarning();
        DateTime date = planned.Value.Date;
        UpdatePreview();
        string error = null;
        try
        {
            int code = await run("/s /f /t 0");
            if (code != 0) error = new Win32Exception(code).Message;
        }
        catch (Exception ex) { error = ex.Message; }
        finally { busy = false; }
        if (IsDisposed) return;
        NextOccurrence(date);
        if (error != null)
        {
            status.Text = Language.Get("Error") + " · " + error;
            RestoreWindow();
        }
    }

    private void Tick()
    {
        if (busy || IsDisposed) return;
        DateTimeOffset now = DateTimeOffset.Now;
        bool minuteChanged = now.LocalDateTime < previewMinute || now.LocalDateTime >= previewMinute.AddMinutes(1);
        if (!planned.HasValue)
        {
            if (minuteChanged) UpdatePreview();
            return;
        }
        DateTimeOffset target = planned.Value;
        if (plan != null && minuteChanged)
        {
            if (TimeZoneInfo.ConvertTime(target, TimeZoneInfo.Local).DateTime != target.DateTime)
            {
                NextOccurrence(lastOccurrence);
                return;
            }
            UpdatePreview();
        }
        long seconds = (long)Math.Ceiling((target - now).TotalSeconds);
        if (plan == null && seconds > 0)
            preview.Text = String.Format(Language.Get("Remaining") + " {0:00}:{1:00}:{2:00}", seconds / 3600, seconds / 60 % 60, seconds % 60);
        switch (Deadline.Check(now, target, plan != null, warn.Checked, notified))
        {
            case DueAction.Warn:
                notified = true;
                ShowWarning();
                break;
            case DueAction.Fire:
                FireWeekly();
                return;
            case DueAction.Missed:
                if (plan != null) NextOccurrence(target.Date);
                else
                {
                    planned = null;
                    CloseWarning();
                    UpdatePreview();
                    UpdateBackground();
                    status.Text = Language.Get("Expired");
                    if (!Visible) Close();
                }
                return;
        }
        if (popup != null) popup.Countdown.Text = String.Format(Language.Get("Warning"), seconds);
    }

    private bool NeedsTray
    {
        get { return planned.HasValue && (plan != null || warn.Checked || awake.Checked); }
    }

    private void UpdateBackground()
    {
        bool desired = planned.HasValue && awake.Checked;
        if (holding != desired)
        {
            if (requestPower(desired)) holding = desired;
            else status.Text = Language.Get("SleepError");
        }
        if (NeedsTray && tray == null)
        {
            tray = new NotifyIcon { Icon = timerIcon, Text = Text };
            tray.MouseClick += delegate { RestoreWindow(); };
        }
        if (tray != null) tray.Visible = NeedsTray;
    }

    internal void RestoreWindow()
    {
        if (!Visible) Show();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Activate();
        if (popup != null) popup.Activate();
    }

    private void ShowWarning()
    {
        if (popup != null) return;
        popup = new WarningWindow { Text = Text, Icon = timerIcon, BackColor = surface, ForeColor = ink };
        popup.Stop.BackColor = primary;
        popup.Stop.Text = plan == null ? Language.Get("Cancel") : Language.Get("SkipAlert");
        popup.Stop.Click += delegate {
            if (busy || !planned.HasValue) return;
            if (plan != null) SkipOnce();
            else Execute("/a", null);
        };
        popup.FormClosed += delegate { popup = null; };
        popup.Show();
        CaptionTheme(popup.Handle, dark);
    }

    private void CloseWarning()
    {
        if (popup != null) popup.Close();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (e.CloseReason == CloseReason.UserClosing && (busy || NeedsTray))
        {
            e.Cancel = true;
            if (!busy) Hide();
        }
        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            refresh.Dispose();
            if (holding) { requestPower(false); holding = false; }
            if (tray != null) tray.Dispose();
            CloseWarning();
        }
        base.Dispose(disposing);
        if (!disposing) return;
        if (headingFont != null) headingFont.Dispose();
        if (smallFont != null) smallFont.Dispose();
        if (timerIcon != null) timerIcon.Dispose();
        if (mark != null) mark.Dispose();
    }
}

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        bool login = args.Length > 0 && args[0] == "--weekly";
        bool first;
        using (var signal = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\ShutdownTimer.7C19A.1", out first))
        {
            if (!first)
            {
                if (!login) signal.Set();
                return;
            }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Language.Initialize();
            string raw;
            try { raw = Startup.Read(); }
            catch (Exception ex)
            {
                if (!login) MessageBox.Show(ex.Message, Language.Get("App"));
                return;
            }
            WeekPlan saved = WeekPlan.Parse(raw);
            bool samePath = saved != null && String.Equals(raw, saved.Command(Application.ExecutablePath),
                StringComparison.OrdinalIgnoreCase);
            if (login && !samePath) return;
            using (var window = new TimerWindow(s => Task.Run(() => Shutdown.Run(s)), Startup.Save, Power.KeepAwake))
            {
                IntPtr handle = window.Handle;
                if (saved != null)
                {
                    if (!samePath)
                    {
                        if (MessageBox.Show(Language.Get("Move"),
                            window.Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
                        try { Startup.Save(saved); }
                        catch (Exception ex) { MessageBox.Show(ex.Message, window.Text); return; }
                    }
                    window.EnablePlan(saved);
                }
                var listener = ThreadPool.RegisterWaitForSingleObject(signal, delegate {
                    try { window.BeginInvoke(new Action(window.RestoreWindow)); }
                    catch (InvalidOperationException) { }
                }, null, -1, false);
                window.FormClosed += delegate { Application.ExitThread(); };
                if (!login) window.Show();
                Application.Run();
                listener.Unregister(null);
            }
        }
    }
}

