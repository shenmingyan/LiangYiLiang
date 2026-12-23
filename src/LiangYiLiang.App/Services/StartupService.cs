using System;
using System.IO;
using Microsoft.Win32;

namespace LiangYiLiang.App.Services;

/// <summary>HKCU Run entry: no administrator rights and no scheduled task needed.</summary>
public sealed class StartupService
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private readonly string _valueName;

    public StartupService(string valueName = "LiangYiLiang")
    {
        if (string.IsNullOrWhiteSpace(valueName))
        {
            throw new ArgumentException("A startup value name is required.", nameof(valueName));
        }

        _valueName = valueName;
    }

    public bool IsEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: false);
            return key?.GetValue(_valueName) is string value && !string.IsNullOrWhiteSpace(value);
        }
        catch (Exception ex)
        {
            AppLog.Error("Could not read the startup entry.", ex);
            return false;
        }
    }

    public bool SetEnabled(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey, writable: true);
            if (key is null)
            {
                return false;
            }

            if (enabled)
            {
                key.SetValue(_valueName, BuildCommand(), RegistryValueKind.String);
            }
            else
            {
                key.DeleteValue(_valueName, throwOnMissingValue: false);
            }

            return IsEnabled() == enabled;
        }
        catch (Exception ex)
        {
            AppLog.Error("Could not change the startup entry.", ex);
            return false;
        }
    }

    /// <summary>The quoted command Windows should run at sign-in.</summary>
    public static string BuildCommand()
    {
        var exe = Environment.ProcessPath ?? throw new InvalidOperationException("The executable path is unavailable.");
        if (string.Equals(Path.GetFileNameWithoutExtension(exe), "dotnet", StringComparison.OrdinalIgnoreCase))
        {
            var assembly = System.Reflection.Assembly.GetEntryAssembly()?.Location
                ?? throw new InvalidOperationException("The entry assembly is unavailable.");
            return $"\"{exe}\" \"{assembly}\" --autostart";
        }

        return $"\"{exe}\" --autostart";
    }
}
