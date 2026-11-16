using pxdHardwareMonitor.Core;

namespace pxdHardwareMonitor;

/// <summary>
/// Made-up sensor traces for the self-test and the README screenshots: a desktop with an Intel CPU, an NVIDIA card,
/// a motherboard sensor chip, memory and two drives. Nothing here is read from this PC.
/// </summary>
internal static class SelfTestData
{
    public enum Scenario { CpuThermal, CpuPower, Idle, GpuThermal, GpuPower, CpuSlowUnexplained, Spike, NoDriver }

    private const string Cpu = "Intel Core i7-14700K";
    private const string Gpu = "NVIDIA GeForce RTX 4070 Ti SUPER";
    private const string Board = "Nuvoton NCT6799D";

    public static class Id
    {
        public const string CpuPackage = "/intelcpu/0/temperature/0";
        public const string CpuLoad = "/intelcpu/0/load/0";
        public const string CpuPower = "/intelcpu/0/power/0";
        public const string GpuCore = "/gpu-nvidia/0/temperature/0";
        public const string GpuHot = "/gpu-nvidia/0/temperature/2";
        public const string GpuLoad = "/gpu-nvidia/0/load/0";
        public const string GpuPower = "/gpu-nvidia/0/power/0";
        public const string CpuFan = "/lpc/nct6799d/0/fan/1";
        public const string SsdTemp = "/nvme/0/temperature/0";
    }

