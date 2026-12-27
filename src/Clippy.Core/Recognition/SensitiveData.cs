using System.Net;
using System.Text.RegularExpressions;
using SkiaSharp;

namespace Clippy.Core.Recognition;

public enum SensitiveKind { Email, IpAddress, Iban, CardNumber, Secret, Phone }

public sealed record SensitiveMatch(SensitiveKind Kind, string Text, SKRectI Area);

/// <summary>
/// Finds text that usually should not be visible in a shared screenshot. Only makes suggestions:
/// recognition errors and unknown formats mean that it can never be complete. For the same reason an IBAN
/// with a wrong checksum still counts: most likely a digit was misread.
/// </summary>
public static partial class SensitiveData
{
    private static readonly (SensitiveKind Kind, Regex Pattern, Func<string, bool> IsValid)[] Rules =
    [
        (SensitiveKind.Email, EmailRegex(), _ => true),
        (SensitiveKind.Iban, IbanRegex(), _ => true),
        (SensitiveKind.CardNumber, CardRegex(), IsCardNumber),
        (SensitiveKind.Secret, LabeledSecretRegex(), _ => true),
        (SensitiveKind.Secret, KnownTokenRegex(), _ => true),
        (SensitiveKind.Secret, LongTokenRegex(), LooksRandom),
        (SensitiveKind.IpAddress, IpRegex(), s => IPAddress.TryParse(s, out _)),
        (SensitiveKind.Phone, PhoneRegex(), s => s.Count(char.IsAsciiDigit) is >= 8 and <= 15),
    ];

    public static IReadOnlyList<SensitiveMatch> Find(RecognizedText text) => text.Lines.SelectMany(Find).ToList();

    private static IEnumerable<SensitiveMatch> Find(RecognizedLine line)
    {
        var taken = new List<(int Start, int End)>();
        foreach (var (kind, pattern, isValid) in Rules)
            foreach (Match match in pattern.Matches(line.Text))
            {
                // With a label like "password:" only the value is sensitive.
                var hit = match.Groups["value"] is { Success: true } value ? value : (Group)match;
                int start = hit.Index, end = hit.Index + hit.Length;
                if (hit.Length == 0 || taken.Any(t => start < t.End && end > t.Start) || !isValid(hit.Value)) continue;
                taken.Add((start, end));
                yield return new SensitiveMatch(kind, hit.Value, Area(line, start, end));
            }
    }

    /// <summary>Whole words including a small margin. Estimating positions inside a word could leave characters visible.</summary>
    private static SKRectI Area(RecognizedLine line, int start, int end)
    {
        const int margin = 2;
        var area = line.Words.Where(w => w.Start < end && w.Start + w.Text.Length > start).Select(w => w.Area)
            .Aggregate((a, b) => new SKRectI(Math.Min(a.Left, b.Left), Math.Min(a.Top, b.Top), Math.Max(a.Right, b.Right), Math.Max(a.Bottom, b.Bottom)));
        return new SKRectI(area.Left - margin, area.Top - margin, area.Right + margin, area.Bottom + margin);
    }

    private static bool IsCardNumber(string s)
    {
        var digits = s.Where(char.IsAsciiDigit).Select(c => c - '0').Reverse().ToList();
        return digits.Count is >= 13 and <= 19
            && digits.Select((d, i) => i % 2 == 0 ? d : d * 2 > 9 ? d * 2 - 9 : d * 2).Sum() % 10 == 0;
    }

    private static bool LooksRandom(string s) => s.Any(char.IsAsciiDigit) && s.Any(char.IsAsciiLetter) && s.Distinct().Count() >= 10;

    [GeneratedRegex(@"[\w.+-]+@[\w-]+(\.[\w-]+)+")]
    private static partial Regex EmailRegex();
    [GeneratedRegex(@"\b[A-Z]{2}\d{2}(?: ?[A-Z0-9]{4}){2,7}(?: ?[A-Z0-9]{1,3})?\b")]
    private static partial Regex IbanRegex();
    [GeneratedRegex(@"\b\d(?:[ -]?\d){12,18}\b")]
    private static partial Regex CardRegex();
    [GeneratedRegex(@"\b(?:passwor[dt]|passwd|kennwort|pwd|pin|secret|token|api[ _-]?key|geheimnis)\b[""']?\s*[:=]\s*(?<value>\S+)", RegexOptions.IgnoreCase)]
    private static partial Regex LabeledSecretRegex();
    [GeneratedRegex(@"\b(?:gh[pousr]_|github_pat_|glpat-|sk-|xox[abpr]-|AKIA|eyJ)[\w.-]{12,}")]
    private static partial Regex KnownTokenRegex();
    [GeneratedRegex(@"(?<![\w/.-])[A-Za-z0-9_+=-]{24,}(?![\w/.-])")]
    private static partial Regex LongTokenRegex();
    [GeneratedRegex(@"(?<![\d.])\d{1,3}(?:\.\d{1,3}){3}(?![\d.])|(?<![\w:])(?:[0-9a-fA-F]{1,4}:){7}[0-9a-fA-F]{1,4}(?![\w:])|(?<![\w:])(?:[0-9a-fA-F]{1,4}:){1,6}(?::[0-9a-fA-F]{1,4}){1,6}(?![\w:])")]
    private static partial Regex IpRegex();
    [GeneratedRegex(@"(?<![\w.])(?:\+|00)\d{1,3}(?:[ /()-]{0,2}\d){6,13}(?!\w)|(?<![\w.])0\d{2,5}[ /-]{1,3}\d(?:[ -]?\d){4,9}(?!\w)")]
    private static partial Regex PhoneRegex();
}
