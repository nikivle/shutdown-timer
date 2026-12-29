using System;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

internal sealed class WeekPlan
{
    public readonly int Days, Minute;
    public readonly TimerAction Action;
    public readonly bool Warn, Awake;
    public readonly DateTime? SkipThrough;

    public WeekPlan(int days, int minute, bool warn, bool awake, DateTime? skipThrough = null, TimerAction action = TimerAction.Shutdown)
    {
        if (days < 1 || days > 127 || minute < 0 || minute >= 1440)
            throw new ArgumentOutOfRangeException();
        Days = days;
        Minute = minute;
        Warn = warn;
        Awake = awake;
        SkipThrough = skipThrough;
        Action = action;
    }

    // Bit zero is Monday. A repeated wall time counts only once per scheduled day.
    public DateTimeOffset Next(DateTimeOffset now, TimeZoneInfo zone, DateTime? skipDate = null)
    {
        DateTime first = TimeZoneInfo.ConvertTime(now, zone).Date;
        if (SkipThrough >= first) first = SkipThrough.Value.AddDays(1);
        for (int i = 0; i <= 15; i++)
        {
            DateTime day = first.AddDays(i);
            int bit = ((int)day.DayOfWeek + 6) % 7;
            if (day == skipDate || (Days & (1 << bit)) == 0) continue;
            DateTime local = day.AddMinutes(Minute);
            if (zone.IsInvalidTime(local)) continue;
            if (zone.IsAmbiguousTime(local))
            {
                var offsets = zone.GetAmbiguousTimeOffsets(local);
                Array.Sort(offsets);
                for (int j = offsets.Length - 1; j >= 0; j--)
                {
                    var instant = new DateTimeOffset(local, offsets[j]);
                    if (instant > now) return instant;
                }
            }
            else
            {
                var instant = new DateTimeOffset(local, zone.GetUtcOffset(local));
                if (instant > now) return instant;
            }
        }
        throw new InvalidOperationException(Language.Get("Changed"));
    }

    public string Command(string path)
    {
        string command = String.Format(CultureInfo.InvariantCulture, "\"{0}\" --weekly {1} {2} {3} {4}",
            path, Days, Minute, Warn ? 1 : 0, Awake ? 1 : 0);
        // Keep 1.2 shutdown commands identical, including a stored skip date.
        if (Action != TimerAction.Shutdown) command += " action=" + (int)Action;
        if (SkipThrough.HasValue) command += " " + SkipThrough.Value.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        return command;
    }

    public static WeekPlan Parse(string value)
    {
        if (String.IsNullOrEmpty(value) || value[0] != '"') return null;
        int end = value.IndexOf('"', 1);
        if (end < 2) return null;
        string[] args = value.Substring(end + 1).Trim().Split(' ');
        int days, minute;
        if ((args.Length < 5 || args.Length > 7) || args[0] != "--weekly" ||
            !Int32.TryParse(args[1], out days) || days < 1 || days > 127 ||
            !Int32.TryParse(args[2], out minute) || minute < 0 || minute >= 1440 ||
            (args[3] != "0" && args[3] != "1") || (args[4] != "0" && args[4] != "1")) return null;
        int pos = 5, action = 0;
        if (args.Length > pos && args[pos].StartsWith("action=", StringComparison.Ordinal))
        {
            if (!Int32.TryParse(args[pos++].Substring(7), out action) || action < 1 || action > 4) return null;
        }
        if (args.Length > pos + 1) return null;
        DateTime skip = default(DateTime);
        if (args.Length > pos && (!DateTime.TryParseExact(args[pos], "yyyyMMdd", CultureInfo.InvariantCulture,
            DateTimeStyles.None, out skip) || skip.Year >= 9999)) return null;
        return new WeekPlan(days, minute, args[3] == "1", args[4] == "1", args.Length > pos ? skip : (DateTime?)null, (TimerAction)action);
    }
}

internal static class Startup
{
    private const string Key = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Name = "ShutdownTimer.Weekly";

    public static string Read()
    {
        using (RegistryKey key = Registry.CurrentUser.OpenSubKey(Key))
            return key == null ? null : key.GetValue(Name) as string;
    }

    // One registry value holds both the launch command and the settings.
    public static void Save(WeekPlan plan)
    {
        string command = plan == null ? null : plan.Command(Application.ExecutablePath);
        if (command != null && command.Length > 259)
            throw new IOException(Language.Get("ShortPath"));
        using (RegistryKey key = Registry.CurrentUser.CreateSubKey(Key))
        {
            if (plan == null) key.DeleteValue(Name, false);
            else key.SetValue(Name, command, RegistryValueKind.String);
        }
    }
}

internal static class Power
{
    [DllImport("kernel32.dll")]
    private static extern uint SetThreadExecutionState(uint flags);

    public static bool KeepAwake(bool enabled)
    {
        const uint continuous = 0x80000000, systemRequired = 1;
        return SetThreadExecutionState(continuous | (enabled ? systemRequired : 0)) != 0;
    }
}

internal enum DueAction { Wait, Warn, Fire, Missed }

internal static class Deadline
{
    public static DueAction Check(DateTimeOffset now, DateTimeOffset target, bool managed, bool warn, bool notified, int lead = 60)
    {
        double seconds = (target - now).TotalSeconds;
        if (seconds <= 0)
            return managed && seconds > -30 ? DueAction.Fire : DueAction.Missed;
        if (warn && !notified && seconds <= lead) return DueAction.Warn;
        return DueAction.Wait;
    }
}
