using System;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using LiangYiLiang.App.Interop;

namespace LiangYiLiang.App.Views;

/// <summary>A click-through, non-activating preview of a screenshot card shown at the centre of the screen.</summary>
public partial class ScreenshotPreviewWindow : Window
{
    public ScreenshotPreviewWindow()
    {
        InitializeComponent();
        SourceInitialized += (_, _) =>
        {
            var handle = new WindowInteropHelper(this).Handle;
            var style = NativeMethods.GetWindowLongPtr(handle, NativeMethods.GwlExStyle).ToInt64();
            style |= NativeMethods.WsExTransparent | NativeMethods.WsExNoActivate | NativeMethods.WsExToolWindow;
            NativeMethods.SetWindowLongPtr(handle, NativeMethods.GwlExStyle, new IntPtr(style));
        };
    }

    public void SetImage(BitmapSource image)
    {
        PreviewImage.Source = image;
    }
}
