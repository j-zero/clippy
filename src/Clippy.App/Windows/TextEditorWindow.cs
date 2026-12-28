using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using AvaloniaEdit;
using Clippy.App.Platform;
using Clippy.Core.Config;
using Clippy.Core.Text;
using static Clippy.App.Windows.Controls;

namespace Clippy.App.Windows;

/// <summary>Plain text editor for the clipboard and text files. Functions work on the selection, or on everything if nothing is selected.</summary>
public sealed class TextEditorWindow : Window
{
    private readonly ISystemClipboard _clipboard;
    private readonly AppPaths _paths;
    private readonly TextBlock _status = new() { TextTrimming = TextTrimming.CharacterEllipsis }, _info = new();
    private TextFile _file = TextFile.FromText("");
    private string? _path;
    private bool _warned, _updatePending;

    public TextEditorWindow(ISystemClipboard clipboard, Settings settings, AppPaths paths, bool loadClipboard)
    {
        (_clipboard, _paths) = (clipboard, paths);
        Icon = Icons.WindowIcon();
        (Width, Height, MinWidth, MinHeight) = (900, 600, 360, 240);
        Editor = new TextEditor { FontFamily = new FontFamily("monospace"), FontSize = 14, Padding = new Thickness(4) };
        Editor.Options.AllowScrollBelowDocument = false;
        (Editor.Options.EnableHyperlinks, Editor.Options.EnableEmailHyperlinks) = (false, false);
        Search = new SearchBar(Editor);

        ToggleButton wrap = null!, numbers = null!;
        wrap = Toggle(Icons.Create("wrap"), "Lange Zeilen umbrechen", () => Apply("TextEditorWrap", wrap), settings.GetBool("TextEditorWrap", true));
        numbers = Toggle(Icons.Create("numbers"), "Zeilennummern", () => Apply("TextEditorLineNumbers", numbers), settings.GetBool("TextEditorLineNumbers", true));
        (Editor.WordWrap, Editor.ShowLineNumbers) = (On(wrap), On(numbers));

        var copy = Button("Kopieren", () => Guard(CopyAsync), "Alles in die Zwischenablage (Strg+Enter: und schließen)");
        copy.Classes.Add("accent");
        var toolbar = new WrapPanel
        {
            Margin = new Thickness(6), ItemSpacing = 4, LineSpacing = 4,
            Children =
            {
                copy,
                Tool("paste", "Text durch die Zwischenablage ersetzen", () => Guard(LoadClipboardAsync)),
                Tool("open", "Datei öffnen (Strg+O)", () => Guard(OpenAsync)),
                Tool("save", "Speichern (Strg+S)", () => Guard(SaveAsync)),
                Tool("undo", "Rückgängig (Strg+Z)", () => Editor.Undo()),
                Tool("redo", "Wiederholen (Strg+Y)", () => Editor.Redo()),
                Tool("zoom", "Suchen (Strg+F) und Ersetzen (Strg+H)", () => { if (Search.IsVisible) Search.Close(); else Search.Open(true); }),
                wrap, numbers,
                Menu("Schreibweise", () => Entries(TextGroup.Case)),
                Menu("Zeilen", () => Entries(TextGroup.Lines)),
                Menu("Umwandeln", () => [.. Suggestions(), .. Entries(TextGroup.Encoding)]),
                Menu("Unicode", () => Entries(TextGroup.Unicode)),
            },
        };
        var bottom = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 12, Margin = new Thickness(8, 4) };
        Grid.SetColumn(_info, 1);
        bottom.Children.AddRange([_status, _info]);
        var root = new DockPanel();
        DockPanel.SetDock(toolbar, Dock.Top);
        DockPanel.SetDock(Search, Dock.Top);
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.AddRange([toolbar, Search, bottom, Editor]);
        Content = root;

        Editor.TextChanged += (_, _) => { _warned = false; QueueUpdate(); };
        Editor.TextArea.Caret.PositionChanged += (_, _) => QueueUpdate();
        Editor.TextArea.SelectionChanged += (_, _) => QueueUpdate();
        AddHandler(KeyDownEvent, OnShortcut, RoutingStrategies.Tunnel);
        Opened += (_, _) => { if (loadClipboard) Guard(LoadClipboardAsync); Editor.TextArea.Focus(); };
        ShowPath(null);
        QueueUpdate();

