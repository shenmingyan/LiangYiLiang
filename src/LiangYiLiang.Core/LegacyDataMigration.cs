namespace LiangYiLiang.Core;

public sealed record LegacyMigrationResult(List<string> Moved, List<string> Warnings);

/// <summary>
/// Older builds stored data under %LOCALAPPDATA%\LiangYiLiang. The current
/// build keeps everything beside the executable, so move that known data
/// into the installation folder once and leave no copy on the C: drive.
/// </summary>
public static class LegacyDataMigration
{
    public const string DisableEnvironmentVariable = "LIANGYILIANG_DISABLE_LEGACY_MIGRATION";
    public const string LegacyDirectoryEnvironmentVariable = "LIANGYILIANG_LEGACY_DATA_DIR";
    private static readonly string[] KnownFiles = ["settings.json", "line.json"];
    private static readonly string[] KnownDirectories = ["Images", "Logs", "DragCache"];

    public static string? ResolveLegacyDirectory()
    {
        var disabled = Environment.GetEnvironmentVariable(DisableEnvironmentVariable);
        if (string.Equals(disabled, "1", StringComparison.OrdinalIgnoreCase)
            || string.Equals(disabled, "true", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var overridden = Environment.GetEnvironmentVariable(LegacyDirectoryEnvironmentVariable);
        if (!string.IsNullOrWhiteSpace(overridden))
        {
            return overridden;
        }

        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return string.IsNullOrWhiteSpace(local) ? null : Path.Combine(local, "LiangYiLiang");
    }

    public static LegacyMigrationResult MigrateIfPresent(string? legacyDirectory, string destinationDirectory)
    {
        var result = new LegacyMigrationResult([], []);
        if (string.IsNullOrWhiteSpace(legacyDirectory) || string.IsNullOrWhiteSpace(destinationDirectory))
        {
            return result;
        }

        try
        {
            var source = Path.GetFullPath(legacyDirectory)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var destination = Path.GetFullPath(destinationDirectory)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (string.Equals(source, destination, StringComparison.OrdinalIgnoreCase)
                || !Directory.Exists(source))
            {
                return result;
            }

            Directory.CreateDirectory(destination);
            foreach (var name in KnownFiles)
            {
                MoveFileIfMissing(Path.Combine(source, name), Path.Combine(destination, name), name, result);
            }

            foreach (var name in KnownDirectories)
            {
                MoveDirectoryIfMissing(Path.Combine(source, name), Path.Combine(destination, name), name, result);
            }

            TryDeleteEmptyDirectory(source);
        }
        catch (Exception ex)
        {
            result.Warnings.Add("迁移旧记录时出错：" + ex.Message);
        }

        return result;
    }

    private static void MoveFileIfMissing(string source, string destination, string relative,
        LegacyMigrationResult result)
    {
        try
        {
            if (!File.Exists(source))
            {
                return;
            }

            if (File.Exists(destination) || Directory.Exists(destination))
            {
                return;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.Copy(source, destination, overwrite: false);
            File.Delete(source);
            result.Moved.Add(relative);
        }
        catch (Exception ex)
        {
            result.Warnings.Add("未能迁移 " + relative + "：" + ex.Message);
        }
    }

    private static void MoveDirectoryIfMissing(string source, string destination, string relative,
        LegacyMigrationResult result)
    {
        try
        {
            if (!Directory.Exists(source))
            {
                return;
            }

            if (File.Exists(destination))
            {
                return;
            }

            Directory.CreateDirectory(destination);
            foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
            {
                var inside = Path.GetRelativePath(source, file);
                MoveFileIfMissing(file, Path.Combine(destination, inside), Path.Combine(relative, inside), result);
            }

            foreach (var directory in Directory.EnumerateDirectories(source, "*", SearchOption.AllDirectories)
                         .OrderByDescending(path => path.Length))
            {
                TryDeleteEmptyDirectory(directory);
            }

            TryDeleteEmptyDirectory(source);
        }
        catch (Exception ex)
        {
            result.Warnings.Add("未能迁移 " + relative + "：" + ex.Message);
        }
    }

    private static void TryDeleteEmptyDirectory(string directory)
    {
        try
        {
            if (Directory.Exists(directory) && !Directory.EnumerateFileSystemEntries(directory).Any())
            {
                Directory.Delete(directory, recursive: false);
            }
        }
        catch (Exception)
        {
            // An old empty folder left behind is harmless.
        }
    }
}
