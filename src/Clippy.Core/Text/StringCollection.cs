using System.Text.RegularExpressions;

namespace Clippy.Core.Text;

public sealed record CollectorOptions
{
    public bool Trim { get; init; }
    public string? Match { get; init; }
    public bool MatchIgnoreCase { get; init; }
    public bool MatchNegate { get; init; }
    public string? ReplacePattern { get; init; }
    public string ReplaceWith { get; init; } = "";
    public bool ReplaceIgnoreCase { get; init; }
    public bool Sort { get; init; }
    public bool SortDescending { get; init; }
    public bool Unique { get; init; }
    public bool UniqueIgnoreCase { get; init; }
    public string Prefix { get; init; } = "";
    public string Suffix { get; init; } = "";
}

/// <summary>The filter pipeline behind the "String Collector" window.</summary>
public static class StringCollection
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(1);

    public static string[] SplitLines(string s) => s.ReplaceLineEndings("\n").Split('\n');

    public static IReadOnlyList<string> Process(IEnumerable<string> input, CollectorOptions o)
    {
        var items = input;
        if (o.Trim) items = items.Select(x => x.Trim());
        if (o.Match is { } match)
        {
            var regex = new Regex(match, o.MatchIgnoreCase ? RegexOptions.IgnoreCase : RegexOptions.None, Timeout);
            items = items.Where(x => regex.IsMatch(x) != o.MatchNegate);
        }
        if (o.ReplacePattern is { } pattern)
        {
            var regex = new Regex(pattern, o.ReplaceIgnoreCase ? RegexOptions.IgnoreCase : RegexOptions.None, Timeout);
            items = items.Select(x => regex.Replace(x, o.ReplaceWith));
        }
        if (o.Sort)
            items = o.SortDescending
                ? items.OrderByDescending(x => x, StringComparer.CurrentCulture)
                : items.Order(StringComparer.CurrentCulture);
        if (o.Unique)
            items = items.Distinct(o.UniqueIgnoreCase ? StringComparer.InvariantCultureIgnoreCase : StringComparer.InvariantCulture);
        return items.Select(x => o.Prefix + x + o.Suffix).ToList();
    }
}
