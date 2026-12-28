using Clippy.App.Platform;
using Clippy.Core;
using Clippy.Core.Automation;
using Clippy.Core.Capture;
using Clippy.Core.Config;
using Clippy.Core.Imaging;
using Clippy.Core.Recognition;
using Clippy.Core.Text;
using SkiaSharp;

namespace Clippy.App;

public sealed record HistoryEntry(string Label, string? Text, IReadOnlyList<string> Files, byte[]? Image)
{
    public bool SameAs(HistoryEntry o) => Text == o.Text && Files.SequenceEqual(o.Files)
        && (Image ?? []).AsSpan().SequenceEqual(o.Image ?? []);
}

/// <summary>Windows the controller can ask for. All members are called on the thread that raised the event.</summary>
public interface IClippyUi
{
    void OpenEditor(SKBitmap image, bool minimized);
    Task<string?> PickDateTimeAsync(string format);
}

/// <summary>Reacts to clipboard changes and runs commands on the clipboard. Contains no UI and no platform code.</summary>
public sealed class ClippyController : IDisposable
{
    private readonly ISystemClipboard _clipboard;
    private readonly IDesktop _desktop;
    private readonly IClippyUi _ui;
    private readonly AppPaths _paths;
    private readonly TimeProvider _clock;
    private readonly VariableExpander _variables;
    private readonly SemaphoreSlim _busy = new(1);
    private readonly History<HistoryEntry> _history;
    private readonly HistoryStore? _store;
    private readonly ITimer _saveTimer;
    private ChangeClassifier _classifier = null!;
    private IReadOnlyList<ClippyAction> _actions = [];
    private Func<Task>? _restore;
    private ITimer? _clearTimer;
    private bool _first = true;
    private static readonly TimeSpan RepeatWindow = TimeSpan.FromMilliseconds(500);
    private (string? Text, DateTimeOffset At) _lastCopied;

