using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace ProCastClock.Core.Tests;

/// <summary>Guards the "injected clocks only" rule: no Core file except SystemClock may read time directly.</summary>
public class CoreHygieneTests
{
    private static string CoreDir([CallerFilePath] string thisFile = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(thisFile)!, "..", "..", "src", "ProCast clock.Core"));

    [Fact]
    public void Core_never_reads_the_clock_directly()
    {
        string dir = CoreDir();
        Assert.True(Directory.Exists(dir), dir);
        var forbidden = new Regex(@"\b(DateTime(Offset)?\.(Now|UtcNow|Today)|Stopwatch|Environment\.TickCount)", RegexOptions.Compiled);

        var offenders = Directory.EnumerateFiles(dir, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar))
            .Where(f => Path.GetFileName(f) != "IClock.cs") // SystemClock lives here
            .Where(f => forbidden.IsMatch(File.ReadAllText(f)))
            .ToList();

        Assert.Empty(offenders);
    }

    [Fact]
    public void Core_has_no_windows_references()
    {
        string csproj = File.ReadAllText(Path.Combine(CoreDir(), "ProCast clock.Core.csproj"));
        Assert.Contains("<TargetFramework>net8.0</TargetFramework>", csproj);
        Assert.DoesNotContain("UseWPF", csproj);
        Assert.DoesNotContain("UseWindowsForms", csproj);
    }
}
