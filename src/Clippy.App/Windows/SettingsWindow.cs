using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Clippy.App.Platform;
using static Clippy.App.Windows.Controls;

namespace Clippy.App.Windows;

/// <summary>Shows all settings. Every change applies at once, texts when leaving the field.</summary>
public sealed class SettingsWindow : Window
{
    private readonly ClippyController _controller;
    private readonly Dictionary<string, Control> _fields = [];
    private readonly List<Action> _load = [], _commit = [];
    private readonly TextBlock _status = new() { Margin = new Thickness(12, 6), TextWrapping = TextWrapping.Wrap };
    private bool _loading;

    public SettingsWindow(ClippyController controller, IDesktop desktop, bool canUpdate, Action applyTheme, Action openFolder)
    {
        _controller = controller;
        Title = "Einstellungen - Clippy";
        Icon = Icons.WindowIcon();
        (Width, Height, MinWidth, MinHeight) = (780, 600, 520, 320);

        var pages = new TabControl
        {
            TabStripPlacement = Dock.Left,
            ItemsSource = new[]
            {
                Page("Allgemein",
                [
                    Switch("Autostart", "Bei der Anmeldung starten", () => Autostart.IsEnabled, on => { Autostart.Set(on); controller.NotifyStateChanged(); return Task.CompletedTask; }),
                    Check("CheckForUpdates", "Täglich nach Updates suchen", enabled: canUpdate),
                    Labeled("Design", ThemeChoice(applyTheme)),
                    Check("ShowContentIcon", "Symbol im Systembereich zeigt, was in der Zwischenablage ist"),
                    Heading("Einfügen"),
                    Check("InstantInsert", "Aus dem Schnellmenü direkt einfügen"),
                    Check("AlternativeInsertKeys", "Mit Umschalt+Einfg statt Strg+V einfügen"),
                    Heading("Regeln und Dateien"),
                    Check("EnableActions", "Aktionen ausführen"),
                    Button("Konfigurationsordner öffnen", openFolder),
                    .. desktop.Options.SelectMany(o => new Control[] { Heading("Dieser Desktop"), Switch(o.Name, o.Name, o.IsOn, o.SetAsync), Hint(o.Explanation) }),
                ]),
                Page("Verlauf",
                    Check("EnableHistory", "Verlauf führen"),
                    Labeled("Einträge", Number("MaxHistoryEntries", 1, 200)),
                    Switch("SaveHistory", "Verschlüsselt speichern, damit er einen Neustart übersteht", () => controller.SavesHistory, controller.SetSaveHistoryAsync, controller.CanSaveHistory),
                    Heading("Vertrauliches"),
                    Hint("Was Passwortmanager als vertraulich markieren, kommt nie in den Verlauf."),
                    Check("SkipSecrets", "Zugangsdaten wie API-Schlüssel, private Schlüssel und Tokens weglassen"),
                    Hint("Aus diesen Programmen nichts merken, sammeln oder verarbeiten (ein Name je Zeile):"),
                    Programs("ExcludedPrograms", desktop),
                    Heading("Automatisch leeren"),
                    Check("SecurityTimerEnabled", "Zwischenablage nach einiger Zeit leeren"),
                    Labeled("Sekunden", Number("SecurityTimerValue", 1, 86400))),
                Page("Screenshots",
                [
                    Check("NotifyScreenshot", "Benachrichtigen"),
                    Check("AutoSaveScreenshots", "Automatisch speichern"),
                    Check("AutoEditScreenshots", "Sofort bearbeiten", changed: on =>
                    {
                        // The original version had a second switch with the same effect.
                        if (!on && controller.Settings.GetBool("AutoEditSnipAndSketch")) controller.Set("AutoEditSnipAndSketch", false);
                    }),
                    Check("OpenWindowMinimizedOnScreenshot", "Editor minimiert öffnen"),
                    Labeled("Minimierten Editor schließen nach Sekunden (0 = nie)", Number("MinimizedScreenshotTimer", 0, 3600)),
                    Heading("Erkennung"),
                    Hint("Bilder aus diesen Programmen gelten immer als Screenshot (ein Name je Zeile):"),
                    Programs("ScreenshotEnableProcess", desktop),
                    .. (OperatingSystem.IsWindows() ? new Control[]
                    {
                        Hint("Bilder aus diesen Programmen gelten nicht als Ausschnitt des Snipping Tools:"),
                        Programs("ScreenshotForegroundProcessBlacklist", desktop),
                    } : []),
                ]),
                Page("Bildeditor",
                    Check("AutoCopyToClipboard", "Nach dem Bearbeiten automatisch kopieren"),
                    Labeled("Pixelgröße beim Verpixeln", Number("PixelateSize", 1, 100)),
                    Labeled("Stärke beim Weichzeichnen", Number("BlurRadius", 1, 100)),
                    Check("DrawCutLines", "Trennlinien beim Ausschneiden"), Check("DrawScissors", "Scherensymbol"),
                    Heading("Lupe"),
                    Check("ShowMagnifier", "Lupe anzeigen"),
                    Labeled("Ausschnitt in Pixeln", Number("MagnifierSize", 4, 128)), Labeled("Vergrößerung", Number("MagnifierPixelSize", 1, 32)),
                    Heading("Programme"),
                    Labeled("Sprachen der Texterkennung", Text("OcrLanguages", "deu+eng")),
                    Labeled("Externes Bildprogramm", File("ExternalSoftwarePath"))),
                Page("Hochladen",
                    Hint("Über SFTP mit den Schlüsseln und bekannten Servern aus ~/.ssh:"),
                    Labeled("Ziel", Text("UploadTarget", "benutzer@server:/var/www/bilder")),
                    Labeled("Adresse im Web", Text("UploadUrl", "https://example.org/bilder")),
                    Heading("Oder mit einem eigenen Programm"),
                    Hint("Es bekommt den Dateinamen und gibt den Link aus. Ist es eingetragen, wird das SFTP-Ziel nicht benutzt."),
                    Labeled("Programm", File("UploadScript"))),
            },
        };
        var root = new DockPanel();
        DockPanel.SetDock(_status, Dock.Bottom);
        root.Children.AddRange([_status, pages]);
        Content = root;

        Reload();
        controller.StateChanged += OnStateChanged; // the tray menu and the settings file can change the same values
        Closing += (_, _) => _commit.ForEach(c => c());
        Closed += (_, _) => controller.StateChanged -= OnStateChanged;

        void OnStateChanged() => Dispatcher.UIThread.Post(Reload);
    }

