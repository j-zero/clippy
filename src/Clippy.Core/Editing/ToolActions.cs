using Clippy.Core.Imaging;
using SkiaSharp;

namespace Clippy.Core.Editing;

/// <summary>A mouse gesture in image coordinates.</summary>
public sealed class Drag(SKPoint start)
{
    private readonly List<SKPoint> _points = [start];
    public Drag(SKPoint start, SKPoint end) : this(start) => MoveTo(end);
    public SKPoint Start => _points[0];
    public SKPoint End => _points[^1];
    public IReadOnlyList<SKPoint> Points => _points;
    public void MoveTo(SKPoint p) { if (p != End) _points.Add(p); }
    public bool IsVertical => Math.Abs(End.Y - Start.Y) > Math.Abs(End.X - Start.X);
    public bool IsClick => SKPoint.Distance(Start, End) < 1;
}

/// <summary>What each tool does with a gesture. Drawing tools create an editable object, all others change pixels.</summary>
public static class ToolActions
{
    /// <summary>The object a drawing tool creates; null for other tools or if the gesture has no effect.</summary>
    /// <param name="placeholder">Stands in for a text that is still empty, only for the preview.</param>
    public static EditorObject? CreateObject(Tool tool, Drag drag, EditorOptions o, IReadOnlyList<EditorObject> existing, int width, int height, string placeholder = "")
    {
        var text = o.TextContent.Length == 0 ? placeholder : o.TextContent;
        switch (tool)
        {
            case Tool.Paint: return new StrokeObject(drag.Points.ToList(), o.Colors["Paint"], o.LineWidth, o.Rainbow);
            case Tool.Step: return new StepObject(o.NextStep ?? NextNumber(existing), drag.End, o.Colors["Step"], o.LineWidth);
            case Tool.Text: return text.Length == 0 ? null : new TextObject(text, drag.End, o.TextStyle);
            case Tool.Bubble: return text.Length == 0 ? null : new BubbleObject(text, drag.Start, drag.End, o.TextStyle, o.Colors["Bubble"]);
        }
        if (drag.IsClick) return null;
        return tool switch
        {
            Tool.Shape => new ShapeObject(o.Shape, drag.Start, drag.End, o.Colors["Rectangle"], o.LineWidth, o.CornerRadius),
            Tool.Arrow => new ArrowObject(drag.Start, drag.End, o.Colors["Arrow"], o.LineWidth, o.ArrowBothEnds),
            Tool.Underline => new UnderlineObject(drag.Start, new SKPoint(drag.End.X, drag.Start.Y), o.Colors["Underline"], o.LineWidth),
            Tool.Marker when Area() is { } a => new MarkerObject(new(a.Left, a.Top), new(a.Right, a.Bottom), o.Colors["TextMarker"]),
            Tool.Spotlight when Area() is { } a => new SpotlightObject(new(a.Left, a.Top), new(a.Right, a.Bottom)),
            _ => null,
        };

        SKRectI? Area() => Geometry.Selection(drag.Start, drag.End, width, height);
    }

    private static int NextNumber(IEnumerable<EditorObject> existing) => existing.OfType<StepObject>().Select(s => s.Number).DefaultIfEmpty(0).Max() + 1;

    /// <summary>Applies the gesture. Returns false if it has no effect.</summary>
    /// <param name="replace">Index of the object that is being edited, null to add a new one.</param>
    public static bool Commit(EditorDocument document, Tool tool, Drag drag, EditorOptions o, double zoom, int? replace = null)
    {
        if (document.Current is not { } image) return false;
        if (CreateObject(tool, drag, o, document.Objects, image.Width, image.Height) is { } created)
        {
            if (replace is { } index) document.Replace(index, created);
            else document.Add(created);
            if (tool == Tool.Step) o.NextStep = null;
            return true;
        }
        if (drag.IsClick) return false;
        if (tool == Tool.Crop)
        {
            if (Geometry.Selection(drag.Start, drag.End, image.Width, image.Height) is not { } area) return false;
            document.Crop(area);
            return true;
        }
        if (PixelOperation(tool, drag, o, image.Width, image.Height, zoom) is not { } operation) return false;
        document.Apply(operation);
        return true;
    }

    private static Func<SKBitmap, SKBitmap>? PixelOperation(Tool tool, Drag drag, EditorOptions o, int width, int height, double zoom)
    {
        if (tool == Tool.Cut)
        {
            if (Strip(drag, width, height) is not { } strip) return null;
            var vertical = !drag.IsVertical;
            var line = o.CutLines ? new CutLine(o.Colors["Cut"].WithAlpha(128), o.Scissors) : null;
            return b => ImageOps.CutOut(b, vertical ? strip.Left : strip.Top, vertical ? strip.Right : strip.Bottom, vertical, line);
        }
        if (Geometry.Selection(drag.Start, drag.End, width, height) is not { } area) return null;
        return tool switch
        {
            Tool.Redact => b => ImageOps.Redact(b, area, o.Colors["Black"]),
            Tool.Invert => b => ImageOps.Invert(b, area),
            Tool.Magnify => b => ImageOps.Magnify(b, area, o.MagnifyFactor ?? Math.Max(1.5, 1 / zoom), o.Colors["ZoomRectangle"]),
            Tool.Pixelate => b => o.Blur
                ? Obscure.Blur(b, area, o.InvertPixelate, o.BlurRadius)
                : Obscure.Pixelate(b, area, o.InvertPixelate, o.PixelSize),
            Tool.Color => InsideOrOutside(area, o.InvertColorEffect,
                b => ImageOps.ApplyColor(b, o.ColorEffect, o.Colors["ColorVariation"])),
            _ => null,
        };
    }

    /// <summary>Shows which area a pixel tool will change, in image coordinates.</summary>
    public static void PreviewArea(SKCanvas c, Tool tool, Drag drag, EditorOptions o, int width, int height, double zoom)
    {
        if (tool is not (Tool.Crop or Tool.Cut or Tool.Redact or Tool.Pixelate or Tool.Color or Tool.Invert or Tool.Magnify)) return;
        if ((tool == Tool.Cut ? Strip(drag, width, height) : Geometry.Selection(drag.Start, drag.End, width, height)) is not { } area) return;
        using (var fill = new SKPaint())
        {
            (fill.Color, fill.BlendMode) = tool switch
            {
                Tool.Redact => (o.Colors["Black"].WithAlpha(255), SKBlendMode.SrcOver),
                Tool.Invert => (SKColors.White, SKBlendMode.Difference),
                Tool.Cut => (o.Colors["Cut"].WithAlpha(90), SKBlendMode.SrcOver),
                _ => (SKColors.Transparent, SKBlendMode.SrcOver),
            };
            c.DrawRect(area, fill);
        }
        Drawing.DashedFrame(c, area, (float)(1 / zoom));
    }

    private static SKRectI? Strip(Drag drag, int width, int height) => drag.IsVertical
        ? Geometry.Selection(new SKPoint(0, drag.Start.Y), new SKPoint(width, drag.End.Y), width, height)
        : Geometry.Selection(new SKPoint(drag.Start.X, 0), new SKPoint(drag.End.X, height), width, height);

    private static Func<SKBitmap, SKBitmap> InsideOrOutside(SKRectI area, bool outside, Func<SKBitmap, SKBitmap> effect) =>
        b => outside ? ImageOps.Outside(b, area, effect) : ImageOps.Inside(b, area, effect);
}
