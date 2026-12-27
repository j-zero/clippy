using Clippy.Core.Config;
using Clippy.Core.Imaging;
using SkiaSharp;

namespace Clippy.Core.Editing;

public enum Tool
{
    Shape, Crop, Cut, Paint, Pipette, Arrow, Text, Underline, Marker, Redact, Pixelate, Color, Invert, Magnify, View,
    Select, Step, Spotlight, Bubble,
}

public sealed class EditorOptions
{
    public Dictionary<string, SKColor> Colors { get; } = new()
    {
        ["TextMarker"] = SKColors.Yellow, ["Rectangle"] = SKColors.Red, ["Paint"] = SKColors.Red, ["Arrow"] = SKColors.Red,
        ["Underline"] = SKColors.Orange, ["Cut"] = SKColors.Red, ["Black"] = SKColors.Black, ["ZoomRectangle"] = SKColors.Red,
        ["Text"] = SKColors.Red, ["TextOutline"] = SKColors.Black, ["AddImage"] = SKColors.Transparent, ["ColorVariation"] = SKColors.Green,
        ["Step"] = SKColors.Red, ["Bubble"] = SKColors.White,
    };

    public float LineWidth { get; set; } = 3;
    public float CornerRadius { get; set; }
    public ShapeKind Shape { get; set; } = ShapeKind.Rectangle;
    public bool ArrowBothEnds { get; set; }
    public bool Rainbow { get; set; }
    public bool Blur { get; set; }
    public bool InvertPixelate { get; set; }
    public ColorEffect ColorEffect { get; set; }
    public bool InvertColorEffect { get; set; }
    public bool CutLines { get; set; } = true;
    public bool Scissors { get; set; } = true;
    public int PixelSize { get; set; } = 8;
    public int BlurRadius { get; set; } = 6;
    /// <summary>Null: chosen from the current zoom.</summary>
    public double? MagnifyFactor { get; set; }
    /// <summary>Number for the next step; null continues the numbers in the image.</summary>
    public int? NextStep { get; set; }
    public string TextContent { get; set; } = "";
    public TextStyle TextStyle { get; set; } = new();

    /// <summary>Name of the color a tool draws with, null if it has none.</summary>
    public static string? ColorKey(Tool tool) => tool switch
    {
        Tool.Shape => "Rectangle", Tool.Paint => "Paint", Tool.Arrow => "Arrow", Tool.Underline => "Underline",
        Tool.Marker => "TextMarker", Tool.Redact => "Black", Tool.Cut => "Cut", Tool.Magnify => "ZoomRectangle",
        Tool.Text => "Text", Tool.Color => "ColorVariation",
        Tool.Step => "Step", Tool.Bubble => "Bubble", _ => null,
    };

    public void LoadColors(string path)
    {
        if (!File.Exists(path)) return;
        foreach (var (name, value) in LenientJson.ParseObject(File.ReadAllText(path)))
            if (value is string text && SKColor.TryParse(text, out var color)) Colors[name] = color;
    }

    /// <summary>Keeps entries of the file that are not tool colors, such as palettes.</summary>
    public void SaveColors(string path)
    {
        var values = File.Exists(path) ? LenientJson.ParseObject(File.ReadAllText(path)) : [];
        foreach (var (name, color) in Colors) values[name] = $"#{(uint)color:X8}";
        AppPaths.WriteAtomic(path, LenientJson.Serialize(values));
    }
}
