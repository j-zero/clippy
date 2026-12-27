using System.Globalization;
using System.Text.Json.Serialization;
using Clippy.Core.Imaging;
using SkiaSharp;

namespace Clippy.Core.Editing;

/// <summary>
/// Something drawn on top of the image that stays editable. Objects are immutable: every change creates a new one,
/// so undo only has to keep the old list.
/// </summary>
[JsonDerivedType(typeof(ShapeObject), "shape")]
[JsonDerivedType(typeof(ArrowObject), "arrow")]
[JsonDerivedType(typeof(UnderlineObject), "underline")]
[JsonDerivedType(typeof(MarkerObject), "marker")]
[JsonDerivedType(typeof(SpotlightObject), "spotlight")]
[JsonDerivedType(typeof(StrokeObject), "stroke")]
[JsonDerivedType(typeof(TextObject), "text")]
[JsonDerivedType(typeof(BubbleObject), "bubble")]
[JsonDerivedType(typeof(StepObject), "step")]
public abstract record EditorObject
{
    public abstract SKRect Bounds { get; }
    /// <summary>Points that can be dragged to reshape the object.</summary>
    public abstract IReadOnlyList<SKPoint> Handles { get; }
    public abstract SKColor? MainColor { get; }

    public abstract void Draw(SKCanvas c);
    public abstract EditorObject MovedBy(SKPoint delta);
    public abstract EditorObject WithHandle(int index, SKPoint position);
    public virtual EditorObject WithColor(SKColor color) => this;
    public virtual EditorObject WithLineWidth(float width) => this;

    protected virtual void DrawHitArea(SKCanvas c) => Draw(c);

    /// <summary>Draws the surroundings of the point into a tiny bitmap, so what counts is what is really visible.</summary>
    public bool IsHit(SKPoint p, float tolerance)
    {
        const int radius = 7, size = 2 * radius + 1;
        using var probe = ImageOps.New(size, size);
        using (var c = new SKCanvas(probe))
        {
            c.Clear(SKColors.Transparent);
            c.Translate(radius + .5f, radius + .5f);
            c.Scale(radius / tolerance);
            c.Translate(-p.X, -p.Y);
            DrawHitArea(c);
        }
        return probe.Pixels.Any(pixel => pixel.Alpha > 0);
    }
}

public abstract record TwoPointObject(SKPoint From, SKPoint To) : EditorObject
{
    public override SKRect Bounds => new SKRect(From.X, From.Y, To.X, To.Y).Standardized;
    public override IReadOnlyList<SKPoint> Handles => [From, To];
    public override EditorObject MovedBy(SKPoint delta) => this with { From = From + delta, To = To + delta };
    public override EditorObject WithHandle(int index, SKPoint p) => index == 0 ? this with { From = p } : this with { To = p };
}

public sealed record ShapeObject(ShapeKind Kind, SKPoint From, SKPoint To, SKColor Color, float Width, float CornerRadius) : TwoPointObject(From, To)
{
    private SKPoint Corner => Kind is ShapeKind.Square or ShapeKind.Circle ? Geometry.ToSquare(From, To) : To;
    public override SKRect Bounds => new SKRect(From.X, From.Y, Corner.X, Corner.Y).Standardized;
    public override IReadOnlyList<SKPoint> Handles => [From, Corner];
    public override SKColor? MainColor => Color;
    public override void Draw(SKCanvas c) => Drawing.Shape(c, Kind, From, To, Color, Width, CornerRadius);
    public override EditorObject WithColor(SKColor color) => this with { Color = color };
    public override EditorObject WithLineWidth(float width) => this with { Width = width };
}

public sealed record ArrowObject(SKPoint From, SKPoint To, SKColor Color, float Width, bool BothEnds) : TwoPointObject(From, To)
{
    public override SKColor? MainColor => Color;
    public override void Draw(SKCanvas c) => Drawing.Arrow(c, From, To, Color, Width, BothEnds);
    public override EditorObject WithColor(SKColor color) => this with { Color = color };
    public override EditorObject WithLineWidth(float width) => this with { Width = width };
}

