using System;
using System.Windows.Threading;
using Microsoft.Win32;

namespace ProCastClock.App.Windows;

public interface IPowerSessionMonitor : IDisposable
{
    /// <summary>OS is about to sleep or hibernate. Raised synchronously on the UI thread.</summary>
    event Action? Suspending;
    event Action? Resumed;
    event Action? Locked;
    event Action? Unlocked;
}

/// <summary>Sleep/hibernate and lock/unlock notifications via <see cref="SystemEvents"/>, marshalled to the UI thread.</summary>
public sealed class PowerSessionMonitor : IPowerSessionMonitor
{
    private readonly Dispatcher _dispatcher;

    public event Action? Suspending;
    public event Action? Resumed;
    public event Action? Locked;
    public event Action? Unlocked;

    public PowerSessionMonitor(Dispatcher dispatcher)
    {
        _dispatcher = dispatcher;
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
        SystemEvents.SessionSwitch += OnSessionSwitch;
    }

    private void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
    {
        // Invoke (not BeginInvoke): the save must finish before Windows proceeds to sleep.
        switch (e.Mode)
        {
            case PowerModes.Suspend: Raise(Suspending); break;
            case PowerModes.Resume: Raise(Resumed); break;
        }
    }

    private void OnSessionSwitch(object? sender, SessionSwitchEventArgs e)
    {
        switch (e.Reason)
        {
            case SessionSwitchReason.SessionLock: Raise(Locked); break;
            case SessionSwitchReason.SessionUnlock: Raise(Unlocked); break;
        }
    }

    private void Raise(Action? handler)
    {
        if (handler is null || _dispatcher.HasShutdownStarted) return;
        if (_dispatcher.CheckAccess()) handler();
        else _dispatcher.Invoke(handler);
    }

    public void Dispose()
    {
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        SystemEvents.SessionSwitch -= OnSessionSwitch;
    }
}
