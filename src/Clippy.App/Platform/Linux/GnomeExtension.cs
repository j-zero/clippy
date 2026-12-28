using System.Text.RegularExpressions;
using Clippy.Core;

namespace Clippy.App.Platform.Linux;

/// <summary>
/// GNOME tells only its own extensions which window is active. Ours is copied to the user's extensions; GNOME loads it at the next login.
/// </summary>
internal static partial class GnomeExtension
{
    private const string Id = "clippy@j-zero.de", Schema = "org.gnome.shell", Key = "enabled-extensions";
    private static readonly string[] Files = ["metadata.json", "extension.js"];

    private static string Folder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify),
        "gnome-shell", "extensions", Id);

    public static bool IsInstalled => File.Exists(Path.Combine(Folder, Files[1]));

    public static async Task SetAsync(bool installed)
    {
        if (installed) CopyFiles();
        var enabled = Parse(await RunAsync("get", Schema, Key));
        var wanted = enabled.Where(id => id != Id).Concat(installed ? [Id] : []).ToList();
        if (!wanted.SequenceEqual(enabled)) await RunAsync("set", Schema, Key, Format(wanted));
        if (!installed && Directory.Exists(Folder)) Directory.Delete(Folder, true);
    }

    /// <summary>After an update of Clippy.</summary>
    public static void Refresh()
    {
        if (IsInstalled) CopyFiles();
    }

    private static void CopyFiles()
    {
        Directory.CreateDirectory(Folder);
        foreach (var file in Files)
        {
            using var source = typeof(GnomeExtension).Assembly.GetManifestResourceStream("gnome/" + file)!;
            using var target = File.Create(Path.Combine(Folder, file));
            source.CopyTo(target);
        }
    }

    /// <summary>Reads a list as gsettings prints it, e.g. "['a', 'b']" or "@as []".</summary>
    internal static List<string> Parse(string list) => [.. ItemRegex().Matches(list).Select(m => m.Groups[1].Value)];
    internal static string Format(IEnumerable<string> items) => "[" + string.Join(", ", items.Select(i => $"'{i}'")) + "]";

    private static async Task<string> RunAsync(params string[] args)
    {
        var result = await ExternalProgram.RunAsync("gsettings", args, timeout: TimeSpan.FromSeconds(10));
        return result.ExitCode == 0 ? result.Output : throw new IOException("GNOME-Einstellung nicht möglich: " + result.Error.Trim());
    }

    [GeneratedRegex("'([^']*)'")]
    private static partial Regex ItemRegex();
}