/// <summary>A line that always stays horizontal.</summary>
public sealed record UnderlineObject(SKPoint From, SKPoint To, SKColor Color, float Width) : TwoPointObject(From, To)
{
    public override SKColor? MainColor => Color;
    public override void Draw(SKCanvas c) => Drawing.Line(c, From, To, Color, Width);
    public override EditorObject WithHandle(int index, SKPoint p) => index == 0
        ? this with { From = p, To = new SKPoint(To.X, p.Y) }
        : this with { From = new SKPoint(From.X, p.Y), To = p };
    public override EditorObject WithColor(SKColor color) => this with { Color = color };
    public override EditorObject WithLineWidth(float width) => this with { Width = width };
}

/// <summary>Text marker: darkens towards the color, so dark text stays readable.</summary>
public sealed record MarkerObject(SKPoint From, SKPoint To, SKColor Color) : TwoPointObject(From, To)
{
    public override SKColor? MainColor => Color;
    public override void Draw(SKCanvas c)
    {
        using var paint = new SKPaint { Color = Color, BlendMode = SKBlendMode.Multiply };
        c.DrawRect(Bounds, paint);
    }
    public override EditorObject WithColor(SKColor color) => this with { Color = color };
}

/// <summary>Stays bright while <see cref="ObjectRenderer"/> darkens everything around all spotlights.</summary>
public sealed record SpotlightObject(SKPoint From, SKPoint To) : TwoPointObject(From, To)
{
    public override SKColor? MainColor => null;
    public override void Draw(SKCanvas c) { }
    protected override void DrawHitArea(SKCanvas c) => Drawing.Shape(c, ShapeKind.Rectangle, From, To, SKColors.Black, 1, 0);
}

public sealed record StrokeObject(IReadOnlyList<SKPoint> Points, SKColor Color, float Width, bool Rainbow) : EditorObject
{
    public override SKRect Bounds => new(Points.Min(p => p.X), Points.Min(p => p.Y), Points.Max(p => p.X), Points.Max(p => p.Y));
    public override IReadOnlyList<SKPoint> Handles => [];
    public override SKColor? MainColor => Color;
    public override void Draw(SKCanvas c) => Drawing.Stroke(c, Points, Color, Width, Rainbow);
    public override EditorObject MovedBy(SKPoint delta) => this with { Points = Points.Select(p => p + delta).ToList() };
    public override EditorObject WithHandle(int index, SKPoint position) => this;
    public override EditorObject WithColor(SKColor color) => this with { Color = color };
    public override EditorObject WithLineWidth(float width) => this with { Width = width };
}

/// <summary>Objects with text, which can be edited again in the text panel.</summary>
public abstract record TextualObject(string Content, TextStyle Style) : EditorObject;

public sealed record TextObject(string Content, SKPoint At, TextStyle Style) : TextualObject(Content, Style)
{
    public override SKRect Bounds
    {
        get { var b = Drawing.TextBounds(Content, Style); b.Offset(At); return b; }
    }
    public override IReadOnlyList<SKPoint> Handles => [];
    public override SKColor? MainColor => Style.Color;
    public override void Draw(SKCanvas c) => Drawing.Text(c, Content, At, Style);
    // Clicking between two letters should hit the text as well.
    protected override void DrawHitArea(SKCanvas c) { using var paint = new SKPaint(); c.DrawRect(Bounds, paint); }
    public override EditorObject MovedBy(SKPoint delta) => this with { At = At + delta };
    public override EditorObject WithHandle(int index, SKPoint position) => this;
    public override EditorObject WithColor(SKColor color) => this with { Style = Style with { Color = color } };
}

