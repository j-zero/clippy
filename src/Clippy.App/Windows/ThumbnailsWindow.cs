using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Clippy.App.Platform;
using Clippy.Core.Imaging;

namespace Clippy.App.Windows;

/// <summary>Overview of the most recently saved screenshots. They can be dragged into other programs.</summary>
public sealed class ThumbnailsWindow : Window
{
    private const int MaxImages = 100, ThumbnailWidth = 200, DragDistance = 6;
    private readonly ISystemClipboard _clipboard;
    private readonly Action<string> _edit, _addToGuide, _upload;
    private readonly string? _uploadTarget;
    private readonly WrapPanel _panel = new() { Margin = new Thickness(8) };
    private readonly CancellationTokenSource _closed = new();

    public ThumbnailsWindow(string folder, ISystemClipboard clipboard, Action<string> edit, Action<string> addToGuide, string? uploadTarget, Action<string> upload)
    {
        (_clipboard, _edit, _addToGuide, _uploadTarget, _upload) = (clipboard, edit, addToGuide, uploadTarget, upload);
        Title = "Screenshotübersicht - Clippy";
        Icon = Icons.WindowIcon();
        (Width, Height) = (900, 640);
        Content = new ScrollViewer { Content = _panel };
        Opened += (_, _) => Log.Observe(LoadAsync(folder), "Screenshotübersicht");
        Closed += (_, _) => _closed.Cancel();
    }

    private async Task LoadAsync(string folder)
    {
        var files = Directory.Exists(folder)
            ? new DirectoryInfo(folder).EnumerateFiles().Where(f => ImageFile.IsReadable(f.FullName)).OrderByDescending(f => f.LastWriteTime).Take(MaxImages).ToList()
            : [];
        if (files.Count == 0) _panel.Children.Add(new TextBlock { Text = "Noch keine gespeicherten Screenshots." });
        foreach (var file in files)
        {
            _closed.Token.ThrowIfCancellationRequested();
            Bitmap thumbnail;
            try
            {
                thumbnail = await Task.Run(() => { using var s = file.OpenRead(); return Bitmap.DecodeToWidth(s, ThumbnailWidth); });
            }
            catch (Exception e) { Log.Write($"{file.Name}: {e.Message}"); continue; } // one damaged file must not hide the others
            _panel.Children.Add(Tile(file.FullName, thumbnail));
        }
    }

    private Button Tile(string path, Bitmap thumbnail)
    {
        var tile = new Button
        {
            Margin = new Thickness(4),
            Content = new StackPanel
            {
                Width = ThumbnailWidth,
                Children =
                {
                    new Image { Source = thumbnail, Height = 130 },
                    new TextBlock { Text = Path.GetFileName(path), FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center },
                },
            },
        };
        tile.Click += (_, _) => _edit(path);
        EnableDrag(tile, path);
        var copyImage = new MenuItem { Header = "Bild kopieren" };
        copyImage.Click += (_, _) => Log.Observe(CopyAsync(), "Kopieren");
        var copyFile = new MenuItem { Header = "Datei kopieren" };
        copyFile.Click += (_, _) => Log.Observe(_clipboard.SetFilesAsync([path]), "Kopieren");
        var guide = new MenuItem { Header = "Zur Anleitung hinzufügen" };
        guide.Click += (_, _) => _addToGuide(path);
        var upload = new MenuItem { Header = $"Hochladen ({_uploadTarget ?? "nicht eingerichtet"})", IsEnabled = _uploadTarget != null };
        upload.Click += (_, _) => _upload(path);
        tile.ContextMenu = new ContextMenu { Items = { copyImage, copyFile, guide, upload } };
        return tile;

        async Task CopyAsync() { using var image = ImageFile.Load(path); await _clipboard.SetImageAsync(image); }
    }

    private void EnableDrag(Button tile, string path)
    {
        PointerPressedEventArgs? pressed = null;
        tile.AddHandler(PointerPressedEvent, (_, e) => pressed = e.GetCurrentPoint(tile).Properties.IsLeftButtonPressed ? e : null, RoutingStrategies.Tunnel);
        tile.AddHandler(PointerReleasedEvent, (_, _) => pressed = null, RoutingStrategies.Tunnel);
        tile.AddHandler(PointerMovedEvent, (_, e) =>
        {
            if (pressed is not { } start) return;
            var way = e.GetPosition(tile) - start.GetPosition(tile);
            if (Math.Abs(way.X) + Math.Abs(way.Y) < DragDistance) return;
            pressed = null;
            e.Pointer.Capture(null); // otherwise the button would also be clicked
            Log.Observe(DragAsync(start), "Ziehen");
        }, RoutingStrategies.Tunnel);

        async Task DragAsync(PointerPressedEventArgs start)
        {
            if (await StorageProvider.TryGetFileFromPathAsync(path) is not { } file) return;
            var data = new DataTransfer();
            data.Add(DataTransferItem.CreateFile(file));
            await DragDrop.DoDragDropAsync(start, data, DragDropEffects.Copy);
        }
    }
}
