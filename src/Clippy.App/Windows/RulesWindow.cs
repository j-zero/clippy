using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Clippy.Core.Automation;
using Clippy.Core.Config;
using Clippy.Core.Text;

namespace Clippy.App.Windows;

/// <summary>Edits actions and macros and shows immediately what they do with an example text.</summary>
public sealed class RulesWindow : Window
{
    private static readonly (string Key, string Label)[] ConditionFields =
        [("Content", "Inhalt"), ("ProcessName", "Programm"), ("WindowTitle", "Fenstertitel"), ("CommandLine", "Befehlszeile")];

    /// <summary>One function with the fields for its parameters. Unknown keys of the original parameters are kept.</summary>
    private sealed class Step(string name, object? parameter)
    {
        public string Name = name;
        public object? Parameter = parameter;
        public string this[string key]
        {
            get => (Parameter as Dictionary<string, object?>)?.GetValueOrDefault(key) as string ?? "";
            set => Map()[key] = value;
        }
        public Dictionary<string, object?> Map() => (Dictionary<string, object?>)(Parameter = Parameter as Dictionary<string, object?> ?? []);
    }

    private readonly AppPaths _paths;
    private readonly VariableExpander _variables = new(TimeProvider.System);
    private readonly ListBox _list = new() { Width = 260 };
    private readonly TextBox _name = new(), _sample = Multiline(false), _result = Multiline(true);
    private readonly CheckBox _enabled = new() { Content = "Automatisch ausführen, wenn alle Bedingungen zutreffen" };
    private readonly Dictionary<string, TextBox> _conditions = ConditionFields.ToDictionary(f => f.Key, _ => new TextBox { PlaceholderText = "egal" });
    private readonly StackPanel _stepPanel = new() { Spacing = 6 }, _conditionPanel = new() { Spacing = 4 }, _form = new() { Spacing = 8, Margin = new Thickness(12) };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
    private readonly List<Step> _steps = [];
    private RuleEntry? _entry;
    private string? _savedName;
    private bool _loading;
    private int _previewVersion;

