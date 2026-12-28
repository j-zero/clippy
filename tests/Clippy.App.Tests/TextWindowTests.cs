using System.Collections.ObjectModel;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Clippy.App.Windows;
using Clippy.Core.Config;
using Clippy.Core.Text;

namespace Clippy.App.Tests;

public sealed class TextWindowTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("clippy-text").FullName;
    private readonly ControllerTests.Clip _clip = new();
    private readonly Settings _settings;
    private AppPaths Paths => new(_dir, _dir, _dir);

    public TextWindowTests() => _settings = new Settings(Path.Combine(_dir, "Clippy.settings"));
    public void Dispose() => Directory.Delete(_dir, true);

    private TextEditorWindow Editor(string text)
    {
        var w = new TextEditorWindow(_clip, _settings, Paths, false);
        w.Show();
        w.SetText(text);
        Dispatcher.UIThread.RunJobs();
        return w;
    }

    private static Func<string, string> Function(string name) => TextFunctions.All.Single(f => f.Name == name).Run;

    [AvaloniaFact]
    public void Functions_change_only_the_selection_and_can_be_undone()
    {
        var w = Editor("eins zwei");
        w.Editor.Select(5, 4);
        w.Transform(TextTools.Monospace);
        Assert.Equal("eins " + TextTools.Monospace("zwei"), w.Editor.Text);
        Dispatcher.UIThread.RunJobs();
        Assert.Contains("Markiert: 4 Zeichen, 1 Wort,", w.Info);
        w.Editor.Undo();
        Assert.Equal("eins zwei", w.Editor.Text);

        w.SetText("c\nb\na\nx");
        w.Editor.Select(1, 3); // from the end of the first line to the start of the third
        w.Transform(Function("Zeilen sortieren"), true);
        Assert.Equal("b\nc\na\nx", w.Editor.Text);
        w.Editor.Select(0, 0);
        w.Transform(Function("Zeilen sortieren"), true);
        Assert.Equal("a\nb\nc\nx", w.Editor.Text);
        w.Editor.Undo();
        w.Editor.Undo();
        w.Editor.Undo();
        Assert.Equal("eins zwei", w.Editor.Text);
    }

    [AvaloniaFact]
    public void Search_finds_and_replaces()
    {
        var w = Editor("Haus haus\nMaus 1.5\n");
        w.KeyPressQwerty(PhysicalKey.H, RawInputModifiers.Control);
        w.Search.Pattern.Text = "haus";
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("2 Treffer", w.Search.Count);
        w.Editor.Select(0, 0);
        w.Search.Find(1);
        w.Search.Find(1);
        Assert.Equal((5, 4, "2 von 2"), (w.Editor.SelectionStart, w.Editor.SelectionLength, w.Search.Count));
        WindowTests.Shot(w, "texteditor");
        w.Search.Find(1); // starts again at the top
        Assert.Equal(0, w.Editor.SelectionStart);
        w.Search.Replacement.Text = "$1";
        w.Search.ReplaceCurrent();
        Assert.Equal("$1 haus\nMaus 1.5\n", w.Editor.Text);
        Assert.Equal(3, w.Editor.SelectionStart);

        w.Search.Regex.IsChecked = true;
        w.Search.Pattern.Text = @"^(\w+) ";
        w.Search.Replacement.Text = "$1: ";
        Dispatcher.UIThread.RunJobs();
        w.Search.ReplaceAll();
        Assert.Equal("$1 haus\nMaus: 1.5\n", w.Editor.Text);
        Assert.Equal("1 ersetzt", w.Search.Count);
        w.Search.Pattern.Text = "(";
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("Ungültiger Ausdruck", w.Search.Count);
        w.Search.ReplaceAll();
        w.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        Assert.False(w.Search.IsVisible);
        w.Editor.Undo();
        Assert.Equal("$1 haus\nMaus 1.5\n", w.Editor.Text);
    }

    [AvaloniaFact]
    public void Menus_offer_what_fits_the_text()
    {
        Avalonia.Application.Current!.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark;
        var w = Editor("""{"a":1}""");
        var button = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(w).OfType<DropDownButton>().Single(b => b.Content is "Umwandeln");
        var at = Avalonia.VisualExtensions.TranslatePoint(button, new(9, 9), w)!.Value;
        w.MouseDown(at, MouseButton.Left);
        w.MouseUp(at, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        var flyout = (MenuFlyout)button.Flyout!;
        Assert.True(flyout.IsOpen);
        var item = ((IEnumerable<MenuItem>)flyout.ItemsSource!).First();
        Assert.Equal("JSON formatieren", item.Header);
        WindowTests.Shot(w, "texteditor-dark");
        item.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
        Assert.Equal("{\n  \"a\": 1\n}", w.Editor.Text);
        flyout.Hide();
        w.KeyTextInput("neu"); // the text still has the focus and the result is selected
        Assert.Equal("neu", w.Editor.Text);
        Avalonia.Application.Current.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Default;
    }

    [AvaloniaFact]
    public async Task Changed_text_is_not_lost_by_accident()
    {
        await _clip.SetTextAsync("alt\r\nzwei");
        var w = new TextEditorWindow(_clip, _settings, Paths, true);
        w.Show();
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("alt\nzwei", w.Editor.Text);
        w.Editor.Document.Insert(0, "neu ");
        w.Close();
        Assert.True(w.IsVisible);
        Assert.Contains("weder kopiert noch gespeichert", w.Status);
        w.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.Control);
        Dispatcher.UIThread.RunJobs();
        Assert.False(w.IsVisible);
        Assert.Equal("neu alt\r\nzwei", (await _clip.ReadAsync()).Text);
    }

    [AvaloniaFact]
    public void Another_text_never_overwrites_the_opened_file()
    {
        var path = Path.Combine(_dir, "a.txt");
        File.WriteAllText(path, "Datei\r\n");
        var w = Editor("vorher");
        w.OpenFile(path);
        Assert.StartsWith("a.txt", w.Title);
        w.Editor.Undo();
        Assert.Equal("Datei\n", w.Editor.Text);
        w.Editor.Document.Insert(0, "Neue ");
        w.SaveFile(path);
        Assert.Equal("Neue Datei\r\n", File.ReadAllText(path));
        w.SetText("etwas anderes");
        Assert.StartsWith("Texteditor", w.Title);
        w.Close();
        Assert.False(w.IsVisible);
    }

    private CollectorWindow Collector(ObservableCollection<CollectedText> items, Action<string>? open = null)
    {
        var controller = new ClippyController(_clip, new ControllerTests.Desktop(), new ControllerTests.Ui(), _settings, Paths);
        var w = new CollectorWindow(controller, _clip, items, Paths, open ?? (_ => { }));
        w.Closed += (_, _) => controller.Dispose();
        w.Show();
        return w;
    }

    [AvaloniaFact]
    public async Task Collector_joins_and_keeps_entries_and_options()
    {
        ObservableCollection<CollectedText> items = [];
        var w = Collector(items);
        w.Collect("Bild 10");
        w.Collect("Bild 9");
        w.Collect("Bild 9");
        w.Option<ComboBox>("Order").SelectedIndex = 1;
        w.Option<ComboBox>("Format").SelectedIndex = 5;
        w.Option<CheckBox>("Unique").IsChecked = true;
        Assert.Equal("('Bild 9', 'Bild 10')", w.Result);
        w.Option<TextBox>("Match").Text = "(";
        w.Option<ToggleButton>("MatchRegex").IsChecked = true;
        Dispatcher.UIThread.RunJobs();
        Assert.Contains("Ungültiger regulärer Ausdruck", w.Status);
        Assert.Equal("('Bild 9', 'Bild 10')", w.Result);
        w.Option<TextBox>("Match").Text = "1";
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("('Bild 10')", w.Result);
        await w.CopyAsync();
        Assert.Equal("('Bild 10')", (await _clip.ReadAsync()).Text);
        w.List.SelectedIndex = 1;
        WindowTests.Shot(w, "collector");
        w.Close();

        var again = Collector(items);
        Assert.Equal("('Bild 10')", again.Result);
        again.Close();
    }

    [AvaloniaFact]
    public void Collector_entries_are_edited_moved_and_restored()
    {
        ObservableCollection<CollectedText> items = [];
        var w = Collector(items);
        w.Option<CheckBox>("Split").IsChecked = true;
        w.Collect("a\r\nb\na\nc");
        string All() => string.Concat(items.Select(i => i.Text));
        w.List.SelectedIndex = 2;
        w.MoveSelected(1);
        Assert.Equal("abca", All());
        Assert.Equal([3], w.List.Selection.SelectedIndexes);
        w.MoveSelected(1); // already at the bottom
        w.Edit.Text = "x";
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("abcx", All());
        Assert.Equal("a\nb\nc\nx", w.Result);
        w.List.Selection.Select(1);
        Assert.False(w.Edit.IsVisible);
        w.RemoveSelected();
        Assert.Equal("ac", All());
        Dispatcher.UIThread.RunJobs();
        w.Collect("neu");
        w.Undo();
        Assert.Equal("abcxneu", All());
        w.Undo(); // nothing left to restore
        Assert.Equal("a\nb\nc\nx\nneu", w.Result);
        w.Close();
    }
}
