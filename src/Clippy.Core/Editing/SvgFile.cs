using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Xml;
using System.Xml.Linq;
using Clippy.Core.Imaging;
using SkiaSharp;

namespace Clippy.Core.Editing;

/// <summary>
/// Saves an image with its editable objects as SVG. Every other program sees the embedded image with vector shapes on
/// top. Clippy restores the objects from an extra attribute on each shape.
/// </summary>
public static class SvgFile
{
    public const string Extension = ".svg";
    private const string PngPrefix = "data:image/png;base64,", SpotlightMask = "clippy-spotlights";
    private static readonly XNamespace Svg = "http://www.w3.org/2000/svg", Clippy = "https://clippy.invalid/svg/1";
    private static readonly XName Data = Clippy + "object", Image = Clippy + "image";

    private static readonly JsonSerializerOptions Json = new()
    {
        IgnoreReadOnlyProperties = true,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        Converters = { new PointConverter(), new ColorConverter(), new JsonStringEnumConverter() },
    };

    /// <param name="ChangedElsewhere">Shapes were edited in another program; those edits are not in <paramref name="Objects"/>.</param>
    public sealed record Content(SKBitmap Image, IReadOnlyList<EditorObject> Objects, bool ChangedElsewhere);

    public static bool IsSvg(string path) => Path.GetExtension(path).Equals(Extension, StringComparison.OrdinalIgnoreCase);

    public static void Save(string path, SKBitmap image, IReadOnlyList<EditorObject> objects)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        // Written next to the target first, so a failure cannot destroy the previous version.
        var temp = path + ".tmp";
        File.WriteAllText(temp, Write(image, objects));
        File.Move(temp, path, overwrite: true);
    }

    public static Content Load(string path) => Read(File.ReadAllText(path));

    internal static string Write(SKBitmap image, IReadOnlyList<EditorObject> objects)
    {
        int w = image.Width, h = image.Height;
        var root = new XElement(Svg + "svg", new XAttribute(XNamespace.Xmlns + "clippy", Clippy),
            new XAttribute("width", w), new XAttribute("height", h), new XAttribute("viewBox", $"0 0 {w} {h}"),
            new XElement(Svg + "image", new XAttribute(Image, "base"), new XAttribute("width", w), new XAttribute("height", h),
                new XAttribute("href", PngPrefix + Convert.ToBase64String(ImageFile.Encode(image, ".png")))));
        var spotlights = objects.OfType<SpotlightObject>().ToList();
        if (spotlights.Count > 0) root.Add(Shade(spotlights, w, h));
        root.Add(objects.Select(o => Element(o, w, h)));
        return new XDocument(root).ToString(SaveOptions.DisableFormatting);
    }

    internal static Content Read(string svg)
    {
        try
        {
            using var reader = XmlReader.Create(new StringReader(svg), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            var root = XDocument.Load(reader).Root!;
            var href = root.Elements(Svg + "image").FirstOrDefault(e => e.Attribute(Image) != null)?.Attribute("href")?.Value;
            if (href == null || !href.StartsWith(PngPrefix))
                throw new InvalidDataException("Nur SVG-Dateien, die mit Clippy gespeichert wurden, können bearbeitet werden.");
            var image = ImageFile.Decode(Convert.FromBase64String(href[PngPrefix.Length..])) ?? throw new InvalidDataException("Das eingebettete Bild ist beschädigt.");
            var elements = root.Descendants().Where(e => e.Attribute(Data) != null).ToList();
            var objects = elements.Select(e => JsonSerializer.Deserialize<EditorObject>(e.Attribute(Data)!.Value, Json)!).ToList();
            var changed = elements.Zip(objects).Any(p => Signature(p.First) != Signature(Element(p.Second, image.Width, image.Height)));
            return new Content(image, objects, changed);
        }
        catch (Exception e) when (e is XmlException or FormatException or JsonException or NotSupportedException)
        {
            throw new InvalidDataException("Die SVG-Datei ist beschädigt: " + e.Message, e);
        }
    }

    private static XElement Element(EditorObject o, int width, int height)
    {
        var group = new XElement(Svg + "g", new XAttribute(Data, JsonSerializer.Serialize(o, Json)));
        if (o is MarkerObject) group.Add(new XAttribute("style", "mix-blend-mode:multiply"));
        // Skia turns the same drawing code that is used on screen into SVG shapes.
        using var stream = new MemoryStream();
        using (var canvas = SKSvgCanvas.Create(SKRect.Create(width, height), stream)) o.Draw(canvas);
        stream.Position = 0;
        group.Add(XDocument.Load(stream).Root!.Elements());
        return group;
    }

    private static IEnumerable<XElement> Shade(IEnumerable<SpotlightObject> spotlights, int width, int height)
    {
        yield return new XElement(Svg + "mask", new XAttribute("id", SpotlightMask),
            Rect(SKRect.Create(width, height), "white"),
            spotlights.Select(s => Rect(s.Bounds, "black", new XAttribute("rx", Number(ObjectRenderer.SpotlightCorner)))));
        yield return Rect(SKRect.Create(width, height), "black",
            new XAttribute("fill-opacity", Number(ObjectRenderer.Shade.Alpha / 255f)), new XAttribute("mask", $"url(#{SpotlightMask})"));
    }

    private static XElement Rect(SKRect r, string fill, params XAttribute[] more) => new(Svg + "rect",
        new XAttribute("x", Number(r.Left)), new XAttribute("y", Number(r.Top)), new XAttribute("width", Number(r.Width)), new XAttribute("height", Number(r.Height)),
        new XAttribute("fill", fill), more);

    private static string Number(float value) => value.ToString(CultureInfo.InvariantCulture);

    /// <summary>The geometry of a shape. Other programs add attributes of their own, which do not matter here.</summary>
    private static string Signature(XElement group)
    {
        string[] geometry = ["transform", "d", "x", "y", "width", "height", "cx", "cy", "r", "rx", "ry", "points"];
        return string.Join('\n', group.DescendantsAndSelf().SelectMany(e => geometry.Select(name => e.Attribute(name)?.Value)));
    }

    private sealed class PointConverter : JsonConverter<SKPoint>
    {
        public override SKPoint Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) =>
            JsonSerializer.Deserialize<float[]>(ref reader) is [var x, var y] ? new SKPoint(x, y) : throw new JsonException("Punkt erwartet");

        public override void Write(Utf8JsonWriter writer, SKPoint p, JsonSerializerOptions options)
        {
            writer.WriteStartArray();
            writer.WriteNumberValue(p.X);
            writer.WriteNumberValue(p.Y);
            writer.WriteEndArray();
        }
    }

    private sealed class ColorConverter : JsonConverter<SKColor>
    {
        public override SKColor Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) =>
            SKColor.TryParse(reader.GetString(), out var color) ? color : throw new JsonException("Farbe erwartet");

        public override void Write(Utf8JsonWriter writer, SKColor color, JsonSerializerOptions options) => writer.WriteStringValue($"#{(uint)color:X8}");
    }
}
