using Clippy.Core.Automation;
using Clippy.Core.Config;
using Clippy.Core.Text;

namespace Clippy.Core.Tests;

public sealed class RuleFileTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("clippy-rules").FullName;
    private readonly VariableExpander _variables = new(TimeProvider.System);
    private AppPaths Paths => new(_dir, _dir, _dir);
    public void Dispose() => Directory.Delete(_dir, true);

    private static Dictionary<string, object?> Definition(string json) => LenientJson.ParseObject(json);

    [Fact]
    public void Entries_are_changed_in_place_and_the_rest_is_kept()
    {
        var file = Path.Combine(_dir, "Clippy.macros");
        const string original = """{ /* mine */ "a": {"Functions": ["Trim"], "Own": 5}, "-": {"Spacer": true}, "b": {"Functions": []} }""";
        File.WriteAllText(file, original);
        var a = RuleFiles.Load(Paths)[0];
        Assert.Equal(("a", false, 2), (a.Name, a.IsAction, RuleFiles.Load(Paths).Count));
        a.Definition["Functions"] = new List<object?> { new Dictionary<string, object?> { ["ToUpperCase"] = null } };
        RuleFiles.Save(a with { Name = "neu" }, "a");
        var saved = LenientJson.ParseObject(File.ReadAllText(file));
        Assert.Equal(["neu", "-", "b"], saved.Keys);
        Assert.Equal(5.0, Convert.ToDouble(((Dictionary<string, object?>)saved["neu"]!)["Own"]));
        Assert.Equal(original, File.ReadAllText(file + ".bak"));
        Assert.Throws<FormatException>(() => RuleFiles.Save(a with { Name = "b" }, "neu"));
        RuleFiles.Delete(a with { Name = "neu" });
        Assert.Equal(["-", "b"], LenientJson.ParseObject(File.ReadAllText(file)).Keys);
    }

    [Fact]
    public void Invalid_rules_and_damaged_files_are_never_written()
    {
        var file = RuleFiles.DefaultFile(Paths, action: true);
        Assert.Throws<FormatException>(() => RuleFiles.Save(new(file, "x", true, Definition("""{"Conditions": {"Content": "("}, "Functions": []}""")), null));
        Assert.Throws<FormatException>(() => RuleFiles.Save(new(file, "x", true, Definition("""{"Functions": ["Quatsch"]}""")), null));
        Assert.Throws<FormatException>(() => RuleFiles.Save(new(file, " ", true, []), null));
        Assert.False(File.Exists(file));
        File.WriteAllText(file, "{ kaputt");
        Assert.Empty(RuleFiles.Load(Paths));
        Assert.Throws<FormatException>(() => RuleFiles.Save(new(file, "x", true, []), null));
        Assert.Equal("{ kaputt", File.ReadAllText(file));
    }

    [Fact]
    public async Task Scripts_transform_the_text_but_not_in_the_preview()
    {
        if (OperatingSystem.IsWindows()) return;
        var pipeline = new FunctionPipeline(Definition("""{"Functions": [{"Script": {"Command": "tr", "Arguments": "a-z A-Z"}}, {"Sleep": 60000}, "Trim"]}"""));
        Assert.Equal(["Script", "Sleep", "Trim"], pipeline.Steps.Select(s => s.Name));
        Assert.Equal("ä b", await pipeline.RunAsync(" ä b ", _variables, preview: true));
        pipeline = new FunctionPipeline(Definition("""{"Functions": [{"Script": {"Command": "sh", "Arguments": "-c \"cat; echo\""}}]}"""));
        Assert.Equal("grün\n$(x)", await pipeline.RunAsync("grün\n$(x)", _variables));
        pipeline = new FunctionPipeline(Definition("""{"Functions": [{"Script": {"Command": "sh", "Arguments": "-c \"echo kaputt >&2; exit 3\""}}]}"""));
        Assert.Contains("kaputt", (await Assert.ThrowsAsync<IOException>(() => pipeline.RunAsync("x", _variables))).Message);
    }

    [Fact]
    public async Task External_programs_that_hang_or_are_missing_are_reported()
    {
        await Assert.ThrowsAsync<IOException>(() => ExternalProgram.RunAsync("clippy-gibt-es-nicht", []));
        if (OperatingSystem.IsWindows()) return;
        await Assert.ThrowsAsync<IOException>(() => ExternalProgram.RunAsync("sleep", ["30"], timeout: TimeSpan.FromMilliseconds(200)));
        Assert.Equal(0, (await ExternalProgram.RunAsync("true", [], new string('x', 500_000))).ExitCode); // does not read its input
    }
}
