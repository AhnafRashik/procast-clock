using ProCastClock.Core.Settings;

namespace ProCastClock.Core.Engine;

public enum EngineMode
{
    Paused,
    FocusActive,
    ProcrastinationActive,
}

public enum ActiveMode
{
    Focus,
    Procrastination,
}

public enum DayOutcome
{
    Win,
    Loss,
}

/// <summary>
/// The live state of today. Serialised as state.json (see JsonStateStore). All durations are integer milliseconds.
/// </summary>
public sealed class EngineState
{
    public const int CurrentSchemaVersion = 1;

    public int SchemaVersion { get; set; } = CurrentSchemaVersion;
    public string DayKey { get; set; } = "";
    public EngineMode Mode { get; set; } = EngineMode.Paused;
    public ActiveMode? LastActiveMode { get; set; }
    public long FocusRemainingMs { get; set; }
    public long ProcrastinationRemainingMs { get; set; }
    public long FocusOvertimeMs { get; set; }
    public long ProcrastinationDebtMs { get; set; }
    public int SwitchCount { get; set; }
    public long ContinuousFocusMs { get; set; }
    public DayOutcome? Outcome { get; set; }
    public bool WasReset { get; set; }
    public DateTime SavedAtUtc { get; set; }

    public EngineState Clone() => (EngineState)MemberwiseClone();

    public static EngineState CreateFresh(string dayKey, AppSettings settings) => new()
    {
        DayKey = dayKey,
        Mode = EngineMode.Paused,
        FocusRemainingMs = settings.FocusTargetMs,
        ProcrastinationRemainingMs = settings.ProcrastinationAllowanceMs,
    };

    /// <summary>True if anything happened today beyond a fresh default day.</summary>
    public bool HasProgress(AppSettings settings) =>
        SwitchCount > 0
        || FocusOvertimeMs > 0
        || ProcrastinationDebtMs > 0
        || Outcome is not null
        || WasReset
        || LastActiveMode is not null
        || FocusRemainingMs != settings.FocusTargetMs
        || ProcrastinationRemainingMs != settings.ProcrastinationAllowanceMs;

    /// <summary>Structural validation used when loading from disk.</summary>
    public bool IsValid(out string error)
    {
        if (SchemaVersion < 1 || SchemaVersion > CurrentSchemaVersion)
        {
            error = $"unsupported schema_version {SchemaVersion}";
            return false;
        }
        if (!DayRules.TryParseDayKey(DayKey, out _))
        {
            error = $"invalid day_key '{DayKey}'";
            return false;
        }
        if (FocusRemainingMs < 0 || ProcrastinationRemainingMs < 0 || FocusOvertimeMs < 0
            || ProcrastinationDebtMs < 0 || ContinuousFocusMs < 0 || SwitchCount < 0)
        {
            error = "negative duration or counter";
            return false;
        }
        if (!Enum.IsDefined(Mode))
        {
            error = "invalid mode";
            return false;
        }
        error = "";
        return true;
    }
}
