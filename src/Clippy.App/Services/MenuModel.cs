using Clippy.Core.Capture;
using Clippy.Core.Text;

namespace Clippy.App;

/// <summary>One menu entry, independent of whether the tray or the quick menu shows it.</summary>
/// <param name="Pastes">The result is meant to be pasted right away when chosen from the quick menu.</param>
public sealed record MenuEntry(string Header, Func<Task>? Run = null, IReadOnlyList<MenuEntry>? Children = null,
    bool? Checked = null, bool Enabled = true, bool Pastes = false, string? Preview = null,
    byte[]? PreviewImage = null, PinState? Pin = null)
{
    public static readonly MenuEntry Separator = new("-");
    public bool IsSeparator => ReferenceEquals(this, Separator);
}

/// <param name="Item">Identifies the entry after the menu was rebuilt.</param>
public sealed record PinState(object Item, bool IsPinned, Action Toggle);

/// <summary>Windows that can be opened from the menu.</summary>
public interface IMenuWindows
{
    /// <param name="text">Null for the text on the clipboard.</param>
    void OpenTextEditor(string? text = null);
    void OpenCollector();
    void OpenTemplates();
    void OpenThumbnails();
    void OpenGuide();
    void OpenSettings();
    void OpenAbout();
    void OpenRules();
    void OpenDebug();
    bool CanCheckForUpdates { get; }
    void OpenUpdates();
    void OpenImageFile();
    void ApplyTheme();
    void Exit();
}

public sealed class MenuModel(ClippyController controller, IMenuWindows windows, string configDir, string picturesDir, ITextRecognizer recognizer)
{
    private bool Has(ClipboardContent c) => controller.Current.Content.HasFlag(c);

    private MenuEntry PlainText => new("Formatierung entfernen", () => controller.TransformAsync(s => s), Enabled: Has(ClipboardContent.Text), Pastes: true);

    private MenuEntry ImageText => new("Text aus Bild kopieren", () => controller.RecognizeTextAsync(recognizer), Enabled: Has(ClipboardContent.Image), Pastes: true);

    private MenuEntry ReadQrCode => new("QR-Code aus Bild lesen", controller.ReadQrCodeAsync, Enabled: Has(ClipboardContent.Image), Pastes: true);
    private MenuEntry CreateQrCode => new("QR-Code aus Text erzeugen", controller.CreateQrCodeAsync, Enabled: Has(ClipboardContent.Text), Pastes: true);

    /// <summary>What fits the current text; the preview shows the result, but not for passwords.</summary>
    private IReadOnlyList<MenuEntry> Suggestions => TextSuggestions.For(controller.Current.Text)
        .Select(s => new MenuEntry(s.Name, () => controller.TransformAsync(_ => s.Result), Pastes: true,
            Preview: controller.Current.IsSecret ? null : s.Result)).ToList();

    private MenuEntry AllSettings => Window("Alle Einstellungen…", windows.OpenSettings);

    private IReadOnlyList<MenuEntry> TextEntries(TextGroup? group = null) => TextFunctions.All.Where(f => group == null || f.Group == group)
        .Select(f => new MenuEntry(f.Name, () => controller.TransformAsync(f.Run), Enabled: Has(ClipboardContent.Text), Pastes: true)).ToList();

    private IReadOnlyList<MenuEntry> MacroEntries => controller.Macros.Where(m => !m.Hidden)
        .Select(m => m.IsSpacer ? MenuEntry.Separator
            : new MenuEntry(m.Name, () => controller.RunMacroAsync(m), Enabled: Has(ClipboardContent.Text), Pastes: true)).ToList();

    public IReadOnlyList<MenuEntry> TemplateEntries => controller.Templates
        .Select(t => new MenuEntry(t.Name, () => controller.UseTemplateAsync(t), Pastes: true, Preview: t.Source)).ToList();

    private IReadOnlyList<MenuEntry> PinnedEntries => controller.PinnedHistory.Select(h => HistoryItem(h, true)).ToList();
    private IReadOnlyList<MenuEntry> HistoryEntries => controller.History.Select(h => HistoryItem(h, false)).ToList();

    private MenuEntry HistoryItem(HistoryEntry h, bool pinned) => new(h.Label, () => controller.UseHistoryAsync(h), Pastes: true,
        Preview: h.Text ?? string.Join('\n', h.Files), PreviewImage: h.Image, Pin: new PinState(h, pinned, () => controller.TogglePin(h)));

