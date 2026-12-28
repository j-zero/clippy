using Clippy.Core.Automation;
using Clippy.Core.Capture;
using Clippy.Core.Config;
using SkiaSharp;

namespace Clippy.App.Platform;

public interface IImageClipboard
{
    Task<SKBitmap?> GetImageAsync();
    Task SetImageAsync(SKBitmap image);
}

/// <param name="IsOwn">The content was written by Clippy.</param>
/// <param name="IsSecret">Marked as confidential by a password manager.</param>
public sealed record ClipboardSnapshot(ClipboardContent Content, string? Text, IReadOnlyList<string> Files, bool IsOwn, bool IsSecret)
{
    public static readonly ClipboardSnapshot Empty = new(ClipboardContent.None, null, [], false, false);
}

public interface ISystemClipboard : IImageClipboard
{
    /// <summary>Raised on any thread after the content changed.</summary>
    event Action? Changed;
    void StartWatching();
    Task<ClipboardSnapshot> ReadAsync();
    Task SetTextAsync(string text);
    Task SetHtmlAsync(string html);
    Task SetFilesAsync(IEnumerable<string> paths);
    Task ClearAsync();
}

public enum Hotkey { QuickMenu, PastePlain, MagicPaste }

/// <summary>Everything Clippy needs from the desktop besides the clipboard.</summary>
public interface IDesktop
{
    event Action<Hotkey>? HotkeyPressed;
    SourceWindow ActiveWindow { get; }
    /// <summary>Adds what the platform knows about the origin of a clipboard change.</summary>
    ClipboardChange Describe(ClipboardSnapshot snapshot);
    IScreenshotRule ScreenshotRule(Settings settings);
    Task NotifyAsync(string title, string text, Action? onClick = null);
    /// <summary>Presses Shift+Insert or Ctrl+V in the active window.</summary>
    Task PasteAsync(bool shiftInsert);
    Task TypeAsync(string text);
    /// <summary>Settings that only exist on this desktop.</summary>
    IReadOnlyList<DesktopOption> Options => [];
}

public sealed record DesktopOption(string Name, string Explanation, Func<bool> IsOn, Func<bool, Task> SetAsync);
