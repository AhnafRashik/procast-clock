using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Interop;

namespace ProCastClock.App.Windows;

public enum HotkeyAction
{
    Toggle = 1,
    Pause = 2,
    MiniBar = 3,
}

public sealed record HotkeyRegistration(HotkeyAction Action, string Binding, bool Success, string? Error);

public interface IHotkeyService : IDisposable
{
    event Action<HotkeyAction>? Pressed;

    /// <summary>Unregisters everything, then registers each binding. Never throws for a taken combination.</summary>
    IReadOnlyList<HotkeyRegistration> RegisterAll(IReadOnlyDictionary<HotkeyAction, string> bindings);
}

/// <summary>A modifier + key combination such as "Ctrl+Alt+Space".</summary>
public sealed record HotkeyGesture(ModifierKeys Modifiers, Key Key)
{
    public static bool TryParse(string? text, out HotkeyGesture gesture, out string error)
    {
        gesture = new HotkeyGesture(ModifierKeys.None, Key.None);
        error = "";
        if (string.IsNullOrWhiteSpace(text))
        {
            error = "empty shortcut";
            return false;
        }

        var mods = ModifierKeys.None;
        Key key = Key.None;
        foreach (string raw in text.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            switch (raw.ToLowerInvariant())
            {
                case "ctrl" or "control": mods |= ModifierKeys.Control; break;
                case "alt": mods |= ModifierKeys.Alt; break;
                case "shift": mods |= ModifierKeys.Shift; break;
                case "win" or "windows": mods |= ModifierKeys.Windows; break;
                default:
                    if (key != Key.None || !TryParseKey(raw, out key))
                    {
                        error = $"unknown key '{raw}'";
                        return false;
                    }
                    break;
            }
        }

        if (key == Key.None)
        {
            error = "no key";
            return false;
        }
        if ((mods & (ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Windows)) == 0)
        {
            error = "needs Ctrl, Alt or Win";
            return false;
        }
        gesture = new HotkeyGesture(mods, key);
        return true;
    }

    private static bool TryParseKey(string s, out Key key)
    {
        if (s.Length == 1 && char.IsDigit(s[0])) return Enum.TryParse("D" + s, out key);
        return Enum.TryParse(s, ignoreCase: true, out key) && key != Key.None && !IsModifierKey(key);
    }

    public static bool IsModifierKey(Key k) => k is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt
        or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin or Key.System;

    public uint Win32Modifiers =>
        ((Modifiers & ModifierKeys.Alt) != 0 ? NativeMethods.MOD_ALT : 0)
        | ((Modifiers & ModifierKeys.Control) != 0 ? NativeMethods.MOD_CONTROL : 0)
        | ((Modifiers & ModifierKeys.Shift) != 0 ? NativeMethods.MOD_SHIFT : 0)
        | ((Modifiers & ModifierKeys.Windows) != 0 ? NativeMethods.MOD_WIN : 0);

    public uint VirtualKey => (uint)KeyInterop.VirtualKeyFromKey(Key);

    public override string ToString()
    {
        var parts = new List<string>();
        if ((Modifiers & ModifierKeys.Control) != 0) parts.Add("Ctrl");
        if ((Modifiers & ModifierKeys.Alt) != 0) parts.Add("Alt");
        if ((Modifiers & ModifierKeys.Shift) != 0) parts.Add("Shift");
        if ((Modifiers & ModifierKeys.Windows) != 0) parts.Add("Win");
        string k = Key is >= Key.D0 and <= Key.D9 ? ((int)(Key - Key.D0)).ToString() : Key.ToString();
        parts.Add(k);
        return string.Join("+", parts);
    }
}

/// <summary>
/// Global hotkeys via RegisterHotKey on a hidden message-only window. Only receives WM_HOTKEY for our own
/// registrations; installs no hooks and never sees other keystrokes.
/// </summary>
public sealed class HotkeyService : IHotkeyService
{
    private static readonly IntPtr HWND_MESSAGE = new(-3);
    private readonly HwndSource _source;
    private readonly HashSet<int> _registered = new();

    public event Action<HotkeyAction>? Pressed;

    public HotkeyService()
    {
        var p = new HwndSourceParameters("ProCastClock.Hotkeys")
        {
            ParentWindow = HWND_MESSAGE,
            WindowStyle = 0,
            Width = 0,
            Height = 0,
        };
        _source = new HwndSource(p);
        _source.AddHook(WndProc);
    }

    public IReadOnlyList<HotkeyRegistration> RegisterAll(IReadOnlyDictionary<HotkeyAction, string> bindings)
    {
        UnregisterAll();
        var results = new List<HotkeyRegistration>();
        foreach (var (action, binding) in bindings.OrderBy(b => b.Key))
        {
            if (!HotkeyGesture.TryParse(binding, out var g, out string parseError))
            {
                results.Add(new HotkeyRegistration(action, binding, false, parseError));
                continue;
            }
            int id = (int)action;
            if (NativeMethods.RegisterHotKey(_source.Handle, id, g.Win32Modifiers | NativeMethods.MOD_NOREPEAT, g.VirtualKey))
            {
                _registered.Add(id);
                results.Add(new HotkeyRegistration(action, g.ToString(), true, null));
            }
            else
            {
                int err = Marshal.GetLastWin32Error();
                string msg = err == NativeMethods.ERROR_HOTKEY_ALREADY_REGISTERED
                    ? "already in use by another app"
                    : new Win32Exception(err).Message;
                results.Add(new HotkeyRegistration(action, g.ToString(), false, msg));
            }
        }
        return results;
    }

    private void UnregisterAll()
    {
        foreach (int id in _registered) NativeMethods.UnregisterHotKey(_source.Handle, id);
        _registered.Clear();
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == NativeMethods.WM_HOTKEY)
        {
            int id = wParam.ToInt32();
            if (_registered.Contains(id))
            {
                handled = true;
                Pressed?.Invoke((HotkeyAction)id);
            }
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        UnregisterAll();
        _source.RemoveHook(WndProc);
        _source.Dispose();
    }
}
