using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using LiangYiLiang.App.Services;
using LiangYiLiang.Core;

namespace LiangYiLiang.App.Views;

/// <summary>Offline editor for rectangles, ellipses, arrows, freehand strokes, text and cropping.</summary>
public partial class AnnotationWindow : Window
{
    private static readonly (string Name, Color Value)[] Palette =
    [
        ("红色", Color.FromRgb(255, 84, 72)),
        ("橙色", Color.FromRgb(255, 152, 67)),
        ("黄色", Color.FromRgb(255, 210, 59)),
        ("绿色", Color.FromRgb(49, 196, 141)),
        ("蓝色", Color.FromRgb(59, 130, 246)),
        ("白色", Color.FromRgb(255, 255, 255)),
        ("黑色", Color.FromRgb(24, 33, 31)),
    ];

    private readonly LineController _controller;
    private readonly string _itemId;
    private readonly ItemKind _itemKind;
    private readonly string _imagePath;
    private readonly AnnotationSurface _surface;
    private readonly List<ToggleButton> _toolButtons;
    private readonly Dictionary<Color, Border> _swatches = [];
    private bool _ready;
    private bool _saved;
    private bool _saving;

    /// <summary>Id of the new card created by “保存”; null when the original was overwritten or nothing was saved.</summary>
    public string? CreatedItemId { get; private set; }

    public AnnotationWindow(LineController controller, LineItem item)
    {
        _controller = controller;
        _itemId = item.Id;
        _itemKind = item.Kind;
        InitializeComponent();
        var path = controller.GetImagePath(item) ?? throw new InvalidOperationException("图片文件不存在。");
        _imagePath = path;
        var image = ImageCodec.LoadFull(path);
        _surface = new AnnotationSurface(image);
        _surface.Changed += OnSurfaceChanged;
        _surface.TextRequested += OnTextRequested;
        _surface.DocumentSizeChanged += FitSurface;
        SurfaceHost.Child = _surface;

        _toolButtons = [RectTool, EllipseTool, ArrowTool, BrushTool, TextTool, CropTool];
        BuildSwatches();
        SelectColor(Palette[0].Value);
        _surface.SetThicknessLevel(1);
        _surface.SetTool(AnnotationTool.Rectangle);
        _ready = true;
        UpdateHint();
        UpdateButtons();
        CropRatioPanel.Visibility = Visibility.Collapsed;

        Loaded += (_, _) => Dispatcher.BeginInvoke(new Action(FitSurface), System.Windows.Threading.DispatcherPriority.Loaded);
        PreviewKeyDown += OnPreviewKeyDown;
        Closing += OnClosing;
    }

    private void BuildSwatches()
    {
        foreach (var (name, color) in Palette)
        {
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            var dot = new Ellipse
            {
                Fill = brush,
                Stroke = new SolidColorBrush(Color.FromArgb(90, 40, 55, 52)),
                StrokeThickness = 0.8,
            };
            var ring = new Border
            {
                Width = 26, Height = 26, CornerRadius = new CornerRadius(13), Padding = new Thickness(2),
                BorderThickness = new Thickness(2), BorderBrush = Brushes.Transparent,
                Background = Brushes.White, Margin = new Thickness(2, 0, 2, 0), Cursor = Cursors.Hand,
                Child = dot, ToolTip = name, Tag = color,
            };
            ring.MouseLeftButtonDown += (_, e) =>
            {
                SelectColor(color);
                e.Handled = true;
            };
            _swatches[color] = ring;
            ColorPanel.Children.Add(ring);
        }
    }

    private void SelectColor(Color color)
    {
        _surface.SetColor(color);
        foreach (var pair in _swatches)
        {
            pair.Value.BorderBrush = pair.Key == color
                ? new SolidColorBrush(Color.FromRgb(28, 107, 102))
                : Brushes.Transparent;
        }
    }

    private void FitSurface()
    {
        if (!_ready)
        {
            return;
        }

        _surface.Fit(Math.Max(120, ViewportHost.ActualWidth - 10), Math.Max(100, ViewportHost.ActualHeight - 10));
    }

