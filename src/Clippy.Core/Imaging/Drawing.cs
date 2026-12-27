using SkiaSharp;

namespace Clippy.Core.Imaging;

public enum ShapeKind { Rectangle, Square, Ellipse, Circle }
public enum TextAlign { Left, Center, Right }

public sealed record TextStyle
{
    public string FontFamily { get; init; } = "monospace";
    public float Size { get; init; } = 14;
    public bool Bold { get; init; }
    public bool Italic { get; init; }
    public bool Underline { get; init; }
    public bool Strikethrough { get; init; }
    public bool Vertical { get; init; }
    public TextAlign Align { get; init; }
    public bool Filled { get; init; } = true;
    public bool Outlined { get; init; }
    public int OutlineWidth { get; init; } = 1;
    public SKColor Color { get; init; } = SKColors.Red;
    public SKColor OutlineColor { get; init; } = SKColors.Black;
}

/// <summary>
/// Drawing on a canvas in image coordinates. The editor uses the same methods for the live preview
/// and for the final result, so both always look the same.
/// </summary>
public static class Drawing
{
    public static void Shape(SKCanvas c, ShapeKind kind, SKPoint from, SKPoint to, SKColor color, float width, float cornerRadius)
    {
        if (kind is ShapeKind.Square or ShapeKind.Circle) to = Geometry.ToSquare(from, to);
        var rect = new SKRect(from.X, from.Y, to.X, to.Y).Standardized;
        using var pen = Pen(color, width);
        if (kind is ShapeKind.Ellipse or ShapeKind.Circle) c.DrawOval(rect, pen);
        else c.DrawRoundRect(rect, cornerRadius, cornerRadius, pen);
    }

    public static void Line(SKCanvas c, SKPoint from, SKPoint to, SKColor color, float width)
    {
        using var pen = Pen(color, width);
        c.DrawLine(from, to, pen);
    }

    public static void Arrow(SKCanvas c, SKPoint from, SKPoint to, SKColor color, float width, bool bothEnds)
    {
        var length = SKPoint.Distance(from, to);
        if (length < 1) return;
        var dir = new SKPoint((to.X - from.X) / length, (to.Y - from.Y) / length);
        var head = Math.Min(width * 4 + 6, bothEnds ? length / 2 : length);

        // Shaft and heads form one path: with a translucent color overlapping parts would appear darker.
        using var shaft = new SKPath();
        shaft.MoveTo(bothEnds ? from + Scale(dir, head * .8f) : from);
        shaft.LineTo(to - Scale(dir, head * .8f));
        using var pen = new SKPaint { Style = SKPaintStyle.Stroke, StrokeWidth = width };
        using var path = new SKPath();
        using (var outline = pen.GetFillPath(shaft)) if (outline != null) path.AddPath(outline);
        using (var tip = Head(to, dir, head)) path.Op(tip, SKPathOp.Union, path);
        if (bothEnds)
            using (var tip = Head(from, Scale(dir, -1), head)) path.Op(tip, SKPathOp.Union, path);
        using var fill = new SKPaint { Color = color, IsAntialias = true };
        c.DrawPath(path, fill);
    }

    private static SKPath Head(SKPoint tip, SKPoint dir, float size)
    {
        var back = tip - Scale(dir, size);
        var normal = new SKPoint(-dir.Y * size * .45f, dir.X * size * .45f);
        var path = new SKPath();
        path.MoveTo(tip);
        path.LineTo(back + normal);
        path.LineTo(back - normal);
        path.Close();
        return path;
    }

    /// <summary>Freehand line through all points. In rainbow mode the hue changes along the line.</summary>
    public static void Stroke(SKCanvas c, IReadOnlyList<SKPoint> points, SKColor color, float width, bool rainbow)
    {
        if (points.Count == 0) return;
        using var pen = Pen(color, width);
        pen.StrokeCap = SKStrokeCap.Round;
        pen.StrokeJoin = SKStrokeJoin.Round;
        if (points.Count == 1) { c.DrawPoint(points[0], pen); return; }
        if (rainbow)
        {
            for (var i = 1; i < points.Count; i++)
            {
                pen.Color = SKColor.FromHsv(i * 6 % 360, 100, 100, color.Alpha);
                c.DrawLine(points[i - 1], points[i], pen);
            }
            return;
        }
        // One path instead of many segments keeps translucent strokes even.
        using var path = new SKPath();
        path.MoveTo(points[0]);
        for (var i = 1; i < points.Count; i++) path.LineTo(points[i]);
        c.DrawPath(path, pen);
    }

