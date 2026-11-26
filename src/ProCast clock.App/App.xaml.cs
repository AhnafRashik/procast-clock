using System;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Threading;

namespace ProCastClock.App;

/// <summary>Startup, single instance and shutdown.</summary>
public partial class App : Application
{
    private const string MutexName = @"Local\ProCastClock.SingleInstance";
    private const string ShowEventName = @"Local\ProCastClock.ShowWindow";

    private Mutex? _mutex;
    private EventWaitHandle? _showEvent;
    private AppController? _controller;
    private volatile bool _exiting;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Created before the mutex check so a second instance can always signal the first.
        _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
        _mutex = new Mutex(initiallyOwned: true, MutexName, out bool createdNew);
        if (!createdNew)
        {
            // Another copy is running: ask it to show its window, then leave quietly.
            _showEvent.Set();
            _showEvent.Dispose();
            _showEvent = null;
            _mutex.Dispose();
            _mutex = null;
            Shutdown(0);
            return;
        }

        string dataDir = ParseDataDir(e.Args)
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ProCast clock");

        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, ex) =>
        {
            Log.Error($"Unhandled exception: {ex.ExceptionObject}");
            _controller?.EmergencySave();
        };

        _controller = new AppController(this, dataDir);
        _controller.Start();

        var showEvent = _showEvent;
        var listener = new Thread(() =>
        {
            while (!_exiting)
            {
                showEvent.WaitOne();
                if (_exiting) return;
                Dispatcher.BeginInvoke(() => _controller?.ShowMainWindow());
            }
        })
        {
            IsBackground = true,
            Name = "ProCastClock.SingleInstanceListener",
        };
        listener.Start();
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        // Windows is logging off or shutting down: pause, close the open segment and save synchronously.
        _controller?.ShutdownCore("session ending");
        base.OnSessionEnding(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _exiting = true;
        _controller?.ShutdownCore("exit");
        try { _showEvent?.Set(); } catch (ObjectDisposedException) { }
        if (_mutex is not null)
        {
            try { _mutex.ReleaseMutex(); } catch (ApplicationException) { }
            _mutex.Dispose();
        }
        base.OnExit(e);
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Log.Error($"Unhandled UI exception: {e.Exception}");
        _controller?.EmergencySave();
        _controller?.ReportUnexpectedError(e.Exception);
        e.Handled = true; // keep the clock alive; the error is logged and shown in a banner
    }

    /// <summary><c>--data-dir &lt;path&gt;</c> overrides the data folder (used for testing).</summary>
    private static string? ParseDataDir(string[] args)
    {
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], "--data-dir", StringComparison.OrdinalIgnoreCase))
                return Path.GetFullPath(args[i + 1]);
        }
        return null;
    }
}
