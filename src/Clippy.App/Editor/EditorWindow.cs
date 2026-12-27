using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using Clippy.App.Platform;
using Clippy.Core.Config;
using Clippy.Core.Editing;
using Clippy.Core.Imaging;
using SkiaSharp;
using MediaColor = Avalonia.Media.Color;

namespace Clippy.App.Editor;

public sealed class EditorWindow : Window
{
    private readonly ISystemClipboard _clipboard;
    private readonly ITextRecognizer _recognizer;
    private readonly RedactPanel _redactPanel = new() { IsVisible = false };
    private readonly Settings _settings;
    private readonly AppPaths _paths;
    private readonly EditorOptions _options = new();
    private readonly Dictionary<Tool, ToggleButton> _toolButtons = [];
    private readonly Dictionary<string, Border> _colorStrips = [];
    private readonly WrapPanel _toolbar = new() { Margin = new Thickness(4, 2) };
    private readonly TextBlock _status = new() { Margin = new Thickness(8, 3) };
    private readonly ColorPicker _color = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly TextPanel _textPanel;
    private Tool _previousTool = Tool.Shape;
    private bool _updatingColor;
    private bool _autoCopy;
    private Side? _appendSide;
    private ResizeMode _resizeMode = ResizeMode.Bicubic;
    private string? _file;

    internal EditorDocument Document { get; } = new();
    internal EditorCanvas Canvas { get; }
    internal EditorOptions Options => _options;
    internal TextPanel TextPanel => _textPanel;

