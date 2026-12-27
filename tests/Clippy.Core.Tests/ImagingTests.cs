using Clippy.Core.Editing;
using Clippy.Core.Imaging;
using SkiaSharp;

namespace Clippy.Core.Tests;

public class ImagingTests
{
    /// <summary>One pixel checkerboard: any untouched pixel is pure black or white.</summary>
    private static SKBitmap Checker(int w = 40, int h = 30)
    {
        var b = ImageOps.New(w, h);
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++) b.SetPixel(x, y, (x + y) % 2 == 0 ? SKColors.Black : SKColors.White);
        return b;
    }

    private static SKBitmap Solid(int w, int h, SKColor c) { var b = ImageOps.New(w, h); b.Erase(c); return b; }

    /// <summary>Red = x, green = y.</summary>
    private static SKBitmap Gradient(int w = 40, int h = 30)
    {
        var b = ImageOps.New(w, h);
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++) b.SetPixel(x, y, new SKColor((byte)x, (byte)y, 0));
        return b;
    }

    [Fact]
    public void Selection_is_normalized_and_clamped()
    {
        Assert.Equal(new SKRectI(0, 5, 20, 30), Geometry.Selection(new(20, 99), new(-7, 5), 40, 30));
        Assert.Null(Geometry.Selection(new(10, 10), new(10, 10), 40, 30));
        Assert.Null(Geometry.Selection(new(50, 5), new(60, 9), 40, 30));
    }

    [Fact]
    public void Square_keeps_drag_direction() => Assert.Equal(new SKPoint(0, 20), Geometry.ToSquare(new(10, 10), new(0, 12)));

    [Fact]
    public void Viewport_round_trips_and_zooms_around_the_cursor()
    {
        var v = Viewport.Fit(4000, 1000, 800, 600);
        Assert.Equal(.2, v.Zoom, 3);
        var p = v.ToImage(123, 300);
        var (x, y) = v.ToView(p);
        Assert.Equal(123, x, 2);
        Assert.Equal(300, y, 2);
        var after = v.ZoomAt(2, 123, 300).ToImage(123, 300);
        Assert.Equal(p.X, after.X, 1);
        Assert.Equal(p.Y, after.Y, 1);
    }

    [Fact]
    public void Crop_takes_exactly_the_area()
    {
        using var src = Gradient();
        using var r = ImageOps.Crop(src, new SKRectI(3, 4, 13, 9));
        Assert.Equal((10, 5), (r.Width, r.Height));
        Assert.Equal(new SKColor(3, 4, 0), r.GetPixel(0, 0));
        Assert.Equal(new SKColor(12, 8, 0), r.GetPixel(9, 4));
    }

    [Theory]
    [InlineData(true)] [InlineData(false)]
    public void Cut_out_joins_the_remaining_parts(bool vertical)
    {
        using var src = Gradient();
        using var r = ImageOps.CutOut(src, 5, 15, vertical, null);
        Assert.Equal(vertical ? (30, 30) : (40, 20), (r.Width, r.Height));
        Assert.Equal(new SKColor(4, 4, 0), r.GetPixel(4, 4));
        Assert.Equal(vertical ? new SKColor(15, 4, 0) : new SKColor(4, 15, 0), vertical ? r.GetPixel(5, 4) : r.GetPixel(4, 5));
    }

    [Theory]
    [InlineData(ColorEffect.Grayscale)] [InlineData(ColorEffect.Sepia)] [InlineData(ColorEffect.Tint)] [InlineData(ColorEffect.FloydSteinberg)]
    public void Inverted_color_effect_changes_only_the_outside(ColorEffect effect)
    {
        using var src = Solid(20, 20, new SKColor(200, 100, 50));
        using var r = ImageOps.Outside(src, new SKRectI(5, 5, 10, 10), b => ImageOps.ApplyColor(b, effect, SKColors.Green));
        Assert.Equal(src.GetPixel(7, 7), r.GetPixel(7, 7));
        Assert.NotEqual(src.GetPixel(0, 0), r.GetPixel(0, 0));
    }

    [Fact]
    public void Redaction_is_opaque_even_with_a_translucent_color()
    {
        using var src = Checker();
        using var r = ImageOps.Redact(src, new SKRectI(0, 0, 10, 10), new SKColor(0, 0, 0, 40));
        Assert.Equal(SKColors.Black, r.GetPixel(1, 0));
        Assert.Equal(SKColors.Black, r.GetPixel(9, 9));
    }

    [Fact]
    public void Invert_twice_is_the_original()
    {
        using var src = Gradient();
        var area = new SKRectI(2, 2, 20, 20);
        using var once = ImageOps.Invert(src, area);
        using var twice = ImageOps.Invert(once, area);
        Assert.Equal(new SKColor(250, 250, 255), once.GetPixel(5, 5));
        Assert.Equal(src.Bytes, twice.Bytes);
    }

    [Fact]
    public void Transforms()
    {
        using var src = Gradient();
        using var r90 = ImageOps.Apply(src, Transform.Rotate90);
        Assert.Equal((30, 40), (r90.Width, r90.Height));
        Assert.Equal(src.GetPixel(0, 0), r90.GetPixel(29, 0));
        using var back = ImageOps.Apply(r90, Transform.Rotate270);
        Assert.Equal(src.Bytes, back.Bytes);
        using var flip = ImageOps.Apply(src, Transform.FlipHorizontal);
        Assert.Equal(src.GetPixel(0, 3), flip.GetPixel(39, 3));
    }

    [Fact]
    public void Append_places_images_on_the_chosen_side()
    {
        using var red = Solid(10, 10, SKColors.Red);
        using var blue = Solid(5, 20, SKColors.Blue);
        using var left = ImageOps.Append(red, blue, Side.Left, SKColors.White);
        Assert.Equal((15, 20), (left.Width, left.Height));
        Assert.Equal(SKColors.Blue, left.GetPixel(0, 0));
        Assert.Equal(SKColors.Red, left.GetPixel(6, 0));
        Assert.Equal(SKColors.White, left.GetPixel(6, 15));
    }

    [Fact]
    public void Sizes()
    {
        Assert.Equal(new SKSizeI(1280, 640), ImageOps.FitSize(2560, 1280, 1280, 1280));
        Assert.Equal(new SKSizeI(100, 50), ImageOps.FitSize(100, 50, 1280, 1280));
        using var wide = Solid(390, 5, SKColors.Red);
        using var padded = ImageOps.LimitAspectRatio(wide, 19.5);
        Assert.Equal(20, padded.Height);
    }

    [Fact]
    public void Drawing_changes_pixels_only_where_expected()
    {
        using var src = Solid(100, 100, SKColors.White);
        using var arrow = ImageOps.Paint(src, c => Drawing.Arrow(c, new(10, 50), new(90, 50), SKColors.Red, 3, false));
        Assert.Equal(SKColors.Red, arrow.GetPixel(40, 50));
        Assert.Equal(SKColors.White, arrow.GetPixel(40, 60));
        using var text = ImageOps.Paint(src, c => Drawing.Text(c, "Hallo\nWelt", new(10, 50), new TextStyle { Outlined = true, Underline = true }));
        Assert.NotEqual(src.Bytes, text.Bytes);
        using var shape = ImageOps.Paint(src, c => Drawing.Shape(c, ShapeKind.Rectangle, new(80, 80), new(20, 20), SKColors.Blue, 3, 0));
        Assert.Equal(SKColors.Blue, shape.GetPixel(20, 50));
        Assert.Equal(SKColors.White, shape.GetPixel(50, 50));
    }

    [Fact]
    public void Undo_and_redo_count_only_real_changes()
    {
        using var doc = new EditorDocument();
        doc.Set(Solid(10, 10, SKColors.Red));
        Assert.False(doc.CanUndo);
        doc.Apply(b => ImageOps.Redact(b, new SKRectI(0, 0, 5, 5), SKColors.Black));
        Assert.Equal(SKColors.Black, doc.Current!.GetPixel(0, 0));
        Assert.True(doc.Undo());
        Assert.Equal(SKColors.Red, doc.Current!.GetPixel(0, 0));
        Assert.False(doc.Undo());
        Assert.True(doc.Redo());
        Assert.Equal(SKColors.Black, doc.Current!.GetPixel(0, 0));
    }

    [Fact]
    public void Undo_history_is_limited_by_memory()
    {
        using var doc = new EditorDocument(maxHistoryBytes: 3 * 400);
        for (var i = 0; i < 10; i++) doc.Set(Solid(10, 10, SKColors.Red));
        var steps = 0;
        while (doc.Undo()) steps++;
        Assert.Equal(3, steps);
    }

    [Theory]
    [InlineData(".png")] [InlineData(".bmp")] [InlineData(".jpg")] [InlineData(".webp")]
    public void Files_round_trip(string extension)
    {
        using var dir = new TempDir();
        var path = Path.Combine(dir.Path, "sub", "x" + extension);
        using var src = Solid(13, 7, new SKColor(200, 100, 50));
        ImageFile.Save(src, path);
        using var loaded = ImageFile.Load(path);
        Assert.Equal((13, 7), (loaded.Width, loaded.Height));
        Assert.InRange(loaded.GetPixel(12, 6).Red, 195, 205);
        Assert.InRange(loaded.GetPixel(12, 6).Blue, 45, 55);
    }

    [Fact]
    public void Garbage_is_not_an_image() => Assert.Null(ImageFile.Decode([1, 2, 3, 4]));
}