    public ClippyController(ISystemClipboard clipboard, IDesktop desktop, IClippyUi ui, Settings settings, AppPaths paths,
        TimeProvider? clock = null, HistoryStore? store = null)
    {
        (_clipboard, _desktop, _ui, Settings, _paths) = (clipboard, desktop, ui, settings, paths);
        _store = store;
        Uploader = new Uploader(settings);
        _clock = clock ?? TimeProvider.System;
        _saveTimer = _clock.CreateTimer(_ => SaveHistory(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        _variables = new VariableExpander(_clock, ui.PickDateTimeAsync);
        _history = new History<HistoryEntry>(MaxHistoryEntries,
            EqualityComparer<HistoryEntry>.Create((a, b) => a!.SameAs(b!), e => e.Text?.GetHashCode() ?? 0));
        ReloadAll();
        clipboard.Changed += () => Log.Observe(OnChangedAsync(), "Zwischenablage");
    }

    public Settings Settings { get; }
    private int MaxHistoryEntries => Math.Clamp(Settings.GetInt("MaxHistoryEntries"), 1, 200);
    public Uploader Uploader { get; }
    public IReadOnlyList<Macro> Macros { get; private set; } = [];
    public IReadOnlyList<Template> Templates { get; private set; } = [];
    public IReadOnlyList<HistoryEntry> History => _history.Recent;
    public IReadOnlyList<HistoryEntry> PinnedHistory => _history.Pinned;
    public ClipboardSnapshot Current { get; private set; } = ClipboardSnapshot.Empty;

    /// <summary>Content, history or rules changed; menus should be rebuilt.</summary>
    public event Action? StateChanged;
    /// <summary>Text copied in another program, after actions were applied.</summary>
    public event Action<string>? TextCopied;

    public void ReloadAll()
    {
        try { Settings.Load(); }
        catch (Exception e) when (e is FormatException or IOException) { Log.Write("Einstellungen: " + e.Message); }
        _actions = RuleLoader.LoadActions(_paths, Log.Write);
        Macros = RuleLoader.LoadMacros(_paths, Log.Write);
        Templates = Template.Load(_paths, Log.Write);
        _classifier = new(_desktop.ScreenshotRule(Settings), _clock);
        bool shortened;
        lock (_history) shortened = _history.Resize(MaxHistoryEntries);
        if (shortened) SaveHistorySoon();
        StateChanged?.Invoke();
    }

    internal async Task OnChangedAsync()
    {
        await _busy.WaitAsync();
        try
        {
            var snapshot = await _clipboard.ReadAsync();
            var change = _desktop.Describe(snapshot);
            if (change.Source.Any(Settings.GetStrings("ExcludedPrograms"))) snapshot = snapshot with { IsSecret = true };
            Current = snapshot;
            // Content that was there before we started is only displayed, not processed.
            if (_first) { _first = false; return; }
            var kind = _classifier.Classify(change);
            Log.Write($"Zwischenablage: {snapshot.Content}, erkannt als {kind}{(snapshot.IsSecret ? ", vertraulich" : "")}");
            RestartClearTimer(snapshot);
            if (snapshot.IsSecret || kind == ChangeKind.RepeatedScreenshot) return;
            if (Settings.GetBool("EnableHistory")) await RememberAsync(snapshot);
            if (kind == ChangeKind.Screenshot) await RespondToScreenshotAsync();
            else if (kind == ChangeKind.Text) await RunActionsAsync(snapshot.Text ?? "");
        }
        finally
        {
            _busy.Release();
            StateChanged?.Invoke();
        }
    }

    /// <summary>Never awaited: a slow or missing notification service must not hold up the clipboard.</summary>
    private void Notify(string title, string text, Action? onClick = null) =>
        Log.Observe(_desktop.NotifyAsync(title, text, onClick), "Benachrichtigung");

    private async Task RespondToScreenshotAsync()
    {
        var response = ScreenshotResponse.From(Settings);
        if (response.Save) await SaveImageAsync();
        if (response.Editor != EditorOpening.None) await EditImageAsync(response.Editor == EditorOpening.Minimized);
        if (response.Notify)
            Notify("Screenshot erkannt", "Hier klicken zum Bearbeiten", () => Log.Observe(EditImageAsync(), "Editor"));
    }

    private async Task RunActionsAsync(string text)
    {
        var result = text;
        if (Settings.GetBool("EnableActions") && _actions.FirstOrDefault(a => a.Matches(text, _desktop.ActiveWindow)) is { } action)
        {
            Log.Write($"Aktion \"{action.Name}\"");
            var output = await action.Pipeline.RunAsync(text, _variables);
            if (!Equals(output, text))
            {
                _restore = () => _clipboard.SetTextAsync(text);
                await SetAsync(output);
                Notify("Aktion ausgeführt", action.Name + "\nHier klicken, um dies rückgängig zu machen.",
                    () => Log.Observe(RestoreAsync(), "Wiederherstellen"));
            }
            result = output as string ?? text;
        }
        // Some programs set the same text several times per copy.
        var now = _clock.GetUtcNow();
        var repeated = result == _lastCopied.Text && (now - _lastCopied.At < RepeatWindow || _classifier.IsReoffer);
        _lastCopied = (result, now);
        if (!repeated) TextCopied?.Invoke(result);
    }

    private async Task SetAsync(object value)
    {
        if (value is not SKBitmap image) { await _clipboard.SetTextAsync((string)value); return; }
        using (image) await _clipboard.SetImageAsync(image);
    }

    private async Task RememberAsync(ClipboardSnapshot s)
    {
        if (s.Text != null && Settings.GetBool("SkipSecrets") && AccessKeys.IsIn(s.Text))
        {
            Log.Write("Nicht in den Verlauf aufgenommen: enthält Zugangsdaten.");
            return;
        }
        HistoryEntry? entry = null;
        if (s.Text is { Length: > 0 } text)
        {
            var label = string.Join(' ', text.Split((char[]?)null, 12, StringSplitOptions.RemoveEmptyEntries));
            entry = new HistoryEntry(label.Length > 40 ? label[..40] + "…" : label, text, [], null);
        }
        else if (s.Files.Count > 0) entry = new HistoryEntry(s.Files.Count == 1 ? Path.GetFileName(s.Files[0]) : $"{s.Files.Count} Dateien", null, s.Files, null);
        else if (s.Content.HasFlag(ClipboardContent.Image))
        {
            using var image = await _clipboard.GetImageAsync();
            if (image != null) entry = new HistoryEntry($"Bild {image.Width} × {image.Height}", null, [], ImageFile.Encode(image, ".png"));
        }
        if (entry == null) return;
        lock (_history) _history.Add(entry);
        SaveHistorySoon();
    }

    public void ClearHistory()
    {
        lock (_history) _history.ClearRecent();
        SaveHistory(); // at once: whoever clears it wants it gone
        StateChanged?.Invoke();
    }

    public void TogglePin(HistoryEntry entry)
    {
        lock (_history) _history.TogglePin(entry);
        SaveHistorySoon();
        StateChanged?.Invoke();
    }

    public bool CanSaveHistory => _store != null;
    public bool SavesHistory => _store != null && Settings.GetBool("SaveHistory");

    /// <summary>Loads the history of the previous session if the user wants it to be saved.</summary>
    public async Task LoadHistoryAsync()
    {
        if (!SavesHistory || await _store!.OpenAsync() is not { } saved) return;
        lock (_history) _history.Restore(saved.Pinned, saved.Recent);
        StateChanged?.Invoke();
    }

    public async Task SetSaveHistoryAsync(bool save)
    {
        if (_store == null) return;
        if (save)
        {
            // Only switched on if the password store really works.
            if (await _store.OpenAsync() is { } saved) lock (_history) _history.Restore(saved.Pinned, saved.Recent);
            Set("SaveHistory", true);
            SaveHistory();
        }
        else
        {
            Set("SaveHistory", false);
            await _store.DeleteAsync();
        }
    }

    private void SaveHistorySoon() => _saveTimer.Change(TimeSpan.FromSeconds(2), Timeout.InfiniteTimeSpan);

    private void SaveHistory()
    {
        if (!SavesHistory) return;
        HistoryStore.Content content;
        lock (_history) content = new([.. _history.Pinned], [.. _history.Recent]);
        try { _store!.Save(content); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write("Verlauf speichern: " + e.Message); }
    }

    public async Task UseHistoryAsync(HistoryEntry entry)
    {
        if (entry.Text != null) await _clipboard.SetTextAsync(entry.Text);
        else if (entry.Files.Count > 0) await _clipboard.SetFilesAsync(entry.Files);
        else if (entry.Image != null && ImageFile.Decode(entry.Image) is { } image) await SetAsync(image);
    }

    private void RestartClearTimer(ClipboardSnapshot s)
    {
        _clearTimer?.Dispose();
        _clearTimer = null;
        if (!Settings.GetBool("SecurityTimerEnabled") || s.IsOwn || s.Content == ClipboardContent.None) return;
        var delay = TimeSpan.FromSeconds(Math.Max(1, Settings.GetInt("SecurityTimerValue")));
        _clearTimer = _clock.CreateTimer(_ => Log.Observe(_clipboard.ClearAsync(), "Leeren"), null, delay, Timeout.InfiniteTimeSpan);
    }

    // --- Commands ---

    /// <summary>Replaces the clipboard text. Formatting is always lost, as with "Formatierung entfernen".</summary>
    public async Task TransformAsync(Func<string, string> transform)
    {
        if ((await _clipboard.ReadAsync()).Text is not { } text) return;
        _restore = () => _clipboard.SetTextAsync(text);
        await _clipboard.SetTextAsync(transform(text));
    }

    public async Task RunMacroAsync(Macro macro)
    {
        if ((await _clipboard.ReadAsync()).Text is not { } text) return;
        var output = await macro.Pipeline.RunAsync(text, _variables);
        if (Equals(output, text)) return;
        _restore = () => _clipboard.SetTextAsync(text);
        await SetAsync(output);
    }

    public async Task UseTemplateAsync(Template template)
    {
        if (template.Kind == TemplateKind.Image) { await SetAsync(ImageFile.Load(template.Source)); return; }
        var text = await _variables.ExpandAsync(template.ReadText(), (await _clipboard.ReadAsync()).Text);
        if (template.Kind == TemplateKind.Html) await _clipboard.SetHtmlAsync(text);
        else await _clipboard.SetTextAsync(text);
    }

    public bool CanRestore => _restore != null;

    public void Set(string key, object value)
    {
        Settings.Set(key, value);
        NotifyStateChanged();
    }

    public void NotifyStateChanged() => StateChanged?.Invoke();

    public Task RestoreAsync() => _restore?.Invoke() ?? Task.CompletedTask;

    public Task PasteAsync() => _desktop.PasteAsync(Settings.GetBool("AlternativeInsertKeys"));

    public async Task MagicPasteAsync()
    {
        if ((await _clipboard.ReadAsync()).Text is { Length: > 0 } text) await _desktop.TypeAsync(text);
    }

    public async Task EditImageAsync(bool minimized = false) =>
        _ui.OpenEditor(await _clipboard.GetImageAsync() ?? ImageOps.New(800, 600), minimized);

    public async Task<string?> SaveImageAsync()
    {
        using var image = await _clipboard.GetImageAsync();
        if (image == null) return null;
        var path = AppPaths.NewFileName(_paths.PicturesDir, ".png", _clock.GetLocalNow().DateTime);
        ImageFile.Save(image, path);
        Notify("Bild gespeichert", path, () => Shell.Open(_paths.PicturesDir));
        return path;
    }

    /// <summary>Uploads a file and puts the link to it on the clipboard.</summary>
    public async Task UploadAsync(string file)
    {
        var link = await Uploader.UploadAsync(file);
        if (link.Length > 0) await _clipboard.SetTextAsync(link);
        Notify("Hochgeladen", link.Length > 0 ? link + "\nDer Link ist in der Zwischenablage." : Path.GetFileName(file));
    }

    public async Task UploadImageAsync()
    {
        using var image = await _clipboard.GetImageAsync();
        if (image == null) return;
        var folder = Directory.CreateTempSubdirectory("clippy-share-").FullName;
        try
        {
            var file = AppPaths.NewFileName(folder, ".png", _clock.GetLocalNow().DateTime);
            ImageFile.Save(image, file);
            await UploadAsync(file);
        }
        finally { Directory.Delete(folder, true); }
    }

    public async Task SaveImageAndCopyFileAsync()
    {
        if (await SaveImageAsync() is { } path) await _clipboard.SetFilesAsync([path]);
    }

    public async Task ShrinkImageAsync(int max = 2048)
    {
        using var image = await _clipboard.GetImageAsync();
        if (image == null) return;
        var size = ImageOps.FitSize(image.Width, image.Height, max, max);
        await SetAsync(ImageOps.Resize(image, size.Width, size.Height, ResizeMode.Bicubic));
    }

    public async Task FilesToPathsAsync()
    {
        if (await _clipboard.ReadAsync() is { Files: { Count: > 0 } files }) await _clipboard.SetTextAsync(string.Join('\n', files));
    }

    public async Task PathsToFilesAsync()
    {
        var files = StringCollection.SplitLines((await _clipboard.ReadAsync()).Text ?? "").Select(l => l.Trim())
            .Where(l => Path.IsPathRooted(l) && File.Exists(l)).ToList();
        if (files.Count > 0) await _clipboard.SetFilesAsync(files);
    }

    public async Task FilesToTextAsync()
    {
        const long limit = 10 * 1024 * 1024;
        var files = (await _clipboard.ReadAsync()).Files.Where(File.Exists).ToList();
        if (files.Sum(f => new FileInfo(f).Length) > limit) throw new IOException("Die Dateien sind zusammen größer als 10 MB.");
        if (files.Count > 0) await _clipboard.SetTextAsync(string.Concat(files.Select(File.ReadAllText)));
    }

    public async Task FileToImageAsync()
    {
        if ((await _clipboard.ReadAsync()).Files.FirstOrDefault(ImageFile.IsReadable) is { } file) await SetAsync(ImageFile.Load(file));
    }

    /// <summary>Replaces the image on the clipboard with the text it shows.</summary>
    public async Task RecognizeTextAsync(ITextRecognizer recognizer)
    {
        using var image = await _clipboard.GetImageAsync();
        if (image == null) return;
        var text = (await recognizer.RecognizeAsync(image)).ToString();
        if (text.Length == 0) { Notify("Kein Text erkannt", "Die Zwischenablage bleibt unverändert."); return; }
        await ReplaceImageAsync(image, text);
        Notify("Text aus Bild kopiert", TextTools.Describe(text));
    }

    /// <summary>Replaces the image on the clipboard with the content of its QR codes. Links are only shown, never opened.</summary>
    public async Task ReadQrCodeAsync()
    {
        using var image = await _clipboard.GetImageAsync();
        if (image == null) return;
        var text = string.Join('\n', await Task.Run(() => QrCode.Read(image)));
        if (text.Length == 0) { Notify("Kein QR-Code gefunden", "Die Zwischenablage bleibt unverändert."); return; }
        await ReplaceImageAsync(image, text);
        Notify("QR-Code gelesen", text.Length > 200 ? text[..200] + "…" : text);
    }

    public async Task CreateQrCodeAsync()
    {
        if ((await _clipboard.ReadAsync()).Text is not { Length: > 0 } text) return;
        var code = QrCode.Create(text);
        _restore = () => _clipboard.SetTextAsync(text);
        await SetAsync(code);
    }

    private async Task ReplaceImageAsync(SKBitmap image, string text)
    {
        var original = ImageFile.Encode(image, ".png");
        _restore = async () => { if (ImageFile.Decode(original) is { } i) await SetAsync(i); };
        await _clipboard.SetTextAsync(text);
    }

    public Task ClearAsync() => _clipboard.ClearAsync();

    public void Dispose()
    {
        _clearTimer?.Dispose();
        _saveTimer.Dispose();
        SaveHistory();
    }
}
