using Clippy.Core.Capture;

namespace Clippy.Core.Tests;

public class ReofferTests
{
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    [Fact]
    public void A_screenshot_offered_again_after_the_tool_closed_is_a_repetition()
    {
        var clock = new Clock();
        var classifier = new ChangeClassifier(new LinuxScreenshotRule([]), clock);
        Assert.Equal(ChangeKind.Screenshot, After(0, ClipboardContent.Image));
        Assert.Equal(ChangeKind.Other, After(20_000, ClipboardContent.None));
        Assert.Equal(ChangeKind.RepeatedScreenshot, After(30, ClipboardContent.Image));
        Assert.Equal(ChangeKind.Screenshot, After(5_000, ClipboardContent.Image)); // a new one
        After(5_000, ClipboardContent.Text);
        After(5_000, ClipboardContent.None);
        Assert.Equal(ChangeKind.Screenshot, After(30, ClipboardContent.Image)); // there was no screenshot before

        ChangeKind After(int ms, ClipboardContent content)
        {
            clock.Now += TimeSpan.FromMilliseconds(ms);
            return classifier.Classify(new ClipboardChange(content, false, new("spectacle", null)));
        }
    }
}
