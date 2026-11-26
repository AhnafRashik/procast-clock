using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using ProCastClock.App.Windows;

namespace ProCastClock.App;

/// <summary>
/// Small always-on-top, non-activating flash overlay (WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW). It never takes keyboard
/// focus and is never full-screen. Hotkey flashes are also click-through (WS_EX_TRANSPARENT); outcome toasts can be
/// dismissed with a click. Both close themselves after their duration.
/// </summary>
public sealed class HotkeyToast : Window
{
    private readonly DispatcherTimer _timer;
    private readonly bool _clickThrough;

    public HotkeyToast(string title, Brush accent, string line1, string? line2, TimeSpan duration, bool clickThrough)
    {
        _clickThrough = clickThrough;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        Focusable = false;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = -10_000; // positioned on Loaded once the size is known
        Top = -10_000;
        UseLayoutRounding = true;
        FontFamily = (FontFamily)Application.Current.Resources["UiFont"];

        var stack = new StackPanel();
        stack.Children.Add(new TextBlock
        {
            Text = title,
            Foreground = accent,
            FontSize = 15,
            FontWeight = FontWeights.Bold,
            FontFamily = (FontFamily)Application.Current.Resources["ClockFont"],
            HorizontalAlignment = HorizontalAlignment.Center,
        });
        stack.Children.Add(new TextBlock
        {
            Text = line1,
            Foreground = (Brush)Application.Current.Resources["TextBrush"],
            FontSize = 14,
            Margin = new Thickness(0, 4, 0, 0),
            FontFamily = (FontFamily)Application.Current.Resources["ClockFont"],
            HorizontalAlignment = HorizontalAlignment.Center,
            TextAlignment = TextAlignment.Center,
        });
        if (!string.IsNullOrEmpty(line2))
        {
            stack.Children.Add(new TextBlock
            {
                Text = line2,
                Foreground = (Brush)Application.Current.Resources["MutedTextBrush"],
                FontSize = 12,
                Margin = new Thickness(0, 4, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Center,
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = 380,
            });
        }

        Content = new Border
        {
            Margin = new Thickness(16), // room for the shadow
            Padding = new Thickness(20, 12, 20, 12),
            CornerRadius = new CornerRadius(14),
            Background = new SolidColorBrush(Color.FromArgb(0xF2, 0x12, 0x16, 0x19)),
            BorderBrush = accent,
            BorderThickness = new Thickness(1.5),
            Effect = new DropShadowEffect { BlurRadius = 18, ShadowDepth = 0, Opacity = 0.6, Color = Colors.Black },
            Child = stack,
        };

        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            long ex = NativeMethods.WS_EX_NOACTIVATE | NativeMethods.WS_EX_TOOLWINDOW;
            if (_clickThrough) ex |= NativeMethods.WS_EX_TRANSPARENT | NativeMethods.WS_EX_LAYERED;
            NativeMethods.AddExStyle(hwnd, ex);
        };
        Loaded += (_, _) =>
        {
            var wa = SystemParameters.WorkArea;
            Left = wa.Left + (wa.Width - ActualWidth) / 2;
            Top = wa.Top + 12;
        };
        if (!clickThrough) MouseLeftButtonUp += (_, _) => Close();

        _timer = new DispatcherTimer { Interval = duration };
        _timer.Tick += (_, _) => Close();
        Closed += (_, _) => _timer.Stop();
        _timer.Start();
    }
}
