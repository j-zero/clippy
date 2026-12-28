using System.Diagnostics;

namespace Clippy.App.Platform.Linux;

/// <summary>Access to the clipboard without having the focus. Content is identified by MIME types.</summary>
internal interface IClipboardTool
{
    /// <summary>Runs until cancelled or until the connection is lost.</summary>
    Task WatchAsync(Action changed, CancellationToken stop);
    /// <summary>One type per line.</summary>
    Task<byte[]> ListTypesAsync();
    /// <summary>Empty if there is no such content.</summary>
    Task<byte[]> ReadAsync(string type);
    Task WriteAsync(string type, byte[] content);
    Task ClearAsync();
}

internal static class ClipboardTool
{
    // These are built on Mutter, which does not let programs without focus access the Wayland clipboard.
    private static readonly string[] WithoutDataControl = ["GNOME", "Unity", "Budgie", "X-Cinnamon", "Pantheon"];

    public static IClipboardTool ForThisDesktop() =>
        Environment.GetEnvironmentVariable("WAYLAND_DISPLAY") is not { Length: > 0 } || IsMutter ? new X11Clipboard() : new WaylandClipboard();

    private static bool IsMutter => (Environment.GetEnvironmentVariable("XDG_CURRENT_DESKTOP") ?? "").Split(':')
        .Any(d => WithoutDataControl.Contains(d, StringComparer.OrdinalIgnoreCase));

    public static async Task<byte[]> OutputAsync(string program, params string[] args)
    {
        using var p = Start(program, args, input: false);
        using var buffer = new MemoryStream();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20)); // the owner of the content may hang
        try
        {
            p.BeginErrorReadLine(); // both tools complain about an empty clipboard
            await p.StandardOutput.BaseStream.CopyToAsync(buffer, timeout.Token);
            await p.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            p.Kill();
            return [];
        }
        return p.ExitCode == 0 ? buffer.ToArray() : [];
    }

    public static async Task InputAsync(byte[] content, string program, params string[] args)
    {
        using var p = Start(program, args, input: true);
        await p.StandardInput.BaseStream.WriteAsync(content);
        p.StandardInput.Close();
        await p.WaitForExitAsync();
        if (p.ExitCode != 0) throw new IOException($"{program} konnte die Zwischenablage nicht setzen.");
    }

    // The programs stay in the background to serve the content, so only redirect streams we really use.
    public static Process Start(string program, IEnumerable<string> args, bool input)
    {
        try { return Process.Start(new ProcessStartInfo(program, args) { RedirectStandardInput = input, RedirectStandardOutput = !input, RedirectStandardError = !input })!; }
        catch (System.ComponentModel.Win32Exception e)
        {
            throw new FileNotFoundException($"{program} fehlt. Bitte das Paket {(program == "xclip" ? "xclip" : "wl-clipboard")} installieren.", e);
        }
    }
}

/// <summary>For compositors with the data-control protocol, for example KWin and those based on wlroots.</summary>
internal sealed class WaylandClipboard : IClipboardTool
{
    public async Task WatchAsync(Action changed, CancellationToken stop)
    {
        using var p = ClipboardTool.Start("wl-paste", ["--watch", "echo"], input: false);
        await using var kill = stop.Register(() => { try { p.Kill(true); } catch (InvalidOperationException) { } });
        p.BeginErrorReadLine();
        while (await p.StandardOutput.ReadLineAsync(stop) != null) changed();
    }

    public Task<byte[]> ListTypesAsync() => ClipboardTool.OutputAsync("wl-paste", "--list-types");
    public Task<byte[]> ReadAsync(string type) => ClipboardTool.OutputAsync("wl-paste", "--no-newline", "--type", type);
    public Task WriteAsync(string type, byte[] content) => ClipboardTool.InputAsync(content, "wl-copy", "--type", type);

    public async Task ClearAsync()
    {
        using var p = Process.Start("wl-copy", ["--clear"]);
        await p.WaitForExitAsync();
    }
}
