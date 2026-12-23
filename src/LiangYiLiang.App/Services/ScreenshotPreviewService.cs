using System;
using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;
using LiangYiLiang.App.Views;

namespace LiangYiLiang.App.Services;

/// <summary>Shows the real screenshot image, scaled down and centred on the primary screen.</summary>
public sealed class ScreenshotPreviewService : IDisposable
{
    private const double ChromeSize = 46; // 16px outer margin + 6px card padding + 1px border on each side
    private ScreenshotPreviewWindow? _window;
    private bool _disposed;

    public void Show(string imagePath)
    {
        if (_disposed || string.IsNullOrWhiteSpace(imagePath) || !File.Exists(imagePath))
        {
            Hide();
            return;
        }

        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
            image.UriSource = new Uri(imagePath, UriKind.Absolute);
            image.EndInit();
            image.Freeze();
            if (image.PixelWidth <= 0 || image.PixelHeight <= 0)
            {
                Hide();
                return;
            }

            var area = SystemParameters.WorkArea;
            var maxWidth = Math.Min(580, Math.Max(240, area.Width * 0.62));
            var maxHeight = Math.Min(420, Math.Max(180, area.Height * 0.56));
            var scale = Math.Min(maxWidth / image.PixelWidth, maxHeight / image.PixelHeight);
            if (scale > 1)
            {
                scale = 1;
            }

            var width = Math.Max(100, image.PixelWidth * scale);
            var height = Math.Max(70, image.PixelHeight * scale);
            _window ??= new ScreenshotPreviewWindow { ShowActivated = false };
            _window.Width = width + ChromeSize;
            _window.Height = height + ChromeSize;
            _window.SetImage(image);
            _window.Left = Math.Round(area.Left + (area.Width - _window.Width) / 2);
            _window.Top = Math.Round(area.Top + (area.Height - _window.Height) / 2);
            if (!_window.IsVisible)
            {
                _window.Show();
            }
        }
        catch (Exception)
        {
            Hide();
        }
    }

    public void Hide()
    {
        if (_window is { IsVisible: true })
        {
            _window.Hide();
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_window is not null)
        {
            _window.Close();
            _window = null;
        }
    }
}
