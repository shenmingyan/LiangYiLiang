using System.Text.Json;

namespace LiangYiLiang.Core;

internal static class JsonFile
{
    private static readonly JsonSerializerOptions WriteOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() },
    };

    public static T LoadOrDefault<T>(string path, Func<T> fallback)
        where T : notnull
    {
        if (!File.Exists(path))
        {
            return fallback();
        }

        try
        {
            var json = File.ReadAllText(path);
            var value = JsonSerializer.Deserialize<T>(json, WriteOptions);
            return value ?? fallback();
        }
        catch (JsonException)
        {
            Quarantine(path);
            return fallback();
        }
    }

    public static void Save<T>(string path, T value)
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var temporary = path + ".tmp-" + Guid.NewGuid().ToString("N");
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(value, WriteOptions));
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary))
            {
                File.Delete(temporary);
            }
        }
    }

    private static void Quarantine(string path)
    {
        try
        {
            var backup = path + ".corrupt-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
            File.Move(path, backup, overwrite: true);
        }
        catch (IOException)
        {
            // A read-only or locked file must not keep the app from starting.
        }
        catch (UnauthorizedAccessException)
        {
            // Same as above: start with a clean state and leave the file alone.
        }
    }
}
