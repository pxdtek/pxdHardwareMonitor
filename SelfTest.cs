using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using pxdHardwareMonitor.Core;
using pxdHardwareMonitor.Views;
using Sc = pxdHardwareMonitor.SelfTestData.Scenario;

namespace pxdHardwareMonitor;

/// <summary>
/// --self-test DIR [--sample]: throttle detection on canned sensor traces (thermal, power limit, none, and a few
/// more), min / max / average, thresholds, the CSV log, graph rendering, a real read-only LibreHardwareMonitor read
/// (as the current user: no admin, no driver install), and the window rendered to PNGs on the headless platform
/// (nothing on screen). --sample = the README screenshots from made-up sensor data. Exit code 0 = all passed.
/// </summary>
internal static class SelfTest
{
    public static string? Dir { get; set; }
    public static bool Sample { get; set; }
    public static int ExitCode { get; private set; } = 1;

    private static readonly StringBuilder R = new();
    private static int _failed;

    private static void Check(string name, bool ok, string? detail = null)
    {
        R.AppendLine($"[{(ok ? "PASS" : "FAIL")}] {name}{(detail is null ? "" : ": " + detail)}");
        if (!ok) _failed++;
    }

    public static async Task RunAsync()
    {
        R.AppendLine($"pxd Hardware Monitor {typeof(SelfTest).Assembly.GetName().Version?.ToString(3)} self-test, {DateTime.Now:yyyy-MM-dd HH:mm}");
        R.AppendLine($"Elevated: {Elevation.IsElevated}   LibreHardwareMonitorLib {LhmSource.LibraryVersion}");
        R.AppendLine();
        try
        {
            Stats();
            ThresholdChecks();
            Csv();
            Throttling();
            GraphCheck();
            if (!Sample) await RealRead();
            await Render();
            await Placement();
            var feedback = Feedback.SelfTest(Dir!);
            Check("Send feedback: window drawn, ticket sent to a stand-in desk", feedback.Ok, feedback.Detail);
            foreach (var (name, ok, detail) in SelfTestStore.Run(Dir!, () => OffScreen(new SensorHub(SelfTestData.Source(Sc.Idle))), false))
                Check(name, ok, detail);
            SingleInstanceCheck();
        }
        catch (Exception ex)
        {
            Check("no crash", false, ex.ToString());
        }

        R.AppendLine();
        R.AppendLine(_failed == 0 ? "RESULT: all checks passed" : $"RESULT: {_failed} check(s) FAILED");
        ExitCode = _failed == 0 ? 0 : 1;
        await File.WriteAllTextAsync(Path.Combine(Dir!, "report.txt"), R.ToString());
    }

    // ---------- Min / max / average ----------

    private static void Stats()
    {
        R.AppendLine("== Min / max / average, history ==");
        var s = new SensorStats();
        var t0 = new DateTime(2026, 1, 1);
        for (var i = 1; i <= 10; i++) s.Add(t0.AddSeconds(i), i);
        Check("Min / max / average", s.Min == 1 && s.Max == 10 && Math.Abs(s.Average!.Value - 5.5) < 1e-9 && s.Count == 10, $"{s.Min} / {s.Max} / {s.Average}");
        s.Add(t0.AddSeconds(11), double.NaN);
        Check("NaN readings are skipped", s.Count == 10 && s.Last == 10);
        for (var i = 11; i <= 700; i++) s.Add(t0.AddSeconds(i), i);
        var h = s.History();
        Check("History keeps the last 10 minutes (600 reads), oldest first", h.Count == 600 && h[0].Value == 101 && h[^1].Value == 700, $"{h.Count}, {h[0].Value} .. {h[^1].Value}");
        s.ResetStats();
        s.Add(t0.AddSeconds(701), 650);
        Check("Reset min / max starts from the last value", s.Min == 650 && s.Max == 700 && s.Count == 2 && s.HistoryCount == 600, $"{s.Min} / {s.Max} / {s.Count}");
        R.AppendLine();
    }

    // ---------- Thresholds ----------

