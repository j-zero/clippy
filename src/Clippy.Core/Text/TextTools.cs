using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Clippy.Core.Text;

public static partial class TextTools
{
    private const int Stroke = 0x336;

    public static string TitleCase(string s) => CultureInfo.CurrentCulture.TextInfo.ToTitleCase(s.ToLower());

    public static string SwapCase(string s) =>
        string.Concat(s.Select(c => char.IsUpper(c) ? char.ToLower(c) : char.ToUpper(c)));

    /// <summary>Reverses the order of words but keeps quoted sections intact ("b, a" for "a, b").</summary>
    public static string SwapWords(string s) => string.Concat(DelimiterRegex().Split(s.Trim()).Reverse());

    public static string Fraktur(string s) => MapLetters(s, 0x1D504, 0x1D51E, c => c switch
    {
        'C' => 0x212D, 'H' => 0x210C, 'I' => 0x2111, 'R' => 0x211C, 'Z' => 0x2128, _ => 0,
    });

    public static string Monospace(string s) => MapLetters(s, 0x1D670, 0x1D68A, _ => 0);
    public static string Bold(string s) => MapLetters(s, 0x1D5D4, 0x1D5EE, _ => 0);
    public static string Italic(string s) => MapLetters(s, 0x1D608, 0x1D622, _ => 0);

    /// <summary>Turns the letters of all these styles back into ordinary ones and removes strokes.</summary>
    public static string PlainLetters(string s) => string.Concat(s.EnumerateRunes().Where(r => r.Value != Stroke).Select(r =>
        r.Value is >= 0x1D400 and <= 0x1D7FF or 0x212D or 0x210C or 0x2111 or 0x211C or 0x2128 ? r.ToString().Normalize(NormalizationForm.FormKC) : r.ToString()));

    /// <summary>Combining marks attach to the character before them, so the stroke follows each character.</summary>
    public static string Strikethrough(string s)
    {
        var sb = new StringBuilder();
        foreach (var rune in s.EnumerateRunes())
        {
            sb.Append(rune);
            if (rune.Value is not ('\n' or '\r')) sb.Append((char)Stroke);
        }
        return sb.ToString();
    }

    public static string SpongeBob(string s, Random? random = null)
    {
        random ??= Random.Shared;
        return string.Concat(s.Select(c => random.Next(2) == 0 ? char.ToUpper(c) : char.ToLower(c)));
    }

    /// <summary>Styled letters count like ordinary ones; regular expressions do not recognise them as letters.</summary>
    public static int CountWords(string s) => WordRegex().Count(PlainLetters(s));

    public static int CountLines(string s) => s.Length == 0 ? 0 : s.AsSpan().Count('\n') + 1;

    public static string Describe(string s) =>
        $"{new StringInfo(s).LengthInTextElements} Zeichen, {Count(CountWords(s), "Wort", "Wörter")}, {Count(CountLines(s), "Zeile", "Zeilen")}";

    public static string Count(int n, string one, string many) => $"{n} {(n == 1 ? one : many)}";

    private static string MapLetters(string s, int upper, int lower, Func<char, int> exceptions)
    {
        var sb = new StringBuilder(s.Length * 2);
        foreach (var c in s)
        {
            if (!char.IsAsciiLetter(c)) { sb.Append(c); continue; }
            var special = exceptions(c);
            var code = special != 0 ? special : char.IsAsciiLetterUpper(c) ? upper + (c - 'A') : lower + (c - 'a');
            sb.Append(char.ConvertFromUtf32(code));
        }
        return sb.ToString();
    }

    [GeneratedRegex("""([\s,;]+)(?=(?:[^"]*"[^"]*")*(?![^"]*"))""")]
    private static partial Regex DelimiterRegex();

    [GeneratedRegex(@"[\p{L}\p{N}]+(?:['’\-][\p{L}\p{N}]+)*")]
    private static partial Regex WordRegex();
}
