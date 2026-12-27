using System.Diagnostics;

namespace Clippy.App;

public static class Shell
{
    /// <summary>Attaching files needs a mail program interface that only exists on Linux (xdg-email).</summary>
    public static bool CanSendMail => OperatingSystem.IsLinux();

    public static void Open(string folder)
    {
        Directory.CreateDirectory(folder);
        OpenDefault(folder);
    }

    public static void OpenLink(string url) => OpenDefault(url);

    public static void SendByMail(string attachment) => Run("xdg-email", "--attach", attachment);

    /// <summary>Opens the file with the given program, or with the system default if none is configured.</summary>
    public static void OpenWith(string? program, string file)
    {
        if (string.IsNullOrWhiteSpace(program)) OpenDefault(file);
        else Run(program, file);
    }

    private static void OpenDefault(string path)
    {
        if (OperatingSystem.IsWindows()) Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })?.Dispose();
        else Run("xdg-open", path);
    }

    private static void Run(string program, params string[] args)
    {
        try { Process.Start(new ProcessStartInfo(program, args) { UseShellExecute = false })?.Dispose(); }
        catch (System.ComponentModel.Win32Exception e) { throw new IOException($"{program} konnte nicht gestartet werden: {e.Message}", e); }
    }
}
