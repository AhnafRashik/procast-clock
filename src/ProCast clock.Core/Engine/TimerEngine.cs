using ProCastClock.Core.Settings;

namespace ProCastClock.Core.Engine;

public enum ModeChangeReason
{
    /// <summary>Space / toggle hotkey / rocker button.</summary>
    User,
    /// <summary>Pause hotkey while paused: resumes the last active mode.</summary>
    Resume,
    /// <summary>Pause hotkey / button while running.</summary>
    Pause,
    /// <summary>Procrastination reached zero and the setting switched to Focus.</summary>
    AutoSwitchAfterExpiry,
    /// <summary>A tick delta exceeded the suspend-gap threshold.</summary>
    SuspendGap,
    /// <summary>OS suspend (sleep/hibernate).</summary>
    Suspend,
    /// <summary>Session lock.</summary>
    Lock,
    /// <summary>Session unlock with the resume-on-unlock setting on.</summary>
    Unlock,
    /// <summary>App exit or Windows session ending.</summary>
    Exit,
    Reset,
    Rollover,
}

public sealed record ModeChange(EngineMode OldMode, EngineMode NewMode, ModeChangeReason Reason);

/// <summary>A countdown reached zero. <paramref name="DecidedOutcome"/> is true when this expiry locked WIN or LOSS.</summary>
public sealed record ClockExpiry(ActiveMode Clock, bool DecidedOutcome);

public sealed record SuspendGap(DateTimeOffset FromLocal, DateTimeOffset ToLocal, long GapMs);

/// <summary>The finished day, captured just before the clocks were reset.</summary>
public sealed record DayRollover(EngineState PreviousDay, string NewDayKey)
{
    /// <summary>"WIN", "LOSS" or "INCOMPLETE".</summary>
    public string PreviousResult => PreviousDay.Outcome switch
    {
        DayOutcome.Win => "WIN",
        DayOutcome.Loss => "LOSS",
        _ => "INCOMPLETE",
    };
}

/// <summary>
/// The productivity chess clock. Platform-neutral and single-threaded: call every method from one thread.
/// Time comes only from the injected <see cref="IClock"/>. Expected to be ticked every <see cref="TickIntervalMs"/>.
/// </summary>
public sealed class TimerEngine
{
    public const long TickIntervalMs = 250;
    public const long AutosaveIntervalMs = 5_000;
    public const long RolloverCheckIntervalMs = 30_000;

    private readonly IClock _clock;
    private readonly AppSettings _settings;
    private EngineState _s;
    private long _lastTickMono;
    private DateTimeOffset _lastTickWall;
    private long _lastSaveMono;
    private long _lastRolloverCheckMono;
    private bool _backwardsJumpWarned;

    public event Action<ModeChange>? ModeChanged;
    public event Action<DayOutcome>? OutcomeDecided;
    /// <summary>Raised every time either countdown reaches zero, whether or not the outcome was already locked.</summary>
    public event Action<ClockExpiry>? ClockExpired;
    public event Action<SuspendGap>? SuspendGapDetected;
    public event Action<DayRollover>? DayRolledOver;
    public event Action<string>? Warning;

    /// <summary>Raised whenever state should be persisted. Handlers should save <see cref="Snapshot"/> synchronously.</summary>
    public event Action? SaveRequested;

    /// <param name="restored">State loaded from disk, or null for a fresh day. Always starts PAUSED.</param>
    public TimerEngine(IClock clock, AppSettings settings, EngineState? restored = null)
    {
        _clock = clock;
        _settings = settings;
        var now = clock.NowLocal;

        _s = restored?.Clone() ?? EngineState.CreateFresh(DayRules.DayKey(now, settings.RolloverHour), settings);

        // Safe resume: never drain a clock during boot or launch.
        if (_s.Mode != EngineMode.Paused)
        {
            _s.LastActiveMode = ToActive(_s.Mode);
            _s.Mode = EngineMode.Paused;
        }
        _s.ContinuousFocusMs = 0; // a restart breaks any continuous run

        _lastTickMono = _lastSaveMono = _lastRolloverCheckMono = clock.MonotonicMs;
        _lastTickWall = now;
    }

