using Clippy.Core.Config;

namespace Clippy.App;

/// <summary>Creates example actions, macros and templates if there is no configuration yet. Existing files are never touched.</summary>
public static class FirstRun
{
    private static readonly string[] Examples = ["Clippy.actions", "Clippy.macros", "Clippy.text.templates"];

    public static void CreateExamples(AppPaths paths)
    {
        if (Directory.Exists(paths.ConfigDir)) return;
        Directory.CreateDirectory(paths.ConfigDir);
        foreach (var name in Examples)
        {
            using var source = typeof(FirstRun).Assembly.GetManifestResourceStream(name)!;
            using var target = File.Create(Path.Combine(paths.ConfigDir, name));
            source.CopyTo(target);
        }
    }
}
