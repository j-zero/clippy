using Clippy.Core.Recognition;
using SkiaSharp;

namespace Clippy.Core.Tests;

public class RecognitionTests
{
    private static RecognizedText Line(string text) => RecognizedText.FromTsv("header\n" + string.Concat(
        text.Split(' ').Select((w, i) => $"5\t1\t1\t1\t1\t{i + 1}\t{i * 100}\t20\t80\t30\t95\t{w}\n")));

    [Fact]
    public void Tsv_becomes_lines_paragraphs_and_scaled_positions()
    {
        var text = RecognizedText.FromTsv("header\n4\t1\t1\t1\t1\t0\t0\t0\t9\t9\t-1\t\n"
            + "5\t1\t1\t1\t1\t1\t20\t40\t60\t30\t96.1\tHallo\n5\t1\t1\t1\t1\t2\t100\t40\t61\t30\t90\tWelt\n"
            + "5\t1\t1\t1\t2\t1\t20\t80\t60\t30\t90\tzwei\r\n5\t1\t2\t1\t1\t1\t20\t200\t60\t30\t90\tneu\n", scale: 2);
        Assert.Equal("Hallo Welt\nzwei\n\nneu", text.ToString());
        Assert.Equal(new SKRectI(50, 20, 81, 35), text.Lines[0].Words[1].Area);
    }

    [Theory]
    [InlineData("Mail: a.b+c@example.co.uk bitte", SensitiveKind.Email, "a.b+c@example.co.uk")]
    [InlineData("Host 10.0.0.255 ok", SensitiveKind.IpAddress, "10.0.0.255")]
    [InlineData("addr fe80::1 up", SensitiveKind.IpAddress, "fe80::1")]
    [InlineData("Konto DE89 3704 0044 0532 0130 00 bei", SensitiveKind.Iban, "DE89 3704 0044 0532 0130 00")]
    [InlineData("verlesen DE00 3704 0044 0532 0130 00", SensitiveKind.Iban, "DE00 3704 0044 0532 0130 00")]
    [InlineData("Karte 4111 1111 1111 1111 gültig", SensitiveKind.CardNumber, "4111 1111 1111 1111")]
    [InlineData("password = hunter2", SensitiveKind.Secret, "hunter2")]
    [InlineData("export X ghp_abcdefghijklmnop1234", SensitiveKind.Secret, "ghp_abcdefghijklmnop1234")]
    [InlineData("Tel. +49 170 1234567 abends", SensitiveKind.Phone, "+49 170 1234567")]
    public void Finds(string line, SensitiveKind kind, string expected)
    {
        var match = Assert.Single(SensitiveData.Find(Line(line)));
        Assert.Equal((kind, expected), (match.Kind, match.Text));
    }

    [Theory]
    [InlineData("Version 1.2.3 vom 24.12.2026 um 12:30:45")]
    [InlineData("Host 999.1.2.3 und Rechnung 4111 1111 1111 1112")]
    [InlineData("Donaudampfschifffahrtsgesellschaftskapitän sagt Hallo")]
    [InlineData("Das Passwort wurde geändert")]
    public void Ignores(string line) => Assert.Empty(SensitiveData.Find(Line(line)));

    [Fact]
    public void Covers_all_words_of_a_match()
    {
        var match = Assert.Single(SensitiveData.Find(Line("Konto DE89 3704 0044 0532 0130 00 bei")));
        Assert.Equal(new SKRectI(98, 18, 682, 52), match.Area);
    }
}
