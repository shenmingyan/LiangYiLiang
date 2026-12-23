using System;
using System.IO;
using System.Runtime.InteropServices;

namespace LiangYiLiang.Setup;

/// <summary>Creates ordinary Windows .lnk shortcuts through the built-in WScript.Shell COM object.</summary>
public static class ShortcutService
{
    public static bool TryCreate(
        string shortcutPath,
        string targetPath,
        string? arguments,
        string workingDirectory,
        string description,
        out string? error)
    {
        error = null;
        object? shellObject = null;
        object? shortcutObject = null;
        try
        {
            var directory = Path.GetDirectoryName(shortcutPath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var type = Type.GetTypeFromProgID("WScript.Shell");
            if (type is null)
            {
                error = "系统缺少创建快捷方式所需的 WScript.Shell";
                return false;
            }

            shellObject = Activator.CreateInstance(type);
            if (shellObject is null)
            {
                error = "无法创建快捷方式";
                return false;
            }

            dynamic shell = shellObject;
            shortcutObject = shell.CreateShortcut(shortcutPath);
            dynamic shortcut = shortcutObject;
            shortcut.TargetPath = targetPath;
            shortcut.WorkingDirectory = workingDirectory;
            shortcut.Arguments = arguments ?? "";
            shortcut.Description = description;
            shortcut.IconLocation = targetPath + ",0";
            shortcut.Save();
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
        finally
        {
            if (shortcutObject is not null)
            {
                try
                {
                    Marshal.FinalReleaseComObject(shortcutObject);
                }
                catch (Exception)
                {
                    // Best effort cleanup.
                }
            }

            if (shellObject is not null)
            {
                try
                {
                    Marshal.FinalReleaseComObject(shellObject);
                }
                catch (Exception)
                {
                    // Best effort cleanup.
                }
            }
        }

        if (File.Exists(shortcutPath))
        {
            return true;
        }

        error = "快捷方式文件没有生成";
        return false;
    }

    public static bool TryDeleteFile(string path, out string? error)
    {
        error = null;
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }

            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    public static bool TryDeleteDirectory(string path, out string? error)
    {
        error = null;
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }

            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }
}
