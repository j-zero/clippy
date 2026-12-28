using System.Runtime.Versioning;
using Avalonia;
using Avalonia.Threading;
using Clippy.App.Platform;
using Clippy.App.Platform.Linux;
using Clippy.App.Platform.Windows;
using Clippy.App.Windows;
using Clippy.Core.Config;

namespace Clippy.App;

internal static class Program
{
    /// <summary>Also the name of the .desktop file and the D-Bus service on Linux.</summary>
    internal const string AppId = "org.clippy.App";

    private static ClippyApp? _app;

    [STAThread]
    public static int Main(string[] args)
    {
        if (args is ["--version"])
        {
            // Also run by install.sh to find out whether this build works here, so load the native libraries, too.
            Icons.AppIcon(16);
            Console.WriteLine($"Clippy {Updater.OwnVersion}");
            return 0;
        }
        // Relative paths must not depend on the working directory of an instance that is already running.
        args = args.Select(a => a.StartsWith("--") ? a : Path.GetFullPath(a)).ToArray();
        if (OperatingSystem.IsLinux()) return RunOnLinux(args);
        if (OperatingSystem.IsWindows()) return RunOnWindows(args);
        Console.Error.WriteLine("Clippy unterstützt nur Linux und Windows.");
        return 1;
    }

    [SupportedOSPlatform("linux")]
    private static int RunOnLinux(string[] args)
    {
        var paths = AppPaths.Default();
        using var desktop = new LinuxDesktop(paths);
        if (!desktop.ConnectAsync(args).GetAwaiter().GetResult()) return 0;
        using var clipboard = new LinuxClipboard();
        desktop.Activated += OnActivated;
        return Run(args, new PlatformServices(clipboard, desktop, paths, new SecretService(), Start));

        [SupportedOSPlatform("linux")]
        void Start()
        {
            desktop.StartIntegration();
            clipboard.StartWatching();
        }
    }

    [SupportedOSPlatform("windows")]
    private static int RunOnWindows(string[] args)
    {
        using var window = new MessageWindow();
        using var desktop = new WindowsDesktop(window, ToastWindow.Show);
        if (!desktop.Claim(args)) return 0;
        var clipboard = new WindowsClipboard(window);
        desktop.Activated += OnActivated;
        var paths = AppPaths.Default();
        return Run(args, new PlatformServices(clipboard, desktop, paths, new ProtectedKey(Path.Combine(paths.ConfigDir, ".history.key")), Start));

        [SupportedOSPlatform("windows")]
        void Start()
        {
            desktop.StartIntegration();
            clipboard.StartWatching();
        }
    }

    private static void OnActivated(string[] args) => Dispatcher.UIThread.Post(() => _app?.HandleArguments(args.Length > 0 ? args : ["--menu"])); // started again: there may be no tray icon

    private static int Run(string[] args, PlatformServices services) =>
        AppBuilder.Configure(() => _app = new ClippyApp(services)).UsePlatformDetect()
            // XWayland scales every window by the largest factor of all screens: images become blocky, and window
            // managers that restore sizes let the windows grow each time.
            .UseWaylandWithFallback().With(new WaylandPlatformOptions { AppId = AppId })
            .LogToTrace().StartWithClassicDesktopLifetime(args);
}
