using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using System.Text.Json;
using Clippy.Core.Automation;
using Clippy.Core.Capture;
using Clippy.Core.Config;

namespace Clippy.App.Platform.Windows;

[SupportedOSPlatform("windows")]
internal sealed class WindowsDesktop : IDesktop, IDisposable
{
    private static readonly string InstanceName = $"Clippy-{Process.GetCurrentProcess().SessionId}-{Environment.UserName}";
    private readonly MessageWindow _window;
    private readonly Action<string, string, Action?> _showToast;
    private readonly CancellationTokenSource _stop = new();
    private readonly Mutex _instance = new(false, InstanceName);
    private SourceWindow _active = SourceWindow.Unknown;
    private Origin _origin = new(new SourceProcesses(null, null), false, 0, null);

    private sealed record Origin(SourceProcesses Source, bool HasOwnerWindow, long UpdateParameter, string? OwnerCommandLine);

    public WindowsDesktop(MessageWindow window, Action<string, string, Action?> showToast)
    {
        (_window, _showToast) = (window, showToast);
        // Has to be registered before the clipboard's own handler: the origin must be known when that one reads.
        window.Received += OnMessage;
    }

    public event Action<Hotkey>? HotkeyPressed;
    /// <summary>Another instance was started with these arguments.</summary>
    public event Action<string[]>? Activated;

    // --- Single instance ---

    /// <summary>Returns false if Clippy is already running; the arguments were then passed on to it.</summary>
    public bool Claim(string[] args)
    {
        bool isFirst;
        try { isFirst = _instance.WaitOne(0); }
        catch (AbandonedMutexException) { isFirst = true; } // the previous instance crashed
        if (isFirst) { Log.Observe(ListenAsync(), "Weitere Instanzen"); return true; }
        using var pipe = new NamedPipeClientStream(".", InstanceName, PipeDirection.Out, PipeOptions.CurrentUserOnly);
        pipe.Connect(3000);
        pipe.Write(JsonSerializer.SerializeToUtf8Bytes(args));
        return false;
    }

