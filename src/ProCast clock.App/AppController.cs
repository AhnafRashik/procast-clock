using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using ProCastClock.App.Windows;
using ProCastClock.Core.Audio;
using ProCastClock.Core.Engine;
using ProCastClock.Core.Persistence;
using ProCastClock.Core.Settings;

namespace ProCastClock.App;

/// <summary>
/// Composition root: wires the Core engine to the window, tray, hotkeys, sounds and OS events.
/// Everything runs on the UI thread; the engine is ticked every 250 ms by a DispatcherTimer.
/// </summary>
public sealed class AppController
{
    private const string PauseReasonBanner = "pause-reason";
    private const string RestoreBanner = "restore";

    private readonly App _app;
    private readonly string _dataDir;
    private readonly IClock _clock = new SystemClock();

    private AppSettings _settings = new();
    private AppSettingsStore _settingsStore = null!;
    private JsonStateStore _store = null!;
    private TimerEngine _engine = null!;
    private MainWindow _window = null!;
    private ISoundService? _sound;
    private ITrayService? _tray;
    private IHotkeyService? _hotkeys;
    private IPowerSessionMonitor? _power;
    private readonly DispatcherTimer _tick = new(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(TimerEngine.TickIntervalMs) };
    private readonly DispatcherTimer _volumeDebounce = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private HotkeyToast? _toast;
    private MiniBar? _miniBar;
    private long _tickCount;
    private bool _quitting;
    private bool _shutDown;
    private bool _pausedByLock;
    private string? _lastSaveError;
    private int _unexpectedErrors;

    public AppController(App app, string dataDirectory)
    {
        _app = app;
        _dataDir = dataDirectory;
    }

    // ───────────────────────────── startup ─────────────────────────────

    public void Start()
    {
        Directory.CreateDirectory(_dataDir);
        Log.Init(Path.Combine(_dataDir, "logs"));
        Log.Info($"Starting ProCast clock {typeof(AppController).Assembly.GetName().Version} (data: {_dataDir})");

        _settingsStore = new AppSettingsStore(_dataDir);
        _settings = _settingsStore.Load(out string? settingsError);
        if (settingsError is not null) Log.Warn(settingsError);

        _store = new JsonStateStore(_dataDir);
        var load = _store.Load();
        Log.Info($"State load: {load.Source}" + (load.PrimaryError is null ? "" : $"; primary: {load.PrimaryError}")
                 + (load.BackupError is null ? "" : $"; backup: {load.BackupError}"));

        _engine = new TimerEngine(_clock, _settings, load.State);
        _engine.ModeChanged += OnModeChanged;
        _engine.OutcomeDecided += OnOutcomeDecided;
        _engine.ClockExpired += OnClockExpired;
        _engine.SuspendGapDetected += OnSuspendGap;
        _engine.DayRolledOver += OnDayRolledOver;
        _engine.Warning += w => Log.Warn(w);
        _engine.SaveRequested += SaveState;

        _window = new MainWindow();
        _window.ToggleRequested += () => Toggle(global: false);
        _window.PauseRequested += () => TogglePause(global: false);
        _window.ResetRequested += RequestReset;
        _window.SetTimesRequested += RequestSetTimes;
        _window.MiniBarRequested += ToggleMiniBar;
        _window.VolumeChanged += OnVolumeChanged;
        _window.MuteToggled += OnMuteToggled;
        _window.CloseRequested += OnWindowClosing;
        _window.IsVisibleChanged += (_, _) => RefreshNow();
        _window.StateChanged += (_, _) => RefreshNow();

        // Banners for how the state was loaded.
        if (load.Source == StateLoadSource.Backup)
            _window.ShowBanner(new Banner("load", "state.json could not be read, so today's clocks were restored from the backup copy.", BannerKind.Warning));
        else if (load.BothFailed)
            _window.ShowBanner(new Banner("load", "Saved state could not be read (state.json and its backup). Started a fresh day with default clocks.", BannerKind.Error));
        if (settingsError is not null)
            _window.ShowBanner(new Banner("settings", "settings.json could not be read; using default settings.", BannerKind.Warning));

        if (load.State is not null && load.State.HasProgress(_settings))
        {
            string at = load.State.SavedAtUtc.ToLocalTime().ToString("HH:mm", CultureInfo.InvariantCulture);
            _window.ShowBanner(new Banner(RestoreBanner, $"Session restored from {at}. Press Space to resume.", clearsOnResume: true));
        }

        _engine.CheckRollover(); // also handles "app was closed across the rollover"

        _window.SetAudio(_settings.Volume, _settings.Muted);
        _window.SetGlobalHint(_settings.HotkeyToggle);
        _window.Render(_engine);
        if (_settings.MiniBarOn) ShowMiniBar(); // reopen the way the user left it
        else _window.Show();

        _tick.Tick += OnTick;
        _tick.Start();
        _volumeDebounce.Tick += (_, _) => ApplyVolume();

        // Everything that is not needed for the first frame happens right after it.
        _window.Dispatcher.BeginInvoke(DispatcherPriority.Background, InitServices);
    }

