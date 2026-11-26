using ProCastClock.Core.Engine;
using ProCastClock.Core.Settings;
using static ProCastClock.Core.Tests.TestUtil;

namespace ProCastClock.Core.Tests;

/// <summary>Test 7. Phase 1 rollover only resets the clocks (archiving arrives in Phase 2).</summary>
public class RolloverTests
{
    private static readonly TimeSpan Offset = TimeSpan.FromHours(6);

    private static DateTimeOffset At(int day, int hour, int minute) => new(2026, 11, day, hour, minute, 0, Offset);

    [Theory]
    [InlineData(26, 3, 59, "2026-11-25")]
    [InlineData(26, 4, 0, "2026-11-26")]
    [InlineData(26, 4, 1, "2026-11-26")]
    [InlineData(26, 23, 59, "2026-11-26")]
    [InlineData(27, 0, 30, "2026-11-26")]
    public void Day_key_uses_rollover_hour(int day, int hour, int minute, string expected)
    {
        Assert.Equal(expected, DayRules.DayKey(At(day, hour, minute), 4));
    }

    [Fact]
    public void Running_across_0359_does_not_roll_but_0401_does()
    {
        var s = Defaults();
        var clock = new FakeClock(At(26, 3, 50));
        var e = new TimerEngine(clock, s);
        Assert.Equal("2026-11-25", e.DayKey);

        DayRollover? rolled = null;
        e.DayRolledOver += r => rolled = r;

        e.Toggle();
        Run(e, clock, 9 * 60_000); // 03:59
        e.CheckRollover();
        Assert.Null(rolled);
        Assert.Equal(EngineMode.FocusActive, e.Mode);

        Run(e, clock, 2 * 60_000); // 04:01 (periodic 30 s check fires inside Tick)
        Assert.NotNull(rolled);
        Assert.Equal("2026-11-26", e.DayKey);
        Assert.Equal("2026-11-25", rolled!.PreviousDay.DayKey);
        Assert.Equal("INCOMPLETE", rolled.PreviousResult);
        Assert.Equal(EngineMode.Paused, e.Mode);
        Assert.Equal(s.FocusTargetMs, e.FocusRemainingMs);
        Assert.Equal(s.ProcrastinationAllowanceMs, e.ProcrastinationRemainingMs);
        Assert.Equal(0, e.SwitchCount);
        Assert.Null(e.Outcome);
    }

    [Fact]
    public void App_closed_across_rollover_resets_on_next_launch()
    {
        var s = Defaults();
        var saved = EngineState.CreateFresh("2026-11-25", s);
        saved.FocusRemainingMs = 100_000;
        saved.Outcome = DayOutcome.Loss;
        saved.SwitchCount = 7;
        saved.Mode = EngineMode.FocusActive;

        var clock = new FakeClock(At(26, 9, 0));
        var e = new TimerEngine(clock, s, saved);
        DayRollover? rolled = null;
        e.DayRolledOver += r => rolled = r;
        e.CheckRollover();

        Assert.NotNull(rolled);
        Assert.Equal("LOSS", rolled!.PreviousResult);
        Assert.Equal("2026-11-26", e.DayKey);
        Assert.Equal(s.FocusTargetMs, e.FocusRemainingMs);
        Assert.Equal(0, e.SwitchCount);
        Assert.Null(e.Outcome);
        Assert.Equal(EngineMode.Paused, e.Mode);
    }

    [Fact]
    public void Launch_on_same_day_after_0400_keeps_state()
    {
        var s = Defaults();
        var saved = EngineState.CreateFresh("2026-11-26", s);
        saved.FocusRemainingMs = 100_000;
        var clock = new FakeClock(At(27, 3, 30)); // still logical 2026-11-26
        var e = new TimerEngine(clock, s, saved);
        e.CheckRollover();
        Assert.Equal("2026-11-26", e.DayKey);
        Assert.Equal(100_000, e.FocusRemainingMs);
    }

    [Fact]
    public void Backwards_clock_jump_to_earlier_day_does_not_reset_and_warns_once()
    {
        var s = Defaults();
        var clock = new FakeClock(At(26, 12, 0));
        var e = new TimerEngine(clock, s);
        var warnings = new List<string>();
        e.Warning += w => warnings.Add(w);
        bool rolled = false;
        e.DayRolledOver += _ => rolled = true;

        e.Toggle();
        Run(e, clock, 60_000);
        long remaining = e.FocusRemainingMs;

        clock.SetWall(At(25, 12, 0)); // user sets the clock back a day
        e.CheckRollover();
        Run(e, clock, 120_000);

        Assert.False(rolled);
        Assert.Equal("2026-11-26", e.DayKey);
        Assert.Equal(EngineMode.FocusActive, e.Mode);
        Assert.Equal(remaining - 120_000, e.FocusRemainingMs);
        Assert.Single(warnings);
    }

    [Fact]
    public void Custom_rollover_hour_is_respected()
    {
        var s = new AppSettings { RolloverHour = 0 };
        Assert.Equal("2026-11-26", DayRules.DayKey(At(26, 0, 1), s.RolloverHour));
        Assert.Equal("2026-11-25", DayRules.DayKey(At(25, 23, 59), s.RolloverHour));
    }
}
