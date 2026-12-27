using SkiaSharp;

namespace Clippy.Core.Imaging;

public static class Geometry
{
    /// <summary>Turns a drag in any direction into a rectangle inside the image. Null if nothing is selected.</summary>
    public static SKRectI? Selection(SKPoint from, SKPoint to, int width, int height)
    {
        var rect = new SKRectI(
            Math.Clamp((int)Math.Floor(Math.Min(from.X, to.X)), 0, width),
            Math.Clamp((int)Math.Floor(Math.Min(from.Y, to.Y)), 0, height),
            Math.Clamp((int)Math.Ceiling(Math.Max(from.X, to.X)), 0, width),
            Math.Clamp((int)Math.Ceiling(Math.Max(from.Y, to.Y)), 0, height));
        return rect.Width > 0 && rect.Height > 0 ? rect : null;
    }

    /// <summary>End point that makes the drag a square, keeping the dragged direction.</summary>
    public static SKPoint ToSquare(SKPoint from, SKPoint to)
    {
        var side = Math.Max(Math.Abs(to.X - from.X), Math.Abs(to.Y - from.Y));
        return new SKPoint(from.X + (to.X < from.X ? -side : side), from.Y + (to.Y < from.Y ? -side : side));
    }
}

/// <summary>Maps between image pixels and the control showing the image.</summary>
public readonly record struct Viewport(double Zoom, double OffsetX, double OffsetY)
{
    public const double MinZoom = 0.05, MaxZoom = 32;

    public SKPoint ToImage(double x, double y) => new((float)((x - OffsetX) / Zoom), (float)((y - OffsetY) / Zoom));

    public (double X, double Y) ToView(SKPoint p) => (p.X * Zoom + OffsetX, p.Y * Zoom + OffsetY);

    /// <summary>Changes the zoom while the image point under (x, y) stays where it is.</summary>
    public Viewport ZoomAt(double zoom, double x, double y)
    {
        zoom = Math.Clamp(zoom, MinZoom, MaxZoom);
        var p = ToImage(x, y);
        return new Viewport(zoom, x - p.X * zoom, y - p.Y * zoom);
    }

    /// <summary>Centers an axis where the image is smaller than the view, otherwise prevents gaps at the edges.</summary>
    public Viewport Constrain(double imageW, double imageH, double viewW, double viewH) => this with
    {
        OffsetX = Axis(OffsetX, imageW * Zoom, viewW),
        OffsetY = Axis(OffsetY, imageH * Zoom, viewH),
    };

    public static Viewport Fit(double imageW, double imageH, double viewW, double viewH, double maxZoom = MaxZoom)
    {
        var zoom = Math.Clamp(Math.Min(viewW / imageW, viewH / imageH), MinZoom, maxZoom);
        return new Viewport(zoom, 0, 0).Constrain(imageW, imageH, viewW, viewH);
    }

    private static double Axis(double offset, double size, double view) =>
        size <= view ? (view - size) / 2 : Math.Clamp(offset, view - size, 0);
}
