using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;

namespace Clippy.App.Windows;

/// <summary>Small notification for systems where Clippy cannot use the native ones without an installer.</summary>
public sealed class ToastWindow : Window
{
    private static ToastWindow? _current;

    private ToastWindow(string title, string text, Action? onClick)
    {
        Title = title;
        (Width, Height) = (360, 100);
        WindowDecorations = WindowDecorations.None;
        ShowActivated = false;
        ShowInTaskbar = false;
        Topmost = true;
        CanResize = false;
        Content = new StackPanel
        {
            Margin = new Thickness(14), Spacing = 6,
            Children =
            {
                new TextBlock { Text = title, FontWeight = FontWeight.Bold },
                new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, MaxLines = 3 },
            },
        };
        PointerPressed += (_, _) => { Close(); onClick?.Invoke(); };
        Opened += (_, _) =>
        {
            if (Screens.Primary is not { } screen) return;
            var margin = 12 * screen.Scaling;
            Position = new PixelPoint((int)(screen.WorkingArea.Right - Width * screen.Scaling - margin), (int)(screen.WorkingArea.Bottom - Height * screen.Scaling - margin));
        };
        DispatcherTimer.RunOnce(Close, TimeSpan.FromSeconds(6));
    }

    /// <summary>Can be called from any thread. A new notification replaces the previous one.</summary>
    public static void Show(string title, string text, Action? onClick) => Dispatcher.UIThread.Post(() =>
    {
        _current?.Close();
        _current = new ToastWindow(title, text, onClick);
        _current.Show();
    });
}
