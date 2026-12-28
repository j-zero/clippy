using Clippy.Core.Capture;
using Clippy.Core.Config;

namespace Clippy.Core.Tests;

public class CaptureTests
{
    private sealed class ManualClock : TimeProvider
    {
        public DateTimeOffset Now = new(2024, 1, 1, 0, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private static readonly WindowsClipboardChange Snip = new(ClipboardContent.Image, false, new("svchost", "explorer"),
        true, 7, "svchost.exe -k ClipboardSvcGroup", false);
    private static readonly WindowsClipboardChange PrintScreen = new(ClipboardContent.Image, false, new(null, "explorer"),
        false, 3, null, false);

    private readonly ManualClock _clock = new();
    private ChangeClassifier Windows() => new(new WindowsScreenshotRule(["mstsc"], ["excel"]), _clock)
        { IgnoredPrograms = ["ZPSDesktop"] };

    [Fact]
    public void Windows_detects_all_screenshot_sources()
    {
        Assert.Equal(ChangeKind.Screenshot, Windows().Classify(Snip));
        Assert.Equal(ChangeKind.Screenshot, Windows().Classify(PrintScreen));
        Assert.Equal(ChangeKind.Screenshot, Windows().Classify(Snip with { Source = new("MSTSC", "explorer") }));
        Assert.Equal(ChangeKind.Screenshot, Windows().Classify(Snip with { Source = new("other", "mstsc") }));
    }

    [Fact]
    public void Windows_does_not_mistake_other_images_for_screenshots()
    {
        WindowsClipboardChange[] others =
        [
            Snip with { Source = new("svchost", "EXCEL") },
            Snip with { Source = new("svchost", "ScreenClippingHost") },
            Snip with { Source = new("svchost", null) },
            Snip with { Source = new("gimp", "gimp") },
            Snip with { SnippingToolRunning = true },
            Snip with { OwnerCommandLine = null },
            PrintScreen with { UpdateParameter = 7 },
        ];
        Assert.All(others, c => Assert.Equal(ChangeKind.Other, Windows().Classify(c)));
        Assert.Equal(ChangeKind.Text, Windows().Classify(Snip with { Content = ClipboardContent.Text }));
    }

    [Fact]
    public void Own_and_ignored_changes_are_skipped()
    {
        Assert.Equal(ChangeKind.Ignored, Windows().Classify(Snip with { IsOwn = true }));
        Assert.Equal(ChangeKind.Ignored, Windows().Classify(Snip with { Source = new("zpsdesktop", null) }));
    }

    [Fact]
    public void Repeated_events_are_reported_once()
    {
        var classifier = Windows();
        Assert.Equal(ChangeKind.Screenshot, classifier.Classify(Snip));
        _clock.Now += TimeSpan.FromSeconds(1);
        Assert.Equal(ChangeKind.RepeatedScreenshot, classifier.Classify(Snip));
        _clock.Now += TimeSpan.FromSeconds(2);
        Assert.Equal(ChangeKind.Screenshot, classifier.Classify(Snip));
    }

    [Fact]
    public void Linux_uses_the_active_window()
    {
        var classifier = new ChangeClassifier(new LinuxScreenshotRule(["krdc"]), _clock);
        Assert.Equal(ChangeKind.Other, classifier.Classify(new(ClipboardContent.Image, false, new(null, "firefox"))));
        Assert.Equal(ChangeKind.Screenshot, classifier.Classify(new(ClipboardContent.Image, false, new(null, "org.kde.spectacle"))));
        _clock.Now += TimeSpan.FromMinutes(1); // not a repetition
        Assert.Equal(ChangeKind.Screenshot, classifier.Classify(new(ClipboardContent.Image, false, new(LinuxScreenshotRule.GnomeShell, "firefox"))));
    }

    [Theory]
    [InlineData("{}", true, false, EditorOpening.None)]
    [InlineData("{\"OpenWindowMinimizedOnScreenshot\": true}", true, false, EditorOpening.Minimized)]
    [InlineData("{\"AutoSaveScreenshots\": true, \"OpenWindowMinimizedOnScreenshot\": true}", false, true, EditorOpening.None)]
    [InlineData("{\"AutoSaveScreenshots\": true, \"AutoEditScreenshots\": true}", false, true, EditorOpening.Normal)]
    [InlineData("{\"NotifyScreenshot\": false}", false, false, EditorOpening.None)]
    public void Response_follows_the_settings(string json, bool notify, bool save, EditorOpening editor)
    {
        using var dir = new TempDir();
        var settings = new Settings(dir.Write("s", json));
        settings.Load();
        Assert.Equal(new ScreenshotResponse(notify, save, editor), ScreenshotResponse.From(settings));
    }
}