    public static List<SensorInfo> Sensors(bool driver = true)
    {
        var l = new List<SensorInfo>();
        void S(string id, string comp, ComponentKind ck, string name, SensorKind k, string unit) => l.Add(new SensorInfo(id, comp, ck, name, k, unit));
        if (driver)
        {
            S(Id.CpuPackage, Cpu, ComponentKind.Cpu, "CPU Package", SensorKind.Temperature, "°C");
            S("/intelcpu/0/temperature/1", Cpu, ComponentKind.Cpu, "Core Max", SensorKind.Temperature, "°C");
            S("/intelcpu/0/temperature/2", Cpu, ComponentKind.Cpu, "Core Average", SensorKind.Temperature, "°C");
            for (var i = 1; i <= 4; i++) S($"/intelcpu/0/temperature/{2 + i}", Cpu, ComponentKind.Cpu, $"P-Core #{i}", SensorKind.Temperature, "°C");
        }

        S(Id.CpuLoad, Cpu, ComponentKind.Cpu, "CPU Total", SensorKind.Load, "%");
        S("/intelcpu/0/load/1", Cpu, ComponentKind.Cpu, "CPU Core Max", SensorKind.Load, "%");
        if (driver)
        {
            for (var i = 1; i <= 4; i++) S($"/intelcpu/0/clock/{i}", Cpu, ComponentKind.Cpu, $"P-Core #{i}", SensorKind.Clock, "MHz");
            S("/intelcpu/0/clock/0", Cpu, ComponentKind.Cpu, "Bus Speed", SensorKind.Clock, "MHz");
        }

        S(Roles.WindowsClockId, Cpu, ComponentKind.Cpu, "Cores (Windows estimate)", SensorKind.Clock, "MHz");
        if (driver)
        {
            S(Id.CpuPower, Cpu, ComponentKind.Cpu, "CPU Package", SensorKind.Power, "W");
            S("/intelcpu/0/power/1", Cpu, ComponentKind.Cpu, "CPU Cores", SensorKind.Power, "W");
            S("/intelcpu/0/voltage/0", Cpu, ComponentKind.Cpu, "CPU Core", SensorKind.Voltage, "V");
        }

        S(Id.GpuCore, Gpu, ComponentKind.Gpu, "GPU Core", SensorKind.Temperature, "°C");
        S(Id.GpuHot, Gpu, ComponentKind.Gpu, "GPU Hot Spot", SensorKind.Temperature, "°C");
        S("/gpu-nvidia/0/temperature/3", Gpu, ComponentKind.Gpu, "GPU Memory Junction", SensorKind.Temperature, "°C");
        S(Id.GpuLoad, Gpu, ComponentKind.Gpu, "GPU Core", SensorKind.Load, "%");
        S("/gpu-nvidia/0/load/1", Gpu, ComponentKind.Gpu, "GPU Memory Controller", SensorKind.Load, "%");
        S("/gpu-nvidia/0/clock/0", Gpu, ComponentKind.Gpu, "GPU Core", SensorKind.Clock, "MHz");
        S("/gpu-nvidia/0/clock/1", Gpu, ComponentKind.Gpu, "GPU Memory", SensorKind.Clock, "MHz");
        S("/gpu-nvidia/0/fan/1", Gpu, ComponentKind.Gpu, "GPU Fan 1", SensorKind.Fan, "RPM");
        S(Id.GpuPower, Gpu, ComponentKind.Gpu, "GPU Package", SensorKind.Power, "W");
        S("/gpu-nvidia/0/smalldata/1", Gpu, ComponentKind.Gpu, "GPU Memory Used", SensorKind.Data, "MB");

        if (driver)
        {
            S("/lpc/nct6799d/0/temperature/0", Board, ComponentKind.Motherboard, "CPU", SensorKind.Temperature, "°C");
            S("/lpc/nct6799d/0/temperature/1", Board, ComponentKind.Motherboard, "System", SensorKind.Temperature, "°C");
            S("/lpc/nct6799d/0/temperature/2", Board, ComponentKind.Motherboard, "VRM MOS", SensorKind.Temperature, "°C");
            S(Id.CpuFan, Board, ComponentKind.Motherboard, "CPU Fan", SensorKind.Fan, "RPM");
            S("/lpc/nct6799d/0/fan/2", Board, ComponentKind.Motherboard, "Pump", SensorKind.Fan, "RPM");
            S("/lpc/nct6799d/0/fan/3", Board, ComponentKind.Motherboard, "System Fan #1", SensorKind.Fan, "RPM");
            S("/lpc/nct6799d/0/voltage/0", Board, ComponentKind.Motherboard, "Vcore", SensorKind.Voltage, "V");
            S("/lpc/nct6799d/0/voltage/1", Board, ComponentKind.Motherboard, "+12V", SensorKind.Voltage, "V");
            S("/lpc/nct6799d/0/voltage/2", Board, ComponentKind.Motherboard, "+3.3V", SensorKind.Voltage, "V");
        }

        S("/ram/load/0", "Total Memory", ComponentKind.Memory, "Memory", SensorKind.Load, "%");
        S("/ram/data/0", "Total Memory", ComponentKind.Memory, "Memory Used", SensorKind.Data, "GB");
        S("/ram/data/1", "Total Memory", ComponentKind.Memory, "Memory Available", SensorKind.Data, "GB");
        S(Id.SsdTemp, "Samsung SSD 990 PRO 2TB", ComponentKind.Storage, "Composite Temperature", SensorKind.Temperature, "°C");
        S("/nvme/0/load/0", "Samsung SSD 990 PRO 2TB", ComponentKind.Storage, "Used Space", SensorKind.Load, "%");
        S("/nvme/0/throughput/0", "Samsung SSD 990 PRO 2TB", ComponentKind.Storage, "Read Rate", SensorKind.Throughput, "B/s");
        S("/hdd/1/temperature/0", "WDC WD40EFRX-68N32N0", ComponentKind.Storage, "Temperature", SensorKind.Temperature, "°C");
        S("/hdd/1/load/0", "WDC WD40EFRX-68N32N0", ComponentKind.Storage, "Used Space", SensorKind.Load, "%");
        return l;
    }

