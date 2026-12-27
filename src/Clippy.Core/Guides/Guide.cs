using System.Net;
using System.Text;
using Clippy.Core.Imaging;
using SkiaSharp;

namespace Clippy.Core.Guides;

/// <param name="Png">Encoded by us, so metadata of the original file (place, camera) does not get into the guide.</param>
public sealed record GuideStep(byte[] Png, string Caption);

/// <summary>Several screenshots with comments, written as one file.</summary>
public sealed record Guide(string Title, IReadOnlyList<GuideStep> Steps)
{
    /// <summary>A page without external files or scripts.</summary>
    public string ToHtml()
    {
        var html = new StringBuilder($$"""
            <!DOCTYPE html>
            <html lang="de">
            <head>
            <meta charset="utf-8">
            <meta name="viewport" content="width=device-width, initial-scale=1">
            <title>{{WebUtility.HtmlEncode(Title)}}</title>
            <style>
            body { max-width: 900px; margin: 2rem auto; padding: 0 1rem; font: 16px/1.5 sans-serif; color: #222; background: #fff; }
            section { margin: 2rem 0; break-inside: avoid; }
            p { white-space: pre-wrap; }
            img { max-width: 100%; height: auto; border: 1px solid #ccc; }
            </style>
            </head>
            <body>
            <h1>{{WebUtility.HtmlEncode(Title)}}</h1>

            """);
        for (var i = 0; i < Steps.Count; i++)
            html.Append($"<section>\n<h2>Schritt {i + 1}</h2>\n")
                .Append(Steps[i].Caption.Length > 0 ? $"<p>{WebUtility.HtmlEncode(Steps[i].Caption)}</p>\n" : "")
                .Append($"<img alt=\"Schritt {i + 1}\" src=\"data:image/png;base64,{Convert.ToBase64String(Steps[i].Png)}\">\n</section>\n");
        return html.Append("</body>\n</html>\n").ToString();
    }

    /// <summary>A4 pages. A step moves to the next page as a whole instead of being torn apart.</summary>
    public byte[] ToPdf()
    {
        const float width = 595, height = 842, margin = 48, content = width - 2 * margin, bottom = height - margin;
        using var buffer = new MemoryStream();
        using (var document = SKDocument.CreatePdf(buffer, new SKDocumentPdfMetadata { Title = Title, Creator = "Clippy", EncodingQuality = 101, RasterDpi = 150 }))
        {
            using var regular = SKTypeface.FromFamilyName("sans-serif") ?? SKTypeface.Default;
            using var bold = SKTypeface.FromFamilyName("sans-serif", SKFontStyle.Bold) ?? SKTypeface.Default;
            using SKFont titleFont = new(bold, 22), headFont = new(bold, 13), textFont = new(regular, 11);
            using var black = new SKPaint { Color = SKColors.Black, IsAntialias = true };
            using var frame = new SKPaint { Color = SKColors.LightGray, Style = SKPaintStyle.Stroke, StrokeWidth = .5f };
            var canvas = document.BeginPage(width, height);
            var y = margin;
            if (Title.Length > 0) { Write(Wrap(Title, titleFont, content), titleFont); y += 12; }
            for (var i = 0; i < Steps.Count; i++)
            {
                using var bitmap = ImageFile.Decode(Steps[i].Png) ?? throw new InvalidDataException($"Das Bild von Schritt {i + 1} ist beschädigt.");
                using var image = SKImage.FromBitmap(bitmap);
                var lines = Wrap(Steps[i].Caption, textFont, content);
                var text = headFont.Spacing + lines.Count * textFont.Spacing + 6;
                // Screenshots at 96 dpi, smaller if they would not fit.
                var scale = Math.Min(.75f, content / image.Width);
                var room = bottom - margin - Math.Min(text, (bottom - margin) / 2);
                scale = Math.Min(scale, room / image.Height);
                if (y > margin && y + text + image.Height * scale > bottom) NextPage();
                Write([$"Schritt {i + 1}"], headFont);
                Write(lines, textFont);
                y += 6;
                if (y + image.Height * scale > bottom + 1) NextPage();
                var area = SKRect.Create(margin, y, image.Width * scale, image.Height * scale);
                canvas.DrawImage(image, area, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
                canvas.DrawRect(area, frame);
                y = area.Bottom + 24;
            }
            document.EndPage();
            document.Close();

            void NextPage() { document.EndPage(); canvas = document.BeginPage(width, height); y = margin; }

            void Write(IEnumerable<string> lines, SKFont font)
            {
                foreach (var line in lines)
                {
                    if (y + font.Spacing > bottom) NextPage();
                    DrawText(canvas, line, margin, y - font.Metrics.Ascent, font, black);
                    y += font.Spacing;
                }
            }
        }
        return buffer.ToArray();
    }

    /// <summary>Uses another font for characters the main one does not have, such as emoji.</summary>
    private static void DrawText(SKCanvas canvas, string line, float x, float y, SKFont font, SKPaint paint)
    {
        var run = new StringBuilder();
        SKTypeface? current = null;
        foreach (var rune in line.EnumerateRunes())
        {
            var fallback = font.ContainsGlyph(rune.Value) ? null : SKFontManager.Default.MatchCharacter(rune.Value);
            if (fallback?.FamilyName != current?.FamilyName) { Flush(); current = fallback; }
            run.Append(rune.ToString());
        }
        Flush();

        void Flush()
        {
            if (run.Length == 0) return;
            using var other = current == null ? null : new SKFont(current, font.Size);
            canvas.DrawText(run.ToString(), x, y, other ?? font, paint);
            x += (other ?? font).MeasureText(run.ToString());
            run.Clear();
        }
    }

    internal static List<string> Wrap(string text, SKFont font, float width)
    {
        var lines = new List<string>();
        if (text.Trim().Length == 0) return lines;
        foreach (var paragraph in text.Trim().ReplaceLineEndings("\n").Split('\n'))
        {
            var line = "";
            foreach (var word in paragraph.Split(' '))
            {
                var rest = word;
                if (line.Length > 0 && font.MeasureText(line + " " + rest) <= width) { line += " " + rest; continue; }
                if (line.Length > 0) lines.Add(line);
                // Words that are longer than a line, e.g. links
                while (font.MeasureText(rest) > width)
                {
                    var fits = 1;
                    while (fits < rest.Length && font.MeasureText(rest[..(fits + 1)]) <= width) fits++;
                    if (char.IsHighSurrogate(rest[fits - 1]) && fits < rest.Length) fits += fits > 1 ? -1 : 1;
                    lines.Add(rest[..fits]);
                    rest = rest[fits..];
                }
                line = rest;
            }
            lines.Add(line);
        }
        return lines;
    }
}
