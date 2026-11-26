using ProCastClock.Core.Engine;
using ProCastClock.Core.Settings;

namespace ProCastClock.Core.Tests;

/// <summary>Deterministic clock. Monotonic and wall time advance together unless the wall clock is set explicitly.</summary>
public sealed class FakeClock : IClock
{
    public FakeClock(DateTimeOffset start, long monotonicStart = 1_000_000)
    {
        NowLocal = start;
        MonotonicMs = monotonicStart;
    }

    public long MonotonicMs { get; private set; }
    public DateTimeOffset NowLocal { get; private set; }

    public void Advance(long ms)
    {
        MonotonicMs += ms;
        NowLocal = NowLocal.AddMilliseconds(ms);
    }

    /// <summary>Simulates the user changing the system clock / time zone: wall time jumps, monotonic does not.</summary>
    public void SetWall(DateTimeOffset wall) => NowLocal = wall;
}

internal static class TestUtil
{
    public static readonly DateTimeOffset Noon = new(2026, 11, 26, 12, 0, 0, TimeSpan.FromHours(6));

    public static AppSettings Defaults() => new();

    /// <summary>Advance in <paramref name="step"/> chunks, ticking after each, for <paramref name="totalMs"/>.</summary>
    public static void Run(TimerEngine engine, FakeClock clock, long totalMs, long step = TimerEngine.TickIntervalMs)
    {
        long left = totalMs;
        while (left > 0)
        {
            long d = Math.Min(step, left);
            clock.Advance(d);
            engine.Tick();
            left -= d;
        }
    }

    public static string NewTempDir()
    {
        string dir = Path.Combine(Path.GetTempPath(), "procast-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }
}
