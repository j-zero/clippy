using Clippy.Core.Automation;
using Clippy.Core.Capture;
using Clippy.Core.Config;
using Tmds.DBus.Protocol;

namespace Clippy.App.Platform.Linux;

/// <summary>KDE and GNOME integration via D-Bus. Each feature is optional: if one fails, the others keep working.</summary>
[System.Runtime.Versioning.SupportedOSPlatform("linux")]
public sealed class LinuxDesktop : IDesktop, IPathMethodHandler, IDisposable
{
    public const string AppId = Program.AppId;
    private const string AppPath = "/org/clippy/App";
    private const string Shortcuts = "org.freedesktop.portal.GlobalShortcuts", Remote = "org.freedesktop.portal.RemoteDesktop";
    private static readonly TimeSpan RecentWindow = TimeSpan.FromSeconds(2);

    private readonly DBusConnection _bus = new(DBusAddress.Session ?? throw new InvalidOperationException("Kein D-Bus-Sitzungsbus."));
    private readonly Portal _portal;
    private readonly string _tokenFile, _trayHintFile, _picturesDir;
    private readonly SemaphoreSlim _remoteLock = new(1);
    private readonly Dictionary<uint, Action> _notificationClicks = [];
    private SourceWindow _previous = SourceWindow.Unknown;
    private DateTime _switchedAt;
    private TaskCompletionSource _hotkeyReleased = new();
    private string? _remoteSession;
    private IDisposable? _remoteClosed;
    private bool _kwinScript;

    public LinuxDesktop(AppPaths paths)
    {
        _portal = new Portal(_bus);
        _tokenFile = Path.Combine(paths.ConfigDir, ".remote-desktop-token");
        _trayHintFile = Path.Combine(paths.ConfigDir, ".tray-hint");
        _picturesDir = paths.PicturesDir;
    }

    public event Action<Hotkey>? HotkeyPressed;
    /// <summary>Another instance was started with these arguments.</summary>
    public event Action<string[]>? Activated;

    public SourceWindow ActiveWindow { get; private set; } = SourceWindow.Unknown;

    /// <summary>Returns false if Clippy is already running; the arguments were then passed on to it.</summary>
    public async Task<bool> ConnectAsync(string[] args)
    {
        await _bus.ConnectAsync();
        _bus.AddMethodHandler(this);
        if (await _bus.TryRequestNameAsync(AppId, RequestNameOptions.None)) return true;
        await _portal.CallAsync(AppId, "Open", "as", (ref w) => w.WriteArray(args), AppId, AppPath);
        return false;
    }

    public void StartIntegration()
    {
        Log.Observe(WatchNotificationsAsync(), "Benachrichtigungen");
        if (IsGnome) GnomeExtension.Refresh(); // it reports to us as soon as we are running
        else Log.Observe(InstallKWinScriptAsync(), "Aktives Fenster");
        Log.Observe(ExplainMissingTrayAsync(), "Systembereich");
        Log.Observe(BindHotkeysOrExplainAsync(), "Globale Hotkeys");
    }

