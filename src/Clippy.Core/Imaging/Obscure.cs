using System.Numerics;
using SkiaSharp;

namespace Clippy.Core.Imaging;

/// <summary>
/// Replaces an area with something that looks pixelated or blurred. Averaging the real pixels can be undone for text
/// (guess, pixelate, compare), so the hidden pixels are never read: colors come from the pixels next to the area, the
/// pattern is random. Whatever was there, the result is the same.
/// </summary>
public static class Obscure
{
    private const float MaxContrast = .55f;

    /// <param name="outside">Hide everything except the area.</param>
    /// <param name="random">Only for tests; the pattern does not have to be secret.</param>
    public static SKBitmap Pixelate(SKBitmap source, SKRectI area, bool outside, int blockSize, Random? random = null) =>
        Fill(source, area, outside, Math.Max(2, blockSize), new SKSamplingOptions(SKFilterMode.Nearest), random);

    /// <inheritdoc cref="Pixelate"/>
    public static SKBitmap Blur(SKBitmap source, SKRectI area, bool outside, int radius, Random? random = null) =>
        Fill(source, area, outside, Math.Max(2, radius * 2), ImageOps.Smooth, random);

    private static SKBitmap Fill(SKBitmap source, SKRectI area, bool outside, int cell, SKSamplingOptions sampling, Random? random)
    {
        random ??= Random.Shared;
        var hidden = outside ? SKRectI.Create(source.Width, source.Height) : area;
        var background = outside ? InnerEdge(source, area) : Surroundings(source, area);
        using var cells = ImageOps.New((hidden.Width + cell - 1) / cell, (hidden.Height + cell - 1) / cell);
        for (var y = 0; y < cells.Height; y++)
            for (var x = 0; x < cells.Width; x++)
            {
                var color = background(hidden.Left + (x + .5f) * cell, hidden.Top + (y + .5f) * cell);
                var contrast = .3f * color.X + .59f * color.Y + .11f * color.Z > 128 ? Vector3.Zero : new Vector3(255);
                color = Vector3.Lerp(color, contrast, random.NextSingle() * MaxContrast);
                cells.SetPixel(x, y, new SKColor((byte)color.X, (byte)color.Y, (byte)color.Z));
            }
        return ImageOps.Paint(source, c =>
        {
            c.ClipRect(hidden);
            if (outside) c.ClipRect(area, SKClipOperation.Difference);
            using var image = SKImage.FromBitmap(cells);
            using var paint = new SKPaint { BlendMode = SKBlendMode.Src };
            c.DrawImage(image, SKRect.Create(cells.Width, cells.Height), SKRect.Create(hidden.Left, hidden.Top, cells.Width * cell, cells.Height * cell), sampling, paint);
        });
    }

    /// <summary>Blends the average colors of the rows and columns around the area, nearer sides count more.</summary>
    private static Func<float, float, Vector3> Surroundings(SKBitmap b, SKRectI a)
    {
        var sides = new List<(Vector3 Color, Func<float, float, float> Distance)>();
        if (a.Left > 0) sides.Add((Average(b, new(a.Left - 1, a.Top, a.Left, a.Bottom)), (x, _) => x - a.Left));
        if (a.Top > 0) sides.Add((Average(b, new(a.Left, a.Top - 1, a.Right, a.Top)), (_, y) => y - a.Top));
        if (a.Right < b.Width) sides.Add((Average(b, new(a.Right, a.Top, a.Right + 1, a.Bottom)), (x, _) => a.Right - x));
        if (a.Bottom < b.Height) sides.Add((Average(b, new(a.Left, a.Bottom, a.Right, a.Bottom + 1)), (_, y) => a.Bottom - y));
        if (sides.Count == 0) return (_, _) => new(200); // everything is hidden
        return (x, y) =>
        {
            var sum = Vector3.Zero;
            var weights = 0f;
            foreach (var (color, distance) in sides)
            {
                var weight = 1 / Math.Max(1, distance(x, y));
                sum += color * weight;
                weights += weight;
            }
            return sum / weights;
        };
    }

    /// <summary>With everything else hidden, only the visible part itself may provide the color.</summary>
    private static Func<float, float, Vector3> InnerEdge(SKBitmap b, SKRectI a)
    {
        var color = (Average(b, new(a.Left, a.Top, a.Right, a.Top + 1)) + Average(b, new(a.Left, a.Bottom - 1, a.Right, a.Bottom))
            + Average(b, new(a.Left, a.Top, a.Left + 1, a.Bottom)) + Average(b, new(a.Right - 1, a.Top, a.Right, a.Bottom))) / 4;
        return (_, _) => color;
    }

    private static Vector3 Average(SKBitmap b, SKRectI strip)
    {
        var sum = Vector3.Zero;
        for (var y = strip.Top; y < strip.Bottom; y++)
            for (var x = strip.Left; x < strip.Right; x++)
            {
                var p = b.GetPixel(x, y);
                sum += Vector3.Lerp(new(255), new(p.Red, p.Green, p.Blue), p.Alpha / 255f); // transparent counts as white
            }
        return sum / (strip.Width * strip.Height);
    }
}
