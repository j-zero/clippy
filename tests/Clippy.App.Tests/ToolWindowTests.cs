using Avalonia.Headless.XUnit;
using Clippy.App.Windows;
using Clippy.Core.Automation;
using Clippy.Core.Config;
using Clippy.Core.Imaging;
using SkiaSharp;

namespace Clippy.App.Tests;

public sealed class ToolWindowTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("clippy-tools").FullName;
    private AppPaths Paths => new(_dir, _dir, _dir);
    public void Dispose() => Directory.Delete(_dir, true);

    /// <summary>Text boxes report changes a moment later, which starts another preview.</summary>
    private static async Task Preview(RulesWindow w)
    {
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        await w.PreviewDone;
    }

    [AvaloniaFact]
    public async Task Rules_are_edited_with_a_preview_and_saved()
    {
        File.WriteAllText(Path.Combine(_dir, "Clippy.macros"),
            """{"alt": {"Index": 3, "Functions": ["Replace", "Trim"], "ReplacementParameters": {"Pattern": "A", "Replacement": "x", "RegExOptions": {"IgnoreCase": true}}}}""");
        var w = new RulesWindow(Paths, " Aa ");
        w.Show();
        w.Select("alt");
        await Preview(w);
        Assert.Equal("xx", w.Result);
        w.SetStep(1, "ToUpperCase");
        await Preview(w);
        Assert.Equal(" XX ", w.Result);
        w.Save();
        Assert.Equal("Gespeichert", w.Status);
        var macro = Assert.Single(RuleLoader.LoadMacros(Paths, m => Assert.Fail(m)));
        Assert.Equal(3, macro.Index);
        Assert.Equal(" XX ", await macro.Pipeline.RunAsync(" Aa ", new(TimeProvider.System)));

        w.New(true);
        w.NameBox.Text = "Aktion";
        w.SetCondition("Content", "^b");
        w.SetStep(0, "Script", ("Command", "clippy-gibt-es-nicht"));
        await Preview(w);
        Assert.Contains("trifft auf das Beispiel nicht zu", w.Result);
        w.Sample.Text = "b";
        await Preview(w);
        Assert.Equal("b", w.Result); // not started
        WindowTests.Shot(w, "rules");
        w.SetCondition("Content", "(");
        w.Save();
        Assert.Contains("regulärer Ausdruck", w.Status);
        w.SetCondition("Content", "");
        w.Save();
        Assert.True(Assert.Single(RuleLoader.LoadActions(Paths, m => Assert.Fail(m))).Enabled);
        w.Delete();
        Assert.Equal(["alt"], w.Names);
        w.Close();
    }

    [AvaloniaFact]
    public async Task Guides_are_arranged_and_saved_and_not_lost_by_accident()
    {
        var w = new GuideWindow(new ControllerTests.Clip(), Paths);
        w.Show();
        using var image = ImageOps.New(300, 200);
        image.Erase(SKColors.SteelBlue);
        w.Add(image, "eins");
        w.Add(image, "zwei");
        w.Move(1, -1);
        w.Move(0, -1); // already at the top
        Assert.Equal(["zwei", "eins"], w.Guide.Steps.Select(s => s.Caption));
        WindowTests.Shot(w, "guide");
        File.WriteAllText(Path.Combine(_dir, "kaputt.png"), "x");
        w.AddFile(Path.Combine(_dir, "kaputt.png"));
        Assert.Equal(2, w.Count);
        w.Close();
        Assert.True(w.IsVisible);
        Assert.Contains("nicht gespeichert", w.Status);
        await w.SaveAsync(Path.Combine(_dir, "a.html"));
        await w.SaveAsync(Path.Combine(_dir, "a.pdf"));
        Assert.Contains("<h2>Schritt 2</h2>", File.ReadAllText(Path.Combine(_dir, "a.html")));
        Assert.StartsWith("%PDF", File.ReadAllText(Path.Combine(_dir, "a.pdf")));
        w.Close();
        Assert.False(w.IsVisible);
    }
}
