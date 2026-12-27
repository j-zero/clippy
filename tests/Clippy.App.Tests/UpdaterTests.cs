using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using Avalonia.Headless.XUnit;
using Clippy.App.Windows;

namespace Clippy.App.Tests;

/// <summary>Uses the real install.sh with a small script in place of the program.</summary>
public sealed class UpdaterTests : IDisposable
{
    private sealed class Server : HttpMessageHandler
    {
        public Dictionary<string, byte[]> Files = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel) =>
            Task.FromResult(Files.TryGetValue(request.RequestUri!.AbsoluteUri[(Updater.ReleasePage.Length + 1)..], out var content)
                ? new HttpResponseMessage { Content = new ByteArrayContent(content) } : new HttpResponseMessage(HttpStatusCode.NotFound));
    }

    private readonly string _dir = Directory.CreateTempSubdirectory("clippy-update").FullName;
    private readonly ECDsa _key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private readonly Server _server = new();
    private string Prefix => Path.Combine(_dir, "prefix");
    private string Lib => Path.Combine(Prefix, "lib", "clippy");

    public UpdaterTests()
    {
        Directory.CreateDirectory(Lib);
        File.WriteAllText(Path.Combine(Lib, "clippy"), "alt");
        File.WriteAllText(Path.Combine(Lib, Updater.Marker), "");
    }

    public void Dispose() { _key.Dispose(); Directory.Delete(_dir, true); }

    private Updater Create(string current = "1.0.0") => new(_server, _key.ExportSubjectPublicKeyInfoPem(), Version.Parse(current), Lib);

    private static void Run(string program, params string[] args)
    {
        using var p = Process.Start(program, args);
        p.WaitForExit();
        Assert.Equal(0, p.ExitCode);
    }

    private static string Packaging()
    {
        var folder = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(folder, "packaging", "install.sh"))) folder = Path.GetDirectoryName(folder)!;
        return Path.Combine(folder, "packaging");
    }

    private void Publish(string version, string program = "echo neu")
    {
        var name = $"clippy-{version}-linux-x64";
        var app = Directory.CreateDirectory(Path.Combine(_dir, name, "app")).FullName;
        File.WriteAllText(Path.Combine(app, "clippy"), "#!/bin/sh\n" + program + "\n");
        Run("chmod", "+x", Path.Combine(app, "clippy"));
        foreach (var f in Directory.GetFiles(Packaging()).Where(f => Path.GetFileName(f) is "install.sh" or ['o', 'r', 'g', ..]))
            File.Copy(f, Path.Combine(_dir, name, Path.GetFileName(f)));
        Run("tar", "-C", _dir, "-czf", Path.Combine(_dir, "p.tar.gz"), name);
        var package = File.ReadAllBytes(Path.Combine(_dir, "p.tar.gz"));
        var manifest = Encoding.UTF8.GetBytes($$$"""{"product":"clippy","version":"{{{version}}}","files":{"linux-x64":{"name":"{{{name}}}.tar.gz","sha256":"{{{Convert.ToHexStringLower(SHA256.HashData(package))}}}","size":{{{package.Length}}} } } }""");
        _server.Files["latest/download/update.json"] = manifest;
        _server.Files["latest/download/update.json.sig"] = _key.SignData(manifest, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
        _server.Files[$"download/v{version}/{name}.tar.gz"] = package;
    }

    [Fact]
    public async Task Newer_versions_are_installed_and_the_old_one_is_kept()
    {
        if (!OperatingSystem.IsLinux()) return;
        var cancel = TestContext.Current.CancellationToken;
        using var updater = Create();
        Assert.Null(await updater.CheckAsync(cancel)); // no release yet
        Publish("1.1.0");
        await updater.InstallAsync((await updater.CheckAsync(cancel))!, null, cancel);
        Assert.Contains("neu", File.ReadAllText(Path.Combine(Lib, "clippy")));
        Assert.Equal("alt", File.ReadAllText(Path.Combine(Lib + ".old", "clippy")));
        Assert.True(updater.CanInstall); // the next update must work, too
        Assert.False(Directory.Exists(Lib + ".update"));
        Assert.Contains(Prefix, File.ReadAllText(Path.Combine(Prefix, "share/applications/org.clippy.App.desktop")));
    }

    [Fact]
    public async Task On_windows_only_a_verified_setup_is_kept_for_the_restart()
    {
        if (!OperatingSystem.IsWindows()) return;
        var cancel = TestContext.Current.CancellationToken;
        byte[] setup = [1, 2, 3];
        var update = new Clippy.Core.Updates.UpdateManifest(new Version(1, 1, 0), new Dictionary<string, Clippy.Core.Updates.UpdateFile>
            { ["win-x64"] = new("setup.exe", Convert.ToHexString(SHA256.HashData(setup)), 3) });
        using var updater = Create();
        _server.Files["download/v1.1.0/setup.exe"] = [1, 2, 4];
        await Assert.ThrowsAsync<InvalidDataException>(() => updater.InstallAsync(update, null, cancel));
        Assert.False(Directory.Exists(Lib + ".update"));
        _server.Files["download/v1.1.0/setup.exe"] = setup;
        await updater.InstallAsync(update, null, cancel);
        Assert.Equal(setup, File.ReadAllBytes(Path.Combine(Lib + ".update", "setup.exe")));
    }

    [Theory]
    [InlineData("1.1.0")] [InlineData("2.0.0")]
    public async Task Same_or_newer_installations_are_left_alone(string installed)
    {
        if (!OperatingSystem.IsLinux()) return;
        Publish("1.1.0");
        using var updater = Create(installed);
        Assert.Null(await updater.CheckAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Manipulated_or_broken_packages_change_nothing()
    {
        if (!OperatingSystem.IsLinux()) return;
        var cancel = TestContext.Current.CancellationToken;
        Publish("1.1.0");
        using var updater = Create();
        var update = (await updater.CheckAsync(cancel))!;
        var package = _server.Files["download/v1.1.0/clippy-1.1.0-linux-x64.tar.gz"];
        package[^20] ^= 1;
        await Assert.ThrowsAsync<InvalidDataException>(() => updater.InstallAsync(update, null, cancel));
        _server.Files["download/v1.1.0/clippy-1.1.0-linux-x64.tar.gz"] = [.. package, 0];
        await Assert.ThrowsAsync<InvalidDataException>(() => updater.InstallAsync(update, null, cancel));
        _server.Files["latest/download/update.json"][15] ^= 1;
        await Assert.ThrowsAsync<InvalidDataException>(() => updater.CheckAsync(cancel));
        _server.Files.Remove("latest/download/update.json.sig");
        await Assert.ThrowsAsync<InvalidDataException>(() => updater.CheckAsync(cancel));
        AssertUntouched();
    }

    [Fact]
    public async Task A_version_that_does_not_start_is_not_installed()
    {
        if (!OperatingSystem.IsLinux()) return;
        var cancel = TestContext.Current.CancellationToken;
        Publish("1.1.0", "exit 1");
        using var updater = Create();
        await Assert.ThrowsAsync<IOException>(async () => await updater.InstallAsync((await updater.CheckAsync(cancel))!, null, cancel));
        AssertUntouched();
    }

    private void AssertUntouched()
    {
        Assert.Equal("alt", File.ReadAllText(Path.Combine(Lib, "clippy")));
        Assert.Equal([Lib], Directory.GetDirectories(Path.Combine(Prefix, "lib")));
    }

    [Theory]
    [InlineData("exit 1", "alt --update-failed")] [InlineData("echo neu >> \"$0.log\"; sleep 3", "neu")]
    public void After_the_restart_a_crashing_version_is_rolled_back(string program, string expected)
    {
        if (!OperatingSystem.IsLinux()) return;
        var log = Path.Combine(Lib, "clippy.log");
        Directory.CreateDirectory(Lib + ".old");
        File.WriteAllText(Path.Combine(Lib, "clippy"), "#!/bin/sh\n" + program + "\n");
        File.WriteAllText(Path.Combine(Lib + ".old", "clippy"), "#!/bin/sh\necho alt \"$@\" >> \"$0.log\"\n");
        Run("chmod", "+x", Path.Combine(Lib, "clippy"), Path.Combine(Lib + ".old", "clippy"));
        using var running = Process.Start("sleep", "0.5");
        Run("sh", "-c", Updater.RestartScript, "clippy-update", running.Id.ToString(), Lib, "2");
        Assert.True(running.HasExited);
        Assert.Equal(expected, File.ReadAllText(log).Trim());
    }

    [AvaloniaFact]
    public async Task The_window_offers_installing_only_where_that_is_possible()
    {
        if (!OperatingSystem.IsLinux()) return;
        Publish("1.1.0");
        Assert.Equal((null, "Clippy 1.1.0 ist aktuell."), await Show("1.1.0"));
        Assert.Equal("Installieren und neu starten", (await Show("1.0.0")).Offer);
        File.Delete(Path.Combine(Lib, Updater.Marker)); // e.g. installed by a package manager
        Assert.Equal("Release-Seite öffnen", (await Show("1.0.0")).Offer);
        _server.Files["latest/download/update.json"][15] ^= 1;
        var (offer, message) = await Show("1.0.0");
        Assert.Null(offer);
        Assert.Contains("Signatur", message);

        async Task<(string? Offer, string Message)> Show(string current)
        {
            using var updater = Create(current);
            var w = new UpdateWindow(updater, () => { });
            w.Show();
            await w.Searched;
            WindowTests.Shot(w, "update-" + (w.Offer ?? "none").Split(' ')[0]);
            w.Close();
            return (w.Offer, w.Message);
        }
    }

    [Fact]
    public async Task Updates_are_searched_once_a_day_and_only_if_enabled()
    {
        var state = Path.Combine(_dir, "state");
        var checks = 0;
        var enabled = false;
        UpdateSchedule Start() => new(state, () => enabled, () => { checks++; return Task.CompletedTask; });
        using var first = Start();
        await first.RunIfDueAsync();
        Assert.Equal(0, checks);
        enabled = true;
        await first.RunIfDueAsync();
        await first.RunIfDueAsync();
        using var restarted = Start();
        await restarted.RunIfDueAsync();
        Assert.Equal(1, checks);
        File.WriteAllText(state, DateTimeOffset.UtcNow.AddHours(-25).ToString("O"));
        await restarted.RunIfDueAsync();
        Assert.Equal(2, checks);
    }
}
