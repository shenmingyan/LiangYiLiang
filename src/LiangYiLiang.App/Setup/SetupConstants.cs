using System.IO;

namespace LiangYiLiang.Setup;

public static class SetupConstants
{
    public const string ProductName = "LiangYiLiang";
    public const string BundleName = "LiangYiLiang";
    public const string Version = "0.4.2";
    public const string Publisher = "LiangYiLiang contributors";
    public const string ExeName = "LiangYiLiang.exe";

    public const string UninstallSubKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\LiangYiLiang";
    public const string RunSubKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public const string RunValueName = "LiangYiLiang";

    public const string ManifestFileName = "install.json";
    public const string StartMenuFolderName = "LiangYiLiang";
    public const string StartMenuShortcutName = "LiangYiLiang.lnk";
    public const string StartMenuUninstallName = "Uninstall LiangYiLiang.lnk";
    public const string DesktopShortcutName = "LiangYiLiang.lnk";

    /// <summary>Automated installer tests redirect Start Menu, Desktop and registry writes under this directory.</summary>
    public const string TestRootEnvName = "LIANGYILIANG_INSTALL_TEST_ROOT";

    public static string UninstallCommand(string installDirectory)
    {
        return $"\"{Path.Combine(installDirectory, ExeName)}\" --uninstall";
    }

    public static string AutoStartCommand(string installDirectory)
    {
        return $"\"{Path.Combine(installDirectory, ExeName)}\" --autostart";
    }
}