    private void InitServices()
    {
        if (_shutDown) return;

        Try("power/session events", () =>
        {
            _power = new PowerSessionMonitor(_window.Dispatcher);
            _power.Suspending += OnSuspending;
            _power.Resumed += () => Log.Info("System resumed");
            _power.Locked += OnLocked;
            _power.Unlocked += OnUnlocked;
        });

        Try("tray icon", () =>
        {
            _tray = new TrayService();
            _tray.ShowRequested += ShowMainWindow;
            _tray.PauseResumeRequested += () => TogglePause(global: false);
            _tray.MiniBarRequested += ToggleMiniBar;
            _tray.QuitRequested += Quit;
            UpdateTray();
        });

        Try("sounds", () => _sound = new SoundService(Path.Combine(_dataDir, "sounds"), _settings.Volume, _settings.Muted));

        Try("global hotkeys", () =>
        {
            _hotkeys = new HotkeyService();
            _hotkeys.Pressed += OnHotkey;
            RegisterHotkeys();
        });

        Log.Info("Services initialised");
        var diag = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
        diag.Tick += (_, _) =>
        {
            var gi = GC.GetGCMemoryInfo();
            using var me = System.Diagnostics.Process.GetCurrentProcess();
            Log.Info($"DIAG managed={GC.GetTotalMemory(false) / 1048576.0:N1}MB heap={gi.HeapSizeBytes / 1048576.0:N1}MB committed={gi.TotalCommittedBytes / 1048576.0:N1}MB ws={me.WorkingSet64 / 1048576.0:N1}MB private={me.PrivateMemorySize64 / 1048576.0:N1}MB modules={me.Modules.Count} threads={me.Threads.Count}");
        };
        diag.Start();
    }

