using System.Globalization;

namespace ProCastClock.Core.Engine;

/// <summary>Day-key and formatting rules. Pure functions; no clock access.</summary>
public static class DayRules
{
    public const string DayKeyFormat = "yyyy-MM-dd";

    /// <summary>The logical day: the local date of <c>now - rolloverHour</c>.</summary>
    public static DateOnly DayOf(DateTimeOffset local, int rolloverHour) =>
        DateOnly.FromDateTime(local.DateTime.AddHours(-rolloverHour));

    public static string DayKey(DateTimeOffset local, int rolloverHour) =>
        DayOf(local, rolloverHour).ToString(DayKeyFormat, CultureInfo.InvariantCulture);

    public static bool TryParseDayKey(string? key, out DateOnly day) =>
        DateOnly.TryParseExact(key, DayKeyFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out day);

    /// <summary>Ordinal comparison of two ISO day keys (ISO dates sort lexically).</summary>
    public static int Compare(string a, string b) => string.CompareOrdinal(a, b);
}

public static class TimeFormat
{
    /// <summary>Countdown display: rounds up to whole seconds so 00:00:00 means truly zero.</summary>
    public static string Countdown(long ms)
    {
        if (ms < 0) ms = 0;
        long totalSeconds = (ms + 999) / 1000;
        return Hms(totalSeconds);
    }

    /// <summary>Count-up display (overtime, debt): floors to whole seconds, prefixed with '+'.</summary>
    public static string CountUp(long ms)
    {
        if (ms < 0) ms = 0;
        return "+" + Hms(ms / 1000);
    }

    private static string Hms(long totalSeconds)
    {
        long h = totalSeconds / 3600;
        long m = totalSeconds / 60 % 60;
        long s = totalSeconds % 60;
        return string.Create(CultureInfo.InvariantCulture, $"{h:00}:{m:00}:{s:00}");
    }
}
