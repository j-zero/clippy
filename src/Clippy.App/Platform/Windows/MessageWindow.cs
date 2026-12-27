using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Clippy.App.Platform.Windows;

/// <summary>
/// Hidden window with its own thread. It owns our clipboard data and receives clipboard and hotkey messages,
/// so none of this depends on the UI thread being responsive.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class MessageWindow : IDisposable
{
    private static int _instances;
    private readonly ConcurrentQueue<Action> _work = new();
    private readonly TaskCompletionSource<nint> _created = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private static readonly List<Win32.WindowProcedure> Procedures = []; // late messages may arrive after Dispose
    private readonly Win32.WindowProcedure _procedure; // must stay referenced as long as Windows calls it

    public MessageWindow()
    {
        _procedure = Procedure;
        lock (Procedures) Procedures.Add(_procedure);
        var thread = new Thread(Run) { IsBackground = true, Name = "Clippy messages" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Handle = _created.Task.GetAwaiter().GetResult();
    }

    public nint Handle { get; }

    /// <summary>Message id and wParam. Raised on the message thread.</summary>
    public event Action<uint, nint>? Received;

    public Task<T> InvokeAsync<T>(Func<T> function)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        _work.Enqueue(() =>
        {
            try { done.SetResult(function()); }
            catch (Exception e) { done.SetException(e); }
        });
        Win32.PostMessage(Handle, Win32.WmApp, 0, 0);
        return done.Task;
    }

    private void Run()
    {
        try
        {
            const nint messageOnly = -3;
            // A window class is bound to the procedure of the instance that registered it, so every instance needs its own.
            var name = "ClippyMessageWindow" + Interlocked.Increment(ref _instances);
            var instance = Win32.GetModuleHandle(null);
            var className = Marshal.StringToHGlobalUni(name); // belongs to the class, which lives as long as the process
            var windowClass = new Win32.WindowClass { Procedure = Marshal.GetFunctionPointerForDelegate(_procedure), Instance = instance, ClassName = className };
            if (Win32.RegisterClass(windowClass) == 0) throw Win32.LastError("RegisterClass");
            var window = Win32.CreateWindowEx(0, name, null, 0, 0, 0, 0, 0, messageOnly, 0, instance, 0);
            if (window == 0) throw Win32.LastError("CreateWindowEx");
            _created.SetResult(window);
        }
        catch (Exception e) { _created.SetException(e); return; }
        while (Win32.GetMessage(out var message, 0, 0, 0) > 0) Win32.DispatchMessage(message);
    }

    private nint Procedure(nint window, uint message, nint w, nint l)
    {
        try
        {
            if (message == Win32.WmApp) while (_work.TryDequeue(out var action)) action();
            else if (message is Win32.WmClipboardUpdate or Win32.WmHotkey) Received?.Invoke(message, w);
        }
        catch (Exception e) { Log.Write("Nachrichtenfenster: " + e.Message); } // must not cross into native code
        return Win32.DefWindowProc(window, message, w, l);
    }

    public void Dispose() => _ = InvokeAsync(() => { Win32.PostQuitMessage(0); return 0; });
}
