using System.Globalization;

namespace Clippy.Core.Config;

public sealed class Settings(string path)
{
    /// <summary>What applies if the file says nothing. Everything not listed is off, 0 or empty.</summary>
    private static readonly Dictionary<string, object?> Defaults = new()
    {
        ["EnableActions"] = true, ["EnableHistory"] = true, ["MaxHistoryEntries"] = 20, ["SkipSecrets"] = true, ["SecurityTimerValue"] = 15,
        ["NotifyScreenshot"] = true, ["MinimizedScreenshotTimer"] = 15,
        ["ShowContentIcon"] = true, ["InstantInsert"] = true, ["AlternativeInsertKeys"] = true, ["CheckForUpdates"] = true,
        ["DrawCutLines"] = true, ["DrawScissors"] = true, ["PixelateSize"] = 8, ["BlurRadius"] = 6, ["AutoGrowOnSmallAspectRatioValue"] = 19.5,
        ["ShowMagnifier"] = true, ["MagnifierSize"] = 32, ["MagnifierPixelSize"] = 4, ["OcrLanguages"] = "deu+eng",
        ["TextEditorWrap"] = true, ["TextEditorLineNumbers"] = true,
    };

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

    // Values of the wrong type count as missing.
    public bool GetBool(string key) => AsBool(Get(key)) ?? AsBool(Defaults.GetValueOrDefault(key)) ?? false;
    public double GetDouble(string key) => AsDouble(Get(key)) ?? AsDouble(Defaults.GetValueOrDefault(key)) ?? 0;
    public int GetInt(string key) => (int)Math.Clamp(Math.Round(GetDouble(key)), int.MinValue, int.MaxValue);
    public string? GetString(string key) => (Get(key) ?? Defaults.GetValueOrDefault(key))?.ToString();

    private static bool? AsBool(object? value) => value switch
    {
        bool b => b,
        string s when bool.TryParse(s, out var b) => b,
        _ => null,
    };

    private static double? AsDouble(object? value) => value switch
    {
        string s => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : null,
        bool or null => null,
        IConvertible n => n.ToDouble(CultureInfo.InvariantCulture),
        _ => null,
    };

    public IReadOnlyList<string> GetStrings(string key) =>
        Get(key) is IEnumerable<object?> list ? list.OfType<string>().ToList() : [];

    public IReadOnlyDictionary<string, object?> GetMap(string key) => Get(key) as Dictionary<string, object?> ?? [];

    private object? Get(string key)
    {
        lock (_lock) return _values.GetValueOrDefault(key);
    }
}
