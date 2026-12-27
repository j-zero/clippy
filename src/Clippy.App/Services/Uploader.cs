using System.Security.Cryptography;
using Clippy.Core;
using Clippy.Core.Config;

namespace Clippy.App;

/// <summary>
/// Shares a file with the user's own script or over SFTP. SFTP uses the program of the system, so keys, known hosts
/// and ports come from ~/.ssh as usual and Clippy never sees a password.
/// </summary>
public sealed class Uploader(Settings settings, params string[] sftpOptions)
{
    private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(5);

    private string? Script => NotBlank("UploadScript");
    private string? Target => NotBlank("UploadTarget");

    /// <summary>Shown in the menu, so it is clear where a file goes. Null if nothing is set up.</summary>
    public string? Destination => Script is { } script ? Path.GetFileName(script) : Target?.Split(':')[0];

    /// <summary>Returns the link to the file, or its place on the server if no address is configured.</summary>
    public async Task<string> UploadAsync(string file)
    {
        if (Script is { } script)
        {
            var result = await ExternalProgram.RunAsync(script, [file], timeout: Timeout);
            if (result.ExitCode != 0) throw new IOException("Das Skript zum Hochladen meldet einen Fehler: " + result.Error.Trim());
            return result.Output.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).LastOrDefault() ?? "";
        }
        var target = Target ?? throw new IOException("Zum Hochladen bitte „UploadTarget“ oder „UploadScript“ in den Einstellungen eintragen.");
        var colon = target.IndexOf(':');
        var (host, folder) = colon < 0 ? (target, "") : (target[..colon], target[(colon + 1)..].TrimEnd('/'));
        if (host.Length == 0 || host[0] == '-') throw new IOException("„UploadTarget“ bitte in der Form benutzer@server:/ordner angeben.");
        // Not guessable, because uploaded screenshots are often reachable for everybody who knows the name.
        var name = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(12)) + Path.GetExtension(file).ToLowerInvariant();
        var remote = folder.Length == 0 ? name : folder + "/" + name;
        // The copy has the new name: sftp would interpret brackets and other characters of the original one.
        var temp = Directory.CreateTempSubdirectory("clippy-upload-").FullName;
        ExternalProgram.Result sftp;
        try
        {
            var local = Path.Combine(temp, name);
            File.Copy(file, local);
            // "-b" also forbids questions, e.g. for passwords or unknown servers; they end up as an error message.
            sftp = await ExternalProgram.RunAsync("sftp", ["-q", .. sftpOptions, "-b", "-", host],
                $"put {Quote(OperatingSystem.IsWindows() ? local.Replace('\\', '/') : local)} {Quote(remote)}\n", Timeout);
        }
        finally { Directory.Delete(temp, true); }
        if (sftp.ExitCode != 0) throw new IOException($"Hochladen nach {host} fehlgeschlagen: {sftp.Error.Trim()}");
        return NotBlank("UploadUrl") is { } url ? url.TrimEnd('/') + "/" + name : $"{host}:{remote}";
    }

    private static string Quote(string path)
    {
        if (path.Any(char.IsControl)) throw new IOException("Der Pfad enthält unzulässige Zeichen.");
        return "\"" + path.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
    }

    private string? NotBlank(string key) => settings.GetString(key) is { } s && !string.IsNullOrWhiteSpace(s) ? s.Trim() : null;
}
