using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;

namespace LiangYiLiang.Setup;

/// <summary>Removes the installed program after the uninstaller has exited.</summary>
public static class SelfDelete
{
    public static readonly string[] UserDataNames = ["settings.json", "line.json", "Images", "Logs", "DragCache"];

    public static bool ScheduleDirectoryRemoval(string directory, IList<string>? warnings = null)
    {
        try
        {
            var literal = NormalizeAndCheck(directory);
            var script =
                "$ErrorActionPreference = 'SilentlyContinue'; " +
                "Start-Sleep -Milliseconds 700; " +
                "for ($i = 0; $i -lt 600; $i++) { " +
                $"Remove-Item -LiteralPath '{literal}' -Recurse -Force -ErrorAction SilentlyContinue; " +
                $"if (-not (Test-Path -LiteralPath '{literal}')) {{ break }}; " +
                "Start-Sleep -Milliseconds 500 " +
                "}";
            return Schedule(script, "程序已卸载，但安装文件夹未能自动清空，可以手动删除：" + directory, warnings);
        }
        catch (Exception ex)
        {
            warnings?.Add("程序已卸载，但安装文件夹未能自动清空，可以手动删除：" + directory + "（" + ex.Message + "）");
            return false;
        }
    }

    /// <summary>
    /// Used when data lives directly in the installation folder and the user
    /// chose to keep it. Program files are removed after exit; only the known
    /// user-data files and folders remain in the folder.
    /// </summary>
    public static bool ScheduleProgramFilesRemoval(string directory, IList<string>? warnings = null,
        IEnumerable<string>? extraKeepNames = null)
    {
        try
        {
            var literal = NormalizeAndCheck(directory);
            var names = new List<string>(UserDataNames);
            if (extraKeepNames is not null)
            {
                foreach (var name in extraKeepNames)
                {
                    if (!string.IsNullOrWhiteSpace(name)
                        && names.FindIndex(existing => string.Equals(existing, name, StringComparison.OrdinalIgnoreCase)) < 0)
                    {
                        names.Add(name);
                    }
                }
            }

            var keep = string.Join(",", names.Select(name => "'" + name.Replace("'", "''") + "'"));
            var script =
                "$ErrorActionPreference = 'SilentlyContinue'; " +
                "Start-Sleep -Milliseconds 700; " +
                $"$root = '{literal}'; " +
                $"$keep = @({keep}); " +
                "for ($i = 0; $i -lt 600; $i++) { " +
                "if (-not (Test-Path -LiteralPath $root)) { break }; " +
                "$items = @(Get-ChildItem -LiteralPath $root -Force -ErrorAction SilentlyContinue | " +
                "Where-Object { $keep -notcontains $_.Name }); " +
                "foreach ($item in $items) { " +
                "Remove-Item -LiteralPath $item.FullName -Recurse -Force -ErrorAction SilentlyContinue }; " +
                "$left = @(Get-ChildItem -LiteralPath $root -Force -ErrorAction SilentlyContinue | " +
                "Where-Object { $keep -notcontains $_.Name }); " +
                "if ($left.Count -eq 0) { break }; " +
                "Start-Sleep -Milliseconds 500 " +
                "}";
            return Schedule(script, "程序已卸载，但部分程序文件未能自动清空，可以手动删除：" + directory, warnings);
        }
        catch (Exception ex)
        {
            warnings?.Add("程序已卸载，但部分程序文件未能自动清空，可以手动删除：" + directory + "（" + ex.Message + "）");
            return false;
        }
    }

    private static string NormalizeAndCheck(string directory)
    {
        var full = Path.GetFullPath(directory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (full.Length == 0
            || string.Equals(full, Path.GetPathRoot(full)?.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Refusing to remove a drive root.");
        }

        return full.Replace("'", "''", StringComparison.Ordinal);
    }

    private static bool Schedule(string script, string failureMessage, IList<string>? warnings)
    {
        try
        {
            var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
            var start = new ProcessStartInfo("powershell.exe",
                "-NoProfile -NonInteractive -WindowStyle Hidden -ExecutionPolicy Bypass -EncodedCommand " + encoded)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden,
                // Never start the helper inside the folder it is about to clean:
                // a process whose current directory is the target keeps it locked.
                WorkingDirectory = Path.GetTempPath(),
            };
            Process.Start(start);
            return true;
        }
        catch (Exception ex)
        {
            warnings?.Add(failureMessage + "（" + ex.Message + "）");
            return false;
        }
    }
}
