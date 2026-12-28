using System.Text;
using Clippy.Core.Capture;
using Clippy.Core.Imaging;
using SkiaSharp;

namespace Clippy.App.Platform.Linux;

/// <summary>
/// Clipboard via external tools. Avalonia's own clipboard only works while one of our windows has the focus,
/// which a tray application usually does not have on Wayland.
/// </summary>
public sealed class LinuxClipboard : ISystemClipboard, IDisposable
{
    private const string UriList = "text/uri-list", PlainText = "text/plain;charset=utf-8";
    private readonly IClipboardTool _tool = ClipboardTool.ForThisDesktop();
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
                await _tool.WatchAsync(() => Changed?.Invoke(), _stop.Token);
                Log.Write("Überwachung der Zwischenablage beendet, neuer Versuch in 2 s.");
            }
            catch (OperationCanceledException) { return; }
            catch (Exception e) when (e is FileNotFoundException or DllNotFoundException)
            {
                Log.Write("Zwischenablage: " + e.Message);
                return;
            }
            catch (IOException e) { Log.Write($"Zwischenablage: {e.Message} Neuer Versuch in 2 s."); }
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
            raw = await _tool.ReadAsync(UriList);
            files = ParseUriList(Encoding.UTF8.GetString(raw));
            if (files.Count > 0) content |= ClipboardContent.Files;
        }
        if (ImageType(types) is { } imageType && files.Count == 0)
        {
            content |= ClipboardContent.Image;
            raw = await _tool.ReadAsync(imageType);
        }
        else if (files.Count == 0 && types.Any(t => t.StartsWith("text/plain") || t is "UTF8_STRING" or "STRING" or "text/html"))
        {
            content |= ClipboardContent.Text;
            var type = types.FirstOrDefault(t => t == PlainText) ?? types.FirstOrDefault(t => t.StartsWith("text/plain"))
                ?? types.FirstOrDefault(t => t is "UTF8_STRING" or "STRING") ?? "text/html";
            raw = await _tool.ReadAsync(type);
            text = Encoding.UTF8.GetString(raw);
        }
        return new ClipboardSnapshot(content, text, files, _own.IsOwn(raw, version), types.Contains("x-kde-passwordManagerHint"));
    }

    public async Task<SKBitmap?> GetImageAsync() =>
        ImageType(await TypesAsync()) is { } type ? ImageFile.Decode(await _tool.ReadAsync(type)) : null;

    public Task SetImageAsync(SKBitmap image) => WriteAsync("image/png", ImageFile.Encode(image, ".png"));
    public Task SetTextAsync(string text) => WriteAsync("text/plain", Encoding.UTF8.GetBytes(text));
    public Task SetHtmlAsync(string html) => WriteAsync("text/html", Encoding.UTF8.GetBytes(html));
    public Task SetFilesAsync(IEnumerable<string> paths) =>
        WriteAsync(UriList, Encoding.UTF8.GetBytes(string.Concat(paths.Select(p => new Uri(p).AbsoluteUri + "\r\n"))));

    public Task ClearAsync() => _tool.ClearAsync();

    public void Dispose() => _stop.Cancel();

    internal static IReadOnlyList<string> ParseUriList(string list) => list.Split('\n', StringSplitOptions.TrimEntries)
        .Where(l => l.StartsWith("file://")).Select(l => new Uri(l).LocalPath).ToList();

    private static string? ImageType(string[] types) =>
        types.Contains("image/png") ? "image/png" : types.FirstOrDefault(t => t.StartsWith("image/") && t != "image/svg+xml");

    private async Task<string[]> TypesAsync() =>
        Encoding.UTF8.GetString(await _tool.ListTypesAsync()).Split('\n', StringSplitOptions.RemoveEmptyEntries);

    private async Task WriteAsync(string type, byte[] content)
    {
        _own.Written(content);
        await _tool.WriteAsync(type, content);
        _own.Written(content); // a read during the write may still have seen the old content
    }
}
