using System.Buffers.Binary;

namespace ProCastClock.Core.Audio;

public enum SoundKind
{
    SwitchToFocus,
    SwitchToProcrastination,
    Pause,
    Victory,
    TimeOut,
    WatchdogWarning,
    Alarm,
}

/// <summary>
/// Generates every app sound in code as 16-bit mono 44.1 kHz PCM. No assets, no audio library.
/// Volume is applied by scaling samples, so the peak never exceeds <c>volume × 32767</c>.
/// </summary>
public static class SoundSynth
{
    public const int SampleRate = 44_100;
    public const short BitsPerSample = 16;
    public const short Channels = 1;
    public const int WavHeaderBytes = 44;

    public static string FileName(SoundKind kind) => kind switch
    {
        SoundKind.SwitchToFocus => "switch_focus.wav",
        SoundKind.SwitchToProcrastination => "switch_procrastination.wav",
        SoundKind.Pause => "pause.wav",
        SoundKind.Victory => "victory.wav",
        SoundKind.TimeOut => "time_out.wav",
        SoundKind.WatchdogWarning => "watchdog_warning.wav",
        SoundKind.Alarm => "alarm.wav",
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    /// <summary>Renders a complete RIFF/WAVE file.</summary>
    public static byte[] RenderWav(SoundKind kind, double volume) => ToWav(Render(kind, volume));

    /// <summary>Renders PCM samples. <paramref name="volume"/> is clamped to 0–1.</summary>
    public static short[] Render(SoundKind kind, double volume)
    {
        double[] raw = kind switch
        {
            SoundKind.SwitchToFocus => FocusClick(),
            SoundKind.SwitchToProcrastination => ProcrastinationClick(),
            SoundKind.Pause => PauseTaps(),
            SoundKind.Victory => VictoryChime(),
            SoundKind.TimeOut => Buzzer(),
            SoundKind.WatchdogWarning => SoftNote(),
            SoundKind.Alarm => AlarmBeeps(),
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };

        // Guard against clipping: scale down (never up) so |raw| ≤ 1. Designed levels are otherwise preserved,
        // which keeps e.g. the pause taps quieter than the switch clicks.
        double peak = 0;
        foreach (double v in raw) peak = Math.Max(peak, Math.Abs(v));
        double guard = peak > 1.0 ? 1.0 / peak : 1.0;

        double gain = (double.IsFinite(volume) ? Math.Clamp(volume, 0.0, 1.0) : 0.0) * short.MaxValue * guard;
        var pcm = new short[raw.Length];
        for (int i = 0; i < raw.Length; i++)
        {
            double s = Math.Round(raw[i] * gain);
            pcm[i] = (short)Math.Clamp(s, -short.MaxValue, short.MaxValue);
        }
        return pcm;
    }

    public static byte[] ToWav(short[] samples)
    {
        int dataBytes = samples.Length * 2;
        var wav = new byte[WavHeaderBytes + dataBytes];
        var span = wav.AsSpan();
        "RIFF"u8.CopyTo(span);
        BinaryPrimitives.WriteInt32LittleEndian(span[4..], 36 + dataBytes);
        "WAVE"u8.CopyTo(span[8..]);
        "fmt "u8.CopyTo(span[12..]);
        BinaryPrimitives.WriteInt32LittleEndian(span[16..], 16);                 // fmt chunk size
        BinaryPrimitives.WriteInt16LittleEndian(span[20..], 1);                  // PCM
        BinaryPrimitives.WriteInt16LittleEndian(span[22..], Channels);
        BinaryPrimitives.WriteInt32LittleEndian(span[24..], SampleRate);
        BinaryPrimitives.WriteInt32LittleEndian(span[28..], SampleRate * Channels * BitsPerSample / 8); // byte rate
        BinaryPrimitives.WriteInt16LittleEndian(span[32..], (short)(Channels * BitsPerSample / 8));     // block align
        BinaryPrimitives.WriteInt16LittleEndian(span[34..], BitsPerSample);
        "data"u8.CopyTo(span[36..]);
        BinaryPrimitives.WriteInt32LittleEndian(span[40..], dataBytes);
        for (int i = 0; i < samples.Length; i++)
            BinaryPrimitives.WriteInt16LittleEndian(span[(WavHeaderBytes + i * 2)..], samples[i]);
        return wav;
    }

    // ───────────────────────────── designs ─────────────────────────────

    private static double[] Buffer(double seconds) => new double[(int)Math.Round(seconds * SampleRate)];

    private static double T(int i) => (double)i / SampleRate;

    /// <summary>Switch to Focus: ~180 Hz thump with a slight downward pitch bend plus a 10 ms noise burst.</summary>
    private static double[] FocusClick()
    {
        var b = Buffer(0.14);
        var rng = new Random(180);
        double phase = 0;
        for (int i = 0; i < b.Length; i++)
        {
            double t = T(i);
            double freq = 180 - 50 * (1 - Math.Exp(-t / 0.03));
            phase += 2 * Math.PI * freq / SampleRate;
            double thump = Math.Sin(phase) * Math.Exp(-t / 0.028) * 0.85;
            double noise = t < 0.010 ? (rng.NextDouble() * 2 - 1) * Math.Exp(-t / 0.0025) * 0.35 : 0;
            b[i] = thump + noise;
        }
        return Fade(b, 0.002, 0.01);
    }

    /// <summary>Switch to Procrastination: ~420 Hz click plus a brighter (high-passed) noise burst.</summary>
    private static double[] ProcrastinationClick()
    {
        var b = Buffer(0.11);
        var rng = new Random(420);
        double prev = 0;
        for (int i = 0; i < b.Length; i++)
        {
            double t = T(i);
            double tone = Math.Sin(2 * Math.PI * 420 * t) * Math.Exp(-t / 0.018) * 0.7;
            double n = rng.NextDouble() * 2 - 1;
            double bright = n - prev; // first-difference high-pass
            prev = n;
            double noise = t < 0.010 ? bright * Math.Exp(-t / 0.003) * 0.25 : 0;
            b[i] = tone + noise;
        }
        return Fade(b, 0.001, 0.01);
    }

    /// <summary>Pause: two soft taps ~60 ms apart at lower amplitude.</summary>
    private static double[] PauseTaps()
    {
        var b = Buffer(0.15);
        var rng = new Random(60);
        foreach (double start in new[] { 0.0, 0.060 })
        {
            int s0 = (int)(start * SampleRate);
            for (int i = s0; i < b.Length; i++)
            {
                double t = T(i - s0);
                double tap = Math.Sin(2 * Math.PI * 300 * t) * Math.Exp(-t / 0.012) * 0.35;
                double noise = t < 0.004 ? (rng.NextDouble() * 2 - 1) * Math.Exp(-t / 0.001) * 0.1 : 0;
                b[i] += tap + noise;
            }
        }
        return Fade(b, 0.001, 0.015);
    }

    /// <summary>Victory: rising C5–E5–G5 chime with ~1.2 s decay.</summary>
    private static double[] VictoryChime()
    {
        double[] freqs = [523.25, 659.25, 783.99];
        const double step = 0.13;
        const double tail = 1.2;
        var b = Buffer(step * (freqs.Length - 1) + tail);
        for (int n = 0; n < freqs.Length; n++)
        {
            int s0 = (int)(n * step * SampleRate);
            for (int i = s0; i < b.Length; i++)
            {
                double t = T(i - s0);
                double attack = Math.Min(1.0, t / 0.006);
                double env = attack * Math.Exp(-t / 0.3);
                double f = freqs[n];
                double v = Math.Sin(2 * Math.PI * f * t) + 0.3 * Math.Sin(2 * Math.PI * 2 * f * t) + 0.08 * Math.Sin(2 * Math.PI * 3 * f * t);
                b[i] += v * env * 0.32;
            }
        }
        return Fade(b, 0.0, 0.05);
    }

    /// <summary>Time out: two low ~120 Hz buzzer bursts, 0.4 s each.</summary>
    private static double[] Buzzer()
    {
        const double burst = 0.4;
        const double gap = 0.12;
        var b = Buffer(burst * 2 + gap);
        foreach (double start in new[] { 0.0, burst + gap })
        {
            int s0 = (int)(start * SampleRate);
            int len = (int)(burst * SampleRate);
            for (int k = 0; k < len && s0 + k < b.Length; k++)
            {
                double t = T(k);
                double v = Math.Sin(2 * Math.PI * 120 * t)
                         + 0.45 * Math.Sin(2 * Math.PI * 360 * t)
                         + 0.25 * Math.Sin(2 * Math.PI * 600 * t)
                         + 0.12 * Math.Sin(2 * Math.PI * 840 * t);
                double fadeIn = Math.Min(1.0, t / 0.01);
                double fadeOut = Math.Min(1.0, (burst - t) / 0.02);
                b[s0 + k] = v * fadeIn * fadeOut * 0.5;
            }
        }
        return b;
    }

    /// <summary>Watchdog warning: one soft sine note, ~150 ms, Hann-shaped.</summary>
    private static double[] SoftNote()
    {
        var b = Buffer(0.15);
        for (int i = 0; i < b.Length; i++)
        {
            double t = T(i);
            double hann = 0.5 - 0.5 * Math.Cos(2 * Math.PI * i / (b.Length - 1));
            b[i] = Math.Sin(2 * Math.PI * 660 * t) * hann * 0.35;
        }
        return b;
    }

    /// <summary>Timer-ended alarm: classic digital-watch beeping. 3 groups of 4 short 1 kHz beeps, ~3.3 s total.</summary>
    private static double[] AlarmBeeps()
    {
        const double beep = 0.10, beepGap = 0.07, groupGap = 0.45;
        const int groups = 3, perGroup = 4;
        double groupLen = perGroup * beep + (perGroup - 1) * beepGap;
        var b = Buffer(groups * groupLen + (groups - 1) * groupGap);
        int len = (int)(beep * SampleRate);
        for (int g = 0; g < groups; g++)
        {
            for (int n = 0; n < perGroup; n++)
            {
                int s0 = (int)((g * (groupLen + groupGap) + n * (beep + beepGap)) * SampleRate);
                for (int k = 0; k < len && s0 + k < b.Length; k++)
                {
                    double t = T(k);
                    // Square-ish tone (fundamental + odd harmonics) cuts through like a real beeper.
                    double v = Math.Sin(2 * Math.PI * 1000 * t)
                             + 0.3 * Math.Sin(2 * Math.PI * 3000 * t)
                             + 0.12 * Math.Sin(2 * Math.PI * 5000 * t);
                    double edge = Math.Min(1.0, Math.Min(t, beep - t) / 0.004);
                    b[s0 + k] = v * edge * 0.6;
                }
            }
        }
        return b;
    }

    private static double[] Fade(double[] b, double inSeconds, double outSeconds)
    {
        int fin = (int)(inSeconds * SampleRate);
        int fout = (int)(outSeconds * SampleRate);
        for (int i = 0; i < fin && i < b.Length; i++) b[i] *= (double)i / fin;
        for (int i = 0; i < fout && i < b.Length; i++) b[b.Length - 1 - i] *= (double)i / fout;
        return b;
    }
}
