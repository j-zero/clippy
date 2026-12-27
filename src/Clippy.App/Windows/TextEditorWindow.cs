using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Clippy.App.Platform;
using Clippy.Core.Text;

namespace Clippy.App.Windows;

/// <summary>Plain text editor for the clipboard. Functions work on the selection, or on everything if nothing is selected.</summary>
public sealed class TextEditorWindow : Window
{
    private readonly TextBlock _status = new() { Margin = new Thickness(8, 4) };

    public TextEditorWindow(ISystemClipboard clipboard)
    {
        Title = "Texteditor - Clippy";
        Icon = Icons.WindowIcon();
        (Width, Height) = (720, 480);
        Text = new TextBox { AcceptsReturn = true, AcceptsTab = true, TextWrapping = TextWrapping.Wrap, FontFamily = new FontFamily("monospace") };

        var toolbar = new WrapPanel { Margin = new Thickness(4) };
        Button("Aus Zwischenablage", () => Log.Observe(LoadAsync(clipboard), "Texteditor"));
        Button("Kopieren", () => Log.Observe(clipboard.SetTextAsync(Text.Text ?? ""), "Texteditor"));
        Button("𝔉raktur", () => Transform(TextTools.Fraktur));
        Button("𝙼onospace", () => Transform(TextTools.Monospace));
        Button("Durchgestrichen", () => Transform(TextTools.Strikethrough));
        Button("SpONge bOb", () => Transform(s => TextTools.SpongeBob(s)));
        Button("GROSS", () => Transform(s => s.ToUpper()));
        Button("klein", () => Transform(s => s.ToLower()));
        Button("Trimmen", () => Transform(s => s.Trim()));

        var root = new DockPanel();
        DockPanel.SetDock(toolbar, Dock.Top);
        DockPanel.SetDock(_status, Dock.Bottom);
        root.Children.AddRange([toolbar, _status, Text]);
        Content = root;
        Text.PropertyChanged += (_, e) => { if (e.Property == TextBox.TextProperty || e.Property == TextBox.CaretIndexProperty) UpdateStatus(); };
        Opened += (_, _) => { Log.Observe(LoadAsync(clipboard), "Texteditor"); Text.Focus(); };
        UpdateStatus();

        void Button(string text, Action run)
        {
            var button = new Button { Content = text, Margin = new Thickness(2), Focusable = false }; // keeps the selection
            button.Click += (_, _) => run();
            toolbar.Children.Add(button);
        }
    }

    internal TextBox Text { get; }

    private async Task LoadAsync(ISystemClipboard clipboard)
    {
        if ((await clipboard.ReadAsync()).Text is { } text) Text.Text = text;
    }

    internal void Transform(Func<string, string> function)
    {
        var text = Text.Text ?? "";
        var (start, end) = (Math.Min(Text.SelectionStart, Text.SelectionEnd), Math.Max(Text.SelectionStart, Text.SelectionEnd));
        if (start == end) (start, end) = (0, text.Length);
        var changed = function(text[start..end]);
        Text.Text = text[..start] + changed + text[end..];
        Text.SelectionStart = start;
        Text.SelectionEnd = start + changed.Length;
    }

    private void UpdateStatus()
    {
        var text = Text.Text ?? "";
        var before = text[..Math.Clamp(Text.CaretIndex, 0, text.Length)];
        _status.Text = $"Zeile {before.Count(c => c == '\n') + 1}, Spalte {before.Length - before.LastIndexOf('\n')}   {TextTools.Describe(text)}";
    }
}
