using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Clippy.Core.Text;

public enum CollectorOrder { AsCollected, Ascending, Descending, Reversed }

public enum CollectorFormat { Lines, Comma, Semicolon, Space, Tab, Sql, Json, Markdown, Numbered, Custom }

/// <summary>Empty patterns and texts have no effect.</summary>
public sealed record CollectorOptions
{
    private static readonly SearchPattern Nothing = new("");

    public bool Trim { get; init; }
    public bool RemoveEmpty { get; init; }
    public SearchPattern Match { get; init; } = Nothing;
    public bool MatchNegate { get; init; }
    public SearchPattern Replace { get; init; } = Nothing;
    public string ReplaceWith { get; init; } = "";
    public bool Unique { get; init; }
    public bool UniqueIgnoreCase { get; init; }
    public CollectorOrder Order { get; init; }
    public string Prefix { get; init; } = "";
    public string Suffix { get; init; } = "";
    public CollectorFormat Format { get; init; }
    /// <summary>Used by the format "Custom"; may contain \n and \t.</summary>
    public string Delimiter { get; init; } = ", ";
}

/// <summary>The filter pipeline behind the "String Collector" window.</summary>
public static class StringCollection
{
    private static readonly JsonSerializerOptions Readable = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>Sorts "Bild 9" before "Bild 10".</summary>
    public static StringComparer NaturalOrder => StringComparer.Create(CultureInfo.CurrentCulture, CompareOptions.NumericOrdering);

    public static string[] SplitLines(string s) => s.ReplaceLineEndings("\n").Split('\n');

    public static IReadOnlyList<string> Process(IEnumerable<string> input, CollectorOptions o)
    {
        var items = input;
        if (o.Trim) items = items.Select(x => x.Trim());
        if (!o.Match.IsEmpty)
        {
            var regex = o.Match.ToRegex();
            items = items.Where(x => regex.IsMatch(x) != o.MatchNegate);
        }
        if (!o.Replace.IsEmpty)
        {
            var (regex, with) = (o.Replace.ToRegex(), o.Replace.Replacement(o.ReplaceWith));
            items = items.Select(x => regex.Replace(x, with));
        }
        if (o.RemoveEmpty) items = items.Where(x => !string.IsNullOrWhiteSpace(x));
        if (o.Unique)
            items = items.Distinct(o.UniqueIgnoreCase ? StringComparer.InvariantCultureIgnoreCase : StringComparer.Ordinal);
        items = o.Order switch
        {
            CollectorOrder.Ascending => items.Order(NaturalOrder),
            CollectorOrder.Descending => items.OrderDescending(NaturalOrder),
            CollectorOrder.Reversed => items.Reverse(),
            _ => items,
        };
        return items.Select(x => o.Prefix + x + o.Suffix).ToList();
    }

    public static string Join(IReadOnlyList<string> items, CollectorFormat format, string delimiter = "") => format switch
    {
        CollectorFormat.Comma => string.Join(", ", items),
        CollectorFormat.Semicolon => string.Join("; ", items),
        CollectorFormat.Space => string.Join(' ', items),
        CollectorFormat.Tab => string.Join('\t', items),
        CollectorFormat.Sql => "(" + string.Join(", ", items.Select(x => $"'{x.Replace("'", "''")}'")) + ")",
        CollectorFormat.Json => "[" + string.Join(", ", items.Select(x => JsonSerializer.Serialize(x, Readable))) + "]",
        CollectorFormat.Markdown => string.Join('\n', items.Select(x => "- " + Indented(x, 2))),
        CollectorFormat.Numbered => string.Join('\n', items.Select((x, i) => $"{i + 1}. " + Indented(x, $"{i + 1}. ".Length))),
        CollectorFormat.Custom => string.Join(delimiter.Replace(@"\n", "\n").Replace(@"\t", "\t"), items),
        _ => string.Join('\n', items),
    };

    /// <summary>Further lines of an entry belong to the same list item.</summary>
    private static string Indented(string s, int by) => string.Join("\n" + new string(' ', by), SplitLines(s));
}
