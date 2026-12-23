using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace LiangYiLiang.Setup;

/// <summary>Removes the installed app's shortcuts, registry entries and (optionally) the user's line data.</summary>
public sealed class UninstallerService
{
    private readonly SetupEnvironment _environment;
    private readonly SetupRegistryStore _registry;

    public UninstallerService(SetupEnvironment environment)
    {
        _environment = environment;
        _registry = new SetupRegistryStore(environment);
    }

    public static string NormalizeDirectory(string directory)
    {
        return Path.GetFullPath(directory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
    }

    public static bool TryLoadManifest(string installDirectory, out InstallManifest? manifest, out string error)
    {
        manifest = null;
        error = "";
        string directory;
        try
        {
            directory = NormalizeDirectory(installDirectory);
        }
        catch (Exception)
        {
            error = "无法确定 LiangYiLiang 的安装位置。";
            return false;
        }

        var file = Path.Combine(directory, SetupConstants.ManifestFileName);
        if (!File.Exists(file))
        {
            error = "这里没有 LiangYiLiang 的安装记录，未执行卸载。请从开始菜单的“卸载 LiangYiLiang”或 Windows 的“已安装的应用”卸载。";
            return false;
        }

        try
        {
            var loaded = JsonSerializer.Deserialize<InstallManifest>(File.ReadAllText(file));
            if (loaded is null || string.IsNullOrWhiteSpace(loaded.InstallDirectory))
            {
                error = "安装记录不完整，未执行卸载。";
                return false;
            }

            if (!string.Equals(NormalizeDirectory(loaded.InstallDirectory), directory, StringComparison.OrdinalIgnoreCase))
            {
                error = "安装记录与当前文件夹不一致，未执行卸载。";
                return false;
            }

            manifest = loaded;
            return true;
        }
        catch (Exception)
        {
            error = "安装记录损坏，未执行卸载。";
            return false;
        }
    }

    public SetupResult Uninstall(string installDirectory, UninstallOptions options)
    {
        var warnings = new List<string>();
        if (!TryLoadManifest(installDirectory, out var manifest, out var error) || manifest is null)
        {
            return new SetupResult(false, error, warnings);
        }

        var directory = NormalizeDirectory(installDirectory);
        var dataIsInstallFolder = false;
        if (!string.IsNullOrWhiteSpace(options.DataDirectory))
        {
            try
            {
                dataIsInstallFolder = string.Equals(
                    NormalizeDirectory(options.DataDirectory), directory, StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception)
            {
                // The data path could not be normalized; it will be reported below.
            }
        }

        StopRunningInstances(directory);
        _registry.TryUnregister(warnings);

        if (!ShortcutService.TryDeleteDirectory(_environment.StartMenuFolder, out var shortcutError))
        {
            warnings.Add("开始菜单快捷方式未能删除：" + shortcutError);
        }

        if (manifest.DesktopShortcut
            && !ShortcutService.TryDeleteFile(Path.Combine(_environment.DesktopDirectory, SetupConstants.DesktopShortcutName), out shortcutError))
        {
            warnings.Add("桌面快捷方式未能删除：" + shortcutError);
        }

        if (options.RemoveData && !string.IsNullOrWhiteSpace(options.DataDirectory))
        {
            try
            {
                var dataDirectory = Path.GetFullPath(options.DataDirectory)
                    .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                if (dataIsInstallFolder)
                {
                    // Data lives beside the program. Removing the installation
                    // folder below removes both program and data.
                }
                else if (IsRecognizableDataDirectory(dataDirectory, directory))
                {
                    if (Directory.Exists(dataDirectory))
                    {
                        Directory.Delete(dataDirectory, recursive: true);
                    }
                }
                else
                {
                    warnings.Add("记录文件夹看起来不是 LiangYiLiang 的数据，未删除：" + dataDirectory);
                }
            }
            catch (Exception ex)
            {
                warnings.Add("没有完全删除记录和图片：" + ex.Message + " 可以手动删除：" + options.DataDirectory);
            }
        }

        if (options.ScheduleFolderRemoval)
        {
            ScheduleCleanup(directory, options.RemoveData, options.DataDirectory, warnings);
        }

        return new SetupResult(true, "卸载完成", warnings, directory, manifest);
    }

    /// <summary>Schedules the on-exit cleanup. Data kept in the install folder may include a custom screenshot folder.</summary>
    public static void ScheduleCleanup(string directory, bool removeData, string dataDirectory, IList<string>? warnings = null)
    {
        var install = NormalizeDirectory(directory);
        var dataIsInstallFolder = false;
        if (!string.IsNullOrWhiteSpace(dataDirectory))
        {
            try
            {
                dataIsInstallFolder = string.Equals(NormalizeDirectory(dataDirectory), install, StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception)
            {
                // Treat an unusable data path as living elsewhere.
            }
        }

        if (!removeData && dataIsInstallFolder)
        {
            SelfDelete.ScheduleProgramFilesRemoval(install, warnings, ReadExtraKeepNames(install));
        }
        else
        {
            SelfDelete.ScheduleDirectoryRemoval(install, warnings);
        }
    }

    /// <summary>
    /// If the chosen screenshot folder is inside the installation folder, its
    /// top-level name must survive a "keep my data" uninstall too.
    /// </summary>
    private static IList<string> ReadExtraKeepNames(string installDirectory)
    {
        var names = new List<string>();
        try
        {
            var settingsFile = Path.Combine(installDirectory, "settings.json");
            if (!File.Exists(settingsFile))
            {
                return names;
            }

            using var document = JsonDocument.Parse(File.ReadAllText(settingsFile));
            if (document.RootElement.ValueKind != JsonValueKind.Object
                || !document.RootElement.TryGetProperty("ScreenshotFolder", out var property)
                || property.ValueKind != JsonValueKind.String)
            {
                return names;
            }

            var configured = property.GetString();
            if (string.IsNullOrWhiteSpace(configured))
            {
                return names;
            }

            var folder = NormalizeDirectory(configured);
            var root = NormalizeDirectory(installDirectory) + Path.DirectorySeparatorChar;
            if (!folder.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            {
                return names;
            }

            var relative = Path.GetRelativePath(installDirectory, folder);
            var top = relative.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar],
                StringSplitOptions.RemoveEmptyEntries);
            if (top.Length == 0 || top[0] == ".")
            {
                return names;
            }

            var candidate = top[0];
            foreach (var known in SelfDelete.UserDataNames)
            {
                if (string.Equals(known, candidate, StringComparison.OrdinalIgnoreCase))
                {
                    return names;
                }
            }

            names.Add(candidate);
        }
        catch (Exception)
        {
            // Unreadable settings only means we keep the standard data names.
        }

        return names;
    }

    private static bool IsRecognizableDataDirectory(string dataDirectory, string installDirectory)
    {
        if (string.IsNullOrWhiteSpace(dataDirectory))
        {
            return false;
        }

        if (string.Equals(dataDirectory, installDirectory, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var root = Path.GetPathRoot(dataDirectory)?.TrimEnd('\\', '/');
        if (string.Equals(dataDirectory, root, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows).TrimEnd('\\', '/');
        if (dataDirectory.Equals(windows, StringComparison.OrdinalIgnoreCase)
            || dataDirectory.StartsWith(windows + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return File.Exists(Path.Combine(dataDirectory, "line.json"))
            || File.Exists(Path.Combine(dataDirectory, "settings.json"))
            || Directory.Exists(Path.Combine(dataDirectory, "Images"));
    }

    private static void StopRunningInstances(string installDirectory)
    {
        foreach (var process in Process.GetProcessesByName(SetupConstants.BundleName))
        {
            try
            {
                if (process.Id == Environment.ProcessId)
                {
                    continue;
                }

                var file = process.MainModule?.FileName;
                if (file is null
                    || !string.Equals(Path.GetDirectoryName(file)?.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                        installDirectory, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                process.Kill();
                process.WaitForExit(4000);
            }
            catch (Exception)
            {
                // The cleanup helper keeps retrying after this process exits.
            }
        }
    }
}
