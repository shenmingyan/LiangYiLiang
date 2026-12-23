using System;
using System.Collections.Generic;

namespace LiangYiLiang.App.Views;

/// <summary>Kinds used by the menu row metadata; kept for compatibility with menu builders.</summary>
public enum OptionPreviewKind
{
    None,
    Line,
    Small,
    Medium,
    Large,
    KeepFit,
    Keep25,
    Keep50,
    Keep100,
    TopEdge,
    Peek,
    Screenshot,
    AutoCopy,
    ClipboardImages,
    ClipboardText,
    ClipboardLinks,
    Sound,
    Startup,
    Hotkey,
    HoverMagnify,
    DataFolder,
    ScreenshotFolder,
}

/// <summary>One row of the macOS-style tray menu / settings panel.</summary>
public sealed class MacMenuEntry
{
    public string Text { get; init; } = "";
    public string? Shortcut { get; init; }
    public bool? IsChecked { get; init; }
    public IReadOnlyList<MacMenuEntry>? Items { get; init; }
    public Action? Invoke { get; init; }
    public OptionPreviewKind Preview { get; init; }
    public string? PreviewCaption { get; init; }
    public bool IsEnabled { get; init; } = true;
    /// <summary>Keep the root menu open after this setting is changed, so several options can be adjusted in one visit.</summary>
    public bool KeepMenuOpen { get; init; }
    public bool IsDanger { get; init; }
    public bool IsHeader { get; init; }
    public bool IsDivider { get; init; }

    public static MacMenuEntry Divider => new() { IsDivider = true };

    public static MacMenuEntry Header(string text) => new() { Text = text, IsHeader = true };
}