    public static HardwareFacts Facts(Scenario sc, int n)
    {
        var f = new HardwareFacts
        {
            CpuName = Cpu, CpuVendor = "Intel", CpuBaseMhz = 3400, CpuTjMax = 100, CpuTjMaxFromChip = true,
            CpuPl1W = sc == Scenario.CpuPower ? 125 : 253, CpuPl2W = 253,
            GpuName = Gpu, GpuPowerLimitW = 285, GpuSlowdownTempC = 88,
            GpuReasons = sc switch
            {
                Scenario.Idle => GpuReasons.Idle,
                Scenario.GpuThermal => GpuReasons.SwThermal,
                Scenario.GpuPower or Scenario.CpuPower => GpuReasons.SwPowerCap,
                _ => GpuReasons.None,
            },
        };
        if (sc == Scenario.NoDriver)
        {
            f.CpuTjMax = null;
            f.CpuTjMaxFromChip = false;
            f.CpuPl1W = f.CpuPl2W = null;
        }

        return f;
    }

    /// <summary>The value of every sensor at read <paramref name="n"/> (one a second).</summary>
    public static Dictionary<string, double> Values(Scenario sc, int n, IReadOnlyList<SensorInfo> sensors)
    {
        double W(double amp, double period, double phase = 0) => amp * Math.Sin((n + phase) * 2 * Math.PI / period);
        double Ramp(double from, double to, int over) => n >= over ? to : from + (to - from) * n / over;
        var heavy = sc is not (Scenario.Idle or Scenario.Spike);

        // CPU
        var cpuLoad = sc switch
        {
            Scenario.Idle or Scenario.Spike or Scenario.GpuThermal or Scenario.GpuPower => 9 + W(4, 13) + W(2, 5),
            _ => 99 + W(0.8, 7),
        };
        var cpuTemp = sc switch
        {
            Scenario.CpuThermal => Ramp(68, 99, 240) + W(0.8, 9) + (n >= 240 ? W(0.4, 3) : 0),
            Scenario.CpuPower => Ramp(60, 74, 120) + W(1.2, 17),
            Scenario.CpuSlowUnexplained => 58 + W(1, 11),
            Scenario.Spike => n == 20 ? 100 : 41 + W(1.5, 23),
            Scenario.GpuThermal or Scenario.GpuPower => 52 + W(3, 31),
            _ => 41 + W(1.5, 23),
        };
        var coreClock = sc switch
        {
            Scenario.CpuThermal => Ramp(5300, 3900, 240) + W(120, 5),
            Scenario.CpuPower => 4300 + W(60, 6),
            Scenario.CpuSlowUnexplained => 1900 + W(40, 6),
            Scenario.NoDriver => 5000 + W(150, 9),
            _ => 4800 + W(400, 7),
        };
        var cpuPower = sc switch
        {
            Scenario.CpuThermal => 212 + W(6, 8),
            Scenario.CpuPower => 125 + W(0.6, 41),
            Scenario.CpuSlowUnexplained => 48 + W(2, 9),
            _ when heavy => 72 + W(9, 13),
            _ => 22 + W(4, 11),
        };

        // GPU
        var (gpuTemp, gpuLoad, gpuPower) = sc switch
        {
            Scenario.GpuThermal => (89 + W(0.8, 7), 98 + W(1, 5), 255 + W(8, 6)),
            Scenario.GpuPower or Scenario.CpuPower => (71 + W(1.5, 19), 99 + W(0.5, 5), 283 + W(1.2, 37) + W(0.4, 9)),
            Scenario.CpuThermal => (66 + W(2, 29), 61 + W(8, 11), 178 + W(18, 13)),
            Scenario.NoDriver => (64 + W(2, 29), 72 + W(10, 11), 190 + W(20, 13)),
            _ => (38 + W(1, 29), 3 + Math.Abs(W(2, 7)), 17 + W(2, 9)),
        };

        var v = new Dictionary<string, double>();
        foreach (var s in sensors)
        {
            var id = s.Id;
            double? x = id switch
            {
                Id.CpuPackage => cpuTemp,
                "/intelcpu/0/temperature/1" => cpuTemp + 1 + W(0.6, 4),
                "/intelcpu/0/temperature/2" => cpuTemp - 4 + W(0.6, 6),
                Id.CpuLoad => Math.Clamp(cpuLoad, 0, 100),
                "/intelcpu/0/load/1" => Math.Clamp(cpuLoad + 6, 0, 100),
                Roles.WindowsClockId => coreClock - 40 + W(30, 5),
                "/intelcpu/0/clock/0" => 100,
                Id.CpuPower => cpuPower,
                "/intelcpu/0/power/1" => cpuPower * 0.82,
                "/intelcpu/0/voltage/0" => heavy ? 1.21 + W(0.01, 5) : 0.94 + W(0.04, 7),
                Id.GpuCore => gpuTemp,
                Id.GpuHot => gpuTemp + (sc == Scenario.GpuThermal ? 13 : 11) + W(0.8, 5),
                "/gpu-nvidia/0/temperature/3" => gpuTemp + 8 + W(0.5, 9),
                Id.GpuLoad => Math.Clamp(gpuLoad, 0, 100),
                "/gpu-nvidia/0/load/1" => Math.Clamp(gpuLoad * 0.55, 0, 100),
                "/gpu-nvidia/0/clock/0" => gpuLoad > 50 ? (sc == Scenario.GpuThermal ? 2310 : sc == Scenario.GpuPower || sc == Scenario.CpuPower ? 2565 : 2640) + W(25, 4) : 210 + W(15, 7),
                "/gpu-nvidia/0/clock/1" => gpuLoad > 50 ? 10501 : 405,
                "/gpu-nvidia/0/fan/1" => gpuLoad > 50 ? 1650 + gpuTemp * 8 + W(30, 9) : 0,
                Id.GpuPower => gpuPower,
                "/gpu-nvidia/0/smalldata/1" => gpuLoad > 50 ? 9420 + W(150, 30) : 1210,
                "/lpc/nct6799d/0/temperature/0" => cpuTemp - 6,
                "/lpc/nct6799d/0/temperature/1" => 33 + W(0.5, 60),
                "/lpc/nct6799d/0/temperature/2" => heavy ? 61 + W(1, 40) : 44,
                Id.CpuFan => 520 + Math.Max(0, cpuTemp - 40) * 26 + W(20, 7),
                "/lpc/nct6799d/0/fan/2" => 2450 + W(15, 11),
                "/lpc/nct6799d/0/fan/3" => 640 + Math.Max(0, cpuTemp - 40) * 9 + W(10, 13),
                "/lpc/nct6799d/0/voltage/0" => heavy ? 1.2 + W(0.01, 5) : 0.93 + W(0.03, 7),
                "/lpc/nct6799d/0/voltage/1" => 12.096 + W(0.012, 7),
                "/lpc/nct6799d/0/voltage/2" => 3.312 + W(0.004, 9),
                "/ram/load/0" => 46 + W(1, 50),
                "/ram/data/0" => 14.7 + W(0.3, 50),
                "/ram/data/1" => 17.2 - W(0.3, 50),
                Id.SsdTemp => 44 + W(1.5, 70),
                "/nvme/0/load/0" => 61.4,
                "/nvme/0/throughput/0" => Math.Max(0, 1_800_000 + W(2_400_000, 17)),
                "/hdd/1/temperature/0" => 37 + W(0.4, 90),
                "/hdd/1/load/0" => 78.2,
                _ when id.StartsWith("/intelcpu/0/temperature/") => cpuTemp - 3 + W(1.5, 5, id.Length),
                _ when id.StartsWith("/intelcpu/0/clock/") => coreClock + W(60, 4, id[^1]),
                _ => null,
            };
            if (x is { } val) v[id] = Math.Round(val, 3);
        }

        return v;
    }

    public static FakeSource Source(Scenario sc)
    {
        var driver = sc != Scenario.NoDriver;
        var sensors = Sensors(driver);
        var health = driver ? new SourceHealth(true, "2.0.1", true, true) : new SourceHealth(false, null, false, true);
        return new FakeSource(sensors, n => Values(sc, n, sensors), n => Facts(sc, n), health);
    }
}
