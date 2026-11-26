using System.Text.Json;
using System.Text.Json.Serialization;
using ProCastClock.Core.Engine;

namespace ProCastClock.Core.Persistence;

public enum StateLoadSource
{
    /// <summary>Loaded from state.json.</summary>
    Primary,

    /// <summary>state.json was missing or unreadable; loaded from state.json.bak.</summary>
    Backup,

    /// <summary>Neither file was usable (or this is the first run).</summary>
    None,
}

public sealed record StateLoadResult(EngineState? State, StateLoadSource Source, string? PrimaryError, string? BackupError)
{
    /// <summary>True when a state file existed but nothing could be recovered.</summary>
    public bool BothFailed => Source == StateLoadSource.None && (PrimaryError is not null || BackupError is not null);
}

/// <summary>Holds the live state of today in state.json with atomic save and .bak fallback.</summary>
public sealed class JsonStateStore
{
    internal static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseUpper, allowIntegerValues: false) },
    };

    public string FilePath { get; }
    public string BackupPath { get; }
    public string TempPath { get; }

    public JsonStateStore(string dataDirectory)
    {
        FilePath = Path.Combine(dataDirectory, "state.json");
        BackupPath = FilePath + ".bak";
        TempPath = FilePath + ".tmp";
    }

    public void Save(EngineState state)
    {
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(state, Options);
        AtomicFile.WriteAllBytes(FilePath, bytes, BackupPath);
    }

    public StateLoadResult Load()
    {
        // A leftover .tmp means a save was interrupted; it may be partial, so it is never trusted.
        TryDelete(TempPath);

        var primary = TryRead(FilePath, out string? primaryError);
        if (primary is not null) return new StateLoadResult(primary, StateLoadSource.Primary, null, null);

        var backup = TryRead(BackupPath, out string? backupError);
        if (backup is not null) return new StateLoadResult(backup, StateLoadSource.Backup, primaryError, null);

        return new StateLoadResult(null, StateLoadSource.None, primaryError, backupError);
    }

    private static EngineState? TryRead(string path, out string? error)
    {
        error = null;
        try
        {
            if (!File.Exists(path)) return null;
            byte[] bytes = File.ReadAllBytes(path);
            var state = JsonSerializer.Deserialize<EngineState>(bytes, Options);
            if (state is null)
            {
                error = $"{Path.GetFileName(path)} is empty";
                return null;
            }
            if (!state.IsValid(out string why))
            {
                error = $"{Path.GetFileName(path)} is invalid: {why}";
                return null;
            }
            return state;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException or NotSupportedException)
        {
            error = $"{Path.GetFileName(path)} could not be read: {ex.Message}";
            return null;
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
