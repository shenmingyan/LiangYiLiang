using System;
using System.IO;
using LiangYiLiang.Core;
using Forms = System.Windows.Forms;
using Drawing = System.Drawing;

namespace LiangYiLiang.App.Services;

public sealed class TrayActions
{
    public required Action ToggleLine { get; init; }
    public required Action TakeScreenshot { get; init; }
    public required Action OpenSearch { get; init; }
    public required Action ToggleClipboard { get; init; }
    public required Action ToggleStartup { get; init; }
    public required Action ClearAll { get; init; }
    public required Action OpenSettings { get; init; }
    public required Action OpenDataFolder { get; init; }
    public required Action OpenAbout { get; init; }
    public required Action Exit { get; init; }
    public required Action OpenTrayMenu { get; init; }
    public required Func<int> ItemCount { get; init; }
    public required Func<bool> IsLineVisible { get; init; }
    public required Func<AppSettings> Settings { get; init; }
    public required Func<bool> IsStartupEnabled { get; init; }
}

/// <summary>Native Windows notification-area icon. Right-click opens the custom WPF popup menu.</summary>
public sealed class TrayService : IDisposable
{
    private readonly TrayActions _actions;
    private readonly Forms.NotifyIcon _notifyIcon;
    private readonly Drawing.Icon _icon;
    private DateTime _lastLeftClick = DateTime.MinValue;
    private bool _disposed;

    public TrayService(TrayActions actions)
    {
        _actions = actions;
        var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "app.ico");
        _icon = File.Exists(iconPath) ? new Drawing.Icon(iconPath) : Drawing.SystemIcons.Application;
        _notifyIcon = new Forms.NotifyIcon
        {
            Icon = _icon,
            Text = "LiangYiLiang · 晾衣绳上是空的",
            Visible = true,
            ContextMenuStrip = null,
        };
        _notifyIcon.MouseClick += OnMouseClick;
        UpdateCount(actions.ItemCount());
    }

    public void UpdateCount(int count)
    {
        if (_disposed)
        {
            return;
        }

        _notifyIcon.Text = count == 0
            ? "LiangYiLiang · 晾衣绳上是空的"
            : $"LiangYiLiang · 晾衣绳上有 {count} 项";
    }

    public void ShowBalloon(string text, Forms.ToolTipIcon icon = Forms.ToolTipIcon.Info, string title = "LiangYiLiang")
    {
        if (_disposed)
        {
            return;
        }

        _notifyIcon.ShowBalloonTip(3000, title, text, icon);
    }

    private void OnMouseClick(object? sender, Forms.MouseEventArgs e)
    {
        if (e.Button == Forms.MouseButtons.Right)
        {
            _actions.OpenTrayMenu();
            return;
        }

        if (e.Button != Forms.MouseButtons.Left)
        {
            return;
        }

        var now = DateTime.UtcNow;
        if ((now - _lastLeftClick).TotalMilliseconds < 320)
        {
            return;
        }

        _lastLeftClick = now;
        _actions.ToggleLine();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _notifyIcon.MouseClick -= OnMouseClick;
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        if (!ReferenceEquals(_icon, Drawing.SystemIcons.Application))
        {
            _icon.Dispose();
        }
    }
}
