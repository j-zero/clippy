using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Clippy.Core.Updates;

namespace Clippy.App.Windows;

/// <summary>Searches for a new version and installs it once the user agrees.</summary>
public sealed class UpdateWindow : Window
{
    private readonly Updater _updater;
    private readonly Action _restart;
    private readonly CancellationTokenSource _closed = new();
    private readonly TextBlock _text = new() { TextWrapping = TextWrapping.Wrap };
    private readonly ProgressBar _progress = new() { Maximum = 1, IsVisible = false };
    private readonly Button _action = new() { Classes = { "accent" }, IsVisible = false }, _close = new() { Content = "Schließen" };
    private Action? _run;

    public UpdateWindow(Updater updater, Action restart)
    {
        (_updater, _restart) = (updater, restart);
        Title = "Updates - Clippy";
        Icon = Icons.WindowIcon();
        (Width, SizeToContent, CanResize) = (420, SizeToContent.Height, false);
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Content = new StackPanel
        {
            Margin = new Thickness(16), Spacing = 12,
            Children =
            {
                _text, _progress,
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { _close, _action } },
            },
        };
        _action.Click += (_, _) => _run?.Invoke();
        _close.Click += (_, _) => Close();
        Closed += (_, _) => _closed.Cancel();
        Opened += (_, _) => Searched = GuardAsync(SearchAsync);
    }

    internal Task Searched { get; private set; } = Task.CompletedTask;
    internal string Message => _text.Text ?? "";
    internal string? Offer => _action.IsVisible ? _action.Content as string : null;

    private async Task SearchAsync()
    {
        _text.Text = "Suche nach Updates…";
        if (await _updater.CheckAsync(_closed.Token) is not { } update)
        {
            _text.Text = $"Clippy {_updater.Current} ist aktuell.";
            return;
        }
        var found = $"Clippy {update.Version} ist verfügbar, installiert ist {_updater.Current}.";
        if (_updater.CanInstall)
        {
            _text.Text = found + "\n\nBeim Neustart gehen der Verlauf und ungespeicherte Bilder im Editor verloren.";
            Propose("Installieren und neu starten", () => _ = GuardAsync(() => InstallAsync(update)));
        }
        else
        {
            _text.Text = found + "\n\nDiese Installation kann sich nicht selbst aktualisieren. Bitte den Paketmanager oder das Paket von der Release-Seite verwenden.";
            Propose("Release-Seite öffnen", () => Shell.OpenLink(Updater.ReleasePage));
        }
    }

    private async Task InstallAsync(UpdateManifest update)
    {
        _action.IsVisible = false;
        _progress.IsVisible = true;
        _text.Text = $"Clippy {update.Version} wird heruntergeladen und geprüft…";
        await _updater.InstallAsync(update, new Progress<double>(v => _progress.Value = v), _closed.Token);
        _restart();
    }

    private void Propose(string label, Action run)
    {
        _run = run;
        (_action.Content, _action.IsVisible, _close.Content) = (label, true, "Später");
    }

    private async Task GuardAsync(Func<Task> step)
    {
        try { await step(); }
        catch (OperationCanceledException) when (_closed.IsCancellationRequested) { }
        catch (Exception e)
        {
            Log.Write("Update: " + e.Message);
            (_progress.IsVisible, _action.IsVisible, _close.Content) = (false, false, "Schließen");
            _text.Text = "Das hat nicht geklappt: " + e.Message;
        }
    }
}
