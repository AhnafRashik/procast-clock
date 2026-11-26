using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using ProCastClock.App.Windows;

namespace ProCastClock.App;

/// <summary>Shared look for ProCast clock's own small dialogs (dark, owned by the main window).</summary>
public abstract class DarkDialog : Window
{
    protected DarkDialog(Window? owner, string title)
    {
        Title = title;
        Icon = System.Windows.Media.Imaging.BitmapFrame.Create(new Uri("pack://application:,,,/Assets/app.ico"));
        Owner = owner is { IsVisible: true } ? owner : null;
        WindowStartupLocation = Owner is null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner;
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = Owner is null;
        Background = (Brush)Application.Current.Resources["PageBrush"];
        Foreground = (Brush)Application.Current.Resources["TextBrush"];
        FontFamily = (FontFamily)Application.Current.Resources["UiFont"];
        UseLayoutRounding = true;
        SourceInitialized += (_, _) => NativeMethods.UseDarkTitleBar(new WindowInteropHelper(this).Handle);
    }

    protected static Button MakeButton(string text, bool primary = false)
    {
        var b = new Button
        {
            Content = text,
            MinWidth = 90,
            Margin = new Thickness(8, 0, 0, 0),
            Style = (Style)Application.Current.Resources["FlatButton"],
        };
        if (primary) b.IsDefault = true;
        return b;
    }

    protected static TextBlock MakeText(string text, double size = 13, bool muted = false) => new()
    {
        Text = text,
        TextWrapping = TextWrapping.Wrap,
        FontSize = size,
        MaxWidth = 400,
        Foreground = (Brush)Application.Current.Resources[muted ? "MutedTextBrush" : "TextBrush"],
    };
}

/// <summary>R: the user must type RESET exactly to reset today's clocks.</summary>
public sealed class ResetDialog : DarkDialog
{
    public const string Phrase = "RESET";

    public ResetDialog(Window? owner) : base(owner, "Reset today's clocks")
    {
        var box = new TextBox { Style = (Style)Application.Current.Resources["DarkTextBox"], Margin = new Thickness(0, 14, 0, 0) };
        AutomationProperties.SetName(box, "Type RESET to confirm");
        var ok = MakeButton("Reset", primary: true);
        ok.IsEnabled = false;
        var cancel = MakeButton("Cancel");
        cancel.IsCancel = true;

        box.TextChanged += (_, _) => ok.IsEnabled = box.Text == Phrase;
        ok.Click += (_, _) =>
        {
            if (box.Text == Phrase) DialogResult = true;
        };

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
        buttons.Children.Add(cancel);
        buttons.Children.Add(ok);

        var panel = new StackPanel { Margin = new Thickness(24, 20, 24, 20), Width = 380 };
        panel.Children.Add(MakeText("Reset both clocks to today's defaults?", 16));
        panel.Children.Add(new Border { Height = 8 });
        panel.Children.Add(MakeText("The reset is logged and today is marked as reset in your history. Type RESET to confirm.", 13, muted: true));
        panel.Children.Add(box);
        panel.Children.Add(buttons);
        Content = panel;

        Loaded += (_, _) => Keyboard.Focus(box);
    }
}

/// <summary>Captures a new global shortcut. Requires Ctrl, Alt or Win plus a key.</summary>
public sealed class HotkeyRebindDialog : DarkDialog
{
    private readonly TextBlock _display;
    private readonly Button _ok;

    public HotkeyGesture? Result { get; private set; }

    public HotkeyRebindDialog(Window? owner, string actionName, string current) : base(owner, "Rebind shortcut")
    {
        _display = new TextBlock
        {
            Text = current,
            FontFamily = (FontFamily)Application.Current.Resources["ClockFont"],
            FontSize = 22,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 16, 0, 4),
        };
        _ok = MakeButton("Use this shortcut");
        _ok.IsEnabled = false;
        _ok.Click += (_, _) => DialogResult = true;
        var cancel = MakeButton("Cancel");
        cancel.IsCancel = true;

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
        buttons.Children.Add(cancel);
        buttons.Children.Add(_ok);

