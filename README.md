<p align="center">
  <img src="assets/icon.png" width="128" alt="ProCast clock icon">
</p>

<h1 align="center">ProCast clock</h1>

<p align="center">
  An offline productivity <b>chess clock</b> for Windows 10/11: <b>Focus</b> vs <b>Procrastination</b>.
</p>

Two countdown clocks split your day. Only one runs at a time:

- **FOCUS** (green): deep work. Default `05:00:00`.
- **PROCRASTINATION** (amber, red when low): YouTube, social media, unplanned breaks. Default `02:30:00`.

You **win** the day if Focus reaches `00:00:00` before Procrastination does. Both times are yours to set, from 1 second to 99:59:59.

ProCast clock only watches and changes its own clocks. It never blocks, closes or covers other apps, never takes keyboard focus from them, needs no administrator rights and never goes online.

## Features

- **Set your own times** for each clock (hours, minutes, seconds).
- **Global hotkeys**: switch or pause the clocks from any app.
- **Float mode**: a small always-on-top bar with live clocks, like picture-in-picture. Drag it anywhere.
- **Alarm**: a beeping alarm and a Windows notification when either clock reaches zero.
- **Crash- and sleep-safe**: the clock pauses when the PC sleeps or locks, and loses at most 5 s if the app is killed.
- **Tray icon** that shows the running clock (green, amber or grey).
- Daily rollover at 04:00 (configurable).

## Download and install

1. Go to **[Releases](../../releases/latest)** and download `ProCast-clock-<version>-win-x64.zip`.
2. Extract the whole zip to a folder.
3. Double-click **`Install.cmd`**.

That installs for your Windows user only (no admin needed) and adds Start menu and desktop shortcuts. It also adds an entry to **Settings > Apps**, which is where you uninstall it.

- **No .NET needed.** The exe is self-contained.
- **Portable use:** skip the installer and double-click `ProCast clock.exe` from any folder.
- **"Windows protected your PC"?** The app is not code-signed, so SmartScreen warns about new downloads. Click **More info > Run anyway**.

Requirements: Windows 10 or 11, 64-bit.

## How to use

The app always starts **PAUSED**, even after a crash or a reboot.

| Key (window focused) | Action |
| --- | --- |
| `Space` | Switch Focus ↔ Procrastination. From PAUSED, start Focus. |
| `P` or `Esc` | Pause. If paused, resume the last clock. |
| `T` | **Set times** for both clocks and start a new session. You can also click a clock's numbers. |
| `F` | **Float**: shrink to the always-on-top mini bar. |
| `R` | Reset today's clocks (type `RESET` to confirm; disabled once the day is WIN or LOSS). |

| Global hotkey (works in any app) | Action |
| --- | --- |
| `Ctrl+Alt+Space` | Switch Focus ↔ Procrastination (a small overlay confirms it) |
| `Ctrl+Alt+P` | Pause / resume |
| `Ctrl+Alt+F` | Float mode on / off |

If another app already uses one of these combinations, a banner says so and offers **Rebind…**.

**Float bar:** drag it to move it; it snaps to screen edges and remembers where it was. ⇄ switches, ⏸ pauses, ✕ or a double-click returns to the full window.

**Tray:** closing the window keeps the app running in the tray. Right-click the tray icon for Show, Float, Pause/Resume and **Quit ProCast clock**.

## What happens when…

- **The PC sleeps, hibernates or locks:** the clock pauses and saves. Time away is not charged, and nothing restarts by itself.
- **The app freezes for more than 3 s:** that gap is charged to nobody and the clock pauses.
- **You change the system time, time zone or DST:** remaining time is unaffected.
- **The day changes** (default 04:00): both clocks reset to your times, paused.
- **The app crashes or is killed:** at most 5 s is lost, and the next launch restores your session.

## Your data

Everything is stored locally in `%APPDATA%\ProCast clock\`:

| File | Contents |
| --- | --- |
| `state.json` (+ `.bak`) | Today's clocks |
| `settings.json` | Times, rollover hour, volume, hotkeys, float bar position |
| `logs\` | Daily text logs, kept 14 days |
| `sounds\` | The generated sounds, written for reference |

Uninstalling asks whether to delete this folder; by default it is kept.

<details>
<summary><b>settings.json keys</b> (edit only while the app is closed)</summary>

| Key | Default | Notes |
| --- | --- | --- |
| `focus_target_ms` | `18000000` | 5 h. Set from the app with **Set times**. |
| `procrastination_allowance_ms` | `9000000` | 2.5 h. Same. |
| `rollover_hour` | `4` | 0–23 |
| `suspend_gap_ms` | `3000` | A stall longer than this counts as sleep |
| `on_procrastination_expired` | `switch_to_focus` | or `allow_debt` |
| `resume_on_unlock` | `false` | |
| `volume`, `muted` | `0.7`, `false` | Also set by the slider and mute button |
| `hotkey_toggle`, `hotkey_pause`, `hotkey_mini_bar` | `Ctrl+Alt+Space`, `Ctrl+Alt+P`, `Ctrl+Alt+F` | Also set by **Rebind…** |
| `mini_bar_on`, `mini_bar_left`, `mini_bar_top` | `false`, `null`, `null` | Float bar state and position |

</details>

## Build from source

You need the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) (x64). Visual Studio is optional.

```bat
dotnet build "ProCast clock.sln"
dotnet test  "tests\ProCast clock.Core.Tests"
```

| Script | Output |
| --- | --- |
| `publish.bat` | `dist\ProCast clock.exe`: small single-file exe for your own PC (needs the .NET 8 Desktop Runtime). Works even while the app is running. |
| `release.ps1` | `release\ProCast-clock-<version>-win-x64.zip`: self-contained exe + installer, ready to share. |

Run `release.ps1` with `powershell -ExecutionPolicy Bypass -File release.ps1`.

**Publishing a release on GitHub:** set `<Version>` in `src/ProCast clock.App/ProCast clock.App.csproj`, commit, then push a matching tag (`git tag v1.0.1 && git push origin v1.0.1`). The **Release** workflow builds the zip and attaches it to a new GitHub Release.

```
src/ProCast clock.Core/          net8.0, no Windows references: engine, persistence, sound synthesis, settings
src/ProCast clock.App/           WPF app: windows, float bar, tray, hotkeys, OS events
tests/ProCast clock.Core.Tests/  xUnit tests with a deterministic fake clock
installer/                       Install.cmd / install.ps1 / uninstall.ps1 (per-user, no admin)
docs/                            DECISIONS.md (design choices), CHECKLIST.md (manual Windows checks)
```

## License

[MIT](LICENSE)
