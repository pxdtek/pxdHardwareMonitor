using LibreHardwareMonitor.Hardware;
using LibreHardwareMonitor.PawnIo;

namespace pxdHardwareMonitor.Core;

/// <summary>
/// The real sensors, through LibreHardwareMonitorLib. CPU and motherboard (SuperIO) sensors go through the PawnIO
/// driver, which LibreHardwareMonitorLib opens itself (\\.\GLOBALROOT\Device\PawnIO) and loads its own signed modules
/// into; it needs PawnIO installed and administrator rights. Without them those readings are left out (the library
/// would report zeros), and GPU (NVAPI / ADL / NVML), drive, memory-load and battery readings still come back.
/// Nothing is installed, written or changed: only reads.
/// </summary>
public sealed class LhmSource : ISensorSource
{
    private readonly object _lock = new();
    private readonly Computer _pc;
    private readonly List<IHardware> _hardware = [];
    private readonly List<(ISensor Sensor, SensorInfo Info)> _map = [];
    private readonly List<SensorInfo> _sensors = [];
    private readonly WindowsCpu _win = new();
    private readonly Nvml _nvml = new();
    private readonly IntelMsrReader? _msr;
    private readonly HardwareFacts _facts = new();

    public string Description { get; }
    public SourceHealth Health { get; }
    public IReadOnlyList<SensorInfo> Sensors => _sensors;
    /// <summary>Every sensor LibreHardwareMonitor listed, including the ones left out (self-test report).</summary>
    public List<(string Hardware, string Sensor, string Type, float? Value, bool Kept)> Raw { get; } = [];

    public static string LibraryVersion => typeof(Computer).Assembly.GetName().Version?.ToString(3) ?? "?";

    public LhmSource()
    {
        Health = new SourceHealth(PawnIo.IsInstalled, PawnIo.Version?.ToString(), Elevation.IsElevated, _nvml.Available);
        Description = $"LibreHardwareMonitor {LibraryVersion}";
        _pc = new Computer
        {
            IsCpuEnabled = true,
            IsGpuEnabled = true,
            IsMemoryEnabled = true,
            IsMotherboardEnabled = true,
            IsStorageEnabled = true,
            IsBatteryEnabled = true,
            // Left off: fan controllers, PSUs and power monitors talk to USB / serial devices; the network isn't hardware health.
        };
        _pc.Open();

        _facts.CpuName = _win.Name;
        _facts.CpuVendor = _win.Vendor;
        _facts.CpuBaseMhz = _win.BaseMhz;
        _facts.CpuTjMax = WindowsCpu.KnownTjMax(_win.Name, _win.Vendor);
        if (_win.Vendor == "Intel" && Health.DriverUsable)
            _msr = IntelMsrReader.TryOpen();

        _hardware.AddRange(_pc.Hardware.OrderBy(Order));
        UpdateAll();
        Thread.Sleep(250);
        UpdateAll();

        foreach (var hw in _hardware)
        {
            var kind = KindOf(hw.HardwareType);
            if (kind == ComponentKind.Gpu && _facts.GpuName is null && hw.HardwareType != HardwareType.GpuIntel) _facts.GpuName = hw.Name;
            if (kind == ComponentKind.Cpu && _facts.CpuName is null) _facts.CpuName = hw.Name;
            foreach (var (s, component) in hw.Sensors.Select(s => (s, hw.Name)).Concat(hw.SubHardware.SelectMany(sub => sub.Sensors.Select(s => (s, sub.Name)))))
            {
                var keep = s.Value is { } v && !float.IsNaN(v) && Wanted(kind, s.SensorType);
                Raw.Add((component, s.Name, s.SensorType.ToString(), s.Value, keep));
                if (!keep) continue;
                var (sk, unit) = Map(s.SensorType);
                var info = new SensorInfo(s.Identifier.ToString(), component, kind, s.Name, sk, unit);
                if (_sensors.Any(x => x.Id == info.Id)) continue;
                _map.Add((s, info));
                _sensors.Add(info);

                // Intel's package sensor carries the chip's own TjMax.
                if (kind == ComponentKind.Cpu && s.SensorType == SensorType.Temperature && s.Name == "CPU Package"
                    && s.Parameters.FirstOrDefault(p => p.Name.StartsWith("TjMax", StringComparison.OrdinalIgnoreCase)) is { } tj && tj.Value > 50)
                {
                    _facts.CpuTjMax = tj.Value;
                    _facts.CpuTjMaxFromChip = true;
                }
            }
        }

        if (_facts.GpuName is null)
            _facts.GpuName = _hardware.FirstOrDefault(h => KindOf(h.HardwareType) == ComponentKind.Gpu)?.Name;

        // Windows' own clock estimate: works without the driver.
        if (_win.HasPerformance && _win.BaseMhz is not null)
        {
            var at = _sensors.FindLastIndex(s => s.ComponentKind == ComponentKind.Cpu) + 1;
            _sensors.Insert(at, new SensorInfo(Roles.WindowsClockId, _facts.CpuName ?? "CPU", ComponentKind.Cpu, "Cores (Windows estimate)", SensorKind.Clock, "MHz"));
        }
    }

    /// <summary>Without PawnIO + admin, CPU sensors other than load, the motherboard chip and memory temperatures read as zeros.</summary>
    private bool Wanted(ComponentKind kind, SensorType type)
    {
        if (Health.DriverUsable) return true;
        return kind switch
        {
            ComponentKind.Cpu => type == SensorType.Load,
            ComponentKind.Motherboard => false,
            ComponentKind.Memory => type != SensorType.Temperature,
            _ => true,
        };
    }

