using System.Diagnostics;
using System.Formats.Tar;
using System.IO.Compression;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using Clippy.Core.Updates;

namespace Clippy.App;

/// <summary>
/// Finds, checks and installs new versions. Nothing is unpacked or run before its signature was verified against the
/// key built into the running version; the private key never leaves the developer's computer.
/// </summary>
public sealed class Updater : IDisposable
{
    public const string ReleasePage = "https://github.com/j-zero/clippy/releases";
    /// <summary>Written by install.sh and the Windows setup. Package managers and development builds do not have it and are never replaced.</summary>
    internal const string Marker = ".self-update";
    private const int MaxManifestSize = 64 * 1024;

    /// <summary>
    /// Waits for the old process, starts the new version and brings the old one back if it fails right away.
    /// Arguments: process id, installation directory, seconds to watch.
    /// </summary>
    internal const string RestartScript = """
        while kill -0 "$1" 2>/dev/null; do sleep 0.2; done
        "$2/clippy" & new=$!
        i=0
        while [ $i -lt "$3" ]; do
            sleep 1; i=$((i + 1))
            if ! kill -0 $new 2>/dev/null; then
                wait $new && exit 0
                [ -d "$2.old" ] || exit 1
                rm -rf "$2.failed"
                mv "$2" "$2.failed" && mv "$2.old" "$2"
                exec "$2/clippy" --update-failed
            fi
        done
        wait $new
        """;

    /// <summary>The same for Windows. A program cannot be replaced while it is running, so the setup runs here, too.</summary>
    internal const string WindowsScript = """
        param($Id, $Dir, $Setup, $Seconds)
        try { Wait-Process -Id $Id -Timeout 60 -ErrorAction Stop } catch { }
        $exe = Join-Path $Dir 'clippy.exe'
        if ((Start-Process -PassThru -Wait $Setup '/S').ExitCode -ne 0) { Start-Process $exe '--update-failed'; exit 1 }
        $new = Start-Process -PassThru $exe
        $null = $new.Handle # otherwise the exit code is not available later
        if ($new.WaitForExit(1000 * $Seconds) -and $new.ExitCode -ne 0 -and (Test-Path "$Dir.old")) {
            Remove-Item -Recurse -Force "$Dir.failed" -ErrorAction SilentlyContinue
            Move-Item $Dir "$Dir.failed"
            Move-Item "$Dir.old" $Dir
            Start-Process $exe '--update-failed'
        }
        Remove-Item -Recurse -Force (Split-Path $Setup)
        """;

    private readonly HttpClient _http;
    private readonly string? _publicKey;
    private readonly string _installDir;

    public Updater() : this(new HttpClientHandler(), BuiltInKey(), OwnVersion, AppContext.BaseDirectory) { }

    internal Updater(HttpMessageHandler handler, string? publicKey, Version current, string installDir)
    {
        (_publicKey, Current, _installDir) = (publicKey, current, Path.TrimEndingDirectorySeparator(installDir));
        _http = new HttpClient(handler) { Timeout = TimeSpan.FromMinutes(10) };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("Clippy");
    }

    public static Version OwnVersion { get; } = Assembly.GetExecutingAssembly().GetName().Version is { } v ? new Version(v.Major, v.Minor, v.Build) : new Version(0, 0, 0);

    public Version Current { get; }
    /// <summary>Without a key nothing could be verified, so there is no point in asking.</summary>
    public bool IsConfigured => _publicKey != null;
    /// <summary>False if another program manages the installation; then we only point to the release page.</summary>
    public bool CanInstall => File.Exists(Path.Combine(_installDir, Marker));

    /// <summary>Returns the newest release, or null if this version is up to date.</summary>
    public async Task<UpdateManifest?> CheckAsync(CancellationToken cancel = default)
    {
        if (_publicKey == null) throw new InvalidOperationException("In dieser Version ist kein Schlüssel für Updates hinterlegt.");
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(TimeSpan.FromSeconds(30));
        // "latest" skips drafts and pre-releases. Without any release GitHub answers with 404.
        if (await SmallFileAsync("update.json", limit.Token) is not { } content) return null;
        var signature = await SmallFileAsync("update.json.sig", limit.Token) ?? throw new InvalidDataException("Dem Update fehlt die Signatur.");
        var manifest = UpdateManifest.Read(content, signature, _publicKey);
        return manifest.Version > Current ? manifest : null;
    }

    private async Task<byte[]?> SmallFileAsync(string name, CancellationToken cancel)
    {
        using var response = await _http.GetAsync($"{ReleasePage}/latest/download/{name}", HttpCompletionOption.ResponseHeadersRead, cancel);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(cancel);
        using var buffer = new MemoryStream();
        await CopyAsync(stream, buffer, MaxManifestSize, null, cancel);
        return buffer.ToArray();
    }

