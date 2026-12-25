using Avalonia;
using Avalonia.Headless;
using Avalonia.Threading;
using pxdHardwareMonitor.Core;

namespace pxdHardwareMonitor;

internal static class Program
{
    public const string AppId = "pxdHardwareMonitor";

    /// <summary>Where updates come from: this app's releases (asked at pxdtek.com first, GitHub as the fallback) and its Windows zip.</summary>
    public const string UpdateRepo = "pxdtek/pxdHardwareMonitor";
    public const string UpdateAsset = @"^pxdHardwareMonitor-.*-win-x64\.zip$";

    /// <summary>Runs that never update first: the build step, the elevated copy the app starts itself (the first copy already updated).</summary>
    public static readonly string[] NoUpdateArgs = ["--write-icon", "--store-assets", "--elevated"];

    /// <summary>Why the app runs without administrator rights, for the notice in the window (null when elevated).</summary>
    public static string? LimitedReason { get; private set; }

    /// <summary>Settings and logs: %APPDATA%\pxdHardwareMonitor, or PXDHM_DATA (tests).</summary>
    public static string DataFolder =>
        Environment.GetEnvironmentVariable("PXDHM_DATA") is { Length: > 0 } d
            ? d
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), AppId);

    private static bool Has(string[] args, string flag) => args.Any(a => a.Equals(flag, StringComparison.OrdinalIgnoreCase));

    private static string? After(string[] args, string flag)
    {
        var i = Array.FindIndex(args, a => a.Equals(flag, StringComparison.OrdinalIgnoreCase));
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }

    [STAThread]
    public static int Main(string[] args)
    {
        // pxd standard rule 6: an installed copy updates itself before it opens. A no-op for dev builds (bin\), --self-test,
        // PXD_NO_UPDATE=1, offline or when neither pxdtek.com nor GitHub answers in time.
        if (!pxdStandard.pxdStore.IsPackaged && !args.Any(a => NoUpdateArgs.Contains(a, StringComparer.OrdinalIgnoreCase))
            && pxdStandard.pxdUpdate.BeforeStart(UpdateRepo, UpdateAsset, args))
            return 0;

        if (After(args, "--write-icon") is { } icon)
        {
            BuildAvaloniaApp().SetupWithoutStarting();
            BrandIcon.Write(icon);
            return 0;
        }

        // Build step: the Store package's logos (packaging\build-msix.ps1).
        if (After(args, "--store-assets") is { } assetDir)
        {
            BuildAvaloniaApp().SetupWithoutStarting();
            StoreAssets.WriteLogos(assetDir);
            return 0;
        }

        if (After(args, "--self-test") is { } testDir)
        {
            SelfTest.Dir = Path.GetFullPath(testDir);
            SelfTest.Sample = Has(args, "--sample");
            Directory.CreateDirectory(SelfTest.Dir);
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("PXDHM_DATA")))
                Environment.SetEnvironmentVariable("PXDHM_DATA", Path.Combine(SelfTest.Dir, "data"));
            pxdStandard.pxdChrome.Configure(AppId, DataFolder);
            AppBuilder.Configure<App>()
                .UseSkia()
                .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
                .SetupWithoutStarting();
            using var done = new CancellationTokenSource();
            Dispatcher.UIThread.Post(async () =>
            {
                await SelfTest.RunAsync();
                done.Cancel();
            });
            Dispatcher.UIThread.MainLoop(done.Token);
            return SelfTest.ExitCode;
        }

        if (!Elevation.IsElevated && !Has(args, "--no-elevate"))
        {
            // Already open? Hand over. Otherwise ask Windows for administrator rights and let that copy run.
            if (Mutex.TryOpenExisting(@"Local\" + SingleInstance.Name(AppId), out var m))
            {
                m.Dispose();
                if (SingleInstance.Send(SingleInstance.Name(AppId), args)) return 0;
            }

            if (!Has(args, "--elevated") && !pxdStandard.pxdStore.IsPackaged)
            {
                var why = Elevation.RestartElevated(args);
                if (why is null) return 0;
                LimitedReason = why == "cancelled"
                    ? "Running without administrator rights because the Windows prompt was cancelled. CPU, motherboard and drive-health sensors need them."
                    : $"Couldn't get administrator rights ({why}). CPU, motherboard and drive-health sensors need them.";
            }
            else
            {
                LimitedReason = "Running without administrator rights. CPU, motherboard and drive-health sensors need them.";
            }
        }
        else if (!Elevation.IsElevated)
        {
            LimitedReason = "Started with --no-elevate: CPU, motherboard and drive-health sensors need administrator rights.";
        }

        if (!SingleInstance.Claim(SingleInstance.Name(AppId), args))
            return 0;

        pxdStandard.pxdChrome.Configure(AppId, DataFolder);
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        return 0;
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .With(new Win32PlatformOptions { RenderingMode = new[] { Win32RenderingMode.Software } })
            .LogToTrace();
}
