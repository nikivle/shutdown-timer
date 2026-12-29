# Shutdown Timer for Windows and Linux

**[Debian, Ubuntu and CachyOS](linux/README.md#linux-installation)** · Installation, builds and Linux desktop support

## Windows

[Русский](README.ru.md) · [MIT](LICENSE) · [Changelog](CHANGELOG.md) · [@nikivle](https://github.com/nikivle)

![Windows 10 and 11](https://img.shields.io/badge/Windows-10%20%7C%2011-245fba) ![Latest version](https://img.shields.io/github/v/release/nikivle/shutdown-timer?color=267558) ![License MIT](https://img.shields.io/badge/license-MIT-5747a8) [![Windows and Linux builds](https://github.com/nikivle/shutdown-timer/actions/workflows/windows.yml/badge.svg)](https://github.com/nikivle/shutdown-timer/actions/workflows/windows.yml) [![Downloads](https://img.shields.io/github/downloads/nikivle/shutdown-timer/total)](https://github.com/nikivle/shutdown-timer/releases)

Choose **Shut down**, **Restart**, **Sleep**, **Hibernate** or **Lock PC** at the top of the window. Set an interval, pick an exact time or repeat on selected weekdays. One portable EXE with a live countdown and a Windows taskbar progress bar.

**[Download ShutdownTimer.exe](https://github.com/nikivle/shutdown-timer/releases/latest/download/ShutdownTimer.exe)** · [Release notes and checksums](https://github.com/nikivle/shutdown-timer/releases/latest)

No installer required. The executable is unsigned. Compare its SHA-256 with `SHA256SUMS.txt` from the same release.

> **Save your work before shutdown or restart.** These actions force applications to close. Unsaved changes can be lost.

<p>
  <img src="images/interval-en.png" width="46%" alt="A 30-minute delay in light mode">
  <img src="images/schedule-en.png" width="46%" alt="Weekday schedule in dark mode">
</p>

## Pick a mode

| Mode | How it works |
| --- | --- |
| Interval | Enter 1 minute to 999 hours 59 minutes, or pick 15 min, 30 min, 1 h or 2 h. |
| Exact time | Pick the next occurrence of a local time. If that minute has already started, the preview will show the next occurrence. |
| Schedule | Choose one time and any combination of weekdays. Use **Skip once** to skip the next occurrence, even across a restart. |

Check the preview and click **Start timer** or **Enable schedule**. Presets only select a value. Disable the schedule before changing its days or time, switching to a one-time timer, or moving or deleting the EXE.

## Settings and tray controls

- The gear opens settings. Choose a warning lead of 30 seconds or 1, 5 or 10 minutes. Set each of the four interval buttons to 1–1440 minutes. **Reset** restores the defaults in the form. Click **Save** to apply them.
- While a timer is active, closing the window keeps it in the tray. Left-click the icon to reopen it. Right-click to start the selected action with a preset, extend or cancel a timer, or skip or disable a schedule. Tray presets start immediately.
- Click **+5**, **+15** or **+30** in the warning or tray to add minutes to the current deadline. For a weekly schedule this only postpones the next occurrence in the running session. If the new deadline is still within the warning period, the next warning appears one minute before it. Closing the warning keeps the timer active.
- **Check for updates** contacts GitHub only when clicked and offers a link to the latest release. Downloads and installation are manual.

## How timers work

One-time shutdown and restart use `shutdown.exe /s /f /t N` and `shutdown.exe /r /f /t N`. Windows keeps the countdown if the app exits unexpectedly. Cancellation and extension use `shutdown.exe /a`, which can also cancel a system timer set by another app. Extension then schedules a new deadline. Cancelling outside the app does not clear its countdown or sleep request.

Sleep, hibernation and lock require a running timer and Windows support for the action. The app never enables hibernation or changes the power plan. Sleep prevention applies to the one-time countdown or to the entire active schedule. The display can turn off. The timer does not wake the PC.

A schedule runs in the tray while signed in. On confirmation, the app writes its command and settings to the current user's `ShutdownTimer.Weekly` value under `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`. **Disable schedule** removes it. Actions timed by the app, including weekly occurrences, are skipped when at least 30 seconds overdue.

## Languages

Select the language at the bottom left. Changing it preserves an active timer. The initial language follows Windows, with English as the fallback. Preferences are stored under `HKCU\Software\ShutdownTimer\Preferences`. Windows controls the language of system dialog buttons and OS errors.

English · Русский · Қазақша · Deutsch · Español · Français · Português · 简体中文 · हिन्दी · বাংলা · العربية · اردو · Bahasa Indonesia

## Build and verify

Windows 10 (1703 or later) or Windows 11, .NET Framework 4.7.2 or newer. The app follows the Windows light or dark theme and adjusts to each monitor. Startup and timers work offline. No Visual Studio or NuGet is required.

```powershell
.\build.cmd
.\build.cmd test
Get-FileHash .\bin\ShutdownTimer.exe -Algorithm SHA256
```

The output is `bin\ShutdownTimer.exe`. Tests use mock shutdown, startup and power commands. CI builds the executable and runs the tests on Windows. Checksums identify individual binaries, so compare a downloaded EXE with its own release checksum.

## Updating and rolling back on Windows

Keep the previous EXE and its checksum. Note your schedule, disable it, cancel any active timer and close the app. Extract the ZIP if applicable, verify the new EXE against its SHA-256 and replace the file in the same directory. Start the app, check your preferences and enable the schedule again if needed.

To roll back, repeat these steps with the saved EXE. If the older version lacks your selected action, configure the schedule again before enabling it.

## License

© 2026 [nikivle](https://github.com/nikivle) · [MIT](LICENSE).