    private string WorkDir => _installDir + ".update"; // same volume, and not writable for everybody like /tmp
    private string SetupFile => Path.Combine(WorkDir, "setup.exe");

    /// <summary>
    /// Downloads, verifies and installs; on Windows the last step follows in <see cref="RestartAfterExit"/>.
    /// The previous version stays next to it as "clippy.old".
    /// </summary>
    public async Task InstallAsync(UpdateManifest update, IProgress<double>? progress = null, CancellationToken cancel = default)
    {
        if (!CanInstall) throw new InvalidOperationException("Diese Installation wird nicht von Clippy selbst verwaltet.");
        if (!update.Files.TryGetValue(OperatingSystem.IsWindows() ? "win-x64" : "linux-x64", out var file)) throw new InvalidDataException("Für dieses System gibt es kein Paket.");
        var work = WorkDir;
        var done = false;
        if (Directory.Exists(work)) Directory.Delete(work, true);
        Directory.CreateDirectory(work);
        try
        {
            var archive = OperatingSystem.IsWindows() ? SetupFile : Path.Combine(work, "package.tar.gz");
            await using (var target = File.Create(archive))
            {
                using var response = await _http.GetAsync($"{ReleasePage}/download/v{update.Version}/{file.Name}", HttpCompletionOption.ResponseHeadersRead, cancel);
                response.EnsureSuccessStatusCode();
                await using var source = await response.Content.ReadAsStreamAsync(cancel);
                await CopyAsync(source, target, file.Size, progress, cancel);
                target.Position = 0;
                if (!Convert.ToHexString(await SHA256.HashDataAsync(target, cancel)).Equals(file.Sha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Das heruntergeladene Paket ist beschädigt oder wurde verändert.");
            }
            if (OperatingSystem.IsWindows()) { done = true; return; }
            var unpacked = Path.Combine(work, "package");
            Directory.CreateDirectory(unpacked);
            await using (var zip = new GZipStream(File.OpenRead(archive), CompressionMode.Decompress))
                await TarFile.ExtractToDirectoryAsync(zip, unpacked, false, cancel);
            await RunInstallerAsync(Path.Combine(Directory.GetDirectories(unpacked).Single(), "install.sh"));
        }
        finally { if (!done) Directory.Delete(work, true); }
    }

    private async Task RunInstallerAsync(string script)
    {
        var start = new ProcessStartInfo("sh", [script]) { RedirectStandardError = true, RedirectStandardOutput = true };
        start.Environment["PREFIX"] = Path.GetFullPath(Path.Combine(_installDir, "..", ".."));
        using var p = Process.Start(start)!;
        var output = p.StandardOutput.ReadToEndAsync();
        var error = await p.StandardError.ReadToEndAsync();
        await output;
        await p.WaitForExitAsync();
        if (p.ExitCode != 0) throw new IOException("Die Installation ist fehlgeschlagen, die bisherige Version bleibt aktiv. " + error.Trim());
    }

    /// <summary>Starts the installed version as soon as this process has ended.</summary>
    public void RestartAfterExit()
    {
        if (OperatingSystem.IsWindows())
        {
            var file = Path.Combine(WorkDir, "update.ps1");
            File.WriteAllText(file, WindowsScript);
            Process.Start(new ProcessStartInfo("powershell",
                ["-NoProfile", "-ExecutionPolicy", "Bypass", "-File", file, Environment.ProcessId.ToString(), _installDir, SetupFile, "15"])
                { CreateNoWindow = true, WorkingDirectory = Path.GetTempPath() })?.Dispose();
            return;
        }
        string[] script = ["sh", "-c", RestartScript, "clippy-update", Environment.ProcessId.ToString(), _installDir, "15"];
        // The desktop started us as a systemd unit, which takes all child processes along when it ends.
        try
        {
            using var p = Process.Start("systemd-run", ["--user", "--collect", "--quiet", .. script]);
            p.WaitForExit();
            if (p.ExitCode == 0) return;
        }
        catch (System.ComponentModel.Win32Exception) { } // no systemd
        Process.Start("setsid", script).Dispose();
    }

    private static async Task CopyAsync(Stream source, Stream target, long limit, IProgress<double>? progress, CancellationToken cancel)
    {
        var buffer = new byte[81920];
        long total = 0;
        for (int read; (read = await source.ReadAsync(buffer, cancel)) > 0;)
        {
            if ((total += read) > limit) throw new InvalidDataException("Die Datei ist größer als angekündigt.");
            await target.WriteAsync(buffer.AsMemory(0, read), cancel);
            progress?.Report((double)total / limit);
        }
    }

    private static string? BuiltInKey()
    {
        using var stream = typeof(Updater).Assembly.GetManifestResourceStream("update-key.pem");
        return stream == null ? null : new StreamReader(stream).ReadToEnd();
    }

    public void Dispose() => _http.Dispose();
}