    private static void ThresholdChecks()
    {
        R.AppendLine("== Thresholds ==");
        var cpu = new SensorInfo("c", "CPU", ComponentKind.Cpu, "CPU Package", SensorKind.Temperature, "°C");
        var facts = new HardwareFacts { CpuTjMax = 100 };
        var t = Thresholds.Default(cpu, facts);
        Check("CPU default follows TjMax (warn 85, bad 95)", t.Warn == 85 && t.Bad == 95, $"{t.Warn}/{t.Bad}");
        Check("Levels: 50 ok, 88 warn, 96 bad, none without a value", t.Of(50) == Level.Ok && t.Of(88) == Level.Warn && t.Of(96) == Level.Bad && t.Of(null) == Level.None);
        var amd = Thresholds.Default(cpu, new HardwareFacts { CpuTjMax = 95 });
        Check("AMD TjMax 95: warn 80, bad 90", amd.Warn == 80 && amd.Bad == 90);
        var gpu = Thresholds.Default(new SensorInfo("g", "GPU", ComponentKind.Gpu, "GPU Core", SensorKind.Temperature, "°C"), null);
        var hot = Thresholds.Default(new SensorInfo("h", "GPU", ComponentKind.Gpu, "GPU Hot Spot", SensorKind.Temperature, "°C"), null);
        Check("GPU core 80/87, hot spot 95/105", gpu.Warn == 80 && gpu.Bad == 87 && hot.Warn == 95 && hot.Bad == 105);
        var bat = Thresholds.Default(new SensorInfo("b", "Battery", ComponentKind.Battery, "Charge Level", SensorKind.Level, "%"), null);
        Check("Battery charge: lower is worse (20 warn, 10 bad)", bat.LowerIsWorse && bat.Of(50) == Level.Ok && bat.Of(15) == Level.Warn && bat.Of(5) == Level.Bad);
        var fan = Thresholds.Default(new SensorInfo("f", "Board", ComponentKind.Motherboard, "CPU Fan", SensorKind.Fan, "RPM"), null);
        Check("Fans have no default threshold", fan.IsEmpty && fan.Of(1200) == Level.None);
        var st = new Settings();
        st.Thresholds["c"] = new SavedThreshold { Warn = 70, Bad = 80 };
        var own = Thresholds.For(cpu, facts, st);
        Check("Own threshold wins over the default", own.Warn == 70 && own.Bad == 80 && own.Of(75) == Level.Warn);
        R.AppendLine();
    }

    // ---------- CSV ----------

    private static void Csv()
    {
        R.AppendLine("== CSV log ==");
        var sensors = new List<SensorInfo>
        {
            new("a", "CPU", ComponentKind.Cpu, "CPU Package", SensorKind.Temperature, "°C"),
            new("b", "Drive, \"fast\" one", ComponentKind.Storage, "Read Rate", SensorKind.Throughput, "B/s"),
            new("c", "GPU", ComponentKind.Gpu, "GPU Core", SensorKind.Load, "%"),
        };
        var path = Path.Combine(Dir!, "csv", "test.csv");
        var t0 = new DateTime(2026, 11, 15, 20, 0, 0);
        using (var log = new CsvLog(path, sensors))
        {
            log.Append(new Snapshot(t0, new Dictionary<string, double> { ["a"] = 61.25, ["b"] = 1234567, ["c"] = 99.5 }, new HardwareFacts()));
            log.Append(new Snapshot(t0.AddSeconds(1), new Dictionary<string, double> { ["a"] = 62.123456, ["c"] = 98 }, new HardwareFacts()));
            Check("Rows counted", log.Rows == 2);
        }

        var lines = File.ReadAllLines(path);
        var head = CsvLog.Split(lines[0].TrimStart('﻿'));
        Check("Header: time + one column per sensor, quoted where needed", head.Count == 4 && head[0] == "Time" && head[1] == "CPU / CPU Package [°C]" && head[2] == "Drive, \"fast\" one / Read Rate [B/s]", string.Join(" | ", head));
        var r1 = CsvLog.Split(lines[1]);
        var r2 = CsvLog.Split(lines[2]);
        Check("Values use a dot for decimals (invariant numbers)", r1[0] == "2026-11-15 20:00:00" && r1[1] == "61.25" && r1[2] == "1234567" && r1[3] == "99.5", lines[1]);
        Check("A missing reading is an empty cell; rounded to 3 decimals", r2.Count == 4 && r2[1] == "62.123" && r2[2] == "" && r2[3] == "98", lines[2]);

        // Through the hub, as the window does it.
        using var hub = new SensorHub(SelfTestData.Source(Sc.Idle));
        var file = hub.StartLog(Path.Combine(Dir!, "csv"));
        for (var i = 0; i < 5; i++) hub.Tick();
        hub.StopLog();
        var hubLines = File.ReadAllLines(file);
        Check("Hub log: a row per read, a column per sensor", hubLines.Length == 6 && CsvLog.Split(hubLines[1]).Count == hub.Sensors.Count + 1, $"{hubLines.Length} lines, {CsvLog.Split(hubLines[1]).Count} cells");
        R.AppendLine();
    }

