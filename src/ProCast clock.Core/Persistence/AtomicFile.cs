namespace ProCastClock.Core.Persistence;

public static class AtomicFile
{
    /// <summary>
    /// Writes <paramref name="bytes"/> to <c>path + ".tmp"</c>, flushes it to disk, then swaps it into place with
    /// <see cref="File.Replace(string, string, string?)"/> (keeping the previous file as <paramref name="backupPath"/>).
    /// The target is never left half-written.
    /// </summary>
    public static void WriteAllBytes(string path, byte[] bytes, string? backupPath)
    {
        string dir = Path.GetDirectoryName(Path.GetFullPath(path))!;
        Directory.CreateDirectory(dir);
        string tmp = path + ".tmp";

        using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
        {
            fs.Write(bytes, 0, bytes.Length);
            fs.Flush(flushToDisk: true);
        }

        if (!File.Exists(path))
        {
            File.Move(tmp, path, overwrite: true);
            return;
        }

        try
        {
            File.Replace(tmp, path, backupPath, ignoreMetadataErrors: true);
        }
        catch (IOException)
        {
            // File.Replace can fail transiently (e.g. a scanner holding the file). Fall back to copy-then-move,
            // which still never leaves a half-written target.
            if (backupPath is not null) File.Copy(path, backupPath, overwrite: true);
            File.Move(tmp, path, overwrite: true);
        }
    }
}
