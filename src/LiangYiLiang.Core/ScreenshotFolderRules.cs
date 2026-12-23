namespace LiangYiLiang.Core;

/// <summary>Validation for the user-chosen folder that receives new screenshots.</summary>
public static class ScreenshotFolderRules
{
    public static bool TryNormalize(string? raw, string? dataDirectory, out string normalized, out string error)
    {
        normalized = "";
        error = "";
        if (string.IsNullOrWhiteSpace(raw))
        {
            error = "请选择一个文件夹。";
            return false;
        }

        string full;
        try
        {
            var expanded = Environment.ExpandEnvironmentVariables(raw.Trim().Trim('"'));
            if (!Path.IsPathFullyQualified(expanded))
            {
                error = "请填写完整的文件夹路径，例如 D:\\Screenshots。";
                return false;
            }

            full = Path.GetFullPath(expanded).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }
        catch (Exception)
        {
            error = "这个文件夹路径无效，请重新选择。";
            return false;
        }

        var root = Path.GetPathRoot(full)?.TrimEnd('\\', '/');
        if (full.Length == 0 || string.Equals(full, root, StringComparison.OrdinalIgnoreCase))
        {
            error = "不能直接使用磁盘根目录，请选择一个文件夹。";
            return false;
        }

        if (File.Exists(full))
        {
            error = "这个位置是一个文件，请选择一个文件夹。";
            return false;
        }

        if (!string.IsNullOrWhiteSpace(dataDirectory))
        {
            var data = Path.GetFullPath(dataDirectory)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (string.Equals(full, data, StringComparison.OrdinalIgnoreCase)
                || data.StartsWith(full + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            {
                error = "不能直接使用程序所在的安装文件夹或它的上级文件夹，请选择其他文件夹（例如安装文件夹里的 Images）。";
                return false;
            }
        }

        normalized = full;
        return true;
    }
}
