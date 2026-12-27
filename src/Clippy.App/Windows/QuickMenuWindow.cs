using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;

namespace Clippy.App.Windows;

/// <summary>Searchable list of commands: type to filter, Enter to run, Escape to close. Also serves as template window.</summary>
public sealed class QuickMenuWindow : Window
{
    private readonly Func<IReadOnlyList<MenuEntry>> _load;
    private readonly Action<MenuEntry> _choose;
    private readonly TextBox _search = new() { PlaceholderText = "Suchen…" };
    private readonly ListBox _list = new();
    private readonly TextBlock _preview = new() { TextWrapping = TextWrapping.Wrap, MaxLines = 5, Opacity = 0.7, Margin = new Thickness(4) };
    private readonly Image _image = new() { MaxHeight = 180, StretchDirection = StretchDirection.DownOnly, Margin = new Thickness(4), IsVisible = false };
    private readonly TextBlock _hint = new() { Text = "Strg+P: anpinnen oder lösen", Opacity = 0.7, Margin = new Thickness(4, 0), IsVisible = false };
    private IReadOnlyList<MenuEntry> _entries;
    private bool _closing;

    /// <param name="load">Called again whenever an entry was pinned or unpinned.</param>
    public QuickMenuWindow(string title, Func<IReadOnlyList<MenuEntry>> load, Action<MenuEntry> choose)
    {
        (_load, _choose, _entries) = (load, choose, load());
        Title = title;
        Icon = Icons.WindowIcon();
        (Width, Height) = (440, 480);
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Topmost = true;
        ShowInTaskbar = false;

        _list.ItemTemplate = new FuncDataTemplate<MenuEntry>((e, _) => Row(e));
        var root = new DockPanel { Margin = new Thickness(8) };
        var details = new StackPanel { Children = { _image, _preview, _hint } };
        DockPanel.SetDock(_search, Dock.Top);
        DockPanel.SetDock(details, Dock.Bottom);
        root.Children.AddRange([_search, details, _list]);
        Content = root;

        _search.TextChanged += (_, _) => Filter();
        _list.SelectionChanged += (_, _) => PreviewLoaded = ShowPreviewAsync();
        // The preview takes space from the list, which must not hide the selected entry.
        _list.SizeChanged += (_, _) => { if (Selected != null) _list.ScrollIntoView(_list.SelectedIndex); };
        _list.Tapped += (_, e) =>
        {
            if ((e.Source as Visual)?.FindAncestorOfType<Button>(includeSelf: true) == null) Choose();
        };
        AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
        Opened += (_, _) => { Activate(); _search.Focus(); };
        Deactivated += (_, _) => CloseOnce();
        Closed += (_, _) => ShowImage(null);
        Filter();
    }

    internal TextBox Search => _search;
    internal Task PreviewLoaded { get; private set; } = Task.CompletedTask;
    internal Image PreviewImage => _image;
    internal MenuEntry? Selected => _list.SelectedItem as MenuEntry;

    private Control Row(MenuEntry? entry)
    {
        var text = new TextBlock { Text = entry?.Header, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        if (entry?.Pin is not { } pin) return text;
        var button = new Button
        {
            Content = Icons.Create("pin"), Padding = new Thickness(2), Background = Brushes.Transparent,
            Opacity = pin.IsPinned ? 1 : 0.3, Focusable = false, // typing must keep going to the search box
        };
        ToolTip.SetTip(button, pin.IsPinned ? "Lösen (Strg+P)" : "Anpinnen (Strg+P)");
        button.Click += (_, _) => TogglePin(pin);
        DockPanel.SetDock(button, Dock.Right);
        return new DockPanel { Children = { button, text } };
    }

    private void Filter()
    {
        var words = (_search.Text ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        _list.ItemsSource = _entries.Where(e => words.All(w => e.Header.Contains(w, StringComparison.CurrentCultureIgnoreCase))).ToList();
        _list.SelectedIndex = 0;
    }

    private void TogglePin(PinState pin)
    {
        pin.Toggle();
        _entries = _load();
        Filter();
        // The entry moved; keep it selected.
        if (_list.Items.OfType<MenuEntry>().FirstOrDefault(e => ReferenceEquals(e.Pin?.Item, pin.Item)) is not { } moved) return;
        _list.SelectedItem = moved;
        _list.ScrollIntoView(moved);
    }

    private async Task ShowPreviewAsync()
    {
        var entry = Selected;
        _preview.Text = Shorten(entry?.Preview);
        _preview.IsVisible = !string.IsNullOrEmpty(_preview.Text);
        _hint.IsVisible = entry?.Pin != null;
        ShowImage(null);
        if (entry?.PreviewImage is not { } png) return;
        Bitmap bitmap;
        // Large screenshots take a moment, moving through the list must not wait for them.
        try { bitmap = await Task.Run(() => new Bitmap(new MemoryStream(png))); }
        catch (Exception e) { Log.Write("Bildvorschau: " + e.Message); return; }
        if (_closing || !ReferenceEquals(Selected, entry)) bitmap.Dispose();
        else ShowImage(bitmap);
    }

    private void ShowImage(Bitmap? bitmap)
    {
        var old = _image.Source as Bitmap;
        _image.Source = bitmap;
        _image.IsVisible = bitmap != null;
        old?.Dispose();
    }

    private void OnKey(object? sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape: CloseOnce(); break;
            case Key.Enter: Choose(); break;
            case Key.Down: Move(1); break;
            case Key.Up: Move(-1); break;
            case Key.PageDown: Move(10); break;
            case Key.PageUp: Move(-10); break;
            case Key.P when e.KeyModifiers == KeyModifiers.Control && Selected?.Pin is { } pin: TogglePin(pin); break;
            default: return;
        }
        e.Handled = true;
    }

    private void Move(int by)
    {
        if (_list.ItemCount == 0) return;
        _list.SelectedIndex = Math.Clamp(_list.SelectedIndex + by, 0, _list.ItemCount - 1);
        _list.ScrollIntoView(_list.SelectedIndex);
    }

    private void Choose()
    {
        if (Selected is not { } entry || _closing) return;
        CloseOnce();
        _choose(entry);
    }

    private void CloseOnce()
    {
        if (_closing) return;
        _closing = true;
        Close();
    }

    private static string? Shorten(string? s) => s is { Length: > 400 } ? s[..400] + "…" : s;
}
