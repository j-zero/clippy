using Clippy.App.Platform;
using Clippy.App.Platform.Linux;
using Clippy.Core.Automation;
using Clippy.Core.Capture;
using Clippy.Core.Config;
using Clippy.Core.Imaging;
using SkiaSharp;

namespace Clippy.App.Tests;

public sealed class ControllerTests : IDisposable
{
    internal sealed class Clip : ISystemClipboard
    {
        public ClipboardSnapshot Now = ClipboardSnapshot.Empty;
        public event Action? Changed { add { } remove { } }
        public void StartWatching() { }
        public Task<ClipboardSnapshot> ReadAsync() => Task.FromResult(Now);
        public Task SetTextAsync(string text) => Set(Text(text) with { IsOwn = true });
        public Task SetHtmlAsync(string html) => SetTextAsync(html);
        public Task SetFilesAsync(IEnumerable<string> paths) => Set(new(ClipboardContent.Files, null, paths.ToList(), true, false));
        public Task ClearAsync() => Set(ClipboardSnapshot.Empty);
        public SKBitmap? Image;
        public Task<SKBitmap?> GetImageAsync() => Task.FromResult(Now.IsOwn && Image != null ? ImageOps.Copy(Image) : Now.Content.HasFlag(ClipboardContent.Image) ? ImageOps.Redact(ImageOps.New(400, 300), new SKRectI(20, 20, 380, 280), SKColors.Orange) : null);
        public Task SetImageAsync(SKBitmap image) { Image = ImageOps.Copy(image); return Set(Picture with { IsOwn = true }); }
        private Task Set(ClipboardSnapshot s) { Now = s; return Task.CompletedTask; }
    }

    internal sealed class Desktop : IDesktop
    {
        public List<(string Title, Action? Click)> Notes = [];
        public string? Typed;
        public event Action<Hotkey>? HotkeyPressed { add { } remove { } }
        public SourceWindow ActiveWindow { get; set; } = SourceWindow.Unknown;
        public ClipboardChange Describe(ClipboardSnapshot s) => new(s.Content, s.IsOwn, new(null, ActiveWindow.ProcessName));
        public IScreenshotRule ScreenshotRule(Settings settings) => new LinuxScreenshotRule([]);
        public Task NotifyAsync(string title, string text, Action? onClick = null) { Notes.Add((title, onClick)); return NotificationShown; }
        public Task NotificationShown = Task.CompletedTask;
        public Task PasteAsync(bool shiftInsert) => Task.CompletedTask;
        public Task TypeAsync(string text) { Typed = text; return Task.CompletedTask; }
    }

    internal sealed class Ui : IClippyUi
    {
        public List<bool> Editors = [];
        public void OpenEditor(SKBitmap image, bool minimized) { image.Dispose(); Editors.Add(minimized); }
        public Task<string?> PickDateTimeAsync(string format) => Task.FromResult<string?>("gewählt");
    }

    private static ClipboardSnapshot Text(string s) => new(ClipboardContent.Text, s, [], false, false);
    private static readonly ClipboardSnapshot Picture = new(ClipboardContent.Image, null, [], false, false);

    private readonly string _dir = Directory.CreateTempSubdirectory("clippy-controller").FullName;
    private readonly Clip _clip = new();
    private readonly Desktop _desktop = new();
    private readonly Ui _ui = new();

    public void Dispose() => Directory.Delete(_dir, true);

    private async Task<ClippyController> Start(string settings = "{}")
    {
        File.WriteAllText(Path.Combine(_dir, "clippy.settings"), settings);
        File.WriteAllText(Path.Combine(_dir, "a.actions"),
            """{"trim": {"Enabled": true, "Conditions": {"ProcessName": "^kate$", "Content": "\\s$"}, "Functions": [{"Trim": null}]}}""");
        var controller = new ClippyController(_clip, _desktop, _ui, new Settings(Path.Combine(_dir, "clippy.settings")), new AppPaths(_dir, _dir, _dir));
        await controller.OnChangedAsync(); // initial content
        return controller;
    }

    private Task Copy(ClippyController c, ClipboardSnapshot s) { _clip.Now = s; return c.OnChangedAsync(); }

