using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Microsoft.Win32;

namespace LiangYiLiang.Setup;

/// <summary>
/// Writes the standard per-user "Apps &amp; features" entry and the Run value.
/// In automated tests the same operations go to a JSON snapshot instead of HKCU.
/// </summary>
public sealed class SetupRegistryStore
{
    private readonly SetupEnvironment _environment;
    private readonly JsonSerializerOptions _json = new() { WriteIndented = true };

    public SetupRegistryStore(SetupEnvironment environment)
    {
        _environment = environment;
    }

    public bool TryRegister(InstallManifest manifest, long estimatedBytes, IList<string> warnings)
    {
        var ok = true;
        var uninstallCommand = SetupConstants.UninstallCommand(manifest.InstallDirectory);
        var autoStartCommand = SetupConstants.AutoStartCommand(manifest.InstallDirectory);
        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["DisplayName"] = SetupConstants.ProductName,
            ["DisplayVersion"] = manifest.Version,
            ["Publisher"] = SetupConstants.Publisher,
            ["DisplayIcon"] = Path.Combine(manifest.InstallDirectory, SetupConstants.ExeName) + ",0",
            ["InstallLocation"] = manifest.InstallDirectory,
            ["UninstallString"] = SetupConstants.UninstallCommand(manifest.InstallDirectory),
            ["InstallDate"] = DateTime.Now.ToString("yyyyMMdd"),
            ["EstimatedSize"] = Math.Max(1, (int)Math.Min(int.MaxValue, estimatedBytes / 1024)).ToString(),
            ["Comments"] = "把截图、文本、链接和图片先挂起来，要用时再拿。",
            ["URLInfoAbout"] = "https://github.com/alejandrobujan/tendedero",
            ["NoModify"] = "1",
            ["NoRepair"] = "1",
            ["StartMenuFolder"] = _environment.StartMenuFolder,
            ["AutoStart"] = manifest.AutoStart ? "1" : "0",
        };

        if (_environment.UseIsolatedStore)
        {
            try
            {
                var snapshot = ReadSnapshot();
                snapshot.Uninstall = values;
                snapshot.Run ??= new Dictionary<string, string>(StringComparer.Ordinal);
                if (manifest.AutoStart)
                {
                    snapshot.Run[SetupConstants.RunValueName] = autoStartCommand;
                }
                else
                {
                    snapshot.Run.Remove(SetupConstants.RunValueName);
                }

                WriteSnapshot(snapshot);
                return true;
            }
            catch (Exception ex)
            {
                warnings.Add("未能写入安装登记信息：" + ex.Message);
                return false;
            }
        }

        try
        {
            using var uninstall = Registry.CurrentUser.CreateSubKey(SetupConstants.UninstallSubKey, writable: true)
                ?? throw new InvalidOperationException("无法打开卸载登记项。");
            foreach (var pair in values)
            {
                if (pair.Key is "EstimatedSize" or "NoModify" or "NoRepair")
                {
                    uninstall.SetValue(pair.Key, int.Parse(pair.Value, System.Globalization.CultureInfo.InvariantCulture),
                        RegistryValueKind.DWord);
                }
                else
                {
                    uninstall.SetValue(pair.Key, pair.Value, RegistryValueKind.String);
                }
            }
        }
        catch (Exception ex)
        {
            ok = false;
            warnings.Add("未能把“LiangYiLiang”加入 Windows 的“已安装的应用”列表：" + ex.Message);
        }

        try
        {
            using var run = Registry.CurrentUser.CreateSubKey(SetupConstants.RunSubKey, writable: true)
                ?? throw new InvalidOperationException("无法打开启动项。");
            if (manifest.AutoStart)
            {
                run.SetValue(SetupConstants.RunValueName, autoStartCommand, RegistryValueKind.String);
            }
            else
            {
                run.DeleteValue(SetupConstants.RunValueName, throwOnMissingValue: false);
            }
        }
        catch (Exception ex)
        {
            ok = false;
            warnings.Add("未能设置开机自启：" + ex.Message);
        }

        return ok;
    }

    public bool TryUnregister(IList<string> warnings)
    {
        if (_environment.UseIsolatedStore)
        {
            try
            {
                var snapshot = ReadSnapshot();
                snapshot.Uninstall = null;
                if (snapshot.Run is not null)
                {
                    snapshot.Run.Remove(SetupConstants.RunValueName);
                    if (snapshot.Run.Count == 0)
                    {
                        snapshot.Run = null;
                    }
                }

                WriteSnapshot(snapshot);
                return true;
            }
            catch (Exception ex)
            {
                warnings.Add("未能移除安装登记信息：" + ex.Message);
                return false;
            }
        }

        var ok = true;
        try
        {
            Registry.CurrentUser.DeleteSubKeyTree(SetupConstants.UninstallSubKey, throwOnMissingSubKey: false);
        }
        catch (Exception ex)
        {
            ok = false;
            warnings.Add("未能从“已安装的应用”列表中移除“LiangYiLiang”：" + ex.Message);
        }

        try
        {
            using var run = Registry.CurrentUser.OpenSubKey(SetupConstants.RunSubKey, writable: true);
            run?.DeleteValue(SetupConstants.RunValueName, throwOnMissingValue: false);
        }
        catch (Exception ex)
        {
            ok = false;
            warnings.Add("未能移除开机自启项：" + ex.Message);
        }

        return ok;
    }

    public string? TryReadInstalledLocation()
    {
        if (_environment.UseIsolatedStore)
        {
            try
            {
                return ReadSnapshot().Uninstall?.GetValueOrDefault("InstallLocation");
            }
            catch (Exception)
            {
                return null;
            }
        }

        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(SetupConstants.UninstallSubKey, writable: false);
            return key?.GetValue("InstallLocation") as string;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private RegistrySnapshot ReadSnapshot()
    {
        var file = _environment.IsolatedRegistryFile;
        if (!File.Exists(file))
        {
            return new RegistrySnapshot();
        }

        return JsonSerializer.Deserialize<RegistrySnapshot>(File.ReadAllText(file), _json) ?? new RegistrySnapshot();
    }

    private void WriteSnapshot(RegistrySnapshot snapshot)
    {
        var file = _environment.IsolatedRegistryFile;
        var directory = Path.GetDirectoryName(file);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        File.WriteAllText(file, JsonSerializer.Serialize(snapshot, _json));
    }

    public sealed class RegistrySnapshot
    {
        public Dictionary<string, string>? Uninstall { get; set; }
        public Dictionary<string, string>? Run { get; set; }
    }
}