    private static bool IsGnome => (Environment.GetEnvironmentVariable("XDG_CURRENT_DESKTOP") ?? "").Split(':').Contains("GNOME", StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<DesktopOption> Options => !IsGnome ? [] :
    [
        new("Aktives Programm erkennen",
            "Richtet eine kleine GNOME-Erweiterung ein. Ausgeschlossene Programme und Bedingungen in Aktionen brauchen sie. Wirkt nach der nächsten Anmeldung.",
            () => GnomeExtension.IsInstalled, GnomeExtension.SetAsync),
    ];

    /// <summary>GNOME shows no tray icons by itself. Said once, because otherwise Clippy seems not to have started.</summary>
    private async Task ExplainMissingTrayAsync()
    {
        if (File.Exists(_trayHintFile)) return;
        await Task.Delay(TimeSpan.FromSeconds(5)); // the tray may start after us when logging in
        if (await HasOwnerAsync("org.kde.StatusNotifierWatcher")) return;
        await NotifyAsync("Clippy läuft im Hintergrund", "Meta+Einfg oder ein weiterer Start öffnet das Schnellmenü. Dieser Desktop zeigt kein Symbol an. "
            + "Unter GNOME bringt die Erweiterung „AppIndicator“ das Symbol zurück.");
        await File.WriteAllTextAsync(_trayHintFile, "");
    }

    private Task<bool> HasOwnerAsync(string name)
    {
        using var w = _bus.GetMessageWriter();
        w.WriteMethodCallHeader("org.freedesktop.DBus", "/org/freedesktop/DBus", "org.freedesktop.DBus", "NameHasOwner", "s", MessageFlags.None);
        w.WriteString(name);
        return _bus.CallMethodAsync(w.CreateMessage(), static (Message m, object? _) => m.GetBodyReader().ReadBool());
    }

    // --- Calls we receive ---

    string IPathMethodHandler.Path => AppPath;
    bool IPathMethodHandler.HandlesChildPaths => false;

    ValueTask IPathMethodHandler.HandleMethodAsync(MethodContext context)
    {
        if (context.Request.InterfaceAsString != AppId) return default;
        var reader = context.Request.GetBodyReader();
        switch (context.Request.MemberAsString, context.Request.SignatureAsString)
        {
            case ("Open", "as"): Activated?.Invoke(reader.ReadArrayOfString()); break;
            case ("ActiveWindow", "sss"): SetActiveWindow(reader.ReadString(), reader.ReadString(), reader.ReadString()); break;
            default: return default;
        }
        if (!context.NoReplyExpected)
        {
            using var writer = context.CreateReplyWriter(null!);
            context.Reply(writer.CreateMessage());
        }
        return default;
    }

    // --- Active window ---

    private void SetActiveWindow(string windowClass, string title, string pid)
    {
        if (pid == Environment.ProcessId.ToString()) return;
        var window = new SourceWindow(ReadProc(pid, "comm")?.Trim() ?? windowClass, ReadProc(pid, "cmdline")?.Replace('\0', ' ').Trim(), title);
        if (window.ProcessName != ActiveWindow.ProcessName) (_previous, _switchedAt) = (ActiveWindow, DateTime.UtcNow);
        ActiveWindow = window;
    }

    private static string? ReadProc(string pid, string file)
    {
        if (!int.TryParse(pid, out var id) || id <= 0) return null;
        try { return File.ReadAllText($"/proc/{id}/{file}"); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>
    /// Screenshot tools often close their window before the image arrives, or never have one.
    /// So a window that just lost focus and a running Spectacle count as source, too.
    /// </summary>
    private SourceProcesses ClipboardSource(ClipboardSnapshot s)
    {
        if (IsGnome && s.Content.HasFlag(ClipboardContent.Image) && GnomeSavedScreenshot())
            return new SourceProcesses(LinuxScreenshotRule.GnomeShell, ActiveWindow.ProcessName);
        var owner = DateTime.UtcNow - _switchedAt < RecentWindow ? _previous.ProcessName : null;
        if (System.Diagnostics.Process.GetProcessesByName("spectacle") is { Length: > 0 } running)
        {
            owner = "spectacle";
            foreach (var p in running) p.Dispose();
        }
        return new SourceProcesses(owner, ActiveWindow.ProcessName);
    }

    public ClipboardChange Describe(ClipboardSnapshot s) => new(s.Content, s.IsOwn, ClipboardSource(s));

    /// <summary>GNOME copies a screenshot and saves it at the same time, in a subfolder of the pictures whose name depends on the language.</summary>
    private bool GnomeSavedScreenshot()
    {
        try
        {
            var since = DateTime.UtcNow - RecentWindow;
            return Directory.GetParent(_picturesDir) is { Exists: true } pictures && pictures.EnumerateDirectories()
                .Where(d => d.FullName != _picturesDir && d.LastWriteTimeUtc > since)
                .Any(d => d.EnumerateFiles("*.png").Any(f => f.LastWriteTimeUtc > since));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    public IScreenshotRule ScreenshotRule(Settings settings) => new LinuxScreenshotRule(settings.GetStrings("ScreenshotEnableProcess"));

    private async Task InstallKWinScriptAsync()
    {
        const string script = $$"""
            let current = null;
            function report() {
                const w = workspace.activeWindow;
                if (w) callDBus("{{AppId}}", "{{AppPath}}", "{{AppId}}", "ActiveWindow", String(w.resourceClass), String(w.caption), String(w.pid));
            }
            workspace.windowActivated.connect(w => {
                if (current) { try { current.captionChanged.disconnect(report); } catch (e) {} }
                current = w;
                if (w) w.captionChanged.connect(report);
                report();
            });
            report();
            """;
        var file = Path.Combine(Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR") ?? Path.GetTempPath(), "clippy-active-window.js");
        await File.WriteAllTextAsync(file, script);
        await KWinAsync("unloadScript", "s", (ref w) => w.WriteString(AppId));
        await KWinAsync("loadScript", "ss", (ref w) => { w.WriteString(file); w.WriteString(AppId); });
        await KWinAsync("start", "", (ref _) => { });
        _kwinScript = true;
    }

    private Task KWinAsync(string member, string signature, Portal.WriteBody write) =>
        _portal.CallAsync("org.kde.kwin.Scripting", member, signature, write, "org.kde.KWin", "/Scripting");

    // --- Hotkeys ---

    private static readonly (Hotkey Key, string Text, string Trigger)[] Bindings =
    [
        (Hotkey.QuickMenu, "Clippy-Schnellmenü öffnen", "LOGO+Insert"),
        (Hotkey.PastePlain, "Ohne Formatierung einfügen", "LOGO+Delete"),
        (Hotkey.MagicPaste, "Magic Paste: Zwischenablage als Tastatureingabe tippen", "LOGO+SHIFT+Insert"),
    ];

    /// <summary>The portal may fail or never answer, e.g. if its dialog cannot be shown. Nobody should have to guess why keys do nothing.</summary>
    private async Task BindHotkeysOrExplainAsync()
    {
        const string title = "Tastenkürzel sind nicht aktiv";
        var binding = BindHotkeysAsync();
        if (await Task.WhenAny(binding, Task.Delay(TimeSpan.FromMinutes(1))) != binding)
        {
            Log.Write("Globale Hotkeys: noch keine Antwort vom Desktop-Portal.");
            await NotifyAsync(title, "Bitte das Fenster des Systems bestätigen. Falls keines zu sehen ist, hilft es meist, sich neu anzumelden.");
        }
        try { await binding; }
        catch (Exception e) when (e is IOException or DBusErrorReplyException)
        {
            await NotifyAsync(title, e.Message);
            throw;
        }
    }

    private async Task BindHotkeysAsync()
    {
        try
        {
            // Lets the portal remember permissions for us. Needs the installed .desktop file.
            await _portal.CallAsync("org.freedesktop.host.portal.Registry", "Register", "sa{sv}",
                (ref w) => { w.WriteString(AppId); w.WriteDictionary(new Dictionary<string, VariantValue>()); });
        }
        catch (DBusErrorReplyException e) { Log.Write("Portal-Registrierung nicht möglich: " + e.Message); }

        await WatchAsync("Activated", key => Log.Observe(RaiseHotkeyAsync(key), "Hotkey"));
        await WatchAsync("Deactivated", _ => _hotkeyReleased.TrySetResult());

        var session = await _portal.CreateSessionAsync(Shortcuts);
        await _portal.RequestAsync(Shortcuts, "BindShortcuts", "oa(sa{sv})sa{sv}", (ref w, options) =>
        {
            w.WriteObjectPath(session);
            var list = w.WriteArrayStart(DBusType.Struct);
            foreach (var (key, text, trigger) in Bindings)
            {
                w.WriteStructureStart();
                w.WriteString(key.ToString());
                w.WriteDictionary(new Dictionary<string, VariantValue> { ["description"] = text, ["preferred_trigger"] = trigger });
            }
            w.WriteArrayEnd(list);
            w.WriteString("");
            w.WriteDictionary(options);
        });
        Log.Write("Globale Hotkeys aktiv.");

        async Task WatchAsync(string signal, Action<Hotkey> handler) => await _bus.AddMatchAsync(
            new MatchRule { Type = MessageType.Signal, Interface = Shortcuts, Member = signal, Path = Portal.ObjectPath },
            static (Message m, object? _) => { var r = m.GetBodyReader(); r.ReadObjectPathAsString(); return r.ReadString(); },
            (Notification<string> n) => { if (n.HasValue && Enum.TryParse<Hotkey>(n.Value, out var key)) handler(key); },
            emitOnCapturedContext: false, ObserverFlags.None);
    }

    /// <summary>
    /// Hotkeys that send keys wait for the release: with Meta still held down, our Shift+Insert would arrive
    /// as Meta+Shift+Insert, which is another hotkey.
    /// </summary>
    private async Task RaiseHotkeyAsync(Hotkey key)
    {
        if (key != Hotkey.QuickMenu)
        {
            var released = _hotkeyReleased = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            await Task.WhenAny(released.Task, Task.Delay(1000));
            await Task.Delay(150); // the modifier usually follows a moment after the main key
        }
        HotkeyPressed?.Invoke(key);
    }

    // --- Simulated input ---

    private const int ShiftKey = 0xffe1, ControlKey = 0xffe3, InsertKey = 0xff63;

    public Task PasteAsync(bool shiftInsert) => WithKeyboardAsync(async session =>
    {
        var (modifier, key) = shiftInsert ? (ShiftKey, InsertKey) : (ControlKey, 'v');
        await KeyAsync(session, modifier, true);
        try { await PressAsync(session, key); }
        finally { await KeyAsync(session, modifier, false); }
    });

    public Task TypeAsync(string text) => WithKeyboardAsync(async session =>
    {
        foreach (var rune in text.ReplaceLineEndings("\n").EnumerateRunes())
        {
            await PressAsync(session, KeySym(rune.Value));
            await Task.Delay(4); // some programs drop keys that arrive too quickly
        }
    });

    /// <summary>X11 keysym of a character: Latin-1 maps directly, everything else through the Unicode range.</summary>
    internal static int KeySym(int codePoint) => codePoint switch
    {
        '\n' => 0xff0d,
        '\t' => 0xff09,
        < 0x100 => codePoint,
        _ => 0x01000000 | codePoint,
    };

    private async Task PressAsync(string session, int keySym)
    {
        await KeyAsync(session, keySym, true);
        await KeyAsync(session, keySym, false);
    }

    private Task KeyAsync(string session, int keySym, bool down) =>
        _portal.CallAsync(Remote, "NotifyKeyboardKeysym", "oa{sv}iu", (ref w) =>
        {
            w.WriteObjectPath(session);
            w.WriteDictionary(new Dictionary<string, VariantValue>());
            w.WriteInt32(keySym);
            w.WriteUInt32(down ? 1u : 0u);
        });

    private async Task WithKeyboardAsync(Func<string, Task> use)
    {
        await _remoteLock.WaitAsync();
        try
        {
            _remoteSession ??= await StartRemoteSessionAsync();
            await use(_remoteSession);
        }
        finally
        {
            // GNOME shows a warning in the top bar as long as a session is open. Opening it again takes only a moment.
            if (IsGnome && _remoteSession is { } session) await EndRemoteSessionAsync(session);
            _remoteLock.Release();
        }
    }

    private async Task EndRemoteSessionAsync(string session)
    {
        _remoteSession = null;
        _remoteClosed?.Dispose();
        await Task.Delay(100); // the last keys may still be on their way
        try { await _portal.CallAsync("org.freedesktop.portal.Session", "Close", "", (ref _) => { }, path: session); }
        catch (DBusErrorReplyException e) { Log.Write("Eingabesitzung: " + e.Message); } // closed by the user in the meantime
    }

    /// <summary>Asks for permission on first use. The portal hands out a token so it only asks once.</summary>
    private async Task<string> StartRemoteSessionAsync()
    {
        var session = await _portal.CreateSessionAsync(Remote);
        var options = new Dictionary<string, VariantValue> { ["types"] = 1u, ["persist_mode"] = 2u };
        if (File.Exists(_tokenFile)) options["restore_token"] = await File.ReadAllTextAsync(_tokenFile);
        await _portal.RequestAsync(Remote, "SelectDevices", "oa{sv}",
            (ref w, o) => { w.WriteObjectPath(session); w.WriteDictionary(o); }, options);
        var result = await _portal.RequestAsync(Remote, "Start", "osa{sv}",
            (ref w, o) => { w.WriteObjectPath(session); w.WriteString(""); w.WriteDictionary(o); });
        if (result.TryGetValue("restore_token", out var token)) SaveToken(token.GetString());
        _remoteClosed = await _bus.AddMatchAsync(
            new MatchRule { Type = MessageType.Signal, Interface = "org.freedesktop.portal.Session", Member = "Closed", Path = session },
            (Notification _) => _remoteSession = null, emitOnCapturedContext: false, ObserverFlags.None);
        return session;
    }

    private void SaveToken(string token)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_tokenFile)!);
        File.Delete(_tokenFile);
        using var stream = new FileStream(_tokenFile, new FileStreamOptions
            { Mode = FileMode.CreateNew, Access = FileAccess.Write, UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite });
        stream.Write(System.Text.Encoding.UTF8.GetBytes(token));
    }

    // --- Notifications ---

    /// <summary>The body of a notification is markup. Not HtmlEncode: it also encodes umlauts, which GNOME then shows as codes.</summary>
    internal static string EscapeMarkup(string text) => text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");

    private const string Notifications = "org.freedesktop.Notifications", NotificationsPath = "/org/freedesktop/Notifications";

    public async Task NotifyAsync(string title, string text, Action? onClick = null)
    {
        var id = await _bus.CallMethodAsync(Message(), static (Message m, object? _) => m.GetBodyReader().ReadUInt32());
        if (onClick != null) lock (_notificationClicks) _notificationClicks[id] = onClick;

        MessageBuffer Message()
        {
            using var w = _bus.GetMessageWriter();
            w.WriteMethodCallHeader(Notifications, NotificationsPath, Notifications, "Notify", "susssasa{sv}i", MessageFlags.None);
            w.WriteString("Clippy");
            w.WriteUInt32(0);
            w.WriteString("edit-paste");
            w.WriteString(title);
            w.WriteString(EscapeMarkup(text));
            w.WriteArray(onClick == null ? [] : new[] { "default", "Öffnen" });
            w.WriteDictionary(new Dictionary<string, VariantValue> { ["desktop-entry"] = AppId });
            w.WriteInt32(-1);
            return w.CreateMessage();
        }
    }

    private async Task WatchNotificationsAsync()
    {
        await WatchAsync("ActionInvoked", id => { if (Take(id) is { } click) click(); });
        await WatchAsync("NotificationClosed", id => Take(id));

        async Task WatchAsync(string signal, Action<uint> handler) => await _bus.AddMatchAsync(
            new MatchRule { Type = MessageType.Signal, Interface = Notifications, Member = signal, Path = NotificationsPath },
            static (Message m, object? _) => m.GetBodyReader().ReadUInt32(),
            (Notification<uint> n) => { if (n.HasValue) handler(n.Value); }, emitOnCapturedContext: false, ObserverFlags.None);

        Action? Take(uint id) { lock (_notificationClicks) return _notificationClicks.Remove(id, out var click) ? click : null; }
    }

    public void Dispose()
    {
        if (_kwinScript) KWinAsync("unloadScript", "s", (ref w) => w.WriteString(AppId)).Wait(500);
        _bus.Dispose();
    }
}
