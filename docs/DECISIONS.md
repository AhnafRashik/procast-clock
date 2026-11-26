# Decisions

Choices made where the build prompt was open or ambiguous. Newest phase last.

## Phase 1

### Environment and tooling

1. **SDK install.** The build PC had .NET runtimes but no SDK. The .NET 8 SDK (8.0.428) was installed per-user to `%USERPROFILE%\.dotnet` with Microsoft's `dotnet-install.ps1` (no admin rights, nothing system-wide). Remove that folder to undo. `publish.bat` looks there if `dotnet` on `PATH` has no SDK.
2. **Test packages.** `xunit` is the only test library. `Microsoft.NET.Test.Sdk` and `xunit.runner.visualstudio` are also referenced because `dotnet test` cannot discover xUnit tests without them. They are test infrastructure only and never ship.
3. **Names with spaces.** Folders and project files keep the spec's names (`ProCast clock.Core`, …). C# namespaces cannot contain spaces, so namespaces and the Core/test assembly names are `ProCastClock.*`. The app assembly is named `ProCast clock` so the published file is `dist\ProCast clock.exe`.

### Engine

4. **Day key** = local date of `NowLocal − rollover_hour`, formatted `yyyy-MM-dd`. Keys are compared ordinally (ISO dates sort lexically).
5. **Autosave cadence.** The engine saves on every mode change, outcome and pause. While a clock runs it saves when ≥ 4.5 s have passed since the last save, not 5 s. With 250 ms ticks that jitter up to 500 ms, unsaved time then never exceeds the 5 s promise. The crash test checks this with jittered ticks.
6. **A single tick's delta is split exactly** at zero crossings. For example, if Focus has 100 ms left and the tick is 250 ms, 100 ms finishes Focus (WIN) and 150 ms becomes overtime. After a LOSS auto-switch the remainder goes to Focus, so no time is lost or double-counted.
7. **LOSS auto-switch counts as a switch.** The spec says every change between the two active modes increments the counter, so the automatic switch after a LOSS is counted too.
8. **`on_procrastination_expired` applies whenever Procrastination crosses zero**, including after a WIN. The outcome stays locked either way. Once the bank is at zero, time in Procrastination is debt (shown as a red `+HH:MM:SS`) and no further auto-switch happens.
9. **Focus reaching zero after a LOSS** keeps the LOSS. Further Focus time accumulates as `focus_overtime_ms` so the day's real work is still recorded.
10. **Reset is refused once WIN or LOSS is locked** (outcome lock: "nothing in the UI can change it, including reset"). The R key then shows a banner instead of the dialog.
11. **Reset clears** both clocks to the current settings, switch count, overtime, debt and last active mode. It sets `was_reset = true` and pauses. In Phase 1 the reset is written to the log file. The `events` table arrives with SQLite in Phase 2.
12. **Space while the suspend-gap pause is being detected.** Every command settles elapsed time first. If that settle finds a > 3 s gap, the engine pauses (charging nothing) and the command then acts on PAUSED. Space therefore starts Focus. This only happens if a key is pressed in the 250 ms before the timer notices the gap.
13. **`continuous_focus_ms`** is tracked from Phase 1 (it is a `state.json` field). It is reset by any switch, pause, suspend gap, reset, rollover or app restart. Fischer Increment Mode, which uses it, is Phase 3.
14. **Backwards day jump.** If the wall clock moves to an earlier day key than the saved one, the engine logs one warning per episode and keeps the current day. It does not roll over, and remaining time is untouched.
15. **Rollover check** runs on launch (`CheckRollover()` right after loading) and inside `Tick()` every 30 s of monotonic time. Elapsed time is settled to the old day before the reset.
16. **Phase 1 rollover** resets the clocks and shows a banner naming the previous day's result (WIN, LOSS or INCOMPLETE). Archiving to `days` and splitting segments arrive in Phase 2, as the prompt specifies.

### Persistence

17. **`saved_at_utc`** is set by `TimerEngine.Snapshot()` from the injected clock, so Core never reads the system time directly. A test scans Core's sources to enforce this.
18. **JSON enum spelling.** `mode` is `PAUSED | FOCUS_ACTIVE | PROCRASTINATION_ACTIVE`, `last_active_mode` is `FOCUS | PROCRASTINATION | null`, and `outcome` is `WIN | LOSS | null`.
19. **Validation on load.** A file that parses but has an unknown schema version, a bad day key, a negative duration or an unknown mode is treated as unreadable, and the `.bak` is tried next.
20. **Leftover `state.json.tmp`** is never trusted (it may be partial). It is deleted on load.
21. **`File.Replace` fallback.** If `File.Replace` throws an `IOException` (for example, a scanner holding the file), the code copies the current file to `.bak` and then moves `.tmp` over it. The target is never half-written.
22. **"Session restored" banner** appears when the loaded state differs from a fresh day: clocks not at the defaults, switches, overtime, debt, an outcome, a reset, or a last active mode. The time shown is `saved_at_utc` in local time.
23. **`settings.json`** was added to the data folder. Phase 1 needs to persist volume, mute, hotkey rebinding and the "tray hint shown" flag, and Phase 2 adds the Settings dialog on top of the same file. Bad values are clamped and an unreadable file falls back to defaults with a banner.

