using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using LiangYiLiang.App.Interop;
using LiangYiLiang.App.Services;
using LiangYiLiang.Core;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace LiangYiLiang.App.Views;

/// <summary>Offline search over OCR text, copied text and links.</summary>
public partial class SearchPalette : Window
{
    private readonly LineController _controller;
    private IReadOnlyList<SearchHit> _hits = [];
    private bool _allowClose;
    private bool _refreshing;

    private static readonly Brush NormalInk = Frozen(0x20, 0x30, 0x2F);
    private static readonly Brush MutedInk = Frozen(0x70, 0x81, 0x7C);
    private static readonly Brush HighlightInk = Frozen(0x9A, 0x48, 0x22);
    private static readonly Brush HighlightBackground = Frozen(0x4D, 0xF2, 0xBF, 0x8D);
    private static readonly Brush HoverBackground = Frozen(0xED, 0xF3, 0xEF);
    private static readonly Brush Transparent = Brushes.Transparent;

    public SearchPalette(LineController controller)
    {
        _controller = controller;
        InitializeComponent();
        _controller.ItemsChanged += OnItemsChanged;
        PreviewKeyDown += OnPreviewKeyDown;
        Deactivated += (_, _) => ClosePalette();
        Closing += OnClosing;
        QueryBox.TextChanged += (_, _) =>
        {
            Placeholder.Visibility = string.IsNullOrEmpty(QueryBox.Text) ? Visibility.Visible : Visibility.Collapsed;
            if (IsLoaded)
            {
                Refresh();
            }
        };
    }

    /// <summary>Raised every time the palette hides, so the line can release its overlay hold.</summary>
    public event Action? Dismissed;

