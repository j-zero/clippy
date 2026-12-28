using System.Runtime.InteropServices;
using System.Text;

namespace Clippy.App.Platform.Linux;

/// <summary>
/// For X11 sessions and for GNOME, which keeps the clipboards of Wayland and X11 in step. Unlike on Wayland, every X11
/// program may read the clipboard at any time. Needs xclip; changes are reported by the X server itself.
/// </summary>
internal sealed partial class X11Clipboard : IClipboardTool
{
    private static readonly string[] Selection = ["-selection", "clipboard", "-t"];

    public Task<byte[]> ListTypesAsync() => ReadAsync("TARGETS");
    public Task<byte[]> ReadAsync(string type) => ClipboardTool.OutputAsync("xclip", ["-o", .. Selection, type]);

    /// <summary>X11 programs ask for text as UTF8_STRING; the compositor offers it to Wayland programs as text/plain.</summary>
    public Task WriteAsync(string type, byte[] content) =>
        ClipboardTool.InputAsync(content, "xclip", ["-i", .. Selection, type == "text/plain" ? "UTF8_STRING" : type]);

    public Task ClearAsync()
    {
        using var x = new Connection();
        SetSelectionOwner(x.Handle, 0, x.Clipboard, 0);
        x.Sync();
        return Task.CompletedTask;
    }

    public Task WatchAsync(Action changed, CancellationToken stop)
    {
        var x = new Connection();
        var ended = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        // A thread of its own, because waiting for events blocks. It ends with the program or the X server.
        new Thread(() =>
        {
            using (x)
            {
                const uint ownerSet = 1, ownerWindowDestroyed = 2, ownerGone = 4;
                Free(QueryVersionReply(x.Handle, QueryVersion(x.Handle, 5, 0), 0));
                SelectSelectionInput(x.Handle, x.Root, x.Clipboard, ownerSet | ownerWindowDestroyed | ownerGone);
                Flush(x.Handle);
                changed(); // what is there already, as on Wayland
                while (WaitForEvent(x.Handle) is var e && e != 0)
                {
                    Free(e);
                    if (!stop.IsCancellationRequested) changed();
                }
            }
            ended.TrySetResult();
        }) { IsBackground = true, Name = "X11-Zwischenablage" }.Start();
        return ended.Task.WaitAsync(stop);
    }

    /// <summary>xcb instead of Xlib: Xlib ends the whole program when the connection is lost.</summary>
    private sealed class Connection : IDisposable
    {
        public Connection()
        {
            Handle = Connect(null, 0);
            if (HasError(Handle) != 0)
            {
                Disconnect(Handle);
                throw new IOException("Keine Verbindung zum X-Server. Unter GNOME wird dafür XWayland benötigt.");
            }
            Root = (uint)Marshal.ReadInt32(SetupRoots(GetSetup(Handle)).Data);
            var name = Encoding.ASCII.GetBytes("CLIPBOARD");
            var reply = InternAtomReply(Handle, InternAtom(Handle, 0, (ushort)name.Length, name), 0);
            if (reply == 0) throw new IOException("Der X-Server antwortet nicht.");
            Clipboard = (uint)Marshal.ReadInt32(reply, 8);
            Free(reply);
        }

        public nint Handle { get; }
        public uint Root { get; }
        public uint Clipboard { get; }

        /// <summary>Waits until everything sent before has been processed.</summary>
        public void Sync() => Free(InputFocusReply(Handle, GetInputFocus(Handle), 0));
        public void Dispose() => Disconnect(Handle);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Cookie { public uint Sequence; }

    [StructLayout(LayoutKind.Sequential)]
    private struct Screens { public nint Data; public int Remaining, Index; }

    private const string Xcb = "libxcb.so.1", Xfixes = "libxcb-xfixes.so.0";

    [LibraryImport(Xcb, EntryPoint = "xcb_connect", StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint Connect(string? display, nint screen);
    [LibraryImport(Xcb, EntryPoint = "xcb_connection_has_error")]
    private static partial int HasError(nint c);
    [LibraryImport(Xcb, EntryPoint = "xcb_disconnect")]
    private static partial void Disconnect(nint c);
    [LibraryImport(Xcb, EntryPoint = "xcb_get_setup")]
    private static partial nint GetSetup(nint c);
    [LibraryImport(Xcb, EntryPoint = "xcb_setup_roots_iterator")]
    private static partial Screens SetupRoots(nint setup);
    [LibraryImport(Xcb, EntryPoint = "xcb_intern_atom")]
    private static partial Cookie InternAtom(nint c, byte onlyIfExists, ushort length, byte[] name);
    [LibraryImport(Xcb, EntryPoint = "xcb_intern_atom_reply")]
    private static partial nint InternAtomReply(nint c, Cookie cookie, nint error);
    [LibraryImport(Xcb, EntryPoint = "xcb_set_selection_owner")]
    private static partial Cookie SetSelectionOwner(nint c, uint owner, uint selection, uint time);
    [LibraryImport(Xcb, EntryPoint = "xcb_get_input_focus")]
    private static partial Cookie GetInputFocus(nint c);
    [LibraryImport(Xcb, EntryPoint = "xcb_get_input_focus_reply")]
    private static partial nint InputFocusReply(nint c, Cookie cookie, nint error);
    [LibraryImport(Xcb, EntryPoint = "xcb_flush")]
    private static partial int Flush(nint c);
    [LibraryImport(Xcb, EntryPoint = "xcb_wait_for_event")]
    private static partial nint WaitForEvent(nint c);
    [LibraryImport(Xfixes, EntryPoint = "xcb_xfixes_query_version")]
    private static partial Cookie QueryVersion(nint c, uint major, uint minor);
    [LibraryImport(Xfixes, EntryPoint = "xcb_xfixes_query_version_reply")]
    private static partial nint QueryVersionReply(nint c, Cookie cookie, nint error);
    [LibraryImport(Xfixes, EntryPoint = "xcb_xfixes_select_selection_input")]
    private static partial Cookie SelectSelectionInput(nint c, uint window, uint selection, uint mask);
    [LibraryImport("libc", EntryPoint = "free")]
    private static partial void Free(nint memory);
}
