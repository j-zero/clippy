using System.Text;
using Clippy.Core.Guides;
using Clippy.Core.Imaging;
using SkiaSharp;

namespace Clippy.Core.Tests;

public class GuideTests
{
    private static GuideStep Step(int w, int h, string caption)
    {
        using var image = ImageOps.New(w, h);
        image.Erase(SKColors.SteelBlue);
        return new GuideStep(ImageFile.Encode(image, ".png"), caption);
    }

    [Fact]
    public void Html_is_one_file_and_escapes_text()
    {
        var html = new Guide("A & B", [Step(10, 10, "<script>x</script>"), Step(10, 10, "")]).ToHtml();
        Assert.Contains("A &amp; B", html);
        Assert.Contains("&lt;script&gt;", html);
        Assert.DoesNotContain("<script", html);
        Assert.Equal(2, html.Split("data:image/png;base64,").Length - 1);
        Assert.DoesNotContain("http", html);
    }

    [Fact]
    public void Pdf_puts_every_step_completely_on_a_page()
    {
        var guide = new Guide("Größe ändern 👋", [Step(1920, 1080, "Übersicht\nmit zwei Zeilen"), Step(1920, 1080, "Zweitens"), Step(300, 4000, "Hoch"), Step(200, 100, string.Join(' ', Enumerable.Repeat("viel Text", 1500)))]);
        var pdf = guide.ToPdf();
        if (Environment.GetEnvironmentVariable("CLIPPY_SHOTS") is { } dir) File.WriteAllBytes(Path.Combine(dir, "guide.pdf"), pdf);
        Assert.StartsWith("%PDF", Encoding.ASCII.GetString(pdf, 0, 4));
        var pages = Encoding.Latin1.GetString(pdf).Split("/Type /Page\n").Length - 1;
        Assert.InRange(pages, 4, 9);
    }

    [Fact]
    public void Long_words_are_split_and_line_breaks_kept()
    {
        using var font = new SKFont(SKTypeface.Default, 10);
        var lines = Guide.Wrap("eins zwei\n\n" + new string('x', 200), font, 100);
        Assert.Equal(["eins zwei", ""], lines.Take(2));
        Assert.Equal(200, lines.Skip(2).Sum(l => l.Length));
        Assert.All(lines, l => Assert.True(font.MeasureText(l) <= 100));
        Assert.Empty(Guide.Wrap(" \n", font, 100));
    }
}
