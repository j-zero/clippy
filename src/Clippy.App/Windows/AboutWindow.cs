using System.Reflection;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Clippy.App.Platform;
using static Clippy.App.Windows.Controls;

namespace Clippy.App.Windows;

/// <summary>Shows the version and what is needed for a bug report.</summary>
public sealed class AboutWindow : Window
{
    private const string Project = "https://github.com/j-zero/clippy";

    public AboutWindow(ISystemClipboard clipboard)
    {
        Title = "Über Clippy";
        Icon = Icons.WindowIcon();
        (Width, SizeToContent, CanResize) = (440, SizeToContent.Height, false);
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Button copy = null!;
        copy = Button("Angaben kopieren", () => Guard(async () =>
        {
            await clipboard.SetTextAsync(Details);
            copy.Content = "Kopiert";
        }), "Zum Beispiel für eine Fehlermeldung");
        using var logo = new MemoryStream(Icons.AppIcon(192));
        Content = new StackPanel
        {
            Margin = new Thickness(20), Spacing = 12,
            Children =
            {
                new Image { Source = new Bitmap(logo), Width = 96, Height = 96 },
                new TextBlock { Text = $"Clippy {Updater.OwnVersion}", FontSize = 22, FontWeight = FontWeight.SemiBold, HorizontalAlignment = HorizontalAlignment.Center },
                new TextBlock { Text = "Werkzeug für die Zwischenablage", HorizontalAlignment = HorizontalAlignment.Center },
                new SelectableTextBlock { Text = Details, Opacity = .75, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center },
                new TextBlock
                {
                    Text = "© 2020-2026 j-zero, MIT-Lizenz.\nMit Avalonia, AvaloniaEdit, SkiaSharp, ZXing.Net und Tesseract.",
                    TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center,
                },
                new StackPanel
                {
                    Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Center,
                    Children = { Button("Projektseite", () => Guard(() => { Shell.OpenLink(Project); return Task.CompletedTask; }), Project), copy, Button("Schließen", Close) },
                },
            },
        };

        async void Guard(Func<Task> step)
        {
            try { await step(); }
            catch (Exception e) { Log.Write("Über Clippy: " + e); }
        }
    }

    /// <summary>Contains nothing about the user, so it can be published as it is.</summary>
    internal static string Details =>
        $"Version {Updater.OwnVersion}{(Revision is { } r ? $" (Stand {r})" : "")}\n{RuntimeInformation.FrameworkDescription}\n{RuntimeInformation.OSDescription}";

    /// <summary>The commit this was built from; tells apart builds with the same version.</summary>
    private static string? Revision =>
        typeof(AboutWindow).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+') is [_, { Length: >= 7 } commit] ? commit[..7] : null;
}