    public AppSettings Settings => _settings;
    public EngineMode Mode => _s.Mode;
    public bool IsActive => _s.Mode != EngineMode.Paused;
    public ActiveMode? LastActiveMode => _s.LastActiveMode;
    public string DayKey => _s.DayKey;
    public long FocusRemainingMs => _s.FocusRemainingMs;
    public long ProcrastinationRemainingMs => _s.ProcrastinationRemainingMs;
    public long FocusOvertimeMs => _s.FocusOvertimeMs;
    public long ProcrastinationDebtMs => _s.ProcrastinationDebtMs;
    public int SwitchCount => _s.SwitchCount;
    public long ContinuousFocusMs => _s.ContinuousFocusMs;
    public DayOutcome? Outcome => _s.Outcome;
    public bool WasReset => _s.WasReset;

    /// <summary>A copy of the current state, stamped with the save time.</summary>
    public EngineState Snapshot()
    {
        var copy = _s.Clone();
        copy.SavedAtUtc = _clock.NowLocal.UtcDateTime;
        return copy;
    }

    // ───────────────────────────── ticking ─────────────────────────────

    /// <summary>Charges the time since the previous tick to the active clock, then runs autosave and rollover checks.</summary>
    public void Tick()
    {
        long now = _clock.MonotonicMs;
        var wall = _clock.NowLocal;
        long delta = now - _lastTickMono;
        var previousWall = _lastTickWall;
        _lastTickMono = now;
        _lastTickWall = wall;

        if (IsActive && delta > 0)
        {
            if (delta > _settings.SuspendGapMs)
            {
                // Sleep or freeze: charge nothing for the gap.
                SetMode(EngineMode.Paused, ModeChangeReason.SuspendGap);
                SuspendGapDetected?.Invoke(new SuspendGap(previousWall, wall, delta));
            }
            else
            {
                Charge(delta);
            }
        }

        // Save half a second before the 5 s mark so that, even with jittery ~250 ms ticks (up to 500 ms),
        // unsaved time never exceeds 5 s.
        if (IsActive && now - _lastSaveMono >= AutosaveIntervalMs - 2 * TickIntervalMs) RequestSave();

        if (now - _lastRolloverCheckMono >= RolloverCheckIntervalMs) CheckRolloverCore();
    }

    private void Charge(long delta)
    {
        while (delta > 0 && IsActive)
        {
            if (_s.Mode == EngineMode.FocusActive)
            {
                if (_s.FocusRemainingMs > 0)
                {
                    long d = Math.Min(delta, _s.FocusRemainingMs);
                    _s.FocusRemainingMs -= d;
                    _s.ContinuousFocusMs += d;
                    delta -= d;
                    if (_s.FocusRemainingMs == 0)
                    {
                        bool decides = _s.Outcome is null;
                        if (decides) Decide(DayOutcome.Win);
                        ClockExpired?.Invoke(new ClockExpiry(ActiveMode.Focus, decides));
                    }
                }
                else
                {
                    _s.FocusOvertimeMs += delta;
                    _s.ContinuousFocusMs += delta;
                    delta = 0;
                }
            }
            else
            {
                if (_s.ProcrastinationRemainingMs > 0)
                {
                    long d = Math.Min(delta, _s.ProcrastinationRemainingMs);
                    _s.ProcrastinationRemainingMs -= d;
                    delta -= d;
                    if (_s.ProcrastinationRemainingMs == 0)
                    {
                        bool decides = _s.Outcome is null;
                        if (decides) Decide(DayOutcome.Loss);
                        ClockExpired?.Invoke(new ClockExpiry(ActiveMode.Procrastination, decides));
                        if (_settings.OnProcrastinationExpired == ProcrastinationExpiredAction.SwitchToFocus)
                            SetMode(EngineMode.FocusActive, ModeChangeReason.AutoSwitchAfterExpiry);
                    }
                }
                else
                {
                    _s.ProcrastinationDebtMs += delta;
                    delta = 0;
                }
            }
        }
    }

    private void Decide(DayOutcome outcome)
    {
        if (_s.Outcome is not null) return; // locked once set
        _s.Outcome = outcome;
        OutcomeDecided?.Invoke(outcome);
        RequestSave();
    }

    // ───────────────────────────── commands ─────────────────────────────

    /// <summary>Space: from PAUSED start Focus; otherwise swap Focus ↔ Procrastination.</summary>
    public void Toggle()
    {
        Tick();
        var target = _s.Mode == EngineMode.FocusActive ? EngineMode.ProcrastinationActive : EngineMode.FocusActive;
        SetMode(target, ModeChangeReason.User);
    }

