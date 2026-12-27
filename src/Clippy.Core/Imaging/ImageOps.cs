using SkiaSharp;

namespace Clippy.Core.Imaging;

public enum Side { Left, Right, Top, Bottom }
public enum ResizeMode { Bicubic, Bilinear, NearestNeighbour }
public enum Transform { FlipHorizontal, FlipVertical, Rotate90, Rotate270 }
public enum ColorEffect { Grayscale, Sepia, Tint, FloydSteinberg }

public sealed record CutLine(SKColor Color, bool Scissors);

/// <summary>
/// Pure image operations: none changes its input, each returns a new bitmap. Undo relies on that.
/// Selections must lie inside the image, see <see cref="Geometry.Selection"/>.
/// </summary>
public static class ImageOps
{
    public static readonly SKSamplingOptions Smooth = new(SKCubicResampler.Mitchell);

    public static SKBitmap New(int width, int height) =>
        new(new SKImageInfo(Math.Max(1, width), Math.Max(1, height), SKColorType.Bgra8888, SKAlphaType.Premul));

    /// <summary>Copy in the pixel format all operations work with.</summary>
    public static SKBitmap Copy(SKBitmap source) => Draw(source.Width, source.Height, c => DrawAt(c, source, 0, 0));

    public static SKBitmap Paint(SKBitmap source, Action<SKCanvas> draw) => Draw(source.Width, source.Height, c =>
    {
        DrawAt(c, source, 0, 0);
        draw(c);
    });

    public static SKBitmap Crop(SKBitmap source, SKRectI area) =>
        Draw(area.Width, area.Height, c => DrawAt(c, source, -area.Left, -area.Top));

    /// <summary>Removes a horizontal strip (or a vertical one) and joins the remaining parts.</summary>
    public static SKBitmap CutOut(SKBitmap source, int from, int to, bool vertical, CutLine? line)
    {
        var size = vertical ? source.Width : source.Height;
        if (from < 0 || to > size || from >= to) throw new ArgumentOutOfRangeException(nameof(from));
        if (to - from == size) return Copy(source); // nothing would be left
        var removed = to - from;
        return Draw(vertical ? source.Width - removed : source.Width, vertical ? source.Height : source.Height - removed, c =>
        {
            var first = vertical ? new SKRect(0, 0, from, source.Height) : new SKRect(0, 0, source.Width, from);
            var second = vertical ? new SKRect(from, 0, source.Width, source.Height) : new SKRect(0, from, source.Width, source.Height);
            c.Save(); c.ClipRect(first); DrawAt(c, source, 0, 0); c.Restore();
            c.Save(); c.ClipRect(second); DrawAt(c, source, vertical ? -removed : 0, vertical ? 0 : -removed); c.Restore();
            if (line == null || from == 0 || to == size) return; // no seam at the border

            using var dash = SKPathEffect.CreateDash([4, 3], 0);
            using var pen = new SKPaint { Color = line.Color, Style = SKPaintStyle.Stroke, StrokeWidth = 1, PathEffect = dash };
            var seam = from + 0.5f;
            if (vertical) c.DrawLine(seam, 0, seam, source.Height, pen);
            else c.DrawLine(0, seam, source.Width, seam, pen);
            if (line.Scissors) DrawScissors(c, seam, vertical, line.Color);
        });
    }

    // Drawn by hand: whether a font contains "✂" depends on the system.
    private static void DrawScissors(SKCanvas c, float seam, bool vertical, SKColor color)
    {
        c.Save();
        if (vertical) { c.Translate(seam, 4); c.RotateDegrees(90); }
        else c.Translate(4, seam);
        using var pen = new SKPaint { Color = color, Style = SKPaintStyle.Stroke, StrokeWidth = 1.5f, IsAntialias = true };
        c.DrawCircle(3, -4, 2.5f, pen);
        c.DrawCircle(3, 4, 2.5f, pen);
        c.DrawLine(5, -2.5f, 18, 4, pen);
        c.DrawLine(5, 2.5f, 18, -4, pen);
        c.Restore();
    }

    public static SKBitmap Inside(SKBitmap source, SKRectI area, Func<SKBitmap, SKBitmap> effect)
    {
        using var part = Crop(source, area);
        using var changed = effect(part);
        return Paint(source, c => Replace(c, changed, area));
    }

    /// <summary>Applies the effect everywhere except in the selected area.</summary>
    public static SKBitmap Outside(SKBitmap source, SKRectI area, Func<SKBitmap, SKBitmap> effect)
    {
        using var part = Crop(source, area);
        using var changed = effect(source);
        return Paint(changed, c => Replace(c, part, area));
    }

