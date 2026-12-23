using System;
using System.IO;
using LiangYiLiang.Setup;

namespace LiangYiLiang.Installer;

/// <summary>Command-line switches; normal users simply double-click the setup program.</summary>
public sealed class InstallerArguments
{
    public string InstallDirectory { get; set; } = "";
    public bool InstallDirectorySpecified { get; set; }
    public bool DesktopShortcut { get; set; } = true;
    public bool AutoStart { get; set; } = true;
    public bool Silent { get; set; }
    public string? LogPath { get; set; }
    public string? PreviewPath { get; set; }

    public static InstallerArguments Parse(string[] args)
    {
        var result = new InstallerArguments
        {
            InstallDirectory = SetupEnvironment.Resolve().DefaultInstallDirectory,
        };

        for (var i = 0; i < args.Length; i++)
        {
            var arg = (args[i] ?? "").Trim();
            if (arg.Length == 0)
            {
                continue;
            }

            if (Is(arg, "/S") || Is(arg, "--silent"))
            {
                result.Silent = true;
            }
            else if (StartsWith(arg, "/D=") || StartsWith(arg, "/DIR=") || StartsWith(arg, "--install-dir="))
            {
                result.InstallDirectory = CleanValue(AfterEquals(arg));
                result.InstallDirectorySpecified = true;
            }
            else if ((Is(arg, "/D") || Is(arg, "/DIR") || Is(arg, "--install-dir")) && i + 1 < args.Length)
            {
                result.InstallDirectory = CleanValue(args[++i]);
                result.InstallDirectorySpecified = true;
            }
            else if (Is(arg, "/NODESKTOP") || Is(arg, "--no-desktop"))
            {
                result.DesktopShortcut = false;
            }
            else if (Is(arg, "/NOAUTOSTART") || Is(arg, "--no-autostart"))
            {
                result.AutoStart = false;
            }
            else if (StartsWith(arg, "/LOG=") || StartsWith(arg, "--log="))
            {
                result.LogPath = CleanValue(AfterEquals(arg));
            }
            else if (Is(arg, "/LOG") || Is(arg, "--log"))
            {
                if (i + 1 < args.Length)
                {
                    result.LogPath = CleanValue(args[++i]);
                }
            }
            else if (StartsWith(arg, "/PREVIEW=") || StartsWith(arg, "--preview="))
            {
                result.PreviewPath = CleanValue(AfterEquals(arg));
            }
            else if ((Is(arg, "/PREVIEW") || Is(arg, "--preview")) && i + 1 < args.Length)
            {
                result.PreviewPath = CleanValue(args[++i]);
            }
            // /NOLAUNCH is accepted for symmetry with common installers; the
            // installer never starts the app by itself, except when the user
            // clicks "打开 LiangYiLiang" on the finish page.
        }

        return result;
    }

    private static bool Is(string arg, string value)
    {
        return string.Equals(arg, value, StringComparison.OrdinalIgnoreCase);
    }

    private static bool StartsWith(string arg, string prefix)
    {
        return arg.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }

    private static string AfterEquals(string arg)
    {
        var index = arg.IndexOf('=');
        return index < 0 ? "" : arg[(index + 1)..];
    }

    private static string CleanValue(string value)
    {
        return value.Trim().Trim('"');
    }
}
