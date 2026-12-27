using Clippy.Core;
using Clippy.Core.Automation;
using Clippy.Core.Config;
using Clippy.Core.Text;

namespace Clippy.Core.Tests;

public sealed class TempDir : IDisposable
{
    public string Path { get; } = Directory.CreateTempSubdirectory("clippy-test").FullName;
    public AppPaths Paths => new(Path, Path, Path);
    public string Write(string name, string content)
    {
        var file = System.IO.Path.Combine(Path, name);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(file)!);
        File.WriteAllText(file, content);
        return file;
    }
    public void Dispose() => Directory.Delete(Path, true);
}

public class ConfigTests
{
    private static readonly AppPaths Examples = new(Path.Combine(AppContext.BaseDirectory, "examples"), "", "");

    [Fact]
    public void Json_accepts_missing_commas_and_comments()
    {
        var map = LenientJson.ParseObject("{ \"a\": 1 // x\n \"b\": [1 2,], }");
        Assert.Equal(1.0, map["a"]);
        Assert.Equal([1.0, 2.0], (List<object?>)map["b"]!);
    }

    [Theory]
    [InlineData("{")] [InlineData("{\"a\" 1}")] [InlineData("[1] x")] [InlineData("\"abc")] [InlineData("")]
    public void Json_rejects_broken_input(string text) => Assert.Throws<FormatException>(() => LenientJson.Parse(text));

    [Fact]
    public void Json_round_trips()
    {
        var text = LenientJson.Serialize(LenientJson.Parse("{\"ä\\n\\\"\": [true, null, -1.5, {}], \"n\": 3}"));
        Assert.Equal(text, LenientJson.Serialize(LenientJson.Parse(text)));
    }

    [Fact]
    public void Settings_use_the_default_for_missing_keys_and_keep_ints_readable()
    {
        using var dir = new TempDir();
        var settings = new Settings(dir.Write("clippy.settings", "{\"Off\": false}"));
        settings.Load();
        Assert.True(settings.GetBool("Missing", true));
        Assert.False(settings.GetBool("Off", true));
        settings.Set("Size", 12);
        Assert.Equal(12, settings.GetInt("Size", 99));
        dir.Write("clippy.settings", "{\"Size\": 5}");
        settings.Load();
        Assert.Equal(5, settings.GetInt("Size"));
    }

    [Fact]
    public void Settings_keep_old_values_if_the_file_is_broken()
    {
        using var dir = new TempDir();
        var settings = new Settings(dir.Write("s", "{\"A\": 1}"));
        settings.Load();
        dir.Write("s", "{\"A\": ");
        Assert.Throws<FormatException>(settings.Load);
        Assert.Equal(1, settings.GetInt("A"));
    }

    [Fact]
    public void Missing_config_directory_is_not_an_error()
    {
        var paths = new AppPaths("/nonexistent/clippy", "", "");
        Assert.Empty(RuleLoader.LoadActions(paths, Assert.Fail));
        Assert.Empty(RuleLoader.LoadMacros(paths, Assert.Fail));
        Assert.Empty(Template.Load(paths, Assert.Fail));
    }

    [Fact]
    public void All_shipped_examples_load()
    {
        Assert.Equal(2, RuleLoader.LoadActions(Examples, Assert.Fail).Count);
        Assert.Equal(7, RuleLoader.LoadMacros(Examples, Assert.Fail).Count);
        var templates = Template.Load(Examples, Assert.Fail);
        Assert.Contains(templates, t => t.Name == "Uhrzeit (Auswahl)");
        Assert.Contains(templates, t => t is { Name: "clippy", Kind: TemplateKind.Image });
    }

    [Fact]
    public void One_broken_rule_does_not_affect_the_others()
    {
        using var dir = new TempDir();
        dir.Write("a.macros", "{\"bad\": {\"Functions\": [{\"Nope\": null}]}, \"good\": {\"Functions\": [{\"Trim\": null}]}}");
        dir.Write("macros/b.macros", "{ kaputt");
        var errors = new List<string>();
        Assert.Equal("good", Assert.Single(RuleLoader.LoadMacros(dir.Paths, errors.Add)).Name);
        Assert.Equal(2, errors.Count);
    }

    [Fact]
    public void History_drops_the_oldest_and_moves_duplicates_up()
    {
        var history = new History<string>(3);
        foreach (var s in new[] { "a", "b", "c", "a", "d" }) history.Add(s);
        Assert.Equal(["d", "a", "c"], history.Recent);
    }

    [Fact]
    public void Pinned_history_entries_stay()
    {
        var history = new History<string>(2);
        history.Add("a");
        history.TogglePin("a");
        foreach (var s in new[] { "b", "a", "c", "d" }) history.Add(s);
        Assert.Equal(["a"], history.Pinned);
        Assert.Equal(["d", "c"], history.Recent);
        history.ClearRecent();
        Assert.Equal(["a"], history.Pinned);
        history.TogglePin("a");
        Assert.Empty(history.Pinned);
        Assert.Equal(["a"], history.Recent);
    }
}

