using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Media.Imaging;

namespace LiangYiLiang.App.Services;

internal sealed record LoadedImage(
    string Path,
    long FileSize,
    IReadOnlyList<BitmapSource> Frames,
    IReadOnlyList<int> Delays,
    string FormatLabel)
{
    public int Width => Frames[0].PixelWidth;
    public int Height => Frames[0].PixelHeight;
    public bool IsAnimated => Frames.Count > 1;
}

/// <summary>Decodes every frame WIC/WPF can read, so GIF and other multi-frame images can animate.</summary>
internal static class ImageViewerLoader
{
    public static LoadedImage Load(string path)
    {
        var info = new FileInfo(path);
        if (!info.Exists)
        {
            throw new FileNotFoundException("图片文件不存在。", path);
        }

        try
        {
            using var stream = File.OpenRead(path);
            var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            if (decoder.Frames.Count == 0)
            {
                throw new InvalidOperationException("图片没有可显示的帧。");
            }

            var extension = Path.GetExtension(path).ToLowerInvariant();
            var decodedFrames = decoder.Frames.Cast<BitmapFrame>().ToList();
            if (extension == ".ico")
            {
                // An ICO stores several sizes, not an animation: use the sharpest frame.
                decodedFrames = [decodedFrames.OrderByDescending(frame => frame.PixelWidth * frame.PixelHeight).First()];
            }
            else if (extension is not ".gif" and not ".webp")
            {
                // Multi-page TIFFs and codec-specific previews are not animations.
                decodedFrames = [decodedFrames[0]];
            }

            var frames = new List<BitmapSource>(decodedFrames.Count);
            var delays = new List<int>(decodedFrames.Count);
            foreach (var frame in decodedFrames)
            {
                BitmapSource frozen = frame.IsFrozen ? frame : (BitmapSource)frame.Clone();
                if (frozen.CanFreeze)
                {
                    frozen.Freeze();
                }

                frames.Add(frozen);
                delays.Add(ReadDelay(frame, decoder is GifBitmapDecoder));
            }

            var label = extension.TrimStart('.').ToUpperInvariant();
            if (string.IsNullOrEmpty(label))
            {
                label = decoder.CodecInfo?.FriendlyName ?? "图片";
            }

            return new LoadedImage(path, info.Length, frames, delays, label);
        }
        catch (FileNotFoundException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException(
                "无法解码这张图片。它可能需要 Windows 商店里的对应图片解码器，或不是受支持的图片格式（例如 SVG 需要专门的矢量查看器）。", ex);
        }
    }

    private static int ReadDelay(BitmapFrame frame, bool isGif)
    {
        if (frame.Metadata is not BitmapMetadata metadata)
        {
            return isGif ? 100 : 100;
        }

        foreach (var query in new[] { "/grctlext/Delay", "/Delay", "/delay" })
        {
            try
            {
                if (!metadata.ContainsQuery(query))
                {
                    continue;
                }

                var value = metadata.GetQuery(query);
                var number = value switch
                {
                    ushort u => (double)u,
                    short s => Math.Abs((double)s),
                    int i => Math.Abs((double)i),
                    uint ui => ui,
                    long l => Math.Abs((double)l),
                    byte b => b,
                    ushort[] { Length: > 0 } values => values[0],
                    _ => 0,
                };
                if (number > 0)
                {
                    var delay = isGif ? number * 10 : number;
                    return (int)Math.Clamp(delay, 30, 10000);
                }
            }
            catch (Exception)
            {
                // Metadata layouts vary between WIC codecs; use a readable default below.
            }
        }

        return 100;
    }

    public static string FormatSize(long bytes)
    {
        if (bytes < 1024)
        {
            return bytes + " B";
        }

        if (bytes < 1024 * 1024)
        {
            return (bytes / 1024.0).ToString("0.#") + " KB";
        }

        return (bytes / 1048576.0).ToString("0.##") + " MB";
    }
}