### Audio

24. **Sound levels.** Each sound has designed absolute levels (pause taps are quieter than clicks). Samples are only ever scaled down to avoid clipping, then multiplied by `volume × 32767`. The peak therefore never exceeds the volume setting, as test 10 checks.
25. **Durations:** focus click 140 ms, procrastination click 110 ms, pause 150 ms (two taps 60 ms apart), victory ≈ 1.46 s (notes 130 ms apart, then a 1.2 s tail), time-out 0.92 s (2 × 0.4 s plus a 0.12 s gap), watchdog note 150 ms.
26. **Noise** uses fixed-seed `System.Random`, so the sounds are identical on every run.
27. **WAV files in `sounds\`** are written once at full volume, for reference. Playback always uses in-memory buffers rebuilt at the current volume (`SoundPlayer` has no volume control). Moving the slider rebuilds the buffers after a 200 ms debounce and plays a short preview click.
28. **Which sounds play:** Space, resume, and unlock-resume play the click of the new mode. A manual pause plays the taps. A WIN plays the chime and a LOSS the buzzer. The LOSS auto-switch plays no click, so it does not cut off the buzzer. Pauses caused by sleep, lock, exit, rollover or reset are silent.

### App and Windows integration

29. **Extra Win32 calls.** Besides the four listed in the prompt, the app uses `UnregisterHotKey` and `Get/SetWindowLongPtr` to apply `WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW` to its own overlay, as section 7 requires. It also uses `DwmSetWindowAttribute` to give its own windows a dark title bar ("dark only"). None of these touch another process.
30. **Overlays.** The hotkey flash is non-activating and click-through (`WS_EX_TRANSPARENT`). The WIN/LOSS overlay is non-activating but can be clicked to dismiss, and closes after 6 s. Both sit top-centre of the primary monitor's work area and are about 400 px wide, never full-screen. The same `HotkeyToast` class draws both.
31. **Tray menu** is Show, Pause/Resume, Quit ProCast clock. The prompt's "Mini-mode" item belongs to Phase 2 (the mini-pill) and is left out rather than shown as a non-working placeholder. Left-clicking the icon shows the window.
32. **Top bar in Phase 1** shows the date, an outcome chip (WIN/LOSS), a "reset today" mark, switches today, volume, mute and Pause. The streak (Phase 2), Mini-mode (Phase 2), Analytics (Phase 3) and Settings (Phase 2) buttons are added in their phases rather than shown as dead buttons.
33. **Hotkey failure banner** stays until fixed. Its **Rebind…** button opens a small capture dialog that needs Ctrl, Alt or Win plus a key. The new combination is saved to `settings.json` and registered at once. The full hotkey settings UI is Phase 2.
34. **If the tray icon fails to initialise**, closing the window quits (after pausing and saving) instead of hiding into nothing.
35. **Resume on unlock** (default off) resumes only if this lock is what paused a running clock.
36. **Refresh.** One 250 ms `DispatcherTimer` ticks the engine. The window redraws on each tick only while visible and not minimised. When hidden, only the tray tooltip updates, once a second. Text and styles are re-applied only when they change.
37. **Startup order.** The window is shown first. Tray, sounds, hotkeys and power/session hooks are set up right after the first frame (dispatcher `Background` priority), which keeps time-to-window low.
38. **Unhandled UI exceptions** are logged, trigger an emergency save, show an error banner, and are marked handled so the clock keeps running.
39. **`--data-dir <folder>`** command-line override, for testing without touching `%APPDATA%`.
40. **Second instance** signals the first through a named auto-reset event (`Local\ProCastClock.ShowWindow`). The event is created before the single-instance mutex is checked, so the signal cannot be lost.
41. **Single-file publish** uses `DebugType=none` so `dist\` contains only `ProCast clock.exe`.

### Post-Phase-1 changes (user requests, 2026-11-26)

42. **Editable clock times.** "Set times" button (top bar), the **T** key, or clicking either clock's numerals opens a dialog with hours/minutes/seconds for Focus and Procrastination. Range is 1 second to 99:59:59 per clock (`AppSettings.Normalize` now clamps to this instead of 1 min–24 h). The chosen times are saved to `settings.json`, so they also apply to new days, Reset, and rollover.
43. **Applying new times starts a new session** (`TimerEngine.StartNewSession`): both clocks restart from the new times, paused, and switch count, overtime, debt and outcome are cleared. Unlike Reset (decision on typed RESET + outcome lock), this is allowed after WIN or LOSS, because picking new durations is an explicit choice to play a new round. The dialog warns when a session is in progress; its OK button is the confirmation.
44. **Timer-end alarm.** Whenever either countdown reaches 00:00:00 the engine raises `ClockExpired`, including for the second clock after the outcome is already locked. The app plays a new `Alarm` sound (3 groups of 4 short 1 kHz beeps, about 3.3 s) and shows a Windows tray notification. It replaces the Victory chime and Time-out buzzer for those moments (both remain in `SoundSynth` but are no longer played). The WIN/LOSS overlay still shows for the deciding expiry; a later expiry shows a "TIME UP" overlay instead.
45. **Mini bar (the spec's Phase 2 mini-pill, pulled forward on request).** A frameless, always-on-top, non-activating bar (`MiniBar`, `WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW`) shows both clocks with Switch, Pause and Close buttons. Clicking or dragging it never takes keyboard focus, and it is hidden from the taskbar and Alt+Tab. Opened by `F` ("Float"; was `M`, changed on request), the **Float** button, the tray menu, or global **Ctrl+Alt+F** (user's choice; `hotkey_mini_bar`, rebindable through the same failure banner).
46. **Bar replaces the window.** Showing the bar hides the main window; ✕, double-click, Ctrl+Alt+F again, tray Show or a second launch close the bar and bring the window back. The hotkey flash overlay is skipped while the bar is up, since the bar already shows the state. WIN/LOSS/TIME UP overlays still appear.
47. **Bar state persists.** `mini_bar_on`, `mini_bar_left` and `mini_bar_top` are saved, so the app relaunches as the bar in the same place. The position is clamped to the current virtual screen on show (an unplugged monitor cannot strand it) and snaps to the primary work-area edges within 16 px. The tray menu now has a "Float (mini bar)" item (supersedes the omission in decision 31).
48. **App icon** comes from the user's `App Icon.jfif`, converted to `src/ProCast clock.App/Assets/app.ico` (PNG entries at 16–256 px). It is the .exe icon (`ApplicationIcon`) and the title-bar icon of the main window and dialogs. The tray keeps its runtime-drawn green/amber/grey dots, because their colour shows the running mode.

### Distribution (2026-11-26)

49. **Shareable release = self-contained single-file exe** (`release.ps1`: `--self-contained`, `IncludeNativeLibrariesForSelfExtract`, `EnableCompressionInSingleFile`), so other PCs need no .NET install. It is about 63 MB versus about 1 MB for the framework-dependent `publish.bat` build, which is kept for development.
50. **Per-user script installer instead of an MSI/Inno Setup package:** no extra build tools and no admin rights. `install.ps1` copies to `%LOCALAPPDATA%\Programs\ProCast clock`, creates Start menu and desktop shortcuts, and registers an HKCU uninstall entry (Settings > Apps). Re-running it upgrades. The uninstaller removes only shortcuts that point into its own install folder, and keeps `%APPDATA%\ProCast clock` unless the user agrees to delete it. The exe is not code-signed, so SmartScreen warns on first run.
51. **GitHub Actions:** `ci.yml` builds and tests on every push and PR to `main`. `release.yml` runs on `v*` tags: it builds the zip with `release.ps1`, fails if the tag does not match `<Version>`, and publishes a GitHub Release with the zip attached. Version 1.0.0 is the first public release.
52. **Inno Setup installer replaces the script installer (v1.0.1).** Users found the zip + `Install.cmd` route confusing (wrong download, running from inside the zip). Releases now carry three files with version-less names, so `releases/latest/download/<name>` links in the README never break: `ProCast-clock-Setup.exe` (per-user, `PrivilegesRequired=lowest`, fixed folder `%LOCALAPPDATA%\Programs\ProCast clock`, desktop shortcut on by default, `AppMutex` asks the user to quit a running copy, uninstall asks before deleting `%APPDATA%\ProCast clock`, and it removes the old script installer's Settings > Apps entry), `ProCast-clock-portable.exe`, and `ProCast-clock-win-x64.zip`. CI installs Inno Setup with Chocolatey.