    public EditorWindow(ISystemClipboard clipboard, Settings settings, AppPaths paths, ITextRecognizer recognizer)
    {
        _clipboard = clipboard;
        _recognizer = recognizer;
        _settings = settings;
        _paths = paths;
        Width = 1100;
        Height = 720;
        MinWidth = 480;
        MinHeight = 320;
        Icon = Icons.WindowIcon();
        Canvas = new EditorCanvas(Document, _options);
        LoadSettings();
        _textPanel = new TextPanel(_options) { IsVisible = false };
        BuildToolbar();

        var root = new DockPanel();
        DockPanel.SetDock(_toolbar, Dock.Top);
        DockPanel.SetDock(_status, Dock.Bottom);
        DockPanel.SetDock(_textPanel, Dock.Right);
        DockPanel.SetDock(_redactPanel, Dock.Right);
        root.Children.AddRange([_toolbar, _status, _textPanel, _redactPanel, Canvas]);
        Content = root;

        Canvas.StatusChanged += UpdateStatus;
        Canvas.Committed += AutoCopy;
        Canvas.Browse += BrowseFolder;
        Canvas.ColorPicked += c =>
        {
            if (EditorOptions.ColorKey(_previousTool) is { } key) SetColor(key, c.WithAlpha(_options.Colors[key].Alpha));
        };
        Canvas.PointerReleased += (_, e) =>
        {
            if (Canvas.Tool == Tool.Pipette && e.InitialPressMouseButton == MouseButton.Left) SelectTool(_previousTool);
        };
        _textPanel.Changed += Canvas.InvalidateVisual;
        _textPanel.Accepted += () => { Canvas.CommitPlacement(); SelectTool(_previousTool); };
        Canvas.EditRequested += EditText;
        Canvas.SelectionChanged += ShowSelectedColor;
        _textPanel.Cancelled += () => SelectTool(_previousTool);
        _redactPanel.SelectionChanged += () => Canvas.Suggestions = _redactPanel.Selected;
        _redactPanel.Accepted += RedactSuggestions;
        _redactPanel.Cancelled += CloseSuggestions;
        Document.Changed += CloseSuggestions; // the positions belong to the previous image
        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DropEvent, OnDrop);
        SelectTool(Tool.Shape);
        UpdateTitle();
    }

    public void LoadSettings()
    {
        _options.CutLines = _settings.GetBool("DrawCutLines", true);
        _options.Scissors = _settings.GetBool("DrawScissors", true);
        _options.PixelSize = _settings.GetInt("PixelateSize", 8);
        _options.BlurRadius = _settings.GetInt("BlurRadius", 6);
        _autoCopy = _settings.GetBool("AutoCopyToClipboard");
        Canvas.ShowMagnifier = _settings.GetBool("ShowMagnifier", true);
        Canvas.MagnifierPixels = Math.Clamp(_settings.GetInt("MagnifierSize", 32), 4, 128);
        Canvas.MagnifierZoom = Math.Clamp(_settings.GetInt("MagnifierPixelSize", 4), 1, 32);
        try { _options.LoadColors(_paths.ConfigFile("Clippy.colors")); }
        catch (Exception e) when (e is FormatException or IOException) { _ = ShowError("Clippy.colors ist ungültig: " + e.Message); }
        _options.TextStyle = _options.TextStyle with { Color = _options.Colors["Text"], OutlineColor = _options.Colors["TextOutline"] };
    }

    /// <summary>Shows an image, or attaches it to the current one if that mode is active.</summary>
    public void ShowImage(SKBitmap image, string? file = null)
    {
        if (_appendSide is { } side && Document.Current is { } current)
        {
            using (image) Document.Set(ImageOps.Append(current, image, side, _options.Colors["AddImage"]));
            AutoCopy();
        }
        else
        {
            Document.Set(image);
            _file = file;
        }
        UpdateTitle();
    }

    private void ShowEditable(SvgFile.Content content, string path)
    {
        Document.Set(content.Image, content.Objects);
        _file = path;
        UpdateTitle();
        if (content.ChangedElsewhere)
            _ = ShowError("Formen in dieser Datei wurden mit einem anderen Programm geändert. Clippy zeigt den Stand vor dieser Änderung. Beim Speichern in derselben Datei gehen die Änderungen des anderen Programms verloren.");
    }

    public bool OpenFile(string path)
    {
        try
        {
            if (SvgFile.IsSvg(path)) ShowEditable(SvgFile.Load(path), path);
            else ShowImage(ImageFile.Load(path), path);
            return true;
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            _ = ShowError($"„{Path.GetFileName(path)}“ konnte nicht geöffnet werden: {e.Message}");
            return false;
        }
    }

    public void SelectTool(Tool tool)
    {
        if (tool is not (Tool.Pipette or Tool.Text or Tool.Bubble or Tool.View)) _previousTool = tool;
        Canvas.Tool = tool;
        foreach (var (key, button) in _toolButtons) button.IsChecked = key == tool;
        _toolbar.IsVisible = _status.IsVisible = tool != Tool.View;
        _textPanel.IsVisible = EditorCanvas.NeedsPanel(tool);
        if (_textPanel.IsVisible) _textPanel.FocusText();
        var colorKey = EditorOptions.ColorKey(tool == Tool.Pipette ? _previousTool : tool);
        _color.IsEnabled = colorKey != null;
        if (colorKey != null) ShowColor(_options.Colors[colorKey]);
    }

    private void EditText(TextualObject text)
    {
        if (Canvas.SelectedIndex is not { } index) return;
        _options.TextContent = text.Content;
        _options.TextStyle = text.Style;
        if (text is BubbleObject bubble) _options.Colors["Bubble"] = bubble.Fill;
        else _options.Colors["Text"] = text.Style.Color;
        _textPanel.Reload();
        SelectTool(text is BubbleObject ? Tool.Bubble : Tool.Text);
        Canvas.BeginEdit(index);
    }

    private void ShowSelectedColor()
    {
        if (Canvas.Tool != Tool.Select) return;
        _color.IsEnabled = Canvas.SelectedObject?.MainColor != null;
        if (Canvas.SelectedObject?.MainColor is { } color) ShowColor(color);
    }

    private void SetLineWidth(int width)
    {
        _options.LineWidth = width;
        Canvas.ChangeSelected(o => o.WithLineWidth(width), "width");
    }

    private void Nudge(float x, float y) => Canvas.ChangeSelected(o => o.MovedBy(new SKPoint(x, y)), "nudge");

    private void BuildToolbar()
    {
        Add(MenuButton("open", "Bild öffnen",
            Item("Datei öffnen…", () => _ = OpenDialog()),
            Item("Bild aus Zwischenablage öffnen", () => _ = Paste()),
            Item("Bild leeren", () => ShowImage(ImageOps.New(800, 600)))));
        Add(MenuButton("append", "Neue Bilder überschreiben oder anfügen",
            Radio("append", "Überschreiben", true, () => _appendSide = null),
            Radio("append", "Unten anfügen", false, () => _appendSide = Side.Bottom),
            Radio("append", "Rechts anfügen", false, () => _appendSide = Side.Right),
            Radio("append", "Links anfügen", false, () => _appendSide = Side.Left),
            Radio("append", "Oben anfügen", false, () => _appendSide = Side.Top)));
        Add(MenuButton("save", "Speichern",
            Item("PNG speichern", () => SaveNew(".png")), Item("JPEG speichern", () => SaveNew(".jpg")),
            Item("BMP speichern", () => SaveNew(".bmp")), Item("TIFF speichern", () => SaveNew(".tiff")),
            Item("Bearbeitbar speichern (SVG, enthält das Bild unter den Formen)", () => SaveNew(SvgFile.Extension)),
            Item("Speichern unter…", () => _ = SaveAs()), Item("In derselben Datei speichern", SaveInPlace)));
        Add(MenuButton("copy", "Kopieren",
            Item("In die Zwischenablage kopieren", () => _ = Copy()),
            Check("Nach dem Bearbeiten automatisch kopieren", _autoCopy, v => { _autoCopy = v; _settings.Set("AutoCopyToClipboard", v); })));
        Add(ActionButton("undo", "Rückgängig (Strg+Z)", () => Document.Undo()));
        Add(ActionButton("redo", "Wiederholen (Strg+Y)", () => Document.Redo()));
        Add(MenuButton("zoom", "Ansicht",
            Item("Automatisch", () => Canvas.FitToWindow()), Item("Anpassen", () => Canvas.FitToWindow(enlarge: true)),
            Item("Original (100 %)", () => Canvas.SetZoom(1)), Item("200 %", () => Canvas.SetZoom(2)),
            Check("Lupe", Canvas.ShowMagnifier, v => { Canvas.ShowMagnifier = v; _settings.Set("ShowMagnifier", v); }),
            Check("Immer im Vordergrund", false, v => Topmost = v)));
        Add(MenuButton("rotate", "Drehen und Spiegeln",
            Item("Horizontal spiegeln", () => Apply(b => ImageOps.Apply(b, Transform.FlipHorizontal))),
            Item("Vertikal spiegeln", () => Apply(b => ImageOps.Apply(b, Transform.FlipVertical))),
            Item("90° drehen", () => Apply(b => ImageOps.Apply(b, Transform.Rotate90))),
            Item("270° drehen", () => Apply(b => ImageOps.Apply(b, Transform.Rotate270)))));
        Add(MenuButton("frame", "Rahmeneffekte",
            Item("Schatten", () => Apply(b => FrameEffects.Shadow(b))),
            Item("Ecken leicht abrunden", () => Apply(b => FrameEffects.RoundCorners(b, 8))),
            Item("Ecken stark abrunden", () => Apply(b => FrameEffects.RoundCorners(b, 20))),
            Item("Abrisskante unten", () => Apply(b => FrameEffects.TearEdge(b, Side.Bottom))),
            Item("Abrisskante oben", () => Apply(b => FrameEffects.TearEdge(b, Side.Top))),
            Item("Abrisskante links", () => Apply(b => FrameEffects.TearEdge(b, Side.Left))),
            Item("Abrisskante rechts", () => Apply(b => FrameEffects.TearEdge(b, Side.Right)))));
        Add(MenuButton("ocr", "Texterkennung",
            Item("Text kopieren (Strg+T)", () => _ = CopyRecognizedText()),
            Item("Sensible Daten suchen und schwärzen… (Strg+R)", () => _ = SuggestRedactions())));
        Add(MenuButton("resize", "Bildgröße ändern", [
            .. new[] { 200, 150, 125, 75, 50, 25 }.Select(p => Item($"{p} %", () => Scale(p / 100.0))),
            .. new[] { 1280, 1920, 2560, 720, 1080, 1440 }.Select(m => Item($"Maximal {m} px", () => LimitSize(m))),
            Radio("mode", "Bikubisch", true, () => _resizeMode = ResizeMode.Bicubic),
            Radio("mode", "Bilinear", false, () => _resizeMode = ResizeMode.Bilinear),
            Radio("mode", "Nearest Neighbour", false, () => _resizeMode = ResizeMode.NearestNeighbour),
            Item("Seitenverhältnis anpassen", () => Apply(b =>
                ImageOps.LimitAspectRatio(b, _settings.GetDouble("AutoGrowOnSmallAspectRatioValue", 19.5))))]));
        Add(new Separator { Width = 12, Opacity = 0 });

        AddTool(Tool.Select, "select", "Objekte auswählen, verschieben und ändern (V). Doppelklick bearbeitet Text, Entf löscht");
        AddTool(Tool.View, "view", "Ansichtsmodus (Esc beendet)");
        AddTool(Tool.Crop, "crop", "Freistellen");
        AddTool(Tool.Cut, "cut", "Zertrennen",
            Check("Trennlinien anzeigen", _options.CutLines, v => { _options.CutLines = v; _settings.Set("DrawCutLines", v); }),
            Check("Scherensymbol anzeigen", _options.Scissors, v => { _options.Scissors = v; _settings.Set("DrawScissors", v); }));
        AddTool(Tool.Paint, "paint", "Malen",
            Radio("paint", "Einzelfarbe", true, () => _options.Rainbow = false),
            Radio("paint", "Regenbogen", false, () => _options.Rainbow = true));
        AddTool(Tool.Arrow, "arrow", "Pfeil zeichnen",
            Radio("arrow", "Einseitige Spitze", true, () => _options.ArrowBothEnds = false),
            Radio("arrow", "Beidseitige Spitze", false, () => _options.ArrowBothEnds = true));
        AddTool(Tool.Text, "text", "Text einfügen");
        AddTool(Tool.Bubble, "bubble", "Sprechblase einfügen");
        AddTool(Tool.Step, "step", "Nummerierte Schritte", Item("Bei 1 neu beginnen", () => { _options.NextStep = 1; SelectTool(Tool.Step); }));
        AddTool(Tool.Spotlight, "spotlight", "Spotlight: Umgebung abdunkeln");
        AddTool(Tool.Shape, "shape", "Form zeichnen", [
            .. new[] { ("Rechteck", ShapeKind.Rectangle), ("Quadrat", ShapeKind.Square), ("Ellipse", ShapeKind.Ellipse), ("Kreis", ShapeKind.Circle) }
                .Select(s => Radio("shape", s.Item1, s.Item2 == _options.Shape, () => _options.Shape = s.Item2)),
            .. new[] { ("Keine Rundung", 0), ("Leichte Rundung", 4), ("Mittlere Rundung", 8), ("Starke Rundung", 16) }
                .Select(r => Radio("corner", r.Item1, r.Item2 == 0, () => _options.CornerRadius = r.Item2))]);
        AddTool(Tool.Underline, "underline", "Unterstreichen");
        AddTool(Tool.Marker, "marker", "Markieren");
        AddTool(Tool.Redact, "redact", "Schwärzen");
        AddTool(Tool.Pixelate, "pixelate", "Verpixeln oder weichzeichnen. Der Bereich wird durch ein Zufallsmuster ersetzt und ist nicht rückrechenbar",
            Radio("pixel", "Verpixeln", true, () => _options.Blur = false),
            Radio("pixel", "Weichzeichnen", false, () => _options.Blur = true),
            Check("Umkehren", false, v => _options.InvertPixelate = v));
        AddTool(Tool.Color, "color", "Farbeffekt",
            Radio("effect", "Schwarz/Weiß", true, () => _options.ColorEffect = ColorEffect.Grayscale),
            Radio("effect", "Sepia", false, () => _options.ColorEffect = ColorEffect.Sepia),
            Radio("effect", "Farbvariation", false, () => _options.ColorEffect = ColorEffect.Tint),
            Radio("effect", "Floyd-Steinberg", false, () => _options.ColorEffect = ColorEffect.FloydSteinberg),
            Check("Umkehren", false, v => _options.InvertColorEffect = v),
            Item("Auf ganzes Bild anwenden", () => Apply(b => ImageOps.ApplyColor(b, _options.ColorEffect, _options.Colors["ColorVariation"]))));
        AddTool(Tool.Invert, "invert", "Invertieren");
        AddTool(Tool.Magnify, "magnify", "Bereich vergrößern", [
            .. new (string, double?)[] { ("Automatisch", null), ("1,5x", 1.5), ("2,0x", 2), ("2,5x", 2.5) }
                .Select(z => Radio("zoom", z.Item1, z.Item2 == null, () => _options.MagnifyFactor = z.Item2))]);
        AddTool(Tool.Pipette, "pipette", "Pipette: Farbe für das aktuelle Werkzeug aufnehmen");
        Add(MenuButton("lines", "Linienstärke", new[] { "Präzise", "Grazil", "Normal", "Stabil", "Thicker than oatmeal" }
            .Select((name, i) => Radio("line", $"{name} ({i + 1}px)", i + 1 == (int)_options.LineWidth, () => SetLineWidth(i + 1))).ToArray()));
        ToolTip.SetTip(_color, "Farbe des aktuellen Werkzeugs");
        _color.ColorChanged += (_, e) =>
        {
            if (_updatingColor) return;
            var color = new SKColor(e.NewColor.R, e.NewColor.G, e.NewColor.B, e.NewColor.A);
            if (EditorOptions.ColorKey(Canvas.Tool) is { } key) SetColor(key, color);
            else if (Canvas.Tool == Tool.Select) Canvas.ChangeSelected(o => o.WithColor(color), "color");
        };
        Add(_color);
    }

    private void SetColor(string key, SKColor color)
    {
        _options.Colors[key] = color;
        if (_colorStrips.TryGetValue(key, out var strip)) strip.Background = Brush(color);
        if (key == "Text") _options.TextStyle = _options.TextStyle with { Color = color };
        ShowColor(color);
        Canvas.InvalidateVisual();
    }

    private static Avalonia.Media.SolidColorBrush Brush(SKColor c) => new(MediaColor.FromArgb(c.Alpha, c.Red, c.Green, c.Blue));

    private void ShowColor(SKColor c)
    {
        _updatingColor = true;
        _color.Color = MediaColor.FromArgb(c.Alpha, c.Red, c.Green, c.Blue);
        _updatingColor = false;
    }

    private void Apply(Func<SKBitmap, SKBitmap> operation)
    {
        Document.Apply(operation);
        AutoCopy();
    }

    private void Scale(double factor) => Apply(b => ImageOps.Resize(b, (int)(b.Width * factor), (int)(b.Height * factor), _resizeMode));

    private void LimitSize(int max) => Apply(b =>
    {
        var size = ImageOps.FitSize(b.Width, b.Height, max, max);
        return ImageOps.Resize(b, size.Width, size.Height, _resizeMode);
    });

    private void AutoCopy()
    {
        if (_autoCopy) _ = Copy();
    }

    private async Task Copy()
    {
        if (Document.Current is not { } image) return;
        try { await _clipboard.SetImageAsync(image); }
        catch (Exception e) { await ShowError("Kopieren fehlgeschlagen: " + e.Message); }
    }

    internal async Task CopyRecognizedText()
    {
        if (await Recognize() is not { } text) return;
        var content = text.ToString();
        if (content.Length > 0) await _clipboard.SetTextAsync(content);
        _status.Text = content.Length > 0 ? "Text kopiert: " + Core.Text.TextTools.Describe(content) : "Kein Text erkannt";
    }

    internal async Task SuggestRedactions()
    {
        if (await Recognize() is not { } text) return;
        // Areas that are already redacted would otherwise be suggested again, e.g. after "Passwort:".
        _redactPanel.Show(Core.Recognition.SensitiveData.Find(text).Where(m => !ImageOps.IsBlank(Document.Current!, m.Area)).ToList());
        UpdateStatus();
    }

    /// <summary>Null if it failed or if the image was changed in the meantime, since the positions would be wrong.</summary>
    private async Task<Core.Recognition.RecognizedText?> Recognize()
    {
        if (Document.Current is not { } image) return null;
        _status.Text = "Text wird erkannt…";
        try
        {
            var text = await _recognizer.RecognizeAsync(image);
            if (ReferenceEquals(image, Document.Current)) return text;
            _status.Text = "Das Bild wurde während der Texterkennung geändert, bitte noch einmal starten.";
        }
        catch (Exception e) when (e is IOException or FormatException) { UpdateStatus(); await ShowError(e.Message); }
        return null;
    }

    internal void RedactSuggestions()
    {
        var areas = _redactPanel.Selected;
        if (areas.Count == 0) return;
        // One undo step for all. Always opaque black, whatever color the redaction tool uses.
        Apply(b => ImageOps.Paint(b, c =>
        {
            using var paint = new SKPaint { Color = SKColors.Black, IsAntialias = false };
            foreach (var area in areas) c.DrawRect(area, paint);
        }));
    }

    private void CloseSuggestions()
    {
        _redactPanel.IsVisible = false;
        Canvas.Suggestions = [];
    }

    private async Task Paste()
    {
        try
        {
            if (await _clipboard.GetImageAsync() is { } image) ShowImage(image);
        }
        catch (Exception e) { await ShowError("Einfügen fehlgeschlagen: " + e.Message); }
    }

    private async Task OpenDialog()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            FileTypeFilter = [new FilePickerFileType("Bilder") { Patterns = ImageFile.ReadableExtensions.Append(SvgFile.Extension).Select(e => "*" + e).ToList() }],
        });
        if (files is [var file] && file.TryGetLocalPath() is { } path) OpenFile(path);
    }

    private async Task SaveAs()
    {
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            SuggestedFileName = Path.GetFileName(_file ?? AppPaths.NewFileName(_paths.PicturesDir, ".png", DateTime.Now)),
            DefaultExtension = "png",
            FileTypeChoices = ImageFile.WritableExtensions.Append(SvgFile.Extension).Select(e => new FilePickerFileType(e[1..].ToUpperInvariant()) { Patterns = ["*" + e] }).ToList(),
        });
        if (file?.TryGetLocalPath() is { } path) Save(path);
    }

    private void SaveNew(string extension) => Save(AppPaths.NewFileName(_paths.PicturesDir, extension, DateTime.Now));

    private void SaveInPlace()
    {
        if (_file != null) Save(_file);
        else SaveNew(".png");
    }

    internal void Save(string path)
    {
        if (Document.Current is not { } image) return;
        try
        {
            if (SvgFile.IsSvg(path)) SvgFile.Save(path, Document.Base!, Document.Objects);
            else ImageFile.Save(image, path);
            _file = path;
            UpdateTitle();
            _status.Text = "Gespeichert: " + path;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            _ = ShowError("Speichern fehlgeschlagen: " + e.Message);
        }
    }

    private void BrowseFolder(int step)
    {
        if (_file == null || Path.GetDirectoryName(_file) is not { } folder || !Directory.Exists(folder)) return;
        var files = Directory.EnumerateFiles(folder).Where(ImageFile.IsReadable)
            .Order(StringComparer.Create(System.Globalization.CultureInfo.CurrentCulture, System.Globalization.CompareOptions.NumericOrdering)).ToList();
        if (files.Count == 0) return;
        var index = files.IndexOf(_file);
        OpenFile(files[index < 0 ? 0 : (index + step + files.Count) % files.Count]);
    }

    private void OnDrop(object? sender, DragEventArgs e)
    {
        foreach (var item in e.DataTransfer.TryGetFiles() ?? [])
            if (item.TryGetLocalPath() is { } path && !OpenFile(path)) break;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || e.Source is TextBox) return;
        e.Handled = true;
        switch (e.Key, e.KeyModifiers)
        {
            case (Key.Z, KeyModifiers.Control): Document.Undo(); break;
            case (Key.Y, KeyModifiers.Control) or (Key.Z, KeyModifiers.Control | KeyModifiers.Shift): Document.Redo(); break;
            case (Key.C, KeyModifiers.Control): _ = Copy(); break;
            case (Key.V, KeyModifiers.Control): _ = Paste(); break;
            case (Key.S, KeyModifiers.Control): SaveInPlace(); break;
            case (Key.O, KeyModifiers.Control): _ = OpenDialog(); break;
            case (Key.T, KeyModifiers.Control): _ = CopyRecognizedText(); break;
            case (Key.R, KeyModifiers.Control): _ = SuggestRedactions(); break;
            case (Key.V, KeyModifiers.None): SelectTool(Tool.Select); break;
            case (Key.Delete, KeyModifiers.None) when Canvas.SelectedObject != null: Canvas.DeleteSelected(); break;
            case (Key.Left, KeyModifiers.None) when Canvas.SelectedObject != null: Nudge(-1, 0); break;
            case (Key.Right, KeyModifiers.None) when Canvas.SelectedObject != null: Nudge(1, 0); break;
            case (Key.Up, KeyModifiers.None) when Canvas.SelectedObject != null: Nudge(0, -1); break;
            case (Key.Down, KeyModifiers.None) when Canvas.SelectedObject != null: Nudge(0, 1); break;
            case (Key.Left, KeyModifiers.None): BrowseFolder(-1); break;
            case (Key.Right, KeyModifiers.None): BrowseFolder(1); break;
            case (Key.Enter, KeyModifiers.Alt) or (Key.F11, _):
                WindowState = WindowState == WindowState.FullScreen ? WindowState.Normal : WindowState.FullScreen; break;
            case (Key.Escape, _):
                if (Canvas.IsDragging) Canvas.CancelDrag();
                else if (_redactPanel.IsVisible) CloseSuggestions();
                else if (Canvas.SelectedObject != null) Canvas.Deselect();
                else if (Canvas.Tool is Tool.View or Tool.Text or Tool.Bubble) SelectTool(_previousTool);
                else Close();
                break;
            default: e.Handled = false; break;
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        try { _options.SaveColors(_paths.ConfigFile("Clippy.colors")); }
        catch (Exception ex) when (ex is IOException or FormatException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine("Farben nicht gespeichert: " + ex.Message);
        }
        Document.Dispose();
    }

    private void UpdateTitle() => Title = _file == null ? "Clippy" : $"{Path.GetFileName(_file)} – Clippy";

    private void UpdateStatus()
    {
        if (Document.Current is not { } image) { _status.Text = "Kein Bild geladen"; return; }
        var text = $"{image.Width} × {image.Height}   {Canvas.Zoom * 100:0} %";
        if (Canvas.PointerPixel is { } p) text += $"   {p.X}, {p.Y}";
        if (Canvas.SelectionSize is { } s) text += $"   Auswahl {s.Width} × {s.Height}";
        _status.Text = text;
    }

    private async Task ShowError(string message)
    {
        if (!IsVisible) { Console.Error.WriteLine(message); return; }
        var ok = new Button { Content = "OK", HorizontalAlignment = HorizontalAlignment.Right, IsDefault = true, IsCancel = true };
        var dialog = new Window
        {
            Title = "Clippy", Width = 420, SizeToContent = SizeToContent.Height, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new StackPanel { Margin = new Thickness(16), Spacing = 12, Children =
                { new TextBlock { Text = message, TextWrapping = Avalonia.Media.TextWrapping.Wrap }, ok } },
        };
        ok.Click += (_, _) => dialog.Close();
        await dialog.ShowDialog(this);
    }

    private void Add(Control control) => _toolbar.Children.Add(control);

    private void AddTool(Tool tool, string icon, string tip, params MenuItem[] options)
    {
        var content = new StackPanel { Spacing = 2, Children = { Icons.Create(icon) } };
        var strip = new Border { Height = 3, CornerRadius = new CornerRadius(1) };
        if (EditorOptions.ColorKey(tool) is { } key)
        {
            _colorStrips[key] = strip;
            strip.Background = Brush(_options.Colors[key]);
        }
        content.Children.Add(strip); // empty for tools without color, so all buttons have the same height
        var button = new ToggleButton { Content = content, Classes = { "tool" } };
        ToolTip.SetTip(button, tip);
        button.Click += (_, _) => SelectTool(tool);
        _toolButtons[tool] = button;
        Add(button);
        if (options.Length == 0) return;
        var more = new Button { Content = "▾", Classes = { "tool" }, FontSize = 10, VerticalAlignment = VerticalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Center, Flyout = Menu(options) };
        ToolTip.SetTip(more, tip + ": Optionen");
        more.Click += (_, _) => SelectTool(tool);
        Add(more);
    }

    private static DropDownButton MenuButton(string icon, string tip, params MenuItem[] items)
    {
        var button = new DropDownButton { Content = Icons.Create(icon), Classes = { "tool" }, Flyout = Menu(items) };
        ToolTip.SetTip(button, tip);
        return button;
    }

    private static Button ActionButton(string icon, string tip, Action action)
    {
        var button = new Button { Content = Icons.Create(icon), Classes = { "tool" } };
        ToolTip.SetTip(button, tip);
        button.Click += (_, _) => action();
        return button;
    }

    private static MenuFlyout Menu(IEnumerable<MenuItem> items)
    {
        var menu = new MenuFlyout();
        foreach (var item in items) menu.Items.Add(item);
        return menu;
    }

    private static MenuItem Item(string header, Action action)
    {
        var item = new MenuItem { Header = header };
        item.Click += (_, _) => action();
        return item;
    }

    private static MenuItem Radio(string group, string header, bool selected, Action action)
    {
        var item = Item(header, action);
        item.ToggleType = MenuItemToggleType.Radio;
        item.GroupName = group;
        item.IsChecked = selected;
        return item;
    }

    private static MenuItem Check(string header, bool selected, Action<bool> changed)
    {
        var item = new MenuItem { Header = header, ToggleType = MenuItemToggleType.CheckBox, IsChecked = selected };
        item.Click += (_, _) => changed(item.IsChecked);
        return item;
    }
}
