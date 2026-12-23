using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using LiangYiLiang.App.Services;
using Microsoft.Win32;

namespace LiangYiLiang.App.Views;

/// <summary>The built-in image viewer used for file associations and the image cards' “打开图片”.</summary>
public partial class ImageViewerWindow : Window
{
    private static readonly string[] SaveExtensions = [".png", ".jpg", ".jpeg", ".bmp", ".tif", ".tiff", ".gif"];

    private string? _pendingPath;
    private bool _promptOpenOnLoad;
    private LoadedImage? _loaded;
    private AnnotationSurface? _surface;
    private string _currentPath = "";
    private List<string> _siblings = [];

    public event Action<string>? EditRequested;

    public ImageViewerWindow(string? initialPath = null, bool promptOpen = false)
    {
        InitializeComponent();
        _pendingPath = initialPath;
        _promptOpenOnLoad = promptOpen;
        Loaded += OnLoaded;
        Closed += OnClosed;
        PreviewKeyDown += OnPreviewKeyDown;
        UpdateNavigationButtons();
        SetImageCommandsEnabled(false);
    }

    /// <summary>Open another file in an already-visible viewer (used when invoked by a file association).</summary>
    public void RequestOpenFile(string path)
    {
        if (!IsLoaded)
        {
            _pendingPath = path;
            return;
        }

        OpenPath(path);
        Activate();
    }

    public void PromptOpenFile()
    {
        if (!IsLoaded)
        {
            _promptOpenOnLoad = true;
            return;
        }

        OpenPicker();
    }

    private void OnLoaded(object? sender, RoutedEventArgs e)
    {
        if (_pendingPath is not null)
        {
            var path = _pendingPath;
            _pendingPath = null;
            OpenPath(path);
        }
        else if (_loaded is null)
        {
            ShowEmpty();
            if (_promptOpenOnLoad)
            {
                _promptOpenOnLoad = false;
                Dispatcher.BeginInvoke(new Action(OpenPicker), DispatcherPriority.ApplicationIdle);
            }
        }
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        DetachSurface();
    }

    private void DetachSurface()
    {
        if (_surface is not null)
        {
            _surface.Changed -= OnSurfaceChanged;
            _surface.DocumentSizeChanged -= OnSurfaceDocumentSizeChanged;
            _surface = null;
        }

        SurfaceHost.Child = null;
    }

    private void ShowEmpty()
    {
        DetachSurface();
        _loaded = null;
        _currentPath = "";
        SurfaceHost.Visibility = Visibility.Collapsed;
        EmptyPanel.Visibility = Visibility.Visible;
        ErrorPanel.Visibility = Visibility.Collapsed;
        Title = "LiangYiLiang 图片查看器";
        InfoText.Text = "";
        HintText.Text = "打开一张图片开始查看。支持系统能解码的常见图片格式和 GIF 等动图。";
        SetImageCommandsEnabled(false);
        UpdateNavigationButtons();
    }

    private void ShowError(string message, string? pathForTitle = null)
    {
        DetachSurface();
        _loaded = null;
        SurfaceHost.Visibility = Visibility.Collapsed;
        EmptyPanel.Visibility = Visibility.Collapsed;
        ErrorPanel.Visibility = Visibility.Visible;
        ErrorText.Text = message;
        InfoText.Text = "";
        Title = pathForTitle is null
            ? "LiangYiLiang 图片查看器"
            : Path.GetFileName(pathForTitle) + " · LiangYiLiang 图片查看器";
        HintText.Text = "可以点“打开其他图片…”换一张；也可以回到图片卡片右键“打开图片”。";
        SetImageCommandsEnabled(false);
        UpdateNavigationButtons();
    }

    private void SetImageCommandsEnabled(bool enabled)
    {
        ZoomOutButton.IsEnabled = enabled;
        ZoomInButton.IsEnabled = enabled;
        ZoomFitButton.IsEnabled = enabled;
        Zoom100Button.IsEnabled = enabled;
        EditButton.IsEnabled = enabled && _surface?.IsAnimated != true;
        SaveAsButton.IsEnabled = enabled;
        PrintButton.IsEnabled = enabled;
    }

