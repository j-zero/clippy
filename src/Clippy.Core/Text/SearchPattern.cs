using System.Text.RegularExpressions;

namespace Clippy.Core.Text;

/// <summary>What the user wants to find: plain text or a regular expression.</summary>
public sealed record SearchPattern(string Text, bool IsRegex = false, bool MatchCase = false)
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(1);

    public bool IsEmpty => Text.Length == 0;

    /// <summary>^ and $ stand for the start and end of each line. Throws an ArgumentException if the expression is invalid.</summary>
    public Regex ToRegex() => new(IsRegex ? Text : Regex.Escape(Text),
        RegexOptions.Multiline | (MatchCase ? RegexOptions.None : RegexOptions.IgnoreCase | RegexOptions.CultureInvariant), Timeout);

    /// <summary>$1 refers to a group, but only if the pattern is a regular expression.</summary>
    public string Replacement(string text) => IsRegex ? text : text.Replace("$", "$$");
}