public class AutomationTests
{
    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2024, 3, 5, 12, 30, 0, TimeSpan.Zero);
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }

    private static readonly VariableExpander Variables = new(new FixedClock());

    [Theory]
    [InlineData("https://www.amazon.de/Buch-Titel/dp/B0ABC12345/ref=sr_1_1?keywords=buch&qid=17", "https://www.amazon.de/dp/B0ABC12345")]
    [InlineData("https://www.amazon.de/Buch-%C3%9C/dp/B0ABC12345/?_encoding=UTF8&pd_rd_w=x&ref_=pd_hp", "https://www.amazon.de/dp/B0ABC12345")]
    [InlineData("https://www.amazon.co.uk/gp/product/B0ABC12345?th=1\n", "https://www.amazon.co.uk/dp/B0ABC12345")]
    [InlineData("https://amazon.com/dp/B0ABC12345#reviews", "https://www.amazon.com/dp/B0ABC12345")]
    [InlineData("https://www.amazon.de/dp/B0ABC12345", "https://www.amazon.de/dp/B0ABC12345")]
    [InlineData("https://www.amazon.de/s/ref=nb_sb_noss?k=usb+hub", null)] // cutting a search would lose what was searched for
    [InlineData("https://example.org/www.amazon.de/dp/B0ABC12345", null)]
    [InlineData("Schau mal: https://www.amazon.de/dp/B0ABC12345?th=1", null)]
    public async Task The_amazon_example_shortens_links(string link, string? expected)
    {
        var folder = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(folder, "examples", "Clippy.actions"))) folder = Path.GetDirectoryName(folder)!;
        folder = Path.Combine(folder, "examples");
        var actions = RuleLoader.LoadActions(new AppPaths(folder, folder, folder), Assert.Fail);
        var action = actions.FirstOrDefault(a => a.Matches(link, SourceWindow.Unknown));
        Assert.Equal(expected, action == null ? null : await action.Pipeline.RunAsync(link, Variables));
    }

    private static FunctionPipeline Pipeline(string functions) => new(LenientJson.ParseObject($"{{\"Functions\": {functions}}}"));

    [Theory]
    [InlineData("${{DATA}} um ${{NOW;HH:mm}} am ${{NOW;yyyy}}", "x um 12:30 am 2024")]
    [InlineData("${{NOW_ADD;-1:04:00:00;yyyy-MM-dd HH:mm}}", "2024-03-04 08:30")]
    [InlineData("${{UNKNOWN}}", "${{UNKNOWN}}")]
    public async Task Expands_variables(string template, string expected) =>
        Assert.Equal(expected, await Variables.ExpandAsync(template, "x"));

    [Fact]
    public async Task Placeholders_in_clipboard_text_are_not_evaluated() =>
        Assert.Equal("${{NOW;yyyy}}", await Variables.ExpandAsync("${{DATA}}", "${{NOW;yyyy}}"));

    [Fact]
    public async Task Runs_functions_in_order() =>
        Assert.Equal("b a", await Pipeline("""[{"Trim": null}, {"ToLowerCase": null}, {"Replace": {"Pattern": "(\\w) (\\w)", "Replacement": "$2 $1"}}]""")
            .RunAsync(" A B ", Variables));

    [Fact]
    public async Task Supports_the_original_macro_format()
    {
        var macro = new Macro("m", LenientJson.ParseObject("""{"Functions": ["Trim", "Replace"], "ReplacementParameters": {"Pattern": "A", "Replacement": "b", "RegExOptions": {"IgnoreCase": true}}}"""));
        Assert.Equal("bb", await macro.Pipeline.RunAsync(" aA ", Variables));
    }

    [Fact]
    public async Task Clipboard_text_cannot_inject_arguments()
    {
        IReadOnlyList<string> args = [];
        await Pipeline("""[{"Run": {"Command": "ping", "Arguments": "-c 1 \"a b\" ${{DATA}}"}}]""")
            .RunAsync("host -f \"x\"; rm", Variables, (_, a) => args = a);
        Assert.Equal(["-c", "1", "a b", "host -f \"x\"; rm"], args);
    }

    [Fact]
    public void Action_conditions_must_all_match()
    {
        var action = new ClippyAction("a", LenientJson.ParseObject("""{"Enabled": true, "Conditions": {"ProcessName": "^firefox$", "Content": "^M"}}"""));
        Assert.True(action.Matches("Mx", new SourceWindow("firefox", null, null)));
        Assert.False(action.Matches("x", new SourceWindow("firefox", null, null)));
        Assert.False(action.Matches("Mx", SourceWindow.Unknown));
    }

    [Fact]
    public void Text_tools()
    {
        Assert.Equal("𝔄ℭ𝔞 😀", TextTools.Fraktur("ACa 😀"));
        Assert.Equal("𝙰𝚣1", TextTools.Monospace("Az1"));
        Assert.Equal("a\u0336b\u0336", TextTools.Strikethrough("ab"));
        Assert.Equal("aBß", TextTools.SwapCase("Abß"));
        Assert.Equal("b, a", TextTools.SwapWords("a, b"));
        Assert.Equal(3, TextTools.CountWords("Größe, zwei drei!"));
    }

    [Fact]
    public void Collector_pipeline()
    {
        var result = StringCollection.Process([" b", "a", "A", "x1"], new CollectorOptions
            { Trim = true, Match = @"\d", MatchNegate = true, Unique = true, UniqueIgnoreCase = true, Sort = true, Prefix = "<", Suffix = ">" });
        Assert.Equal(["<a>", "<b>"], result);
    }
}
