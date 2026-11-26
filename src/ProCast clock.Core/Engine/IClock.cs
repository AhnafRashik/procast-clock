using System.Diagnostics;

namespace ProCastClock.Core.Engine;

/// <summary>
/// The only source of time for Core. <see cref="MonotonicMs"/> drives all countdown math;
/// <see cref="NowLocal"/> is used only for the day key, rollover and timestamps.
/// </summary>
public interface IClock
{
    /// <summary>Monotonic milliseconds. Never goes backwards; unaffected by wall-clock changes.</summary>
    long MonotonicMs { get; }

    /// <summary>Local wall-clock time (with offset). May jump with time, zone or DST changes.</summary>
    DateTimeOffset NowLocal { get; }
}

/// <summary>Production clock. This is the only Core type allowed to touch Stopwatch or DateTimeOffset.Now.</summary>
public sealed class SystemClock : IClock
{
    private readonly Stopwatch _stopwatch = Stopwatch.StartNew();

    public long MonotonicMs => _stopwatch.ElapsedMilliseconds;

    public DateTimeOffset NowLocal => DateTimeOffset.Now;
}
