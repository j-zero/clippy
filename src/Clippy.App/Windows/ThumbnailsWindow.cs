using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media.Imaging;
using Clippy.App.Platform;
using Clippy.Core.Imaging;

namespace Clippy.App.Windows;

/// <summary>Overview of the most recently saved screenshots.</summary>
public sealed class ThumbnailsWindow : Window
{
    private const int MaxImages = 100, ThumbnailWidth = 200;
    private readonly WrapPanel _panel = new() { Margin = new Thickness(8) };
    private readonly CancellationTokenSource _closed = new();

    public ThumbnailsWindow(string folder, ISystemClipboard clipboard, Action<string> edit)
    {
        Title = "Screenshotübersicht - Clippy";
        Icon = Icons.WindowIcon();
        (Width, Height) = (900, 640);
        Content = new ScrollViewer { Content = _panel };
        Opened += (_, _) => Log.Observe(LoadAsync(folder, clipboard, edit), "Screenshotübersicht");
        Closed += (_, _) => _closed.Cancel();
    }

    private async Task LoadAsync(string folder, ISystemClipboard clipboard, Action<string> edit)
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
            _panel.Children.Add(Tile(file.FullName, thumbnail, clipboard, edit));
        }
    }

    private static Button Tile(string path, Bitmap thumbnail, ISystemClipboard clipboard, Action<string> edit)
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
        tile.Click += (_, _) => edit(path);
        var copyImage = new MenuItem { Header = "Bild kopieren" };
        copyImage.Click += (_, _) => Log.Observe(CopyAsync(), "Kopieren");
        var copyFile = new MenuItem { Header = "Datei kopieren" };
        copyFile.Click += (_, _) => Log.Observe(clipboard.SetFilesAsync([path]), "Kopieren");
        tile.ContextMenu = new ContextMenu { Items = { copyImage, copyFile } };
        return tile;

        async Task CopyAsync() { using var image = ImageFile.Load(path); await clipboard.SetImageAsync(image); }
    }
}
