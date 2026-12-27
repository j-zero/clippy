using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Clippy.App.Platform;
using Clippy.Core.Config;
using Clippy.Core.Editing;
using Clippy.Core.Guides;
using Clippy.Core.Imaging;
using SkiaSharp;

namespace Clippy.App.Windows;

/// <summary>Puts screenshots and comments together to a guide.</summary>
public sealed class GuideWindow : Window
{
    private sealed record Row(Control View, byte[] Png, TextBox Caption);

    private readonly ISystemClipboard _clipboard;
    private readonly AppPaths _paths;
    private readonly ObservableCollection<Row> _rows = [];
    private readonly StackPanel _panel = new() { Spacing = 12, Margin = new Thickness(12) };
    private readonly TextBox _title = new() { PlaceholderText = "Titel der Anleitung", FontSize = 18, Margin = new Thickness(12, 8) };
    private readonly TextBlock _status = new() { Margin = new Thickness(12, 6), TextWrapping = TextWrapping.Wrap };
    private bool _unsaved, _warned;

    public GuideWindow(ISystemClipboard clipboard, AppPaths paths)
    {
        (_clipboard, _paths) = (clipboard, paths);
        Title = "Anleitung - Clippy";
        Icon = Icons.WindowIcon();
        (Width, Height) = (820, 700);
        var bar = new WrapPanel
        {
            Margin = new Thickness(8, 8, 8, 0),
            Children =
            {
                Button("Bilder hinzufügen…", () => Guard(PickAsync)), Button("Aus Zwischenablage", () => Guard(PasteAsync)),
                Button("Als PDF speichern…", () => Guard(() => SaveAsAsync(".pdf"))), Button("Als HTML speichern…", () => Guard(() => SaveAsAsync(".html"))),
            },
        };
        var root = new DockPanel();
        DockPanel.SetDock(bar, Dock.Top);
        DockPanel.SetDock(_title, Dock.Top);
        DockPanel.SetDock(_status, Dock.Bottom);
        root.Children.AddRange([bar, _title, _status, new ScrollViewer { Content = _panel }]);
        Content = root;
        _title.TextChanged += (_, _) => Changed();
        _rows.CollectionChanged += (_, _) => { _panel.Children.Clear(); _panel.Children.AddRange(_rows.Select(r => r.View)); Changed(); };
        DragDrop.SetAllowDrop(this, true);
        DragDrop.AddDropHandler(this, (_, e) =>
        {
            foreach (var item in e.DataTransfer.TryGetFiles() ?? [])
                if (item.TryGetLocalPath() is { } path) AddFile(path);
        });
        ShowHint();
    }

    internal int Count => _rows.Count;
    internal string Status => _status.Text ?? "";

    public void AddFile(string path)
    {
        try
        {
            if (!SvgFile.IsSvg(path)) { using var image = ImageFile.Load(path); Add(image); return; }
            using var document = new EditorDocument();
            var svg = SvgFile.Load(path);
            document.Set(svg.Image, svg.Objects);
            Add(document.Current!);
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or FormatException or System.Xml.XmlException)
        {
            _status.Text = $"{Path.GetFileName(path)}: {e.Message}";
        }
    }

    internal void Add(SKBitmap image, string caption = "")
    {
        var png = ImageFile.Encode(image, ".png");
        using var stream = new MemoryStream(png);
        var text = new TextBox { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, PlaceholderText = "Beschreibung", MinHeight = 90, Text = caption };
        text.TextChanged += (_, _) => Changed();
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("240,*,Auto"), ColumnSpacing = 10 };
        var row = new Row(grid, png, text);
        var buttons = new StackPanel
        {
            Spacing = 2,
            Children = { Button("▲", () => Move(row, -1), "Nach oben"), Button("▼", () => Move(row, 1), "Nach unten"), Button("✕", () => _rows.Remove(row), "Entfernen") },
        };
        Grid.SetColumn(text, 1);
        Grid.SetColumn(buttons, 2);
        grid.Children.AddRange([new Image { Source = Bitmap.DecodeToWidth(stream, 480), MaxHeight = 180, VerticalAlignment = VerticalAlignment.Top }, text, buttons]);
        _rows.Add(row);
    }

    internal void Move(int index, int step) => Move(_rows[index], step);

    private void Move(Row row, int step)
    {
        var from = _rows.IndexOf(row);
        var to = from + step;
        if (to >= 0 && to < _rows.Count) _rows.Move(from, to);
    }

    internal Guide Guide => new((_title.Text ?? "").Trim(), [.. _rows.Select(r => new GuideStep(r.Png, (r.Caption.Text ?? "").Trim()))]);

    internal async Task SaveAsync(string path)
    {
        var guide = Guide;
        _status.Text = "Wird gespeichert…";
        await Task.Run(() =>
        {
            if (Path.GetExtension(path).Equals(".pdf", StringComparison.OrdinalIgnoreCase)) File.WriteAllBytes(path, guide.ToPdf());
            else File.WriteAllText(path, guide.ToHtml());
        });
        _unsaved = _warned = false;
        _status.Text = "Gespeichert: " + path;
    }

    private async Task SaveAsAsync(string extension)
    {
        if (_rows.Count == 0) { ShowHint(); return; }
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            SuggestedFileName = Path.GetFileName(AppPaths.NewFileName(_paths.DocumentsDir, extension, DateTime.Now)),
            DefaultExtension = extension[1..],
            FileTypeChoices = [new FilePickerFileType(extension[1..].ToUpperInvariant()) { Patterns = ["*" + extension] }],
        });
        if (file?.TryGetLocalPath() is not { } path) return;
        await SaveAsync(Path.HasExtension(path) ? path : path + extension);
    }

    private async Task PickAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            AllowMultiple = true,
            FileTypeFilter = [new FilePickerFileType("Bilder") { Patterns = [.. ImageFile.ReadableExtensions.Append(SvgFile.Extension).Select(e => "*" + e)] }],
        });
        foreach (var file in files)
            if (file.TryGetLocalPath() is { } path) AddFile(path);
    }

    private async Task PasteAsync()
    {
        using var image = await _clipboard.GetImageAsync();
        if (image == null) _status.Text = "In der Zwischenablage ist kein Bild.";
        else Add(image);
    }

    private void Changed()
    {
        _unsaved = _rows.Count > 0;
        _warned = false;
        ShowHint();
    }

    private void ShowHint() => _status.Text = _rows.Count switch
    {
        0 => "Bilder hinzufügen oder hierher ziehen.", 1 => "1 Schritt", var n => $"{n} Schritte",
    };

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        // Only the user's own click may be held up, not logging off.
        if (!_unsaved || _warned || e.CloseReason != WindowCloseReason.WindowClosing) return;
        (_warned, e.Cancel) = (true, true);
        _status.Text = "Die Anleitung ist noch nicht gespeichert. Noch einmal schließen, um sie zu verwerfen.";
    }

    private async void Guard(Func<Task> step)
    {
        try { await step(); }
        catch (Exception e) { Log.Write("Anleitung: " + e); _status.Text = "Das hat nicht geklappt: " + e.Message; }
    }

    private static Button Button(string text, Action click, string? tip = null)
    {
        var button = new Button { Content = text, Margin = new Thickness(2) };
        if (tip != null) ToolTip.SetTip(button, tip);
        button.Click += (_, _) => click();
        return button;
    }
}