    private IReadOnlyList<MenuEntry> HistoryMenu()
    {
        var (pinned, recent) = (PinnedEntries, HistoryEntries);
        var menu = new List<MenuEntry>(pinned);
        if (pinned.Count > 0 && recent.Count > 0) menu.Add(MenuEntry.Separator);
        menu.AddRange(recent);
        if (recent.Count > 0)
            menu.AddRange([MenuEntry.Separator, Window(pinned.Count > 0 ? "Verlauf leeren (Angepinntes bleibt)" : "Verlauf leeren", controller.ClearHistory)]);
        return menu;
    }

    private IReadOnlyList<MenuEntry> FileEntries =>
    [
        new("Dateien zu Pfaden", controller.FilesToPathsAsync, Enabled: Has(ClipboardContent.Files), Pastes: true),
        new("Pfade zu Dateien", controller.PathsToFilesAsync, Enabled: Has(ClipboardContent.Text), Pastes: true),
        new("Datei als Text kopieren", controller.FilesToTextAsync, Enabled: Has(ClipboardContent.Files), Pastes: true),
        new("Bilddatei als Bild kopieren", controller.FileToImageAsync, Enabled: Has(ClipboardContent.Files), Pastes: true),
    ];

    private IReadOnlyList<MenuEntry> ImageEntries =>
    [
        new("Bild speichern", controller.SaveImageAsync, Enabled: Has(ClipboardContent.Image)),
        new("Bild speichern und Datei kopieren", controller.SaveImageAndCopyFileAsync, Enabled: Has(ClipboardContent.Image)),
        new("Für Web verkleinern", () => controller.ShrinkImageAsync(), Enabled: Has(ClipboardContent.Image)),
        new(controller.Uploader.Destination is { } target ? $"Hochladen ({target})" : "Hochladen (nicht eingerichtet)",
            controller.UploadImageAsync, Enabled: Has(ClipboardContent.Image) && controller.Uploader.Destination != null),
        new("Per E-Mail versenden…", async () => { if (await controller.SaveImageAsync() is { } f) Shell.SendByMail(f); }, Enabled: Has(ClipboardContent.Image) && Shell.CanSendMail),
        new("In externem Programm öffnen…", async () =>
        {
            if (await controller.SaveImageAsync() is { } f) Shell.OpenWith(controller.Settings.GetString("ExternalSoftwarePath"), f);
        }, Enabled: Has(ClipboardContent.Image)),
        Window("Bilddatei öffnen…", windows.OpenImageFile),
    ];

    /// <summary>Everything that can be searched in the quick menu, most likely wanted first.</summary>
    public IReadOnlyList<MenuEntry> QuickMenu()
    {
        var all = new List<MenuEntry>([.. Suggestions, PlainText, ImageText, ReadQrCode, CreateQrCode]);
        all.AddRange(TextEntries());
        AddGroup("Makro", MacroEntries);
        AddGroup("Vorlage", TemplateEntries);
        AddGroup("Angepinnt", PinnedEntries);
        AddGroup("Verlauf", HistoryEntries);
        AddGroup("Datei", FileEntries);
        // Everything else from the tray menu, because not every desktop shows a tray icon.
        all.AddRange(TrayMenu().Where(e => e.Children == null && all.All(a => a.Header != e.Header)));
        AddGroup("Bild", ImageEntries);
        all.Add(AllSettings);
        return all.Where(e => e is { IsSeparator: false, Enabled: true }).ToList();

        void AddGroup(string group, IEnumerable<MenuEntry> entries) =>
            all.AddRange(entries.Select(e => e.IsSeparator ? e : e with { Header = $"{group}: {e.Header}" }));
    }

