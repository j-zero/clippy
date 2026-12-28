using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Clippy.App.Platform;
using Clippy.Core.Config;
using Clippy.Core.Text;
using static Clippy.App.Windows.Controls;

namespace Clippy.App.Windows;

/// <summary>One collected text. An object of its own, because the same text can be collected more than once.</summary>
public sealed class CollectedText(string text) : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    public string Text
    {
        get;
        set { field = value; PropertyChanged?.Invoke(this, new(nameof(Label))); }
    } = text;

    /// <summary>In one line, so that every entry of the list has the same height.</summary>
    public string Label => Text.Length == 0 ? "(leer)" : (Text.Length > 300 ? Text[..300] + "…" : Text).ReplaceLineEndings(" ↵ ");
}

/// <summary>Collects every copied text and joins the pieces with filters, sorting and a delimiter.</summary>
public sealed class CollectorWindow : Window
{
    private const string SettingsKey = "Collector";
    private static readonly (CollectorFormat Value, string Name)[] Formats =
    [
        (CollectorFormat.Lines, "Eine Zeile je Eintrag"), (CollectorFormat.Comma, "Mit Komma getrennt"), (CollectorFormat.Semicolon, "Mit Semikolon getrennt"),
        (CollectorFormat.Space, "Mit Leerzeichen getrennt"), (CollectorFormat.Tab, "Mit Tabulator getrennt"), (CollectorFormat.Sql, "SQL-Liste ('a', 'b')"),
        (CollectorFormat.Json, "JSON-Liste [\"a\", \"b\"]"), (CollectorFormat.Markdown, "Aufzählung (- a)"), (CollectorFormat.Numbered, "Nummerierte Liste (1. a)"),
        (CollectorFormat.Custom, "Eigenes Trennzeichen"),
    ];
    private static readonly (CollectorOrder Value, string Name)[] Orders =
    [
        (CollectorOrder.AsCollected, "Wie gesammelt"), (CollectorOrder.Ascending, "A bis Z, 9 vor 10"),
        (CollectorOrder.Descending, "Z bis A, 10 vor 9"), (CollectorOrder.Reversed, "Neueste zuerst"),
    ];

    private readonly ISystemClipboard _clipboard;
    private readonly Settings _settings;
    private readonly AppPaths _paths;
    private readonly ObservableCollection<CollectedText> _items;
    private readonly Stack<List<(int Index, CollectedText Item)>> _removed = [];
    private readonly ListBox _list = new() { SelectionMode = SelectionMode.Multiple };
    private readonly TextBox _edit = new() { AcceptsReturn = true, MaxHeight = 110, Margin = new Thickness(0, 6, 0, 0), IsVisible = false };
    private readonly TextBox _result = new() { IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, FontFamily = new FontFamily("monospace") };
    private readonly TextBlock _collectedTitle = Title("Gesammelt"), _resultTitle = Title("Ergebnis"),
        _hint = new() { Text = "Kopiere etwas in einem beliebigen Programm, es landet hier.", Opacity = .6, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(20), IsHitTestVisible = false },
        _status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
    private readonly Button _undo;
    private readonly Dictionary<string, Control> _options = [];
    private bool _batch, _showing;

    public CollectorWindow(ClippyController controller, ISystemClipboard clipboard, ObservableCollection<CollectedText> items, AppPaths paths, Action<string> openInEditor)
    {
        (_clipboard, _settings, _items, _paths) = (clipboard, controller.Settings, items, paths);
        Icon = Icons.WindowIcon();
        (Width, Height, MinWidth, MinHeight) = (920, 660, 560, 380);
        _list.ItemsSource = items;
        _list.ItemTemplate = new FuncDataTemplate<CollectedText>((_, _) => new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis, [!TextBlock.TextProperty] = new Binding(nameof(CollectedText.Label)) });
        _list.Styles.Add(new Avalonia.Styling.Style(s => Avalonia.Styling.Selectors.OfType<ListBoxItem>(s)) { Setters = { new Avalonia.Styling.Setter(PaddingProperty, new Thickness(8, 4)) } });
        ToolTip.SetTip(_edit, "Ausgewählten Eintrag bearbeiten");
        _undo = Tool("undo", "Entferntes zurückholen (Strg+Z)", Undo);

