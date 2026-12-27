using Clippy.Core.Editing;
using Clippy.Core.Imaging;
using SkiaSharp;

namespace Clippy.Core.Tests;

public class SvgTests
{
    private static readonly EditorObject[] All =
    [
        new SpotlightObject(new(10, 10), new(280, 180)),
        new ShapeObject(ShapeKind.Circle, new(20, 20), new(80, 90), SKColors.Red, 3, 0),
        new ArrowObject(new(200, 150), new(120, 60), new SKColor(1, 2, 3, 128), 2.5f, true),
        new UnderlineObject(new(20, 120), new(90, 120), SKColors.Orange, 3),
        new MarkerObject(new(100, 20), new(180, 40), SKColors.Yellow),
        new StrokeObject([new(20, 150), new(40, 170), new(70, 140)], SKColors.Blue, 4, true),
        new TextObject("Grüße & <Text>\n2. Zeile", new(110, 100), new TextStyle { Bold = true, Align = TextAlign.Center, Outlined = true }),
        new BubbleObject("Hier", new(200, 170), new(240, 110), new TextStyle(), SKColors.White),
        new StepObject(12, new(250, 40), SKColors.Green, 3),
    ];

    private static SKBitmap Photo() => ImageOps.Redact(ImageOps.New(300, 200), new SKRectI(0, 0, 300, 200), new SKColor(200, 220, 240));

    [Fact]
    public void All_objects_survive_saving_and_loading()
    {
        using var dir = new TempDir();
        using var image = Photo();
        var path = Path.Combine(dir.Path, "a.svg");
        SvgFile.Save(path, image, All);
        if (Environment.GetEnvironmentVariable("CLIPPY_SHOTS") is { Length: > 0 } shots)
        {
            File.Copy(path, Path.Combine(shots, "all.svg"), true);
            using var expected = ImageOps.Paint(image, c => ObjectRenderer.Draw(c, All, 300, 200));
            ImageFile.Save(expected, Path.Combine(shots, "all-expected.png"));
        }
        var loaded = SvgFile.Load(path);
        using var back = loaded.Image;
        Assert.False(loaded.ChangedElsewhere);
        Assert.Equal((300, 200, new SKColor(200, 220, 240)), (back.Width, back.Height, back.GetPixel(5, 5)));
        Assert.Equal(All.Length, loaded.Objects.Count);
        foreach (var (before, after) in All.Zip(loaded.Objects))
            if (before is StrokeObject a) Assert.Equal(a.Points, Assert.IsType<StrokeObject>(after).Points); // lists compare by reference
            else Assert.Equal(before, after);
    }

    [Fact]
    public void Changes_by_other_programs_are_noticed()
    {
        using var image = Photo();
        var svg = SvgFile.Write(image, [All[1]]);
        Assert.False(SvgFile.Read(svg.Replace("<g ", "<g id=\"g1\" ")).ChangedElsewhere);
        Assert.True(SvgFile.Read(svg.Replace("<g ", "<g transform=\"translate(5)\" ")).ChangedElsewhere);
    }

    [Theory]
    [InlineData("kein xml")]
    [InlineData("<svg xmlns=\"http://www.w3.org/2000/svg\"><rect/></svg>")]
    [InlineData("<!DOCTYPE x [<!ENTITY a SYSTEM \"file:///etc/passwd\">]><svg>&a;</svg>")]
    public void Other_files_are_rejected(string content) => Assert.Throws<InvalidDataException>(() => SvgFile.Read(content));
}
