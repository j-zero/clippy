namespace Clippy.Core.Capture;

/// <summary>Wayland does not reveal the clipboard owner, so the active window decides.</summary>
public sealed class LinuxScreenshotRule(IReadOnlyList<string> screenshotPrograms) : IScreenshotRule
{
    private static readonly string[] KnownTools = ["spectacle", "org.kde.spectacle", "flameshot", "ksnip"];

    public bool IsScreenshot(ClipboardChange c) => c.Source.Any(KnownTools) || c.Source.Any(screenshotPrograms);
}