    private static int Order(IHardware h) => h.HardwareType switch
    {
        HardwareType.Cpu => 0,
        HardwareType.GpuNvidia => 1,
        HardwareType.GpuAmd => 2,
        HardwareType.GpuIntel => 3,
        HardwareType.Motherboard => 4,
        HardwareType.Memory => 5,
        HardwareType.Storage => 6,
        HardwareType.Battery => 7,
        _ => 8,
    };

    public static ComponentKind KindOf(HardwareType t) => t switch
    {
        HardwareType.Cpu => ComponentKind.Cpu,
        HardwareType.GpuNvidia or HardwareType.GpuAmd or HardwareType.GpuIntel => ComponentKind.Gpu,
        HardwareType.Motherboard or HardwareType.SuperIO or HardwareType.EmbeddedController => ComponentKind.Motherboard,
        HardwareType.Memory => ComponentKind.Memory,
        HardwareType.Storage => ComponentKind.Storage,
        HardwareType.Battery => ComponentKind.Battery,
        _ => ComponentKind.Other,
    };

    public static (SensorKind Kind, string Unit) Map(SensorType t) => t.ToString() switch
    {
        "Temperature" => (SensorKind.Temperature, "°C"),
        "Fan" => (SensorKind.Fan, "RPM"),
        "Clock" => (SensorKind.Clock, "MHz"),
        "Load" => (SensorKind.Load, "%"),
        "Power" => (SensorKind.Power, "W"),
        "Voltage" => (SensorKind.Voltage, "V"),
        "Current" => (SensorKind.Current, "A"),
        "Data" => (SensorKind.Data, "GB"),
        "SmallData" => (SensorKind.Data, "MB"),
        "Throughput" => (SensorKind.Throughput, "B/s"),
        "Level" => (SensorKind.Level, "%"),
        "Control" => (SensorKind.Control, "%"),
        "Humidity" => (SensorKind.Level, "%"),
        "Frequency" => (SensorKind.Other, "Hz"),
        "Flow" => (SensorKind.Other, "L/h"),
        "Energy" => (SensorKind.Other, "mWh"),
        "Noise" => (SensorKind.Other, "dBA"),
        "TimeSpan" => (SensorKind.Other, "s"),
        _ => (SensorKind.Other, ""),
    };

    private void UpdateAll()
    {
        foreach (var hw in _hardware)
        {
            try
            {
                hw.Update();
                foreach (var sub in hw.SubHardware) sub.Update();
            }
            catch
            {
                /* one device failing a read doesn't stop the rest */
            }
        }
    }

    public Snapshot Read()
    {
        lock (_lock)
        {
            UpdateAll();
            var values = new Dictionary<string, double>(_map.Count + 1);
            foreach (var (s, info) in _map)
                if (s.Value is { } v && !float.IsNaN(v) && !float.IsInfinity(v))
                    values[info.Id] = v;

            var f = _facts.Clone();
            if (_win.PerformancePct() is { } pct)
            {
                f.CpuPerformancePct = pct;
                if (_win.BaseMhz is { } b) values[Roles.WindowsClockId] = b * pct / 100;
            }

            _nvml.Fill(f, _hardware.FirstOrDefault(h => h.HardwareType == HardwareType.GpuNvidia)?.Name);
            _msr?.Fill(f);
            return new Snapshot(DateTime.Now, values, f);
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            try { _pc.Close(); } catch { /* closing */ }
            _msr?.Close();
            _nvml.Dispose();
            _win.Dispose();
        }
    }
}

/// <summary>
/// Intel only, with PawnIO and admin: the chip's power limits (MSR 0x606 / 0x610) and why it's slower right now
/// (MSR 0x64F perf-limit reasons, 0x1B1 package thermal status). Read-only MSR reads through LibreHardwareMonitor's
/// own PawnIO IntelMSR module.
/// </summary>
internal sealed class IntelMsrReader
{
    private readonly IntelMsr _msr;
    private double? _unitW;

    private IntelMsrReader(IntelMsr msr) => _msr = msr;

    public static IntelMsrReader? TryOpen()
    {
        try
        {
            return new IntelMsrReader(new IntelMsr());
        }
        catch
        {
            return null;
        }
    }

    public void Fill(HardwareFacts f)
    {
        try
        {
            if (_unitW is null && _msr.ReadMsr(0x606, out ulong unit) && unit != 0)
                _unitW = 1.0 / (1 << (int)(unit & 0xF));
            if (_unitW is { } u && _msr.ReadMsr(0x610, out ulong pl) && pl != 0)
            {
                var pl1 = (pl & 0x7FFF) * u;
                var pl2 = ((pl >> 32) & 0x7FFF) * u;
                if (pl1 > 0) f.CpuPl1W = pl1;
                if (((pl >> 47) & 1) == 1 && pl2 > 0) f.CpuPl2W = pl2;
            }

            var bits = IntelLimitBits.None;
            if (_msr.ReadMsr(0x64F, out ulong r))
            {
                if ((r & 1) != 0) bits |= IntelLimitBits.Prochot;
                if ((r & 2) != 0) bits |= IntelLimitBits.Thermal;
                if ((r & 0x40) != 0) bits |= IntelLimitBits.VrThermal;
                if ((r & 0x80) != 0) bits |= IntelLimitBits.Current;
                if ((r & 0x400) != 0) bits |= IntelLimitBits.Pl1;
                if ((r & 0x800) != 0) bits |= IntelLimitBits.Pl2;
            }

            if (_msr.ReadMsr(0x1B1, out ulong pt))
            {
                if ((pt & 1) != 0) bits |= IntelLimitBits.PackageThermal;
                if ((pt & 4) != 0) bits |= IntelLimitBits.Prochot;
            }

            f.CpuLimits = bits;
        }
        catch
        {
            /* not supported on this chip */
        }
    }

    public void Close()
    {
        try { _msr.Close(); } catch { /* closing */ }
    }
}
