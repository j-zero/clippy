using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using AvaloniaEdit;
using AvaloniaEdit.Document;
using AvaloniaEdit.Rendering;
using Clippy.Core.Text;
using static Clippy.App.Windows.Controls;

namespace Clippy.App.Windows;

/// <summary>Finds and replaces text in an editor and marks all matches.</summary>
internal sealed class SearchBar : Border, IBackgroundRenderer
{
    private const int MaxMatches = 10_000;
    private static readonly IBrush Marker = new SolidColorBrush(Color.FromArgb(110, 255, 170, 0));

    private readonly TextEditor _editor;
    private readonly ToggleButton _regex, _case;
    private readonly TextBlock _count = new() { VerticalAlignment = VerticalAlignment.Center, MinWidth = 90 };
    private readonly WrapPanel _replaceRow;
    private List<Match> _matches = [];

    public SearchBar(TextEditor editor)
    {
        _editor = editor;
        IsVisible = false;
        Padding = new Thickness(8, 4);
        _regex = Toggle(".*", "Regulärer Ausdruck", Update);
        _case = Toggle("Aa", "Groß- und Kleinschreibung beachten", Update);
        _replaceRow = Row(Replacement, Button("Ersetzen", ReplaceCurrent), Button("Alle ersetzen", ReplaceAll));
        Child = new StackPanel
        {
            Spacing = 4,
            Children = { Row(Pattern, _regex, _case, Button("▲", () => Find(-1), "Vorheriger Treffer (Umschalt+F3)"), Button("▼", () => Find(1), "Nächster Treffer (F3)"), _count, Button("✕", Close, "Schließen (Esc)")), _replaceRow },
        };
        Pattern.TextChanged += (_, _) => Update();
        Pattern.KeyDown += (_, e) => OnEnter(e, () => Find(e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? -1 : 1));
        Replacement.KeyDown += (_, e) => OnEnter(e, ReplaceCurrent);
        editor.TextArea.TextView.BackgroundRenderers.Add(this);

        static WrapPanel Row(params Control[] controls)
        {
            var row = new WrapPanel { ItemSpacing = 4, LineSpacing = 4 };
            row.Children.AddRange(controls);
            return row;
        }

        static void OnEnter(KeyEventArgs e, Action run)
        {
            if (e.Key != Key.Enter || e.KeyModifiers.HasFlag(KeyModifiers.Control)) return;
            e.Handled = true;
            run();
        }
    }

    internal TextBox Pattern { get; } = new() { PlaceholderText = "Suchen", Width = 260 };
    internal TextBox Replacement { get; } = new() { PlaceholderText = "Ersetzen durch", Width = 260 };
    internal ToggleButton Regex => _regex;
    internal string Count => _count.Text ?? "";

    public void Open(bool replace)
    {
        IsVisible = true;
        _replaceRow.IsVisible = replace;
        if (_editor.SelectedText is { Length: > 0 and < 200 } text && !text.Contains('\n')) Pattern.Text = text;
        Update();
        Pattern.Focus();
        Pattern.SelectAll();
    }

    public void Close()
    {
        IsVisible = false;
        Update();
        _editor.TextArea.Focus();
    }

    /// <summary>Has to be called after the text changed.</summary>
    public void Update()
    {
        _matches = [];
        if (!IsVisible || Search.IsEmpty) _count.Text = "";
        else if (Try(() => _matches = [.. Search.ToRegex().Matches(_editor.Text).Where(m => m.Length > 0).Take(MaxMatches)]))
            ShowCount();
        _editor.TextArea.TextView.InvalidateLayer(KnownLayer.Selection);
    }

    public void Find(int direction)
    {
        if (_matches.Count == 0) return;
        var (start, end) = (_editor.SelectionStart, _editor.SelectionStart + _editor.SelectionLength);
        var match = direction > 0
            ? _matches.FirstOrDefault(m => m.Index >= end) ?? _matches[0]
            : _matches.LastOrDefault(m => m.Index + m.Length <= start) ?? _matches[^1];
        _editor.Select(match.Index, match.Length);
        _editor.ScrollToLine(_editor.Document.GetLineByOffset(match.Index).LineNumber);
        ShowCount();
    }

    /// <summary>Replaces the selected match and goes on to the next one.</summary>
    public void ReplaceCurrent()
    {
        if (Current is { } match)
        {
            var with = match.Result(Search.Replacement(Replacement.Text ?? ""));
            _editor.Document.Replace(match.Index, match.Length, with);
            _editor.Select(match.Index + with.Length, 0);
            Update();
        }
        Find(1);
    }

    public void ReplaceAll()
    {
        if (Search.IsEmpty) return;
        var (count, result) = (0, "");
        if (!Try(() =>
            {
                var regex = Search.ToRegex();
                count = regex.Count(_editor.Text);
                result = regex.Replace(_editor.Text, Search.Replacement(Replacement.Text ?? ""));
            })) return;
        if (count > 0) _editor.Document.Replace(0, _editor.Document.TextLength, result);
        Update();
        _count.Text = $"{count} ersetzt";
    }

    private SearchPattern Search => new(Pattern.Text ?? "", On(_regex), On(_case));
    private Match? Current => _matches.FirstOrDefault(m => m.Index == _editor.SelectionStart && m.Length == _editor.SelectionLength);

    private void ShowCount() => _count.Text = _matches.Count == 0 ? "Keine Treffer"
        : (Current is { } c ? $"{_matches.IndexOf(c) + 1} von " : "") + _matches.Count + (_matches.Count == MaxMatches ? "+" : "") + (Current == null ? " Treffer" : "");

    private bool Try(Action search)
    {
        try { search(); return true; }
        catch (RegexMatchTimeoutException) { _count.Text = "Suche dauert zu lange"; }
        catch (ArgumentException) { _count.Text = "Ungültiger Ausdruck"; }
        return false;
    }

    KnownLayer IBackgroundRenderer.Layer => KnownLayer.Selection;

    void IBackgroundRenderer.Draw(TextView view, DrawingContext context)
    {
        if (_matches.Count == 0 || !view.VisualLinesValid || view.VisualLines.Count == 0) return;
        var (from, to) = (view.VisualLines[0].FirstDocumentLine.Offset, view.VisualLines[^1].LastDocumentLine.EndOffset);
        // Between a change and the next update the matches may lie behind the end of the text.
        foreach (var match in _matches.Where(m => m.Index + m.Length >= from && m.Index <= to && m.Index + m.Length <= _editor.Document.TextLength))
            foreach (var area in BackgroundGeometryBuilder.GetRectsForSegment(view, new TextSegment { StartOffset = match.Index, Length = match.Length }))
                context.FillRectangle(Marker, area);
    }
}