        void Apply(string key, ToggleButton button)
        {
            if (button == wrap) Editor.WordWrap = On(button);
            else Editor.ShowLineNumbers = On(button);
            settings.Set(key, On(button));
        }
    }

    internal TextEditor Editor { get; }
    internal SearchBar Search { get; }
    internal string Status => _status.Text ?? "";
    internal string Info => _info.Text ?? "";

    /// <summary>Replaces the text. The previous one can be brought back with "undo".</summary>
    public void SetText(string text)
    {
        var file = TextFile.FromText(text);
        Editor.Document.Replace(0, Editor.Document.TextLength, file.Text);
        Editor.CaretOffset = 0;
        _file = file;
        ShowPath(null); // saving must not overwrite the file that was open before
    }

    internal void Transform(Func<string, string> function, bool wholeLines = false)
    {
        var (start, length) = Range(wholeLines);
        var changed = function(Editor.Document.GetText(start, length));
        Editor.Document.Replace(start, length, changed);
        Editor.Select(start, changed.Length);
        Editor.TextArea.Focus();
    }

    private (int Start, int Length) Range(bool wholeLines)
    {
        var (start, length, document) = (Editor.SelectionStart, Editor.SelectionLength, Editor.Document);
        if (length == 0) return (0, document.TextLength);
        if (!wholeLines) return (start, length);
        // A selection that ends at the start of a line does not include this line.
        var last = document.GetLineByOffset(start + length);
        if (last.Offset == start + length) last = last.PreviousLine;
        var first = document.GetLineByOffset(start);
        return (first.Offset, last.EndOffset - first.Offset);
    }

    private IEnumerable<MenuItem> Entries(TextGroup group) => TextFunctions.All.Where(f => f.Group == group)
        .Select(f => Item(f.Name.StartsWith("Unicode ") ? char.ToUpper(f.Name[8]) + f.Name[9..] : f.Name, () => Transform(f.Run, group == TextGroup.Lines)));

    /// <summary>What fits the text, for example "JSON formatieren".</summary>
    private IEnumerable<MenuItem> Suggestions()
    {
        var (start, length) = Range(false);
        return TextSuggestions.For(Editor.Document.GetText(start, length)).Select(s => Item(s.Name, () => Transform(_ => s.Result)));
    }

    private static MenuItem Item(string name, Action run)
    {
        var item = new MenuItem { Header = name.Replace("_", "__") };
        item.Click += (_, _) => run();
        return item;
    }

    private static DropDownButton Menu(string text, Func<IEnumerable<MenuItem>> items)
    {
        var flyout = new MenuFlyout();
        flyout.Opening += (_, _) => flyout.ItemsSource = items().ToList();
        return new DropDownButton { Content = text, Flyout = flyout, Focusable = false, VerticalAlignment = VerticalAlignment.Center };
    }

    // --- Clipboard and files ---

    internal async Task LoadClipboardAsync()
    {
        if ((await _clipboard.ReadAsync()).Text is not { } text) { _status.Text = "In der Zwischenablage ist kein Text."; return; }
        SetText(text);
        _status.Text = "Aus der Zwischenablage";
    }

    internal async Task CopyAsync()
    {
        await _clipboard.SetTextAsync(Current.WithNewLines);
        _file = Current;
        _status.Text = "In die Zwischenablage kopiert";
    }

    private async Task OpenAsync()
    {
        if (!MayDiscard()) return;
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions());
        if (files.Count > 0 && files[0].TryGetLocalPath() is { } path) OpenFile(path);
    }

    internal void OpenFile(string path)
    {
        var file = TextFile.Load(path);
        Editor.Document.Text = file.Text;
        Editor.Document.UndoStack.ClearAll(); // otherwise "undo" and saving would write the old text into this file
        _file = file;
        ShowPath(path);
        _status.Text = path;
    }

    private async Task SaveAsync()
    {
        if ((_path ?? await this.PickTextFileAsync(_paths.DocumentsDir)) is { } path) SaveFile(path);
    }

    internal void SaveFile(string path)
    {
        Current.Save(path);
        _file = Current;
        ShowPath(path);
        _status.Text = "Gespeichert: " + path;
    }

    private TextFile Current => _file with { Text = Editor.Text };

    private void ShowPath(string? path)
    {
        _path = path;
        Title = (path == null ? "Texteditor" : Path.GetFileName(path)) + " - Clippy";
    }

    /// <summary>The first attempt to discard a changed text only shows a warning.</summary>
    private bool MayDiscard()
    {
        if (_warned || Editor.Text.Length == 0 || Editor.Text == _file.Text) return true;
        _warned = true;
        _status.Text = "Der geänderte Text ist weder kopiert noch gespeichert. Noch einmal, um ihn zu verwerfen.";
        return false;
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        // Only the user's own click may be held up, not logging off.
        if (e.CloseReason == WindowCloseReason.WindowClosing && !MayDiscard()) e.Cancel = true;
    }

    // --- Keys and status ---

    private void OnShortcut(object? sender, KeyEventArgs e)
    {
        Action? run = (e.KeyModifiers, e.Key) switch
        {
            (KeyModifiers.Control, Key.F) => () => Search.Open(false),
            (KeyModifiers.Control, Key.H) => () => Search.Open(true),
            (KeyModifiers.None, Key.F3) => () => Search.Find(1),
            (KeyModifiers.Shift, Key.F3) => () => Search.Find(-1),
            (KeyModifiers.None, Key.Escape) when Search.IsVisible => Search.Close,
            (KeyModifiers.Control, Key.S) => () => Guard(SaveAsync),
            (KeyModifiers.Control, Key.O) => () => Guard(OpenAsync),
            (KeyModifiers.Control, Key.Enter) => () => Guard(async () => { await CopyAsync(); Close(); }),
            _ => null,
        };
        if (run == null) return;
        e.Handled = true;
        run();
    }

    /// <summary>Counting is done once after several changes, long texts would otherwise slow down typing.</summary>
    private void QueueUpdate()
    {
        if (_updatePending) return;
        _updatePending = true;
        Dispatcher.UIThread.Post(() =>
        {
            _updatePending = false;
            var caret = Editor.TextArea.Caret;
            var text = Editor.SelectionLength > 0 ? "Markiert: " + TextTools.Describe(Editor.SelectedText) : TextTools.Describe(Editor.Text);
            _info.Text = $"Zeile {caret.Line}, Spalte {caret.Column}   {text}";
        }, DispatcherPriority.Background);
    }

    private async void Guard(Func<Task> step)
    {
        try { await step(); }
        catch (Exception e) { Log.Write("Texteditor: " + e); _status.Text = "Das hat nicht geklappt: " + e.Message; }
    }
}