    /// <summary>P / Esc: pause if running, otherwise resume the last active mode (Focus if none).</summary>
    public void TogglePause()
    {
        Tick();
        if (IsActive) SetMode(EngineMode.Paused, ModeChangeReason.Pause);
        else SetMode(LastActiveAsMode(), ModeChangeReason.Resume);
    }

    /// <summary>Pause both clocks (no-op if already paused) and always request a save.</summary>
    public void Pause(ModeChangeReason reason = ModeChangeReason.Pause)
    {
        Tick();
        if (IsActive) SetMode(EngineMode.Paused, reason);
        else RequestSave();
    }

    /// <summary>Resume the last active mode if currently paused.</summary>
    public void ResumeLast(ModeChangeReason reason = ModeChangeReason.Resume)
    {
        Tick();
        if (!IsActive) SetMode(LastActiveAsMode(), reason);
    }

    /// <summary>Reset today's clocks to the configured defaults. Refused once WIN or LOSS is locked.</summary>
    public bool Reset()
    {
        Tick();
        if (_s.Outcome is not null) return false;

        var old = _s.Mode;
        _s = EngineState.CreateFresh(_s.DayKey, _settings);
        _s.WasReset = true;
        if (old != EngineMode.Paused) ModeChanged?.Invoke(new ModeChange(old, EngineMode.Paused, ModeChangeReason.Reset));
        RequestSave();
        return true;
    }

    /// <summary>
    /// Start a fresh session with the durations currently in <see cref="Settings"/> (the user just chose them).
    /// Unlike <see cref="Reset"/>, this is allowed after WIN or LOSS: it is an explicit new session, not a do-over.
    /// </summary>
    public void StartNewSession()
    {
        Tick();
        var old = _s.Mode;
        _s = EngineState.CreateFresh(_s.DayKey, _settings);
        if (old != EngineMode.Paused) ModeChanged?.Invoke(new ModeChange(old, EngineMode.Paused, ModeChangeReason.Reset));
        RequestSave();
    }

    /// <summary>Settle elapsed time, then check whether the logical day has changed.</summary>
    public void CheckRollover()
    {
        Tick();
        CheckRolloverCore();
    }

    private void CheckRolloverCore()
    {
        _lastRolloverCheckMono = _clock.MonotonicMs;
        string key = DayRules.DayKey(_clock.NowLocal, _settings.RolloverHour);
        int cmp = DayRules.Compare(key, _s.DayKey);

        if (cmp > 0)
        {
            var previous = _s.Clone();
            var old = _s.Mode;
            _s = EngineState.CreateFresh(key, _settings);
            _backwardsJumpWarned = false;
            if (old != EngineMode.Paused) ModeChanged?.Invoke(new ModeChange(old, EngineMode.Paused, ModeChangeReason.Rollover));
            DayRolledOver?.Invoke(new DayRollover(previous, key));
            RequestSave();
        }
        else if (cmp < 0)
        {
            if (!_backwardsJumpWarned)
            {
                _backwardsJumpWarned = true;
                Warning?.Invoke($"Wall clock moved back to day {key}, earlier than saved day {_s.DayKey}. Not rolling over.");
            }
        }
        else
        {
            _backwardsJumpWarned = false;
        }
    }

    // ───────────────────────────── helpers ─────────────────────────────

    private void SetMode(EngineMode mode, ModeChangeReason reason)
    {
        var old = _s.Mode;
        if (old == mode) return;

        if (old != EngineMode.Paused && mode != EngineMode.Paused) _s.SwitchCount++;
        if (mode != EngineMode.Paused) _s.LastActiveMode = ToActive(mode);
        _s.ContinuousFocusMs = 0; // any switch or pause breaks a continuous Focus run
        _s.Mode = mode;

        ModeChanged?.Invoke(new ModeChange(old, mode, reason));
        RequestSave();
    }

    private void RequestSave()
    {
        _lastSaveMono = _clock.MonotonicMs;
        SaveRequested?.Invoke();
    }

    private EngineMode LastActiveAsMode() =>
        _s.LastActiveMode == ActiveMode.Procrastination ? EngineMode.ProcrastinationActive : EngineMode.FocusActive;

    private static ActiveMode ToActive(EngineMode mode) =>
        mode == EngineMode.ProcrastinationActive ? ActiveMode.Procrastination : ActiveMode.Focus;
}