    // ---------- Throttling ----------

    private static (SensorHub Hub, ThrottleReport Report) Run(Sc sc, int reads)
    {
        var hub = new SensorHub(SelfTestData.Source(sc));
        for (var i = 0; i < reads; i++) hub.Tick();
        return (hub, hub.Report);
    }

    private static void Throttling()
    {
        R.AppendLine("== Throttle detection (canned traces) ==");
        void Describe(string name, ThrottleReport r)
        {
            R.AppendLine($"   {name}: {r.Headline}");
            R.AppendLine($"      CPU [{r.Cpu.Now}] {r.Cpu.Summary} | {string.Join(" ", r.Cpu.Details)}");
            R.AppendLine($"      GPU [{r.Gpu.Now}] {r.Gpu.Summary} | {string.Join(" ", r.Gpu.Details)}");
        }

        var (h1, thermal) = Run(Sc.CpuThermal, 300);
        Check("Thermal trace: CPU slowing from heat, not power", thermal.Cpu.Now == Slowdown.Thermal, thermal.Cpu.Now.ToString());
        Check("Thermal trace: plain English names the cause, TjMax and the cooler", thermal.Cpu.Summary.Contains("too hot") && thermal.Cpu.Details.Any(d => d.Contains("TjMax")) && thermal.Cpu.Details.Any(d => d.Contains("cooler")));
        Check("Thermal trace: GPU fine", thermal.Gpu.Now == Slowdown.None && thermal.Gpu.Known);
        Check("Thermal trace: time spent counted", thermal.Cpu.ThermalTime > TimeSpan.FromSeconds(30) && thermal.Cpu.Details.Any(d => d.StartsWith("Since start")), ThrottleDetector.Span(thermal.Cpu.ThermalTime));
        Describe("thermal", thermal);
        h1.Dispose();
        var (h1b, early) = Run(Sc.CpuThermal, 60);
        Check("Thermal trace before it gets hot: not slowing yet", early.Cpu.Now == Slowdown.None, early.Cpu.Now.ToString());
        h1b.Dispose();

        var (h2, power) = Run(Sc.CpuPower, 60);
        Check("Power trace: CPU held back by its power limit (PL1), not heat", power.Cpu.Now == Slowdown.Power && power.Cpu.Details.Any(d => d.Contains("PL1")), power.Cpu.Now.ToString());
        Check("Power trace: GPU at its power limit (NVIDIA power cap)", power.Gpu.Now == Slowdown.Power && power.Gpu.Summary.Contains("power limit"), power.Gpu.Now.ToString());
        Check("Power trace: headline says both", power.Headline.Contains("Both"), power.Headline);
        Describe("power", power);
        h2.Dispose();

        var (h3, idle) = Run(Sc.Idle, 60);
        Check("Idle trace: nothing slowing", !idle.Slowing && idle.Cpu.Known && idle.Gpu.Known && idle.Headline.StartsWith("No throttling"), idle.Headline);
        Check("Idle trace: NVIDIA 'idle' reason isn't throttling", idle.Gpu.Now == Slowdown.None);
        Describe("idle", idle);
        h3.Dispose();

        var (h4, gpuHot) = Run(Sc.GpuThermal, 30);
        Check("GPU thermal trace: graphics card too hot, CPU fine", gpuHot.Gpu.Now == Slowdown.Thermal && gpuHot.Cpu.Now == Slowdown.None && gpuHot.Gpu.Details.Any(d => d.Contains("thermal slowdown")), gpuHot.Gpu.Now.ToString());
        Describe("gpu thermal", gpuHot);
        h4.Dispose();

        var (h5, slow) = Run(Sc.CpuSlowUnexplained, 30);
        Check("Slow clock, not hot, no power limit: below rated, cause explained as unknown", slow.Cpu.Now == Slowdown.Unexplained && slow.Cpu.Details.Any(d => d.Contains("power plan")), slow.Cpu.Now.ToString());
        h5.Dispose();

        var spike = new SensorHub(SelfTestData.Source(Sc.Spike));
        var seen = false;
        for (var i = 0; i < 40; i++)
        {
            spike.Tick();
            seen |= spike.Report.Cpu.Slowing;
        }

        Check("One hot reading alone isn't throttling (3 of 5 reads needed)", !seen);
        spike.Dispose();

        var (h6, nod) = Run(Sc.NoDriver, 20);
        Check("No driver: CPU judged from Windows' clock, temperature reported as unavailable", nod.Cpu.Known && !nod.Cpu.Slowing && nod.Cpu.Details.Any(d => d.Contains("PawnIO")), nod.Cpu.Summary);
        h6.Dispose();

        // The chip's own bits: Intel PROCHOT / power-limit reasons, at an ordinary temperature.
        var sensors = SelfTestData.Sensors();
        var bitsHub = new SensorHub(new FakeSource(sensors, n => SelfTestData.Values(Sc.Idle, n, sensors), n =>
        {
            var f = SelfTestData.Facts(Sc.Idle, n);
            f.CpuLimits = IntelLimitBits.Prochot;
            f.GpuReasons = GpuReasons.HwPowerBrake;
            return f;
        }));
        for (var i = 0; i < 6; i++) bitsHub.Tick();
        Check("PROCHOT bit alone counts as thermal; power brake counts as power", bitsHub.Report.Cpu.Now == Slowdown.Thermal && bitsHub.Report.Gpu.Now == Slowdown.Power
                                                                                && bitsHub.Report.Gpu.Details.Any(d => d.Contains("power brake")), $"{bitsHub.Report.Cpu.Now} / {bitsHub.Report.Gpu.Now}");
        bitsHub.Dispose();

        var empty = new SensorHub(new FakeSource([], _ => [], _ => new HardwareFacts(), new SourceHealth(false, null, false, false)));
        empty.Tick();
        Check("No sensors at all: says it can't tell", !empty.Report.Cpu.Known && !empty.Report.Slowing && empty.Report.Headline.StartsWith("Can't tell"), empty.Report.Headline);
        empty.Dispose();
        R.AppendLine();
    }

