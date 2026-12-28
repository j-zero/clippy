using System.Text;
using Clippy.Core.Config;
using Clippy.Core.Text;

namespace Clippy.Core.Tests;

public sealed class TextFunctionTests
{
    private static string Run(string name, string s) => TextFunctions.All.Single(f => f.Name == name).Run(s);

    [Theory]
    [InlineData("Zeilen sortieren", "Bild 10\nBild 9\nä\nz\n", "ä\nBild 9\nBild 10\nz\n")]
    [InlineData("Zeilen umdrehen", "a\r\nb\r\n", "b\r\na\r\n")]
    [InlineData("Doppelte Zeilen entfernen", "a\nb\na", "a\nb")]
    [InlineData("Leere Zeilen entfernen", "a\n \n\nb\n", "a\nb\n")]
    [InlineData("Jede Zeile trimmen", " a \n\tb", "a\nb")]
    [InlineData("Zeilen nummerieren", "a\nb\n", "1. a\n2. b\n")]
    [InlineData("Zeilen zu einer verbinden", "a \n\n b", "a b")]
    [InlineData("Als Base64 kodieren", "Größe", "R3LDtsOfZQ==")]
    [InlineData("Für URL kodieren", "a b&ä", "a%20b%26%C3%A4")]
    [InlineData("HTML-Kodierung auflösen", "&lt;b&gt; &amp; &auml;", "<b> & ä")]
    public void Functions(string name, string input, string expected) => Assert.Equal(expected, Run(name, input));

    [Fact]
    public void Every_function_accepts_empty_text_and_has_its_own_name()
    {
        Assert.All(TextFunctions.All, f => Assert.True(f.Run("").Length < 5));
        Assert.Equal(TextFunctions.All.Count, TextFunctions.All.Select(f => f.Name).Distinct().Count());
    }

    [Fact]
    public void Unicode_styles_are_reversible_and_counted_correctly()
    {
        const string text = "ACHIRZ achirz ½ ﬁ 😀";
        foreach (var style in new[] { TextTools.Fraktur, TextTools.Monospace, TextTools.Bold, TextTools.Italic, TextTools.Strikethrough })
        {
            Assert.NotEqual(text, style(text));
            Assert.Equal(text, TextTools.PlainLetters(style(text)));
        }
        Assert.Equal("9 Zeichen, 2 Wörter, 1 Zeile", TextTools.Describe("eins " + TextTools.Monospace("zwei")));
        Assert.Equal("1 Zeichen, 1 Wort, 1 Zeile", TextTools.Describe("a"));
    }

    [Fact]
    public void Collector_pipeline()
    {
        var o = new CollectorOptions
        {
            Trim = true, RemoveEmpty = true, Match = new(@"^x\d", true), MatchNegate = true,
            Unique = true, UniqueIgnoreCase = true, Order = CollectorOrder.Ascending, Prefix = "<", Suffix = ">",
        };
        Assert.Equal(["<a>", "<b9>", "<b10>"], StringCollection.Process([" b10", "b9", "a", "A", "X1", " "], o));
        Assert.Equal(["b", "a"], StringCollection.Process(["a", "b"], new() { Order = CollectorOrder.Reversed }));
        // Plain text is not a regular expression, neither in the pattern nor in the replacement.
        Assert.Equal(["$1b"], StringCollection.Process(["a.b"], new() { Replace = new("a."), ReplaceWith = "$1" }));
        Assert.Equal(["b-a"], StringCollection.Process(["a.b"], new() { Replace = new(@"(\w)\.(\w)", true), ReplaceWith = "$2-$1" }));
        Assert.Empty(StringCollection.Process(["abc"], new() { Match = new("B", false, true) }));
        Assert.ThrowsAny<ArgumentException>(() => StringCollection.Process(["a"], new() { Match = new("(", true) }));
    }

    [Theory]
    [InlineData(CollectorFormat.Lines, "it's\n\"ä\"")]
    [InlineData(CollectorFormat.Sql, "('it''s', '\"ä\"')")]
    [InlineData(CollectorFormat.Json, "[\"it's\", \"\\\"ä\\\"\"]")]
    [InlineData(CollectorFormat.Markdown, "- it's\n- \"ä\"")]
    [InlineData(CollectorFormat.Numbered, "1. it's\n2. \"ä\"")]
    [InlineData(CollectorFormat.Custom, "it's\t|\n\"ä\"")]
    public void Collector_formats(CollectorFormat format, string expected) =>
        Assert.Equal(expected, StringCollection.Join(["it's", "\"ä\""], format, @"\t|\n"));

    [Fact]
    public void Files_keep_encoding_and_line_breaks()
    {
        var path = Path.GetTempFileName();
        try
        {
            foreach (var encoding in new Encoding[] { new UTF8Encoding(false), new UTF8Encoding(true), Encoding.Unicode, Encoding.BigEndianUnicode, Encoding.Latin1 })
            {
                byte[] data = [.. encoding.Preamble, .. encoding.GetBytes("Größe\r\nzwei\r\n")];
                File.WriteAllBytes(path, data);
                var file = TextFile.Load(path);
                Assert.Equal("Größe\nzwei\n", file.Text);
                file.Save(path);
                Assert.Equal(data, File.ReadAllBytes(path));
            }
            (TextFile.Load(path) with { Text = "5 €" }).Save(path); // Latin-1 has no euro sign
            Assert.Equal("5 €", File.ReadAllText(path));
            File.WriteAllBytes(path, [0x89, 0x50, 0, 0xFF]);
            Assert.Throws<InvalidDataException>(() => TextFile.Load(path));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Settings_store_maps()
    {
        var path = Path.GetTempFileName();
        try
        {
            new Settings(path).Set("Collector", new Dictionary<string, object?> { ["Trim"] = true, ["Prefix"] = "\"" });
            var settings = new Settings(path);
            settings.Load();
            Assert.Equal((true, "\""), (settings.GetMap("Collector")["Trim"], settings.GetMap("Collector")["Prefix"]));
            Assert.Empty(settings.GetMap("x"));
        }
        finally { File.Delete(path); }
    }
}