        var panel = new StackPanel { Margin = new Thickness(24, 20, 24, 20), Width = 380 };
        panel.Children.Add(MakeText($"Press the new shortcut for “{actionName}”.", 16));
        panel.Children.Add(new Border { Height = 8 });
        panel.Children.Add(MakeText("Use Ctrl, Alt or Win plus a key, for example Ctrl+Alt+F9.", 13, muted: true));
        panel.Children.Add(_display);
        panel.Children.Add(buttons);
        Content = panel;

        PreviewKeyDown += OnKey;
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        Key key = e.Key == Key.System ? e.SystemKey : e.Key;
        var mods = Keyboard.Modifiers;
        if (key == Key.Escape && mods == ModifierKeys.None) return; // let Cancel/close work
        if (key is Key.Tab or Key.Enter && mods == ModifierKeys.None) return; // keyboard navigation of buttons
        e.Handled = true;
        if (HotkeyGesture.IsModifierKey(key)) return;

        string text = new HotkeyGesture(mods, key).ToString();
        if (HotkeyGesture.TryParse(text, out var g, out string error))
        {
            Result = g;
            _display.Text = g.ToString();
            _ok.IsEnabled = true;
        }
        else
        {
            Result = null;
            _display.Text = $"{text}  ({error})";
            _ok.IsEnabled = false;
        }
    }
}

/// <summary>Choose the Focus and Procrastination durations (hours, minutes, seconds). Applying starts a new session.</summary>
public sealed class SetTimesDialog : DarkDialog
{
    private readonly TextBox[] _focus;
    private readonly TextBox[] _proc;
    private readonly TextBlock _error;
    private readonly Button _ok;

    public long FocusMs { get; private set; }
    public long ProcrastinationMs { get; private set; }