    // ---------- Graph ----------

    private static void GraphCheck()
    {
        R.AppendLine("== Graph rendering ==");
        var g = new Graph { Width = 640, Height = 240 };
        var t0 = new DateTime(2026, 11, 15, 20, 0, 0);
        var pts = Enumerable.Range(0, 600).Select(i => (t0.AddSeconds(i), 70 + 18 * Math.Sin(i / 40.0))).ToList();
        g.Set(pts, "°C", new Threshold(85, 95), Color.Parse("#19F58C"));
        g.Measure(new Size(640, 240));
        g.Arrange(new Rect(0, 0, 640, 240));
        using var bmp = new RenderTargetBitmap(new PixelSize(640, 240));
        bmp.Render(g);
        bmp.Save(Path.Combine(Dir!, "graph.png"), PngBitmapEncoderOptions.Default);
        var px = new byte[640 * 240 * 4];
        var handle = GCHandle.Alloc(px, GCHandleType.Pinned);
        try
        {
            bmp.CopyPixels(new PixelRect(0, 0, 640, 240), handle.AddrOfPinnedObject(), px.Length, 640 * 4);
        }
        finally
        {
            handle.Free();
        }

        int Count(Func<byte, byte, byte, bool> match)
        {
            var c = 0;
            for (var i = 0; i < px.Length; i += 4)
                if (match(px[i + 2], px[i + 1], px[i]))   // BGRA
                    c++;
            return c;
        }

        var green = Count((r, gg, b) => gg > 200 && r < 90 && b > 100 && b < 180);
        var amber = Count((r, gg, b) => r > 220 && gg > 150 && gg < 200 && b < 110);
        var red = Count((r, gg, b) => r > 220 && gg < 130 && b < 130);
        Check("Graph draws the curve", green > 500, $"{green} line pixels");
        Check("Graph draws the warn and bad lines", amber > 100 && red > 100, $"amber {amber}, red {red}");
        var e = new Graph { Width = 300, Height = 120 };
        e.Measure(new Size(300, 120));
        e.Arrange(new Rect(0, 0, 300, 120));
        using var eb = new RenderTargetBitmap(new PixelSize(300, 120));
        eb.Render(e);
        Check("Graph with no readings renders", true);
        R.AppendLine();
    }

