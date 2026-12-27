using SkiaSharp;

namespace Clippy.Core.Imaging;

/// <summary>Effects for the border of a whole image. They follow its outline, so they can be combined.</summary>
public static class FrameEffects
{
    public static SKBitmap Shadow(SKBitmap source, int size = 16)
    {
        var margin = size * 2;
        var result = Transparent(source.Width + 2 * margin, source.Height + 2 * margin);
        using var canvas = new SKCanvas(result);
        using var image = SKImage.FromBitmap(source);
        using var filter = SKImageFilter.CreateDropShadow(0, size / 4f, size / 2f, size / 2f, SKColors.Black.WithAlpha(130));
        using var paint = new SKPaint { ImageFilter = filter };
        canvas.DrawImage(image, margin, margin, paint);
        return result;
    }

    public static SKBitmap RoundCorners(SKBitmap source, float radius)
    {
        using var outline = new SKPath();
        outline.AddRoundRect(SKRect.Create(source.Width, source.Height), radius, radius);
        return Clip(source, outline);
    }

    /// <summary>Makes one side look torn off, as a hint that the original continues there.</summary>
    public static SKBitmap TearEdge(SKBitmap source, Side side, Random? random = null)
    {
        random ??= Random.Shared;
        var horizontal = side is Side.Top or Side.Bottom;
        int length = horizontal ? source.Width : source.Height, across = horizontal ? source.Height : source.Width;
        var depth = Math.Min(14f, across / 4f);
        using var outline = new SKPath();
        outline.MoveTo(At(0, across));
        outline.LineTo(At(0, 0));
        for (float along = 0; along < length; along += 4 + random.NextSingle() * 8) outline.LineTo(At(along, random.NextSingle() * depth));
        outline.LineTo(At(length, 0));
        outline.LineTo(At(length, across));
        outline.Close();
        return Clip(source, outline);

        // "inwards" is the distance from the torn side
        SKPoint At(float along, float inwards) => side switch
        {
            Side.Top => new(along, inwards),
            Side.Bottom => new(along, source.Height - inwards),
            Side.Left => new(inwards, along),
            _ => new(source.Width - inwards, along),
        };
    }

    private static SKBitmap Clip(SKBitmap source, SKPath outline)
    {
        var result = Transparent(source.Width, source.Height);
        using var canvas = new SKCanvas(result);
        using var image = SKImage.FromBitmap(source);
        canvas.ClipPath(outline, SKClipOperation.Intersect, antialias: true);
        canvas.DrawImage(image, 0, 0);
        return result;
    }

    private static SKBitmap Transparent(int width, int height)
    {
        var bitmap = ImageOps.New(width, height);
        bitmap.Erase(SKColors.Transparent);
        return bitmap;
    }
}
