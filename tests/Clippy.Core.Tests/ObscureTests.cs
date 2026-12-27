using Clippy.Core.Imaging;
using SkiaSharp;

namespace Clippy.Core.Tests;

public class ObscureTests
{
    private static readonly SKRectI Area = new(37, 21, 163, 58);

    private static SKBitmap Picture(string secret, SKColor paper, bool secretInside)
    {
        using var plain = ImageOps.Redact(ImageOps.New(200, 80), new SKRectI(0, 0, 200, 80), new SKColor(230, 240, 250));
        return ImageOps.Paint(plain, c =>
        {
            c.ClipRect(Area, secretInside ? SKClipOperation.Intersect : SKClipOperation.Difference);
            c.Clear(paper);
            Drawing.Text(c, secret, new(2, 40), new TextStyle { Size = 30, Color = SKColors.DarkRed });
        });
    }

    /// <summary>The strongest possible promise: the result does not depend on what was hidden.</summary>
    [Theory]
    [InlineData(false, false)] [InlineData(false, true)] [InlineData(true, false)] [InlineData(true, true)]
    public void The_result_is_the_same_whatever_was_hidden(bool blur, bool outside)
    {
        using var first = Picture("geheim 1234", SKColors.White, !outside);
        using var second = Picture("WWWWWWW", SKColors.Navy, !outside);
        Assert.NotEqual(first.Bytes, second.Bytes);
        using var a = Hide(first);
        using var b = Hide(second);
        Assert.Equal(a.Bytes, b.Bytes);
        for (var y = 0; y < first.Height; y++)
            for (var x = 0; x < first.Width; x++)
                if (Area.Contains(x, y) == outside) Assert.Equal(first.GetPixel(x, y), a.GetPixel(x, y)); // the rest is untouched
                else Assert.Equal(255, a.GetPixel(x, y).Alpha);

        SKBitmap Hide(SKBitmap s) => blur ? Obscure.Blur(s, Area, outside, 6, new Random(1)) : Obscure.Pixelate(s, Area, outside, 8, new Random(1));
    }

    [Fact]
    public void Small_areas_at_the_border_and_whole_images_work()
    {
        using var image = Picture("x", SKColors.White, true);
        foreach (var area in new SKRectI[] { new(0, 0, 200, 80), new(0, 0, 1, 1), new(199, 0, 200, 80), new(0, 79, 200, 80) })
            foreach (var outside in new[] { false, true })
            {
                Obscure.Pixelate(image, area, outside, 8).Dispose();
                Obscure.Blur(image, area, outside, 0).Dispose();
            }
    }

    [Fact]
    public void Screenshot_for_visual_checks()
    {
        if (Environment.GetEnvironmentVariable("CLIPPY_SHOTS") is not { Length: > 0 } shots) return;
        using var image = ImageOps.Paint(ImageOps.Redact(ImageOps.New(420, 150), new SKRectI(0, 0, 420, 150), SKColors.White), c =>
        {
            for (var i = 0; i < 3; i++) Drawing.Text(c, "Passwort: hunter2 geheim", new(10, 25 + i * 50), new TextStyle { Size = 18 });
        });
        using var pixel = Obscure.Pixelate(image, new(125, 55, 330, 95), false, 8);
        using var both = Obscure.Blur(pixel, new(125, 105, 330, 145), false, 6);
        ImageFile.Save(both, Path.Combine(shots, "obscure.png"));
        using var outside = Obscure.Blur(image, new(5, 5, 330, 45), true, 6);
        ImageFile.Save(outside, Path.Combine(shots, "obscure-outside.png"));
    }
}
