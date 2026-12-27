using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Clippy.Core.Text;
using SkiaSharp;

namespace Clippy.Core.Automation;

/// <summary>A list of functions as used by actions and macros. Values are strings or <see cref="SKBitmap"/>s.</summary>
public sealed class FunctionPipeline
{
    private static readonly TimeSpan RegexTimeout = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan ScriptTimeout = TimeSpan.FromSeconds(10);
    private readonly List<(string Name, object? Parameter)> _steps = [];

    /// <summary>
    /// Accepts the current format ([{"Trim": null}, …]) and the original one, where functions are
    /// plain names and the parameters sit next to the list ("ReplacementParameters", "RunParameters").
    /// </summary>
    public FunctionPipeline(IReadOnlyDictionary<string, object?> definition)
    {
        if (definition.GetValueOrDefault("Functions") is not List<object?> functions) return;
        foreach (var entry in functions)
        {
            switch (entry)
            {
                case Dictionary<string, object?> map:
                    foreach (var (name, parameter) in map) _steps.Add((name.ToLowerInvariant(), parameter));
                    break;
                case string name:
                    var key = name.ToLowerInvariant();
                    _steps.Add((key, definition.GetValueOrDefault(key == "replace" ? "ReplacementParameters" : name + "Parameters")));
                    break;
                default: throw new FormatException("Ungültiger Eintrag in \"Functions\".");
            }
        }
        foreach (var (name, _) in _steps)
            if (!Names.Contains(name, StringComparer.OrdinalIgnoreCase)) throw new FormatException($"Unbekannte Funktion \"{name}\".");
    }

    /// <summary>All functions as they are written in the files.</summary>
    public static readonly IReadOnlyList<string> Names =
    [
        "Trim", "TrimStart", "TrimEnd", "ToUpperCase", "ToLowerCase", "ToTitleCase", "ToUpperCaseInvariant", "ToLowerCaseInvariant",
        "RemoveWhitespaces", "RemoveFormat", "Replace", "Set", "FromBase64To", "Script", "Run", "Sleep", "Nop",
    ];

    public IEnumerable<(string Name, object? Parameter)> Steps =>
        _steps.Select(s => (Names.First(n => n.Equals(s.Name, StringComparison.OrdinalIgnoreCase)), s.Parameter));

    /// <param name="preview">Only shows what would happen: no waiting and no other programs.</param>
    public async Task<object> RunAsync(object input, VariableExpander variables, Action<string, IReadOnlyList<string>>? launch = null, bool preview = false)
    {
        var result = input;
        foreach (var (name, parameter) in _steps)
        {
            if (preview && (name is "sleep" or "run" or "script")) continue;
            if (name == "sleep")
            {
                await Task.Delay(Convert.ToInt32(parameter, CultureInfo.InvariantCulture));
                continue;
            }
            if (result is not string s) continue;
            result = name switch
            {
                "trim" => s.Trim(),
                "trimstart" => s.TrimStart(),
                "trimend" => s.TrimEnd(),
                "touppercase" => s.ToUpper(),
                "tolowercase" => s.ToLower(),
                "touppercaseinvariant" => s.ToUpperInvariant(),
                "tolowercaseinvariant" => s.ToLowerInvariant(),
                "totitlecase" => CultureInfo.CurrentCulture.TextInfo.ToTitleCase(s),
                "removewhitespaces" => Regex.Replace(s, @"\s+", ""),
                "set" => await variables.ExpandAsync(parameter as string ?? "", s),
                "replace" => Replace(s, Map(parameter, name)),
                "frombase64to" => FromBase64(s, parameter as string),
                "script" => await Script(s, Map(parameter, name), variables),
                "run" => await Run(s, Map(parameter, name), variables, launch ?? Launch),
                _ => s,
            };
        }
        return result;
    }

    private static Dictionary<string, object?> Map(object? parameter, string function) =>
        parameter as Dictionary<string, object?> ?? throw new FormatException($"\"{function}\" braucht Parameter.");

