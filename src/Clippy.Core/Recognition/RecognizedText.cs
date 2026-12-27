using System.Globalization;
using System.Text;
using SkiaSharp;

namespace Clippy.Core.Recognition;

/// <param name="Start">Position of the word in the text of its line.</param>
public sealed record RecognizedWord(string Text, SKRectI Area, int Start);

public sealed record RecognizedLine(string Text, IReadOnlyList<RecognizedWord> Words, bool StartsParagraph);

/// <summary>Text found in an image, with the position of every word.</summary>
public sealed record RecognizedText(IReadOnlyList<RecognizedLine> Lines)
{
    public override string ToString()
    {
        var result = new StringBuilder();
        foreach (var line in Lines)
        {
            if (result.Length > 0) result.Append(line.StartsParagraph ? "\n\n" : "\n");
            result.Append(line.Text);
        }
        return result.ToString();
    }

    /// <summary>Reads Tesseract's TSV output.</summary>
    /// <param name="scale">How much the image was enlarged before the recognition.</param>
    public static RecognizedText FromTsv(string tsv, double scale = 1)
    {
        const int block = 2, paragraph = 3, line = 4, left = 6, top = 7, width = 8, height = 9, text = 11, columns = 12;
        var lines = new List<RecognizedLine>();
        var words = new List<RecognizedWord>();
        var content = new StringBuilder();
        var current = (Block: "", Paragraph: "", Line: "");
        var lastParagraph = ("", "");

        foreach (var row in tsv.Split('\n').Skip(1))
        {
            var cells = row.TrimEnd('\r').Split('\t', columns);
            if (cells.Length < columns || string.IsNullOrWhiteSpace(cells[text])) continue;
            var key = (cells[block], cells[paragraph], cells[line]);
            if (key != current) { FinishLine(); current = key; }
            if (content.Length > 0) content.Append(' ');
            var word = cells[text].Trim();
            int x = Number(left), y = Number(top);
            var area = new SKRectI((int)Math.Floor(x / scale), (int)Math.Floor(y / scale),
                (int)Math.Ceiling((x + Number(width)) / scale), (int)Math.Ceiling((y + Number(height)) / scale));
            words.Add(new RecognizedWord(word, area, content.Length));
            content.Append(word);

            int Number(int column) => int.Parse(cells[column], CultureInfo.InvariantCulture);
        }
        FinishLine();
        return new RecognizedText(lines);

        void FinishLine()
        {
            if (words.Count == 0) return;
            var place = (current.Block, current.Paragraph);
            lines.Add(new RecognizedLine(content.ToString(), words.ToList(), place != lastParagraph));
            lastParagraph = place;
            words.Clear();
            content.Clear();
        }
    }
}
