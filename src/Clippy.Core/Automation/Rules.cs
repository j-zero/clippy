using System.Text.RegularExpressions;
using Clippy.Core.Config;

namespace Clippy.Core.Automation;

/// <summary>The window that was active when something was copied. Fields are null if the desktop does not tell.</summary>
public sealed record SourceWindow(string? ProcessName, string? CommandLine, string? Title)
{
    public static readonly SourceWindow Unknown = new(null, null, null);
}

public sealed class ClippyAction
{
    private static readonly TimeSpan RegexTimeout = TimeSpan.FromSeconds(1);
    private readonly Dictionary<string, Regex> _conditions = [];

    public ClippyAction(string name, Dictionary<string, object?> definition)
    {
        Name = name;
        Enabled = definition.GetValueOrDefault("Enabled") is true or "true" or "True";
        Pipeline = new FunctionPipeline(definition);
        if (definition.GetValueOrDefault("Conditions") is Dictionary<string, object?> conditions)
            foreach (var (key, value) in conditions)
                if (value is string pattern) _conditions[key] = new Regex(pattern, RegexOptions.None, RegexTimeout);
    }

    public string Name { get; }
    public bool Enabled { get; }
    public FunctionPipeline Pipeline { get; }

    public bool Matches(string content, SourceWindow source) => Enabled && _conditions.All(c => c.Key switch
    {
        "Content" => IsMatch(c.Value, content),
        "ProcessName" => IsMatch(c.Value, source.ProcessName),
        "CommandLine" => IsMatch(c.Value, source.CommandLine),
        "WindowTitle" => IsMatch(c.Value, source.Title),
        _ => true,
    });

    private static bool IsMatch(Regex regex, string? value)
    {
        try { return value != null && regex.IsMatch(value); }
        catch (RegexMatchTimeoutException) { return false; }
    }
}

public sealed class Macro(string name, Dictionary<string, object?> definition)
{
    public string Name { get; } = name;
    public int Index { get; } = definition.GetValueOrDefault("Index") is double d ? (int)d : int.MinValue;
    public bool IsSpacer { get; } = definition.GetValueOrDefault("Spacer") is true;
    public bool Hidden { get; } = definition.GetValueOrDefault("Hidden") is true;
    public FunctionPipeline Pipeline { get; } = new(definition);
}

/// <summary>Loads all rule files. A broken file or entry is reported and skipped, never fatal.</summary>
public static class RuleLoader
{
    public static IReadOnlyList<ClippyAction> LoadActions(AppPaths paths, Action<string> onError) =>
        Load(paths.ConfigFiles(".actions", "actions"), (n, d) => new ClippyAction(n, d), onError);

    public static IReadOnlyList<Macro> LoadMacros(AppPaths paths, Action<string> onError) =>
        Load(paths.ConfigFiles(".macros", "macros"), (n, d) => new Macro(n, d), onError).OrderBy(m => m.Index).ToList();

    private static List<T> Load<T>(IEnumerable<string> files, Func<string, Dictionary<string, object?>, T> create, Action<string> onError)
    {
        var result = new List<T>();
        foreach (var file in files)
        {
            Dictionary<string, object?> entries;
            try { entries = LenientJson.ParseObject(File.ReadAllText(file)); }
            catch (Exception e) when (e is FormatException or IOException or UnauthorizedAccessException)
            {
                onError($"{Path.GetFileName(file)}: {e.Message}");
                continue;
            }
            foreach (var (name, value) in entries)
            {
                try
                {
                    result.Add(create(name, value as Dictionary<string, object?> ?? throw new FormatException("Objekt erwartet.")));
                }
                catch (Exception e) when (e is FormatException or ArgumentException)
                {
                    onError($"{Path.GetFileName(file)}, \"{name}\": {e.Message}");
                }
            }
        }
        return result;
    }
}
