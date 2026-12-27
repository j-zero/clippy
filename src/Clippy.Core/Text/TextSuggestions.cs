using System.Buffers.Text;
using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Clippy.Core.Text;

public sealed record TextSuggestion(string Name, string Result);

/// <summary>Recognises what a text is and offers the conversions that make sense for it.</summary>
public static partial class TextSuggestions
{
    /// <summary>Longer texts are not examined, because the menu is rebuilt with every change of the clipboard.</summary>
    public const int MaxLength = 200_000;

    public static IReadOnlyList<TextSuggestion> For(string? text, TimeZoneInfo? zone = null)
    {
        if (text == null || text.Length > MaxLength) return [];
        var s = text.Trim();
        if (s.Length == 0) return [];
        IEnumerable<(string Name, string? Result)> all =
        [
            ("JSON formatieren", Json(s, true)),
            ("JSON verkleinern", Json(s, false)),
            ("Tracking aus dem Link entfernen", WithoutTracking(s)),
            ("JWT-Inhalt anzeigen", JwtPayload(s)),
            ("Base64 dekodieren", FromBase64(s)),
            ("URL-Kodierung auflösen", PercentRegex().IsMatch(s) ? Uri.UnescapeDataString(s) : null),
            ("Zeitstempel als Datum", FromTimestamp(s, zone ?? TimeZoneInfo.Local)),
            ("Datum als Unix-Zeitstempel", ToTimestamp(s, zone ?? TimeZoneInfo.Local)),
        ];
        return [.. all.Where(e => e.Result is { Length: > 0 } r && r != s).Select(e => new TextSuggestion(e.Name, e.Result!))];
    }

    private static string? Json(string s, bool indented)
    {
        if (s[0] is not ('{' or '[')) return null;
        try
        {
            using var document = JsonDocument.Parse(s, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
            using var buffer = new MemoryStream();
            // Copied element by element: numbers keep their digits and duplicate names are not lost.
            using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = indented, NewLine = "\n", Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
                document.RootElement.WriteTo(writer);
            return Encoding.UTF8.GetString(buffer.ToArray());
        }
        catch (JsonException) { return null; }
    }

    private static string? WithoutTracking(string s)
    {
        if (s.Any(char.IsWhiteSpace) || !Uri.TryCreate(s, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https")) return null;
        var start = s.IndexOf('?');
        var end = s.IndexOf('#') is >= 0 and var hash ? hash : s.Length;
        if (start < 0 || start > end) return null;
        // Everything else stays exactly as it was, signed links must not break.
        var parts = s[(start + 1)..end].Split('&');
        var kept = parts.Where(p => !TrackingRegex().IsMatch(p.Split('=')[0])).ToList();
        if (kept.Count == parts.Length) return null;
        return s[..start] + (kept.Count > 0 ? "?" + string.Join('&', kept) : "") + s[end..];
    }

    private static string? JwtPayload(string s) =>
        s.StartsWith("eyJ") && s.Split('.') is { Length: 3 } parts && Base64Url.IsValid(parts[1])
            && Readable(Base64Url.DecodeFromChars(parts[1])) is ['{', ..] payload ? Json(payload, true) : null;

    private static string? FromBase64(string s)
    {
        if (s.Length < 8 || !Base64Regex().IsMatch(s)) return null;
        var data = new byte[s.Length];
        return Convert.TryFromBase64String(s, data, out var length) ? Readable(data[..length]) : null;
    }

    /// <summary>Null for binary data: many ordinary words are valid Base64, but do not result in readable text.</summary>
    private static string? Readable(byte[] data)
    {
        try
        {
            var text = new UTF8Encoding(false, true).GetString(data);
            return text.Any(c => char.IsControl(c) && c is not ('\n' or '\r' or '\t')) ? null : text;
        }
        catch (DecoderFallbackException) { return null; }
    }

    private static string? FromTimestamp(string s, TimeZoneInfo zone)
    {
        // Seconds or milliseconds from 2001 on; shorter numbers are more likely something else.
        if (s.Length is not (10 or 13) || !s.All(char.IsAsciiDigit) || s[0] == '0') return null;
        var ms = long.Parse(s, CultureInfo.InvariantCulture) * (s.Length == 10 ? 1000 : 1);
        if (ms > 4_102_444_800_000) return null; // 2100
        return TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeMilliseconds(ms), zone)
            .ToString(ms % 1000 == 0 ? "yyyy-MM-dd HH:mm:ss zzz" : "yyyy-MM-dd HH:mm:ss.fff zzz", CultureInfo.InvariantCulture);
    }

    private static string? ToTimestamp(string s, TimeZoneInfo zone)
    {
        if (!DateRegex().IsMatch(s) || !DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out var date)) return null;
        if (date.Kind == DateTimeKind.Unspecified)
        {
            if (zone.IsInvalidTime(date)) return null;
            date = TimeZoneInfo.ConvertTimeToUtc(date, zone);
        }
        return new DateTimeOffset(date).ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
    }

    [GeneratedRegex(@"%[0-9A-Fa-f]{2}")]
    private static partial Regex PercentRegex();

    [GeneratedRegex(@"^[A-Za-z0-9+/\s]+={0,2}$")]
    private static partial Regex Base64Regex();

    [GeneratedRegex(@"^\d{4}-\d\d-\d\d([T ]\d\d:\d\d(:\d\d(\.\d{1,7})?)?( ?(Z|[+-]\d\d:?\d\d))?)?$")]
    private static partial Regex DateRegex();

    [GeneratedRegex("^(utm_.+|fbclid|gclid|gbraid|wbraid|dclid|msclkid|yclid|twclid|igshid|igsh|mc_cid|mc_eid|_hsenc|_hsmi|mkt_tok|vero_id|oly_anon_id|oly_enc_id)$", RegexOptions.IgnoreCase)]
    private static partial Regex TrackingRegex();
}