    public IReadOnlyList<MenuEntry> TrayMenu()
    {
        var suggestions = Suggestions;
        return
        [
            .. suggestions,
            .. suggestions.Count > 0 ? [MenuEntry.Separator] : Array.Empty<MenuEntry>(),
            PlainText,
            new("Wiederherstellen", controller.RestoreAsync, Enabled: controller.CanRestore),
            new("Leeren", controller.ClearAsync, Enabled: controller.Current.Content != ClipboardContent.None),
            MenuEntry.Separator,
            new("Textfunktionen", Children:
            [
                .. TextEntries(TextGroup.Case), MenuEntry.Separator,
                new("Unicode-Schriften", Children: TextEntries(TextGroup.Unicode)),
                new("Zeilen", Children: TextEntries(TextGroup.Lines)),
                new("Kodieren", Children: TextEntries(TextGroup.Encoding)),
            ]),
            Submenu("Makros", MacroEntries),
            Submenu("Vorlagen", [.. TemplateEntries, MenuEntry.Separator, Window("Vorlagenfenster…", windows.OpenTemplates)]),
            Submenu("Verlauf", HistoryMenu()),
            new("Dateioptionen", Children: FileEntries),
            Window("Texteditor…", () => windows.OpenTextEditor()),
            Window("String Collector…", windows.OpenCollector),
            CreateQrCode,
            new("Magic Paste", MagicPasteFromTrayAsync, Enabled: Has(ClipboardContent.Text)),
            MenuEntry.Separator,
            new("Bild bearbeiten…", () => controller.EditImageAsync()),
            ImageText,
            ReadQrCode,
            new("Bildfunktionen", Children: ImageEntries),
            Window("Screenshotübersicht…", windows.OpenThumbnails),
            Window("Anleitung erstellen…", windows.OpenGuide),
            Window("Screenshotordner öffnen", () => Shell.Open(picturesDir)),
            MenuEntry.Separator,
            new("Einstellungen", Children: SettingsEntries()),
            Window("Debugfenster…", windows.OpenDebug),
            Window("Nach Updates suchen…", windows.OpenUpdates) with { Enabled = windows.CanCheckForUpdates },
            Window("Über Clippy…", windows.OpenAbout),
            Window("Clippy beenden", windows.Exit),
        ];
    }

    private IReadOnlyList<MenuEntry> SettingsEntries() =>
    [
        AllSettings,
        MenuEntry.Separator,
        Toggle("Aktionen ausführen", "EnableActions"),
        Toggle("Verlauf führen", "EnableHistory"),
        new("Verlauf verschlüsselt speichern", () => controller.SetSaveHistoryAsync(!controller.SavesHistory), Checked: controller.SavesHistory, Enabled: controller.CanSaveHistory),
        Toggle($"Zwischenablage nach {controller.Settings.GetInt("SecurityTimerValue")} s leeren", "SecurityTimerEnabled"),
        MenuEntry.Separator,
        Toggle("Bei Screenshots benachrichtigen", "NotifyScreenshot"),
        Toggle("Screenshots automatisch speichern", "AutoSaveScreenshots"),
        Toggle("Screenshots sofort bearbeiten", "AutoEditScreenshots"),
        Toggle("Editor bei Screenshots minimiert öffnen", "OpenWindowMinimizedOnScreenshot"),
        MenuEntry.Separator,
        Toggle("Aus dem Schnellmenü direkt einfügen", "InstantInsert"),
        Toggle("Mit Umschalt+Einfg statt Strg+V einfügen", "AlternativeInsertKeys"),
        MenuEntry.Separator,
        Toggle("Täglich nach Updates suchen", "CheckForUpdates"),
        MenuEntry.Separator,
        Theme("Dunkles Design", "ForceDarkMode", "ForceLightMode"),
        Theme("Helles Design", "ForceLightMode", "ForceDarkMode"),
        new("Bei der Anmeldung starten", () => { Autostart.Set(!Autostart.IsEnabled); controller.NotifyStateChanged(); return Task.CompletedTask; }, Checked: Autostart.IsEnabled),
        MenuEntry.Separator,
        Window("Aktionen und Makros bearbeiten…", windows.OpenRules),
        Window("Konfigurationsordner öffnen", () => Shell.Open(configDir)),
        Window("Konfiguration neu laden", controller.ReloadAll),
    ];

    private MenuEntry Toggle(string header, string key)
    {
        var value = controller.Settings.GetBool(key);
        return new(header, () => { controller.Set(key, !value); return Task.CompletedTask; }, Checked: value);
    }

    private MenuEntry Theme(string header, string key, string opposite)
    {
        var value = controller.Settings.GetBool(key);
        return new(header, () =>
        {
            if (!value) controller.Set(opposite, false);
            controller.Set(key, !value);
            windows.ApplyTheme();
            return Task.CompletedTask;
        }, Checked: value);
    }

    private async Task MagicPasteFromTrayAsync()
    {
        await Task.Delay(400); // give the focus back to the previous window
        await controller.MagicPasteAsync();
    }

    private static MenuEntry Submenu(string header, IReadOnlyList<MenuEntry> children) => new(header, Children: children, Enabled: children.Count > 0);
    private static MenuEntry Window(string header, Action open) => new(header, () => { open(); return Task.CompletedTask; });
}
