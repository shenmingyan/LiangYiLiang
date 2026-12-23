using System;
using System.Diagnostics;
using System.IO;
using System.Windows;

namespace LiangYiLiang.App.Services;

/// <summary>Opens Windows' own “Open with” picker for an image without changing file associations.</summary>
internal static class OtherViewerLauncher
{
    public static bool Show(string path, Window? owner = null)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return false;
        }

        try
        {
            Process.Start(new ProcessStartInfo(path)
            {
                UseShellExecute = true,
                Verb = "openas",
                ErrorDialog = false,
            });
            return true;
        }
        catch (Exception first)
        {
            try
            {
                Process.Start(new ProcessStartInfo("rundll32.exe",
                    "shell32.dll,OpenAs_RunDLL " + Quote(path))
                {
                    UseShellExecute = true,
                });
                return true;
            }
            catch (Exception second)
            {
                AppLog.Error("Could not open the system Open With picker: " + first.Message + " / " + second.Message, first);
                MessageBox.Show(owner, "没有打开系统的“打开方式”窗口。\n" + first.Message,
                    "其他查看器", MessageBoxButton.OK, MessageBoxImage.Information);
                return false;
            }
        }
    }

    private static string Quote(string path) => "\"" + path.Replace("\"", "\\\"") + "\"";
}
