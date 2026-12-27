using Clippy.Core.Config;

namespace Clippy.App;

/// <summary>Reports changes in the config directory, bundled so that saving several files causes one reload.</summary>
public sealed class ConfigWatcher : IDisposable
{
    private static readonly string[] Extensions = [".settings", ".actions", ".macros", ".templates", ".txt", ".htm", ".html", ".png", ".jpg", ".jpeg"];
    private readonly FileSystemWatcher _watcher;
    private readonly Timer _debounce;

    public ConfigWatcher(AppPaths paths, Action reload)
    {
        Directory.CreateDirectory(paths.ConfigDir);
        _debounce = new Timer(_ => reload());
        _watcher = new FileSystemWatcher(paths.ConfigDir) { IncludeSubdirectories = true };
        _watcher.Changed += OnChange;
        _watcher.Created += OnChange;
        _watcher.Deleted += OnChange;
        _watcher.Renamed += OnChange;
        _watcher.EnableRaisingEvents = true;
    }

    private void OnChange(object sender, FileSystemEventArgs e)
    {
        if (Extensions.Contains(Path.GetExtension(e.FullPath).ToLowerInvariant()))
            _debounce.Change(TimeSpan.FromMilliseconds(300), Timeout.InfiniteTimeSpan);
    }

    public void Dispose()
    {
        _watcher.Dispose();
        _debounce.Dispose();
    }
}