    [Fact]
    public async Task Action_runs_for_the_matching_program_and_can_be_reverted()
    {
        using var c = await Start();
        await Copy(c, Text("abc "));
        Assert.Equal("abc ", _clip.Now.Text);
        _desktop.ActiveWindow = new SourceWindow("kate", null, null);
        await Copy(c, Text("abc "));
        Assert.Equal("abc", _clip.Now.Text);
        Assert.Equal("Aktion ausgeführt", Assert.Single(_desktop.Notes).Title);
        _desktop.Notes[0].Click!();
        Assert.Equal("abc ", _clip.Now.Text);
    }

    [Fact]
    public async Task A_missing_notification_service_blocks_nothing()
    {
        using var c = await Start();
        _desktop.NotificationShown = new TaskCompletionSource().Task; // never completes
        _desktop.ActiveWindow = new SourceWindow("kate", null, null);
        for (var i = 0; i < 2; i++)
        {
            await Copy(c, Text("abc ")).WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            Assert.Equal("abc", _clip.Now.Text);
        }
    }

    [Fact]
    public async Task Text_set_several_times_per_copy_is_reported_once()
    {
        using var c = await Start();
        var copied = new List<string>();
        c.TextCopied += copied.Add;
        foreach (var s in new[] { "a", "a", "a", "b", "b" }) await Copy(c, Text(s));
        Assert.Equal(["a", "b"], copied);
        await Task.Delay(600, TestContext.Current.CancellationToken);
        await Copy(c, Text("b")); // copied again on purpose
        Assert.Equal(["a", "b", "b"], copied);
        await Task.Delay(600, TestContext.Current.CancellationToken);
        await Copy(c, ClipboardSnapshot.Empty);
        await Copy(c, Text("b")); // the source ended, the clipboard manager took over
        Assert.Equal(["a", "b", "b"], copied);
    }

    private sealed class Secrets : ISecretStore
    {
        public byte[]? Key;
        public bool Locked;
        public Task<byte[]?> ReadAsync() => Task.FromResult(Locked ? null : Key);
        public Task WriteAsync(byte[] secret) { Key = secret; return Task.CompletedTask; }
        public Task DeleteAsync() { Key = null; return Task.CompletedTask; }
    }

