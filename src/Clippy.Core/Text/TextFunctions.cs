using System.Net;
using System.Text;

namespace Clippy.Core.Text;

public enum TextGroup { Case, Lines, Encoding, Unicode }

public sealed record TextFunction(TextGroup Group, string Name, Func<string, string> Run);

/// <summary>All functions that change a text, for the menus and the text editor.</summary>
public static class TextFunctions
{
    public static IReadOnlyList<TextFunction> All { get; } =
    [
        new(TextGroup.Case, "Trimmen", s => s.Trim()),
        new(TextGroup.Case, "GROSSBUCHSTABEN", s => s.ToUpper()),
        new(TextGroup.Case, "kleinbuchstaben", s => s.ToLower()),
        new(TextGroup.Case, "Trimmen + GROSS", s => s.Trim().ToUpper()),
        new(TextGroup.Case, "Trimmen + klein", s => s.Trim().ToLower()),
        new(TextGroup.Case, "gROSS/kLEIN tauschen", TextTools.SwapCase),
        new(TextGroup.Case, "Jedes Wort Groß", TextTools.TitleCase),
        new(TextGroup.Case, "Wörter umdrehen", TextTools.SwapWords),
        new(TextGroup.Case, "SpONge bOb", s => TextTools.SpongeBob(s)),

        new(TextGroup.Unicode, "Unicode Fraktur", TextTools.Fraktur),
        new(TextGroup.Unicode, "Unicode Monospace", TextTools.Monospace),
        new(TextGroup.Unicode, "Unicode fett", TextTools.Bold),
        new(TextGroup.Unicode, "Unicode kursiv", TextTools.Italic),
        new(TextGroup.Unicode, "Unicode durchgestrichen", TextTools.Strikethrough),
        new(TextGroup.Unicode, "Unicode-Schrift zurück in normale", TextTools.PlainLetters),

        new(TextGroup.Lines, "Zeilen sortieren", s => Lines(s, l => l.Order(StringCollection.NaturalOrder))),
        new(TextGroup.Lines, "Zeilen absteigend sortieren", s => Lines(s, l => l.OrderDescending(StringCollection.NaturalOrder))),
        new(TextGroup.Lines, "Zeilen umdrehen", s => Lines(s, l => l.Reverse())),
        new(TextGroup.Lines, "Doppelte Zeilen entfernen", s => Lines(s, l => l.Distinct())),
        new(TextGroup.Lines, "Leere Zeilen entfernen", s => Lines(s, l => l.Where(x => !string.IsNullOrWhiteSpace(x)))),
        new(TextGroup.Lines, "Jede Zeile trimmen", s => Lines(s, l => l.Select(x => x.Trim()))),
        new(TextGroup.Lines, "Zeilen nummerieren", s => Lines(s, l => l.Select((x, i) => $"{i + 1}. {x}"))),
        new(TextGroup.Lines, "Zeilen zu einer verbinden", s => Lines(s, l => [string.Join(' ', l.Select(x => x.Trim()).Where(x => x.Length > 0))])),

        new(TextGroup.Encoding, "Als Base64 kodieren", s => Convert.ToBase64String(Encoding.UTF8.GetBytes(s))),
        new(TextGroup.Encoding, "Für URL kodieren", Uri.EscapeDataString),
        new(TextGroup.Encoding, "Für HTML kodieren", WebUtility.HtmlEncode),
        new(TextGroup.Encoding, "HTML-Kodierung auflösen", WebUtility.HtmlDecode),
    ];

    /// <summary>Keeps the kind of line break and a line break at the end.</summary>
    private static string Lines(string s, Func<IEnumerable<string>, IEnumerable<string>> change)
    {
        var newLine = s.Contains("\r\n") ? "\r\n" : "\n";
        var lines = StringCollection.SplitLines(s);
        var ends = lines.Length > 1 && lines[^1].Length == 0;
        return string.Join(newLine, change(ends ? lines[..^1] : lines)) + (ends ? newLine : "");
    }
}
