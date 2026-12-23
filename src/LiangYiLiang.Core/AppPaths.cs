namespace LiangYiLiang.Core;

/// <summary>All mutable application data lives under one local directory.</summary>
public sealed class AppPaths
{
    public AppPaths(string dataDirectory)
    {
        if (string.IsNullOrWhiteSpace(dataDirectory))
        {
            throw new ArgumentException("A data directory is required.", nameof(dataDirectory));
        }

        DataDirectory = Path.GetFullPath(dataDirectory);
    }

    public string DataDirectory { get; }
    public string ImagesDirectory => Path.Combine(DataDirectory, "Images");
    public string DragCacheDirectory => Path.Combine(DataDirectory, "DragCache");
    public string LogDirectory => Path.Combine(DataDirectory, "Logs");
    public string SettingsFile => Path.Combine(DataDirectory, "settings.json");
    public string LineFile => Path.Combine(DataDirectory, "line.json");

    public static AppPaths CreateDefault()
    {
        var overridden = Environment.GetEnvironmentVariable("LIANGYILIANG_DATA_DIR");
        if (!string.IsNullOrWhiteSpace(overridden))
        {
            return new AppPaths(overridden);
        }

        // All user data lives beside the executable, inside the installation
        // directory. There is no hidden copy under %LOCALAPPDATA%.
        return ForBaseDirectory(AppContext.BaseDirectory);
    }

    public static AppPaths ForBaseDirectory(string baseDirectory)
    {
        var full = Path.GetFullPath(baseDirectory).TrimEnd(
            Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return new AppPaths(full);
    }

    public void EnsureCreated()
    {
        Directory.CreateDirectory(DataDirectory);
        Directory.CreateDirectory(ImagesDirectory);
        Directory.CreateDirectory(DragCacheDirectory);
        Directory.CreateDirectory(LogDirectory);
    }

    /// <summary>Converts a stored relative path into a path that is guaranteed to stay inside the data directory.</summary>
    public string Resolve(string relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath))
        {
            throw new ArgumentException("A relative path is required.", nameof(relativePath));
        }

        var combined = Path.GetFullPath(Path.Combine(DataDirectory, relativePath));
        var root = DataDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;
        if (!combined.StartsWith(root, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("The path escapes the application data directory.");
        }

        return combined;
    }

    public string MakeRelative(string fullPath)
    {
        var root = DataDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;
        var normalized = Path.GetFullPath(fullPath);
        if (!normalized.StartsWith(root, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("The file is outside the application data directory.");
        }

        return Path.GetRelativePath(DataDirectory, normalized);
    }
}
