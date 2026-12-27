using System.Runtime.Versioning;
using Clippy.App.Platform;
using Clippy.App.Platform.Windows;
using Clippy.Core.Capture;
using Clippy.Core.Imaging;
using SkiaSharp;

namespace Clippy.App.Tests;

/// <summary>Runs against the real clipboard, but only on Windows.</summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsClipboardTests
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Everything_written_can_be_read_back_and_is_recognized_as_own()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Nur unter Windows");
        using var window = new MessageWindow();
        var clipboard = new WindowsClipboard(window);

        await clipboard.SetTextAsync("Grüße\n€ 😀");
        var s = await clipboard.ReadAsync();
        Assert.Equal((ClipboardContent.Text, "Grüße\n€ 😀", true, false), (s.Content, s.Text, s.IsOwn, s.IsSecret));

        await clipboard.SetFilesAsync([@"C:\Windows\win.ini", @"C:\ä b.txt"]);
        s = await clipboard.ReadAsync();
        Assert.Equal([@"C:\Windows\win.ini", @"C:\ä b.txt"], s.Files);

        using var image = ImageOps.Redact(ImageOps.New(31, 17), new SKRectI(0, 0, 10, 17), SKColors.Red);
        await clipboard.SetImageAsync(image);
        Assert.Equal(ClipboardContent.Image, (await clipboard.ReadAsync()).Content);
        using var back = await clipboard.GetImageAsync();
        Assert.Equal((31, 17, SKColors.Red), (back!.Width, back.Height, back.GetPixel(3, 3)));

        await clipboard.SetHtmlAsync("<b>fett</b> &amp; normal");
        Assert.Equal("fett & normal", (await clipboard.ReadAsync()).Text);

        await clipboard.ClearAsync();
        Assert.Equal(ClipboardContent.None, (await clipboard.ReadAsync()).Content);
    }

    [Fact]
    public async Task Changes_by_other_programs_are_reported_with_their_origin()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Nur unter Windows");
        using var window = new MessageWindow();
        using var desktop = new WindowsDesktop(window, (_, _, _) => { });
        var clipboard = new WindowsClipboard(window);
        clipboard.StartWatching();
        await clipboard.SetTextAsync("vorher");
        await Task.Delay(300, Cancel);
        var changed = new TaskCompletionSource();
        clipboard.Changed += () => changed.TrySetResult();
        using var other = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd", "/c echo fremd| clip") { CreateNoWindow = true })!;
        await changed.Task.WaitAsync(TimeSpan.FromSeconds(10), Cancel);
        await other.WaitForExitAsync(Cancel);
        await Task.Delay(300, Cancel);
        var s = await clipboard.ReadAsync();
        Assert.Equal("fremd", s.Text?.Trim());
        Assert.False(s.IsOwn);
        Assert.IsType<WindowsClipboardChange>(desktop.Describe(s));
    }

    [Fact]
    public void File_lists_and_bitmaps_survive_the_conversion()
    {
        Assert.Equal(["/a", "/ä b"], WindowsClipboard.ParseFileDrop(WindowsClipboard.BuildFileDrop(["/a", "/ä b"])));
        Assert.Empty(WindowsClipboard.ParseFileDrop([1, 2]));
        using var image = ImageOps.Redact(ImageOps.New(5, 3), new SKRectI(0, 0, 5, 1), SKColors.Blue);
        using var back = ImageFile.DecodeDib(ImageFile.EncodeDib(image));
        Assert.Equal((5, 3, SKColors.Blue), (back!.Width, back.Height, back.GetPixel(4, 0)));
    }
}