    // ---------- This PC, read-only ----------

    private static async Task RealRead()
    {
        R.AppendLine("== This PC (LibreHardwareMonitor, read-only, as the current user) ==");
        var open = Task.Run(() =>
        {
            var src = new LhmSource();
            var snaps = new List<Snapshot> { src.Read() };
            Thread.Sleep(1000);
            snaps.Add(src.Read());
            return (src, snaps);
        });
        if (await Task.WhenAny(open, Task.Delay(TimeSpan.FromSeconds(120))) != open)
        {
            Check("LibreHardwareMonitor opened and read within 2 minutes", false);
            R.AppendLine();
            return;
        }

        if (open.IsFaulted)
        {
            Check("LibreHardwareMonitor opened without errors", false, open.Exception?.InnerException?.ToString());
            R.AppendLine();
            return;
        }

        var (lhm, snapsRead) = open.Result;
        var h = lhm.Health;
        Check("LibreHardwareMonitor opened and read without errors", true);
        R.AppendLine($"   PawnIO installed: {(h.PawnIoInstalled ? "yes, " + h.PawnIoVersion : "no")}   administrator: {(h.Elevated ? "yes" : "no")}   NVML: {(h.Nvml ? "yes" : "no")}");
        R.AppendLine($"   LibreHardwareMonitor listed {lhm.Raw.Count} sensors; {lhm.Raw.Count(x => x.Kept)} kept, {lhm.Raw.Count(x => !x.Kept)} left out (no value, or they need the driver)");
        foreach (var g in lhm.Raw.GroupBy(x => x.Hardware))
            R.AppendLine($"     {g.Key}: {g.Count(x => x.Kept)} of {g.Count()} kept");
        var last = snapsRead[^1];
        R.AppendLine("   Sensors with a value now:");
        foreach (var s in lhm.Sensors)
            if (last[s.Id] is { } v)
                R.AppendLine($"     [{Units.ComponentName(s.ComponentKind)}] {s.Label} = {Units.Format(v, s.Unit)}");
        var f = last.Facts;
        R.AppendLine($"   CPU: {f.CpuName} ({f.CpuVendor}), rated {f.CpuBaseMhz} MHz, Windows performance {f.CpuPerformancePct:0} %, TjMax {f.CpuTjMax} ({(f.CpuTjMaxFromChip ? "from the chip" : "known value")})");
        R.AppendLine($"   GPU: {f.GpuName}; NVIDIA reasons {f.GpuReasons?.ToString() ?? "n/a"}, power limit {f.GpuPowerLimitW?.ToString("0") ?? "n/a"} W, slowdown {f.GpuSlowdownTempC?.ToString("0") ?? "n/a"} °C");
        Check("Driver-free readings came back (Windows clock estimate or GPU or memory load)", last.Values.Count > 0, $"{last.Values.Count} values");
        if (!h.DriverUsable)
            Check("Without PawnIO + admin, no zero-reading CPU / motherboard sensors are shown",
                lhm.Sensors.All(s => s.ComponentKind != ComponentKind.Motherboard && (s.ComponentKind != ComponentKind.Cpu || s.Kind == SensorKind.Load || s.Id == Roles.WindowsClockId)));

        var hub = new SensorHub(lhm);
        for (var i = 0; i < 3; i++)
        {
            await Task.Run(() => hub.Tick());
            await Task.Delay(1000);
        }

        R.AppendLine($"   Verdict now: {hub.Report.Headline}");
        R.AppendLine($"      CPU: {hub.Report.Cpu.Summary} {string.Join(" ", hub.Report.Cpu.Details)}");
        R.AppendLine($"      GPU: {hub.Report.Gpu.Summary} {string.Join(" ", hub.Report.Gpu.Details)}");

        var w = OffScreen(hub);
        w.Show();
        w.Refresh();
        await Task.Delay(50);
        Check("Window shows this PC's sensors", w.RowCount == hub.Sensors.Count && w.DriverBannerVisible == !h.PawnIoInstalled, $"{w.RowCount} rows, PawnIO banner {(w.DriverBannerVisible ? "shown" : "hidden")}");
        Shot(w, "this-pc.png");
        w.Close();   // disposes the hub and LibreHardwareMonitor
        R.AppendLine();
    }

