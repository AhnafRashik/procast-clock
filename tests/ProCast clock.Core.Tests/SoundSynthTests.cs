using System.Buffers.Binary;
using System.Text;
using ProCastClock.Core.Audio;

namespace ProCastClock.Core.Tests;

/// <summary>Test 10.</summary>
public class SoundSynthTests
{
    public static TheoryData<SoundKind, double, double> Durations => new()
    {
        { SoundKind.SwitchToFocus, 0.05, 0.25 },
        { SoundKind.SwitchToProcrastination, 0.05, 0.25 },
        { SoundKind.Pause, 0.08, 0.25 },          // two taps ~60 ms apart
        { SoundKind.Victory, 1.2, 2.0 },          // three notes + ~1.2 s decay
        { SoundKind.TimeOut, 0.8, 1.2 },          // two 0.4 s bursts
        { SoundKind.WatchdogWarning, 0.12, 0.2 }, // ~150 ms
        { SoundKind.Alarm, 2.5, 4.0 },            // 3 groups of 4 beeps
    };

    [Theory]
    [MemberData(nameof(Durations))]
    public void Wav_header_is_valid_and_duration_within_spec(SoundKind kind, double minSeconds, double maxSeconds)
    {
        byte[] wav = SoundSynth.RenderWav(kind, 1.0);
        var span = wav.AsSpan();

        Assert.Equal("RIFF", Encoding.ASCII.GetString(wav, 0, 4));
        Assert.Equal(wav.Length - 8, BinaryPrimitives.ReadInt32LittleEndian(span[4..]));
        Assert.Equal("WAVE", Encoding.ASCII.GetString(wav, 8, 4));
        Assert.Equal("fmt ", Encoding.ASCII.GetString(wav, 12, 4));
        Assert.Equal(16, BinaryPrimitives.ReadInt32LittleEndian(span[16..]));
        Assert.Equal(1, BinaryPrimitives.ReadInt16LittleEndian(span[20..]));       // PCM
        Assert.Equal(1, BinaryPrimitives.ReadInt16LittleEndian(span[22..]));       // mono
        Assert.Equal(44_100, BinaryPrimitives.ReadInt32LittleEndian(span[24..]));
        Assert.Equal(88_200, BinaryPrimitives.ReadInt32LittleEndian(span[28..]));
        Assert.Equal(2, BinaryPrimitives.ReadInt16LittleEndian(span[32..]));
        Assert.Equal(16, BinaryPrimitives.ReadInt16LittleEndian(span[34..]));
        Assert.Equal("data", Encoding.ASCII.GetString(wav, 36, 4));
        int dataBytes = BinaryPrimitives.ReadInt32LittleEndian(span[40..]);
        Assert.Equal(wav.Length - 44, dataBytes);

        double seconds = dataBytes / 2.0 / 44_100;
        Assert.InRange(seconds, minSeconds, maxSeconds);
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(0.1)]
    [InlineData(0.37)]
    [InlineData(0.7)]
    [InlineData(1.0)]
    public void Peak_never_exceeds_volume(double volume)
    {
        foreach (SoundKind kind in Enum.GetValues<SoundKind>())
        {
            short[] pcm = SoundSynth.Render(kind, volume);
            int peak = pcm.Max(s => Math.Abs((int)s));
            Assert.True(peak <= volume * short.MaxValue, $"{kind} at {volume}: peak {peak}");
            if (volume > 0) Assert.True(peak > 0, $"{kind} at {volume} is silent");
        }
    }

    [Fact]
    public void Out_of_range_volume_is_clamped()
    {
        Assert.All(SoundSynth.Render(SoundKind.Victory, -1), s => Assert.Equal(0, s));
        int peak = SoundSynth.Render(SoundKind.Victory, 5).Max(s => Math.Abs((int)s));
        Assert.True(peak <= short.MaxValue);
    }

    [Fact]
    public void Pause_taps_are_quieter_than_switch_clicks()
    {
        int pause = SoundSynth.Render(SoundKind.Pause, 1).Max(s => Math.Abs((int)s));
        int click = SoundSynth.Render(SoundKind.SwitchToFocus, 1).Max(s => Math.Abs((int)s));
        Assert.True(pause < click);
    }

    [Fact]
    public void Output_is_deterministic()
    {
        Assert.Equal(SoundSynth.RenderWav(SoundKind.SwitchToProcrastination, 0.5), SoundSynth.RenderWav(SoundKind.SwitchToProcrastination, 0.5));
    }
}
