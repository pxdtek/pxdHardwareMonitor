namespace pxdHardwareMonitor.Core;

/// <summary>
/// The few sensors the overview and the throttle check need, picked from whatever the sensor layer found
/// (names follow LibreHardwareMonitor's: Intel "CPU Package", AMD "Core (Tctl/Tdie)", NVIDIA / AMD "GPU Core", ...).
/// </summary>
public sealed class Roles
{
    public const string WindowsClockId = "pxd/cpu/clock-windows";

    public string? CpuTemp { get; init; }
    public string? CpuLoad { get; init; }
    public string? CpuClock { get; init; }
    public List<string> CpuCoreClocks { get; init; } = [];
    public string? CpuPower { get; init; }
    public string? CpuPpt { get; init; }
    public string? CpuPptLimit { get; init; }
    public string? GpuTemp { get; init; }
    public string? GpuHotSpot { get; init; }
    public string? GpuLoad { get; init; }
    public string? GpuClock { get; init; }
    public string? GpuPower { get; init; }
    public string? Fan { get; init; }
    public string? FanLabel { get; init; }

    public static Roles Find(IReadOnlyList<SensorInfo> all)
    {
        SensorInfo? First(ComponentKind c, SensorKind k, params string[] names)
        {
            foreach (var n in names)
                if (all.FirstOrDefault(s => s.ComponentKind == c && s.Kind == k && s.Name.Equals(n, StringComparison.OrdinalIgnoreCase)) is { } hit)
                    return hit;
            return null;
        }

        var cpuTemp = First(ComponentKind.Cpu, SensorKind.Temperature, "CPU Package", "Core (Tctl/Tdie)", "Core (Tctl)", "Core (Tdie)", "CCDs Max (Tdie)", "Core Max")
                      ?? all.FirstOrDefault(s => s.ComponentKind == ComponentKind.Cpu && s.Kind == SensorKind.Temperature && !s.Name.Contains("Distance", StringComparison.OrdinalIgnoreCase));
        var coreClocks = all.Where(s => s.ComponentKind == ComponentKind.Cpu && s.Kind == SensorKind.Clock && s.Id != WindowsClockId
                                        && s.Name.Contains("Core #", StringComparison.OrdinalIgnoreCase) && !s.Name.Contains("Effective", StringComparison.OrdinalIgnoreCase))
            .Select(s => s.Id).ToList();
        var cpuClock = First(ComponentKind.Cpu, SensorKind.Clock, "Cores (Average)", "Cores (Average Effective)")?.Id
                       ?? (coreClocks.Count > 0 ? null : all.FirstOrDefault(s => s.Id == WindowsClockId)?.Id);

        // Fans: a CPU fan on the motherboard, then any motherboard fan, then the graphics card's.
        var fan = all.FirstOrDefault(s => s.ComponentKind == ComponentKind.Motherboard && s.Kind == SensorKind.Fan && s.Name.Contains("CPU", StringComparison.OrdinalIgnoreCase))
                  ?? all.FirstOrDefault(s => s.ComponentKind == ComponentKind.Motherboard && s.Kind == SensorKind.Fan)
                  ?? all.FirstOrDefault(s => s.ComponentKind == ComponentKind.Gpu && s.Kind == SensorKind.Fan)
                  ?? all.FirstOrDefault(s => s.Kind == SensorKind.Fan);

        return new Roles
        {
            CpuTemp = cpuTemp?.Id,
            CpuLoad = First(ComponentKind.Cpu, SensorKind.Load, "CPU Total")?.Id,
            CpuClock = cpuClock,
            CpuCoreClocks = coreClocks,
            CpuPower = First(ComponentKind.Cpu, SensorKind.Power, "CPU Package", "Package")?.Id,
            CpuPpt = First(ComponentKind.Cpu, SensorKind.Power, "PPT")?.Id,
            CpuPptLimit = First(ComponentKind.Cpu, SensorKind.Power, "PPT Limit")?.Id,
            GpuTemp = First(ComponentKind.Gpu, SensorKind.Temperature, "GPU Core")?.Id,
            GpuHotSpot = First(ComponentKind.Gpu, SensorKind.Temperature, "GPU Hot Spot")?.Id,
            GpuLoad = First(ComponentKind.Gpu, SensorKind.Load, "GPU Core", "D3D 3D")?.Id,
            GpuClock = First(ComponentKind.Gpu, SensorKind.Clock, "GPU Core")?.Id,
            GpuPower = First(ComponentKind.Gpu, SensorKind.Power, "GPU Package", "GPU Power", "GPU Board Power")?.Id,
            Fan = fan?.Id,
            FanLabel = fan is null ? null : fan.ComponentKind == ComponentKind.Gpu ? "Graphics card fan" : fan.Name.Contains("CPU", StringComparison.OrdinalIgnoreCase) ? "CPU fan" : fan.Name,
        };
    }

    /// <summary>The CPU's clock now: its average sensor, the average of its cores, or Windows' estimate.</summary>
    public double? CpuClockNow(Snapshot s)
    {
        if (s[CpuClock] is { } c && c > 0) return c;
        var cores = CpuCoreClocks.Select(id => s[id]).Where(v => v is > 0).Select(v => v!.Value).ToList();
        if (cores.Count > 0) return cores.Average();
        return s[WindowsClockId] is { } w && w > 0 ? w : null;
    }
}
