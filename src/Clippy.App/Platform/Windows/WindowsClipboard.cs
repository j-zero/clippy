using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using Clippy.Core.Capture;
using Clippy.Core.Imaging;
using Clippy.Core.Text;
using SkiaSharp;

namespace Clippy.App.Platform.Windows;

/// <summary>Clipboard through the Win32 API, following the approach of ConsoleUtils/kb.</summary>
[SupportedOSPlatform("windows")]
internal sealed class WindowsClipboard(MessageWindow window) : ISystemClipboard
{
    private const uint Dib = 8, UnicodeText = 13, FileDrop = 15;
    private static readonly uint Png = Win32.RegisterClipboardFormat("PNG");
    private static readonly uint Html = Win32.RegisterClipboardFormat("HTML Format");
    private static readonly uint DropEffect = Win32.RegisterClipboardFormat("Preferred DropEffect");
    // How password managers mark their data:
    // https://learn.microsoft.com/windows/win32/dataxchg/clipboard-formats#cloud-clipboard-and-clipboard-history-formats
    private static readonly uint NoMonitoring = Win32.RegisterClipboardFormat("ExcludeClipboardContentFromMonitorProcessing");
    private static readonly uint HistoryAllowed = Win32.RegisterClipboardFormat("CanIncludeInClipboardHistory");
    private static readonly uint ViewerIgnore = Win32.RegisterClipboardFormat("Clipboard Viewer Ignore");

    public event Action? Changed;

    public void StartWatching()
    {
        window.Received += (message, _) => { if (message == Win32.WmClipboardUpdate) Changed?.Invoke(); };
        Log.Observe(window.InvokeAsync(() => Win32.AddClipboardFormatListener(window.Handle) ? 0 : throw Win32.LastError("Zwischenablage überwachen")), "Zwischenablage");
        Changed?.Invoke();
    }

    public Task<ClipboardSnapshot> ReadAsync() => WithClipboard(() =>
    {
        var files = Read(FileDrop) is { } drop ? ParseFileDrop(drop) : [];
        var text = Read(UnicodeText) is { } bytes ? Until0(Encoding.Unicode.GetString(bytes)).ReplaceLineEndings("\n") : null;
        var content = ClipboardContent.None;
        if (files.Count > 0) content |= ClipboardContent.Files;
        if (text != null) content |= ClipboardContent.Text;
        if (Has(Png) || Has(Dib)) content |= ClipboardContent.Image;
        var secret = Has(NoMonitoring) || Has(ViewerIgnore) || Read(HistoryAllowed) is [0, ..];
        return new ClipboardSnapshot(content, text, files, Win32.GetClipboardOwner() == window.Handle, secret);
    });

    public async Task<SKBitmap?> GetImageAsync()
    {
        // PNG keeps the transparency, the bitmap is the fallback every program provides.
        var (png, dib) = await WithClipboard(() => (Read(Png), Read(Dib)));
        return (png == null ? null : ImageFile.Decode(png)) ?? (dib == null ? null : ImageFile.DecodeDib(dib));
    }

    public Task SetImageAsync(SKBitmap image) => WriteAsync((Png, ImageFile.Encode(image, ".png")), (Dib, ImageFile.EncodeDib(image)));
    public Task SetTextAsync(string text) => WriteAsync((UnicodeText, TextBytes(text)));

    public Task SetHtmlAsync(string html) =>
        WriteAsync((Html, Encoding.UTF8.GetBytes(HtmlFormat.Build(html) + "\0")), (UnicodeText, TextBytes(HtmlFormat.ToPlainText(html))));

    public Task SetFilesAsync(IEnumerable<string> paths) => WriteAsync((FileDrop, BuildFileDrop(paths)), (DropEffect, [1, 0, 0, 0])); // copy

    public Task ClearAsync() => WriteAsync();

    private static byte[] TextBytes(string text) => Encoding.Unicode.GetBytes(text.ReplaceLineEndings("\r\n") + "\0");
    private static string Until0(string s) => s.IndexOf('\0') is >= 0 and var end ? s[..end] : s;

    // --- DROPFILES: 20 bytes header, then the paths, each terminated by a zero and followed by another one ---

    internal static byte[] BuildFileDrop(IEnumerable<string> paths)
    {
        var header = new byte[20];
        header[0] = 20; // offset of the paths
        header[16] = 1; // UTF-16
        return [.. header, .. Encoding.Unicode.GetBytes(string.Concat(paths.Select(p => p + "\0")) + "\0")];
    }

    internal static IReadOnlyList<string> ParseFileDrop(byte[] data)
    {
        if (data.Length < 20) return [];
        var encoding = data[16] != 0 ? Encoding.Unicode : Encoding.Latin1;
        var all = encoding.GetString(data.AsSpan(Math.Clamp(BitConverter.ToInt32(data), 0, data.Length)));
        var end = all.IndexOf("\0\0", StringComparison.Ordinal);
        return (end < 0 ? all : all[..end]).Split('\0', StringSplitOptions.RemoveEmptyEntries);
    }

    // --- Raw access, always on the message thread and always between open and close ---

    private Task<T> WithClipboard<T>(Func<T> action) => window.InvokeAsync(() =>
    {
        // Another program may hold the clipboard for a moment.
        for (var attempt = 1; !Win32.OpenClipboard(window.Handle); attempt++)
        {
            if (attempt == 10) throw new IOException("Die Zwischenablage ist durch ein anderes Programm gesperrt.");
            Thread.Sleep(25);
        }
        try { return action(); }
        finally { Win32.CloseClipboard(); }
    });

    private static bool Has(uint format) => Win32.IsClipboardFormatAvailable(format);

    private static byte[]? Read(uint format)
    {
        if (!Has(format)) return null;
        var memory = Win32.GetClipboardData(format);
        var pointer = memory == 0 ? 0 : Win32.GlobalLock(memory);
        if (pointer == 0) return null;
        try
        {
            var bytes = new byte[(int)Win32.GlobalSize(memory)];
            Marshal.Copy(pointer, bytes, 0, bytes.Length);
            return bytes;
        }
        finally { Win32.GlobalUnlock(memory); }
    }

    private Task WriteAsync(params (uint Format, byte[] Data)[] formats) => WithClipboard(() =>
    {
        if (!Win32.EmptyClipboard()) throw Win32.LastError("Zwischenablage leeren");
        foreach (var (format, data) in formats) Write(format, data);
        return 0;
    });

    private static void Write(uint format, byte[] data)
    {
        const uint moveable = 2;
        var memory = Win32.GlobalAlloc(moveable, (nuint)data.Length);
        if (memory == 0) throw Win32.LastError("Speicher anfordern");
        Marshal.Copy(data, 0, Win32.GlobalLock(memory), data.Length);
        Win32.GlobalUnlock(memory);
        if (Win32.SetClipboardData(format, memory) != 0) return; // now owned by Windows
        var error = Win32.LastError("Zwischenablage setzen");
        Win32.GlobalFree(memory);
        throw error;
    }
}
