using ProCastClock.Core.Engine;
using ProCastClock.Core.Settings;
using static ProCastClock.Core.Tests.TestUtil;

namespace ProCastClock.Core.Tests;

public class TimerEngineTests
{
    private static (TimerEngine engine, FakeClock clock) Create(AppSettings? settings = null, EngineState? restored = null)
    {
        var clock = new FakeClock(Noon);
        return (new TimerEngine(clock, settings ?? Defaults(), restored), clock);
    }

    // ── Test 1: controls ─────────────────────────────────────────────

    [Fact]
    public void Starts_paused_and_space_from_paused_starts_focus()
    {
        var (e, _) = Create();
        Assert.Equal(EngineMode.Paused, e.Mode);
        e.Toggle();
        Assert.Equal(EngineMode.FocusActive, e.Mode);
    }

    [Fact]
    public void Space_toggles_between_focus_and_procrastination()
    {
        var (e, _) = Create();
        e.Toggle();
        e.Toggle();
        Assert.Equal(EngineMode.ProcrastinationActive, e.Mode);
        e.Toggle();
        Assert.Equal(EngineMode.FocusActive, e.Mode);
        Assert.Equal(2, e.SwitchCount);
    }

    [Fact]
    public void Space_from_paused_always_starts_focus_even_if_procrastination_was_last()
    {
        var (e, _) = Create();
        e.Toggle();
        e.Toggle(); // procrastination
        e.TogglePause();
        Assert.Equal(EngineMode.Paused, e.Mode);
        e.Toggle();
        Assert.Equal(EngineMode.FocusActive, e.Mode);
    }

    [Fact]
    public void P_pauses_and_pause_again_resumes_last_active_mode()
    {
        var (e, _) = Create();
        e.Toggle();
        e.Toggle(); // procrastination
        e.TogglePause();
        Assert.Equal(EngineMode.Paused, e.Mode);
        e.TogglePause();
        Assert.Equal(EngineMode.ProcrastinationActive, e.Mode);
    }

    [Fact]
    public void Pause_from_fresh_day_resumes_focus()
    {
        var (e, _) = Create();
        e.TogglePause();
        Assert.Equal(EngineMode.FocusActive, e.Mode);
    }

    [Fact]
    public void Pausing_and_resuming_does_not_count_as_a_switch()
    {
        var (e, _) = Create();
        e.Toggle();
        e.TogglePause();
        e.TogglePause();
        e.TogglePause();
        e.TogglePause();
        Assert.Equal(0, e.SwitchCount);
        e.Toggle();
        Assert.Equal(1, e.SwitchCount);
    }

    // ── Test 2: only the active clock changes ────────────────────────

    [Fact]
    public void Only_the_active_clock_changes()
    {
        var s = Defaults();
        var (e, c) = Create(s);

        e.Toggle(); // focus
        Run(e, c, 60_000);
        Assert.Equal(s.FocusTargetMs - 60_000, e.FocusRemainingMs);
        Assert.Equal(s.ProcrastinationAllowanceMs, e.ProcrastinationRemainingMs);

        e.Toggle(); // procrastination
        long focusFrozen = e.FocusRemainingMs;
        Run(e, c, 30_000);
        Assert.Equal(focusFrozen, e.FocusRemainingMs);
        Assert.Equal(s.ProcrastinationAllowanceMs - 30_000, e.ProcrastinationRemainingMs);

        e.TogglePause();
        long f = e.FocusRemainingMs, p = e.ProcrastinationRemainingMs;
        Run(e, c, 3_600_000);
        Assert.Equal(f, e.FocusRemainingMs);
        Assert.Equal(p, e.ProcrastinationRemainingMs);
    }

    // ── Test 3: exact accounting, no drift ───────────────────────────

    [Fact]
    public void One_hour_of_focus_over_100k_irregular_ticks_is_exact()
    {
        var s = Defaults();
        var (e, c) = Create(s);
        e.Toggle();

        var rng = new Random(12345);
        const int ticks = 100_000;
        const long total = 3_600_000;
        long spent = 0;
        for (int i = 0; i < ticks; i += 2)
        {
            // Irregular deltas 1..71 ms in ± pairs around 36 ms, so 100,000 ticks sum to exactly one hour.
            long r = rng.Next(-35, 36);
            foreach (long d in new[] { 36 + r, 36 - r })
            {
                c.Advance(d);
                e.Tick();
                spent += d;
            }
        }
        Assert.Equal(total, spent);

        Assert.Equal(s.FocusTargetMs - 3_600_000, e.FocusRemainingMs);
        Assert.Equal(s.ProcrastinationAllowanceMs, e.ProcrastinationRemainingMs);
    }

