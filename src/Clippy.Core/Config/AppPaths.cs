namespace Clippy.Core.Config;

/// <summary>Where Clippy keeps its files. Config follows the XDG base directory convention.</summary>
public sealed class AppPaths(string configDir, string picturesDir, string documentsDir)
{
    public string ConfigDir { get; } = configDir;
    public string PicturesDir { get; } = picturesDir;
    public string DocumentsDir { get; } = documentsDir;

    public static AppPaths Default()
    {
        static string Folder(Environment.SpecialFolder f) =>
            Environment.GetFolderPath(f, Environment.SpecialFolderOption.DoNotVerify);
        return new AppPaths(
            Path.Combine(Folder(Environment.SpecialFolder.ApplicationData), "clippy"),
            Path.Combine(Folder(Environment.SpecialFolder.MyPictures), "Clippy"),
            Path.Combine(Folder(Environment.SpecialFolder.MyDocuments), "Clippy"));
    }

    /// <summary>
    /// Resolves a config file ignoring case, since the Windows version used "Clippy.settings"
    /// and "clippy.settings" interchangeably.
    /// </summary>
    public string ConfigFile(string name)
    {
        if (Directory.Exists(ConfigDir))
            foreach (var file in Directory.EnumerateFiles(ConfigDir))
                if (string.Equals(Path.GetFileName(file), name, StringComparison.OrdinalIgnoreCase))
                    return file;
        return Path.Combine(ConfigDir, name);
    }

    /// <summary>All files with the extension in the config directory and in the given optional subfolder.</summary>
    public IReadOnlyList<string> ConfigFiles(string extension, string subfolder)
    {
        var result = new List<string>();
        foreach (var dir in new[] { ConfigDir, Path.Combine(ConfigDir, subfolder) })
            if (Directory.Exists(dir))
                result.AddRange(Directory.EnumerateFiles(dir)
                    .Where(f => f.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
                    .Order(StringComparer.OrdinalIgnoreCase));
        return result;
    }

    public static string NewFileName(string directory, string extension, DateTime now)
    {
        var stem = "Clippy-" + now.ToString("yyyy-MM-dd-HH-mm-ss");
        for (var i = 0; ; i++)
        {
            var path = Path.Combine(directory, $"{stem}-{i}{extension}");
            if (!File.Exists(path)) return path;
        }
    }

    /// <summary>Writes via a temp file so readers and file watchers never see a half-written file.</summary>
    public static void WriteAtomic(string path, string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".tmp";
        File.WriteAllText(temp, content);
        File.Move(temp, path, overwrite: true);
    }
}