    private static void Replace(SKCanvas c, SKBitmap part, SKRectI area)
    {
        using var paint = new SKPaint { BlendMode = SKBlendMode.Src };
        using var image = SKImage.FromBitmap(part);
        c.DrawImage(image, area.Left, area.Top, paint);
    }

    public static SKBitmap ApplyColor(SKBitmap source, ColorEffect effect, SKColor tint)
    {
        if (effect == ColorEffect.FloydSteinberg) return FloydSteinberg(source);
        float r = tint.Red / 255f * 2, g = tint.Green / 255f * 2, b = tint.Blue / 255f * 2;
        float[] matrix = effect switch
        {
            ColorEffect.Sepia => [.393f, .769f, .189f, 0, 0, .349f, .686f, .168f, 0, 0, .272f, .534f, .131f, 0, 0, 0, 0, 0, 1, 0],
            ColorEffect.Tint => [r, 0, 0, 0, 0, 0, g, 0, 0, 0, 0, 0, b, 0, 0, 0, 0, 0, 1, 0],
            _ => [.3f, .59f, .11f, 0, 0, .3f, .59f, .11f, 0, 0, .3f, .59f, .11f, 0, 0, 0, 0, 0, 1, 0],
        };
        using var filter = SKColorFilter.CreateColorMatrix(matrix);
        using var paint = new SKPaint { ColorFilter = filter };
        using var image = SKImage.FromBitmap(source);
        return Draw(source.Width, source.Height, c => c.DrawImage(image, 0, 0, paint));
    }