    public static void Text(SKCanvas c, string text, SKPoint at, TextStyle style)
    {
        if (string.IsNullOrEmpty(text)) return;
        using var path = TextPath(text, style);
        c.Save();
        c.Translate(at);
        if (style.Outlined)
        {
            // Half of the stroke is hidden below the fill.
            using var pen = Pen(style.OutlineColor, style.OutlineWidth * (style.Filled ? 2 : 1));
            pen.StrokeJoin = SKStrokeJoin.Round;
            c.DrawPath(path, pen);
        }
        if (style.Filled)
        {
            using var fill = new SKPaint { Color = style.Color, IsAntialias = true };
            c.DrawPath(path, fill);
        }
        c.Restore();
    }

    /// <summary>Area the text covers, relative to the point it is drawn at.</summary>
    public static SKRect TextBounds(string text, TextStyle style)
    {
        using var path = TextPath(text, style);
        return path.Bounds;
    }

    /// <summary>The text as outline, vertically centered around the origin.</summary>
    private static SKPath TextPath(string text, TextStyle style)
    {
        using var typeface = SKTypeface.FromFamilyName(style.FontFamily,
            style.Bold ? SKFontStyleWeight.Bold : SKFontStyleWeight.Normal, SKFontStyleWidth.Normal,
            style.Italic ? SKFontStyleSlant.Italic : SKFontStyleSlant.Upright);
        using var font = new SKFont(typeface ?? SKTypeface.Default, style.Size * 96 / 72);
        var ascent = font.Metrics.Ascent;
        var lines = text.ReplaceLineEndings("\n").Split('\n');
        var path = new SKPath { FillType = SKPathFillType.Winding };
        var y = -font.Spacing * lines.Length / 2 - ascent;
        foreach (var line in lines)
        {
            var width = font.MeasureText(line);
            var x = style.Align switch { TextAlign.Center => -width / 2, TextAlign.Right => -width, _ => 0f };
            using (var glyphs = GlyphPath(line, font, new SKPoint(x, y))) path.AddPath(glyphs);
            var stroke = Math.Max(1, font.Size / 14);
            if (style.Underline) path.AddRect(SKRect.Create(x, y + stroke * 1.5f, width, stroke));
            if (style.Strikethrough) path.AddRect(SKRect.Create(x, y + ascent * .3f, width, stroke));
            y += font.Spacing;
        }
        if (style.Vertical) path.Transform(SKMatrix.CreateRotationDegrees(90));
        return path;
    }

    /// <summary>Speech bubble whose tail ends at <paramref name="tip"/>.</summary>
    public static void Bubble(SKCanvas c, SKRect body, SKPoint tip, SKColor fill, SKColor border)
    {
        using var path = new SKPath();
        path.AddRoundRect(body, 8, 8);
        var center = new SKPoint(body.MidX, body.MidY);
        var length = SKPoint.Distance(center, tip);
        if (!body.Contains(tip) && length > 0)
        {
            var half = Math.Min(body.Width, body.Height) / 4;
            var normal = new SKPoint(-(tip.Y - center.Y) / length * half, (tip.X - center.X) / length * half);
            using var tail = new SKPath();
            tail.MoveTo(tip);
            tail.LineTo(center + normal);
            tail.LineTo(center - normal);
            tail.Close();
            path.Op(tail, SKPathOp.Union, path);
        }
        using var paint = new SKPaint { Color = fill, IsAntialias = true };
        c.DrawPath(path, paint);
        using var pen = Pen(border, 1.5f);
        c.DrawPath(path, pen);
    }

    /// <summary>Black and white dashes are visible on any background.</summary>
    /// <param name="px">Size of one screen pixel in image coordinates.</param>
    public static void DashedFrame(SKCanvas c, SKRect area, float px)
    {
        using var pen = new SKPaint { Style = SKPaintStyle.Stroke, StrokeWidth = px, Color = SKColors.White };
        c.DrawRect(area, pen);
        using var dash = SKPathEffect.CreateDash([4 * px, 4 * px], 0);
        pen.PathEffect = dash;
        pen.Color = SKColors.Black;
        c.DrawRect(area, pen);
    }

    private static SKPath GlyphPath(string line, SKFont font, SKPoint at) =>
        line.Length == 0 ? new SKPath() : font.GetTextPath(line, at) ?? new SKPath();

    private static SKPaint Pen(SKColor color, float width) =>
        new() { Color = color, Style = SKPaintStyle.Stroke, StrokeWidth = width, IsAntialias = true };

    private static SKPoint Scale(SKPoint p, float f) => new(p.X * f, p.Y * f);
}