    private void UpdateNavigationButtons()
    {
        PreviousButton.IsEnabled = _siblings.Count > 1;
        NextButton.IsEnabled = _siblings.Count > 1;
    }

    private void BuildSiblings(string fullPath)
    {
        var directory = Path.GetDirectoryName(fullPath);
        _siblings = [];
        if (!string.IsNullOrEmpty(directory))
        {
            try
            {
                _siblings = Directory.EnumerateFiles(directory)
                    .Where(ImageViewerRegistration.IsImagePath)
                    .OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(path => path, StringComparer.OrdinalIgnoreCase)
                    .ToList();
            }
            catch (Exception)
            {
                _siblings = [];
            }
        }

        if (!_siblings.Contains(fullPath, StringComparer.OrdinalIgnoreCase))
        {
            _siblings.Insert(0, fullPath);
        }

        UpdateNavigationButtons();
    }

    private void OpenPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        string fullPath;
        try
        {
            fullPath = Path.GetFullPath(path);
        }
        catch (Exception ex)
        {
            ShowError("这个路径无法打开。\n" + ex.Message);
            return;
        }

        _currentPath = fullPath;
        BuildSiblings(fullPath);
        if (!File.Exists(fullPath))
        {
            ShowError("找不到文件：\n" + fullPath, fullPath);
            return;
        }

