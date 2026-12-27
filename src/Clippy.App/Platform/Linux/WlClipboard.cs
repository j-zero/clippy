using System.Diagnostics;
using System.Text;
using Clippy.Core.Capture;
using Clippy.Core.Imaging;
using SkiaSharp;

namespace Clippy.App.Platform.Linux;

/// <summary>
/// Clipboard via wl-clipboard. Avalonia's own clipboard only works while one of our windows has the focus,
/// which a tray application usually does not have on Wayland.
/// </summary>
public sealed class WlClipboard : ISystemClipboard, IDisposable
{
    private const string UriList = "text/uri-list", PlainText = "text/plain;charset=utf-8";
    private readonly CancellationTokenSource _stop = new();
    private readonly OwnWrites _own = new();

    public event Action? Changed;

    public void StartWatching() => _ = WatchAsync();

    private async Task WatchAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            try
            {
                using var p = Start("wl-paste", ["--watch", "echo"], input: false);
                await using var kill = _stop.Token.Register(() => { try { p.Kill(true); } catch (InvalidOperationException) { } });
                while (await p.StandardOutput.ReadLineAsync(_stop.Token) != null) Changed?.Invoke();
            }
            catch (OperationCanceledException) { return; }
            catch (System.ComponentModel.Win32Exception)
            {
                Log.Write("wl-paste nicht gefunden. Bitte das Paket wl-clipboard installieren.");
                return;
            }
            Log.Write("wl-paste wurde beendet, neuer Versuch in 2 s.");
            await Task.Delay(2000);
        }
    }

    public async Task<ClipboardSnapshot> ReadAsync()
    {
        var version = _own.Version;
        var types = await TypesAsync();
        var content = ClipboardContent.None;
        string? text = null;
        IReadOnlyList<string> files = [];
        byte[] raw = [];
        if (types.Contains(UriList))
        {
            raw = await RunRead("--no-newline", "--type", UriList);
            files = ParseUriList(Encoding.UTF8.GetString(raw));
            if (files.Count > 0) content |= ClipboardContent.Files;
        }
        if (ImageType(types) is { } imageType && files.Count == 0)
        {
            content |= ClipboardContent.Image;
            raw = await RunRead("--type", imageType);
        }
        else if (files.Count == 0 && types.Any(t => t.StartsWith("text/plain") || t is "UTF8_STRING" or "STRING" or "text/html"))
        {
            content |= ClipboardContent.Text;
            var type = types.FirstOrDefault(t => t == PlainText) ?? types.FirstOrDefault(t => t.StartsWith("text/plain"))
                ?? types.FirstOrDefault(t => t is "UTF8_STRING" or "STRING") ?? "text/html";
            raw = await RunRead("--no-newline", "--type", type);
            text = Encoding.UTF8.GetString(raw);
        }
        return new ClipboardSnapshot(content, text, files, _own.IsOwn(raw, version), types.Contains("x-kde-passwordManagerHint"));
    }

    public async Task<SKBitmap?> GetImageAsync() =>
        ImageType(await TypesAsync()) is { } type ? ImageFile.Decode(await RunRead("--type", type)) : null;

    public Task SetImageAsync(SKBitmap image) => WriteAsync("image/png", ImageFile.Encode(image, ".png"));
    public Task SetTextAsync(string text) => WriteAsync("text/plain", Encoding.UTF8.GetBytes(text));
    public Task SetHtmlAsync(string html) => WriteAsync("text/html", Encoding.UTF8.GetBytes(html));
    public Task SetFilesAsync(IEnumerable<string> paths) =>
        WriteAsync(UriList, Encoding.UTF8.GetBytes(string.Concat(paths.Select(p => new Uri(p).AbsoluteUri + "\r\n"))));

    public async Task ClearAsync()
    {
        using var p = Process.Start("wl-copy", ["--clear"]);
        await p.WaitForExitAsync();
    }

    public void Dispose() => _stop.Cancel();

    internal static IReadOnlyList<string> ParseUriList(string list) => list.Split('\n', StringSplitOptions.TrimEntries)
        .Where(l => l.StartsWith("file://")).Select(l => new Uri(l).LocalPath).ToList();

    private static string? ImageType(string[] types) =>
        types.Contains("image/png") ? "image/png" : types.FirstOrDefault(t => t.StartsWith("image/") && t != "image/svg+xml");

    private static async Task<string[]> TypesAsync() =>
        Encoding.UTF8.GetString(await RunRead("--list-types")).Split('\n', StringSplitOptions.RemoveEmptyEntries);

    private static async Task<byte[]> RunRead(params string[] args)
    {
        using var p = Start("wl-paste", args, input: false);
        using var buffer = new MemoryStream();
        await p.StandardOutput.BaseStream.CopyToAsync(buffer);
        await p.WaitForExitAsync();
        return p.ExitCode == 0 ? buffer.ToArray() : [];
    }

    private async Task WriteAsync(string type, byte[] content)
    {
        _own.Written(content);
        using var p = Start("wl-copy", ["--type", type], input: true);
        await p.StandardInput.BaseStream.WriteAsync(content);
        p.StandardInput.Close();
        await p.WaitForExitAsync();
        _own.Written(content); // a read during the write may still have seen the old content
        if (p.ExitCode != 0) throw new IOException("wl-copy konnte die Zwischenablage nicht setzen.");
    }

    // wl-copy stays in the background to serve the content, so only redirect streams we really use.
    private static Process Start(string program, IEnumerable<string> args, bool input) =>
        Process.Start(new ProcessStartInfo(program, args) { RedirectStandardInput = input, RedirectStandardOutput = !input })!;
}