        var collected = new DockPanel();
        var collectedBar = Header(_collectedTitle, Tool("paste", "Text aus der Zwischenablage hinzufügen (Strg+V)", () => Guard(PasteAsync)),
            Button("▲", () => MoveSelected(-1), "Nach oben (Alt+▲)"), Button("▼", () => MoveSelected(1), "Nach unten (Alt+▼)"),
            Button("Entfernen", RemoveSelected, "Ausgewählte Einträge entfernen (Entf)"), Button("Leeren", () => Remove(Enumerable.Range(0, _items.Count))), _undo);
        DockPanel.SetDock(collectedBar, Dock.Top);
        DockPanel.SetDock(_edit, Dock.Bottom);
        collected.Children.AddRange([collectedBar, _edit, new Panel { Children = { _list, _hint } }]);

        var copy = Button("Kopieren", () => Guard(CopyAsync));
        copy.Classes.Add("accent");
        var result = new DockPanel();
        var resultBar = Header(_resultTitle, Tool("text", "Im Texteditor weiterbearbeiten", () => openInEditor(Result)), Tool("save", "Als Datei speichern", () => Guard(SaveAsync)), copy);
        DockPanel.SetDock(resultBar, Dock.Top);
        result.Children.AddRange([resultBar, _result]);

        var lists = new Grid { RowDefinitions = new RowDefinitions("*,8,*"), Margin = new Thickness(10) };
        var splitter = new GridSplitter { ResizeDirection = GridResizeDirection.Rows, Background = Brushes.Transparent };
        Grid.SetRow(splitter, 1);
        Grid.SetRow(result, 2);
        lists.Children.AddRange([collected, splitter, result]);
        var options = new ScrollViewer { Content = OptionsPanel(), Width = 310 };
        DockPanel.SetDock(options, Dock.Right);
        var root = new DockPanel();
        root.Children.AddRange([options, lists]);
        Content = root;

        LoadOptions();
        items.CollectionChanged += OnItemsChanged;
        controller.TextCopied += OnCopied;
        Closed += (_, _) => { controller.TextCopied -= OnCopied; items.CollectionChanged -= OnItemsChanged; SaveOptions(); };
        _list.SelectionChanged += (_, _) => ShowSelected();
        _list.KeyDown += OnListKey;
        _edit.TextChanged += (_, _) => EditSelected();
        Refresh();

