namespace LiangYiLiang.Core;

public sealed class SettingsService
{
    private readonly object _gate = new();
    private readonly AppPaths _paths;
    private AppSettings _current = new();
    private bool _loaded;

    public SettingsService(AppPaths paths)
    {
        _paths = paths;
    }

    public AppSettings Current
    {
        get
        {
            lock (_gate)
            {
                EnsureLoaded();
                return _current;
            }
        }
    }

    public AppSettings Load()
    {
        lock (_gate)
        {
            _current = JsonFile.LoadOrDefault(_paths.SettingsFile, () => new AppSettings());
            SettingsRules.Normalize(_current, _paths.DataDirectory);
            _loaded = true;
            return _current;
        }
    }

    public void Save()
    {
        lock (_gate)
        {
            EnsureLoaded();
            SettingsRules.Normalize(_current, _paths.DataDirectory);
            JsonFile.Save(_paths.SettingsFile, _current);
        }
    }

    public void Update(Action<AppSettings> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        lock (_gate)
        {
            EnsureLoaded();
            change(_current);
            SettingsRules.Normalize(_current, _paths.DataDirectory);
            JsonFile.Save(_paths.SettingsFile, _current);
        }
    }

    private void EnsureLoaded()
    {
        if (!_loaded)
        {
            _current = JsonFile.LoadOrDefault(_paths.SettingsFile, () => new AppSettings());
            SettingsRules.Normalize(_current, _paths.DataDirectory);
            _loaded = true;
        }
    }
}
