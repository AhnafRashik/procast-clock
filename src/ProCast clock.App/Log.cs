using System;
using System.Globalization;
using System.IO;
using System.Linq;

namespace ProCastClock.App;

/// <summary>Minimal append-only text log in %APPDATA%\ProCast clock\logs\. Never throws.</summary>
public static class Log
{
    private static readonly object Gate = new();
    private static string? _dir;

    public static void Init(string directory)
    {
        _dir = directory;
        try
        {
            Directory.CreateDirectory(directory);
            foreach (var f in new DirectoryInfo(directory).GetFiles("procast-*.log")
                         .Where(f => f.LastWriteTimeUtc < DateTime.UtcNow.AddDays(-14)))
                f.Delete();
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    public static void Info(string message) => Write("INFO", message);
    public static void Warn(string message) => Write("WARN", message);
    public static void Error(string message) => Write("ERROR", message);

    private static void Write(string level, string message)
    {
        if (_dir is null) return;
        var now = DateTimeOffset.Now;
        string line = $"{now.ToString("yyyy-MM-ddTHH:mm:ss.fffzzz", CultureInfo.InvariantCulture)} {level,-5} {message}{Environment.NewLine}";
        string path = Path.Combine(_dir, $"procast-{now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}.log");
        lock (Gate)
        {
            try { File.AppendAllText(path, line); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
