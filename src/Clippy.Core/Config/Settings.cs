using System.Globalization;

namespace Clippy.Core.Config;

public sealed class Settings(string path)
{
    private readonly Lock _lock = new();
    private Dictionary<string, object?> _values = [];

    public string FilePath => path;

    /// <summary>Loads the file. On invalid JSON the previous values stay active and the exception is passed on.</summary>
    public void Load()
    {
        var values = File.Exists(path) ? LenientJson.ParseObject(File.ReadAllText(path)) : [];
        lock (_lock) _values = values;
    }

    public void Set(string key, object? value)
    {
        lock (_lock)
        {
            _values[key] = value;
            AppPaths.WriteAtomic(path, LenientJson.Serialize(_values));
        }
    }

    public bool GetBool(string key, bool fallback = false) => Get(key) switch
    {
        bool b => b,
        string s when bool.TryParse(s, out var b) => b,
        _ => fallback,
    };

    public double GetDouble(string key, double fallback = 0) => Get(key) switch
    {
        string s => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : fallback,
        bool or null => fallback,
        IConvertible n => n.ToDouble(CultureInfo.InvariantCulture),
        _ => fallback,
    };

    public int GetInt(string key, int fallback = 0) => (int)Math.Round(GetDouble(key, fallback));

    public string? GetString(string key, string? fallback = null) => Get(key)?.ToString() ?? fallback;

    public IReadOnlyList<string> GetStrings(string key) =>
        Get(key) is IEnumerable<object?> list ? list.OfType<string>().ToList() : [];

    public IReadOnlyDictionary<string, object?> GetMap(string key) => Get(key) as Dictionary<string, object?> ?? [];

    private object? Get(string key)
    {
        lock (_lock) return _values.GetValueOrDefault(key);
    }
}