        void OnCopied(string text) => Dispatcher.UIThread.Post(() => { if (Checked("Collect")) Collect(text); });
        void OnItemsChanged(object? sender, EventArgs e) { if (!_batch) Refresh(); }
    }

    internal string Result => _result.Text ?? "";
    internal string Status => _status.Text ?? "";
    internal ListBox List => _list;
    internal TextBox Edit => _edit;
    internal T Option<T>(string key) where T : Control => (T)_options[key];

    // --- Options ---

    private StackPanel OptionsPanel()
    {
        return new StackPanel
        {
            Spacing = 4, Margin = new Thickness(4, 10, 14, 10),
            Children =
            {
                Title("Sammeln"),
                Check("Collect", "Neu Kopiertes hinzufügen", true), Check("Split", "In einzelne Zeilen aufteilen"),
                Title("Einträge auswählen"),
                Field("Match", "Nur Einträge mit …", Switch("MatchRegex", ".*", "Regulärer Ausdruck"), Switch("MatchCase", "Aa", "Groß- und Kleinschreibung beachten"), Switch("MatchNegate", "≠", "Nur Einträge ohne diesen Text")),
                Check("RemoveEmpty", "Leere weglassen"), Check("Unique", "Doppelte weglassen"), Check("UniqueIgnoreCase", "dabei Groß/klein egal"),
                Title("Einträge ändern"),
                Check("Trim", "Leerzeichen am Rand entfernen"),
                Field("Replace", "Suchen …", Switch("ReplaceRegex", ".*", "Regulärer Ausdruck, $1 steht für die erste Gruppe"), Switch("ReplaceCase", "Aa", "Groß- und Kleinschreibung beachten")),
                Field("ReplaceWith", "… und ersetzen durch"),
                Pair(Field("Prefix", "Davor"), Field("Suffix", "Danach")),
                Title("Ausgeben"),
                Choice("Order", Orders.Select(o => o.Name)), Choice("Format", Formats.Select(f => f.Name)),
                Field("Delimiter", @"Trennzeichen, z. B. \n oder \t"),
                _status,
            },
        };

        CheckBox Check(string key, string text, bool on = false)
        {
            var check = new CheckBox { Content = text, IsChecked = on, MinHeight = 0 };
            check.IsCheckedChanged += (_, _) => Refresh();
            _options[key] = check;
            return check;
        }

        ToggleButton Switch(string key, string text, string tip)
        {
            var toggle = Toggle(text, tip, Refresh);
            _options[key] = toggle;
            return toggle;
        }

        Control Field(string key, string placeholder, params Control[] switches)
        {
            var box = new TextBox { PlaceholderText = placeholder };
            box.TextChanged += (_, _) => Refresh();
            _options[key] = box;
            if (switches.Length == 0) return box;
            var row = new DockPanel { HorizontalSpacing = 3 };
            foreach (var s in Enumerable.Reverse(switches)) { DockPanel.SetDock(s, Dock.Right); row.Children.Add(s); }
            row.Children.Add(box);
            return row;
        }

        ComboBox Choice(string key, IEnumerable<string> names)
        {
            var box = new ComboBox { ItemsSource = names.ToList(), SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Stretch };
            box.SelectionChanged += (_, _) => Refresh();
            _options[key] = box;
            return box;
        }

        static Grid Pair(Control left, Control right)
        {
            Grid.SetColumn(right, 1);
            return new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), ColumnSpacing = 4, Children = { left, right } };
        }
    }

    private bool Checked(string key) => On((ToggleButton)_options[key]);
    private string Text(string key) => ((TextBox)_options[key]).Text ?? "";
    private int Index(string key) => Math.Max(0, ((ComboBox)_options[key]).SelectedIndex);

    /// <summary>The options are kept for the next time, except for the switch that turns collecting off.</summary>
    private Dictionary<string, object?> OptionValues => _options.Where(o => o.Key != "Collect").ToDictionary(o => o.Key, o => o.Value switch
    {
        ToggleButton toggle => On(toggle),
        ComboBox box when o.Key == "Order" => Orders[Index("Order")].Value.ToString(),
        ComboBox => Formats[Index("Format")].Value.ToString(),
        _ => (object?)Text(o.Key),
    });

    private void SaveOptions()
    {
        var (values, saved) = (OptionValues, _settings.GetMap(SettingsKey));
        if (values.Any(v => !Equals(v.Value, saved.GetValueOrDefault(v.Key)))) _settings.Set(SettingsKey, values);
    }

    private void LoadOptions()
    {
        _batch = true;
        foreach (var (key, value) in _settings.GetMap(SettingsKey))
            switch (_options.GetValueOrDefault(key), value)
            {
                case (ToggleButton toggle, bool on): toggle.IsChecked = on; break;
                case (TextBox box, string text): box.Text = text; break;
                case (ComboBox box, string name) when key == "Order": box.SelectedIndex = Math.Max(0, Array.FindIndex(Orders, o => o.Value.ToString() == name)); break;
                case (ComboBox box, string name): box.SelectedIndex = Math.Max(0, Array.FindIndex(Formats, f => f.Value.ToString() == name)); break;
            }
        _batch = false;
    }

    // --- Collecting ---

    internal void Collect(string text)
    {
        _batch = true;
        foreach (var piece in Checked("Split") ? StringCollection.SplitLines(text) : [text]) _items.Add(new(piece));
        _batch = false;
        Refresh();
        _list.ScrollIntoView(_items.Count - 1);
    }

    private void Refresh()
    {
        if (_batch) return;
        _hint.IsVisible = _items.Count == 0;
        _undo.IsEnabled = _removed.Count > 0;
        _options["UniqueIgnoreCase"].IsEnabled = Checked("Unique");
        _options["Delimiter"].IsVisible = Formats[Index("Format")].Value == CollectorFormat.Custom;
        base.Title = $"String Collector ({_items.Count}) - Clippy";
        _collectedTitle.Text = $"Gesammelt ({_items.Count})";
        try
        {
            var result = StringCollection.Process(_items.Select(i => i.Text), new CollectorOptions
            {
                Trim = Checked("Trim"), RemoveEmpty = Checked("RemoveEmpty"),
                Match = new(Text("Match"), Checked("MatchRegex"), Checked("MatchCase")), MatchNegate = Checked("MatchNegate"),
                Replace = new(Text("Replace"), Checked("ReplaceRegex"), Checked("ReplaceCase")), ReplaceWith = Text("ReplaceWith"),
                Unique = Checked("Unique"), UniqueIgnoreCase = Checked("UniqueIgnoreCase"), Order = Orders[Index("Order")].Value,
                Prefix = Text("Prefix"), Suffix = Text("Suffix"),
            });
            _result.Text = result.Count == 0 ? "" : StringCollection.Join(result, Formats[Index("Format")].Value, Text("Delimiter"));
            _resultTitle.Text = $"Ergebnis ({result.Count})";
            _status.Text = "";
        }
        catch (RegexMatchTimeoutException) { Fail("Der reguläre Ausdruck braucht zu lange."); }
        catch (RegexParseException e) { Fail($"Ungültiger regulärer Ausdruck (Fehler an Stelle {e.Offset})."); }

        void Fail(string message) => _status.Text = message + " Das Ergebnis ist noch das vorherige.";
    }

    // --- Entries ---

    private List<int> Selected => _list.Selection.SelectedIndexes.Order().ToList();

    private void OnListKey(object? sender, KeyEventArgs e)
    {
        Action? run = (e.KeyModifiers, e.Key) switch
        {
            (KeyModifiers.None, Key.Delete) => RemoveSelected,
            (KeyModifiers.Alt, Key.Up) => () => MoveSelected(-1),
            (KeyModifiers.Alt, Key.Down) => () => MoveSelected(1),
            (KeyModifiers.Control, Key.Z) => Undo,
            (KeyModifiers.Control, Key.V) => () => Guard(PasteAsync),
            _ => null,
        };
        if (run == null) return;
        e.Handled = true;
        run();
    }

    internal void RemoveSelected() => Remove(Selected);

    private void Remove(IEnumerable<int> indexes)
    {
        var removed = indexes.Select(i => (i, _items[i])).ToList();
        if (removed.Count == 0) return;
        _removed.Push(removed);
        _batch = true;
        if (removed.Count == _items.Count) _items.Clear();
        else foreach (var (i, _) in Enumerable.Reverse(removed)) _items.RemoveAt(i);
        _batch = false;
        Refresh();
    }

    /// <summary>Brings removed entries back to their place. What was collected since then stays.</summary>
    internal void Undo()
    {
        if (!_removed.TryPop(out var removed)) return;
        _batch = true;
        foreach (var (i, item) in removed) _items.Insert(Math.Min(i, _items.Count), item);
        _batch = false;
        Refresh();
    }

    internal void MoveSelected(int by)
    {
        var selected = Selected;
        if (selected.Count == 0 || selected[0] + by < 0 || selected[^1] + by >= _items.Count) return;
        _batch = true;
        foreach (var i in by > 0 ? Enumerable.Reverse(selected) : selected) _items.Move(i, i + by);
        _batch = false;
        _list.Selection.Clear();
        foreach (var i in selected) _list.Selection.Select(i + by);
        Refresh();
    }

    private void ShowSelected()
    {
        _showing = true;
        _edit.IsVisible = Selected.Count == 1;
        _edit.Text = Selected is [var i] && i < _items.Count ? _items[i].Text : "";
        _showing = false;
    }

    private void EditSelected()
    {
        if (_showing || Selected is not [var i] || _items[i].Text == _edit.Text) return;
        _items[i].Text = _edit.Text ?? "";
        Refresh();
    }

    // --- Result ---

    private async Task PasteAsync()
    {
        if ((await _clipboard.ReadAsync()).Text is { } text) Collect(text);
        else _status.Text = "In der Zwischenablage ist kein Text.";
    }

    internal async Task CopyAsync()
    {
        await _clipboard.SetTextAsync(Result);
        _status.Text = "Ergebnis kopiert.";
    }

    private async Task SaveAsync()
    {
        if (await this.PickTextFileAsync(_paths.DocumentsDir) is not { } path) return;
        TextFile.FromText(Result).Save(path);
        _status.Text = "Gespeichert: " + path;
    }

    private async void Guard(Func<Task> step)
    {
        try { await step(); }
        catch (Exception e) { Log.Write("String Collector: " + e); _status.Text = "Das hat nicht geklappt: " + e.Message; }
    }

    private static new TextBlock Title(string text) => new() { Text = text, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 6, 0, 2) };

    private static DockPanel Header(TextBlock title, params Control[] buttons)
    {
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        bar.Children.AddRange(buttons);
        DockPanel.SetDock(bar, Dock.Right);
        return new DockPanel { Margin = new Thickness(0, 0, 0, 4), Children = { bar, title } };
    }
}
