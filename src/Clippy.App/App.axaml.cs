using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Avalonia.Threading;
using Clippy.App.Editor;
using Clippy.App.Platform;
using Clippy.App.Windows;
using Clippy.Core.Config;
using SkiaSharp;

namespace Clippy.App;

/// <summary>The platform services Clippy runs on. A Windows version only needs to provide different ones.</summary>
public sealed record PlatformServices(ISystemClipboard Clipboard, IDesktop Desktop, AppPaths Paths, ISecretStore Secrets, Action Start);

/// <summary>Connects controller, tray icon and windows.</summary>
public class ClippyApp(PlatformServices? services) : Application, IClippyUi, IMenuWindows
{
    private readonly Dictionary<Type, Window> _single = [];
    /// <summary>Stays when the collector window is closed, until Clippy ends.</summary>
    private readonly System.Collections.ObjectModel.ObservableCollection<CollectedText> _collected = [];
    private ClippyController _controller = null!;
    private MenuModel _menu = null!;
    private Tesseract _recognizer = null!;
    private readonly Updater _updater = new();
    private TrayIcon? _tray;
    private bool _trayUpdatePending;
    private IClassicDesktopStyleApplicationLifetime _lifetime = null!;

    public ClippyApp() : this(null) { }

    private PlatformServices Services => services!;

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (services != null && ApplicationLifetime is IClassicDesktopStyleApplicationLifetime lifetime) Start(lifetime);
        base.OnFrameworkInitializationCompleted();
    }

    private void Start(IClassicDesktopStyleApplicationLifetime lifetime)
    {
        _lifetime = lifetime;
        lifetime.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        var paths = Services.Paths;
        FirstRun.CreateExamples(paths);
        _controller = new ClippyController(Services.Clipboard, Services.Desktop, this, new Settings(paths.ConfigFile("clippy.settings")), paths,
            store: new HistoryStore(Path.Combine(paths.ConfigDir, ".history"), Services.Secrets));
        _recognizer = new Tesseract(() => _controller.Settings.GetString("OcrLanguages"));
        _menu = new MenuModel(_controller, this, paths.ConfigDir, paths.PicturesDir, _recognizer);
        ApplyTheme();

        _tray = new TrayIcon { ToolTipText = "Clippy", Menu = [] };
        _tray.Clicked += (_, _) => ShowQuickMenu();
        TrayIcon.SetIcons(this, [_tray]);
        UpdateTray();

        _controller.StateChanged += QueueTrayUpdate;
        Services.Desktop.HotkeyPressed += key => Dispatcher.UIThread.Post(() => OnHotkey(key));
        var watcher = new ConfigWatcher(paths, () => { _controller.ReloadAll(); Dispatcher.UIThread.Post(ApplyTheme); });
        var updates = new UpdateSchedule(Path.Combine(paths.ConfigDir, ".last-update-check"),
            () => _updater.IsConfigured && _controller.Settings.GetBool("CheckForUpdates"), AnnounceUpdateAsync);
        updates.Start();
        lifetime.Exit += (_, _) => { updates.Dispose(); watcher.Dispose(); _controller.Dispose(); };
        Execute(_controller.LoadHistoryAsync);
        Services.Start();
        HandleArguments(lifetime.Args ?? []);
    }

    /// <summary>Handles our own arguments and those of further instances.</summary>
    public void HandleArguments(string[] args)
    {
        foreach (var arg in args)
            switch (arg)
            {
                case "--menu": ShowQuickMenu(); break;
                case "--update-failed":
                    Log.Observe(Services.Desktop.NotifyAsync("Update fehlgeschlagen", "Die neue Version ist nicht gestartet. Clippy läuft mit der bisherigen weiter."), "Updates");
                    break;
                case "--edit": Execute(() => _controller.EditImageAsync()); break;
                default: OpenImage(arg); break;
            }
    }

    private async Task AnnounceUpdateAsync()
    {
        if (await _updater.CheckAsync() is not { } update) return;
        await Services.Desktop.NotifyAsync($"Clippy {update.Version} ist verfügbar", "Hier klicken, um das Update anzusehen.",
            () => Dispatcher.UIThread.Post(((IMenuWindows)this).OpenUpdates));
    }

    // --- Tray ---

    private void QueueTrayUpdate()
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (_trayUpdatePending) return;
            _trayUpdatePending = true;
            Dispatcher.UIThread.Post(() => { _trayUpdatePending = false; UpdateTray(); }, DispatcherPriority.Background);
        });
    }

    private void UpdateTray()
    {
        _tray!.Icon = Icons.WindowIcon(_controller.Settings.GetBool("ShowContentIcon") ? _controller.Current.Content : default);
        var items = _tray.Menu!.Items;
        items.Clear();
        foreach (var entry in _menu.TrayMenu()) items.Add(Native(entry));
    }

    private NativeMenuItemBase Native(MenuEntry entry)
    {
        if (entry.IsSeparator) return new NativeMenuItemSeparator();
        var item = new NativeMenuItem(entry.Header.Replace("_", "__")) { IsEnabled = entry.Enabled };
        if (entry.Checked is { } isChecked) (item.ToggleType, item.IsChecked) = (MenuItemToggleType.CheckBox, isChecked);
        if (entry.Children is { Count: > 0 } children)
        {
            item.Menu = [];
            foreach (var child in children) item.Menu.Items.Add(Native(child));
        }
        if (entry.Run is { } run) item.Click += (_, _) => Execute(run);
        return item;
    }

    /// <summary>Runs a command the user asked for; failures are shown instead of being swallowed.</summary>
    private async void Execute(Func<Task> command)
    {
        try { await command(); }
        catch (OperationCanceledException e) { Log.Write(e.Message); }
        catch (Exception e)
        {
            Log.Write(e.ToString());
            Log.Observe(Services.Desktop.NotifyAsync("Das hat nicht geklappt", e.Message), "Benachrichtigung");
        }
    }

    // --- Hotkeys ---

    private void OnHotkey(Hotkey key)
    {
        switch (key)
        {
            case Hotkey.QuickMenu: ShowQuickMenu(); break;
            case Hotkey.PastePlain: Execute(async () => { await _controller.TransformAsync(s => s); await _controller.PasteAsync(); }); break;
            case Hotkey.MagicPaste: Execute(_controller.MagicPasteAsync); break;
        }
    }

    private void ShowQuickMenu() => ShowCommands("Schnellmenü - Clippy", _menu.QuickMenu);

    private void ShowCommands(string title, Func<IReadOnlyList<MenuEntry>> load) =>
        new QuickMenuWindow(title, load, entry => Execute(async () =>
        {
            await entry.Run!();
            if (!entry.Pastes || !_controller.Settings.GetBool("InstantInsert")) return;
            await Task.Delay(200); // the previous window needs the focus back first
            await _controller.PasteAsync();
        })).Show();

    // --- Windows ---

    void IClippyUi.OpenEditor(SKBitmap image, bool minimized) => Dispatcher.UIThread.Post(() =>
    {
        var window = NewEditor();
        window.ShowImage(image);
        if (minimized) ShowMinimized(window);
        else { window.Show(); window.Activate(); }
    });

    Task<string?> IClippyUi.PickDateTimeAsync(string format) => Dispatcher.UIThread.InvokeAsync(() => new DateTimeWindow(format).AskAsync());

    private EditorWindow NewEditor() => new(Services.Clipboard, _controller.Settings, Services.Paths, _recognizer);

    /// <summary>The window waits in the taskbar and disappears by itself if nobody opens it.</summary>
    private void ShowMinimized(Window window)
    {
        window.WindowState = WindowState.Minimized;
        window.ShowActivated = false;
        window.Show();
        var seconds = _controller.Settings.GetInt("MinimizedScreenshotTimer");
        if (seconds <= 0) return;
        DispatcherTimer.RunOnce(() => { if (window.WindowState == WindowState.Minimized) window.Close(); }, TimeSpan.FromSeconds(seconds));
    }

    private void OpenImage(string path)
    {
        var window = NewEditor();
        window.Show();
        window.OpenFile(Path.GetFullPath(path));
    }

    private void ShowSingle<T>(Func<T> create) where T : Window
    {
        if (!_single.TryGetValue(typeof(T), out var window))
        {
            window = _single[typeof(T)] = create();
            window.Closed += (_, _) => _single.Remove(typeof(T));
            window.Show();
        }
        window.Activate();
    }

    public void OpenTextEditor(string? text = null)
    {
        ShowSingle(() => new TextEditorWindow(Services.Clipboard, _controller.Settings, Services.Paths, text == null));
        if (text != null) ((TextEditorWindow)_single[typeof(TextEditorWindow)]).SetText(text);
    }

    void IMenuWindows.OpenCollector() => ShowSingle(() => new CollectorWindow(_controller, Services.Clipboard, _collected, Services.Paths, text => OpenTextEditor(text)));
    void IMenuWindows.OpenThumbnails() => ShowSingle(() => new ThumbnailsWindow(Services.Paths.PicturesDir, Services.Clipboard, OpenImage,
        path => { ((IMenuWindows)this).OpenGuide(); ((GuideWindow)_single[typeof(GuideWindow)]).AddFile(path); },
        _controller.Uploader.Destination, path => Execute(() => _controller.UploadAsync(path))));
    void IMenuWindows.OpenGuide() => ShowSingle(() => new GuideWindow(Services.Clipboard, Services.Paths));
    void IMenuWindows.OpenSettings() => ShowSingle(() => new SettingsWindow(_controller, Services.Desktop, _updater.IsConfigured, ApplyTheme, () => Shell.Open(Services.Paths.ConfigDir)));
    void IMenuWindows.OpenAbout() => ShowSingle(() => new AboutWindow(Services.Clipboard));
    void IMenuWindows.OpenRules() => ShowSingle(() => new RulesWindow(Services.Paths, _controller.Current.IsSecret ? null : _controller.Current.Text));
    void IMenuWindows.OpenDebug() => ShowSingle(() => new DebugWindow(Services.Desktop));
    bool IMenuWindows.CanCheckForUpdates => _updater.IsConfigured;
    void IMenuWindows.OpenUpdates() => ShowSingle(() => new UpdateWindow(_updater, () =>
    {
        _updater.RestartAfterExit();
        _lifetime.Shutdown();
    }));
    void IMenuWindows.OpenTemplates() => ShowCommands("Vorlagen - Clippy", () => _menu.TemplateEntries);
    void IMenuWindows.Exit() => _lifetime.Shutdown();

    void IMenuWindows.OpenImageFile()
    {
        var window = NewEditor();
        window.Show();
        Execute(async () =>
        {
            var files = await window.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { FileTypeFilter = [FilePickerFileTypes.ImageAll] });
            if (files.Count == 0 || files[0].TryGetLocalPath() is not { } path || !window.OpenFile(path)) window.Close();
        });
    }

    public void ApplyTheme() => RequestedThemeVariant =
        _controller.Settings.GetBool("ForceDarkMode") ? ThemeVariant.Dark
        : _controller.Settings.GetBool("ForceLightMode") ? ThemeVariant.Light
        : ThemeVariant.Default;
}
