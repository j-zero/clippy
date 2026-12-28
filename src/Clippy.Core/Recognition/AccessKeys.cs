using System.Text.RegularExpressions;

namespace Clippy.Core.Recognition;

/// <summary>
/// Recognises keys and tokens by formats that are unmistakable. Deliberately no guessing: a commit hash or a line of
/// code with the word "password" should not be missing from the history.
/// </summary>
public static partial class AccessKeys
{
    public static bool IsIn(string text) => PrivateKeyRegex().IsMatch(text) || LoginInUrlRegex().IsMatch(text)
        || JwtRegex().IsMatch(text) || TokenRegex().Matches(text).Any(m => m.Value.Any(char.IsAsciiDigit) && m.Value.Distinct().Count() >= 10);

    [GeneratedRegex("-----BEGIN [A-Z ]*PRIVATE KEY")]
    private static partial Regex PrivateKeyRegex();
    [GeneratedRegex(@"\b[a-z][a-z0-9+.-]{1,20}://[^\s/:@]{1,200}:[^\s/:@]{1,200}@[\w\[]", RegexOptions.IgnoreCase)]
    private static partial Regex LoginInUrlRegex();
    [GeneratedRegex(@"\beyJ[\w-]{8,}\.eyJ[\w-]{8,}\.[\w-]*")]
    private static partial Regex JwtRegex();
    [GeneratedRegex(@"\b(?:gh[pousr]_|github_pat_|glpat-|sk-|[sr]k_(?:live|test)_|xox[abeprs]-|AKIA|ASIA|AIza|npm_|hf_|dop_v1_)[\w-]{16,}")]
    private static partial Regex TokenRegex();
}
