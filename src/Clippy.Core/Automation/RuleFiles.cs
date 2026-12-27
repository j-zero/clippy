using Clippy.Core.Config;

namespace Clippy.Core.Automation;

/// <summary>An action or macro as it stands in its file.</summary>
public sealed record RuleEntry(string File, string Name, bool IsAction, Dictionary<string, object?> Definition);

/// <summary>Changes single entries of the rule files. All other entries and unknown keys stay as they are.</summary>
public static class RuleFiles
{
    public static IReadOnlyList<RuleEntry> Load(AppPaths paths) =>
        [.. Read(paths, ".actions", "actions", true), .. Read(paths, ".macros", "macros", false)];

    public static string DefaultFile(AppPaths paths, bool action) => paths.ConfigFile(action ? "Clippy.actions" : "Clippy.macros");

    private static IEnumerable<RuleEntry> Read(AppPaths paths, string extension, string folder, bool action)
    {
        foreach (var file in paths.ConfigFiles(extension, folder))
        {
            Dictionary<string, object?> entries;
            try { entries = LenientJson.ParseObject(File.ReadAllText(file)); }
            catch (FormatException) { continue; } // reported when the rules are loaded; must not be overwritten
            foreach (var (name, value) in entries)
                if (value is Dictionary<string, object?> definition && definition.GetValueOrDefault("Spacer") is not true)
                    yield return new RuleEntry(file, name, action, definition);
        }
    }

    /// <summary>Checks and writes an entry. <paramref name="oldName"/> is null for a new one.</summary>
    /// <exception cref="FormatException">The rule is not valid or the name is taken.</exception>
    public static void Save(RuleEntry entry, string? oldName)
    {
        if (string.IsNullOrWhiteSpace(entry.Name)) throw new FormatException("Bitte einen Namen eingeben.");
        try { _ = entry.IsAction ? new ClippyAction(entry.Name, entry.Definition).Pipeline : new Macro(entry.Name, entry.Definition).Pipeline; }
        catch (ArgumentException e) { throw new FormatException("Ungültiger regulärer Ausdruck: " + e.Message, e); }
        Change(entry.File, entries =>
        {
            if (entry.Name != oldName && entries.Any(e => e.Key == entry.Name)) throw new FormatException($"„{entry.Name}“ gibt es schon.");
            var changed = new KeyValuePair<string, object?>(entry.Name, entry.Definition);
            var index = entries.FindIndex(e => e.Key == oldName);
            if (index < 0) entries.Add(changed);
            else entries[index] = changed;
        });
    }

    public static void Delete(RuleEntry entry) => Change(entry.File, entries => entries.RemoveAll(e => e.Key == entry.Name));

    private static void Change(string file, Action<List<KeyValuePair<string, object?>>> change)
    {
        var entries = File.Exists(file) ? LenientJson.ParseObject(File.ReadAllText(file)).ToList() : [];
        change(entries);
        // Comments and own formatting are lost when writing, so keep what was there.
        if (File.Exists(file)) File.Copy(file, file + ".bak", overwrite: true);
        AppPaths.WriteAtomic(file, LenientJson.Serialize(new Dictionary<string, object?>(entries)));
    }
}
