using System.Globalization;
using System.Text;

namespace Clippy.Core.Config;

/// <summary>
/// JSON reader for hand-written config files. Unlike System.Text.Json it accepts missing or
/// trailing commas and comments, because existing Clippy files rely on the old parser's tolerance.
/// </summary>
public static class LenientJson
{
    public static object? Parse(string text)
    {
        var reader = new Reader(text);
        var value = reader.ReadValue();
        reader.ExpectEnd();
        return value;
    }

    public static Dictionary<string, object?> ParseObject(string text) =>
        Parse(text) as Dictionary<string, object?> ?? throw new FormatException("Es wird ein JSON-Objekt erwartet.");

    public static string Serialize(object? value)
    {
        var sb = new StringBuilder();
        Write(sb, value, 0);
        return sb.ToString();
    }

    private static void Write(StringBuilder sb, object? value, int depth)
    {
        switch (value)
        {
            case null: sb.Append("null"); break;
            case bool b: sb.Append(b ? "true" : "false"); break;
            case string s: WriteString(sb, s); break;
            case IReadOnlyDictionary<string, object?> map:
                sb.Append('{');
                var firstEntry = true;
                foreach (var (key, item) in map)
                {
                    sb.Append(firstEntry ? "\n" : ",\n").Append('\t', depth + 1);
                    firstEntry = false;
                    WriteString(sb, key);
                    sb.Append(": ");
                    Write(sb, item, depth + 1);
                }
                if (!firstEntry) sb.Append('\n').Append('\t', depth);
                sb.Append('}');
                break;
            case System.Collections.IEnumerable list:
                sb.Append('[');
                var firstItem = true;
                foreach (var item in list)
                {
                    if (!firstItem) sb.Append(", ");
                    firstItem = false;
                    Write(sb, item, depth + 1);
                }
                sb.Append(']');
                break;
            case IConvertible number:
                sb.Append(number.ToDouble(CultureInfo.InvariantCulture).ToString("R", CultureInfo.InvariantCulture));
                break;
            default: throw new NotSupportedException($"{value.GetType()} kann nicht als JSON gespeichert werden.");
        }
    }

    private static void WriteString(StringBuilder sb, string s)
    {
        sb.Append('"');
        foreach (var c in s)
        {
            switch (c)
            {
                case '"': sb.Append("\\\""); break;
                case '\\': sb.Append("\\\\"); break;
                case '\n': sb.Append("\\n"); break;
                case '\r': sb.Append("\\r"); break;
                case '\t': sb.Append("\\t"); break;
                default:
                    if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4"));
                    else sb.Append(c);
                    break;
            }
        }
        sb.Append('"');
    }

    private sealed class Reader(string text)
    {
        private int _pos = text.StartsWith('\uFEFF') ? 1 : 0;

        public object? ReadValue()
        {
            SkipTrivia();
            if (_pos >= text.Length) throw Error("Unerwartetes Dateiende");
            var c = text[_pos];
            if (c == '{') return ReadObject();
            if (c == '[') return ReadArray();
            if (c == '"') return ReadString();
            if (c == '-' || char.IsAsciiDigit(c)) return ReadNumber();
            if (TryWord("true")) return true;
            if (TryWord("false")) return false;
            if (TryWord("null")) return null;
            throw Error($"Unerwartetes Zeichen '{c}'");
        }

        public void ExpectEnd()
        {
            SkipTrivia();
            if (_pos < text.Length) throw Error("Unerwarteter Inhalt nach dem Ende");
        }

        private Dictionary<string, object?> ReadObject()
        {
            var map = new Dictionary<string, object?>();
            _pos++;
            while (true)
            {
                SkipCommas();
                if (Peek() == '}') { _pos++; return map; }
                if (Peek() != '"') throw Error("Schlüssel in Anführungszeichen erwartet");
                var key = ReadString();
                SkipTrivia();
                if (Peek() != ':') throw Error($"':' nach \"{key}\" erwartet");
                _pos++;
                map[key] = ReadValue();
            }
        }

        private List<object?> ReadArray()
        {
            var list = new List<object?>();
            _pos++;
            while (true)
            {
                SkipCommas();
                if (Peek() == ']') { _pos++; return list; }
                list.Add(ReadValue());
            }
        }

        private string ReadString()
        {
            var sb = new StringBuilder();
            _pos++;
            while (true)
            {
                if (_pos >= text.Length) throw Error("Zeichenkette nicht geschlossen");
                var c = text[_pos++];
                if (c == '"') return sb.ToString();
                if (c != '\\') { sb.Append(c); continue; }
                if (_pos >= text.Length) throw Error("Zeichenkette nicht geschlossen");
                c = text[_pos++];
                switch (c)
                {
                    case 'b': sb.Append('\b'); break;
                    case 'f': sb.Append('\f'); break;
                    case 'n': sb.Append('\n'); break;
                    case 'r': sb.Append('\r'); break;
                    case 't': sb.Append('\t'); break;
                    case '"' or '\\' or '/': sb.Append(c); break;
                    case 'u':
                        if (_pos + 4 > text.Length ||
                            !ushort.TryParse(text.AsSpan(_pos, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var code))
                            throw Error("Ungültige \\u-Sequenz");
                        sb.Append((char)code);
                        _pos += 4;
                        break;
                    default: throw Error($"Ungültige Escape-Sequenz '\\{c}'");
                }
            }
        }

        private double ReadNumber()
        {
            var start = _pos;
            while (_pos < text.Length && (char.IsAsciiDigit(text[_pos]) || "+-.eE".Contains(text[_pos]))) _pos++;
            return double.TryParse(text.AsSpan(start, _pos - start), NumberStyles.Float, CultureInfo.InvariantCulture, out var d)
                ? d : throw Error("Ungültige Zahl");
        }

        private bool TryWord(string word)
        {
            if (string.CompareOrdinal(text, _pos, word, 0, word.Length) != 0) return false;
            _pos += word.Length;
            return true;
        }

        private char Peek() => _pos < text.Length ? text[_pos] : throw Error("Unerwartetes Dateiende");

        private void SkipCommas()
        {
            SkipTrivia();
            while (_pos < text.Length && text[_pos] == ',') { _pos++; SkipTrivia(); }
        }

        private void SkipTrivia()
        {
            while (_pos < text.Length)
            {
                if (char.IsWhiteSpace(text[_pos])) _pos++;
                else if (string.CompareOrdinal(text, _pos, "//", 0, 2) == 0)
                    while (_pos < text.Length && text[_pos] != '\n') _pos++;
                else if (string.CompareOrdinal(text, _pos, "/*", 0, 2) == 0)
                {
                    var end = text.IndexOf("*/", _pos + 2, StringComparison.Ordinal);
                    _pos = end < 0 ? text.Length : end + 2;
                }
                else return;
            }
        }

        private FormatException Error(string message)
        {
            var upTo = text.AsSpan(0, Math.Min(_pos, text.Length));
            return new FormatException($"{message} (Zeile {upTo.Count('\n') + 1})");
        }
    }
}
