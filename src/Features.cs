using System;
using System.Globalization;
using System.Net;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

// Values are also used by saved weekly plans.
internal enum TimerAction { Shutdown, Restart, Sleep, Hibernate, Lock }

internal static class Actions
{
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool LockWorkStation();

    internal static bool NativeTimer(TimerAction action)
    {
        return action == TimerAction.Shutdown || action == TimerAction.Restart;
    }

    internal static string Command(TimerAction action, int seconds)
    {
        switch (action)
        {
            case TimerAction.Shutdown: return "/s /f /t " + seconds.ToString(CultureInfo.InvariantCulture);
            case TimerAction.Restart: return "/r /f /t " + seconds.ToString(CultureInfo.InvariantCulture);
            case TimerAction.Sleep: return "sleep";
            case TimerAction.Hibernate: return "/h";
            case TimerAction.Lock: return "lock";
            default: throw new ArgumentOutOfRangeException("action");
        }
    }

    internal static int Execute(string command)
    {
        if (command == "sleep")
            return Application.SetSuspendState(PowerState.Suspend, false, false) ? 0 : 50;
        if (command == "lock")
        {
            if (LockWorkStation()) return 0;
            int code = Marshal.GetLastWin32Error();
            return code == 0 ? 1 : code;
        }
        return Shutdown.Run(command);
    }
}

internal sealed class Preferences
{
    internal static readonly int[] Leads = { 30, 60, 300, 600 };
    internal static readonly int[] Extensions = { 5, 15, 30 };
    internal readonly int Lead;
    internal readonly int[] Presets;

    internal Preferences() : this(60, new[] { 15, 30, 60, 120 }) { }

    internal Preferences(int lead, int[] presets)
    {
        if (Array.IndexOf(Leads, lead) < 0 || presets.Length != 4 ||
            Array.Exists(presets, x => x < 1 || x > 1440)) throw new ArgumentOutOfRangeException();
        Lead = lead;
        Presets = (int[])presets.Clone();
    }

    internal static string Interval(int minutes)
    {
        return minutes % 60 == 0 ? (minutes / 60) + " " + Language.Get("H") : minutes + " " + Language.Get("M");
    }

    internal static string WarningTime(int seconds)
    {
        return seconds == 30 ? Language.Get("HalfMinute") : (seconds / 60) + " " + Language.Get("M");
    }

    internal static Preferences Parse(string raw)
    {
        string[] parts = (raw ?? "").Split(',');
        int[] values = new int[5];
        if (parts.Length != 5) return new Preferences();
        for (int i = 0; i < values.Length; i++)
            if (!Int32.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out values[i]))
                return new Preferences();
        try { return new Preferences(values[0], new[] { values[1], values[2], values[3], values[4] }); }
        catch (ArgumentOutOfRangeException) { return new Preferences(); }
    }

    internal static Preferences Load()
    {
        try { return Parse(Registry.GetValue(Language.Preferences, "Timer", null) as string); }
        catch (Exception) { return new Preferences(); }
    }

    internal string Serialize() { return Lead + "," + String.Join(",", Presets); }

    internal void Save()
    {
        Registry.SetValue(Language.Preferences, "Timer", Serialize(), RegistryValueKind.String);
    }
}

internal static class Updates
{
    internal static readonly Version Current = new Version(typeof(Updates).Assembly.GetName().Version.ToString(3));
    internal const string Latest = "https://github.com/nikivle/shutdown-timer/releases/latest";
    private const string TagPrefix = "https://github.com/nikivle/shutdown-timer/releases/tag/v";

    internal static Version ReadVersion(string location)
    {
        Version version;
        if (location == null || !location.StartsWith(TagPrefix, StringComparison.Ordinal) ||
            !Version.TryParse(location.Substring(TagPrefix.Length), out version) ||
            version.Build < 0 || version.Revision >= 0) throw new FormatException();
        return version;
    }

    // No credentials, automatic redirects, downloaded binaries or background polling.
    internal static Version Check()
    {
        // The standalone Framework compiler otherwise defaults to legacy TLS.
        ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
        var request = (HttpWebRequest)WebRequest.Create(Latest);
        request.Method = "HEAD";
        request.AllowAutoRedirect = false;
        request.Timeout = request.ReadWriteTimeout = 8000;
        request.UserAgent = "ShutdownTimer/" + Application.ProductVersion;
        using (var response = (HttpWebResponse)request.GetResponse())
            return ReadVersion(response.Headers[HttpResponseHeader.Location]);
    }
}

internal sealed class TaskbarProgress : IDisposable
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int RegisterWindowMessage(string message);
    internal static readonly int Created = RegisterWindowMessage("TaskbarButtonCreated");

    [ComImport, Guid("56FDF344-FD6D-11d0-958A-006097C9A090")]
    private class TaskbarList { }

    [ComImport, Guid("EA1AFB91-9E28-4B86-90E9-9E9F8A5EEFAF"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ITaskbarList3
    {
        void HrInit();
        void AddTab(IntPtr hwnd);
        void DeleteTab(IntPtr hwnd);
        void ActivateTab(IntPtr hwnd);
        void SetActiveAlt(IntPtr hwnd);
        void MarkFullscreenWindow(IntPtr hwnd, [MarshalAs(UnmanagedType.Bool)] bool fullscreen);
        void SetProgressValue(IntPtr hwnd, ulong completed, ulong total);
        void SetProgressState(IntPtr hwnd, int state);
    }

    private ITaskbarList3 taskbar;
    private int previous = -1;
    private bool ready;

    internal void OnCreated()
    {
        Dispose();
        ready = true;
    }

    internal static int Percent(DateTimeOffset start, DateTimeOffset now, DateTimeOffset end)
    {
        if (end <= start) return 100;
        return Math.Max(1, Math.Min(100, (int)(100.0 * (now - start).TotalSeconds / (end - start).TotalSeconds)));
    }

    internal void Update(IntPtr hwnd, int percent)
    {
        if (!ready || previous == percent || (percent == 0 && taskbar == null)) return;
        try
        {
            if (taskbar == null)
            {
                taskbar = (ITaskbarList3)new TaskbarList();
                taskbar.HrInit();
            }
            if (percent == 0) taskbar.SetProgressState(hwnd, 0);
            else taskbar.SetProgressValue(hwnd, (ulong)percent, 100);
            previous = percent;
        }
        catch (COMException) { Dispose(); }
        catch (InvalidCastException) { Dispose(); }
    }

    public void Dispose()
    {
        if (taskbar != null) Marshal.ReleaseComObject(taskbar);
        taskbar = null;
        ready = false;
        previous = -1;
    }
}