    // ── Test 4: suspend gap ──────────────────────────────────────────

    [Fact]
    public void Gap_above_threshold_charges_nothing_and_pauses()
    {
        var (e, c) = Create();
        e.Toggle();
        Run(e, c, 10_000);
        long before = e.FocusRemainingMs;

        SuspendGap? gap = null;
        e.SuspendGapDetected += g => gap = g;

        c.Advance(8 * 3_600_000); // 8-hour sleep, single tick
        e.Tick();

        Assert.Equal(EngineMode.Paused, e.Mode);
        Assert.Equal(before, e.FocusRemainingMs);
        Assert.NotNull(gap);
        Assert.Equal(8 * 3_600_000, gap!.GapMs);
        Assert.Equal(Noon.AddSeconds(10), gap.FromLocal);

        // The resume hotkey brings back Focus, still uncharged.
        e.TogglePause();
        Assert.Equal(EngineMode.FocusActive, e.Mode);
        Assert.Equal(before, e.FocusRemainingMs);
    }

    [Fact]
    public void Gap_exactly_at_threshold_is_still_charged()
    {
        var s = Defaults();
        var (e, c) = Create(s);
        e.Toggle();
        c.Advance(s.SuspendGapMs);
        e.Tick();
        Assert.Equal(EngineMode.FocusActive, e.Mode);
        Assert.Equal(s.FocusTargetMs - s.SuspendGapMs, e.FocusRemainingMs);
    }

    [Fact]
    public void Gap_while_paused_is_ignored()
    {
        var (e, c) = Create();
        bool fired = false;
        e.SuspendGapDetected += _ => fired = true;
        c.Advance(3_600_000);
        e.Tick();
        Assert.False(fired);
    }

    [Fact]
    public void Wall_clock_changes_do_not_alter_remaining_time()
    {
        var s = Defaults();
        var (e, c) = Create(s);
        e.Toggle();
        Run(e, c, 10_000);
        c.SetWall(c.NowLocal.AddHours(-1)); // DST fall-back / manual change, same day
        Run(e, c, 10_000);
        c.SetWall(c.NowLocal.AddHours(+2).ToOffset(TimeSpan.FromHours(8))); // time-zone change, same day
        Run(e, c, 10_000);
        Assert.Equal(s.FocusTargetMs - 30_000, e.FocusRemainingMs);
        Assert.Equal(EngineMode.FocusActive, e.Mode);
    }

    // ── Test 5: WIN then overtime ────────────────────────────────────

    [Fact]
    public void Focus_reaching_zero_first_wins_once_then_counts_overtime()
    {
        var s = new AppSettings { FocusTargetMs = 120_000, ProcrastinationAllowanceMs = 60_000 };
        var (e, c) = Create(s);
        var outcomes = new List<DayOutcome>();
        e.OutcomeDecided += o => outcomes.Add(o);

        e.Toggle();
        Run(e, c, 120_000 + 15_000);

        Assert.Equal(DayOutcome.Win, e.Outcome);
        Assert.Equal(0, e.FocusRemainingMs);
        Assert.Equal(15_000, e.FocusOvertimeMs);
        Assert.Equal(EngineMode.FocusActive, e.Mode);

        // Procrastination still counts down and can reach zero, but the outcome is locked.
        e.Toggle();
        Run(e, c, 60_000 + 5_000);
        Assert.Equal(DayOutcome.Win, e.Outcome);
        Assert.Equal(0, e.ProcrastinationRemainingMs);
        Assert.Equal(new[] { DayOutcome.Win }, outcomes);
    }

    [Fact]
    public void Win_is_decided_on_the_exact_tick_that_crosses_zero_and_splits_the_delta()
    {
        var s = new AppSettings { FocusTargetMs = 60_000 };
        var (e, c) = Create(s);
        e.Toggle();
        Run(e, c, 59_900);
        c.Advance(250);
        e.Tick();
        Assert.Equal(DayOutcome.Win, e.Outcome);
        Assert.Equal(150, e.FocusOvertimeMs);
    }

