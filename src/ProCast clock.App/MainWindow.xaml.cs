using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using ProCastClock.App.Windows;
using ProCastClock.Core.Engine;

namespace ProCastClock.App;

public partial class MainWindow : Window
{
    private static readonly Brush Text = Frozen(0xE6, 0xED, 0xF3);
    private static readonly Brush Muted = Frozen(0x93, 0xA1, 0xAD);
    private static readonly Brush Faint = Frozen(0x6B, 0x78, 0x84);
    private static readonly Brush Emerald = Frozen(0x10, 0xB9, 0x81);
    private static readonly Brush Amber = Frozen(0xF5, 0x9E, 0x0B);
    private static readonly Brush Coral = Frozen(0xEF, 0x44, 0x44);
    private static readonly Brush CardBorder = Frozen(0x1E, 0x25, 0x2B);
    private static readonly Brush BadgeIdle = Frozen(0x1E, 0x25, 0x2B);
    private static readonly Brush Transparent = Brushes.Transparent;
    private const long TenMinutes = 10 * 60_000;

    private readonly ObservableCollection<Banner> _banners = new();
    private bool _suppressVolumeEvent;
    private string? _lastStyleKey;

    public event Action? ToggleRequested;
    public event Action? PauseRequested;
    public event Action? ResetRequested;
    public event Action? SetTimesRequested;
    public event Action? MiniBarRequested;
    public event Action<double>? VolumeChanged;
    public event Action? MuteToggled;
    public event Action<CancelEventArgs>? CloseRequested;

    public MainWindow()
    {
        InitializeComponent();
        BannerList.ItemsSource = _banners;
        PreviewKeyDown += OnPreviewKeyDown;
        SourceInitialized += (_, _) => NativeMethods.UseDarkTitleBar(new WindowInteropHelper(this).Handle);
    }

    /// <summary>True when the clocks are on screen and worth redrawing at 4 Hz.</summary>
    public bool IsOnScreen => IsVisible && WindowState != WindowState.Minimized;

