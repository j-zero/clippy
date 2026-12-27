using System.ComponentModel;
using System.Diagnostics;

namespace Clippy.App.Platform.Linux;

/// <summary>KWallet or GNOME Keyring through secret-tool from libsecret. The key only travels through pipes, never as an argument.</summary>
public sealed class SecretService : ISecretStore
{
    private static readonly string[] Attributes = ["application", Program.AppId, "purpose", "history"];

    public async Task<byte[]?> ReadAsync()
    {
        // Exit code 1 without a message means "not found".
        var (code, output, error) = await RunAsync(["lookup", .. Attributes], null);
        if (code != 0 && error.Length > 0) throw new IOException("Die Passwortverwaltung antwortet nicht: " + error);
        return code == 0 && output.Length > 0 ? Convert.FromBase64String(output) : null;
    }

    public async Task WriteAsync(byte[] secret)
    {
        var (code, _, error) = await RunAsync(["store", "--label=Clippy-Verlauf", .. Attributes], Convert.ToBase64String(secret));
        if (code != 0) throw new IOException("Die Passwortverwaltung hat den Schlüssel nicht gespeichert. " + error);
    }

    public Task DeleteAsync() => RunAsync(["clear", .. Attributes], null);

    private static async Task<(int Code, string Output, string Error)> RunAsync(string[] args, string? input)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo("secret-tool", args)
                { RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true })!;
            if (input != null) await p.StandardInput.WriteAsync(input);
            p.StandardInput.Close();
            var output = p.StandardOutput.ReadToEndAsync();
            var error = await p.StandardError.ReadToEndAsync();
            await p.WaitForExitAsync();
            return (p.ExitCode, (await output).Trim(), error.Trim());
        }
        catch (Win32Exception e) { throw new IOException("Zum Speichern des Verlaufs wird „secret-tool“ aus dem Paket libsecret benötigt.", e); }
    }
}
