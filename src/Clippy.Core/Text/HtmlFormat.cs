using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace Clippy.Core.Text;

/// <summary>
/// The Windows clipboard format "HTML Format": a header with UTF-8 byte offsets followed by the document. Taken from ConsoleUtils/kb.
/// https://learn.microsoft.com/windows/win32/dataxchg/html-clipboard-format
/// </summary>
public static partial class HtmlFormat
{
    private const string Header = "Version:0.9\r\nStartHTML:{0:D10}\r\nEndHTML:{1:D10}\r\nStartFragment:{2:D10}\r\nEndFragment:{3:D10}\r\n";
    private const string Pre = "<html>\r\n<body>\r\n<!--StartFragment-->", Post = "<!--EndFragment-->\r\n</body>\r\n</html>";

    /// <summary>Wraps a fragment or a complete document into the clipboard format.</summary>
    public static string Build(string html)
    {
        var body = BodyRegex().Match(html);
        var fragment = body.Success ? body.Groups["b"].Value : html;
        var startHtml = string.Format(Header, 0, 0, 0, 0).Length; // all numbers have a fixed width
        var startFragment = startHtml + Encoding.UTF8.GetByteCount(Pre);
        var endFragment = startFragment + Encoding.UTF8.GetByteCount(fragment);
        var endHtml = endFragment + Encoding.UTF8.GetByteCount(Post);
        return string.Format(Header, startHtml, endHtml, startFragment, endFragment) + Pre + fragment + Post;
    }

    /// <summary>Simple conversion for programs that only accept plain text.</summary>
    public static string ToPlainText(string html)
    {
        var s = Regex.Replace(html, @"<(script|style)\b.*?</\1\s*>", "", RegexOptions.Singleline | RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"<br\s*/?>|</(p|div|li|tr|h[1-6]|table|ul|ol)\s*>", "\n", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"</t[dh]\s*>", "\t", RegexOptions.IgnoreCase);
        s = WebUtility.HtmlDecode(Regex.Replace(s, "<[^>]+>", ""));
        return Regex.Replace(Regex.Replace(s, @"[ \t]+\n", "\n"), @"\n{3,}", "\n\n").Trim();
    }

    [GeneratedRegex(@"<body[^>]*>(?<b>.*)</body>", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex BodyRegex();
}
