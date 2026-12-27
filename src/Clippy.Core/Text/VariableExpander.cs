using System.Text;
using System.Text.RegularExpressions;

namespace Clippy.Core.Text;

/// <summary>Expands ${{DATA}}, ${{NOW;fmt}}, ${{NOW_ADD;span;fmt}} and ${{DTPICKER;fmt}}.</summary>
public sealed partial class VariableExpander(TimeProvider clock, Func<string, Task<string?>>? pickDateTime = null)
{
    /// <summary>
    /// Works in a single pass, so placeholders contained in the clipboard text itself are never evaluated.
    /// </summary>
    public async Task<string> ExpandAsync(string template, string? data)
    {
        var sb = new StringBuilder();
        var last = 0;
        foreach (Match m in Placeholder().Matches(template))
        {
            sb.Append(template, last, m.Index - last).Append(await Evaluate(m, data));
            last = m.Index + m.Length;
        }
        return sb.Append(template, last, template.Length - last).ToString();
    }

    private async Task<string> Evaluate(Match m, string? data)
    {
        var argument = m.Groups["arg"].Value;
        switch (m.Groups["name"].Value)
        {
            case "DATA": return data ?? "";
            case "NOW": return clock.GetLocalNow().DateTime.ToString(argument);
            case "NOW_ADD":
                var split = argument.IndexOf(';');
                if (split < 0) throw new FormatException("NOW_ADD braucht Zeitspanne und Format.");
                var span = TimeSpan.Parse(argument[..split], System.Globalization.CultureInfo.InvariantCulture);
                return clock.GetLocalNow().DateTime.Add(span).ToString(argument[(split + 1)..]);
            default:
                if (pickDateTime == null) return clock.GetLocalNow().DateTime.ToString(argument);
                return await pickDateTime(argument) ?? throw new OperationCanceledException();
        }
    }

    [GeneratedRegex(@"\$\{\{(?<name>DATA|NOW_ADD|NOW|DTPICKER)(?:;(?<arg>.*?))?\}\}", RegexOptions.Singleline)]
    private static partial Regex Placeholder();
}