    private void ViewportHost_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_ready)
        {
            FitSurface();
        }
    }

    private void Tool_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not ToggleButton button || button.Tag is not string tag
            || !Enum.TryParse<AnnotationTool>(tag, out var tool))
        {
            return;
        }

        _surface.SetTool(tool);
        foreach (var item in _toolButtons)
        {
            item.IsChecked = ReferenceEquals(item, button);
        }

        CropRatioPanel.Visibility = tool == AnnotationTool.Crop ? Visibility.Visible : Visibility.Collapsed;
        UpdateHint();
    }

    private void CropRatio_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready || _surface is null)
        {
            return;
        }

        if (CropRatioBox.SelectedItem is ComboBoxItem { Tag: string tag }
            && TryParseAspect(tag, out var ratio))
        {
            _surface.SetCropAspectRatio(ratio);
        }
        else
        {
            _surface.SetCropAspectRatio(null);
        }
    }

    private static bool TryParseAspect(string tag, out double ratio)
    {
        ratio = 0;
        var parts = tag.Split(':', StringSplitOptions.TrimEntries);
        if (parts.Length == 2
            && double.TryParse(parts[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var width)
            && double.TryParse(parts[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var height)
            && width > 0 && height > 0)
        {
            ratio = width / height;
            return true;
        }

        return false;
    }

    private void OpenOtherViewer_Click(object sender, RoutedEventArgs e)
    {
        OtherViewerLauncher.Show(_imagePath, this);
    }

    private void RotateLeft_Click(object sender, RoutedEventArgs e)
    {
        _surface.Rotate90(clockwise: false);
    }

    private void RotateRight_Click(object sender, RoutedEventArgs e)
    {
        _surface.Rotate90(clockwise: true);
    }

    private void Flip_Click(object sender, RoutedEventArgs e)
    {
        _surface.FlipHorizontal();
    }

    private void ThicknessBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready)
        {
            return;
        }

        _surface.SetThicknessLevel(ThicknessBox.SelectedIndex);
    }

    private void UpdateHint()
    {
        if (HintText is null)
        {
            return;
        }

        HintText.Text = _surface.Tool switch
        {
            AnnotationTool.Rectangle => "当前工具：矩形 — 按住左键拖动绘制，松开完成。",
            AnnotationTool.Ellipse => "当前工具：椭圆 — 按住左键拖动绘制，松开完成。",
            AnnotationTool.Arrow => "当前工具：箭头 — 从起点拖到终点，松开完成。",
            AnnotationTool.Brush => "当前工具：画笔 — 按住左键自由绘制。",
            AnnotationTool.Text => "当前工具：文字 — 点击图片上的位置，输入文字后添加。",
            AnnotationTool.Crop => "当前工具：裁剪 — 拖动框选保留区域，松开后立即裁剪（可撤销）。",
            _ => "",
        };
    }

    private void OnSurfaceChanged()
    {
        UpdateButtons();
    }

    private void UpdateButtons()
    {
        if (UndoButton is null)
        {
            return;
        }

        UndoButton.IsEnabled = _surface.CanUndo;
        ClearButton.IsEnabled = _surface.OperationCount > 0;
        ChangeSummary.Text = _surface.HasChanges ? "有未保存的修改" : "尚未修改";
    }

    private void OnTextRequested(Point imagePoint)
    {
        var dialog = new TextInputDialog { Owner = this };
        if (dialog.ShowDialog() == true)
        {
            _surface.AddText(imagePoint, dialog.ResultText);
        }

        Focus();
    }

    private void Undo_Click(object sender, RoutedEventArgs e)
    {
        _surface.Undo();
    }

    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        _surface.ClearAnnotations();
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Z && Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            if (_surface.Undo())
            {
                e.Handled = true;
            }
        }
        else if (e.Key == Key.Escape)
        {
            if (_surface.CancelLive())
            {
                e.Handled = true;
            }
            else
            {
                Close();
                e.Handled = true;
            }
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (_saving)
        {
            return;
        }

        _saving = true;
        try
        {
            var png = _surface.RenderFinalPng();
            if (_controller.SaveAnnotatedImage(_itemId, png, _surface.ImageWidth, _surface.ImageHeight))
            {
                _saved = true;
                DialogResult = true;
                return;
            }

            MessageBox.Show(this, "保存标注时出错，原图没有改变。请检查数据目录的可用空间后重试。",
                "标注图片", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        catch (Exception ex)
        {
            AppLog.Error("Could not render annotated image.", ex);
            MessageBox.Show(this, "无法保存标注结果：\n" + ex.Message, "标注图片", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            _saving = false;
        }
    }

    private void SaveNew_Click(object sender, RoutedEventArgs e)
    {
        if (_saving)
        {
            return;
        }

        if (!_surface.HasChanges)
        {
            MessageBox.Show(this, "还没有标注或裁剪，不需要保存新图片。原图没有改变。", "标注图片",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        _saving = true;
        try
        {
            var png = _surface.RenderFinalPng();
            var bitmap = ImageCodec.Decode(png);
            var kind = _itemKind == ItemKind.Screenshot ? ItemKind.Screenshot : ItemKind.Image;
            var created = _controller.AddImage(bitmap, kind, dedupe: false);
            if (created is not null)
            {
                CreatedItemId = created.Id;
                _saved = true;
                DialogResult = true;
                return;
            }

            MessageBox.Show(this, "保存为新图片时出错，原图没有改变。请检查数据文件夹的可用空间后重试。",
                "标注图片", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        catch (Exception ex)
        {
            AppLog.Error("Could not render annotated image as a new item.", ex);
            MessageBox.Show(this, "无法保存为新图片：\n" + ex.Message, "标注图片", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            _saving = false;
        }
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (_saved || !_surface.HasChanges)
        {
            return;
        }

        var result = MessageBox.Show(this, "还有未保存的标注，确定放弃吗？", "标注图片",
            MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        if (result != MessageBoxResult.Yes)
        {
            e.Cancel = true;
        }
    }
}
