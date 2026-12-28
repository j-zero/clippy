using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Data;
using Avalonia.Media;
using Clippy.Core.Capture;
using SkiaSharp;
using Path = Avalonia.Controls.Shapes.Path;

namespace Clippy.App;

/// <summary>Clippy's own icons, drawn on a 24×24 grid. They take the text color and so fit light and dark themes.</summary>
public static class Icons
{
    private static readonly Dictionary<string, string> Outlines = new()
    {
        ["open"] = "M3 19 V5 H9 L11 7.5 H20 V10 M3 19 L6 10 H22 L19 19 Z",
        ["append"] = "M4 3 H20 V11 H4 Z M12 14 V21 M8.5 17.5 H15.5",
        ["save"] = "M4 4 H16 L20 8 V20 H4 Z M8 4 V9 H15 V4 M7.5 20 V14 H16.5 V20",
        ["copy"] = "M9 9 H20 V21 H9 Z M5.5 15 H4 V3 H15 V5.5",
        ["undo"] = "M8 4.5 L3.5 9 L8 13.5 M3.5 9 H14.5 A5 5 0 0 1 14.5 19 H9",
        ["redo"] = "M16 4.5 L20.5 9 L16 13.5 M20.5 9 H9.5 A5 5 0 0 0 9.5 19 H15",
        ["zoom"] = "M4 10.5 A6.5 6.5 0 1 1 17 10.5 A6.5 6.5 0 1 1 4 10.5 M15.3 15.3 L21 21",
        ["rotate"] = "M19 13 A7 7 0 1 1 16.5 7.2 M17.5 2.5 V7.5 H12.5",
        ["frame"] = "M3 3 H17 V17 H3 Z M7 21 H21 V7",
        ["ocr"] = "M3 8 V3 H8 M16 3 H21 V8 M21 16 V21 H16 M8 21 H3 V16 M8 10 V8 H16 V10 M12 8 V16.5 M10 16.5 H14",
        ["resize"] = "M4 13 V20 H11 M20 11 V4 H13 M4.5 19.5 L10 14 M14 10 L19.5 4.5",
        ["view"] = "M2 12 C6 5.5 18 5.5 22 12 C18 18.5 6 18.5 2 12 Z M9 12 A3 3 0 1 1 15 12 A3 3 0 1 1 9 12",
        ["crop"] = "M7 2 V17 H22 M2 7 H17 V22",
        ["cut"] = "M3 6.5 A2.5 2.5 0 1 1 8 6.5 A2.5 2.5 0 1 1 3 6.5 M3 17.5 A2.5 2.5 0 1 1 8 17.5 A2.5 2.5 0 1 1 3 17.5 M7.6 8 L21 17.5 M7.6 16 L21 6.5",
        ["paint"] = "M20.5 3.5 L10.5 12.5 L12.5 14.5 L20.5 3.5 M9.5 13.5 C6.5 13 6 15.5 6 17 C6 18.5 4.5 19.5 3 19.5 C6.5 21.5 12 20.5 11.8 15.8 Z",
        ["arrow"] = "M4 20 L20 4 M11 4 H20 V13",
        ["select"] = "M6 3 L18.5 13 L12.5 14 L16 20.5 L13.5 21.5 L10.5 15 L6 19 Z",
        ["bubble"] = "M3 4 H21 V16 H12 L7 21 V16 H3 Z M7 8.5 H17 M7 12 H14",
        ["step"] = "M3.5 12 A8.5 8.5 0 1 1 20.5 12 A8.5 8.5 0 1 1 3.5 12 M10 9.5 L12.5 7.5 V16.5",
        ["spotlight"] = "M9 9 H15 V15 H9 Z M12 2.5 V5 M12 19 V21.5 M2.5 12 H5 M19 12 H21.5 M5 5 L6.8 6.8 M17.2 17.2 L19 19 M19 5 L17.2 6.8 M5 19 L6.8 17.2",
        ["text"] = "M5 7.5 V4 H19 V7.5 M12 4 V20 M8.5 20 H15.5",
        ["shape"] = "M3 5 H21 V19 H3 Z",
        ["underline"] = "M7 3 V10.5 A5 5 0 0 0 17 10.5 V3 M4 20.5 H20",
        ["marker"] = "M8.5 12.5 L17 3.5 L21 7.5 L12 16 Z M8.5 12.5 L6.5 17.5 L12 16 M3 21 H15",
        ["magnify"] = "M3 3 H10 V10 H3 Z M10 10 L13 13 M12 12 H21.5 V21.5 H12 Z M16.75 14.5 V19 M14.5 16.75 H19",
        ["pin"] = "M8.5 3 H15.5 M9.5 3 V10 L6.5 14 H17.5 L14.5 10 V3 M12 14 V21",
        ["pipette"] = "M12 7 L17 12 M13.5 8.5 L4.5 17.5 L4 20 L6.5 19.5 L15.5 10.5 M14 7 L17.5 3.5 A2.1 2.1 0 0 1 20.5 6.5 L17 10",
        ["color"] = "M3.5 12 A8.5 8.5 0 1 1 20.5 12 A8.5 8.5 0 1 1 3.5 12",
        ["paste"] = "M8 4.5 H4 V21 H20 V4.5 H16 M8 2.5 H16 V6.5 H8 Z M12 10 V17 M8.5 13.5 L12 17 L15.5 13.5",
        ["wrap"] = "M3 5 H21 M3 12 H17.5 A3.5 3.5 0 0 1 17.5 19 H12 M14.5 16 L11.5 19 L14.5 22 M3 19 H7",
        ["numbers"] = "M4 4 L5.5 3 V9 M3.5 15 H6.5 L3.5 20.5 H6.5 M11 6 H21 M11 12 H21 M11 18 H21",
        ["invert"] = "M3.5 3.5 H20.5 V20.5 H3.5 Z",
    };

