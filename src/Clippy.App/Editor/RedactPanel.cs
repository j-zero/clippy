using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Clippy.Core.Recognition;
using SkiaSharp;

namespace Clippy.App.Editor;

/// <summary>Lists what was recognized as sensitive. Nothing is redacted before the user confirms.</summary>
public sealed class RedactPanel : Border
{
    private readonly StackPanel _list = new() { Spacing = 2 };
    private readonly TextBlock _hint = new() { TextWrapping = TextWrapping.Wrap, Opacity = 0.8 };
    private readonly Button _accept = new() { Content = "Schwärzen", Classes = { "accent" } };
    private readonly List<(CheckBox Box, SensitiveMatch Match)> _entries = [];

    public event Action? SelectionChanged;
    public event Action? Accepted;
    public event Action? Cancelled;

    public RedactPanel()
    {
        Width = 280;
        Padding = new Thickness(8);
        var cancel = new Button { Content = "Abbrechen" };
        _accept.Click += (_, _) => Accepted?.Invoke();
        cancel.Click += (_, _) => Cancelled?.Invoke();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { _accept, cancel } };
        var root = new DockPanel();
        DockPanel.SetDock(_hint, Dock.Top);
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.AddRange([_hint, buttons, new ScrollViewer { Content = _list, Margin = new Thickness(0, 8) }]);
        Child = root;
    }

    public IReadOnlyList<SKRectI> Selected => _entries.Where(e => e.Box.IsChecked == true).Select(e => e.Match.Area).ToList();

    public void Show(IReadOnlyList<SensitiveMatch> matches)
    {
        _entries.Clear();
        _list.Children.Clear();
        foreach (var match in matches)
        {
            var box = new CheckBox { IsChecked = true, Content = new TextBlock { Text = $"{Label(match.Kind)}: {match.Text}", TextTrimming = TextTrimming.CharacterEllipsis } };
            box.IsCheckedChanged += (_, _) => { _accept.IsEnabled = Selected.Count > 0; SelectionChanged?.Invoke(); };
            _entries.Add((box, match));
            _list.Children.Add(box);
        }
        _accept.IsEnabled = matches.Count > 0;
        _hint.Text = matches.Count == 0
            ? "Nichts Sensibles erkannt. Bitte trotzdem selbst prüfen, die Erkennung findet nicht alles."
            : "Vorschläge zum Schwärzen. Bitte selbst prüfen, die Erkennung findet nicht alles.";
        IsVisible = true;
        SelectionChanged?.Invoke();
    }

    private static string Label(SensitiveKind kind) => kind switch
    {
        SensitiveKind.Email => "E-Mail",
        SensitiveKind.IpAddress => "IP",
        SensitiveKind.Iban => "IBAN",
        SensitiveKind.CardNumber => "Karte",
        SensitiveKind.Phone => "Telefon",
        _ => "Geheimnis",
    };
}