    internal T Field<T>(string key) where T : Control => (T)_fields[key];
    internal string Status => _status.Text ?? "";

    private void Reload()
    {
        _loading = true;
        try { _load.ForEach(l => l()); }
        finally { _loading = false; }
    }

    // --- Fields ---

    private CheckBox Check(string key, string text, bool enabled = true, Action<bool>? changed = null) =>
        Switch(key, text, () => _controller.Settings.GetBool(key), on => { _controller.Set(key, on); changed?.Invoke(on); return Task.CompletedTask; }, enabled);

    private CheckBox Switch(string key, string text, Func<bool> read, Func<bool, Task> write, bool enabled = true)
    {
        var box = new CheckBox { Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap }, IsEnabled = enabled };
        _load.Add(() => box.IsChecked = read());
        box.IsCheckedChanged += (_, _) => { if (!_loading) Apply(() => write(On(box))); };
        _fields[key] = box;
        return box;
    }

    private NumericUpDown Number(string key, int min, int max)
    {
        var box = new NumericUpDown { Minimum = min, Maximum = max, FormatString = "0", ParsingNumberStyle = System.Globalization.NumberStyles.Integer, Width = 150, HorizontalAlignment = HorizontalAlignment.Left };
        _load.Add(() => { if (!box.IsKeyboardFocusWithin) box.Value = Math.Clamp(_controller.Settings.GetInt(key), min, max); });
        box.ValueChanged += (_, e) => { if (!_loading && e.NewValue is { } value) Apply(() => _controller.Set(key, (int)value)); };
        _fields[key] = box;
        return box;
    }

    private TextBox Text(string key, string placeholder) =>
        TextField(key, new TextBox { PlaceholderText = placeholder }, () => _controller.Settings.GetString(key) ?? "", text => _controller.Set(key, text.Trim()));

    private TextBox TextField(string key, TextBox box, Func<string> read, Action<string> write)
    {
        _load.Add(() => { if (!box.IsKeyboardFocusWithin) box.Text = read(); });
        _commit.Add(Commit);
        box.LostFocus += (_, _) => Commit();
        if (!box.AcceptsReturn) box.KeyDown += (_, e) => { if (e.Key == Key.Enter) Commit(); };
        _fields[key] = box;
        return box;

        void Commit()
        {
            if ((box.Text ?? "") != read()) Apply(() => write(box.Text ?? ""));
        }
    }

    private DockPanel File(string key)
    {
        var box = Text(key, "");
        var pick = Button("…", () => Apply(async () =>
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions());
            if (files.Count == 0 || files[0].TryGetLocalPath() is not { } path) return;
            _controller.Set(key, path);
            box.Text = path;
        }), "Datei auswählen");
        DockPanel.SetDock(pick, Dock.Right);
        return new DockPanel { HorizontalSpacing = 4, Children = { pick, box } };
    }

    private StackPanel Programs(string key, IDesktop desktop)
    {
        var box = TextField(key, new TextBox { AcceptsReturn = true, MinHeight = 64, MaxHeight = 140 },
            () => string.Join('\n', _controller.Settings.GetStrings(key)), text => Set(Names(text)));
        var add = Button("", () =>
        {
            if (desktop.ActiveWindow.ProcessName is not { Length: > 0 } name) return;
            box.Text = string.Join('\n', Names(box.Text + "\n" + name));
            Set(Names(box.Text));
        }, "Zum gewünschten Programm wechseln und hierher zurückkommen");
        add.HorizontalAlignment = HorizontalAlignment.Left;
        // Clippy's own windows do not count, so this is the program that was used before.
        Activated += (_, _) => ShowProgram();
        _load.Add(ShowProgram);
        return new StackPanel { Spacing = 4, Children = { box, add } };

        void Set(List<string> names) => _controller.Set(key, names.ToList<object?>());
        void ShowProgram()
        {
            var name = desktop.ActiveWindow.ProcessName;
            add.IsEnabled = !string.IsNullOrEmpty(name);
            add.Content = add.IsEnabled ? $"Zuletzt benutztes Programm hinzufügen: {name}" : "Zuletzt benutztes Programm unbekannt";
        }
        static List<string> Names(string? text) =>
            [.. (text ?? "").Split(['\n', '\r', ',', ';'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    private ComboBox ThemeChoice(Action apply)
    {
        var box = new ComboBox { ItemsSource = new[] { "Wie das System", "Hell", "Dunkel" }, MinWidth = 180 };
        _load.Add(() => box.SelectedIndex = _controller.Settings.GetBool("ForceDarkMode") ? 2 : _controller.Settings.GetBool("ForceLightMode") ? 1 : 0);
        box.SelectionChanged += (_, _) =>
        {
            if (_loading) return;
            var chosen = box.SelectedIndex; // the first change reloads the fields
            Apply(() =>
            {
                _controller.Set("ForceLightMode", chosen == 1);
                _controller.Set("ForceDarkMode", chosen == 2);
                apply();
            });
        };
        _fields["Theme"] = box;
        return box;
    }

    private void Apply(Action change) => Apply(() => { change(); return Task.CompletedTask; });

    private async void Apply(Func<Task> change)
    {
        try
        {
            _status.Text = "";
            await change();
        }
        catch (Exception e)
        {
            Log.Write("Einstellungen: " + e);
            _status.Text = "Das hat nicht geklappt: " + e.Message;
            Reload(); // show what really applies
        }
    }

    // --- Layout ---

    private static TabItem Page(string title, params Control[] rows)
    {
        var panel = new StackPanel { Spacing = 8, Margin = new Thickness(16, 8, 20, 16) };
        panel.Children.AddRange(rows);
        return new TabItem { Header = title, FontSize = 16, Content = new ScrollViewer { Content = panel, FontSize = 14 } };
    }

    private static TextBlock Heading(string text) => new() { Text = text, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 12, 0, 0) };
    private static TextBlock Hint(string text) => new() { Text = text, Opacity = .75, TextWrapping = TextWrapping.Wrap };

    private static Grid Labeled(string label, Control field)
    {
        Grid.SetColumn(field, 1);
        return new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("200,*"), ColumnSpacing = 10,
            Children = { new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center }, field },
        };
    }
}