    // ───────────────────────────── input ─────────────────────────────

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.IsRepeat)
        {
            if (e.Key is Key.Space or Key.P or Key.Escape or Key.R or Key.T or Key.F) e.Handled = true;
            return;
        }
        if (Keyboard.Modifiers != ModifierKeys.None) return;
        switch (e.Key)
        {
            case Key.Space:
                e.Handled = true;
                ToggleRequested?.Invoke();
                break;
            case Key.P:
            case Key.Escape:
                e.Handled = true;
                PauseRequested?.Invoke();
                break;
            case Key.R:
                e.Handled = true;
                ResetRequested?.Invoke();
                break;
            case Key.T:
                e.Handled = true;
                SetTimesRequested?.Invoke();
                break;
            case Key.F:
                e.Handled = true;
                MiniBarRequested?.Invoke();
                break;
        }
    }

    private void OnRockerClick(object sender, RoutedEventArgs e) => ToggleRequested?.Invoke();
    private void OnPauseClick(object sender, RoutedEventArgs e) => PauseRequested?.Invoke();
    private void OnMiniBarClick(object sender, RoutedEventArgs e) => MiniBarRequested?.Invoke();
    private void OnSetTimesClick(object sender, RoutedEventArgs e) => SetTimesRequested?.Invoke();
    private void OnTimeClick(object sender, MouseButtonEventArgs e) => SetTimesRequested?.Invoke();
    private void OnMuteClick(object sender, RoutedEventArgs e) => MuteToggled?.Invoke();

    private void OnVolumeChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_suppressVolumeEvent) VolumeChanged?.Invoke(e.NewValue / 100.0);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        CloseRequested?.Invoke(e);
        base.OnClosing(e);
    }

    // ───────────────────────────── banners ─────────────────────────────

    public void ShowBanner(Banner banner)
    {
        var existing = _banners.FirstOrDefault(b => b.Key == banner.Key);
        if (existing is not null)
        {
            int i = _banners.IndexOf(existing);
            _banners[i] = banner;
        }
        else
        {
            _banners.Add(banner);
        }
    }

    public void RemoveBanner(string key)
    {
        var existing = _banners.FirstOrDefault(b => b.Key == key);
        if (existing is not null) _banners.Remove(existing);
    }

    public void ClearResumeBanners()
    {
        foreach (var b in _banners.Where(b => b.ClearsOnResume).ToList()) _banners.Remove(b);
    }

    private void OnBannerDismiss(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: Banner b }) _banners.Remove(b);
    }

    private void OnBannerAction(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: Banner b }) b.Action?.Invoke();
    }

    // ───────────────────────────── rendering ─────────────────────────────

    public void SetAudio(double volume, bool muted)
    {
        _suppressVolumeEvent = true;
        VolumeSlider.Value = Math.Round(volume * 100);
        _suppressVolumeEvent = false;
        MuteButton.Content = muted || volume <= 0 ? "" : "";
        MuteButton.ToolTip = muted ? "Unmute" : "Mute";
        VolumeSlider.Opacity = muted ? 0.4 : 1.0;
    }

    public void SetGlobalHint(string binding) => GlobalHintKey.Text = binding;

    public void Render(TimerEngine e)
    {
        var s = e.Settings;
        bool focusActive = e.Mode == EngineMode.FocusActive;
        bool procActive = e.Mode == EngineMode.ProcrastinationActive;
        bool paused = e.Mode == EngineMode.Paused;

        // ── numerals
        bool overtime = e.FocusRemainingMs == 0 && e.FocusOvertimeMs > 0;
        bool debt = e.ProcrastinationRemainingMs == 0 && e.ProcrastinationDebtMs > 0;
        Set(FocusTime, e.FocusRemainingMs > 0 ? TimeFormat.Countdown(e.FocusRemainingMs)
                       : overtime ? TimeFormat.CountUp(e.FocusOvertimeMs) : "00:00:00");
        Set(ProcTime, e.ProcrastinationRemainingMs > 0 ? TimeFormat.Countdown(e.ProcrastinationRemainingMs)
                      : debt ? TimeFormat.CountUp(e.ProcrastinationDebtMs) : "00:00:00");

        // ── progress (share of today's allocation used)
        long focusAlloc = Math.Max(s.FocusTargetMs, e.FocusRemainingMs);
        long procAlloc = Math.Max(s.ProcrastinationAllowanceMs, e.ProcrastinationRemainingMs);
        double focusUsed = focusAlloc == 0 ? 1 : 1 - (double)e.FocusRemainingMs / focusAlloc;
        double procUsed = procAlloc == 0 ? 1 : 1 - (double)e.ProcrastinationRemainingMs / procAlloc;
        FocusBarScale.ScaleX = focusUsed;
        ProcBarScale.ScaleX = procUsed;

        Set(FocusSub, e.Outcome == DayOutcome.Win
            ? (overtime ? "Victory · overtime counting" : "Victory locked")
            : $"{Pct(focusUsed)} of {TimeFormat.Countdown(focusAlloc)} target");
        Set(ProcSub, debt
            ? "Bank empty · debt counting"
            : e.ProcrastinationRemainingMs == 0
                ? "Bank empty"
                : $"{Pct(procUsed)} of {TimeFormat.Countdown(procAlloc)} allowance");

        // ── top bar
        Set(DateText, FormatDay(e.DayKey));
        Set(SwitchesText, $"Switches today: {e.SwitchCount}");
        string pauseLabel = paused ? "Resume" : "Pause";
        if (!Equals(PauseButton.Content, pauseLabel)) PauseButton.Content = pauseLabel;

        // ── styling (only re-applied when something visible changes; effects are not free)
        bool procLow = e.ProcrastinationRemainingMs < TenMinutes;
        string key = $"{e.Mode}|{procLow}|{debt}|{overtime}|{e.Outcome}|{e.WasReset}";
        if (key == _lastStyleKey) return;
        _lastStyleKey = key;

        Brush procAccent = procLow || debt ? Coral : Amber;

        StyleCard(FocusCard, FocusBadge, FocusBadgeText, FocusTime, focusActive, paused, Emerald,
                  overtime ? Emerald : (focusActive ? Emerald : Text));
        StyleCard(ProcCard, ProcBadge, ProcBadgeText, ProcTime, procActive, paused, procAccent,
                  debt ? Coral : (procActive ? procAccent : Text));
        ProcBar.Background = procAccent;
        ProcDot.Fill = procAccent;
        ProcSub.Foreground = debt ? Coral : Faint;
        FocusSub.Foreground = e.Outcome == DayOutcome.Win ? Emerald : Faint;

        RockerFocus.Background = focusActive ? Tint(Emerald) : Transparent;
        RockerFocusText.Foreground = focusActive ? Emerald : Faint;
        RockerProc.Background = procActive ? Tint(procAccent) : Transparent;
        RockerProcText.Foreground = procActive ? procAccent : Faint;

        if (e.Outcome is { } outcome)
        {
            OutcomeChip.Visibility = Visibility.Visible;
            OutcomeChip.Background = Tint(outcome == DayOutcome.Win ? Emerald : Coral);
            OutcomeChipText.Text = outcome == DayOutcome.Win ? "WIN" : "LOSS";
            OutcomeChipText.Foreground = outcome == DayOutcome.Win ? Emerald : Coral;
        }
        else
        {
            OutcomeChip.Visibility = Visibility.Collapsed;
        }
        ResetMark.Visibility = e.WasReset ? Visibility.Visible : Visibility.Collapsed;
    }

    private static void StyleCard(Border card, Border badge, TextBlock badgeText, TextBlock numerals,
                                  bool active, bool paused, Brush accent, Brush numeralBrush)
    {
        numerals.Foreground = numeralBrush;
        if (active)
        {
            card.Opacity = 1.0;
            card.BorderBrush = accent;
            card.Effect = new DropShadowEffect
            {
                Color = ((SolidColorBrush)accent).Color,
                BlurRadius = 36,
                ShadowDepth = 0,
                Opacity = 0.45,
            };
            badge.Background = Tint(accent);
            badgeText.Text = "ACTIVE";
            badgeText.Foreground = accent;
        }
        else
        {
            card.Opacity = paused ? 0.85 : 0.5;
            card.BorderBrush = CardBorder;
            card.Effect = null;
            badge.Background = BadgeIdle;
            badgeText.Text = paused ? "PAUSED" : "WAITING";
            badgeText.Foreground = Muted;
        }
    }

    private static string Pct(double f) => (Math.Clamp(f, 0, 1) * 100).ToString("0", CultureInfo.InvariantCulture) + "%";

    private static string FormatDay(string dayKey) =>
        DayRules.TryParseDayKey(dayKey, out var d)
            ? d.ToString("dddd, d MMM yyyy", CultureInfo.CurrentCulture)
            : dayKey;

    private static void Set(TextBlock tb, string text)
    {
        if (!string.Equals(tb.Text, text, StringComparison.Ordinal)) tb.Text = text;
    }

    private static Brush Tint(Brush b)
    {
        var c = ((SolidColorBrush)b).Color;
        var t = new SolidColorBrush(Color.FromArgb(0x26, c.R, c.G, c.B));
        t.Freeze();
        return t;
    }

    private static Brush Frozen(byte r, byte g, byte b)
    {
        var br = new SolidColorBrush(Color.FromRgb(r, g, b));
        br.Freeze();
        return br;
    }
}
