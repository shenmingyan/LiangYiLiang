using System;
using System.IO;
using System.Text;
using LiangYiLiang.Core;

namespace LiangYiLiang.App.Services;

/// <summary>Small local log. It never records clipboard text, URLs or OCR content.</summary>
internal static class AppLog
{
    private static readonly object Gate = new();
    private static string? _file;

    public static void Initialize(AppPaths paths)
    {
        try
        {
            Directory.CreateDirectory(paths.LogDirectory);
            _file = Path.Combine(paths.LogDirectory, "app.log");
            var info = new FileInfo(_file);
            if (info.Exists && info.Length > 2 * 1024 * 1024)
            {
                File.Move(_file, _file + ".old", overwrite: true);
            }
        }
        catch (Exception)
        {
            _file = null;
        }
    }

    public static void Info(string message) => Write("INFO", message);

    public static void Warn(string message) => Write("WARN", message);

    public static void Error(string message, Exception? exception = null)
    {
        Write("ERROR", exception is null ? message : message + " | " + exception.GetType().Name + ": " + exception.Message);
    }

    private static void Write(string level, string message)
    {
        var file = _file;
        if (file is null)
        {
            return;
        }

        try
        {
            lock (Gate)
            {
                File.AppendAllText(file,
                    $"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss.fff zzz} [{level}] {message}{Environment.NewLine}",
                    Encoding.UTF8);
            }
        }
        catch (Exception)
        {
            // Logging must never take the app down.
        }
    }
}