/// <param name="Tip">What the bubble points at.</param>
/// <param name="At">Center of the bubble.</param>
public sealed record BubbleObject(string Content, SKPoint Tip, SKPoint At, TextStyle Style, SKColor Fill) : TextualObject(Content, Style)
{
    private SKRect Body
    {
        get
        {
            var text = Drawing.TextBounds(Content, Style);
            var padding = Style.Size * .8f;
            return SKRect.Create(At.X - text.Width / 2 - padding, At.Y - text.Height / 2 - padding, text.Width + 2 * padding, text.Height + 2 * padding);
        }
    }

    public override SKRect Bounds => SKRect.Union(Body, new SKRect(Tip.X, Tip.Y, Tip.X, Tip.Y));
    public override IReadOnlyList<SKPoint> Handles => [Tip, At];
    public override SKColor? MainColor => Fill;

    public override void Draw(SKCanvas c)
    {
        Drawing.Bubble(c, Body, Tip, Fill, Style.Color);
        var text = Drawing.TextBounds(Content, Style);
        Drawing.Text(c, Content, new SKPoint(At.X - text.MidX, At.Y - text.MidY), Style);
    }

    public override EditorObject MovedBy(SKPoint delta) => this with { Tip = Tip + delta, At = At + delta };
    public override EditorObject WithHandle(int index, SKPoint p) => index == 0 ? this with { Tip = p } : this with { At = p };
    public override EditorObject WithColor(SKColor color) => this with { Fill = color };
}

/// <summary>A numbered circle for step by step instructions.</summary>
public sealed record StepObject(int Number, SKPoint At, SKColor Color, float Width) : EditorObject
{
    private float Radius => 9 + Width * 3;
    public override SKRect Bounds => new(At.X - Radius, At.Y - Radius, At.X + Radius, At.Y + Radius);
    public override IReadOnlyList<SKPoint> Handles => [];
    public override SKColor? MainColor => Color;

    public override void Draw(SKCanvas c)
    {
        using var fill = new SKPaint { Color = Color, IsAntialias = true };
        c.DrawCircle(At, Radius, fill);
        var isBright = .3 * Color.Red + .59 * Color.Green + .11 * Color.Blue > 150;
        var text = Number.ToString(CultureInfo.InvariantCulture);
        var style = new TextStyle { FontFamily = "sans-serif", Bold = true, Size = Radius * (text.Length > 2 ? .6f : .85f), Color = isBright ? SKColors.Black : SKColors.White };
        var bounds = Drawing.TextBounds(text, style);
        Drawing.Text(c, text, new SKPoint(At.X - bounds.MidX, At.Y - bounds.MidY), style);
    }

    public override EditorObject MovedBy(SKPoint delta) => this with { At = At + delta };
    public override EditorObject WithHandle(int index, SKPoint position) => this;
    public override EditorObject WithColor(SKColor color) => this with { Color = color };
    public override EditorObject WithLineWidth(float width) => this with { Width = width };
}

public static class ObjectRenderer
{
    internal const float SpotlightCorner = 6;
    internal static readonly SKColor Shade = new(0, 0, 0, 150);

    /// <summary>Draws all objects in order. Used for the live preview and the final image alike.</summary>
    public static void Draw(SKCanvas c, IReadOnlyCollection<EditorObject> objects, int width, int height)
    {
        if (objects.OfType<SpotlightObject>().Any()) DrawShade(c, objects.OfType<SpotlightObject>(), SKRect.Create(width, height));
        foreach (var o in objects) o.Draw(c);
    }

    /// <summary>One common layer, otherwise a second spotlight would darken the first one.</summary>
    private static void DrawShade(SKCanvas c, IEnumerable<SpotlightObject> spotlights, SKRect image)
    {
        c.SaveLayer(image, null);
        c.DrawColor(Shade);
        using var hole = new SKPaint { BlendMode = SKBlendMode.Clear, IsAntialias = true };
        foreach (var s in spotlights) c.DrawRoundRect(s.Bounds, SpotlightCorner, SpotlightCorner, hole);
        c.Restore();
    }
}