    private static SKBitmap FloydSteinberg(SKBitmap source)
    {
        var result = Paint(source, c => c.DrawColor(SKColors.White, SKBlendMode.DstOver));
        int w = result.Width, h = result.Height;
        var pixels = GetBytes(result);
        var gray = new float[w * h];
        for (var i = 0; i < gray.Length; i++)
            gray[i] = .11f * pixels[i * 4] + .59f * pixels[i * 4 + 1] + .3f * pixels[i * 4 + 2];
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                var i = y * w + x;
                var value = gray[i] < 128 ? (byte)0 : (byte)255;
                var error = gray[i] - value;
                pixels[i * 4] = pixels[i * 4 + 1] = pixels[i * 4 + 2] = value;
                if (x + 1 < w) gray[i + 1] += error * 7 / 16;
                if (y + 1 >= h) continue;
                if (x > 0) gray[i + w - 1] += error * 3 / 16;
                gray[i + w] += error * 5 / 16;
                if (x + 1 < w) gray[i + w + 1] += error / 16;
            }
        SetBytes(result, pixels);
        return result;
    }

    public static SKBitmap Invert(SKBitmap source, SKRectI area) => Paint(source, c =>
    {
        using var paint = new SKPaint { Color = SKColors.White, BlendMode = SKBlendMode.Difference };
        c.DrawRect(area, paint);
    });

    /// <summary>True if the area shows a single color, apart from a thin border. Nothing can be read there.</summary>
    public static bool IsBlank(SKBitmap source, SKRectI area)
    {
        const int border = 4;
        area = SKRectI.Intersect(SKRectI.Inflate(area, -border, -border), new SKRectI(0, 0, source.Width, source.Height));
        if (area.Width <= 0 || area.Height <= 0) return false;
        var color = source.GetPixel(area.Left, area.Top);
        for (var y = area.Top; y < area.Bottom; y++)
            for (var x = area.Left; x < area.Right; x++)
                if (source.GetPixel(x, y) != color) return false;
        return true;
    }

    /// <summary>Text marker: darkens towards the color, so dark text stays readable.</summary>
    public static SKBitmap Highlight(SKBitmap source, SKRectI area, SKColor color) => Paint(source, c =>
    {
        using var paint = new SKPaint { Color = color, BlendMode = SKBlendMode.Multiply };
        c.DrawRect(area, paint);
    });

    /// <summary>Blacks out an area. Always opaque, otherwise the content would shine through.</summary>
    public static SKBitmap Redact(SKBitmap source, SKRectI area, SKColor color) => Paint(source, c =>
    {
        using var paint = new SKPaint { Color = color.WithAlpha(255), BlendMode = SKBlendMode.Src };
        c.DrawRect(area, paint);
    });

    /// <summary>Shows an enlarged copy of the area centered on it, kept inside the image where possible.</summary>
    public static SKBitmap Magnify(SKBitmap source, SKRectI area, double factor, SKColor border)
    {
        const int shadow = 5;
        int w = (int)(area.Width * factor), h = (int)(area.Height * factor);
        var x = Math.Max(0, Math.Min(area.MidX - w / 2, source.Width - w - shadow - 1));
        var y = Math.Max(0, Math.Min(area.MidY - h / 2, source.Height - h - shadow - 1));
        var target = SKRect.Create(x, y, w, h);
        using var image = SKImage.FromBitmap(source);
        return Paint(source, c =>
        {
            using var shade = new SKPaint { Color = SKColors.DimGray.WithAlpha(64) };
            c.DrawRect(SKRect.Create(x + shadow, y + shadow, w, h), shade);
            c.DrawImage(image, area, target, Smooth);
            using var pen = new SKPaint { Color = border, Style = SKPaintStyle.Stroke, StrokeWidth = 1 };
            c.DrawRect(SKRect.Create(x + .5f, y + .5f, w - 1, h - 1), pen);
        });
    }

    public static SKBitmap Resize(SKBitmap source, int width, int height, ResizeMode mode)
    {
        width = Math.Max(1, width);
        height = Math.Max(1, height);
        var shrinking = width < source.Width || height < source.Height;
        var sampling = mode switch
        {
            ResizeMode.NearestNeighbour => new SKSamplingOptions(SKFilterMode.Nearest),
            // Without mipmaps shrinking skips pixels and thin text breaks up.
            _ when shrinking => new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear),
            ResizeMode.Bilinear => new SKSamplingOptions(SKFilterMode.Linear),
            _ => Smooth,
        };
        using var image = SKImage.FromBitmap(source);
        return Draw(width, height, c => c.DrawImage(image, SKRect.Create(source.Width, source.Height), SKRect.Create(width, height), sampling));
    }

    /// <summary>Largest size with the same aspect ratio that fits the limits. Never enlarges.</summary>
    public static SKSizeI FitSize(int width, int height, int maxWidth, int maxHeight)
    {
        var ratio = Math.Min(1.0, Math.Min((double)maxWidth / width, (double)maxHeight / height));
        return new SKSizeI(Math.Max(1, (int)Math.Round(width * ratio)), Math.Max(1, (int)Math.Round(height * ratio)));
    }

    public static SKBitmap Apply(SKBitmap source, Transform transform)
    {
        int w = source.Width, h = source.Height;
        var turned = transform is Transform.Rotate90 or Transform.Rotate270;
        return Draw(turned ? h : w, turned ? w : h, c =>
        {
            switch (transform)
            {
                case Transform.FlipHorizontal: c.Translate(w, 0); c.Scale(-1, 1); break;
                case Transform.FlipVertical: c.Translate(0, h); c.Scale(1, -1); break;
                case Transform.Rotate90: c.Translate(h, 0); c.RotateDegrees(90); break;
                case Transform.Rotate270: c.Translate(0, w); c.RotateDegrees(-90); break;
            }
            DrawAt(c, source, 0, 0);
        });
    }

    public static SKBitmap Append(SKBitmap existing, SKBitmap added, Side side, SKColor background)
    {
        var horizontal = side is Side.Left or Side.Right;
        var (first, second) = side is Side.Left or Side.Top ? (added, existing) : (existing, added);
        return Draw(
            horizontal ? first.Width + second.Width : Math.Max(first.Width, second.Width),
            horizontal ? Math.Max(first.Height, second.Height) : first.Height + second.Height, c =>
        {
            c.Clear(background);
            DrawAt(c, first, 0, 0);
            DrawAt(c, second, horizontal ? first.Width : 0, horizontal ? 0 : first.Height);
        });
    }

    /// <summary>Pads very wide images at top and bottom until width:height is at most <paramref name="maxRatio"/>.</summary>
    public static SKBitmap LimitAspectRatio(SKBitmap source, double maxRatio)
    {
        var height = (int)Math.Ceiling(source.Width / maxRatio);
        if (height <= source.Height) return Copy(source);
        var background = source.GetPixel(0, 0);
        return Draw(source.Width, height, c =>
        {
            c.Clear(background);
            DrawAt(c, source, 0, (height - source.Height) / 2);
        });
    }

    private static SKBitmap Draw(int width, int height, Action<SKCanvas> draw)
    {
        var bitmap = New(width, height);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.Transparent);
        draw(canvas);
        canvas.Flush();
        return bitmap;
    }

    private static void DrawAt(SKCanvas c, SKBitmap bitmap, float x, float y)
    {
        using var image = SKImage.FromBitmap(bitmap);
        c.DrawImage(image, x, y);
    }

    private static byte[] GetBytes(SKBitmap bitmap) => bitmap.GetPixelSpan().ToArray();

    private static void SetBytes(SKBitmap bitmap, byte[] bytes)
    {
        System.Runtime.InteropServices.Marshal.Copy(bytes, 0, bitmap.GetPixels(), bytes.Length);
        bitmap.NotifyPixelsChanged();
    }
}
