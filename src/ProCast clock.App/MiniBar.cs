using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using ProCastClock.App.Windows;
using ProCastClock.Core.Engine;

namespace ProCastClock.App;

/// <summary>
/// Floating "picture-in-picture" clock: a small always-on-top bar that stays above other windows until turned off.
/// Like <see cref="HotkeyToast"/> it is WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW, so clicking it (buttons, dragging) never
/// takes keyboard focus from the app the user is working in, and it is hidden from the taskbar and Alt+Tab.
/// </summary>
public sealed class MiniBar : Window
{
    private const double SnapDistance = 16;
    private const double ShadowMargin = 12;

    private readonly Border _frame;
    private readonly Ellipse _dot;
    private readonly TextBlock _focusLabel, _focusTime, _procLabel, _procTime;
    private readonly Button _pauseButton;
    private readonly double? _savedLeft, _savedTop;
    private string? _lastKey;

    public event Action? SwitchRequested;
    public event Action? PauseRequested;
    public event Action? CloseRequested;
    public event Action? OpenMainRequested;
    /// <summary>Raised after the user finishes dragging, with the new Left/Top.</summary>
    public event Action<double, double>? Moved;

    public MiniBar(double? left, double? top)
    {
        _savedLeft = left;
        _savedTop = top;

        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = -10_000; // placed on Loaded once the size is known
        Top = -10_000;
        UseLayoutRounding = true;
        Title = "ProCast clock mini bar";
        FontFamily = (FontFamily)Application.Current.Resources["UiFont"];

        var clockFont = (FontFamily)Application.Current.Resources["ClockFont"];

        _dot = new Ellipse { Width = 9, Height = 9, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
        _focusLabel = Label("FOCUS", clockFont);
        _focusTime = Time(clockFont);
        _procLabel = Label("PROC", clockFont);
        _procTime = Time(clockFont);

        var switchButton = IconButton("", "Switch Focus / Procrastination");
        switchButton.Click += (_, _) => SwitchRequested?.Invoke();
        _pauseButton = IconButton("", "Pause / resume");
        _pauseButton.Click += (_, _) => PauseRequested?.Invoke();
        var closeButton = IconButton("", "Back to the full window");
        closeButton.FontSize = 10;
        closeButton.Click += (_, _) => CloseRequested?.Invoke();

        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(_dot);
        row.Children.Add(_focusLabel);
        row.Children.Add(_focusTime);
        row.Children.Add(new Border { Width = 1, Margin = new Thickness(12, 4, 12, 4), Background = (Brush)Application.Current.Resources["CardBorderBrush"] });
        row.Children.Add(_procLabel);
        row.Children.Add(_procTime);
        row.Children.Add(new Border { Width = 10 });
        row.Children.Add(switchButton);
        row.Children.Add(_pauseButton);
        row.Children.Add(closeButton);

        _frame = new Border
        {
            Margin = new Thickness(ShadowMargin),
            Padding = new Thickness(16, 6, 8, 6),
            CornerRadius = new CornerRadius(22),
            Background = new SolidColorBrush(Color.FromArgb(0xF0, 0x12, 0x16, 0x19)),
            BorderThickness = new Thickness(1.5),
            BorderBrush = (Brush)Application.Current.Resources["CardBorderBrush"],
            Effect = new DropShadowEffect { BlurRadius = 14, ShadowDepth = 0, Opacity = 0.6, Color = Colors.Black },
            Child = row,
            Cursor = Cursors.SizeAll,
            ToolTip = "Drag to move · double-click for the full window",
        };
        Content = _frame;

        SourceInitialized += (_, _) => NativeMethods.AddExStyle(new WindowInteropHelper(this).Handle,
            NativeMethods.WS_EX_NOACTIVATE | NativeMethods.WS_EX_TOOLWINDOW);
        Loaded += (_, _) => PlaceInitially();
        _frame.MouseLeftButtonDown += OnFrameMouseDown;
    }

    /// <summary>Redraws the bar. Text and colours are only touched when they change.</summary>
    public void Render(EngineMode mode, string focusText, string procText, Brush accent, Brush procAccent)
    {
        Set(_focusTime, focusText);
        Set(_procTime, procText);

        string key = $"{mode}|{((SolidColorBrush)accent).Color}|{((SolidColorBrush)procAccent).Color}";
        if (key == _lastKey) return;
        _lastKey = key;

        var focus = (Brush)Application.Current.Resources["FocusBrush"];
        var text = (Brush)Application.Current.Resources["TextBrush"];
        var faint = (Brush)Application.Current.Resources["FaintTextBrush"];
        bool focusActive = mode == EngineMode.FocusActive;
        bool procActive = mode == EngineMode.ProcrastinationActive;
        bool paused = mode == EngineMode.Paused;

        _dot.Fill = accent;
        _frame.BorderBrush = paused ? (Brush)Application.Current.Resources["CardBorderBrush"] : accent;
        _focusLabel.Foreground = focusActive || paused ? focus : faint;
        _focusTime.Foreground = focusActive ? focus : paused ? text : faint;
        _procLabel.Foreground = procActive || paused ? procAccent : faint;
        _procTime.Foreground = procActive ? procAccent : paused ? text : faint;
        _pauseButton.Content = paused ? "" : ""; // play / pause glyph
        _pauseButton.ToolTip = paused ? "Resume" : "Pause";
    }

    private void OnFrameMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject d && FindButton(d)) return;
        if (e.ClickCount == 2)
        {
            OpenMainRequested?.Invoke();
            return;
        }
        try
        {
            DragMove(); // returns when the mouse button is released
        }
        catch (InvalidOperationException)
        {
            return;
        }
        SnapToWorkArea();
        Moved?.Invoke(Left, Top);
    }

    private void PlaceInitially()
    {
        var wa = SystemParameters.WorkArea;
        double left = _savedLeft ?? wa.Left + (wa.Width - ActualWidth) / 2;
        double top = _savedTop ?? wa.Top + 4;

        // Keep the whole bar on a monitor that still exists (one may have been unplugged since last time).
        double vl = SystemParameters.VirtualScreenLeft, vt = SystemParameters.VirtualScreenTop;
        double vr = vl + SystemParameters.VirtualScreenWidth, vb = vt + SystemParameters.VirtualScreenHeight;
        Left = Math.Clamp(left, vl - ShadowMargin, Math.Max(vl, vr - ActualWidth + ShadowMargin));
        Top = Math.Clamp(top, vt - ShadowMargin, Math.Max(vt, vb - ActualHeight + ShadowMargin));
    }

    /// <summary>Snap the visible pill (not its shadow margin) to the primary work area's edges when close.</summary>
    private void SnapToWorkArea()
    {
        var wa = SystemParameters.WorkArea;
        double l = Left + ShadowMargin, t = Top + ShadowMargin;
        double r = Left + ActualWidth - ShadowMargin, b = Top + ActualHeight - ShadowMargin;
        if (Math.Abs(l - wa.Left) < SnapDistance) Left = wa.Left - ShadowMargin;
        else if (Math.Abs(r - wa.Right) < SnapDistance) Left = wa.Right - ActualWidth + ShadowMargin;
        if (Math.Abs(t - wa.Top) < SnapDistance) Top = wa.Top - ShadowMargin;
        else if (Math.Abs(b - wa.Bottom) < SnapDistance) Top = wa.Bottom - ActualHeight + ShadowMargin;
    }

    private static bool FindButton(DependencyObject? d)
    {
        while (d is not null)
        {
            if (d is Button) return true;
            d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        }
        return false;
    }

    private static TextBlock Label(string text, FontFamily font) => new()
    {
        Text = text,
        FontFamily = font,
        FontSize = 11,
        FontWeight = FontWeights.Bold,
        VerticalAlignment = VerticalAlignment.Center,
        Margin = new Thickness(0, 0, 8, 0),
    };

    private static TextBlock Time(FontFamily font) => new()
    {
        Text = "00:00:00",
        FontFamily = font,
        FontSize = 18,
        FontWeight = FontWeights.SemiBold,
        VerticalAlignment = VerticalAlignment.Center,
    };

    private static Button IconButton(string glyph, string tip)
    {
        var b = new Button
        {
            Content = glyph,
            ToolTip = tip,
            Style = (Style)Application.Current.Resources["GhostButton"],
            FontFamily = new FontFamily("Segoe MDL2 Assets"),
            FontSize = 13,
            Focusable = false,
            Cursor = Cursors.Hand,
            Margin = new Thickness(2, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        System.Windows.Automation.AutomationProperties.SetName(b, tip);
        return b;
    }

    private static void Set(TextBlock tb, string text)
    {
        if (!string.Equals(tb.Text, text, StringComparison.Ordinal)) tb.Text = text;
    }
}