    private async Task ListenAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            await using var pipe = new NamedPipeServerStream(InstanceName, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.CurrentUserOnly | PipeOptions.Asynchronous);
            await pipe.WaitForConnectionAsync(_stop.Token);
            try { if (await JsonSerializer.DeserializeAsync<string[]>(pipe, cancellationToken: _stop.Token) is { } args) Activated?.Invoke(args); }
            catch (Exception e) when (e is JsonException or IOException) { Log.Write("Weitere Instanz: " + e.Message); }
        }
    }

    // --- Messages ---

    private static readonly (Hotkey Key, uint Modifiers, uint Code, string Name)[] Hotkeys =
    [
        (Hotkey.QuickMenu, Win32.ModWin, Win32.VkInsert, "Win+Einfg"),
        (Hotkey.PastePlain, Win32.ModWin, Win32.VkDelete, "Win+Entf"),
        (Hotkey.MagicPaste, Win32.ModWin | Win32.ModShift, Win32.VkInsert, "Win+Umschalt+Einfg"),
    ];

    public void StartIntegration() => Log.Observe(_window.InvokeAsync(() =>
    {
        foreach (var (key, modifiers, code, name) in Hotkeys)
            if (!Win32.RegisterHotKey(_window.Handle, (int)key, modifiers | Win32.ModNoRepeat, code))
                Log.Write($"{name} ist bereits durch ein anderes Programm belegt.");
        return 0;
    }), "Globale Hotkeys");

    private void OnMessage(uint message, nint w)
    {
        if (message == Win32.WmHotkey) { HotkeyPressed?.Invoke((Hotkey)(int)w); return; }
        // Collected right now, because the owner may be gone or another window active by the time the content is read.
        var owner = Win32.GetClipboardOwner();
        var process = 0;
        if (owner != 0) Win32.GetWindowThreadProcessId(owner, out process);
        _origin = new Origin(new SourceProcesses(ProcessName(process), ActiveWindow.ProcessName), owner != 0, w,
            process == 0 ? null : Win32.CommandLine(process));
    }

    public ClipboardChange Describe(ClipboardSnapshot s) => new WindowsClipboardChange(s.Content, s.IsOwn, _origin.Source,
        _origin.HasOwnerWindow, _origin.UpdateParameter, _origin.OwnerCommandLine, IsRunning("SnippingTool"));

    public IScreenshotRule ScreenshotRule(Settings settings) => new WindowsScreenshotRule(
        settings.GetStrings("ScreenshotEnableProcess"), settings.GetStrings("ScreenshotForegroundProcessBlacklist"));

    /// <summary>The active window, or the last one that was not our own.</summary>
    public SourceWindow ActiveWindow
    {
        get
        {
            var window = Win32.GetForegroundWindow();
            if (window == 0) return _active;
            Win32.GetWindowThreadProcessId(window, out var process);
            if (process == Environment.ProcessId) return _active;
            var title = new char[512];
            var length = Win32.GetWindowText(window, title, title.Length);
            return _active = new SourceWindow(ProcessName(process), Win32.CommandLine(process), new string(title, 0, length));
        }
    }

    private static string? ProcessName(int id)
    {
        if (id == 0) return null;
        try { using var p = Process.GetProcessById(id); return p.ProcessName; }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException) { return null; }
    }

    private static bool IsRunning(string name)
    {
        var processes = Process.GetProcessesByName(name);
        foreach (var p in processes) p.Dispose();
        return processes.Length > 0;
    }

    public Task NotifyAsync(string title, string text, Action? onClick = null)
    {
        _showToast(title, text, onClick);
        return Task.CompletedTask;
    }

    // --- Simulated input ---

    public async Task PasteAsync(bool shiftInsert)
    {
        await ModifiersReleasedAsync();
        var (modifier, key) = shiftInsert ? (Win32.VkShift, Win32.VkInsert) : (Win32.VkControl, Win32.VkV);
        Send(Key(modifier), Key(key), Key(key, up: true), Key(modifier, up: true));
    }

    public async Task TypeAsync(string text)
    {
        await ModifiersReleasedAsync();
        foreach (var c in text.ReplaceLineEndings("\n"))
        {
            if (c is '\n' or '\t')
            {
                var key = c == '\n' ? Win32.VkReturn : Win32.VkTab;
                Send(Key(key), Key(key, up: true));
            }
            else Send(Unicode(c), Unicode(c, up: true));
            await Task.Delay(2); // some programs drop keys that arrive too quickly
        }
    }

    /// <summary>With the hotkey's Win key still held down, our keys would trigger something else.</summary>
    private static async Task ModifiersReleasedAsync()
    {
        int[] modifiers = [Win32.VkLeftWin, Win32.VkRightWin, Win32.VkShift, Win32.VkControl, Win32.VkAlt];
        for (var i = 0; i < 100 && modifiers.Any(m => Win32.GetAsyncKeyState(m) < 0); i++) await Task.Delay(20);
    }

    private const uint Keyboard = 1, Extended = 1, Up = 2, UnicodeScan = 4;

    private static Win32.KeyInput Key(ushort key, bool up = false) => new()
        { Type = Keyboard, Key = key, Flags = (up ? Up : 0) | (key == Win32.VkInsert ? Extended : 0) }; // otherwise it is 0 on the number pad

    private static Win32.KeyInput Unicode(char c, bool up = false) => new() { Type = Keyboard, Scan = c, Flags = UnicodeScan | (up ? Up : 0) };

    private static void Send(params Win32.KeyInput[] keys)
    {
        if (Win32.SendInput((uint)keys.Length, keys, Marshal.SizeOf<Win32.KeyInput>()) != keys.Length)
            throw new IOException("Windows hat die Tastatureingabe blockiert, z. B. weil das Zielprogramm als Administrator läuft.");
    }

    public void Dispose()
    {
        _stop.Cancel();
        _instance.Dispose();
    }
}
