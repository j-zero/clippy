using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Clippy.App.Platform;
using Clippy.Core.Text;

namespace Clippy.App.Windows;

/// <summary>Collects every copied text and joins the pieces with filters, sorting and a delimiter.</summary>
public sealed class CollectorWindow : Window
{
    private readonly ObservableCollection<string> _items = [];
    private readonly ListBox _list;
    private readonly TextBox _result = new() { IsReadOnly = true, AcceptsReturn = true, FontFamily = new FontFamily("monospace") };
    private readonly TextBlock _status = new() { Margin = new Thickness(4), TextWrapping = TextWrapping.Wrap };
    private readonly CheckBox _enabled = Check("Sammeln", true), _split = Check("Kopiertes in Zeilen aufteilen"), _trim = Check("Trimmen"),
        _match = Check("Nur Treffer:"), _matchCase = Check("Groß/klein egal"), _negate = Check("umkehren"),
        _replace = Check("Ersetzen:"), _replaceCase = Check("Groß/klein egal"),
        _unique = Check("Doppelte entfernen"), _uniqueCase = Check("Groß/klein egal"), _sort = Check("Sortieren"), _descending = Check("absteigend"),
        _prefix = Check("Präfix:"), _suffix = Check("Suffix:"), _custom = Check("Trennzeichen statt Zeilenumbruch:");
    private readonly TextBox _matchText = Input(".*"), _replaceText = Input("(.*)"), _replaceWith = Input("$1"),
        _prefixText = Input("\""), _suffixText = Input("\""), _delimiter = Input(",");

    public CollectorWindow(ClippyController controller, ISystemClipboard clipboard)
    {
        Title = "String Collector - Clippy";
        Icon = Icons.WindowIcon();
        (Width, Height) = (860, 600);
        _list = new ListBox { ItemsSource = _items, SelectionMode = SelectionMode.Multiple };

        var options = new StackPanel
        {
            Width = 330, Margin = new Thickness(8), Spacing = 2,
            Children =
            {
                Row(_enabled, _split), Row(_trim),
                Row(_match, _matchText), Row(_matchCase, _negate),
                Row(_replace, _replaceText), Row(new TextBlock { Text = "durch:", VerticalAlignment = VerticalAlignment.Center }, _replaceWith, _replaceCase),
                Row(_unique, _uniqueCase), Row(_sort, _descending),
                Row(_prefix, _prefixText), Row(_suffix, _suffixText), Row(_custom, _delimiter),
                Row(Button("▲", () => MoveSelected(-1)), Button("▼", () => MoveSelected(1)), Button("Entfernen", RemoveSelected), Button("Alles leeren", _items.Clear)),
                Row(Button("Ergebnis kopieren", () => Log.Observe(clipboard.SetTextAsync(_result.Text ?? ""), "String Collector"))),
                _status,
            },
        };
        var lists = new Grid { RowDefinitions = new RowDefinitions("*,*"), Margin = new Thickness(8) };
        Grid.SetRow(_result, 1);
        lists.Children.AddRange([_list, _result]);
        var root = new DockPanel();
        var scroll = new ScrollViewer { Content = options };
        DockPanel.SetDock(scroll, Dock.Right);
        root.Children.AddRange([scroll, lists]);
        Content = root;

        foreach (var check in new[] { _trim, _match, _matchCase, _negate, _replace, _replaceCase, _unique, _uniqueCase, _sort, _descending, _prefix, _suffix, _custom })
            check.IsCheckedChanged += (_, _) => Refresh();
        foreach (var box in new[] { _matchText, _replaceText, _replaceWith, _prefixText, _suffixText, _delimiter })
            box.TextChanged += (_, _) => Refresh();
        _items.CollectionChanged += (_, _) => Refresh();
        controller.TextCopied += OnCopied;
        Closed += (_, _) => controller.TextCopied -= OnCopied;
        Refresh();

        void OnCopied(string text) => Dispatcher.UIThread.Post(() => Collect(text));
    }

    internal string Result => _result.Text ?? "";
    internal CheckBox Sort => _sort;
    internal CheckBox MatchOnly => _match;
    internal TextBox MatchText => _matchText;

    internal void Collect(string text)
    {
        if (_enabled.IsChecked != true) return;
        if (_split.IsChecked != true) _items.Add(text);
        else foreach (var line in StringCollection.SplitLines(text)) _items.Add(line);
    }

    private void Refresh()
    {
        var options = new CollectorOptions
        {
            Trim = On(_trim),
            Match = On(_match) ? _matchText.Text : null, MatchIgnoreCase = On(_matchCase), MatchNegate = On(_negate),
            ReplacePattern = On(_replace) ? _replaceText.Text : null, ReplaceWith = _replaceWith.Text ?? "", ReplaceIgnoreCase = On(_replaceCase),
            Unique = On(_unique), UniqueIgnoreCase = On(_uniqueCase), Sort = On(_sort), SortDescending = On(_descending),
            Prefix = On(_prefix) ? _prefixText.Text ?? "" : "", Suffix = On(_suffix) ? _suffixText.Text ?? "" : "",
        };
        try
        {
            var result = StringCollection.Process(_items, options);
            _result.Text = string.Join(On(_custom) ? _delimiter.Text : "\n", result);
            _status.Text = $"{_items.Count} gesammelt, {result.Count} im Ergebnis";
        }
        catch (Exception e) when (e is ArgumentException or System.Text.RegularExpressions.RegexMatchTimeoutException)
        {
            _status.Text = "Ungültiger regulärer Ausdruck: " + e.Message;
        }

        static bool On(CheckBox c) => c.IsChecked == true;
    }

    private List<int> SelectedIndexes => _list.Selection.SelectedIndexes.Order().ToList();

    private void RemoveSelected()
    {
        foreach (var i in Enumerable.Reverse(SelectedIndexes)) _items.RemoveAt(i);
    }

    private void MoveSelected(int by)
    {
        var selected = SelectedIndexes;
        if (selected.Count == 0 || selected[0] + by < 0 || selected[^1] + by >= _items.Count) return;
        foreach (var i in by > 0 ? Enumerable.Reverse(selected) : selected) _items.Move(i, i + by);
        _list.Selection.Clear();
        foreach (var i in selected) _list.Selection.Select(i + by);
    }

    private static CheckBox Check(string text, bool on = false) => new() { Content = text, IsChecked = on };
    private static TextBox Input(string text) => new() { Text = text, MinWidth = 90, VerticalAlignment = VerticalAlignment.Center };

    private static Button Button(string text, Action run)
    {
        var button = new Button { Content = text };
        button.Click += (_, _) => run();
        return button;
    }

    private static WrapPanel Row(params Control[] controls)
    {
        var row = new WrapPanel { ItemSpacing = 8 };
        row.Children.AddRange(controls);
        return row;
    }
}