    private static string Replace(string input, Dictionary<string, object?> p)
    {
        var options = RegexOptions.None;
        if (p.GetValueOrDefault("RegExOptions") is Dictionary<string, object?> flags)
            foreach (var (key, value) in flags)
                if (IsTrue(value) && Enum.TryParse<RegexOptions>(key, true, out var flag)) options |= flag;
        return Regex.Replace(input, p.GetValueOrDefault("Pattern") as string ?? "",
            p.GetValueOrDefault("Replacement") as string ?? "", options, RegexTimeout);
    }

    private static bool IsTrue(object? value) =>
        value is true || value?.ToString()?.ToLowerInvariant() is "true" or "on" or "yes" or "1";

    private static object FromBase64(string s, string? target)
    {
        try
        {
            var bytes = Convert.FromBase64String(s[(s.StartsWith("data:") ? s.IndexOf(',') + 1 : 0)..]);
            return target?.ToLowerInvariant() == "image" ? SKBitmap.Decode(bytes) ?? (object)s : Encoding.UTF8.GetString(bytes);
        }
        catch (FormatException) { return s; }
    }

    private static async Task<string> Run(string data, Dictionary<string, object?> p, VariableExpander variables,
        Action<string, IReadOnlyList<string>> launch)
    {
        var (command, arguments) = await CommandLine(data, p, variables);
        launch(command, arguments);
        return data;
    }

    /// <summary>The program gets the text as its input and its output becomes the new text.</summary>
    private static async Task<string> Script(string data, Dictionary<string, object?> p, VariableExpander variables)
    {
        var (command, arguments) = await CommandLine(data, p, variables);
        var result = await ExternalProgram.RunAsync(command, arguments, data, ScriptTimeout);
        if (result.ExitCode != 0) throw new IOException($"„{command}“ meldet einen Fehler: {result.Error.Trim()}");
        // Programs end their output with a line break that is not part of the text.
        return result.Output.EndsWith("\r\n") ? result.Output[..^2] : result.Output.EndsWith('\n') ? result.Output[..^1] : result.Output;
    }

    private static async Task<(string Command, List<string> Arguments)> CommandLine(string data, Dictionary<string, object?> p, VariableExpander variables)
    {
        // Only the configured command line is split into arguments. Clipboard text is inserted afterwards and
        // so always stays inside its argument; it can neither add arguments nor choose the program.
        var command = p.GetValueOrDefault("Command") as string ?? throw new FormatException("Es fehlt \"Command\".");
        var arguments = new List<string>();
        foreach (var part in SplitArguments(p.GetValueOrDefault("Arguments") as string ?? ""))
            arguments.Add(await variables.ExpandAsync(part, data));
        return (command, arguments);
    }

    private static void Launch(string command, IReadOnlyList<string> arguments) =>
        Process.Start(new ProcessStartInfo(command, arguments) { UseShellExecute = false })?.Dispose();

    public static List<string> SplitArguments(string line)
    {
        var result = new List<string>();
        var current = new StringBuilder();
        var quoted = false;
        var started = false;
        for (var i = 0; i < line.Length; i++)
        {
            // Placeholders may contain blanks and quotes, so copy them as a unit.
            if (string.CompareOrdinal(line, i, "${{", 0, 3) == 0 && line.IndexOf("}}", i, StringComparison.Ordinal) is var end and >= 0)
            {
                current.Append(line, i, end + 2 - i);
                i = end + 1;
                started = true;
            }
            else if (line[i] == '"') { quoted = !quoted; started = true; }
            else if (char.IsWhiteSpace(line[i]) && !quoted)
            {
                if (started) result.Add(current.ToString());
                current.Clear();
                started = false;
            }
            else { current.Append(line[i]); started = true; }
        }
        if (started) result.Add(current.ToString());
        return result;
    }
}
