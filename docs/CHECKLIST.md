# Manual Windows checklist

Run these on real Windows 10/11 with `dist\ProCast clock.exe`. Items marked *(Phase 2)* cannot pass until that phase ships.

Tip: Task Manager → Details shows the `ProCast clock.exe` working set; the log in `%APPDATA%\ProCast clock\logs\` records every mode change, pause reason, hotkey registration and save error.

## Phase 1

- [ ] **Crash recovery.** Start Focus and note the clock. Wait at least 6 s, then end `ProCast clock.exe` from Task Manager (End task). Relaunch. The app shows `PAUSED` on both cards with *"Session restored from HH:MM. Press Space to resume."*, and the remaining times are within 5 s of the last value you saw.
- [ ] **Global hotkeys, no focus theft.** Focus VS Code (cursor in an editor) and press `Ctrl+Alt+Space`, then `Ctrl+Alt+P`. Repeat in Chrome with the cursor in the address bar. Each press flashes a small overlay top-centre for about 1.2 s and plays a click. Your caret stays where it was, typing continues in VS Code or Chrome, and the overlay is not in Alt+Tab or the taskbar.
- [ ] **Sleep.** With Focus running, close the lid or choose Start → Power → Sleep. Wait at least a minute and wake. The clock is paused, a banner says it was paused for sleep, and the Focus time equals what it showed before sleep.
- [ ] **Lock.** With Focus running, press Win+L, wait a minute and sign back in. The clock is paused with a "locked" banner and no time was charged for the gap. It did not resume by itself.
- [ ] **Hotkey already taken.** Register `Ctrl+Alt+Space` in another app first (for example, a PowerToys or AutoHotkey shortcut), then launch ProCast clock. A warning banner names `Ctrl+Alt+Space`, the app does not crash, and in-app `Space` still works. Click **Rebind…**, press e.g. `Ctrl+Alt+F9` and confirm. The banner disappears and the new combination works globally.
- [ ] **Close to tray.** Click the window's ✕. The window disappears, the process keeps running, and the first time only, a notification says it is still running. The tray icon is green, amber or grey to match the mode. Right-click → Pause/Resume works; left-click (or Show) brings the window back; **Quit ProCast clock** exits. Relaunch afterwards: it starts PAUSED with the saved times.
- [ ] **Single instance.** With the app hidden in the tray, launch the exe again. No second copy appears in Task Manager and the existing window comes forward.
- [ ] **Reset.** Press `R`. The dialog's Reset button stays disabled until you type exactly `RESET`. After the reset, both clocks show the defaults, the top bar shows "reset today", and the log has a `RESET` line. Once a day is WIN or LOSS, `R` only shows a banner.
- [ ] **WIN/LOSS overlays.** Set `focus_target_ms` to `60000` in `settings.json` (with the app closed), relaunch, press `R` and type `RESET` so the new target applies, then run Focus for a minute. The victory chime plays, a non-modal overlay appears that does not take focus (click it or wait 6 s), and Focus counts up `+00:00:xx`. For LOSS, use a small `procrastination_allowance_ms` instead: the buzzer plays and the app switches to Focus. Restore the settings afterwards.
- [ ] **Sounds.** The volume slider changes loudness (a preview click plays), mute silences everything, and both are remembered after restart.
- [ ] **Shutdown/sign-out.** With Focus running, sign out of Windows. Sign back in and launch the app: it shows PAUSED with *"Session restored"*, and the time is within 5 s of when you signed out.
- [ ] **Per-monitor DPI.** Move the window between monitors with different scaling. Text stays sharp and the layout does not jump.
- [ ] **Performance.** Launch from a cold start: the window appears in under 1 s. With a clock running and the window visible, CPU is under 1% in Task Manager. Leave it in the tray for 10 minutes and record the working set (target < 80 MB) and CPU.
- [ ] **Never obstructs.** With a clock running for a while, during hotkeys, WIN/LOSS and sleep/lock: ProCast clock never steals focus, never closes, minimises or covers another window (apart from the small overlay), and never asks for administrator rights (no UAC prompt).

## Later phases

- [ ] *(Phase 2)* Restart Windows and sign in with "Start with Windows" on: the app opens PAUSED.
- [ ] *(Phase 2)* Mini-pill across two monitors with different scaling; unplug one and relaunch. The pill is clamped onto a monitor that still exists.