    // ── Test 6: LOSS, auto-switch, debt ──────────────────────────────

    [Fact]
    public void Procrastination_reaching_zero_first_loses_and_auto_switches_to_focus()
    {
        var s = new AppSettings { FocusTargetMs = 3_600_000, ProcrastinationAllowanceMs = 60_000 };
        var (e, c) = Create(s);
        var changes = new List<ModeChange>();
        e.ModeChanged += m => changes.Add(m);

        e.Toggle();
        e.Toggle(); // procrastination
        Run(e, c, 60_000 + 10_000);

        Assert.Equal(DayOutcome.Loss, e.Outcome);
        Assert.Equal(EngineMode.FocusActive, e.Mode);
        Assert.Equal(0, e.ProcrastinationRemainingMs);
        Assert.Equal(s.FocusTargetMs - 10_000, e.FocusRemainingMs); // overflow went to Focus, not lost
        Assert.Equal(0, e.ProcrastinationDebtMs);
        Assert.Contains(changes, m => m.Reason == ModeChangeReason.AutoSwitchAfterExpiry);

        // Switching back to procrastination now accrues debt; outcome stays LOSS; focus still counts down.
        e.Toggle();
        Run(e, c, 20_000);
        Assert.Equal(20_000, e.ProcrastinationDebtMs);
        Assert.Equal(DayOutcome.Loss, e.Outcome);
        e.Toggle();
        Run(e, c, 5_000);
        Assert.Equal(s.FocusTargetMs - 15_000, e.FocusRemainingMs);
    }

    [Fact]
    public void Allow_debt_setting_keeps_procrastination_running_into_debt()
    {
        var s = new AppSettings { ProcrastinationAllowanceMs = 60_000, OnProcrastinationExpired = ProcrastinationExpiredAction.AllowDebt };
        var (e, c) = Create(s);
        e.Toggle();
        e.Toggle();
        Run(e, c, 70_000);
        Assert.Equal(DayOutcome.Loss, e.Outcome);
        Assert.Equal(EngineMode.ProcrastinationActive, e.Mode);
        Assert.Equal(10_000, e.ProcrastinationDebtMs);
    }

    [Fact]
    public void Loss_cannot_become_win_when_focus_later_reaches_zero()
    {
        var s = new AppSettings { FocusTargetMs = 120_000, ProcrastinationAllowanceMs = 60_000 };
        var (e, c) = Create(s);
        e.Toggle();
        e.Toggle();
        Run(e, c, 60_000); // LOSS, auto-switch to focus
        Run(e, c, 130_000);
        Assert.Equal(DayOutcome.Loss, e.Outcome);
        Assert.Equal(0, e.FocusRemainingMs);
        Assert.Equal(10_000, e.FocusOvertimeMs);
    }

    // ── Reset and outcome lock ───────────────────────────────────────

    [Fact]
    public void Reset_restores_defaults_flags_day_and_pauses()
    {
        var s = Defaults();
        var (e, c) = Create(s);
        e.Toggle();
        Run(e, c, 60_000);
        e.Toggle();
        Assert.True(e.Reset());
        Assert.Equal(EngineMode.Paused, e.Mode);
        Assert.Equal(s.FocusTargetMs, e.FocusRemainingMs);
        Assert.Equal(s.ProcrastinationAllowanceMs, e.ProcrastinationRemainingMs);
        Assert.Equal(0, e.SwitchCount);
        Assert.True(e.WasReset);
    }

    [Fact]
    public void Reset_is_refused_once_outcome_is_locked()
    {
        var s = new AppSettings { FocusTargetMs = 60_000 };
        var (e, c) = Create(s);
        e.Toggle();
        Run(e, c, 61_000);
        Assert.False(e.Reset());
        Assert.Equal(DayOutcome.Win, e.Outcome);
        Assert.Equal(1_000, e.FocusOvertimeMs);
    }

    // ── Boot always PAUSED ───────────────────────────────────────────

