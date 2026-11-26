using System.Text.Json;
using System.Text.Json.Serialization;
using ProCastClock.Core.Persistence;

namespace ProCastClock.Core.Settings;

public enum ProcrastinationExpiredAction
{
    SwitchToFocus,
    AllowDebt,
}

/// <summary>User settings, stored as settings.json in the data folder.</summary>
public sealed class AppSettings
{
    public const long Hour = 3_600_000;
    public const long Minute = 60_000;
    public const long Second = 1_000;
    public const long MaxDurationMs = 99 * Hour + 59 * Minute + 59 * Second;

    public long FocusTargetMs { get; set; } = 5 * Hour;
    public long ProcrastinationAllowanceMs { get; set; } = 2 * Hour + 30 * Minute;
    public int RolloverHour { get; set; } = 4;

    /// <summary>A single tick delta above this is treated as sleep/freeze: charged nothing, engine pauses.</summary>
    public long SuspendGapMs { get; set; } = 3_000;

    public ProcrastinationExpiredAction OnProcrastinationExpired { get; set; } = ProcrastinationExpiredAction.SwitchToFocus;

    /// <summary>Off by default: unlock never auto-starts a clock unless this is true.</summary>
    public bool ResumeOnUnlock { get; set; }

    /// <summary>0.0 – 1.0, applied by scaling samples when sound buffers are built.</summary>
    public double Volume { get; set; } = 0.7;
    public bool Muted { get; set; }

    public string HotkeyToggle { get; set; } = "Ctrl+Alt+Space";
    public string HotkeyPause { get; set; } = "Ctrl+Alt+P";
    public string HotkeyMiniBar { get; set; } = "Ctrl+Alt+F";

    /// <summary>True while the floating always-on-top mini bar replaces the main window (restored on launch).</summary>
    public bool MiniBarOn { get; set; }
    /// <summary>Last mini bar position in device-independent pixels; null = default (top centre of the work area).</summary>
    public double? MiniBarLeft { get; set; }
    public double? MiniBarTop { get; set; }

    /// <summary>Whether the one-time "still running in the tray" balloon has been shown.</summary>
    public bool TrayHintShown { get; set; }

    /// <summary>Clamp every value into a sane range so a hand-edited file cannot break the engine.</summary>
    public AppSettings Normalize()
    {
        FocusTargetMs = Math.Clamp(FocusTargetMs, Second, MaxDurationMs);
        ProcrastinationAllowanceMs = Math.Clamp(ProcrastinationAllowanceMs, Second, MaxDurationMs);
        RolloverHour = Math.Clamp(RolloverHour, 0, 23);
        SuspendGapMs = Math.Clamp(SuspendGapMs, 1_000, 60_000);
        if (!Enum.IsDefined(OnProcrastinationExpired)) OnProcrastinationExpired = ProcrastinationExpiredAction.SwitchToFocus;
        Volume = double.IsFinite(Volume) ? Math.Clamp(Volume, 0.0, 1.0) : 0.7;
        if (string.IsNullOrWhiteSpace(HotkeyToggle)) HotkeyToggle = "Ctrl+Alt+Space";
        if (string.IsNullOrWhiteSpace(HotkeyPause)) HotkeyPause = "Ctrl+Alt+P";
        if (string.IsNullOrWhiteSpace(HotkeyMiniBar)) HotkeyMiniBar = "Ctrl+Alt+F";
        if (MiniBarLeft is { } l && !double.IsFinite(l)) MiniBarLeft = null;
        if (MiniBarTop is { } t && !double.IsFinite(t)) MiniBarTop = null;
        return this;
    }
}

public sealed class AppSettingsStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower, allowIntegerValues: false) },
    };

    public string FilePath { get; }

    public AppSettingsStore(string dataDirectory)
    {
        FilePath = Path.Combine(dataDirectory, "settings.json");
    }

    /// <summary>Loads settings; on a missing or unreadable file returns defaults and an error description.</summary>
    public AppSettings Load(out string? error)
    {
        error = null;
        try
        {
            if (!File.Exists(FilePath)) return new AppSettings();
            var bytes = File.ReadAllBytes(FilePath);
            var s = JsonSerializer.Deserialize<AppSettings>(bytes, Options);
            if (s is null)
            {
                error = "settings.json was empty";
                return new AppSettings();
            }
            return s.Normalize();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException or NotSupportedException)
        {
            error = $"settings.json could not be read ({ex.Message}); using defaults";
            return new AppSettings();
        }
    }

    public void Save(AppSettings settings)
    {
        AtomicFile.WriteAllBytes(FilePath, JsonSerializer.SerializeToUtf8Bytes(settings, Options), backupPath: null);
    }
}
