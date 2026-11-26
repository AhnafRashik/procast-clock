using System;
using System.Windows;
using System.Windows.Media;

namespace ProCastClock.App;

public enum BannerKind
{
    Info,
    Warning,
    Error,
}

/// <summary>A system message shown under the top bar. Banners with the same <see cref="Key"/> replace each other.</summary>
public sealed class Banner
{
    private static readonly Brush InfoBg = Freeze(new SolidColorBrush(Color.FromRgb(0x10, 0x1A, 0x22)));
    private static readonly Brush InfoAccent = Freeze(new SolidColorBrush(Color.FromRgb(0x24, 0x3B, 0x4D)));
    private static readonly Brush WarnBg = Freeze(new SolidColorBrush(Color.FromRgb(0x22, 0x1A, 0x0C)));
    private static readonly Brush WarnAccent = Freeze(new SolidColorBrush(Color.FromRgb(0x6B, 0x4A, 0x0E)));
    private static readonly Brush ErrorBg = Freeze(new SolidColorBrush(Color.FromRgb(0x24, 0x10, 0x12)));
    private static readonly Brush ErrorAccent = Freeze(new SolidColorBrush(Color.FromRgb(0x7A, 0x22, 0x26)));

    public Banner(string key, string text, BannerKind kind = BannerKind.Info, bool dismissable = true,
                  bool clearsOnResume = false, string? actionText = null, Action? action = null)
    {
        Key = key;
        Text = text;
        Kind = kind;
        Dismissable = dismissable;
        ClearsOnResume = clearsOnResume;
        ActionText = actionText;
        Action = action;
    }

    public string Key { get; }
    public string Text { get; }
    public BannerKind Kind { get; }
    public bool Dismissable { get; }

    /// <summary>"Press Space to resume" style messages disappear once a clock is running again.</summary>
    public bool ClearsOnResume { get; }

    public string? ActionText { get; }
    public Action? Action { get; }

    public Brush Background => Kind switch { BannerKind.Error => ErrorBg, BannerKind.Warning => WarnBg, _ => InfoBg };
    public Brush Accent => Kind switch { BannerKind.Error => ErrorAccent, BannerKind.Warning => WarnAccent, _ => InfoAccent };
    public Visibility ActionVisibility => Action is null ? Visibility.Collapsed : Visibility.Visible;
    public Visibility DismissVisibility => Dismissable ? Visibility.Visible : Visibility.Collapsed;

    private static Brush Freeze(Brush b)
    {
        b.Freeze();
        return b;
    }
}
