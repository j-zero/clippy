using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using Clippy.Core.Config;

namespace Clippy.App.Tests;

/// <summary>Uploads to an SSH server that only exists for the test and only listens on this computer.</summary>
public sealed class UploaderTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("clippy-upload").FullName;
    private Process? _server;

    public void Dispose()
    {
        _server?.Kill(true);
        _server?.Dispose();
        Directory.Delete(_dir, true);
    }

    private Settings Settings(params (string Key, string Value)[] values)
    {
        var settings = new Settings(Path.Combine(_dir, "settings"));
        foreach (var (key, value) in values) settings.Set(key, value);
        return settings;
    }

    private string Picture(string name = "Bild [1] \"ä\".PNG")
    {
        var file = Path.Combine(_dir, name);
        File.WriteAllText(file, "inhalt");
        return file;
    }

    private static void Run(string program, params string[] args)
    {
        using var p = Process.Start(program, args);
        p.WaitForExit();
        Assert.Equal(0, p.ExitCode);
    }

    private async Task<string[]> StartServer()
    {
        var port = FreePort();
        string host = Path.Combine(_dir, "host"), user = Path.Combine(_dir, "user"), known = Path.Combine(_dir, "known");
        foreach (var key in new[] { host, user }) Run("ssh-keygen", "-q", "-t", "ed25519", "-N", "", "-f", key);
        var config = Path.Combine(_dir, "sshd");
        File.WriteAllText(config, $"""
            ListenAddress 127.0.0.1:{port}
            HostKey {host}
            AuthorizedKeysFile {user}.pub
            PidFile none
            StrictModes no
            UsePAM no
            PasswordAuthentication no
            Subsystem sftp internal-sftp
            """);
        _server = Process.Start(new ProcessStartInfo("/usr/bin/sshd", ["-D", "-e", "-f", config]) { RedirectStandardError = true })!;
        _server.BeginErrorReadLine();
        File.WriteAllText(known, $"[127.0.0.1]:{port} {File.ReadAllText(host + ".pub")}");
        for (var i = 0; i < 50; i++)
        {
            try { using var c = new TcpClient(); await c.ConnectAsync(IPAddress.Loopback, port); break; }
            catch (SocketException) { await Task.Delay(100); }
        }
        return ["-F", "none", "-P", port.ToString(), "-i", user, "-o", "IdentitiesOnly=yes", "-o", $"UserKnownHostsFile={known}"];
    }

    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    [Fact]
    public async Task Files_are_uploaded_over_sftp_with_a_name_nobody_can_guess()
    {
        if (!OperatingSystem.IsLinux() || !File.Exists("/usr/bin/sshd")) return;
        var options = await StartServer();
        var folder = Directory.CreateDirectory(Path.Combine(_dir, "ziel ordner")).FullName;
        var target = $"{Environment.UserName}@127.0.0.1:{folder}/";
        var link = await new Uploader(Settings(("UploadTarget", target), ("UploadUrl", "https://example.org/b/")), options).UploadAsync(Picture());
        Assert.Matches("^https://example.org/b/[0-9a-f]{24}\\.png$", link);
        Assert.Equal("inhalt", File.ReadAllText(Path.Combine(folder, Path.GetFileName(link))));
        // An unknown server must not be trusted silently.
        File.WriteAllText(Path.Combine(_dir, "known"), "");
        await Assert.ThrowsAsync<IOException>(() => new Uploader(Settings(("UploadTarget", target)), options).UploadAsync(Picture()));
        Assert.Single(Directory.GetFiles(folder));
    }

    [Fact]
    public async Task Own_scripts_return_the_link()
    {
        if (!OperatingSystem.IsLinux()) return;
        var script = Path.Combine(_dir, "upload.sh");
        File.WriteAllText(script, "#!/bin/sh\necho lade hoch\nprintf 'https://example.org/%s\\n' \"$(basename \"$1\")\"\n");
        Run("chmod", "+x", script);
        var uploader = new Uploader(Settings(("UploadScript", script)));
        Assert.Equal("upload.sh", uploader.Destination);
        Assert.Equal("https://example.org/a b.png", await uploader.UploadAsync(Picture("a b.png")));
        File.WriteAllText(script, "#!/bin/sh\necho voll >&2; exit 1\n");
        Assert.Contains("voll", (await Assert.ThrowsAsync<IOException>(() => uploader.UploadAsync(Picture()))).Message);
    }

    [Fact]
    public async Task Without_a_valid_target_nothing_is_started()
    {
        Assert.Null(new Uploader(Settings()).Destination);
        await Assert.ThrowsAsync<IOException>(() => new Uploader(Settings()).UploadAsync("x.png"));
        await Assert.ThrowsAsync<IOException>(() => new Uploader(Settings(("UploadTarget", "-oProxyCommand=x:/"))).UploadAsync("x.png"));
    }
}