    private static readonly Dictionary<string, string> Fills = new()
    {
        ["redact"] = "M2 8 H16 V16 H2 Z M18 8 H22 V10 H18 Z M18 14 H22 V16 H18 Z",
        ["pixelate"] = "M3 3 H9 V9 H3 Z M15 3 H21 V9 H15 Z M9 9 H15 V15 H9 Z M3 15 H9 V21 H3 Z M15 15 H21 V21 H15 Z",
        ["lines"] = "M3 4 H21 V5 H3 Z M3 9 H21 V11.5 H3 Z M3 16 H21 V20.5 H3 Z",
        ["color"] = "M12 3.5 A8.5 8.5 0 0 1 12 20.5 Z",
        ["invert"] = "M20.5 3.5 V20.5 H3.5 Z",
    };

    public static Control Create(string name)
    {
        var canvas = new Canvas { Width = 24, Height = 24 };
        if (Fills.TryGetValue(name, out var fill)) canvas.Children.Add(Shape(fill, Avalonia.Controls.Shapes.Shape.FillProperty));
        if (Outlines.TryGetValue(name, out var outline)) canvas.Children.Add(Shape(outline, Avalonia.Controls.Shapes.Shape.StrokeProperty));
        return canvas.Children.Count > 0 ? canvas : throw new ArgumentException($"Kein Icon \"{name}\".", nameof(name));
    }

    private static Path Shape(string data, AvaloniaProperty brush)
    {
        var path = new Path { Data = Geometry.Parse(data), StrokeThickness = 1.7, StrokeLineCap = PenLineCap.Round, StrokeJoin = PenLineJoin.Round };
        path.Bind(brush, new Binding("(TextElement.Foreground)")
        {
            RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor) { AncestorType = typeof(TemplatedControl) },
            TypeResolver = (_, _) => typeof(TextElement),
        });
        return path;
    }

    /// <summary>The application icon: a clipboard whose sheet shows what is currently on the clipboard.</summary>
    public static byte[] AppIcon(int size, ClipboardContent content = ClipboardContent.None, bool magic = false)
    {
        // Nothing to report: the logo itself.
        if (!magic && (content & (ClipboardContent.Image | ClipboardContent.Files | ClipboardContent.Text)) == 0) return Logo(size);
        using var surface = SKSurface.Create(new SKImageInfo(size, size, SKColorType.Bgra8888, SKAlphaType.Premul));
        var c = surface.Canvas;
        c.Clear(SKColors.Transparent);
        c.Scale(size / 32f);
        using var fill = new SKPaint { IsAntialias = true };
        using var pen = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 2.2f, StrokeCap = SKStrokeCap.Round, StrokeJoin = SKStrokeJoin.Round };
        fill.Color = magic ? new SKColor(0xC0, 0x3D, 0xE0) : new SKColor(0x4A, 0x7A, 0xF0);
        c.DrawRoundRect(4, 4, 24, 27, 4, 4, fill);
        fill.Color = SKColors.White;
        c.DrawRoundRect(7, 8, 18, 20, 1.5f, 1.5f, fill);
        fill.Color = new SKColor(0xFB, 0xB4, 0x38);
        c.DrawRoundRect(10, 1, 12, 7, 2.5f, 2.5f, fill);
        pen.Color = new SKColor(0x14, 0x1A, 0x2E);
        if (magic) Draw("M16 11 L17.7 15.6 L22.5 17.5 L17.7 19.4 L16 24.5 L14.3 19.4 L9.5 17.5 L14.3 15.6 Z");
        else if (content.HasFlag(ClipboardContent.Image)) Draw("M9.5 24.5 L14 17 L17.5 22 L19.5 19.5 L22.5 24.5 Z M19.5 13.5 L19.6 13.5");
        else if (content.HasFlag(ClipboardContent.Files)) Draw("M10 13 H14.5 L16 15 H22 V24 H10 Z");
        else Draw("M10.5 13 H21.5 M10.5 18 H21.5 M10.5 23 H17");
        using var image = surface.Snapshot();
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();

        void Draw(string path) { using var p = SKPath.ParseSvgPathData(path); c.DrawPath(p, pen); }
    }

    /// <summary>Rendered from packaging/org.clippy.App.svg.</summary>
    private static byte[] Logo(int size)
    {
        using var stream = typeof(Icons).Assembly.GetManifestResourceStream("logo.png")!;
        using var logo = SKBitmap.Decode(stream);
        using var scaled = logo.Resize(new SKImageInfo(size, size), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        using var data = scaled.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    public static WindowIcon WindowIcon(ClipboardContent content = ClipboardContent.None, bool magic = false) =>
        new(new MemoryStream(AppIcon(64, content, magic)));
}
