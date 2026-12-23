using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using System.Threading;

namespace LiangYiLiang.Setup;

/// <summary>Extracts the embedded program, creates shortcuts and registers its uninstaller.</summary>
public sealed class InstallerService
{
    private readonly SetupEnvironment _environment;
    private readonly SetupRegistryStore _registry;
    private readonly JsonSerializerOptions _json = new() { WriteIndented = true };

    public InstallerService(SetupEnvironment environment)
    {
        _environment = environment;
        _registry = new SetupRegistryStore(environment);
    }

    public static bool TryValidateInstallDirectory(string? raw, SetupEnvironment environment, out string normalized, out string error)
    {
        normalized = "";
        error = "";
        if (string.IsNullOrWhiteSpace(raw))
        {
            error = "请填写安装位置，或点“浏览…”选择一个文件夹。";
            return false;
        }

        string full;
        try
        {
            var expanded = Environment.ExpandEnvironmentVariables(raw.Trim().Trim('"'));
            full = Path.GetFullPath(expanded).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }
        catch (Exception)
        {
            error = "这个安装位置不是有效的文件夹路径。";
            return false;
        }

        if (full.Length == 0 || string.Equals(full, Path.GetPathRoot(full)?.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase))
        {
            error = "不能直接安装到磁盘根目录，请选择一个文件夹，例如 D:\\LiangYiLiang。";
            return false;
        }

        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows).TrimEnd('\\', '/');
        if (full.Equals(windows, StringComparison.OrdinalIgnoreCase)
            || full.StartsWith(windows + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        {
            error = "不能安装到 Windows 系统文件夹，请换一个位置。";
            return false;
        }

        if (File.Exists(full))
        {
            error = "这个位置已经是一个文件，请选择或填写一个文件夹。";
            return false;
        }

        normalized = full;
        return true;
    }

    public SetupResult Install(Stream payloadZip, InstallOptions options, IProgress<int>? progress = null, CancellationToken cancellationToken = default)
    {
        var warnings = new List<string>();
        if (!TryValidateInstallDirectory(options.InstallDirectory, _environment, out var directory, out var error))
        {
            return new SetupResult(false, error, warnings);
        }

        if (!payloadZip.CanRead)
        {
            return new SetupResult(false, "安装数据无法读取，请重新下载安装程序。", warnings);
        }
        else if (payloadZip.CanSeek)
        {
            payloadZip.Position = 0;
        }

        try
        {
            if (AppRunningFrom(directory))
            {
                return new SetupResult(false, "LiangYiLiang 正在运行。请先在屏幕右下角托盘图标上点右键并选择“退出 LiangYiLiang”，然后重新安装。", warnings, directory);
            }

            Directory.CreateDirectory(directory);
            progress?.Report(3);
            var fileCount = ExtractPayload(payloadZip, directory, progress, cancellationToken);
            var exePath = Path.Combine(directory, SetupConstants.ExeName);
            if (!File.Exists(exePath))
            {
                return new SetupResult(false, "安装数据里缺少 LiangYiLiang.exe，安装没有完成。请重新下载安装程序。", warnings, directory);
            }

            progress?.Report(88);
            var manifest = new InstallManifest
            {
                InstallDirectory = directory,
                InstalledAtUtc = DateTime.UtcNow.ToString("O"),
                DesktopShortcut = options.DesktopShortcut,
                AutoStart = options.AutoStart,
                FileCount = fileCount,
            };

            var startFolder = _environment.StartMenuFolder;
            var startPrimary = Path.Combine(startFolder, SetupConstants.StartMenuShortcutName);
            var startUninstall = Path.Combine(startFolder, SetupConstants.StartMenuUninstallName);
            if (!ShortcutService.TryCreate(startPrimary, exePath, null, directory, "LiangYiLiang", out var shortcutError))
            {
                warnings.Add("开始菜单里的“LiangYiLiang”快捷方式没有创建成功：" + shortcutError);
            }

            if (!ShortcutService.TryCreate(startUninstall, exePath, "--uninstall", directory, "卸载 LiangYiLiang", out shortcutError))
            {
                warnings.Add("开始菜单里的“卸载 LiangYiLiang”快捷方式没有创建成功：" + shortcutError);
            }

            if (options.DesktopShortcut)
            {
                if (!ShortcutService.TryCreate(Path.Combine(_environment.DesktopDirectory, SetupConstants.DesktopShortcutName),
                        exePath, null, directory, "LiangYiLiang", out shortcutError))
                {
                    warnings.Add("桌面快捷方式没有创建成功：" + shortcutError);
                }
            }
            else
            {
                ShortcutService.TryDeleteFile(Path.Combine(_environment.DesktopDirectory, SetupConstants.DesktopShortcutName), out _);
            }

            var manifestPath = Path.Combine(directory, SetupConstants.ManifestFileName);
            File.WriteAllText(manifestPath, JsonSerializer.Serialize(manifest, _json));
            var totalBytes = new DirectoryInfo(directory).EnumerateFiles("*", SearchOption.AllDirectories).Sum(file => file.Length);
            _registry.TryRegister(manifest, totalBytes, warnings);
            progress?.Report(100);
            return new SetupResult(true, "安装完成", warnings, directory, manifest);
        }
        catch (OperationCanceledException)
        {
            return new SetupResult(false, "安装已取消。", warnings, directory);
        }
        catch (UnauthorizedAccessException)
        {
            return new SetupResult(false, "没有权限写入这个文件夹。请点“浏览…”选择一个您有写入权限的位置，或使用默认位置。", warnings, directory);
        }
        catch (IOException ex)
        {
            return new SetupResult(false, "安装时无法写入文件。请确认 LiangYiLiang 没有在运行，并换一个可写的文件夹后重试。\n" + ex.Message, warnings, directory);
        }
        catch (InvalidDataException ex)
        {
            return new SetupResult(false, "安装数据不完整：" + ex.Message, warnings, directory);
        }
        catch (Exception ex)
        {
            return new SetupResult(false, "安装没有完成：" + ex.Message, warnings, directory);
        }
    }

    private static int ExtractPayload(Stream payloadZip, string targetDirectory, IProgress<int>? progress, CancellationToken cancellationToken)
    {
        using var archive = new ZipArchive(payloadZip, ZipArchiveMode.Read, leaveOpen: true);
        var entries = archive.Entries.Where(entry => !string.IsNullOrEmpty(entry.Name)).ToList();
        if (entries.Count == 0)
        {
            throw new InvalidDataException("安装数据是空的。");
        }

        var prefix = targetDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;
        var count = 0;
        foreach (var entry in entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var relative = entry.FullName.Replace('/', Path.DirectorySeparatorChar);
            var destination = Path.GetFullPath(Path.Combine(targetDirectory, relative));
            if (!destination.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException("安装数据包含不安全的路径。");
            }

            var parent = Path.GetDirectoryName(destination);
            if (!string.IsNullOrEmpty(parent))
            {
                Directory.CreateDirectory(parent);
            }

            entry.ExtractToFile(destination, overwrite: true);
            count++;
            progress?.Report(5 + (int)(count * 80.0 / entries.Count));
        }

        return count;
    }

    private static bool AppRunningFrom(string directory)
    {
        var normalized = directory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        foreach (var process in Process.GetProcessesByName(SetupConstants.BundleName))
        {
            try
            {
                if (process.Id == Environment.ProcessId)
                {
                    continue;
                }

                var file = process.MainModule?.FileName;
                if (file is not null
                    && string.Equals(Path.GetDirectoryName(file)?.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                        normalized, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            catch (Exception)
            {
                // A process we cannot inspect is not assumed to be our app.
            }
        }

        return false;
    }
}
