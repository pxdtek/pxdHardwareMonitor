namespace pxdHardwareMonitor.Core;

public enum ComponentKind { Cpu, Gpu, Motherboard, Memory, Storage, Battery, Other }

public enum SensorKind { Temperature, Fan, Clock, Load, Power, Voltage, Current, Data, Throughput, Level, Control, Other }

/// <summary>One sensor: where it is (component) and what it measures. <see cref="Id"/> is stable between reads.</summary>
public sealed record SensorInfo(string Id, string Component, ComponentKind ComponentKind, string Name, SensorKind Kind, string Unit)
{
    public string Label => $"{Component} / {Name}";
}

/// <summary>Facts that aren't sensor values but the throttle check needs them (limits, rated clock, throttle reasons).</summary>
public sealed class HardwareFacts
{
    public string? CpuName { get; set; }
    public string CpuVendor { get; set; } = "";
    /// <summary>Rated (base) clock in MHz, from Windows.</summary>
    public double? CpuBaseMhz { get; set; }
    /// <summary>The temperature where the CPU slows itself down (Intel: from the chip; AMD: the known Tctl limit).</summary>
    public double? CpuTjMax { get; set; }
    public bool CpuTjMaxFromChip { get; set; }
    /// <summary>Long-term (PL1) and short-term (PL2) package power limits in watts, when readable.</summary>
    public double? CpuPl1W { get; set; }
    public double? CpuPl2W { get; set; }
    /// <summary>Intel's own "why am I slower" bits (MSR 0x64F and the package thermal status), when readable.</summary>
    public IntelLimitBits? CpuLimits { get; set; }
    /// <summary>Windows' "% Processor Performance": the CPU's speed as a share of its rated clock.</summary>
    public double? CpuPerformancePct { get; set; }

    public string? GpuName { get; set; }
    /// <summary>NVIDIA's clock event (throttle) reasons from NVML, when an NVIDIA card is present.</summary>
    public GpuReasons? GpuReasons { get; set; }
    public double? GpuPowerLimitW { get; set; }
    public double? GpuSlowdownTempC { get; set; }

    public HardwareFacts Clone() => (HardwareFacts)MemberwiseClone();
}

[Flags]
public enum IntelLimitBits
{
    None = 0,
    Prochot = 1,
    Thermal = 2,
    VrThermal = 4,
    Current = 8,
    Pl1 = 16,
    Pl2 = 32,
    PackageThermal = 64,
}

/// <summary>NVML clocks event reasons (nvmlClocksEventReason*).</summary>
[Flags]
public enum GpuReasons : ulong
{
    None = 0,
    Idle = 0x1,
    AppClocks = 0x2,
    SwPowerCap = 0x4,
    HwSlowdown = 0x8,
    SyncBoost = 0x10,
    SwThermal = 0x20,
    HwThermal = 0x40,
    HwPowerBrake = 0x80,
    DisplayClocks = 0x100,
}

/// <summary>One read of every sensor. Missing sensors (no value this time) are simply absent.</summary>
public sealed record Snapshot(DateTime Time, IReadOnlyDictionary<string, double> Values, HardwareFacts Facts)
{
    public double? this[string? id] => id is not null && Values.TryGetValue(id, out var v) ? v : null;
}

/// <summary>What the sensor layer can reach on this PC.</summary>
public sealed record SourceHealth(bool PawnIoInstalled, string? PawnIoVersion, bool Elevated, bool Nvml, string? Note = null)
{
    /// <summary>CPU and motherboard sensors: the PawnIO driver is installed and we may open it.</summary>
    public bool DriverUsable => PawnIoInstalled && Elevated;
}

/// <summary>The sensor layer. The real one is <see cref="LhmSource"/>; the self-test and screenshots use <see cref="FakeSource"/>.</summary>
public interface ISensorSource : IDisposable
{
    string Description { get; }
    SourceHealth Health { get; }
    IReadOnlyList<SensorInfo> Sensors { get; }
    Snapshot Read();
}

public static class Units
{
    public static string Format(double v, string unit) => unit switch
    {
        "°C" => $"{v:0.0} °C",
        "RPM" => $"{v:N0} RPM",
        "MHz" => v >= 1000 ? $"{v / 1000:0.00} GHz" : $"{v:0} MHz",
        "%" => $"{v:0.0} %",
        "W" => v >= 100 ? $"{v:0} W" : $"{v:0.0} W",
        "V" => $"{v:0.000} V",
        "A" => $"{v:0.00} A",
        "GB" => $"{v:0.0} GB",
        "MB" => $"{v:N0} MB",
        "B/s" => v >= 1_000_000 ? $"{v / 1_000_000:0.0} MB/s" : v >= 1000 ? $"{v / 1000:0.0} KB/s" : $"{v:0} B/s",
        "Wh" => $"{v:0.0} Wh",
        "h" => $"{v:0.0} h",
        "" => $"{v:0.###}",
        _ => $"{v:0.##} {unit}",
    };

    public static string KindName(SensorKind k) => k switch
    {
        SensorKind.Temperature => "Temperatures",
        SensorKind.Fan => "Fans",
        SensorKind.Clock => "Clocks",
        SensorKind.Load => "Load",
        SensorKind.Power => "Power",
        SensorKind.Voltage => "Voltages",
        SensorKind.Current => "Currents",
        SensorKind.Data => "Data",
        SensorKind.Throughput => "Throughput",
        SensorKind.Level => "Levels",
        SensorKind.Control => "Fan control",
        _ => "Other",
    };

    public static string ComponentName(ComponentKind k) => k switch
    {
        ComponentKind.Cpu => "CPU",
        ComponentKind.Gpu => "GPU",
        ComponentKind.Motherboard => "Motherboard",
        ComponentKind.Memory => "Memory",
        ComponentKind.Storage => "Drives",
        ComponentKind.Battery => "Battery",
        _ => "Other",
    };
}
