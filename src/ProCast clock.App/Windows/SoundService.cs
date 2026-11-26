using System;
using System.Collections.Generic;
using System.IO;
using System.Media;
using ProCastClock.Core.Audio;

namespace ProCastClock.App.Windows;

public interface ISoundService : IDisposable
{
    void Play(SoundKind kind);
    void SetVolume(double volume, bool muted);
}

/// <summary>
/// Plays SoundSynth output through <see cref="SoundPlayer"/> from preloaded in-memory buffers.
/// SoundPlayer has no volume control, so buffers are rebuilt with scaled samples whenever the volume changes.
/// </summary>
public sealed class SoundService : ISoundService
{
    private readonly Dictionary<SoundKind, SoundPlayer> _players = new();
    private double _volume = -1;
    private bool _muted;

    public SoundService(string soundsDirectory, double volume, bool muted)
    {
        WriteReferenceFiles(soundsDirectory);
        SetVolume(volume, muted);
    }

    /// <summary>First run: write full-volume WAVs to the sounds folder if missing (for reference; playback uses memory).</summary>
    private static void WriteReferenceFiles(string dir)
    {
        try
        {
            Directory.CreateDirectory(dir);
            foreach (SoundKind kind in Enum.GetValues<SoundKind>())
            {
                string path = Path.Combine(dir, SoundSynth.FileName(kind));
                if (!File.Exists(path)) File.WriteAllBytes(path, SoundSynth.RenderWav(kind, 1.0));
            }
        }
        catch (IOException ex) { Log.Warn($"Could not write sound files: {ex.Message}"); }
        catch (UnauthorizedAccessException ex) { Log.Warn($"Could not write sound files: {ex.Message}"); }
    }

    public void SetVolume(double volume, bool muted)
    {
        _muted = muted;
        volume = Math.Clamp(volume, 0, 1);
        if (Math.Abs(volume - _volume) < 0.0005) return;
        _volume = volume;

        foreach (SoundKind kind in Enum.GetValues<SoundKind>())
        {
            var player = new SoundPlayer(new MemoryStream(SoundSynth.RenderWav(kind, volume)));
            player.Load();
            if (_players.TryGetValue(kind, out var old))
            {
                old.Stream?.Dispose();
                old.Dispose();
            }
            _players[kind] = player;
        }
    }

    public void Play(SoundKind kind)
    {
        if (_muted || _volume <= 0) return;
        try
        {
            if (_players.TryGetValue(kind, out var p))
            {
                p.Stream!.Position = 0;
                p.Play();
            }
        }
        catch (InvalidOperationException ex) { Log.Warn($"Sound {kind} failed: {ex.Message}"); }
    }

    public void Dispose()
    {
        foreach (var p in _players.Values)
        {
            p.Stop();
            p.Stream?.Dispose();
            p.Dispose();
        }
        _players.Clear();
    }
}