    // ---------- Window ----------

    private static MainWindow OffScreen(SensorHub hub) => new(hub)
    {
        WindowStartupLocation = WindowStartupLocation.Manual,
        Position = new PixelPoint(-30000, -30000),
        ShowActivated = false,
        ShowInTaskbar = false,
        SelfTestMode = true,
    };

    private static void Shot(Window w, string file)
    {
        w.UpdateLayout();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        using var bmp = new RenderTargetBitmap(new PixelSize((int)w.Width, (int)w.Height));
        bmp.Render(w);
        var dir = Sample ? Path.Combine(Dir!, "screenshots") : Dir!;
        Directory.CreateDirectory(dir);
        bmp.Save(Path.Combine(dir, file), PngBitmapEncoderOptions.Default);
    }

    private static async Task<MainWindow> Scene(Sc sc, int reads, string? select = null)
    {
        var hub = new SensorHub(SelfTestData.Source(sc));
        for (var i = 0; i < reads; i++) hub.Tick();
        var w = OffScreen(hub);
        w.Show();
        if (select is not null) w.Select(select);
        w.Refresh();
        await Task.Delay(60);
        return w;
    }

    private static async Task Render()
    {
        R.AppendLine("== Window ==");
        var w = await Scene(Sc.CpuThermal, 620, SelfTestData.Id.CpuPackage);
        Check("Every sensor gets a row", w.RowCount == w.Hub!.Sensors.Count, $"{w.RowCount} rows");
        Check("Throttling card says YES for the thermal trace", w.ThrottleCardText == "YES" && w.HeadlineText.Contains("too hot"), w.HeadlineText);
        Check("A hot CPU package is coloured bad (red)", ReferenceEquals(w.RowValueBrush(SelfTestData.Id.CpuPackage), MainWindow.Bad), w.RowValueText(SelfTestData.Id.CpuPackage));
        Check("No banners when PawnIO and admin are there", !w.DriverBannerVisible && !w.AdminBannerVisible);
        Shot(w, Sample ? "overview.png" : "thermal.png");

        // Own thresholds from the editor, saved and used for colouring.
        w.Select(SelfTestData.Id.SsdTemp);
        w.SetThresholdText("40", "60", false);
        w.SaveThreshold();
        var saved = Settings.Load();
        Check("Threshold editor saves to settings.json", saved.Thresholds.TryGetValue(SelfTestData.Id.SsdTemp, out var st) && st.Warn == 40 && st.Bad == 60);
        Check("…and the row turns amber at the new warn level", ReferenceEquals(w.RowValueBrush(SelfTestData.Id.SsdTemp), MainWindow.Warn), w.RowValueText(SelfTestData.Id.SsdTemp));
        w.DefaultThreshold();
        Check("Use default removes it again", !Settings.Load().Thresholds.ContainsKey(SelfTestData.Id.SsdTemp));

        // CSV logging from the window.
        w.SetLogging(true);
        await w.TickAsync();
        await w.TickAsync();
        var logPath = w.Hub!.Log?.Path;
        w.SetLogging(false);
        Check("Log to CSV writes rows from the window", logPath is not null && File.ReadAllLines(logPath).Length == 3, logPath is null ? "no log" : $"{File.ReadAllLines(logPath).Length} lines");
        w.Close();

        var p = await Scene(Sc.CpuPower, 620, SelfTestData.Id.GpuPower);
        Check("Power trace in the window: both at their power limit", p.ThrottleCardText == "YES" && p.HeadlineText.Contains("Both"), p.HeadlineText);
        Shot(p, "power-limit.png");
        p.Close();

        var n = await Scene(Sc.NoDriver, 300, SelfTestData.Id.GpuCore);
        Check("No PawnIO: banner with the pawnio.eu button, admin banner too", n.DriverBannerVisible && n.AdminBannerVisible);
        Check("No PawnIO: GPU, drive and memory sensors still listed", n.Hub!.Sensors.Any(s => s.ComponentKind == ComponentKind.Gpu) && n.Hub.Sensors.Any(s => s.ComponentKind == ComponentKind.Storage));
        Shot(n, "no-pawnio.png");
        n.Close();

        var i = await Scene(Sc.Idle, 620, SelfTestData.Id.CpuFan);
        Check("Idle trace: throttling NO", i.ThrottleCardText == "NO", i.ThrottleCardText);
        Shot(i, "idle.png");
        i.Close();

        if (Sample)
        {
            Directory.CreateDirectory(Path.Combine(Dir!, "screenshots"));
            BrandIcon.Write(Path.Combine(Dir!, "screenshots", "icon.png"));
        }

        R.AppendLine();
    }

