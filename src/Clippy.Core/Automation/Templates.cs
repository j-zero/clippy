using Clippy.Core.Config;

namespace Clippy.Core.Automation;

public enum TemplateKind { Text, Html, Image }

/// <param name="Source">The template text itself, or the path if <paramref name="IsFile"/> is set.</param>
public sealed record Template(string Name, TemplateKind Kind, string Source, bool IsFile)
{
    public string ReadText() => IsFile ? File.ReadAllText(Source) : Source;

    public static IReadOnlyList<Template> Load(AppPaths paths, Action<string> onError)
    {
        var result = new Dictionary<string, Template>();
        var file = paths.ConfigFile("clippy.text.templates");
        try
        {
            if (File.Exists(file))
                foreach (var (name, value) in LenientJson.ParseObject(File.ReadAllText(file)))
                    if (value is string text) result[name] = new Template(name, TemplateKind.Text, text, false);
        }
        catch (Exception e) when (e is FormatException or IOException) { onError($"{Path.GetFileName(file)}: {e.Message}"); }

        var folder = Path.Combine(paths.ConfigDir, "templates");
        if (Directory.Exists(folder))
            foreach (var path in Directory.EnumerateFiles(folder).Order(StringComparer.OrdinalIgnoreCase))
            {
                TemplateKind? kind = Path.GetExtension(path).ToLowerInvariant() switch
                {
                    ".txt" => TemplateKind.Text,
                    ".htm" or ".html" => TemplateKind.Html,
                    ".png" or ".jpg" or ".jpeg" => TemplateKind.Image,
                    _ => null,
                };
                var name = Path.GetFileNameWithoutExtension(path);
                if (kind != null) result[name] = new Template(name, kind.Value, path, true);
            }
        return result.Values.ToList();
    }
}