    [Theory]
    [InlineData(EngineMode.FocusActive, ActiveMode.Focus)]
    [InlineData(EngineMode.ProcrastinationActive, ActiveMode.Procrastination)]
    [InlineData(EngineMode.Paused, null)]
    public void Restored_state_always_boots_paused_and_does_not_drain(EngineMode saved, ActiveMode? expectedLast)
    {
        var s = Defaults();
        var state = EngineState.CreateFresh(DayRules.DayKey(Noon, s.RolloverHour), s);
        state.Mode = saved;
        state.FocusRemainingMs = 1_000_000;

        var clock = new FakeClock(Noon);
        var e = new TimerEngine(clock, s, state);
        Assert.Equal(EngineMode.Paused, e.Mode);
        Assert.Equal(expectedLast, e.LastActiveMode);

        Run(e, clock, 60_000);
        Assert.Equal(1_000_000, e.FocusRemainingMs);
    }

    [Fact]
    public void Continuous_focus_is_broken_by_switch_and_pause()
    {
        var (e, c) = Create();
        e.Toggle();
        Run(e, c, 30_000);
        Assert.Equal(30_000, e.ContinuousFocusMs);
        e.TogglePause();
        Assert.Equal(0, e.ContinuousFocusMs);
        e.TogglePause();
        Run(e, c, 10_000);
        e.Toggle();
        Assert.Equal(0, e.ContinuousFocusMs);
    }

    [Fact]
    public void Save_is_requested_on_mode_change_and_at_most_every_5_seconds_while_running()
    {
        var (e, c) = Create();
        var saveTimes = new List<long>();
        e.SaveRequested += () => saveTimes.Add(c.MonotonicMs);

        e.Toggle();
        Assert.Single(saveTimes);

        Run(e, c, 60_000);
        for (int i = 1; i < saveTimes.Count; i++)
            Assert.InRange(saveTimes[i] - saveTimes[i - 1], 1, TimerEngine.AutosaveIntervalMs);
        Assert.True(saveTimes.Count >= 12);
    }

    // ── Custom durations, new session, expiry alarm ─────────────────

    [Fact]
    public void Clock_expired_fires_for_both_clocks_even_after_outcome_is_locked()
    {
        var s = new AppSettings { FocusTargetMs = 5_000, ProcrastinationAllowanceMs = 3_000 };
        var (e, c) = Create(s);
        var expiries = new List<ClockExpiry>();
        e.ClockExpired += x => expiries.Add(x);

        e.Toggle();
        Run(e, c, 6_000);
        e.Toggle();
        Run(e, c, 4_000);

        Assert.Equal(new[]
        {
            new ClockExpiry(ActiveMode.Focus, true),
            new ClockExpiry(ActiveMode.Procrastination, false),
        }, expiries);
    }

    [Fact]
    public void Start_new_session_uses_current_settings_and_clears_locked_outcome()
    {
        var s = new AppSettings { FocusTargetMs = 2_000, ProcrastinationAllowanceMs = 60_000 };
        var (e, c) = Create(s);
        e.Toggle();
        Run(e, c, 3_000);
        Assert.Equal(DayOutcome.Win, e.Outcome);
        Assert.False(e.Reset()); // reset stays refused

        s.FocusTargetMs = 3_600_000;
        s.ProcrastinationAllowanceMs = 10_000;
        e.StartNewSession();

        Assert.Null(e.Outcome);
        Assert.Equal(EngineMode.Paused, e.Mode);
        Assert.Equal(3_600_000, e.FocusRemainingMs);
        Assert.Equal(10_000, e.ProcrastinationRemainingMs);
        Assert.Equal(0, e.FocusOvertimeMs);
        Assert.Equal(0, e.SwitchCount);
    }

    [Fact]
    public void Normalize_allows_seconds_long_durations()
    {
        var s = new AppSettings { FocusTargetMs = 5_000, ProcrastinationAllowanceMs = 0 }.Normalize();
        Assert.Equal(5_000, s.FocusTargetMs);
        Assert.Equal(1_000, s.ProcrastinationAllowanceMs);
    }

    [Fact]
    public void Normalize_repairs_mini_bar_settings()
    {
        var s = new AppSettings { HotkeyMiniBar = " ", MiniBarLeft = double.NaN, MiniBarTop = 120 }.Normalize();
        Assert.Equal("Ctrl+Alt+F", s.HotkeyMiniBar);
        Assert.Null(s.MiniBarLeft);
        Assert.Equal(120, s.MiniBarTop);
    }
}
