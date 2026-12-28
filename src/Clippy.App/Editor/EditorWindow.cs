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
    private readonly Dictionary<Tool, string> _toolNames = [];
    private readonly Dictionary<Tool, Control[]> _toolOptions = [];
    private readonly DockPanel _menuBar = new() { Margin = new Thickness(4, 2) };
    private readonly StackPanel _palette = new() { Margin = new Thickness(6, 0, 6, 6) };
    private readonly ScrollViewer _paletteArea = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    private readonly WrapPanel _optionBar = new() { Margin = new Thickness(8, 2), MinHeight = 40 };
    private readonly TextBlock _toolName = new() { FontWeight = Avalonia.Media.FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0) };
    private readonly ComboBox _lineWidth = new();
    private readonly ToggleButton _pipette = new() { Content = Icons.Create("pipette"), Classes = { "tool" }, Focusable = false };
    private readonly TextBlock _status = new() { Margin = new Thickness(8, 3) };
    private readonly ColorPicker _color = new() { VerticalAlignment = VerticalAlignment.Center };
    // Speech bubbles have two colors, so only there the pickers need labels.
    private readonly ColorPicker _textColor = new();
    private readonly TextBlock _textColorLabel = new() { Text = "Text und Rand" };
    private readonly TextBlock _fillLabel = new() { Text = "Füllung" };
    private readonly TextPanel _textPanel;
    private Tool _previousTool = Tool.Shape;
    private bool _updatingColor;
    private bool _updatingWidth;
    private bool _autoCopy;
    private Side? _appendSide;
    private ResizeMode _resizeMode = ResizeMode.Bicubic;
    private string? _file;

    internal EditorDocument Document { get; } = new();
    internal EditorCanvas Canvas { get; }
    internal EditorOptions Options => _options;
    internal TextPanel TextPanel => _textPanel;
    internal Panel OptionBar => _optionBar;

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
        BuildMenuBar();
        BuildPalette();
        BuildOptionBar();
        _paletteArea.Content = _palette;

        var root = new DockPanel();
        DockPanel.SetDock(_menuBar, Dock.Top);
        DockPanel.SetDock(_optionBar, Dock.Top);
        DockPanel.SetDock(_paletteArea, Dock.Left);
        DockPanel.SetDock(_status, Dock.Bottom);
        DockPanel.SetDock(_textPanel, Dock.Right);
        DockPanel.SetDock(_redactPanel, Dock.Right);
        root.Children.AddRange([_menuBar, _optionBar, _status, _paletteArea, _textPanel, _redactPanel, Canvas]);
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
        Canvas.SelectionChanged += () => { if (Canvas.Tool == Tool.Select) ShowToolOptions(); };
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
        _options.CutLines = _settings.GetBool("DrawCutLines");
        _options.Scissors = _settings.GetBool("DrawScissors");
        _options.PixelSize = _settings.GetInt("PixelateSize");
        _options.BlurRadius = _settings.GetInt("BlurRadius");
        _autoCopy = _settings.GetBool("AutoCopyToClipboard");
        Canvas.ShowMagnifier = _settings.GetBool("ShowMagnifier");
        Canvas.MagnifierPixels = Math.Clamp(_settings.GetInt("MagnifierSize"), 4, 128);
        Canvas.MagnifierZoom = Math.Clamp(_settings.GetInt("MagnifierPixelSize"), 1, 32);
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
        _menuBar.IsVisible = _optionBar.IsVisible = _paletteArea.IsVisible = _status.IsVisible = tool != Tool.View;
        _textPanel.IsVisible = EditorCanvas.NeedsPanel(tool);
        if (_textPanel.IsVisible) _textPanel.FocusText();
        ShowToolOptions();
    }

    /// <summary>Shows only the options that affect the active tool or the selected object.</summary>
    private void ShowToolOptions()
    {
        var tool = Canvas.Tool == Tool.Pipette ? _previousTool : Canvas.Tool;
        var selected = tool == Tool.Select ? Canvas.SelectedObject : null;
        _toolName.Text = _toolNames.GetValueOrDefault(tool);
        foreach (var (key, controls) in _toolOptions)
            foreach (var control in controls) control.IsVisible = key == tool;

        var colorKey = EditorOptions.ColorKey(tool);
        var color = colorKey != null ? _options.Colors[colorKey] : selected?.MainColor;
        _color.IsVisible = color != null;
        if (color is { } c) ShowColor(_color, c);
        var bubble = selected as BubbleObject;
        _textColor.IsVisible = _textColorLabel.IsVisible = _fillLabel.IsVisible = tool == Tool.Bubble || bubble != null;
        if (_textColor.IsVisible) ShowColor(_textColor, bubble?.Style.Color ?? _options.TextStyle.Color);
        _pipette.IsVisible = colorKey != null;
        _pipette.IsChecked = Canvas.Tool == Tool.Pipette;

        // Objects without a line return themselves.
        var hasWidth = selected != null && !ReferenceEquals(selected.WithLineWidth(1), selected);
        _lineWidth.IsVisible = hasWidth || tool is Tool.Shape or Tool.Arrow or Tool.Paint or Tool.Underline or Tool.Step;
        _updatingWidth = true;
        _lineWidth.SelectedIndex = hasWidth
            ? Enumerable.Range(0, LineWidths.Length).Where(i => selected!.WithLineWidth(i + 1).Equals(selected)).FirstOrDefault(-1)
            : (int)_options.LineWidth - 1;
        _updatingWidth = false;
    }

    private void EditText(TextualObject text)
    {
        if (Canvas.SelectedIndex is not { } index) return;
        _options.TextContent = text.Content;
        _options.TextStyle = text.Style;
        if (text is BubbleObject bubble) _options.Colors["Bubble"] = bubble.Fill;
        _options.Colors["Text"] = text.Style.Color;
        _textPanel.Reload();
        SelectTool(text is BubbleObject ? Tool.Bubble : Tool.Text);
        Canvas.BeginEdit(index);
    }

    private void SetLineWidth(int width)
    {
        _options.LineWidth = width;
        Canvas.ChangeSelected(o => o.WithLineWidth(width), "width");
    }

    private void Nudge(float x, float y) => Canvas.ChangeSelected(o => o.MovedBy(new SKPoint(x, y)), "nudge");

    private static readonly string[] LineWidths = ["Präzise (1px)", "Grazil (2px)", "Normal (3px)", "Stabil (4px)", "Thicker than oatmeal (5px)"];

    private void BuildMenuBar()
    {
        var menu = new Menu { VerticalAlignment = VerticalAlignment.Center };
        menu.Items.Add(Sub("_Datei",
            Item("Datei öffnen… (Strg+O)", () => _ = OpenDialog()),
            Item("Bild aus Zwischenablage öffnen (Strg+V)", () => _ = Paste()),
            Item("Bild leeren", () => ShowImage(ImageOps.New(800, 600))),
            Sub("Neue Bilder",
                Radio("append", "Überschreiben", true, () => _appendSide = null),
                Radio("append", "Unten anfügen", false, () => _appendSide = Side.Bottom),
                Radio("append", "Rechts anfügen", false, () => _appendSide = Side.Right),
                Radio("append", "Links anfügen", false, () => _appendSide = Side.Left),
                Radio("append", "Oben anfügen", false, () => _appendSide = Side.Top)),
            new Separator(),
            Item("In derselben Datei speichern (Strg+S)", SaveInPlace),
            Item("Speichern unter…", () => _ = SaveAs()),
            Sub("Als neue Datei speichern",
                Item("PNG", () => SaveNew(".png")), Item("JPEG", () => SaveNew(".jpg")),
                Item("BMP", () => SaveNew(".bmp")), Item("TIFF", () => SaveNew(".tiff")),
                Item("Bearbeitbar (SVG, enthält das Bild unter den Formen)", () => SaveNew(SvgFile.Extension))),
            new Separator(),
            Item("In die Zwischenablage kopieren (Strg+C)", () => _ = Copy()),
            Check("Nach dem Bearbeiten automatisch kopieren", _autoCopy, v => { _autoCopy = v; _settings.Set("AutoCopyToClipboard", v); })));
        menu.Items.Add(Sub("_Bild",
            Sub("Drehen und spiegeln",
                Item("90° drehen", () => Apply(b => ImageOps.Apply(b, Transform.Rotate90))),
                Item("270° drehen", () => Apply(b => ImageOps.Apply(b, Transform.Rotate270))),
                Item("Horizontal spiegeln", () => Apply(b => ImageOps.Apply(b, Transform.FlipHorizontal))),
                Item("Vertikal spiegeln", () => Apply(b => ImageOps.Apply(b, Transform.FlipVertical)))),
            Sub("Größe ändern", [
                .. new[] { 200, 150, 125, 75, 50, 25 }.Select(p => Item($"{p} %", () => Scale(p / 100.0))),
                new Separator(),
                .. new[] { 720, 1080, 1280, 1440, 1920, 2560 }.Select(m => Item($"Maximal {m} px", () => LimitSize(m))),
                new Separator(),
                Radio("mode", "Bikubisch", true, () => _resizeMode = ResizeMode.Bicubic),
                Radio("mode", "Bilinear", false, () => _resizeMode = ResizeMode.Bilinear),
                Radio("mode", "Nearest Neighbour", false, () => _resizeMode = ResizeMode.NearestNeighbour)]),
            Item("Seitenverhältnis anpassen", () => Apply(b =>
                ImageOps.LimitAspectRatio(b, _settings.GetDouble("AutoGrowOnSmallAspectRatioValue")))),
            Sub("Rahmeneffekte",
                Item("Schatten", () => Apply(b => FrameEffects.Shadow(b))),
                Item("Ecken leicht abrunden", () => Apply(b => FrameEffects.RoundCorners(b, 8))),
                Item("Ecken stark abrunden", () => Apply(b => FrameEffects.RoundCorners(b, 20))),
                Item("Abrisskante unten", () => Apply(b => FrameEffects.TearEdge(b, Side.Bottom))),
                Item("Abrisskante oben", () => Apply(b => FrameEffects.TearEdge(b, Side.Top))),
                Item("Abrisskante links", () => Apply(b => FrameEffects.TearEdge(b, Side.Left))),
                Item("Abrisskante rechts", () => Apply(b => FrameEffects.TearEdge(b, Side.Right)))),
            new Separator(),
            Item("Text erkennen und kopieren (Strg+T)", () => _ = CopyRecognizedText()),
            Item("Sensible Daten suchen und schwärzen… (Strg+R)", () => _ = SuggestRedactions())));
        menu.Items.Add(Sub("_Ansicht",
            Item("Automatisch", () => Canvas.FitToWindow()), Item("Anpassen", () => Canvas.FitToWindow(enlarge: true)),
            Item("Original (100 %)", () => Canvas.SetZoom(1)), Item("200 %", () => Canvas.SetZoom(2)),
            new Separator(),
            Item("Ansichtsmodus (Esc beendet)", () => SelectTool(Tool.View)),
            Check("Lupe", Canvas.ShowMagnifier, v => { Canvas.ShowMagnifier = v; _settings.Set("ShowMagnifier", v); }),
            Check("Immer im Vordergrund", false, v => Topmost = v)));

        var quick = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(12, 0, 0, 0), Children =
        {
            ActionButton("undo", "Rückgängig (Strg+Z)", () => Document.Undo()),
            ActionButton("redo", "Wiederholen (Strg+Y)", () => Document.Redo()),
            ActionButton("copy", "In die Zwischenablage kopieren (Strg+C)", () => _ = Copy()),
        } };
        _menuBar.Children.AddRange([menu, quick]);
    }

    private void BuildPalette()
    {
        AddTools("Bearbeiten",
            (Tool.Select, "select", "Auswählen", "Objekte auswählen, verschieben und ändern (V). Doppelklick bearbeitet Text, Entf löscht"),
            (Tool.Crop, "crop", "Freistellen", null),
            (Tool.Cut, "cut", "Zertrennen", null));
        AddTools("Zeichnen",
            (Tool.Shape, "shape", "Form", null),
            (Tool.Arrow, "arrow", "Pfeil", null),
            (Tool.Paint, "paint", "Malen", null),
            (Tool.Marker, "marker", "Markieren", null),
            (Tool.Underline, "underline", "Unterstreichen", null));
        AddTools("Text",
            (Tool.Text, "text", "Text", null),
            (Tool.Bubble, "bubble", "Sprechblase", null),
            (Tool.Step, "step", "Nummerierte Schritte", null));
        AddTools("Verbergen",
            (Tool.Redact, "redact", "Schwärzen", null),
            (Tool.Pixelate, "pixelate", "Unkenntlich machen", "Verpixeln oder weichzeichnen. Der Bereich wird durch ein Zufallsmuster ersetzt und ist nicht rückrechenbar"));
        AddTools("Effekte",
            (Tool.Spotlight, "spotlight", "Spotlight", "Spotlight: Umgebung abdunkeln"),
            (Tool.Magnify, "magnify", "Bereich vergrößern", null),
            (Tool.Color, "color", "Farbeffekt", null),
            (Tool.Invert, "invert", "Invertieren", null));
    }

    private void BuildOptionBar()
    {
        _optionBar.Children.Add(_toolName);
        AddOptions(Tool.Cut,
            CheckOption("Trennlinien anzeigen", _options.CutLines, v => { _options.CutLines = v; _settings.Set("DrawCutLines", v); }),
            CheckOption("Scherensymbol anzeigen", _options.Scissors, v => { _options.Scissors = v; _settings.Set("DrawScissors", v); }));
        AddOptions(Tool.Paint, Choice("Farbe", _options.Rainbow, v => _options.Rainbow = v, ("Einzelfarbe", false), ("Regenbogen", true)));
        AddOptions(Tool.Arrow, Choice("Spitze", _options.ArrowBothEnds, v => _options.ArrowBothEnds = v, ("Einseitige Spitze", false), ("Beidseitige Spitze", true)));
        AddOptions(Tool.Step, OptionButton("Bei 1 neu beginnen", () => _options.NextStep = 1));
        AddOptions(Tool.Shape,
            Choice("Form", _options.Shape, v => _options.Shape = v,
                ("Rechteck", ShapeKind.Rectangle), ("Quadrat", ShapeKind.Square), ("Ellipse", ShapeKind.Ellipse), ("Kreis", ShapeKind.Circle)),
            Choice("Ecken", _options.CornerRadius, v => _options.CornerRadius = v,
                ("Keine Rundung", 0f), ("Leichte Rundung", 4f), ("Mittlere Rundung", 8f), ("Starke Rundung", 16f)));
        AddOptions(Tool.Pixelate,
            Choice("Verfahren", _options.Blur, v => _options.Blur = v, ("Verpixeln", false), ("Weichzeichnen", true)),
            CheckOption("Umkehren", _options.InvertPixelate, v => _options.InvertPixelate = v));
        AddOptions(Tool.Color,
            Choice("Effekt", _options.ColorEffect, v => _options.ColorEffect = v,
                ("Schwarz/Weiß", ColorEffect.Grayscale), ("Sepia", ColorEffect.Sepia), ("Farbvariation", ColorEffect.Tint), ("Floyd-Steinberg", ColorEffect.FloydSteinberg)),
            CheckOption("Umkehren", _options.InvertColorEffect, v => _options.InvertColorEffect = v),
            OptionButton("Auf ganzes Bild anwenden", () => Apply(b => ImageOps.ApplyColor(b, _options.ColorEffect, _options.Colors["ColorVariation"]))));
        AddOptions(Tool.Magnify, Choice("Vergrößerung", _options.MagnifyFactor, v => _options.MagnifyFactor = v,
            ("Automatisch", null), ("1,5x", 1.5), ("2,0x", 2), ("2,5x", 2.5)));

        _lineWidth.ItemsSource = LineWidths;
        _lineWidth.SelectionChanged += (_, _) => { if (!_updatingWidth && _lineWidth.SelectedIndex >= 0) SetLineWidth(_lineWidth.SelectedIndex + 1); };
        AddOption(_lineWidth, "Linienstärke");
        _color.ColorChanged += (_, e) =>
        {
            if (_updatingColor) return;
            var color = new SKColor(e.NewColor.R, e.NewColor.G, e.NewColor.B, e.NewColor.A);
            if (EditorOptions.ColorKey(Canvas.Tool == Tool.Pipette ? _previousTool : Canvas.Tool) is { } key) SetColor(key, color);
            else if (Canvas.Tool == Tool.Select) Canvas.ChangeSelected(o => o.WithColor(color), "color");
        };
        _textColor.ColorChanged += (_, e) =>
        {
            if (_updatingColor) return;
            var color = new SKColor(e.NewColor.R, e.NewColor.G, e.NewColor.B, e.NewColor.A);
            if (Canvas.Tool == Tool.Select)
            {
                Canvas.ChangeSelected(o => o is BubbleObject b ? b with { Style = b.Style with { Color = color } } : o, "textcolor");
                return;
            }
            _options.Colors["Text"] = color;
            _options.TextStyle = _options.TextStyle with { Color = color };
            Canvas.InvalidateVisual();
        };
        AddOption(_textColorLabel);
        AddOption(_textColor, "Farbe von Text und Rand");
        AddOption(_fillLabel);
        AddOption(_color, "Farbe");
        _pipette.Click += (_, _) => SelectTool(Canvas.Tool == Tool.Pipette ? _previousTool : Tool.Pipette);
        AddOption(_pipette, "Pipette: Farbe aus dem Bild aufnehmen");
    }

    private void SetColor(string key, SKColor color)
    {
        _options.Colors[key] = color;
        if (key == "Text") _options.TextStyle = _options.TextStyle with { Color = color };
        ShowColor(_color, color);
        Canvas.InvalidateVisual();
    }

    private void ShowColor(ColorPicker picker, SKColor c)
    {
        _updatingColor = true;
        picker.Color = MediaColor.FromArgb(c.Alpha, c.Red, c.Green, c.Blue);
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

    private void AddTools(string group, params (Tool Tool, string Icon, string Name, string? Tip)[] tools)
    {
        _palette.Children.Add(new TextBlock { Text = group, FontSize = 11, Opacity = .7, Margin = new Thickness(2, 6, 0, 2) });
        var grid = new UniformGrid { Columns = 2, HorizontalAlignment = HorizontalAlignment.Left };
        foreach (var (tool, icon, name, tip) in tools)
        {
            var button = new ToggleButton { Content = Icons.Create(icon), Classes = { "tool" }, Margin = new Thickness(1) };
            ToolTip.SetTip(button, tip ?? name);
            Avalonia.Automation.AutomationProperties.SetName(button, name);
            button.Click += (_, _) => SelectTool(tool);
            _toolButtons[tool] = button;
            _toolNames[tool] = name;
            grid.Children.Add(button);
        }
        _palette.Children.Add(grid);
    }

    private void AddOptions(Tool tool, params Control[] controls)
    {
        _toolOptions[tool] = controls;
        foreach (var control in controls) AddOption(control);
    }

    private void AddOption(Control control, string? tip = null)
    {
        control.VerticalAlignment = VerticalAlignment.Center;
        control.Margin = new Thickness(0, 2, 10, 2);
        if (tip != null) Describe(control, tip);
        // Otherwise the arrow keys would keep changing the option instead of moving the selected object.
        if (control is ComboBox box) box.DropDownClosed += (_, _) => Canvas.Focus();
        _optionBar.Children.Add(control);
    }

    private static void Describe(Control control, string text)
    {
        ToolTip.SetTip(control, text);
        Avalonia.Automation.AutomationProperties.SetName(control, text);
    }

    private static ComboBox Choice<T>(string tip, T selected, Action<T> changed, params (string Label, T Value)[] choices)
    {
        var box = new ComboBox { ItemsSource = choices.Select(c => c.Label).ToList(), SelectedIndex = Array.FindIndex(choices, c => Equals(c.Value, selected)) };
        box.SelectionChanged += (_, _) => { if (box.SelectedIndex >= 0) changed(choices[box.SelectedIndex].Value); };
        Describe(box, tip);
        return box;
    }

    private static CheckBox CheckOption(string label, bool value, Action<bool> changed)
    {
        var box = new CheckBox { Content = label, IsChecked = value, Focusable = false };
        box.IsCheckedChanged += (_, _) => changed(box.IsChecked == true);
        return box;
    }

    private static Button OptionButton(string label, Action action)
    {
        var button = new Button { Content = label, Focusable = false };
        button.Click += (_, _) => action();
        return button;
    }

    private static Button ActionButton(string icon, string tip, Action action)
    {
        var button = new Button { Content = Icons.Create(icon), Classes = { "tool" } };
        ToolTip.SetTip(button, tip);
        button.Click += (_, _) => action();
        return button;
    }

    private static MenuItem Sub(string header, params Control[] items)
    {
        var menu = new MenuItem { Header = header };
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
