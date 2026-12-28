# Shutdown Timer for Windows

[Русский](README.ru.md) · [MIT](LICENSE) · [Changelog](CHANGELOG.md) · [@nikivle](https://github.com/nikivle)

![Windows 10 and 11](https://img.shields.io/badge/Windows-10%20%7C%2011-245fba) ![Latest version](https://img.shields.io/github/v/release/nikivle/shutdown-timer?color=267558) ![License MIT](https://img.shields.io/badge/license-MIT-5747a8) [![Windows build and tests](https://github.com/nikivle/shutdown-timer/actions/workflows/windows.yml/badge.svg)](https://github.com/nikivle/shutdown-timer/actions/workflows/windows.yml) [![Downloads](https://img.shields.io/github/downloads/nikivle/shutdown-timer/total)](https://github.com/nikivle/shutdown-timer/releases)

Shut down in 30 minutes, at a specific local time, or every weekday at 23:30. A single portable EXE with a countdown, a one-minute warning and optional sleep prevention.

**[Download ShutdownTimer.exe](https://github.com/nikivle/shutdown-timer/releases/latest/download/ShutdownTimer.exe)** · [Release notes and checksums](https://github.com/nikivle/shutdown-timer/releases/latest)

No installer required. The executable is unsigned. Compare its SHA-256 with `SHA256SUMS.txt` from the same release.

> **Save your work first.** Windows will force applications to close. Unsaved changes can be lost.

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

## Closing, cancelling and sleep

- One-time timers use `shutdown.exe /s /f /t N`. With warnings or sleep prevention enabled, closing the window hides it in the tray. Otherwise Windows keeps the timer after the app exits. Reopen the app to cancel. The original countdown cannot be restored after exit.
- **Cancel shutdown** invokes `shutdown.exe /a`, which can also cancel a pending restart or shutdown set by another program. An external cancellation does not automatically clear the displayed countdown or sleep request.
- A weekly schedule runs in the tray while signed in. On confirmation, the app writes its command and settings to the current user's `ShutdownTimer.Weekly` value under `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`. **Disable schedule** removes the entry. At the scheduled time it runs `shutdown.exe /s /f /t 0`. Occurrences missed by 30 seconds or more are skipped.
- The optional warning lets you cancel or skip. Dismissing it with the X keeps the shutdown active. Windows can also display its own notifications.
- Sleep prevention blocks automatic sleep for the timer duration or the entire time a schedule is enabled. The screen can turn off. The app does not wake a sleeping PC.

## Languages

Select the language at the bottom left. Changing it preserves an active timer. The initial language follows Windows, with English as the fallback. Preferences are stored under `HKCU\Software\ShutdownTimer\Preferences`. Windows controls the language of system dialog buttons and OS errors.

English · Русский · Қазақша · Deutsch · Español · Français · Português · 简体中文 · हिन्दी · বাংলা · العربية · اردو · Bahasa Indonesia

## Build and verify

Windows 10 (1703 or later) or Windows 11, .NET Framework 4.7.2 or newer. The app follows the Windows light or dark theme and adjusts to each monitor. It makes no network requests. No Visual Studio or NuGet is required.

```powershell
.\build.cmd
.\build.cmd test
Get-FileHash .\bin\ShutdownTimer.exe -Algorithm SHA256
```

The output is `bin\ShutdownTimer.exe`. Tests use mock shutdown, startup and power commands. CI builds the executable and runs the tests on Windows. Checksums identify individual binaries, so compare a downloaded EXE with its own release checksum.

## Publishing a release

1. Update the assembly, file and displayed versions in `src/ShutdownTimer.cs` and the version in `src/timer.manifest`. Add a `## X.Y.Z` section to [CHANGELOG.md](CHANGELOG.md).
2. Push the commit to `main`. For a rehearsal, run [Windows build and tests](https://github.com/nikivle/shutdown-timer/actions/workflows/windows.yml) manually on `main` with the temporary draft option selected. It verifies the uploads and removes its own draft.
3. From the tested commit, run `git tag vX.Y.Z` and `git push origin vX.Y.Z` with the new version. GitHub Actions builds and tests that tag, checks the version and the SHA-256 of all three uploads, then publishes the release with the matching changelog entry.

## License

© 2026 [nikivle](https://github.com/nikivle) · [MIT](LICENSE).

