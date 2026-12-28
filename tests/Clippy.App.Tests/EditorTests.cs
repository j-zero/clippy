using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Styling;
using Avalonia.VisualTree;
using Clippy.App;
using Clippy.App.Editor;
using Clippy.App.Platform;
using Clippy.App.Tests;
using Clippy.Core.Config;
using Clippy.Core.Editing;
using Clippy.Core.Imaging;
using SkiaSharp;

[assembly: AvaloniaTestApplication(typeof(TestApp))]

namespace Clippy.App.Tests;

public static class TestApp
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<ClippyApp>()
        .UseSkia().UseHarfBuzz().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}

public sealed class EditorTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("clippy-app-test").FullName;
    private readonly ControllerTests.Clip _clipboard = new();

    public void Dispose() => Directory.Delete(_dir, true);

    private EditorWindow Open()
    {
        var settings = new Settings(Path.Combine(_dir, "clippy.settings"));
        settings.Load();
        var window = new EditorWindow(_clipboard, settings, new AppPaths(_dir, _dir, _dir), new Tesseract(() => null));
        window.Show();
        window.ShowImage(ImageOps.Paint(ImageOps.New(400, 300), c =>
        {
            c.Clear(SKColors.White);
            Drawing.Text(c, "Geheimes Passwort 1234\nzweite Zeile", new(30, 80), new TextStyle { Size = 18, Color = SKColors.Black });
        }));
        window.UpdateLayout();
        return window;
    }

    private static Point At(EditorWindow w, float x, float y)
    {
        var canvas = w.Canvas;
        // The 400x300 image is shown centered at 100 %.
        var local = new Point((canvas.Bounds.Width - 400) / 2 + x, (canvas.Bounds.Height - 300) / 2 + y);
        return canvas.TranslatePoint(local, w)!.Value;
    }

    private static void Drag(EditorWindow w, (float X, float Y) from, (float X, float Y) to, MouseButton button = MouseButton.Left)
    {
        w.MouseMove(At(w, from.X, from.Y));
        w.MouseDown(At(w, from.X, from.Y), button);
        w.MouseMove(At(w, (from.X + to.X) / 2, (from.Y + to.Y) / 2));
        w.MouseMove(At(w, to.X, to.Y));
        w.MouseUp(At(w, to.X, to.Y), button);
    }

    [AvaloniaFact]
    public void Crop_by_mouse_and_undo_by_keyboard()
    {
        var w = Open();
        w.SelectTool(Tool.Crop);
        Drag(w, (110, 60), (10, 20));
        Assert.Equal((100, 40), (w.Document.Current!.Width, w.Document.Current.Height));
        w.Canvas.Focus();
        w.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control);
        Assert.Equal(400, w.Document.Current!.Width);
        Assert.False(w.Document.CanUndo);
        w.Close();
    }

    [AvaloniaFact]
    public void Right_drag_and_plain_clicks_never_change_the_image()
    {
        var w = Open();
        w.SelectTool(Tool.Redact);
        Drag(w, (10, 10), (60, 60));
        var before = w.Document.Current;
        Drag(w, (100, 100), (150, 150), MouseButton.Right);
        Drag(w, (200, 200), (200, 200));
        Assert.Same(before, w.Document.Current);
        w.Close();
    }

    [AvaloniaFact]
    public void Pipette_takes_the_color_and_returns_to_the_tool()
    {
        var w = Open();
        w.Document.Apply(b => ImageOps.Redact(b, new SKRectI(0, 0, 20, 20), SKColors.Blue));
        w.SelectTool(Tool.Arrow);
        w.SelectTool(Tool.Pipette);
        Drag(w, (5, 5), (5, 5));
        Assert.Equal(SKColors.Blue, w.Options.Colors["Arrow"]);
        Assert.Equal(Tool.Arrow, w.Canvas.Tool);
        w.Close();
    }

    [AvaloniaFact]
    public void Saves_and_reopens()
    {
        var w = Open();
        var path = Path.Combine(_dir, "a.png");
        w.Save(path);
        Assert.True(w.OpenFile(path));
        Assert.Equal(400, w.Document.Current!.Width);
        w.Close();
        Assert.True(File.Exists(Path.Combine(_dir, "Clippy.colors")));
    }

    [AvaloniaFact]
    public async Task Finds_and_redacts_sensitive_text()
    {
        Assert.SkipUnless(await HasTesseract(), "Tesseract oder Sprachdaten fehlen");
        var w = Open();
        w.ShowImage(ImageOps.Paint(ImageOps.New(640, 200), c =>
        {
            c.Clear(SKColors.White);
            Drawing.Text(c, "Hallo zusammen,\nMail an max.muster@example.org\nServer 192.168.10.25 ist erreichbar\nPasswort: Sommer2024", new(20, 100), new TextStyle { Size = 20, Color = SKColors.Black });
        }));
        await w.CopyRecognizedText();
        Assert.Contains("max.muster@example.org", _clipboard.Now.Text);
        await w.SuggestRedactions();
        Assert.Equal(3, w.Canvas.Suggestions.Count);
        var mail = w.Canvas.Suggestions[0];
        using (var frame = w.CaptureRenderedFrame()!)
            if (Environment.GetEnvironmentVariable("CLIPPY_SHOTS") is { Length: > 0 } shots) frame.Save(Path.Combine(shots, "redact.png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
        w.RedactSuggestions();
        Assert.Empty(w.Canvas.Suggestions);
        Assert.Equal(SKColors.Black, w.Document.Current!.GetPixel(mail.MidX, mail.MidY));
        await w.SuggestRedactions();
        Assert.Empty(w.Canvas.Suggestions);
        w.Close();
    }

    [AvaloniaFact]
    public void Objects_can_be_selected_moved_reshaped_and_deleted()
    {
        var w = Open();
        w.SelectTool(Tool.Arrow);
        Drag(w, (300, 200), (200, 200));
        w.SelectTool(Tool.Select);
        Drag(w, (250, 200), (250, 230)); // grab the shaft
        var arrow = Assert.IsType<ArrowObject>(Assert.Single(w.Document.Objects));
        Assert.Equal(new SKPoint(200, 230), arrow.To);
        Drag(w, (200, 230), (150, 150)); // grab the handle at its tip
        arrow = Assert.IsType<ArrowObject>(w.Document.Objects[0]);
        Assert.Equal((new SKPoint(300, 230), new SKPoint(150, 150)), (arrow.From, arrow.To));
        w.Canvas.Focus();
        w.KeyPressQwerty(PhysicalKey.ArrowRight, RawInputModifiers.None);
        Assert.Equal(301, ((ArrowObject)w.Document.Objects[0]).From.X);
        Drag(w, (20, 280), (20, 280)); // empty space deselects
        Assert.Null(w.Canvas.SelectedObject);
        Drag(w, (301, 230), (301, 230));
        w.KeyPressQwerty(PhysicalKey.Delete, RawInputModifiers.None);
        Assert.Empty(w.Document.Objects);
        Assert.Equal(5, Undos(w));
        w.Close();
    }

    [AvaloniaFact]
    public void Double_click_edits_text_in_place()
    {
        var w = Open();
        w.SelectTool(Tool.Bubble);
        w.TextPanel.Input.Text = "Hier klicken";
        Drag(w, (100, 250), (250, 180));
        w.Canvas.CommitPlacement();
        w.SelectTool(Tool.Step);
        Drag(w, (40, 200), (40, 200));
        Drag(w, (90, 200), (90, 200));
        w.SelectTool(Tool.Spotlight);
        Drag(w, (20, 60), (330, 280));
        w.SelectTool(Tool.Select);
        var at = At(w, 250, 180);
        for (var i = 0; i < 2; i++) { w.MouseDown(at, MouseButton.Left); w.MouseUp(at, MouseButton.Left); }
        Assert.Equal(Tool.Bubble, w.Canvas.Tool);
        Assert.Equal("Hier klicken", w.TextPanel.Input.Text);
        w.TextPanel.Input.Text = "Geändert";
        w.Canvas.CommitPlacement();
        w.SelectTool(Tool.Select);
        Assert.Equal(4, w.Document.Objects.Count);
        var bubble = Assert.IsType<BubbleObject>(w.Document.Objects[0]);
        Assert.Equal(("Geändert", new SKPoint(100, 250)), (bubble.Content, bubble.Tip));
        Drag(w, (250, 180), (250, 180));
        using (var frame = w.CaptureRenderedFrame()!)
            if (Environment.GetEnvironmentVariable("CLIPPY_SHOTS") is { Length: > 0 } shots) frame.Save(Path.Combine(shots, "objects.png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
        w.Close();
    }

    [AvaloniaFact]
    public void Svg_files_keep_objects_editable()
    {
        var path = Path.Combine(Path.GetTempPath(), $"clippy-{Guid.NewGuid():N}.svg");
        try
        {
            var w = Open();
            w.SelectTool(Tool.Arrow);
            Drag(w, (300, 200), (200, 200));
            w.Save(path);
            w.Close();
            var again = Open();
            Assert.True(again.OpenFile(path));
            again.SelectTool(Tool.Select);
            Drag(again, (250, 200), (250, 230));
            Assert.Equal(new SKPoint(200, 230), Assert.IsType<ArrowObject>(Assert.Single(again.Document.Objects)).To);
            File.WriteAllText(path, "kaputt");
            Assert.False(again.OpenFile(path));
            Assert.Single(again.Document.Objects);
            again.Close();
        }
        finally { File.Delete(path); }
    }

    [AvaloniaFact]
    public void Option_bar_shows_only_what_the_tool_uses()
    {
        var w = Open();
        w.SelectTool(Tool.Arrow);
        Assert.Equal(["Spitze", "Linienstärke", "Farbe", "Pipette: Farbe aus dem Bild aufnehmen"], VisibleOptions(w));
        w.SelectTool(Tool.Pipette);
        Assert.Contains("Spitze", VisibleOptions(w));
        w.SelectTool(Tool.Crop);
        Assert.Empty(VisibleOptions(w));
        w.SelectTool(Tool.Arrow);
        Drag(w, (300, 200), (200, 200));
        w.SelectTool(Tool.Select);
        Assert.Empty(VisibleOptions(w));
        Drag(w, (250, 200), (250, 200));
        Assert.Equal(["Linienstärke", "Farbe"], VisibleOptions(w));
        var width = w.GetVisualDescendants().OfType<ComboBox>().Single(b => ToolTip.GetTip(b) as string == "Linienstärke");
        Assert.Equal(2, width.SelectedIndex);
        width.SelectedIndex = 4;
        Assert.Equal(5, Assert.IsType<ArrowObject>(w.Document.Objects[0]).Width);
        w.Close();
    }

    [AvaloniaFact]
    public void Empty_text_shows_where_it_will_be_but_is_never_inserted()
    {
        var w = Open();
        foreach (var tool in new[] { Tool.Text, Tool.Bubble })
        {
            w.SelectTool(tool);
            Drag(w, (100, 250), (200, 150));
            Assert.True(SKRect.Inflate(w.Canvas.PlacedText()!.Bounds, 5, 5).Contains(200, 150)); // left-aligned text starts at the point
            using (var frame = w.CaptureRenderedFrame()!)
                if (Environment.GetEnvironmentVariable("CLIPPY_SHOTS") is { Length: > 0 } shots) frame.Save(Path.Combine(shots, $"empty-{tool}.png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
            w.Canvas.CommitPlacement();
            Assert.Empty(w.Document.Objects);
        }
        w.SelectTool(Tool.Select);
        Assert.Null(w.Canvas.PlacedText());
        w.Close();
    }

    [AvaloniaFact]
    public void Bubbles_have_separate_text_and_fill_colors()
    {
        var w = Open();
        var picker = w.OptionBar.Children.OfType<ColorPicker>().Single(p => ToolTip.GetTip(p) as string == "Farbe von Text und Rand");
        w.SelectTool(Tool.Text);
        Assert.False(picker.IsVisible);
        w.SelectTool(Tool.Bubble);
        Assert.True(picker.IsVisible);
        picker.Color = Avalonia.Media.Colors.Blue;
        w.TextPanel.Input.Text = "Hallo";
        Drag(w, (100, 250), (200, 150));
        w.Canvas.CommitPlacement();
        var bubble = Assert.IsType<BubbleObject>(Assert.Single(w.Document.Objects));
        Assert.Equal((SKColors.Blue, SKColors.White), (bubble.Style.Color, bubble.Fill));
        w.SelectTool(Tool.Select);
        Assert.False(picker.IsVisible);
        Drag(w, (200, 150), (200, 150));
        Assert.True(picker.IsVisible);
        picker.Color = Avalonia.Media.Colors.Green;
        bubble = Assert.IsType<BubbleObject>(w.Document.Objects[0]);
        Assert.Equal((SKColors.Green, SKColors.White), (bubble.Style.Color, bubble.Fill));
        w.Close();
    }

    private static List<string> VisibleOptions(EditorWindow w) =>
        w.OptionBar.Children.Where(c => c.IsVisible).Select(c => ToolTip.GetTip(c) as string).OfType<string>().ToList();

    private static async Task<bool> HasTesseract()
    {
        try { using var image = ImageOps.New(50, 50); await new Tesseract(() => null).RecognizeAsync(image); return true; }
        catch (IOException) { return false; }
    }

    [AvaloniaTheory]
    [InlineData("Dark")] [InlineData("Light")]
    public void Renders(string theme)
    {
        Application.Current!.RequestedThemeVariant = theme == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;
        var w = Open();
        w.SelectTool(Tool.Arrow); Drag(w, (350, 250), (200, 120));
        w.SelectTool(Tool.Shape); Drag(w, (20, 150), (150, 220));
        w.SelectTool(Tool.Marker); Drag(w, (25, 85), (200, 110));
        w.SelectTool(Tool.Pixelate); Drag(w, (190, 50), (320, 82));
        w.SelectTool(Tool.Paint); Drag(w, (20, 280), (200, 240));
        if (theme == "Dark") w.SelectTool(Tool.Text);
        w.Options.TextContent = "Hallo";
        w.MouseMove(At(w, 200, 100));
        using var frame = w.CaptureRenderedFrame()!;
        if (Environment.GetEnvironmentVariable("CLIPPY_SHOTS") is { Length: > 0 } shots) frame.Save(Path.Combine(shots, $"editor-{theme}.png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
        Assert.Equal(5, Undos(w));
        w.Close();
    }

    [Fact]
    public void App_icons_differ_by_content()
    {
        var icons = new[] { Core.Capture.ClipboardContent.None, Core.Capture.ClipboardContent.Text, Core.Capture.ClipboardContent.Image, Core.Capture.ClipboardContent.Files }
            .Select(c => Icons.AppIcon(64, c)).Append(Icons.AppIcon(64, magic: true)).ToList();
        Assert.Equal(5, icons.Select(Convert.ToBase64String).Distinct().Count());
        if (Environment.GetEnvironmentVariable("CLIPPY_SHOTS") is not { Length: > 0 } shots) return;
        using var sheet = icons.Select(i => ImageFile.Decode(i)!).Aggregate((a, b) => ImageOps.Append(a, b, Side.Right, SKColors.Gray));
        ImageFile.Save(sheet, Path.Combine(shots, "app-icons.png"));
        File.WriteAllBytes(Path.Combine(shots, "org.clippy.App.png"), Icons.AppIcon(256));
    }

    private static int Undos(EditorWindow w) { var n = 0; while (w.Document.Undo()) n++; return n; }
}
