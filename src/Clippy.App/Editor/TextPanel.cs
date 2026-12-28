using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Clippy.Core.Editing;
using Clippy.Core.Imaging;
using SkiaSharp;

namespace Clippy.App.Editor;

/// <summary>Input for the text tool. Writes to the options; the canvas shows the result live.</summary>
public sealed class TextPanel : Border
{
    internal const string Placeholder = "Text eingeben…";

    private readonly EditorOptions _options;
    private readonly Border _style = new();
    private readonly TextBox _text = new() { AcceptsReturn = true, MinHeight = 80, PlaceholderText = Placeholder };

    public event Action? Changed;
    public event Action? Accepted;
    public event Action? Cancelled;

    public TextPanel(EditorOptions options)
    {
        _options = options;
        Width = 260;
        Padding = new Thickness(8);
        var ok = new Button { Content = "Einfügen", Classes = { "accent" }, IsEnabled = false };
        // Not TextChanged: that event arrives late and would overwrite newer content.
        _text.PropertyChanged += (_, e) =>
        {
            if (e.Property != TextBox.TextProperty) return;
            options.TextContent = _text.Text ?? "";
            ok.IsEnabled = options.TextContent.Length > 0;
            Changed?.Invoke();
        };
        ok.Click += (_, _) => { Accepted?.Invoke(); _text.Text = ""; };
        var cancel = new Button { Content = "Abbrechen" };
        cancel.Click += (_, _) => { _text.Text = ""; Cancelled?.Invoke(); };
        Child = new ScrollViewer
        {
            Content = new StackPanel
            {
                Spacing = 6,
                Children =
                {
                    _text, _style, Row(ok, cancel),
                    new TextBlock { Text = "Mit der Maus im Bild verschieben. Bei Sprechblasen vom Ziel zur Blase ziehen.", Opacity = .7, TextWrapping = TextWrapping.Wrap },
                },
            },
        };
        Reload();
    }

    /// <summary>Shows the text and style from the options, e.g. to edit an existing object.</summary>
    public void Reload()
    {
        _text.Text = _options.TextContent;
        _style.Child = StyleControls();
    }

    private void Update(Func<TextStyle, TextStyle> change)
    {
        _options.TextStyle = change(_options.TextStyle);
        Changed?.Invoke();
    }

    private StackPanel StyleControls()
    {
        var style = _options.TextStyle;
        var fonts = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch,
            ItemsSource = SKFontManager.Default.FontFamilies.Distinct().Order().ToList() };
        fonts.SelectedItem = SKTypeface.FromFamilyName(style.FontFamily)?.FamilyName;
        fonts.SelectionChanged += (_, _) => Update(s => s with { FontFamily = fonts.SelectedItem as string ?? s.FontFamily });
        var size = Number(style.Size, 4, 400, v => Update(s => s with { Size = v }));
        var outline = Number(style.OutlineWidth, 1, 30, v => Update(s => s with { OutlineWidth = (int)v }));
        var c = style.OutlineColor;
        var outlineColor = new ColorPicker { Color = Color.FromArgb(c.Alpha, c.Red, c.Green, c.Blue) };
        outlineColor.ColorChanged += (_, e) =>
        {
            var color = new SKColor(e.NewColor.R, e.NewColor.G, e.NewColor.B, e.NewColor.A);
            _options.Colors["TextOutline"] = color;
            Update(s => s with { OutlineColor = color });
        };
        var align = new ComboBox { ItemsSource = new[] { "Links", "Zentriert", "Rechts" }, SelectedIndex = (int)style.Align };
        align.SelectionChanged += (_, _) => Update(s => s with { Align = (TextAlign)align.SelectedIndex });
        return new StackPanel
        {
            Spacing = 6,
            Children =
            {
                fonts, Row(new TextBlock { Text = "Größe" }, size), align,
                new WrapPanel { Children =
                {
                    Check("Fett", style.Bold, v => Update(s => s with { Bold = v })),
                    Check("Kursiv", style.Italic, v => Update(s => s with { Italic = v })),
                    Check("Unterstrichen", style.Underline, v => Update(s => s with { Underline = v })),
                    Check("Durchgestrichen", style.Strikethrough, v => Update(s => s with { Strikethrough = v })),
                    Check("Vertikal", style.Vertical, v => Update(s => s with { Vertical = v })),
                    Check("Gefüllt", style.Filled, v => Update(s => s with { Filled = v })),
                    Check("Umrandet", style.Outlined, v => Update(s => s with { Outlined = v })),
                } },
                Row(new TextBlock { Text = "Rand" }, outline), outlineColor,
            },
        };
    }

    internal TextBox Input => _text;

    public void FocusText() => _text.Focus();

    private static StackPanel Row(params Control[] items)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        foreach (var item in items) { item.VerticalAlignment = VerticalAlignment.Center; row.Children.Add(item); }
        return row;
    }

    private static NumericUpDown Number(float value, int min, int max, Action<float> changed)
    {
        var box = new NumericUpDown { Value = (decimal)value, Minimum = min, Maximum = max, Increment = 1, FormatString = "0", Width = 130 };
        box.ValueChanged += (_, _) => { if (box.Value is { } v) changed((float)v); };
        return box;
    }

    private static CheckBox Check(string label, bool value, Action<bool> changed)
    {
        var box = new CheckBox { Content = label, IsChecked = value, Margin = new Thickness(0, 0, 10, 0) };
        box.IsCheckedChanged += (_, _) => changed(box.IsChecked == true);
        return box;
    }
}