    private void Try(string what, Action action)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            action();
            Log.Info($"{what} ready in {sw.ElapsedMilliseconds} ms");
        }
        catch (Exception ex)
        {
            Log.Error($"Failed to initialise {what}: {ex}");
            _window.ShowBanner(new Banner("init-" + what, $"Could not start {what}: {ex.Message}", BannerKind.Error));
        }
    }

    // ───────────────────────────── commands ─────────────────────────────

    public void Toggle(bool global)
    {
        _engine.Toggle();
        if (global) FlashOverlay();
    }

    public void TogglePause(bool global)
    {
        _engine.TogglePause();
        if (global) FlashOverlay();
    }

    private void OnHotkey(HotkeyAction action)
    {
        switch (action)
        {
            case HotkeyAction.Toggle: Toggle(global: true); break;
            case HotkeyAction.Pause: TogglePause(global: true); break;
            case HotkeyAction.MiniBar: ToggleMiniBar(); break;
        }
    }

    private void RequestReset()
    {
        if (_engine.Outcome is { } locked)
        {
            _window.ShowBanner(new Banner("reset", $"Today's outcome is locked ({Name(locked)}). Reset is disabled until the next day."));
            return;
        }
        var dialog = new ResetDialog(_window);
        if (dialog.ShowDialog() != true) return;

        if (_engine.Reset())
        {
            Log.Info($"RESET of day {_engine.DayKey} confirmed by typing {ResetDialog.Phrase}");
            _window.ShowBanner(new Banner("reset", "Today's clocks were reset. The day is marked as reset.", clearsOnResume: true));
            _window.RemoveBanner(RestoreBanner);
        }
        else
        {
            _window.ShowBanner(new Banner("reset", "The day's outcome was decided before the reset could happen, so it is locked."));
        }
        RefreshNow();
    }

    private void RequestSetTimes()
    {
        bool inProgress = _engine.Snapshot().HasProgress(_settings);
        var dialog = new SetTimesDialog(_window, _settings.FocusTargetMs, _settings.ProcrastinationAllowanceMs, inProgress);
        if (dialog.ShowDialog() != true) return;

        _settings.FocusTargetMs = dialog.FocusMs;
        _settings.ProcrastinationAllowanceMs = dialog.ProcrastinationMs;
        _settings.Normalize();
        SaveSettings();
        _engine.StartNewSession();
        Log.Info($"New session for {_engine.DayKey}: focus {TimeFormat.Countdown(_settings.FocusTargetMs)}, procrastination {TimeFormat.Countdown(_settings.ProcrastinationAllowanceMs)}");

        _window.RemoveBanner(RestoreBanner);
        _window.RemoveBanner(PauseReasonBanner);
        _window.RemoveBanner("rollover");
        _window.ShowBanner(new Banner("times",
            $"New session: Focus {TimeFormat.Countdown(_settings.FocusTargetMs)} vs Procrastination {TimeFormat.Countdown(_settings.ProcrastinationAllowanceMs)}. Press Space to start.",
            clearsOnResume: true));
        RefreshNow();
    }

    // ───────────────────────────── mini bar ─────────────────────────────

    public void ToggleMiniBar()
    {
        if (_shutDown) return;
        if (_miniBar is not null) ShowMainWindow(); // closes the bar
        else ShowMiniBar();
    }

    private void ShowMiniBar()
    {
        if (_miniBar is not null) return;
        var bar = new MiniBar(_settings.MiniBarLeft, _settings.MiniBarTop);
        bar.SwitchRequested += () => Toggle(global: false);
        bar.PauseRequested += () => TogglePause(global: false);
        bar.CloseRequested += ShowMainWindow;
        bar.OpenMainRequested += ShowMainWindow;
        bar.Moved += (left, top) =>
        {
            _settings.MiniBarLeft = left;
            _settings.MiniBarTop = top;
            SaveSettings();
        };
        _miniBar = bar;
        RenderMiniBar();
        bar.Show(); // non-activating: focus stays in whatever app the user is in
        _window.Hide();
        _toast?.Close();
        if (!_settings.MiniBarOn)
        {
            _settings.MiniBarOn = true;
            SaveSettings();
        }
        Log.Info("Mini bar shown");
    }

    private void CloseMiniBar(bool remember)
    {
        if (_miniBar is null) return;
        var bar = _miniBar;
        _miniBar = null;
        bar.Close();
        if (remember && _settings.MiniBarOn)
        {
            _settings.MiniBarOn = false;
            SaveSettings();
        }
        Log.Info("Mini bar closed");
    }

    private void RenderMiniBar()
    {
        if (_miniBar is null) return;
        var procAccent = _engine.ProcrastinationRemainingMs < 10 * 60_000 ? Brush("CoralBrush") : Brush("ProcBrush");
        _miniBar.Render(_engine.Mode, FocusText(), ProcText(), ModeAccent(), procAccent);
    }

    public void ShowMainWindow()
    {
        if (_shutDown) return;
        CloseMiniBar(remember: true);
        _window.Show();
        if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
        _window.Activate();
        RefreshNow();
    }

    public void Quit()
    {
        if (_shutDown) return;
        _quitting = true;
        ShutdownCore("quit");
        _app.Shutdown(0);
    }

    /// <summary>Pause, save synchronously and release OS resources. Safe to call more than once.</summary>
    public void ShutdownCore(string why)
    {
        if (_shutDown) return;
        _shutDown = true;
        _quitting = true;
        _tick.Stop();
        _volumeDebounce.Stop();
        try
        {
            _engine?.Pause(ModeChangeReason.Exit); // always triggers a save
        }
        catch (Exception ex)
        {
            Log.Error($"Final pause/save failed: {ex}");
        }
        _toast?.Close();
        CloseMiniBar(remember: false); // keep MiniBarOn so the next launch reopens as the bar
        _hotkeys?.Dispose();
        _power?.Dispose();
        _tray?.Dispose();
        _sound?.Dispose();
        Log.Info($"Shut down ({why})");
    }

    public void EmergencySave()
    {
        try
        {
            if (_engine is not null) _store.Save(_engine.Snapshot());
        }
        catch (Exception ex)
        {
            Log.Error($"Emergency save failed: {ex.Message}");
        }
    }

    public void ReportUnexpectedError(Exception ex)
    {
        _unexpectedErrors++;
        _window?.ShowBanner(new Banner("unexpected",
            $"An unexpected error occurred ({ex.GetType().Name}: {ex.Message}). Details are in the logs folder. Errors so far: {_unexpectedErrors}.",
            BannerKind.Error));
    }

    // ───────────────────────────── engine events ─────────────────────────────

    private void OnModeChanged(ModeChange m)
    {
        Log.Info($"Mode {m.OldMode} -> {m.NewMode} ({m.Reason}); switches={_engine.SwitchCount}");

        if (m.NewMode != EngineMode.Paused)
        {
            _window.ClearResumeBanners();
            _pausedByLock = false;
        }

        switch (m.Reason)
        {
            case ModeChangeReason.User or ModeChangeReason.Resume or ModeChangeReason.Unlock:
                _sound?.Play(m.NewMode == EngineMode.ProcrastinationActive ? SoundKind.SwitchToProcrastination : SoundKind.SwitchToFocus);
                break;
            case ModeChangeReason.Pause:
                _sound?.Play(SoundKind.Pause);
                break;
        }
        RefreshNow();
    }

    private void OnOutcomeDecided(DayOutcome outcome)
    {
        Log.Info($"Outcome locked for {_engine.DayKey}: {Name(outcome)}");
        if (outcome == DayOutcome.Win)
        {
            ShowToast(new HotkeyToast("VICTORY", Brush("FocusBrush"),
                "Focus reached 00:00:00 — today is a WIN.",
                "Overtime now counts up. Click to dismiss.",
                TimeSpan.FromSeconds(6), clickThrough: false));
        }
        else
        {
            string next = _settings.OnProcrastinationExpired == ProcrastinationExpiredAction.SwitchToFocus
                ? "Switched to Focus. More procrastination now counts as debt."
                : "Further procrastination counts as debt.";
            ShowToast(new HotkeyToast("TIME OUT", Brush("CoralBrush"),
                "Procrastination bank is empty — today is a LOSS.",
                next + " Click to dismiss.",
                TimeSpan.FromSeconds(6), clickThrough: false));
        }
    }

    private void OnClockExpired(ClockExpiry x)
    {
        string name = x.Clock == ActiveMode.Focus ? "Focus" : "Procrastination";
        Log.Info($"{name} clock reached zero (decided outcome: {x.DecidedOutcome})");
        _sound?.Play(SoundKind.Alarm);
        _tray?.ShowBalloon($"{name} time is up", x.Clock == ActiveMode.Focus
            ? "Focus reached 00:00:00."
            : "Procrastination reached 00:00:00.");

        // The first expiry of the day already got the WIN/LOSS overlay from OnOutcomeDecided.
        if (!x.DecidedOutcome)
        {
            ShowToast(new HotkeyToast("TIME UP", Brush(x.Clock == ActiveMode.Focus ? "FocusBrush" : "CoralBrush"),
                $"{name} reached 00:00:00.",
                "Click to dismiss.",
                TimeSpan.FromSeconds(6), clickThrough: false));
        }
    }

    private void OnSuspendGap(SuspendGap gap)
    {
        Log.Info($"Suspend gap of {gap.GapMs} ms ({gap.FromLocal:O} -> {gap.ToLocal:O}); nothing charged, paused");
        _window.ShowBanner(new Banner(PauseReasonBanner,
            $"Paused: PC was asleep or frozen from {gap.FromLocal:HH:mm} to {gap.ToLocal:HH:mm}. Press Space to resume.",
            clearsOnResume: true));
    }

    private void OnDayRolledOver(DayRollover r)
    {
        Log.Info($"Rollover {r.PreviousDay.DayKey} ({r.PreviousResult}) -> {r.NewDayKey}");
        _window.RemoveBanner(RestoreBanner);
        _window.RemoveBanner(PauseReasonBanner);
        _window.ShowBanner(new Banner("rollover",
            $"New day. {FormatDay(r.PreviousDay.DayKey)} ended as {r.PreviousResult}. Clocks are reset — press Space to start Focus.",
            clearsOnResume: true));
    }

    private void SaveState()
    {
        try
        {
            _store.Save(_engine.Snapshot());
            if (_lastSaveError is not null)
            {
                _lastSaveError = null;
                _window?.RemoveBanner("save-error");
                Log.Info("Saving works again");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (_lastSaveError != ex.Message)
            {
                _lastSaveError = ex.Message;
                Log.Error($"Save failed: {ex.Message}");
                _window?.ShowBanner(new Banner("save-error", $"Could not save state: {ex.Message}", BannerKind.Error, dismissable: false));
            }
        }
    }

    // ───────────────────────────── OS events ─────────────────────────────

    private void OnSuspending()
    {
        bool wasActive = _engine.IsActive;
        _engine.Pause(ModeChangeReason.Suspend);
        Log.Info("System suspending: paused and saved");
        if (wasActive)
        {
            _window.ShowBanner(new Banner(PauseReasonBanner,
                $"Paused: PC went to sleep at {DateTime.Now:HH:mm}. Press Space to resume.", clearsOnResume: true));
        }
    }

    private void OnLocked()
    {
        bool wasActive = _engine.IsActive;
        _engine.Pause(ModeChangeReason.Lock);
        Log.Info("Session locked: paused and saved");
        if (wasActive)
        {
            _pausedByLock = true;
            _window.ShowBanner(new Banner(PauseReasonBanner,
                $"Paused: PC was locked at {DateTime.Now:HH:mm}. Press Space to resume.", clearsOnResume: true));
        }
    }

    private void OnUnlocked()
    {
        Log.Info("Session unlocked");
        if (_settings.ResumeOnUnlock && _pausedByLock) _engine.ResumeLast(ModeChangeReason.Unlock);
        _pausedByLock = false;
    }

    // ───────────────────────────── window, audio, hotkeys ─────────────────────────────

    private void OnWindowClosing(CancelEventArgs e)
    {
        if (_quitting) return;
        if (_tray is null)
        {
            // No tray icon to come back from: closing really quits.
            Quit();
            return;
        }
        e.Cancel = true;
        _window.Hide();
        if (!_settings.TrayHintShown)
        {
            _tray.ShowBalloon("ProCast clock is still running",
                "Your clocks keep running in the tray. Right-click the icon and choose Quit ProCast clock to exit.");
            _settings.TrayHintShown = true;
            SaveSettings();
        }
    }

    private void OnVolumeChanged(double volume)
    {
        _settings.Volume = Math.Clamp(volume, 0, 1);
        if (_settings.Muted && volume > 0) _settings.Muted = false;
        _window.SetAudio(_settings.Volume, _settings.Muted);
        _volumeDebounce.Stop();
        _volumeDebounce.Start();
    }

    private void ApplyVolume()
    {
        _volumeDebounce.Stop();
        _sound?.SetVolume(_settings.Volume, _settings.Muted);
        _sound?.Play(SoundKind.SwitchToFocus); // preview the new level
        SaveSettings();
    }

    private void OnMuteToggled()
    {
        _settings.Muted = !_settings.Muted;
        _sound?.SetVolume(_settings.Volume, _settings.Muted);
        _window.SetAudio(_settings.Volume, _settings.Muted);
        SaveSettings();
    }

    private void RegisterHotkeys()
    {
        if (_hotkeys is null) return;
        var results = _hotkeys.RegisterAll(new Dictionary<HotkeyAction, string>
        {
            [HotkeyAction.Toggle] = _settings.HotkeyToggle,
            [HotkeyAction.Pause] = _settings.HotkeyPause,
            [HotkeyAction.MiniBar] = _settings.HotkeyMiniBar,
        });
        foreach (var r in results)
        {
            string key = $"hotkey-{r.Action}";
            if (r.Success)
            {
                _window.RemoveBanner(key);
                Log.Info($"Hotkey {r.Binding} registered for {r.Action}");
            }
            else
            {
                Log.Warn($"Hotkey {r.Binding} for {r.Action} failed: {r.Error}");
                var action = r.Action;
                _window.ShowBanner(new Banner(key,
                    $"Global shortcut {r.Binding} ({ActionName(r.Action)}) could not be registered: {r.Error}. In-app keys still work.",
                    BannerKind.Warning, dismissable: false, actionText: "Rebind…", action: () => Rebind(action)));
            }
        }
        _window.SetGlobalHint(_settings.HotkeyToggle);
    }

    private void Rebind(HotkeyAction action)
    {
        string current = action switch
        {
            HotkeyAction.Toggle => _settings.HotkeyToggle,
            HotkeyAction.Pause => _settings.HotkeyPause,
            _ => _settings.HotkeyMiniBar,
        };
        var dialog = new HotkeyRebindDialog(_window, ActionName(action), current);
        if (dialog.ShowDialog() != true || dialog.Result is null) return;

        string binding = dialog.Result.ToString();
        switch (action)
        {
            case HotkeyAction.Toggle: _settings.HotkeyToggle = binding; break;
            case HotkeyAction.Pause: _settings.HotkeyPause = binding; break;
            case HotkeyAction.MiniBar: _settings.HotkeyMiniBar = binding; break;
        }
        SaveSettings();
        Log.Info($"Rebound {action} to {binding}");
        RegisterHotkeys();
    }

    private void SaveSettings()
    {
        try
        {
            _settingsStore.Save(_settings);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error($"Settings save failed: {ex.Message}");
        }
    }

    // ───────────────────────────── display ─────────────────────────────

    private void OnTick(object? sender, EventArgs e)
    {
        _engine.Tick();
        _tickCount++;
        // 4 Hz while visible; while hidden or minimised only the tray tooltip updates, at 1 Hz.
        if (_window.IsOnScreen) _window.Render(_engine);
        RenderMiniBar();
        if (_tickCount % 4 == 0) UpdateTray();
    }

    private void RefreshNow()
    {
        if (_window is null) return;
        if (_window.IsOnScreen) _window.Render(_engine);
        RenderMiniBar();
        UpdateTray();
    }

    private void UpdateTray()
    {
        _tray?.Update(_engine.Mode,
            $"ProCast clock — {ModeTitle(_engine.Mode)}\nFocus {FocusText()} · Procrastination {ProcText()}");
    }

    private Brush ModeAccent() => _engine.Mode switch
    {
        EngineMode.FocusActive => Brush("FocusBrush"),
        EngineMode.ProcrastinationActive => _engine.ProcrastinationRemainingMs < 10 * 60_000 ? Brush("CoralBrush") : Brush("ProcBrush"),
        _ => Brush("MutedTextBrush"),
    };

    private void FlashOverlay()
    {
        if (_miniBar is not null) return; // the bar already shows the new state
        ShowToast(new HotkeyToast(ModeTitle(_engine.Mode), ModeAccent(),
            $"Focus {FocusText()}   ·   Procrastination {ProcText()}", null,
            TimeSpan.FromMilliseconds(1200), clickThrough: true));
    }

    private void ShowToast(HotkeyToast toast)
    {
        try { _toast?.Close(); } catch (InvalidOperationException) { }
        _toast = toast;
        toast.Closed += (_, _) =>
        {
            if (ReferenceEquals(_toast, toast)) _toast = null;
        };
        toast.Show(); // ShowActivated=false + WS_EX_NOACTIVATE: never steals focus
    }

    private string FocusText() =>
        _engine.FocusRemainingMs > 0 ? TimeFormat.Countdown(_engine.FocusRemainingMs)
        : _engine.FocusOvertimeMs > 0 ? TimeFormat.CountUp(_engine.FocusOvertimeMs) : "00:00:00";

    private string ProcText() =>
        _engine.ProcrastinationRemainingMs > 0 ? TimeFormat.Countdown(_engine.ProcrastinationRemainingMs)
        : _engine.ProcrastinationDebtMs > 0 ? TimeFormat.CountUp(_engine.ProcrastinationDebtMs) : "00:00:00";

    private static string ModeTitle(EngineMode mode) => mode switch
    {
        EngineMode.FocusActive => "FOCUS",
        EngineMode.ProcrastinationActive => "PROCRASTINATION",
        _ => "PAUSED",
    };

    private static string ActionName(HotkeyAction a) => a switch
    {
        HotkeyAction.Toggle => "switch clocks",
        HotkeyAction.Pause => "pause / resume",
        _ => "mini bar",
    };

    private static string Name(DayOutcome o) => o == DayOutcome.Win ? "WIN" : "LOSS";

    private static string FormatDay(string key) =>
        DayRules.TryParseDayKey(key, out var d) ? d.ToString("ddd d MMM", CultureInfo.CurrentCulture) : key;

    private static Brush Brush(string key) => (Brush)Application.Current.Resources[key];
}
