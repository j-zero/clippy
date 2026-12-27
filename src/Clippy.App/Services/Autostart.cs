using System.Runtime.Versioning;
using Microsoft.Win32;

namespace Clippy.App;

/// <summary>Starts Clippy at login: XDG autostart entry on Linux, Run key on Windows.</summary>
public static class Autostart
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run", RunValue = "Clippy";

    private static string EntryFile => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.DoNotVerify),
        "autostart", "org.clippy.App.desktop");

    public static bool IsEnabled => OperatingSystem.IsWindows() ? IsInRegistry() : File.Exists(EntryFile);

    public static void Set(bool enabled)
    {
        if (OperatingSystem.IsWindows()) { SetInRegistry(enabled); return; }
        if (!enabled) { File.Delete(EntryFile); return; }
        Directory.CreateDirectory(Path.GetDirectoryName(EntryFile)!);
        File.WriteAllText(EntryFile, Entry(Environment.ProcessPath!));
    }

    [SupportedOSPlatform("windows")]
    private static bool IsInRegistry()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        return key?.GetValue(RunValue) != null;
    }

    [SupportedOSPlatform("windows")]
    private static void SetInRegistry(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (enabled) key.SetValue(RunValue, $"\"{Environment.ProcessPath}\"");
        else key.DeleteValue(RunValue, throwOnMissingValue: false);
    }

    internal static string Entry(string program)
    {
        // Quoting rules of the desktop entry specification; % starts a field code and must be doubled.
        var quoted = program.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("`", "\\`").Replace("$", "\\$").Replace("%", "%%");
        return $"[Desktop Entry]\nType=Application\nName=Clippy\nIcon=org.clippy.App\nExec=\"{quoted.Replace("\\", "\\\\")}\"\n";
    }
}
