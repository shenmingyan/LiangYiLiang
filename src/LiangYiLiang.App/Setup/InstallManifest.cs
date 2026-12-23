using System.Collections.Generic;

namespace LiangYiLiang.Setup;

/// <summary>What the installer placed, kept next to the installed executable.</summary>
public sealed class InstallManifest
{
    public int SchemaVersion { get; set; } = 1;
    public string DisplayName { get; set; } = SetupConstants.ProductName;
    public string Version { get; set; } = SetupConstants.Version;
    public string InstallDirectory { get; set; } = "";
    public string InstalledAtUtc { get; set; } = "";
    public bool DesktopShortcut { get; set; }
    public bool AutoStart { get; set; }
    public int FileCount { get; set; }
    public string Source { get; set; } = "embedded";
}

public sealed class InstallOptions
{
    public string InstallDirectory { get; set; } = "";
    public bool DesktopShortcut { get; set; } = true;
    public bool AutoStart { get; set; } = true;
    public bool Silent { get; set; }
}

public sealed class UninstallOptions
{
    public bool RemoveData { get; set; }
    public string DataDirectory { get; set; } = "";
    public bool ScheduleFolderRemoval { get; set; } = true;
}

public sealed record SetupResult(
    bool Success,
    string Message,
    IReadOnlyList<string> Warnings,
    string? InstallDirectory = null,
    InstallManifest? Manifest = null);
