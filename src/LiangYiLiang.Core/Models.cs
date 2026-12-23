using System.Text.Json.Serialization;

namespace LiangYiLiang.Core;

/// <summary>What kind of thing is hanging on the line.</summary>
public enum ItemKind
{
    Screenshot,
    Image,
    Text,
    Link,
}

public enum OcrState
{
    NotApplicable,
    Pending,
    Done,
    Empty,
    Unavailable,
    Failed,
}

/// <summary>One item on the line. Its sort order is its position on the line (oldest first).</summary>
public sealed class LineItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public ItemKind Kind { get; set; }

    /// <summary>Image path relative to the data directory. Never absolute, never on the Desktop.</summary>
    public string? RelativePath { get; set; }

    /// <summary>Text for text items, the normalized URL for link items.</summary>
    public string? Text { get; set; }

    public string? OcrText { get; set; }
    public OcrState OcrState { get; set; } = OcrState.NotApplicable;
    public string? OcrLanguage { get; set; }
    public string ContentHash { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.Now;
    public double TiltDegrees { get; set; }
    public int PixelWidth { get; set; }
    public int PixelHeight { get; set; }

    [JsonIgnore]
    public bool IsImage => Kind is ItemKind.Screenshot or ItemKind.Image;

    [JsonIgnore]
    public string TypeLabel => Kind switch
    {
        ItemKind.Screenshot => "截图",
        ItemKind.Image => "图片",
        ItemKind.Text => "文本",
        ItemKind.Link => "链接",
        _ => "内容",
    };

    [JsonIgnore]
    public string TypeIconGlyph => Kind switch
    {
        ItemKind.Link => "\uE71B",
        ItemKind.Text => "\uE8A5",
        _ => "\uE91B",
    };

    [JsonIgnore]
    public string SearchableText => Kind switch
    {
        ItemKind.Text or ItemKind.Link => Text ?? "",
        _ => OcrText ?? "",
    };

    [JsonIgnore]
    public string KindSearchTerms => Kind switch
    {
        ItemKind.Screenshot => "截图 屏幕截图 screenshot",
        ItemKind.Image => "图片 截图 image picture",
        ItemKind.Text => "文本 文字 text",
        ItemKind.Link => "链接 网址 link url",
        _ => "",
    };

    [JsonIgnore]
    public string DefaultPreview
    {
        get
        {
            if (!IsImage)
            {
                return CollapseWhitespace(Text ?? "");
            }

            if (!string.IsNullOrWhiteSpace(OcrText))
            {
                return CollapseWhitespace(OcrText);
            }

            return OcrState switch
            {
                OcrState.Pending => "正在识别图片中的文字…",
                OcrState.Unavailable => "此电脑未安装可用的 OCR 语言",
                OcrState.Failed => "文字识别失败",
                _ => "未识别到文字",
            };
        }
    }

    [JsonIgnore]
    public string LinkHost
    {
        get
        {
            if (Kind != ItemKind.Link || string.IsNullOrWhiteSpace(Text))
            {
                return "";
            }

            return Uri.TryCreate(Text, UriKind.Absolute, out var uri) ? uri.Host : Text;
        }
    }

    public static string CollapseWhitespace(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return "";
        }

        var builder = new System.Text.StringBuilder(text.Length);
        var pendingSpace = false;
        foreach (var ch in text)
        {
            if (char.IsWhiteSpace(ch))
            {
                pendingSpace = builder.Length > 0;
                continue;
            }

            if (pendingSpace)
            {
                builder.Append(' ');
                pendingSpace = false;
            }

            builder.Append(ch);
        }

        return builder.ToString();
    }
}

/// <summary>User preferences persisted next to the line.</summary>
public sealed class AppSettings
{
    public bool ClipboardWatchEnabled { get; set; } = true;
    public bool OpensFromTopEdge { get; set; } = true;
    public bool PeeksAtNew { get; set; } = true;
    public string Size { get; set; } = "medium";

    /// <summary>0 means "as many as fit"; otherwise 25, 50 or 100.</summary>
    public int KeepOnLine { get; set; }

    public bool Welcomed { get; set; }

    /// <summary>Empty means "no shortcut". Values use the Ctrl+Alt+S form.</summary>
    public string ToggleLineHotkey { get; set; } = "Ctrl+Alt+T";
    public string ScreenshotHotkey { get; set; } = "Ctrl+Alt+S";
    public string SearchHotkey { get; set; } = "Ctrl+Alt+F";

    /// <summary>Empty means the default "Images" folder beside the executable.</summary>
    public string ScreenshotFolder { get; set; } = "";

    public bool ScreenshotsEnabled { get; set; } = true;
    public bool AutoCopyScreenshots { get; set; } = true;
    public bool HoverMagnify { get; set; } = true;
    public bool ClipboardImages { get; set; } = true;
    public bool ClipboardText { get; set; } = true;
    public bool ClipboardLinks { get; set; } = true;
}

public static class SettingsRules
{
    public static readonly string[] Sizes = ["small", "medium", "large"];
    public static readonly int[] KeepChoices = [0, 25, 50, 100];

    public static void Normalize(AppSettings settings, string? dataDirectory = null)
    {
        if (!Sizes.Contains(settings.Size, StringComparer.Ordinal))
        {
            settings.Size = "medium";
        }

        if (!KeepChoices.Contains(settings.KeepOnLine))
        {
            settings.KeepOnLine = 0;
        }

        settings.ToggleLineHotkey = NormalizeHotkey(settings.ToggleLineHotkey, "Ctrl+Alt+T");
        settings.ScreenshotHotkey = NormalizeHotkey(settings.ScreenshotHotkey, "Ctrl+Alt+S");
        settings.SearchHotkey = NormalizeHotkey(settings.SearchHotkey, "Ctrl+Alt+F");
        NormalizeScreenshotFolder(settings, dataDirectory);

        // Older settings only had one master clipboard flag. If that flag was
        // off, start with all three kinds off; new settings can enable any
        // one of them independently.
        if (!settings.ClipboardWatchEnabled
            && settings.ClipboardImages && settings.ClipboardText && settings.ClipboardLinks)
        {
            settings.ClipboardImages = false;
            settings.ClipboardText = false;
            settings.ClipboardLinks = false;
        }

        settings.ClipboardWatchEnabled =
            settings.ClipboardImages || settings.ClipboardText || settings.ClipboardLinks;
    }

    private static string NormalizeHotkey(string? value, string fallback)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return "";
        }

        return HotkeyGesture.TryParse(value, out var gesture) ? gesture.ToDisplayString() : fallback;
    }

    private static void NormalizeScreenshotFolder(AppSettings settings, string? dataDirectory)
    {
        if (string.IsNullOrWhiteSpace(settings.ScreenshotFolder)
            || !ScreenshotFolderRules.TryNormalize(settings.ScreenshotFolder, dataDirectory, out var normalized, out _))
        {
            settings.ScreenshotFolder = "";
            return;
        }

        if (!string.IsNullOrWhiteSpace(dataDirectory))
        {
            var data = Path.GetFullPath(dataDirectory)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var defaultFolder = Path.Combine(data, "Images");
            if (string.Equals(normalized, defaultFolder, StringComparison.OrdinalIgnoreCase))
            {
                settings.ScreenshotFolder = "";
                return;
            }
        }

        settings.ScreenshotFolder = normalized;
    }
}
