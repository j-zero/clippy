namespace Clippy.Core.Capture;

[Flags]
public enum ClipboardContent { None = 0, Text = 1, Image = 2, Files = 4 }

public enum ChangeKind
{
    /// <summary>Written by Clippy itself or by an ignored program.</summary>
    Ignored,
    Screenshot,
    /// <summary>Follow-up event of a screenshot already reported.</summary>
    RepeatedScreenshot,
    Text,
    Other,
}

/// <summary>Decides whether a clipboard change is a screenshot. One implementation per platform.</summary>
public interface IScreenshotRule
{
    bool IsScreenshot(ClipboardChange change);
}

public record ClipboardChange(ClipboardContent Content, bool IsOwn, SourceProcesses Source)
{
    public bool HasImage => Content.HasFlag(ClipboardContent.Image);
}

/// <param name="Owner">Process that wrote the clipboard, null if unknown.</param>
/// <param name="Foreground">Process of the active window, null if unknown.</param>
public sealed record SourceProcesses(string? Owner, string? Foreground)
{
    public bool Any(IEnumerable<string> names) => names.Any(n => Is(Owner, n) || Is(Foreground, n));

    /// <summary>Also accepts names with ".exe". Linux shortens process names to 15 characters.</summary>
    public static bool Is(string? process, string name)
    {
        if (process == null) return false;
        name = name.Trim();
        if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name[..^4];
        return string.Equals(process, name, StringComparison.OrdinalIgnoreCase)
            || process.Length == 15 && name.StartsWith(process, StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>Classifies clipboard changes. Knows nothing about windows, notifications or settings files.</summary>
public sealed class ChangeClassifier(IScreenshotRule rule, TimeProvider clock)
{
    // One screenshot can raise several clipboard events in quick succession.
    private static readonly TimeSpan RepeatWindow = TimeSpan.FromSeconds(2);
    // When a program ends, the clipboard becomes empty until the clipboard manager offers the same content again.
    private static readonly TimeSpan ReofferWindow = TimeSpan.FromMilliseconds(500);
    private DateTimeOffset _lastScreenshot = DateTimeOffset.MinValue, _emptied = DateTimeOffset.MinValue;
    private bool _lastWasScreenshot;

    public IReadOnlyList<string> IgnoredPrograms { get; set; } = [];

    /// <summary>The last change most likely only brought back content that was there before.</summary>
    public bool IsReoffer { get; private set; }

    public ChangeKind Classify(ClipboardChange change)
    {
        var now = clock.GetUtcNow();
        IsReoffer = change.Content != ClipboardContent.None && now - _emptied < ReofferWindow;
        if (change.Content == ClipboardContent.None) _emptied = now;
        if (change.IsOwn || IgnoredPrograms.Any(p => SourceProcesses.Is(change.Source.Owner, p))) return ChangeKind.Ignored;
        if (change.HasImage && rule.IsScreenshot(change))
        {
            var repeated = now - _lastScreenshot < RepeatWindow || IsReoffer && _lastWasScreenshot;
            if (!repeated) _lastScreenshot = now;
            _lastWasScreenshot = true;
            return repeated ? ChangeKind.RepeatedScreenshot : ChangeKind.Screenshot;
        }
        if (change.Content != ClipboardContent.None) _lastWasScreenshot = false;
        return change.Content.HasFlag(ClipboardContent.Text) ? ChangeKind.Text : ChangeKind.Other;
    }
}