    public SetTimesDialog(Window? owner, long focusMs, long procMs, bool sessionInProgress) : base(owner, "Set clock times")
    {
        _ok = MakeButton("Start new session", primary: true);
        var cancel = MakeButton("Cancel");
        cancel.IsCancel = true;
        _error = MakeText("", 12);
        _error.Foreground = (Brush)Application.Current.Resources["CoralBrush"];
        _error.Margin = new Thickness(0, 10, 0, 0);

        var grid = new Grid { Margin = new Thickness(0, 16, 0, 0) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
        for (int i = 0; i < 3; i++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(62) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        }
        grid.RowDefinitions.Add(new RowDefinition());
        grid.RowDefinitions.Add(new RowDefinition());
        grid.RowDefinitions.Add(new RowDefinition());

        string[] units = ["h", "m", "s"];
        for (int i = 0; i < 3; i++)
        {
            var head = MakeText(units[i] == "h" ? "Hours" : units[i] == "m" ? "Minutes" : "Seconds", 11, muted: true);
            Grid.SetColumn(head, 1 + i * 2);
            grid.Children.Add(head);
        }

        _focus = AddRow(grid, 1, "FOCUS", "FocusBrush", focusMs);
        _proc = AddRow(grid, 2, "PROCRASTINATION", "ProcBrush", procMs);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
        buttons.Children.Add(cancel);
        buttons.Children.Add(_ok);

        var panel = new StackPanel { Margin = new Thickness(24, 20, 24, 20), Width = 420 };
        panel.Children.Add(MakeText("Set the time for each clock", 16));
        panel.Children.Add(new Border { Height = 8 });
        panel.Children.Add(MakeText(
            (sessionInProgress ? "Both clocks restart from these times and today's result is cleared. " : "")
            + "These times are remembered for new days too. Anything from 1 second to 99:59:59.", 13, muted: true));
        panel.Children.Add(grid);
        panel.Children.Add(_error);
        panel.Children.Add(buttons);
        Content = panel;

        _ok.Click += (_, _) =>
        {
            if (Validate()) DialogResult = true;
        };
        Loaded += (_, _) =>
        {
            Keyboard.Focus(_focus[0]);
            _focus[0].SelectAll();
        };
        Validate();
    }

    private TextBox[] AddRow(Grid grid, int row, string label, string brushKey, long ms)
    {
        long total = ms / 1000;
        long[] parts = [total / 3600, total / 60 % 60, total % 60];

        var name = MakeText(label, 12);
        name.FontWeight = FontWeights.Bold;
        name.FontFamily = (FontFamily)Application.Current.Resources["ClockFont"];
        name.Foreground = (Brush)Application.Current.Resources[brushKey];
        name.VerticalAlignment = VerticalAlignment.Center;
        name.Margin = new Thickness(0, 8, 0, 0);
        Grid.SetRow(name, row);
        grid.Children.Add(name);

        var boxes = new TextBox[3];
        for (int i = 0; i < 3; i++)
        {
            var box = new TextBox
            {
                Style = (Style)Application.Current.Resources["DarkTextBox"],
                Text = parts[i].ToString(System.Globalization.CultureInfo.InvariantCulture),
                MaxLength = 2,
                Width = 52,
                HorizontalContentAlignment = HorizontalAlignment.Center,
                FontFamily = (FontFamily)Application.Current.Resources["ClockFont"],
                FontSize = 16,
                Margin = new Thickness(0, 8, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Left,
            };
            AutomationProperties.SetName(box, $"{label} {(i == 0 ? "hours" : i == 1 ? "minutes" : "seconds")}");
            box.PreviewTextInput += (_, e) => e.Handled = !IsDigits(e.Text);
            DataObject.AddPastingHandler(box, (_, e) =>
            {
                if (!(e.DataObject.GetData(typeof(string)) is string s && IsDigits(s))) e.CancelCommand();
            });
            box.GotKeyboardFocus += (_, _) => box.SelectAll();
            box.TextChanged += (_, _) => Validate();
            Grid.SetRow(box, row);
            Grid.SetColumn(box, 1 + i * 2);
            grid.Children.Add(box);
            boxes[i] = box;

            if (i < 2)
            {
                var colon = MakeText(":", 16, muted: true);
                colon.Margin = new Thickness(0, 8, 8, 0);
                colon.VerticalAlignment = VerticalAlignment.Center;
                Grid.SetRow(colon, row);
                Grid.SetColumn(colon, 2 + i * 2);
                grid.Children.Add(colon);
            }
        }
        return boxes;
    }

    private static bool IsDigits(string s)
    {
        foreach (char c in s) if (c < '0' || c > '9') return false;
        return s.Length > 0;
    }

    private bool Validate()
    {
        if (_focus is null || _proc is null) return false; // still building
        long p = 0;
        string? err = Read(_focus, "Focus", out long f) ?? Read(_proc, "Procrastination", out p);
        if (err is null)
        {
            FocusMs = f;
            ProcrastinationMs = p;
        }
        _error.Text = err ?? "";
        _error.Visibility = err is null ? Visibility.Collapsed : Visibility.Visible;
        _ok.IsEnabled = err is null;
        return err is null;
    }

    private static string? Read(TextBox[] boxes, string name, out long ms)
    {
        ms = 0;
        long[] v = new long[3];
        for (int i = 0; i < 3; i++)
        {
            string t = boxes[i].Text.Trim();
            if (t.Length == 0) v[i] = 0;
            else if (!long.TryParse(t, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out v[i]))
                return $"{name}: numbers only.";
        }
        if (v[1] > 59 || v[2] > 59) return $"{name}: minutes and seconds must be 0–59.";
        ms = (v[0] * 3600 + v[1] * 60 + v[2]) * 1000;
        if (ms < 1000) return $"{name}: must be at least 1 second.";
        return null;
    }
}
