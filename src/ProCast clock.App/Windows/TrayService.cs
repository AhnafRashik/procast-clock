using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Forms;
using ProCastClock.Core.Engine;

namespace ProCastClock.App.Windows;

public interface ITrayService : IDisposable
{
    event Action? ShowRequested;
    event Action? PauseResumeRequested;
    event Action? MiniBarRequested;
    event Action? QuitRequested;

    void Update(EngineMode mode, string tooltip);
    void ShowBalloon(string title, string text);
}

/// <summary>Notification-area icon. Icons are drawn at runtime; there are no icon files.</summary>
public sealed class TrayService : ITrayService
{
    private readonly NotifyIcon _notifyIcon;
    private readonly Icon _focusIcon;
    private readonly Icon _procrastinationIcon;
    private readonly Icon _pausedIcon;
    private readonly ToolStripMenuItem _pauseItem;
    private EngineMode? _shownMode;
    private string _shownTooltip = "";

    public event Action? ShowRequested;
    public event Action? PauseResumeRequested;
    public event Action? MiniBarRequested;
    public event Action? QuitRequested;

    public TrayService()
    {
        _focusIcon = DrawDot(Color.FromArgb(0x10, 0xB9, 0x81));
        _procrastinationIcon = DrawDot(Color.FromArgb(0xF5, 0x9E, 0x0B));
        _pausedIcon = DrawDot(Color.FromArgb(0x6B, 0x72, 0x80));

        var menu = new ContextMenuStrip();
        var show = new ToolStripMenuItem("Show", null, (_, _) => ShowRequested?.Invoke());
        show.Font = new Font(show.Font, System.Drawing.FontStyle.Bold);
        var mini = new ToolStripMenuItem("Float (mini bar)", null, (_, _) => MiniBarRequested?.Invoke());
        _pauseItem = new ToolStripMenuItem("Resume", null, (_, _) => PauseResumeRequested?.Invoke());
        var quit = new ToolStripMenuItem("Quit ProCast clock", null, (_, _) => QuitRequested?.Invoke());
        menu.Items.AddRange(new ToolStripItem[] { show, mini, _pauseItem, new ToolStripSeparator(), quit });

        _notifyIcon = new NotifyIcon
        {
            Icon = _pausedIcon,
            Text = "ProCast clock",
            ContextMenuStrip = menu,
            Visible = true,
        };
        _notifyIcon.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left) ShowRequested?.Invoke();
        };
    }

    public void Update(EngineMode mode, string tooltip)
    {
        if (_shownMode != mode)
        {
            _shownMode = mode;
            _notifyIcon.Icon = mode switch
            {
                EngineMode.FocusActive => _focusIcon,
                EngineMode.ProcrastinationActive => _procrastinationIcon,
                _ => _pausedIcon,
            };
            _pauseItem.Text = mode == EngineMode.Paused ? "Resume" : "Pause";
        }
        if (tooltip.Length > 127) tooltip = tooltip[..127];
        if (tooltip != _shownTooltip)
        {
            _shownTooltip = tooltip;
            _notifyIcon.Text = tooltip;
        }
    }

    public void ShowBalloon(string title, string text) =>
        _notifyIcon.ShowBalloonTip(5000, title, text, ToolTipIcon.Info);

    /// <summary>
    /// Draws a filled circle and wraps it as a PNG-in-ICO stream, so the resulting <see cref="Icon"/> owns its
    /// handle and is released by Dispose (no GetHicon/DestroyIcon bookkeeping).
    /// </summary>
    private static Icon DrawDot(Color color)
    {
        const int size = 64;
        using var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            using var fill = new SolidBrush(color);
            g.FillEllipse(fill, 6, 6, size - 12, size - 12);
            using var ring = new Pen(Color.FromArgb(160, 0, 0, 0), 4);
            g.DrawEllipse(ring, 6, 6, size - 12, size - 12);
            using var shine = new SolidBrush(Color.FromArgb(70, 255, 255, 255));
            g.FillEllipse(shine, 16, 13, 20, 13);
        }

        using var png = new MemoryStream();
        bmp.Save(png, ImageFormat.Png);
        byte[] pngBytes = png.ToArray();

        var ico = new MemoryStream();
        using (var w = new BinaryWriter(ico, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            w.Write((short)0);          // reserved
            w.Write((short)1);          // type: icon
            w.Write((short)1);          // image count
            w.Write((byte)size);        // width
            w.Write((byte)size);        // height
            w.Write((byte)0);           // palette
            w.Write((byte)0);           // reserved
            w.Write((short)1);          // planes
            w.Write((short)32);         // bpp
            w.Write(pngBytes.Length);   // data size
            w.Write(6 + 16);            // data offset
            w.Write(pngBytes);
        }
        ico.Position = 0;
        return new Icon(ico, SystemInformation.SmallIconSize);
    }

    public void Dispose()
    {
        _notifyIcon.Visible = false;
        _notifyIcon.ContextMenuStrip?.Dispose();
        _notifyIcon.Dispose();
        _focusIcon.Dispose();
        _procrastinationIcon.Dispose();
        _pausedIcon.Dispose();
    }
}
