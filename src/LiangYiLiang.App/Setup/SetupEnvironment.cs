using System;
using System.IO;

namespace LiangYiLiang.Setup;

/// <summary>
/// Real per-user Windows locations. A test-only override redirects the
/// Desktop, Start Menu and registry simulation under one directory so the
/// installer can be exercised without touching the signed-in user's profile.
/// </summary>
public sealed class SetupEnvironment
{
    private SetupEnvironment(
        string desktopDirectory,
        string startMenuProgramsDirectory,
        string localAppDataDirectory,
        bool useIsolatedStore,
        string? isolatedRoot)
    {
        DesktopDirectory = desktopDirectory;
        StartMenuProgramsDirectory = startMenuProgramsDirectory;
        LocalAppDataDirectory = localAppDataDirectory;
        UseIsolatedStore = useIsolatedStore;
        IsolatedRoot = isolatedRoot;
        DefaultInstallDirectory = useIsolatedStore
            ? Path.Combine(localAppDataDirectory, "Programs", SetupConstants.BundleName)
            : ChoosePreferredInstallDirectory(localAppDataDirectory);
    }

    public string DesktopDirectory { get; }
    public string StartMenuProgramsDirectory { get; }
    public string LocalAppDataDirectory { get; }
    public bool UseIsolatedStore { get; }
    public string? IsolatedRoot { get; }

    public string StartMenuFolder =>
        Path.Combine(StartMenuProgramsDirectory, SetupConstants.StartMenuFolderName);

    public string DefaultInstallDirectory { get; }

    private static string ChoosePreferredInstallDirectory(string localAppDataDirectory)
    {
        try
        {
            foreach (var drive in DriveInfo.GetDrives())
            {
                if (!drive.IsReady || drive.DriveType != DriveType.Fixed)
                {
                    continue;
                }

                if (string.Equals(drive.Name.TrimEnd('\\', '/'), "C:", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                return Path.Combine(drive.Name, SetupConstants.BundleName);
            }
        }
        catch (Exception)
        {
            // Fall through to the per-user C: location when no other fixed disk exists.
        }

        return Path.Combine(localAppDataDirectory, "Programs", SetupConstants.BundleName);
    }

    public string IsolatedRegistryFile =>
        Path.Combine(IsolatedRoot ?? LocalAppDataDirectory, "registry.json");

    public static SetupEnvironment Resolve()
    {
        var testRoot = Environment.GetEnvironmentVariable(SetupConstants.TestRootEnvName);
        if (!string.IsNullOrWhiteSpace(testRoot))
        {
            var root = Path.GetFullPath(testRoot);
            return new SetupEnvironment(
                Path.Combine(root, "Desktop"),
                Path.Combine(root, "StartMenu", "Programs"),
                Path.Combine(root, "LocalAppData"),
                useIsolatedStore: true,
                isolatedRoot: root);
        }

        var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        var programs = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "Microsoft", "Windows", "Start Menu", "Programs");
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return new SetupEnvironment(desktop, programs, local, useIsolatedStore: false, isolatedRoot: null);
    }
}
