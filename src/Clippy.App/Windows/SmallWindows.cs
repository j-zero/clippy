using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Clippy.App.Platform;

namespace Clippy.App.Windows;

/// <summary>Asks for the date and time of a DTPICKER placeholder.</summary>
public sealed class DateTimeWindow : Window
{
    private readonly TaskCompletionSource<string?> _result = new();

    public DateTimeWindow(string format)
    {
        Title = "Datum und Uhrzeit wählen - Clippy";
        Icon = Icons.WindowIcon();
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Topmost = true;
        var date = new CalendarDatePicker { SelectedDate = DateTime.Today, HorizontalAlignment = HorizontalAlignment.Stretch };
        var time = new TimePicker { SelectedTime = DateTime.Now.TimeOfDay, ClockIdentifier = "24HourClock", UseSeconds = true };
        var ok = new Button { Content = "Einfügen", IsDefault = true, Classes = { "accent" } };
        var cancel = new Button { Content = "Abbrechen", IsCancel = true };
        ok.Click += (_, _) =>
        {
            var value = (date.SelectedDate ?? DateTime.Today).Date + (time.SelectedTime ?? TimeSpan.Zero);
            _result.TrySetResult(value.ToString(format, CultureInfo.CurrentCulture));
            Close();
        };
        cancel.Click += (_, _) => Close();
        Closed += (_, _) => _result.TrySetResult(null);
        Content = new StackPanel
        {
            Margin = new Thickness(12), Spacing = 8,
            Children = { date, time, new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { ok, cancel } } },
        };
    }

    public Task<string?> AskAsync()
    {
        Show();
        Activate();
        return _result.Task;
    }
}

/// <summary>Shows the log and which program Clippy currently considers active, which helps to write conditions for actions.</summary>
public sealed class DebugWindow : Window
{
    public DebugWindow(IDesktop desktop)
    {
        Title = "Debugfenster - Clippy";
        Icon = Icons.WindowIcon();
        (Width, Height) = (760, 460);
        var active = new SelectableTextBlock { Margin = new Thickness(8), TextWrapping = TextWrapping.Wrap };
        var log = new TextBox { IsReadOnly = true, AcceptsReturn = true, FontFamily = new FontFamily("monospace"), Text = Log.All() };
        var root = new DockPanel();
        DockPanel.SetDock(active, Dock.Top);
        root.Children.AddRange([active, log]);
        Content = root;

        var timer = new DispatcherTimer(TimeSpan.FromMilliseconds(500), DispatcherPriority.Background, (_, _) => ShowActive());
        timer.Start();
        ShowActive();
        Log.Added += OnLog;
        Closed += (_, _) => { timer.Stop(); Log.Added -= OnLog; };

        void OnLog(string _) => Dispatcher.UIThread.Post(() => { log.Text = Log.All(); log.CaretIndex = log.Text.Length; });
        void ShowActive()
        {
            var w = desktop.ActiveWindow;
            active.Text = $"Aktives Fenster\nProcessName: {w.ProcessName}\nWindowTitle: {w.Title}\nBefehlszeile: {w.CommandLine}";
        }
    }
}