    public void Open()
    {
        QueryBox.Text = "";
        Refresh();
        if (!IsVisible)
        {
            Show();
        }

        PositionUnderLine();
        Activate();
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (!IsVisible)
            {
                return;
            }

            Activate();
            QueryBox.Focus();
            Keyboard.Focus(QueryBox);
            QueryBox.SelectAll();
        }), DispatcherPriority.Input);
    }

    public void ClosePermanently()
    {
        _allowClose = true;
        _controller.ItemsChanged -= OnItemsChanged;
        Close();
    }

    /// <summary>Renders the real palette content off-screen for the diagnostics command and visual regression checks.</summary>
    internal BitmapSource RenderPreview(string query, double width)
    {
        QueryBox.Text = query;
        Refresh();
        Surface.Width = width;
        Surface.Measure(new Size(width, double.PositiveInfinity));
        Surface.Arrange(new Rect(0, 0, width, Surface.DesiredSize.Height));
        Surface.UpdateLayout();
        var pixelWidth = Math.Max(1, (int)Math.Ceiling(Surface.ActualWidth));
        var pixelHeight = Math.Max(1, (int)Math.Ceiling(Surface.ActualHeight));
        var bitmap = new RenderTargetBitmap(pixelWidth, pixelHeight, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(Surface);
        bitmap.Freeze();
        return bitmap;
    }

    /// <summary>Hide from a global shortcut or tray action without closing the reusable window.</summary>
    public void Dismiss()
    {
        ClosePalette();
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (_allowClose)
        {
            return;
        }

        e.Cancel = true;
        ClosePalette();
    }

    private void ClosePalette()
    {
        if (!IsVisible)
        {
            return;
        }

        Hide();
        Dismissed?.Invoke();
    }

    private void PositionUnderLine()
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero)
        {
            return;
        }

        var screen = Forms.Screen.FromPoint(Forms.Cursor.Position) ?? Forms.Screen.PrimaryScreen;
        if (screen is null)
        {
            return;
        }

        var work = screen.WorkingArea;
        var dpi = VisualTreeHelper.GetDpi(this);
        var widthPx = (int)Math.Round(Width * (dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1));
        var x = work.Left + Math.Max(0, (work.Width - widthPx) / 2);
        var y = work.Top + (int)Math.Round(78 * (dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1));
        NativeMethods.SetWindowPos(handle, NativeMethods.HwndTopmost, x, y, 0, 0,
            NativeMethods.SwpNoActivate | NativeMethods.SwpNoSize);
    }

    private void OnItemsChanged()
    {
        if (!IsVisible)
        {
            return;
        }

        Dispatcher.BeginInvoke(new Action(Refresh), DispatcherPriority.Background);
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            ClosePalette();
            e.Handled = true;
        }
        else if (e.Key == Key.Enter && _hits.Count > 0)
        {
            CopyHit(_hits[0]);
            e.Handled = true;
        }
    }

    private void Refresh()
    {
        if (_refreshing || ResultsPanel is null)
        {
            return;
        }

        _refreshing = true;
        try
        {
            var query = QueryBox.Text ?? "";
            Placeholder.Visibility = string.IsNullOrEmpty(query) ? Visibility.Visible : Visibility.Collapsed;
            _hits = SearchService.Search(_controller.Items, query);
            ResultsPanel.Children.Clear();

            var total = _controller.Items.Count;
            if (total == 0)
            {
                CountText.Text = "晾衣绳上是空的";
            }
            else if (string.IsNullOrWhiteSpace(query))
            {
                CountText.Text = $"晾衣绳上有 {total} 项 · 输入关键词开始搜索";
            }
            else
            {
                CountText.Text = _hits.Count == 0 ? "没有找到匹配的内容" : $"找到 {_hits.Count} 项";
            }

            OcrText.Text = _controller.IsOcrAvailable
                ? "OCR · " + _controller.OcrLanguageSummary
                : "OCR 不可用";
            OcrText.ToolTip = _controller.IsOcrAvailable
                ? "已安装的 Windows OCR 语言：" + string.Join("、", _controller.InstalledOcrLanguages)
                : "请到 Windows 设置 → 时间和语言 → 语言和区域，为语言安装“光学字符识别”功能。";

            if (total == 0)
            {
                ResultsPanel.Children.Add(CreateMessage("\uE721", "晾衣绳上还没有内容",
                    "复制文字、链接、图片，或按 Ctrl+Alt+S 截一张图。它们会出现在这里，并可被搜索。"));
            }
            else if (_hits.Count == 0)
            {
                ResultsPanel.Children.Add(CreateMessage("\uE721", "没有找到匹配的内容",
                    "试试更短的关键词。截图刚挂上时 OCR 可能还在识别，稍等片刻结果会出现。"));
            }
            else
            {
                foreach (var hit in _hits)
                {
                    ResultsPanel.Children.Add(CreateResultRow(hit, query));
                }
            }

            ResultScroll.ScrollToTop();
        }
        finally
        {
            _refreshing = false;
        }
    }

    private static FrameworkElement CreateMessage(string glyph, string title, string body)
    {
        var panel = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(22, 30, 22, 32) };
        panel.Children.Add(new TextBlock
        {
            Text = glyph, FontFamily = (FontFamily)System.Windows.Application.Current.FindResource("IconFont"),
            FontSize = 28, Foreground = Frozen(0xB5, 0xC2, 0xBD), HorizontalAlignment = HorizontalAlignment.Center,
        });
        panel.Children.Add(new TextBlock
        {
            Text = title, FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = NormalInk,
            HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 11, 0, 0),
        });
        panel.Children.Add(new TextBlock
        {
            Text = body, FontSize = 12, Foreground = MutedInk, TextWrapping = TextWrapping.Wrap,
            TextAlignment = TextAlignment.Center, MaxWidth = 380, Margin = new Thickness(0, 7, 0, 0), LineHeight = 19,
        });
        return panel;
    }

    private Border CreateResultRow(SearchHit hit, string query)
    {
        var item = hit.Item;
        Brush iconBackground;
        Brush iconForeground;
        switch (item.Kind)
        {
            case ItemKind.Link:
                iconBackground = Frozen(0xD9, 0xE7, 0xF2);
                iconForeground = Frozen(0x2F, 0x69, 0x8E);
                break;
            case ItemKind.Text:
                iconBackground = Frozen(0xF7, 0xE8, 0xD7);
                iconForeground = Frozen(0x9A, 0x5F, 0x34);
                break;
            default:
                iconBackground = Frozen(0xFA, 0xE3, 0xD7);
                iconForeground = Frozen(0xB2, 0x59, 0x33);
                break;
        }

        var badge = new Border
        {
            Width = 38, Height = 38, CornerRadius = new CornerRadius(11), Background = iconBackground,
            VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 1, 11, 0),
            Child = new TextBlock
            {
                Text = item.TypeIconGlyph, FontFamily = (FontFamily)System.Windows.Application.Current.FindResource("IconFont"),
                FontSize = 16, Foreground = iconForeground, HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        };

        var textColumn = new StackPanel();
        var meta = new StackPanel { Orientation = Orientation.Horizontal };
        meta.Children.Add(new TextBlock
        {
            Text = item.TypeLabel, FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = iconForeground,
        });
        meta.Children.Add(new TextBlock
        {
            Text = "  ·  " + item.CreatedAt.ToLocalTime().ToString("MM-dd HH:mm"),
            FontSize = 11, Foreground = MutedInk,
        });
        var ocrNote = OcrStatus(item);
        if (ocrNote.Length > 0)
        {
            meta.Children.Add(new TextBlock { Text = "  ·  " + ocrNote, FontSize = 11, Foreground = MutedInk });
        }

        textColumn.Children.Add(meta);
        var snippet = BuildSnippet(hit.Snippet, query);
        snippet.Margin = new Thickness(0, 4, 0, 0);
        textColumn.Children.Add(snippet);

        var copyHint = new TextBlock
        {
            Text = "复制", FontSize = 10.5, Foreground = Frozen(0x97, 0xA5, 0xA0),
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 2, 0),
        };

        var layout = new Grid();
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(badge, 0);
        Grid.SetColumn(textColumn, 1);
        Grid.SetColumn(copyHint, 2);
        layout.Children.Add(badge);
        layout.Children.Add(textColumn);
        layout.Children.Add(copyHint);
        layout.IsHitTestVisible = false;

        var row = new Border
        {
            Background = Transparent,
            CornerRadius = new CornerRadius(11),
            Padding = new Thickness(10, 8, 10, 8),
            Margin = new Thickness(0, 0, 0, 2),
            Cursor = Cursors.Hand,
            Child = layout,
            ToolTip = "单击复制到剪贴板",
        };
        row.MouseEnter += (_, _) => row.Background = HoverBackground;
        row.MouseLeave += (_, _) => row.Background = Transparent;
        row.MouseLeftButtonUp += (_, e) =>
        {
            CopyHit(hit);
            e.Handled = true;
        };
        return row;
    }

    private void CopyHit(SearchHit hit)
    {
        if (_controller.CopyItem(hit.Item.Id))
        {
            ClosePalette();
        }
        else
        {
            CountText.Text = "复制失败：剪贴板可能正被其他程序占用，请稍后再试。";
        }
    }

    private static string OcrStatus(LineItem item)
    {
        if (!item.IsImage)
        {
            return "";
        }

        return item.OcrState switch
        {
            OcrState.Pending => "OCR 识别中",
            OcrState.Empty => "未识别到文字",
            OcrState.Unavailable => "OCR 不可用",
            OcrState.Failed => "OCR 失败",
            _ => "",
        };
    }

    private static TextBlock BuildSnippet(string text, string query)
    {
        var block = new TextBlock
        {
            FontSize = 13.5, Foreground = NormalInk, TextWrapping = TextWrapping.Wrap,
            TextTrimming = TextTrimming.CharacterEllipsis, LineHeight = 20, MaxHeight = 43,
        };
        var tokens = (query ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase).OrderByDescending(token => token.Length).ToArray();
        if (tokens.Length == 0 || string.IsNullOrEmpty(text))
        {
            block.Inlines.Add(new Run(text ?? ""));
            return block;
        }

        var position = 0;
        while (position < text.Length)
        {
            var next = -1;
            var length = 0;
            foreach (var token in tokens)
            {
                var index = text.IndexOf(token, position, StringComparison.OrdinalIgnoreCase);
                if (index >= 0 && (next < 0 || index < next))
                {
                    next = index;
                    length = token.Length;
                }
            }

            if (next < 0)
            {
                block.Inlines.Add(new Run(text[position..]));
                break;
            }

            if (next > position)
            {
                block.Inlines.Add(new Run(text[position..next]));
            }

            block.Inlines.Add(new Run(text.Substring(next, length))
            {
                Foreground = HighlightInk, Background = HighlightBackground, FontWeight = FontWeights.SemiBold,
            });
            position = next + length;
        }

        return block;
    }

    private static Brush Frozen(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    private static Brush Frozen(byte a, byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
        brush.Freeze();
        return brush;
    }
}
