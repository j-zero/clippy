using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Clippy.App.Windows;
using Clippy.Core.Config;
using Clippy.Core.Text;

namespace Clippy.App.Tests;

public sealed class WindowTests : IDisposable
{
    private sealed class NoWindows : IMenuWindows
    {
        public void OpenTextEditor() { }
        public void OpenCollector() { }
        public void OpenTemplates() { }
        public void OpenThumbnails() { }
        public void OpenGuide() { }
        public void OpenRules() { }
        public void OpenDebug() { }
        public bool CanCheckForUpdates => true;
        public void OpenUpdates() { }
        public void OpenImageFile() { }
        public void ApplyTheme() { }
        public void Exit() { }
    }

    private readonly string _dir = Directory.CreateTempSubdirectory("clippy-windows").FullName;
    private readonly ControllerTests.Clip _clip = new();
    private readonly ControllerTests.Desktop _desktop = new();

    public void Dispose() => Directory.Delete(_dir, true);

    private ClippyController Controller()
    {
        var config = Path.Combine(_dir, "config");
        var paths = new AppPaths(config, _dir, _dir);
        FirstRun.CreateExamples(paths);
        return new(_clip, _desktop, new ControllerTests.Ui(), new Settings(paths.ConfigFile("clippy.settings")), paths);
    }

    internal static void Shot(Avalonia.Controls.Window w, string name)
    {
        using var frame = w.CaptureRenderedFrame()!;
        if (Environment.GetEnvironmentVariable("CLIPPY_SHOTS") is { Length: > 0 } shots)
            frame.Save(Path.Combine(shots, name + ".png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
    }

    [AvaloniaFact]
    public async Task Quick_menu_filters_and_runs_the_chosen_command_once()
    {
        using var controller = Controller();
        await _clip.SetTextAsync("abc");
        await controller.OnChangedAsync();
        var menu = new MenuModel(controller, new NoWindows(), _dir, _dir, new Tesseract(() => null));
        var chosen = new List<string>();
        var w = new QuickMenuWindow("t", menu.QuickMenu, e => chosen.Add(e.Header));
        w.Show();
        Shot(w, "quickmenu");
        w.KeyTextInput("gross");
        w.KeyPressQwerty(PhysicalKey.ArrowDown, RawInputModifiers.None);
        w.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        Assert.Equal(["Trimmen + GROSS"], chosen);
        Assert.False(w.IsVisible);
    }

    [AvaloniaFact]
    public async Task Quick_menu_pins_entries_and_previews_images()
    {
        using var controller = Controller();
        await controller.OnChangedAsync();
        using (var image = Clippy.Core.Imaging.ImageOps.New(20, 10)) await _clip.SetImageAsync(image);
        await controller.OnChangedAsync();
        await _clip.SetTextAsync("Notiz");
        await controller.OnChangedAsync();
        var menu = new MenuModel(controller, new NoWindows(), _dir, _dir, new Tesseract(() => null));
        var chosen = new List<string>();
        var w = new QuickMenuWindow("t", menu.QuickMenu, e => chosen.Add(e.Header));
        w.Show();
        w.KeyTextInput("20 ×");
        await w.PreviewLoaded;
        Assert.Equal("Verlauf: Bild 20 × 10", w.Selected!.Header);
        Assert.Equal(20, w.PreviewImage.Source!.Size.Width);
        w.KeyPressQwerty(PhysicalKey.P, RawInputModifiers.Control);
        await w.PreviewLoaded;
        Assert.Equal("Angepinnt: Bild 20 × 10", w.Selected!.Header);
        Assert.Single(controller.PinnedHistory);
        w.Search.Text = "";
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        for (var i = 0; i < 100 && w.Selected?.Pin == null; i++) w.KeyPressQwerty(PhysicalKey.ArrowDown, RawInputModifiers.None);
        await w.PreviewLoaded;
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Shot(w, "quickmenu-pin");
        // The button toggles without running the entry.
        var button = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(w).OfType<Avalonia.Controls.Button>()
            .First(b => Avalonia.Controls.ToolTip.GetTip(b) is "Lösen (Strg+P)");
        var at = Avalonia.VisualExtensions.TranslatePoint(button, new(5, 5), w)!.Value;
        w.MouseDown(at, MouseButton.Left);
        w.MouseUp(at, MouseButton.Left);
        Assert.Empty(controller.PinnedHistory);
        Assert.True(w.IsVisible);
        Assert.Empty(chosen);
        controller.ClearHistory();
        Assert.False(menu.TrayMenu().Single(e => e.Header == "Verlauf").Enabled);
        w.Close();
    }

    [AvaloniaFact]
    public async Task Tray_menu_reflects_content_examples_and_settings()
    {
        using var controller = Controller();
        var menu = new MenuModel(controller, new NoWindows(), _dir, _dir, new Tesseract(() => null));
        MenuEntry Find(string h) => menu.TrayMenu().Single(e => e.Header == h);
        Assert.False(Find("Formatierung entfernen").Enabled);
        Assert.NotEmpty(Find("Makros").Children!);
        await controller.OnChangedAsync(); // initial content
        _clip.Now = new(Clippy.Core.Capture.ClipboardContent.Text, "https://www.amazon.de/dp/B0ABC12345/ref=sr_1_1?qid=17", [], false, false);
        await controller.OnChangedAsync();
        Assert.Equal("https://www.amazon.de/dp/B0ABC12345", (await _clip.ReadAsync()).Text);
        await _clip.SetTextAsync("x");
        await controller.OnChangedAsync();
        Assert.True(Find("Formatierung entfernen").Enabled);
        var toggle = Find("Einstellungen").Children!.First(e => e.Header == "Aktionen ausführen");
        Assert.True(toggle.Checked);
        await toggle.Run!();
        Assert.False(controller.Settings.GetBool("EnableActions", true));
    }

    [AvaloniaFact]
    public void Text_editor_changes_only_the_selection()
    {
        var w = new TextEditorWindow(_clip);
        w.Show();
        w.Text.Text = "eins zwei";
        (w.Text.SelectionStart, w.Text.SelectionEnd) = (5, 9);
        w.Transform(TextTools.Monospace);
        Assert.Equal("eins " + TextTools.Monospace("zwei"), w.Text.Text);
        Shot(w, "texteditor");
        w.Close();
    }

    [AvaloniaFact]
    public void Collector_joins_and_survives_an_invalid_regex()
    {
        using var controller = Controller();
        var w = new CollectorWindow(controller, _clip);
        w.Show();
        w.Collect("b");
        w.Collect("a");
        w.Sort.IsChecked = true;
        Assert.Equal("a\nb", w.Result);
        w.MatchText.Text = "(";
        w.MatchOnly.IsChecked = true;
        Assert.Equal("a\nb", w.Result);
        Shot(w, "collector");
        w.Close();
    }

    [Fact]
    public void Autostart_entry_is_quoted()
    {
        Assert.Contains("Exec=\"/opt/a b/100%%/clippy\"\n", Autostart.Entry("/opt/a b/100%/clippy"));
    }
}
