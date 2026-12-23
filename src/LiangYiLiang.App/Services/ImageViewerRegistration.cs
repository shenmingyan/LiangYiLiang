using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace LiangYiLiang.App.Services;

/// <summary>Registers LiangYiLiang's viewer as a Windows image handler without touching other apps' in-app viewers.</summary>
internal static class ImageViewerRegistration
{
    public const string ProgId = "LiangYiLiang.ImageViewer";
    public const string ApplicationKeyName = "LiangYiLiang";
    public const string CapabilitiesPath = @"Software\LiangYiLiang\Capabilities";

    private static readonly string[] CoreExtensions = [".png", ".jpg", ".jpeg", ".gif", ".webp", ".bmp"];

    /// <summary>Raster formats WIC/WPF or optional Windows codec packages can decode.</summary>
    public static readonly string[] Extensions =
    [
        ".png", ".jpg", ".jpeg", ".jpe", ".jfif", ".bmp", ".dib", ".gif", ".webp",
        ".tif", ".tiff", ".ico", ".heic", ".heif", ".avif", ".jxr", ".wdp", ".hdp",
        ".jxl", ".jp2", ".j2k", ".exr", ".hdr",
    ];

    public static bool IsImagePath(string path)
    {
        var extension = Path.GetExtension(path);
        return Extensions.Any(item => string.Equals(item, extension, StringComparison.OrdinalIgnoreCase));
    }

    public static string FileDialogFilter =>
        "图片文件|" + string.Join(";", Extensions.Select(extension => "*" + extension)) + "|所有文件|*.*";

    public static string ExecutablePath
    {
        get
        {
            var processPath = Environment.ProcessPath;
            if (!string.IsNullOrWhiteSpace(processPath)
                && !string.Equals(Path.GetFileNameWithoutExtension(processPath), "dotnet", StringComparison.OrdinalIgnoreCase))
            {
                return processPath;
            }

            var localApp = Path.Combine(AppContext.BaseDirectory, "LiangYiLiang.exe");
            return File.Exists(localApp)
                ? localApp
                : processPath ?? Path.Combine(AppContext.BaseDirectory, "LiangYiLiang.exe");
        }
    }

    public static string OpenCommand => "\"" + ExecutablePath + "\" --view \"%1\"";

    public static bool IsDefaultViewer()
    {
        return CoreExtensions.All(extension =>
            string.Equals(GetActiveViewerProgId(extension), ProgId, StringComparison.OrdinalIgnoreCase));
    }

    public static string? GetActiveViewerProgId(string extension)
    {
        try
        {
            using (var choice = Registry.CurrentUser.OpenSubKey(
                       @"Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts\" + extension + @"\UserChoice"))
            {
                if (choice?.GetValue("ProgId") is string chosen && !string.IsNullOrWhiteSpace(chosen))
                {
                    return chosen;
                }
            }

            using (var userClass = Registry.CurrentUser.OpenSubKey(@"Software\Classes\" + extension))
            {
                if (userClass?.GetValue("") is string userDefault && !string.IsNullOrWhiteSpace(userDefault))
                {
                    return userDefault;
                }
            }

            using var machineClass = Registry.ClassesRoot.OpenSubKey(extension);
            return machineClass?.GetValue("") as string;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>
    /// Registers the viewer as a candidate for every supported image extension and adds it to "Open with".
    /// Windows 10/11 still requires the user to confirm the final default in Settings; unassigned
    /// extensions can be claimed directly when claimUnassigned is true.
    /// </summary>
    public static void Register(bool claimUnassigned)
    {
        using var registered = Registry.CurrentUser.CreateSubKey(@"Software\RegisteredApplications");
        registered.SetValue(ApplicationKeyName, CapabilitiesPath);

        using var capabilities = Registry.CurrentUser.CreateSubKey(CapabilitiesPath);
        capabilities.SetValue("ApplicationName", "LiangYiLiang 图片查看器");
        capabilities.SetValue("ApplicationDescription", "LiangYiLiang 内置图片查看器：查看静态图片、GIF/WebP 动图并编辑、缩放、打印。");
        capabilities.SetValue("ApplicationIcon", "\"" + ExecutablePath + "\",0");
        using var associations = capabilities.CreateSubKey("FileAssociations");

        using var progId = Registry.CurrentUser.CreateSubKey(@"Software\Classes\" + ProgId);
        progId.SetValue("", "LiangYiLiang 图片查看器");
        using (var icon = progId.CreateSubKey("DefaultIcon"))
        {
            icon.SetValue("", "\"" + ExecutablePath + "\",0");
        }

        using (var open = progId.CreateSubKey(@"shell\open"))
        {
            open.SetValue("FriendlyAppName", "LiangYiLiang 图片查看器");
            using var command = open.CreateSubKey("command");
            command.SetValue("", OpenCommand);
        }

        foreach (var extension in Extensions)
        {
            associations.SetValue(extension, ProgId);
            using (var openWith = Registry.CurrentUser.CreateSubKey(@"Software\Classes\" + extension + @"\OpenWithProgids"))
            {
                openWith.SetValue(ProgId, "");
            }

            if (claimUnassigned)
            {
                // Our own class default is a normal, supported registration. Windows' protected
                // UserChoice (where present) still wins and must be changed in Settings.
                using var fallback = Registry.CurrentUser.CreateSubKey(@"Software\Classes\" + extension);
                fallback.SetValue("", ProgId);
            }
        }

        SHChangeNotify(0x08000000, 0x0000, IntPtr.Zero, IntPtr.Zero);
    }

    /// <summary>Opens the Windows Default Apps page; Windows 11 can focus this app via registeredAppUser.</summary>
    public static bool OpenDefaultAppsSettings()
    {
        try
        {
            Process.Start(new ProcessStartInfo("ms-settings:defaultapps?registeredAppUser=" + ApplicationKeyName)
            {
                UseShellExecute = true,
            });
            return true;
        }
        catch (Exception)
        {
            try
            {
                Process.Start(new ProcessStartInfo("ms-settings:defaultapps") { UseShellExecute = true });
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern void SHChangeNotify(uint eventId, uint flags, IntPtr item1, IntPtr item2);
}
