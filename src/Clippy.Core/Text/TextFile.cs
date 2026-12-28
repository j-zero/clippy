using System.Text;

namespace Clippy.Core.Text;

/// <summary>A text file that is written back with the encoding and line breaks it had.</summary>
public sealed record TextFile(string Text, Encoding Encoding, string NewLine)
{
    private const long MaxSize = 20 * 1024 * 1024;
    private static readonly UTF8Encoding Utf8 = new(false, true);

    /// <summary>For text that does not come from a file. Texts inside the program always use \n.</summary>
    public static TextFile FromText(string s) =>
        new(s.Replace("\r\n", "\n"), Utf8, s.Contains("\r\n") ? "\r\n" : s.Contains('\n') ? "\n" : Environment.NewLine);

    public static TextFile Load(string path)
    {
        if (new FileInfo(path).Length > MaxSize) throw new InvalidDataException("Die Datei ist größer als 20 MB.");
        var data = File.ReadAllBytes(path);
        var encoding = data switch
        {
            [0xEF, 0xBB, 0xBF, ..] => new UTF8Encoding(true, true),
            [0xFF, 0xFE, ..] => new UnicodeEncoding(false, true, true),
            [0xFE, 0xFF, ..] => new UnicodeEncoding(true, true, true),
            _ => (Encoding)Utf8,
        };
        string text;
        try { text = Decode(encoding); }
        catch (DecoderFallbackException) when (encoding == Utf8) { text = Decode(encoding = Encoding.Latin1); }
        catch (DecoderFallbackException) { throw new InvalidDataException("Das ist keine Textdatei."); }
        if (text.Contains('\0')) throw new InvalidDataException("Das ist keine Textdatei.");
        return FromText(text) with { Encoding = encoding };

        string Decode(Encoding e) => e.GetString(data.AsSpan(e.Preamble.Length));
    }

    public void Save(string path)
    {
        // Characters that the old encoding does not know must not turn into question marks.
        var encoding = Encoding.Equals(Encoding.Latin1) && Text.Any(c => c > 0xFF) ? Utf8 : Encoding;
        byte[] data = [.. encoding.Preamble, .. encoding.GetBytes(WithNewLines)];
        File.WriteAllBytes(path, data);
    }

    public string WithNewLines => Text.Replace("\r\n", "\n").Replace("\n", NewLine);
}