    [Fact]
    public async Task Saved_history_is_encrypted_and_survives_a_restart()
    {
        var file = Path.Combine(_dir, ".history");
        var secrets = new Secrets();
        ClippyController New() => new(_clip, _desktop, _ui, new Settings(Path.Combine(_dir, "s")), new AppPaths(_dir, _dir, _dir), store: new HistoryStore(file, secrets));
        using (var c = New())
        {
            await c.OnChangedAsync();
            await Copy(c, Text("Straßenname"));
            await Copy(c, Picture);
            c.TogglePin(c.History[1]);
            Assert.False(File.Exists(file)); // off by default
            await c.SetSaveHistoryAsync(true);
            await Copy(c, Text("zuletzt")); // written when closing
        }
        Assert.DoesNotContain("zuletzt", System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(file)));
        using (var c = New())
        {
            await c.LoadHistoryAsync();
            Assert.Equal("Straßenname", Assert.Single(c.PinnedHistory).Text);
            Assert.Equal(["zuletzt", null], c.History.Select(h => h.Text));
            Assert.NotNull(c.History[1].Image);
        }
        var saved = File.ReadAllBytes(file);
        secrets.Locked = true;
        using (var c = New())
        {
            await Assert.ThrowsAsync<IOException>(c.LoadHistoryAsync);
            await c.OnChangedAsync();
            await Copy(c, Text("neu"));
        }
        Assert.Equal(saved, File.ReadAllBytes(file)); // a locked password store must not cost the history
        secrets.Locked = false;
        File.WriteAllBytes(file, [.. saved[..^1], (byte)(saved[^1] ^ 1)]);
        using (var c = New())
        {
            await Assert.ThrowsAsync<IOException>(c.LoadHistoryAsync);
            await c.SetSaveHistoryAsync(false);
        }
        Assert.False(File.Exists(file));
        Assert.Null(secrets.Key);
    }

    [Fact]
    public async Task Qr_codes_replace_the_clipboard_and_can_be_undone()
    {
        using var c = await Start();
        await Copy(c, Text("https://example.org"));
        await c.CreateQrCodeAsync();
        Assert.NotNull(_clip.Image);
        await c.ReadQrCodeAsync();
        Assert.Equal("https://example.org", _clip.Now.Text);
        await c.RestoreAsync();
        Assert.Equal(["https://example.org"], QrCode.Read(_clip.Image!));
    }

    [Fact]
    public async Task Secrets_are_neither_remembered_nor_processed()
    {
        using var c = await Start();
        _desktop.ActiveWindow = new SourceWindow("kate", null, null);
        await Copy(c, Text("geheim ") with { IsSecret = true });
        Assert.Equal("geheim ", _clip.Now.Text);
        Assert.Empty(c.History);
    }

    [Fact]
    public async Task Excluded_programs_and_access_keys_leave_no_traces()
    {
        using var c = await Start("""{"ExcludedPrograms": ["Kate.exe"]}""");
        var copied = new List<string>();
        c.TextCopied += copied.Add;
        _desktop.ActiveWindow = new SourceWindow("kate", null, null);
        await Copy(c, Text("geheim "));
        Assert.Equal("geheim ", _clip.Now.Text); // the action for this program does not run either
        Assert.True(c.Current.IsSecret);
        _desktop.ActiveWindow = new SourceWindow("konsole", null, null);
        const string key = "export TOKEN=ghp_0a1B2c3D4e5F6g7H8i9J";
        await Copy(c, Text(key));
        Assert.Empty(c.History);
        Assert.Equal([key], copied); // only kept out of the history
        c.Set("SkipSecrets", false);
        await Copy(c, Text(key));
        Assert.Single(c.History);
    }

    [Fact]
    public async Task A_shorter_history_applies_after_reloading()
    {
        using var c = await Start();
        foreach (var s in new[] { "a", "b", "c" }) await Copy(c, Text(s));
        c.Set("MaxHistoryEntries", 2);
        c.ReloadAll();
        Assert.Equal(["c", "b"], c.History.Select(h => h.Text));
    }

    [Fact]
    public async Task Screenshot_opens_the_editor_as_configured()
    {
        using var c = await Start("""{"OpenWindowMinimizedOnScreenshot": true}""");
        await Copy(c, Picture);
        Assert.Empty(_ui.Editors);
        _desktop.ActiveWindow = new SourceWindow("spectacle", null, null);
        await Copy(c, Picture);
        await Copy(c, Picture);
        Assert.Equal([true], _ui.Editors);
        Assert.Single(_desktop.Notes);
    }

    [Fact]
    public async Task History_entries_can_be_restored()
    {
        using var c = await Start();
        await Copy(c, Text("eins"));
        await Copy(c, Text("zwei"));
        Assert.Equal(["zwei", "eins"], c.History.Select(h => h.Text));
        await c.UseHistoryAsync(c.History[1]);
        Assert.Equal("eins", _clip.Now.Text);
    }

    [Fact]
    public async Task Security_timer_clears_foreign_content()
    {
        using var c = await Start("""{"SecurityTimerEnabled": true, "SecurityTimerValue": 1}""");
        await Copy(c, Text("weg damit"));
        for (var i = 0; i < 40 && _clip.Now.Text != null; i++) await Task.Delay(100, TestContext.Current.CancellationToken);
        Assert.Null(_clip.Now.Text);
    }

    [Fact]
    public async Task Text_commands_files_and_templates()
    {
        using var c = await Start();
        _clip.Now = Text("a");
        await c.TransformAsync(s => s.ToUpper());
        Assert.Equal("A", _clip.Now.Text);
        await c.RestoreAsync();
        Assert.Equal("a", _clip.Now.Text);
        await c.UseTemplateAsync(new Template("t", TemplateKind.Text, "<${{DATA}}|${{DTPICKER;G}}>", false));
        Assert.Equal("<a|gewählt>", _clip.Now.Text);
        var file = Path.Combine(_dir, "ä b.txt");
        File.WriteAllText(file, "Inhalt");
        _clip.Now = Text(file + "\n/gibt/es/nicht");
        await c.PathsToFilesAsync();
        Assert.Equal([file], _clip.Now.Files);
        await c.FilesToTextAsync();
        Assert.Equal("Inhalt", _clip.Now.Text);
        await c.MagicPasteAsync();
        Assert.Equal("Inhalt", _desktop.Typed);
    }

    [Fact]
    public void Uri_lists_and_keysyms()
    {
        Assert.Equal(["/tmp/ä b.txt"], LinuxClipboard.ParseUriList("# x\r\nfile:///tmp/%C3%A4%20b.txt\r\nhttps://x\r\n"));
        if (!OperatingSystem.IsLinux()) return;
        Assert.Equal(0xe4, LinuxDesktop.KeySym('ä'));
        Assert.Equal(0x010020ac, LinuxDesktop.KeySym('€'));
    }
}