    private static async Task Placement()
    {
        R.AppendLine("== Window placement ==");
        const string key = "selftest";
        var file = Path.Combine(Program.DataFolder, "windows.json");
        if (File.Exists(file)) File.Delete(file);
        var a = OffScreen(new SensorHub(SelfTestData.Source(Sc.Idle)));
        pxdStandard.pxdChrome.RememberPlacement(a, key);
        a.Show();
        await Task.Delay(50);
        a.Width = 1150;
        a.Height = 760;
        a.Position = new PixelPoint(-29000, -29000);
        a.UpdateLayout();
        await Task.Delay(50);
        a.Close();
        var json = File.Exists(file) ? await File.ReadAllTextAsync(file) : "";
        Check("Placement saved", json.Contains("\"selftest\"") && json.Contains("\"Width\":1150") && json.Contains("\"Height\":760"), json);
        var b = OffScreen(new SensorHub(SelfTestData.Source(Sc.Idle)));
        pxdStandard.pxdChrome.RememberPlacement(b, key);
        Check("Placement restored (size), off-screen spot ignored", b.Width == 1150 && b.Height == 760 && b.Position == new PixelPoint(-30000, -30000), $"{b.Width}x{b.Height} at {b.Position}");
        b.Close();
        R.AppendLine();
    }

    private static void SingleInstanceCheck()
    {
        R.AppendLine("== Single instance ==");
        var name = "pxdHardwareMonitor-selftest-" + Guid.NewGuid().ToString("N")[..8];
        string[]? got = null;
        using var done = new ManualResetEventSlim();
        using (SingleInstance.Listen(name, args => { got = args; done.Set(); }))
        {
            var sent = SingleInstance.Send(name, ["--from-second-start"]);
            done.Wait(3000);
            Check("Second start reaches the running copy", sent && got is ["--from-second-start"], got is null ? "nothing received" : string.Join("|", got));
        }

        R.AppendLine();
    }
}