        try
        {
            var loaded = ImageViewerLoader.Load(fullPath);
            DetachSurface();
            _loaded = loaded;
            _surface = new AnnotationSurface(loaded.Frames, loaded.Delays);
            _surface.Changed += OnSurfaceChanged;
            _surface.DocumentSizeChanged += OnSurfaceDocumentSizeChanged;
            _surface.SetTool(AnnotationTool.None);
            SurfaceHost.Child = _surface;
            SurfaceHost.Visibility = Visibility.Visible;
            EmptyPanel.Visibility = Visibility.Collapsed;
            ErrorPanel.Visibility = Visibility.Collapsed;
            Title = Path.GetFileName(fullPath) + " · LiangYiLiang 图片查看器";
            HintText.Text = "滚轮缩放 · 点“编辑”进入内置标注器，可裁剪、旋转、翻转、标注 · 另存为可保留原图";
            SetImageCommandsEnabled(true);
            UpdateInfo();
            Dispatcher.BeginInvoke(new Action(FitToWindow), DispatcherPriority.Loaded);
        }
        catch (Exception ex)
        {
            ShowError(ex.Message, fullPath);
        }
    }

    private void FitToWindow()
    {
        if (_surface is null)
        {
            return;
        }

        var width = Math.Max(120, Scroll.ActualWidth - 34);
        var height = Math.Max(90, Scroll.ActualHeight - 34);
        _surface.Fit(width, height);
        UpdateInfo();
    }

    private void ZoomBy(double factor)
    {
        if (_surface is null)
        {
            return;
        }

        var hRatio = Scroll.ScrollableWidth > 0 ? Scroll.HorizontalOffset / Scroll.ScrollableWidth : 0.5;
        var vRatio = Scroll.ScrollableHeight > 0 ? Scroll.VerticalOffset / Scroll.ScrollableHeight : 0.5;
        _surface.SetZoom(_surface.Zoom * factor);
        Dispatcher.BeginInvoke(new Action(() =>
        {
            Scroll.ScrollToHorizontalOffset(hRatio * Scroll.ScrollableWidth);
            Scroll.ScrollToVerticalOffset(vRatio * Scroll.ScrollableHeight);
            UpdateInfo();
        }), DispatcherPriority.Loaded);
    }

    private void UpdateInfo()
    {
        if (_surface is null || _loaded is null)
        {
            InfoText.Text = "";
            return;
        }

        var parts = new List<string>
        {
            $"{_surface.ImageWidth} × {_surface.ImageHeight}",
            _loaded.FormatLabel,
            ImageViewerLoader.FormatSize(_loaded.FileSize),
        };
        if (_surface.IsAnimated)
        {
            parts.Add($"动图 {_surface.FrameCount} 帧");
        }

        parts.Add($"缩放 {_surface.Zoom * 100:0}%");
        InfoText.Text = string.Join(" · ", parts);
    }

    private void OnSurfaceChanged()
    {
        UpdateInfo();
    }

    private void OnSurfaceDocumentSizeChanged()
    {
        UpdateInfo();
        Dispatcher.BeginInvoke(new Action(FitToWindow), DispatcherPriority.Loaded);
    }

    private void OpenPicker()
    {
        var dialog = new OpenFileDialog
        {
            Title = "打开图片",
            Filter = ImageViewerRegistration.FileDialogFilter,
            CheckFileExists = true,
            Multiselect = false,
        };
        if (dialog.ShowDialog(this) == true)
        {
            OpenPath(dialog.FileName);
        }
    }

    private void EmptyOpen_Click(object sender, RoutedEventArgs e) => OpenPicker();
    private void ErrorOpen_Click(object sender, RoutedEventArgs e) => OpenPicker();

    private void Edit_Click(object sender, RoutedEventArgs e)
    {
        if (_surface is null || string.IsNullOrEmpty(_currentPath))
        {
            return;
        }

        if (_surface.IsAnimated)
        {
            MessageBox.Show(this, "动图可以在查看器里播放，但编辑会只处理第一帧；请先另存为静态图片，或使用其他查看器的编辑功能。",
                "编辑图片", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        EditRequested?.Invoke(_currentPath);
    }

    /// <summary>Called after the built-in annotation editor closes so any overwritten file is refreshed.</summary>
    public void ReloadCurrent()
    {
        if (IsLoaded && !string.IsNullOrEmpty(_currentPath) && File.Exists(_currentPath))
        {
            OpenPath(_currentPath);
        }
    }

    private void StepImage(int delta)
    {
        if (_siblings.Count <= 1 || string.IsNullOrEmpty(_currentPath))
        {
            return;
        }

        var index = _siblings.FindIndex(path => string.Equals(path, _currentPath, StringComparison.OrdinalIgnoreCase));
        if (index < 0)
        {
            index = 0;
        }

        var next = _siblings[(index + delta + _siblings.Count) % _siblings.Count];
        if (File.Exists(next))
        {
            OpenPath(next);
        }
    }

    private void Previous_Click(object sender, RoutedEventArgs e) => StepImage(-1);
    private void Next_Click(object sender, RoutedEventArgs e) => StepImage(1);

    private void ZoomOut_Click(object sender, RoutedEventArgs e) => ZoomBy(1 / 1.25);
    private void ZoomIn_Click(object sender, RoutedEventArgs e) => ZoomBy(1.25);
    private void ZoomFit_Click(object sender, RoutedEventArgs e) => FitToWindow();

    private void Zoom100_Click(object sender, RoutedEventArgs e)
    {
        if (_surface is null)
        {
            return;
        }

        _surface.SetZoom(1.0);
        UpdateInfo();
        Dispatcher.BeginInvoke(new Action(() =>
        {
            Scroll.ScrollToHorizontalOffset(0);
            Scroll.ScrollToVerticalOffset(0);
        }), DispatcherPriority.Loaded);
    }

    private void Scroll_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (_surface is null || e.Delta == 0)
        {
            return;
        }

        ZoomBy(e.Delta > 0 ? 1.15 : 1 / 1.15);
        e.Handled = true;
    }

    private void SaveAs_Click(object sender, RoutedEventArgs e)
    {
        if (_surface is null || _loaded is null)
        {
            return;
        }

        var originalExtension = Path.GetExtension(_currentPath).ToLowerInvariant();
        var dialog = new SaveFileDialog
        {
            Title = "另存为",
            FileName = Path.GetFileNameWithoutExtension(_currentPath) + (_surface.HasChanges ? "-已编辑" : "-副本"),
            Filter = "PNG 图片|*.png|JPEG 图片|*.jpg;*.jpeg|BMP 图片|*.bmp|TIFF 图片|*.tif;*.tiff|GIF 图片|*.gif",
            AddExtension = true,
            OverwritePrompt = true,
            FilterIndex = originalExtension switch
            {
                ".jpg" or ".jpeg" => 2,
                ".bmp" => 3,
                ".tif" or ".tiff" => 4,
                ".gif" => 5,
                _ => 1,
            },
        };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        var destination = Path.GetFullPath(dialog.FileName);
        if (string.Equals(destination, _currentPath, StringComparison.OrdinalIgnoreCase))
        {
            MessageBox.Show(this, "“另存为”不会直接覆盖正在查看的原图。请换一个文件名；需要覆盖原图时请从卡片进入标注器。",
                "另存为", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var extension = Path.GetExtension(destination).ToLowerInvariant();
        if (!SaveExtensions.Contains(extension))
        {
            destination = Path.ChangeExtension(destination, ".png");
            extension = ".png";
        }

        try
        {
            if (!_surface.HasChanges
                && string.Equals(extension, originalExtension, StringComparison.OrdinalIgnoreCase))
            {
                File.Copy(_currentPath, destination, overwrite: true);
            }
            else
            {
                var bitmap = ImageCodec.Decode(_surface.RenderFinalPng());
                SaveBitmap(bitmap, destination, extension);
            }

            HintText.Text = "已另存为：" + destination;
        }
        catch (Exception ex)
        {
            AppLog.Error("Could not save a copy of an image.", ex);
            MessageBox.Show(this, "另存为失败：\n" + ex.Message, "另存为", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private static void SaveBitmap(BitmapSource bitmap, string destination, string extension)
    {
        BitmapEncoder encoder = extension switch
        {
            ".jpg" or ".jpeg" => new JpegBitmapEncoder { QualityLevel = 92 },
            ".bmp" => new BmpBitmapEncoder(),
            ".tif" or ".tiff" => new TiffBitmapEncoder(),
            ".gif" => new GifBitmapEncoder(),
            _ => new PngBitmapEncoder(),
        };
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(destination);
        encoder.Save(stream);
    }

    private void Print_Click(object sender, RoutedEventArgs e)
    {
        if (_surface is null)
        {
            return;
        }

        try
        {
            var dialog = new PrintDialog();
            if (dialog.ShowDialog() != true)
            {
                return;
            }

            var bitmap = ImageCodec.Decode(_surface.RenderFinalPng());
            var areaWidth = dialog.PrintableAreaWidth;
            var areaHeight = dialog.PrintableAreaHeight;
            var scale = Math.Min(areaWidth / bitmap.PixelWidth, areaHeight / bitmap.PixelHeight);
            var width = bitmap.PixelWidth * scale;
            var height = bitmap.PixelHeight * scale;
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, areaWidth, areaHeight));
                dc.DrawImage(bitmap, new Rect((areaWidth - width) / 2, (areaHeight - height) / 2, width, height));
            }

            dialog.PrintVisual(visual, Path.GetFileName(_currentPath));
            HintText.Text = "已发送到打印机：" + Path.GetFileName(_currentPath);
        }
        catch (Exception ex)
        {
            AppLog.Error("Could not print an image from the viewer.", ex);
            MessageBox.Show(this, "打印失败：\n" + ex.Message, "打印", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers == ModifierKeys.Control)
        {
            if (e.Key == Key.E)
            {
                Edit_Click(this, new RoutedEventArgs());
                e.Handled = true;
            }
            else if (e.Key == Key.S)
            {
                SaveAs_Click(this, new RoutedEventArgs());
                e.Handled = true;
            }
            else if (e.Key == Key.P)
            {
                Print_Click(this, new RoutedEventArgs());
                e.Handled = true;
            }
        }
    }
}
