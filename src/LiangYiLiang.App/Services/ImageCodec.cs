using System;
using System.IO;
using System.Windows.Media.Imaging;
using Drawing = System.Drawing;
using DrawingImaging = System.Drawing.Imaging;

namespace LiangYiLiang.App.Services;

internal static class ImageCodec
{
    public static byte[] EncodePng(BitmapSource source)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(source));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    public static BitmapImage Decode(byte[] png)
    {
        using var stream = new MemoryStream(png, writable: false);
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.StreamSource = stream;
        image.EndInit();
        image.Freeze();
        return image;
    }

    public static BitmapImage FromDrawingBitmap(Drawing.Image bitmap)
    {
        using var stream = new MemoryStream();
        bitmap.Save(stream, DrawingImaging.ImageFormat.Png);
        return Decode(stream.ToArray());
    }

    public static BitmapImage LoadThumbnail(string path, int sourceWidth, int sourceHeight, int maxPixel)
    {
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.UriSource = new Uri(path, UriKind.Absolute);
        if (sourceWidth > 0 && sourceHeight > 0 && maxPixel > 0)
        {
            var longest = Math.Max(sourceWidth, sourceHeight);
            if (longest > maxPixel)
            {
                var scale = maxPixel / (double)longest;
                if (sourceWidth >= sourceHeight)
                {
                    image.DecodePixelWidth = Math.Max(1, (int)Math.Round(sourceWidth * scale));
                }
                else
                {
                    image.DecodePixelHeight = Math.Max(1, (int)Math.Round(sourceHeight * scale));
                }
            }
        }

        image.EndInit();
        image.Freeze();
        return image;
    }

    public static BitmapImage LoadFull(string path)
    {
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.UriSource = new Uri(path, UriKind.Absolute);
        image.EndInit();
        image.Freeze();
        return image;
    }

    public static void SaveBytesAtomic(string path, byte[] bytes)
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var temporary = path + ".tmp-" + Guid.NewGuid().ToString("N");
        try
        {
            File.WriteAllBytes(temporary, bytes);
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary))
            {
                File.Delete(temporary);
            }
        }
    }
}
