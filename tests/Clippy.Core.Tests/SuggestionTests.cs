using Clippy.Core.Imaging;
using Clippy.Core.Text;
using SkiaSharp;

namespace Clippy.Core.Tests;

public class SuggestionTests
{
    private static readonly TimeZoneInfo Zone = TimeZoneInfo.CreateCustomTimeZone("t", TimeSpan.FromHours(2), "t", "t");

    [Theory]
    [InlineData("{\"b\":1.10,\"b\":\"ä<\",\"a\":12345678901234567890}", "JSON formatieren", "{\n  \"b\": 1.10,\n  \"b\": \"ä<\",\n  \"a\": 12345678901234567890\n}")]
    [InlineData("[ 1,\n 2 ]", "JSON verkleinern", "[1,2]")]
    [InlineData("https://a.de/x?utm_source=n&id=5&fbclid=z#top", "Tracking aus dem Link entfernen", "https://a.de/x?id=5#top")]
    [InlineData("https://a.de/?gclid=1", "Tracking aus dem Link entfernen", "https://a.de/")]
    [InlineData("SGFsbG8gV2VsdCE=", "Base64 dekodieren", "Hallo Welt!")]
    [InlineData("eyJhbGciOiJub25lIn0.eyJzdWIiOiJ4In0.c2ln", "JWT-Inhalt anzeigen", "{\n  \"sub\": \"x\"\n}")]
    [InlineData("a%20b%C3%A4", "URL-Kodierung auflösen", "a bä")]
    [InlineData("1700000000", "Zeitstempel als Datum", "2023-11-15 00:13:20 +02:00")]
    [InlineData("1700000000123", "Zeitstempel als Datum", "2023-11-15 00:13:20.123 +02:00")]
    [InlineData("2023-11-15 00:13:20", "Datum als Unix-Zeitstempel", "1700000000")]
    [InlineData("2023-11-14T22:13:20Z", "Datum als Unix-Zeitstempel", "1700000000")]
    public void Fitting_conversions_are_offered(string text, string name, string expected) =>
        Assert.Equal(expected, Assert.Single(TextSuggestions.For($" {text}\n", Zone), s => s.Name == name).Result);

    [Theory]
    [InlineData("Ein ganz normaler Satz.")] [InlineData("password")] [InlineData("Donaudampfschiff")] [InlineData("{kein json}")]
    [InlineData("https://a.de/x?id=5")] [InlineData("https://a.de/x#a?utm_source=1")] [InlineData("0123456789")] [InlineData("9999999999")] [InlineData("100 % sicher")]
    [InlineData("2023-13-45")] [InlineData("")] [InlineData(null)]
    public void Ordinary_text_gets_no_suggestions(string? text) => Assert.Empty(TextSuggestions.For(text, Zone));

    [Theory]
    [InlineData("https://example.org/?a=1")] [InlineData("Grüße 👋\nzweite Zeile")]
    public void Qr_codes_can_be_read_back(string text)
    {
        using var code = QrCode.Create(text);
        Assert.Equal([text], QrCode.Read(code));
        // As part of a larger, transparent screenshot
        using var page = ImageOps.New(900, 700);
        page.Erase(SKColors.Transparent);
        using (var c = new SKCanvas(page)) c.DrawBitmap(code, 300, 200);
        Assert.Equal([text], QrCode.Read(page));
    }

    [Fact]
    public void Several_or_no_qr_codes()
    {
        using var one = QrCode.Create("eins");
        using var two = QrCode.Create("zwei");
        using var both = ImageOps.Append(one, two, Side.Bottom, SKColors.White);
        Assert.Equal(["eins", "zwei"], QrCode.Read(both));
        using var empty = ImageOps.New(200, 100);
        Assert.Empty(QrCode.Read(empty));
        Assert.Throws<InvalidDataException>(() => QrCode.Create(new string('x', 5000)));
    }

    [Fact]
    public void Frame_effects_follow_the_outline()
    {
        using var red = ImageOps.New(100, 60);
        red.Erase(SKColors.Red);
        using var round = FrameEffects.RoundCorners(red, 20);
        Assert.Equal((0, 255), (round.GetPixel(0, 0).Alpha, round.GetPixel(50, 0).Alpha));
        using var shadow = FrameEffects.Shadow(round, 16);
        Assert.Equal((164, 124), (shadow.Width, shadow.Height));
        Assert.Equal(SKColors.Red, shadow.GetPixel(82, 62));
        Assert.InRange(shadow.GetPixel(82, 32 + 60 + 4).Alpha, 20, 200);
        Assert.Equal(0, shadow.GetPixel(0, 0).Alpha);
    }

    [Theory]
    [InlineData(Side.Top)] [InlineData(Side.Bottom)] [InlineData(Side.Left)] [InlineData(Side.Right)]
    public void Only_the_chosen_side_is_torn(Side side)
    {
        using var red = ImageOps.New(100, 80);
        red.Erase(SKColors.Red);
        using var torn = FrameEffects.TearEdge(red, side, new Random(1));
        bool Damaged(Side s) => Enumerable.Range(20, 50).Any(i => (s switch
        {
            Side.Top => torn.GetPixel(i, 0), Side.Bottom => torn.GetPixel(i, 79), Side.Left => torn.GetPixel(0, i), _ => torn.GetPixel(99, i),
        }).Alpha == 0);
        foreach (var s in Enum.GetValues<Side>()) Assert.Equal(s == side, Damaged(s));
        Assert.Equal(SKColors.Red, torn.GetPixel(50, 40));
    }
}
