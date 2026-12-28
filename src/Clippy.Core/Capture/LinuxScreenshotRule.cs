namespace Clippy.Core.Capture;

/// <summary>Wayland does not reveal the clipboard owner, so the active window decides.</summary>
public sealed class LinuxScreenshotRule(IReadOnlyList<string> screenshotPrograms) : IScreenshotRule
{
    /// <summary>Stands for the screenshot function built into GNOME.</summary>
    public const string GnomeShell = "gnome-shell";
    private static readonly string[] KnownTools = [GnomeShell, "spectacle", "org.kde.spectacle", "flameshot", "ksnip"];

    public bool IsScreenshot(ClipboardChange c) => c.Source.Any(KnownTools) || c.Source.Any(screenshotPrograms);
}
