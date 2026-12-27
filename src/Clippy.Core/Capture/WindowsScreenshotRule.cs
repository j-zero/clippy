namespace Clippy.Core.Capture;

/// <param name="HasOwnerWindow">False if GetClipboardOwner returned no window.</param>
/// <param name="UpdateParameter">wParam of WM_CLIPBOARDUPDATE.</param>
public sealed record WindowsClipboardChange(
    ClipboardContent Content, bool IsOwn, SourceProcesses Source,
    bool HasOwnerWindow, long UpdateParameter, string? OwnerCommandLine, bool SnippingToolRunning)
    : ClipboardChange(Content, IsOwn, Source);

/// <summary>
/// The heuristics of the original Windows version. The Windows backend only has to fill in
/// <see cref="WindowsClipboardChange"/>; every decision is made here.
/// </summary>
public sealed class WindowsScreenshotRule(IReadOnlyList<string> screenshotPrograms, IReadOnlyList<string> excludedForegroundPrograms)
    : IScreenshotRule
{
    private const long PrintScreenUpdate = 3; // undocumented, observed for the print screen key

    public bool IsScreenshot(ClipboardChange change) =>
        change.Source.Any(screenshotPrograms)
        || change is WindowsClipboardChange c && (IsPrintScreen(c) || IsSnipAndSketch(c));

    private static bool IsPrintScreen(WindowsClipboardChange c) =>
        !c.HasOwnerWindow && c.UpdateParameter == PrintScreenUpdate;

    /// <summary>
    /// Win+Shift+S writes through the clipboard service. So do other programs, which is why some foreground
    /// programs (e.g. Excel) are excluded, and an open Snipping Tool window means the image came from there.
    /// </summary>
    private bool IsSnipAndSketch(WindowsClipboardChange c) =>
        c.HasOwnerWindow
        && SourceProcesses.Is(c.Source.Owner, "svchost")
        && c.OwnerCommandLine?.Contains("ClipboardSvcGroup") == true
        && c.Source.Foreground is { } foreground
        && !SourceProcesses.Is(foreground, "ScreenClippingHost")
        && !excludedForegroundPrograms.Contains(foreground, StringComparer.OrdinalIgnoreCase)
        && !c.SnippingToolRunning;
}