    public RulesWindow(AppPaths paths, string? sample)
    {
        _paths = paths;
        Title = "Aktionen und Makros - Clippy";
        Icon = Icons.WindowIcon();
        (Width, Height) = (980, 760);
        _sample.Text = sample ?? "Beispieltext  ";
        _list.ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<RuleEntry>((e, _) =>
            new TextBlock { Text = e == null ? "" : (e.IsAction ? "Aktion: " : "Makro: ") + e.Name, TextTrimming = TextTrimming.CharacterEllipsis });
        _list.SelectionChanged += (_, _) => { if (!_loading && _list.SelectedItem is RuleEntry e) Open(e, e.Name); };

        _conditionPanel.Children.Add(_enabled);
        _conditionPanel.Children.Add(new TextBlock { Text = "Bedingungen (reguläre Ausdrücke, leer = egal)", Opacity = .7 });
        foreach (var (key, label) in ConditionFields) _conditionPanel.Children.Add(Labeled(label, _conditions[key]));
        _form.Children.AddRange(
        [
            Labeled("Name", _name), _conditionPanel, new TextBlock { Text = "Schritte", FontWeight = FontWeight.Bold }, _stepPanel,
            Button("Schritt hinzufügen", () => { _steps.Add(new Step("Trim", null)); ShowSteps(); }),
            new TextBlock { Text = "Vorschau", FontWeight = FontWeight.Bold }, Labeled("Beispiel", _sample), Labeled("Ergebnis", _result),
            new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { Button("Speichern", Save, "accent"), Button("Löschen", Delete), _status } },
        ]);
        var left = new DockPanel { Margin = new Thickness(8) };
        var create = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Children = { Button("Neue Aktion", () => New(true)), Button("Neues Makro", () => New(false)) } };
        DockPanel.SetDock(create, Dock.Bottom);
        left.Children.AddRange([create, _list]);
        var root = new DockPanel();
        DockPanel.SetDock(left, Dock.Left);
        root.Children.AddRange([left, new ScrollViewer { Content = _form }]);
        Content = root;

        foreach (var box in _conditions.Values.Append(_sample)) box.TextChanged += (_, _) => UpdatePreview();
        Reload(null);
    }

    internal Task PreviewDone { get; private set; } = Task.CompletedTask;
    internal string Result => _result.Text ?? "";
    internal string Status => _status.Text ?? "";
    internal TextBox NameBox => _name;
    internal TextBox Sample => _sample;
    internal IReadOnlyList<string> Names => [.. ((IEnumerable<RuleEntry>)_list.ItemsSource!).Select(e => e.Name)];
    internal void Select(string name) => _list.SelectedItem = ((IEnumerable<RuleEntry>)_list.ItemsSource!).First(e => e.Name == name);
    internal void SetCondition(string key, string pattern) => _conditions[key].Text = pattern;
    internal void SetStep(int index, string name, params (string Key, string Value)[] parameters)
    {
        while (_steps.Count <= index) _steps.Add(new Step("Trim", null));
        _steps[index] = new Step(name, null);
        foreach (var (key, value) in parameters) _steps[index][key] = value;
        ShowSteps();
    }

    private void Reload(string? select)
    {
        _loading = true;
        var entries = RuleFiles.Load(_paths);
        _list.ItemsSource = entries;
        _list.SelectedItem = entries.FirstOrDefault(e => e.Name == select && e.File == (_entry?.File ?? e.File));
        _loading = false;
        if (_list.SelectedItem is RuleEntry entry) Open(entry, entry.Name);
        else New(false);
    }

    internal void New(bool action)
    {
        _loading = true;
        _list.SelectedItem = null;
        _loading = false;
        Open(new RuleEntry(RuleFiles.DefaultFile(_paths, action), "", action, action ? new() { ["Enabled"] = true } : []), null);
    }

    private void Open(RuleEntry entry, string? savedName)
    {
        _loading = true;
        (_entry, _savedName) = (entry, savedName);
        _name.Text = entry.Name;
        _conditionPanel.IsVisible = entry.IsAction;
        _enabled.IsChecked = entry.Definition.GetValueOrDefault("Enabled") is true or "true" or "True";
        var conditions = entry.Definition.GetValueOrDefault("Conditions") as Dictionary<string, object?> ?? [];
        foreach (var (key, box) in _conditions) box.Text = conditions.GetValueOrDefault(key) as string ?? "";
        _steps.Clear();
        _status.Text = savedName == null ? (entry.IsAction ? "Neue Aktion" : "Neues Makro") : Path.GetFileName(entry.File);
        try { _steps.AddRange(new FunctionPipeline(entry.Definition).Steps.Select(s => new Step(s.Name, Copy(s.Parameter)))); }
        catch (FormatException e) { _status.Text = e.Message; }
        _loading = false;
        ShowSteps();
    }

    /// <summary>So that changes which are never saved do not get into the loaded entry.</summary>
    private static object? Copy(object? value) => value is Dictionary<string, object?> map ? map.ToDictionary(e => e.Key, e => Copy(e.Value)) : value;

    private void ShowSteps()
    {
        _stepPanel.Children.Clear();
        foreach (var step in _steps) _stepPanel.Children.Add(StepView(step));
        UpdatePreview();
    }

    private Border StepView(Step step)
    {
        var fields = new StackPanel { Spacing = 4 };
        var kind = new ComboBox { ItemsSource = FunctionPipeline.Names, SelectedItem = step.Name, Width = 210 };
        kind.SelectionChanged += (_, _) =>
        {
            if (kind.SelectedItem is not string name || name == step.Name) return;
            (step.Name, step.Parameter) = (name, name switch { "Sleep" => 100.0, "FromBase64To" => "text", "Set" => "${{DATA}}", _ => null });
            ShowSteps();
        };
        fields.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 4,
            Children = { kind, Button("▲", () => Move(step, -1)), Button("▼", () => Move(step, 1)), Button("✕", () => { _steps.Remove(step); ShowSteps(); }) },
        });
        switch (step.Name)
        {
            case "Replace":
                Field("Suchen (Regex)", "Pattern");
                Field("Ersetzen durch", "Replacement");
                var ignore = new CheckBox { Content = "Groß/klein egal", IsChecked = Options(step)?.GetValueOrDefault("IgnoreCase") is true or "true" };
                ignore.IsCheckedChanged += (_, _) =>
                {
                    if (Options(step) is not { } options) step.Map()["RegExOptions"] = options = [];
                    options["IgnoreCase"] = ignore.IsChecked == true;
                    UpdatePreview();
                };
                fields.Children.Add(ignore);
                break;
            case "Run" or "Script":
                Field("Programm", "Command");
                Field("Argumente", "Arguments");
                fields.Children.Add(new TextBlock
                {
                    Opacity = .7, TextWrapping = TextWrapping.Wrap,
                    Text = (step.Name == "Script" ? "Bekommt den Text als Eingabe, die Ausgabe wird der neue Text." : "Startet das Programm, der Text bleibt gleich. ${{DATA}} fügt ihn als Argument ein.")
                        + " In der Vorschau wird nichts gestartet.",
                });
                break;
            case "Set": Single("Text", s => s); break;
            case "FromBase64To": Single("text oder image", s => s); break;
            case "Sleep": Single("Millisekunden", s => double.TryParse(s, out var ms) && ms is >= 0 and <= 60000 ? ms : 0.0); break;
        }
        return new Border { Child = fields, Padding = new Thickness(8), BorderThickness = new Thickness(1), BorderBrush = Brushes.Gray, CornerRadius = new CornerRadius(4) };

        void Field(string label, string key)
        {
            var box = new TextBox { Text = step[key] };
            box.TextChanged += (_, _) => { step[key] = box.Text ?? ""; UpdatePreview(); };
            fields.Children.Add(Labeled(label, box));
        }

        void Single(string label, Func<string, object> convert)
        {
            var box = new TextBox { Text = Convert.ToString(step.Parameter, System.Globalization.CultureInfo.InvariantCulture) };
            box.TextChanged += (_, _) => { step.Parameter = convert(box.Text ?? ""); UpdatePreview(); };
            fields.Children.Add(Labeled(label, box));
        }
    }

    private static Dictionary<string, object?>? Options(Step step) => step.Map().GetValueOrDefault("RegExOptions") as Dictionary<string, object?>;

    private void Move(Step step, int by)
    {
        var from = _steps.IndexOf(step);
        if (from + by < 0 || from + by >= _steps.Count) return;
        _steps.RemoveAt(from);
        _steps.Insert(from + by, step);
        ShowSteps();
    }

    /// <summary>The entry as it would be saved. Everything the window does not show is taken over.</summary>
    private RuleEntry Edited()
    {
        var definition = new Dictionary<string, object?>(_entry!.Definition);
        foreach (var old in definition.Keys.Where(k => k != "Functions" && k.EndsWith("Parameters")).ToList()) definition.Remove(old); // original format
        definition["Functions"] = _steps.Select(s => (object?)new Dictionary<string, object?> { [s.Name] = Copy(s.Parameter) }).ToList();
        if (_entry.IsAction)
        {
            definition["Enabled"] = _enabled.IsChecked == true;
            var conditions = new Dictionary<string, object?>(definition.GetValueOrDefault("Conditions") as Dictionary<string, object?> ?? []);
            foreach (var (key, box) in _conditions)
                if (string.IsNullOrEmpty(box.Text)) conditions.Remove(key);
                else conditions[key] = box.Text;
            definition["Conditions"] = conditions;
        }
        return _entry with { Name = (_name.Text ?? "").Trim(), Definition = definition };
    }

    private void UpdatePreview()
    {
        if (!_loading && _entry != null) PreviewDone = PreviewAsync(Edited(), _sample.Text ?? "", ++_previewVersion);
    }

    private async Task PreviewAsync(RuleEntry entry, string sample, int version)
    {
        string result;
        try
        {
            // Not on the UI thread, because a bad expression may take until its time limit.
            result = await Task.Run(async () =>
            {
                if (entry.IsAction && entry.Definition["Conditions"] is Dictionary<string, object?> c && c.GetValueOrDefault("Content") is string pattern
                    && !new ClippyAction("", new() { ["Enabled"] = true, ["Conditions"] = new Dictionary<string, object?> { ["Content"] = pattern } }).Matches(sample, SourceWindow.Unknown))
                    return "(Die Bedingung für den Inhalt trifft auf das Beispiel nicht zu.)";
                var output = await new FunctionPipeline(entry.Definition).RunAsync(sample, _variables, preview: true);
                if (output is string s) return s;
                (output as IDisposable)?.Dispose();
                return "(Bild)";
            });
        }
        catch (Exception e) { result = "Fehler: " + e.Message; }
        if (version == _previewVersion) _result.Text = result;
    }

    internal void Save()
    {
        try
        {
            _entry = Edited();
            RuleFiles.Save(_entry, _savedName);
            Reload(_entry.Name);
            _status.Text = "Gespeichert";
        }
        catch (Exception e) when (e is FormatException or IOException or UnauthorizedAccessException) { _status.Text = e.Message; }
    }

    internal void Delete()
    {
        if (_entry == null || _savedName == null) { New(false); return; }
        try
        {
            RuleFiles.Delete(_entry with { Name = _savedName });
            var name = _savedName;
            Reload(null);
            _status.Text = $"„{name}“ gelöscht, die vorige Fassung steht in der .bak-Datei.";
        }
        catch (Exception e) when (e is FormatException or IOException or UnauthorizedAccessException) { _status.Text = e.Message; }
    }

    private static TextBox Multiline(bool readOnly) => new() { AcceptsReturn = true, IsReadOnly = readOnly, MinHeight = 60, MaxHeight = 160, TextWrapping = TextWrapping.Wrap, FontFamily = new FontFamily("monospace") };

    private static Grid Labeled(string label, Control control)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("130,*") };
        Grid.SetColumn(control, 1);
        grid.Children.AddRange([new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center }, control]);
        return grid;
    }

    private static Button Button(string text, Action click, string? style = null)
    {
        var button = new Button { Content = text };
        if (style != null) button.Classes.Add(style);
        button.Click += (_, _) => click();
        return button;
    }
}
