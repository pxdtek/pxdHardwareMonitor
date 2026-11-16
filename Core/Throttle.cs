namespace pxdHardwareMonitor.Core;

[Flags]
public enum Slowdown
{
    None = 0,
    /// <summary>Too hot: at or near its temperature limit, or the chip says so.</summary>
    Thermal = 1,
    /// <summary>At its power limit (PL1 / PL2 / PPT, or the graphics card's power cap).</summary>
    Power = 2,
    /// <summary>Well below its rated clock under load, but neither hot nor at a known power limit.</summary>
    Unexplained = 4,
}

/// <summary>The verdict for one chip (CPU or GPU), in plain English.</summary>
public sealed class ChipVerdict
{
    public string Chip { get; init; } = "";
    /// <summary>The chip's sensors were found at all.</summary>
    public bool Present { get; set; }
    /// <summary>There's enough to judge (a temperature, or a clock under load, or the chip's own reasons).</summary>
    public bool Known { get; set; }
    /// <summary>What's slowing it now (held for 3 of the last 5 reads, so one odd reading doesn't count).</summary>
    public Slowdown Now { get; set; }
    public string Summary { get; set; } = "";
    public List<string> Details { get; set; } = [];
    public TimeSpan ThermalTime { get; set; }
    public TimeSpan PowerTime { get; set; }
    public TimeSpan SlowTime { get; set; }

    public bool Slowing => Now != Slowdown.None;

    /// <summary>"heat", "power limit", "heat and power limit", "unknown cause".</summary>
    public string CauseText => Now switch
    {
        Slowdown.None => "no",
        _ when Now.HasFlag(Slowdown.Thermal) && Now.HasFlag(Slowdown.Power) => "heat + power",
        _ when Now.HasFlag(Slowdown.Thermal) => "heat",
        _ when Now.HasFlag(Slowdown.Power) => "power limit",
        _ => "below rated clock",
    };
}

public sealed class ThrottleReport
{
    public ChipVerdict Cpu { get; init; } = new() { Chip = "CPU" };
    public ChipVerdict Gpu { get; init; } = new() { Chip = "GPU" };
    public bool Slowing => Cpu.Slowing || Gpu.Slowing;

    public string Headline =>
        Cpu.Slowing && Gpu.Slowing ? "Both the CPU and the graphics card are slowing themselves down."
        : Cpu.Slowing ? Cpu.Summary
        : Gpu.Slowing ? Gpu.Summary
        : !Cpu.Known && !Gpu.Known ? "Can't tell yet whether the CPU or graphics card is slowing down."
        : "No throttling: neither the CPU nor the graphics card is slowing itself down.";
}

/// <summary>
/// Is the CPU or GPU slowing itself down? Checks every read for thermal throttling (temperature at or near TjMax,
/// PROCHOT / thermal status bits, clocks well below base while hot under load) and power-limit throttling (package
/// power at PL1 / PL2 or PPT, the chip's power-limit bits, NVIDIA's power cap reasons, graphics power at its limit).
/// A cause counts once it shows in 3 of the last 5 reads.
/// </summary>
public sealed class ThrottleDetector
{
    private const int Window = 5;
    private const int Needed = 3;
    private readonly Queue<Slowdown> _cpuRecent = new();
    private readonly Queue<Slowdown> _gpuRecent = new();
    private DateTime? _lastTime;
    private TimeSpan _cpuHeat, _cpuPower, _cpuSlow, _gpuHeat, _gpuPower, _gpuSlow;

    public ThrottleReport Last { get; private set; } = new();

    public void Reset()
    {
        _cpuRecent.Clear();
        _gpuRecent.Clear();
        _lastTime = null;
        _cpuHeat = _cpuPower = _cpuSlow = _gpuHeat = _gpuPower = _gpuSlow = TimeSpan.Zero;
        Last = new ThrottleReport();
    }

    public void ResetTimes() => _cpuHeat = _cpuPower = _cpuSlow = _gpuHeat = _gpuPower = _gpuSlow = TimeSpan.Zero;

    public ThrottleReport Evaluate(Snapshot s, Roles r, IReadOnlyList<SensorInfo> sensors)
    {
        var dt = _lastTime is { } t ? s.Time - t : TimeSpan.Zero;
        if (dt < TimeSpan.Zero || dt > TimeSpan.FromSeconds(5)) dt = TimeSpan.FromSeconds(1);
        _lastTime = s.Time;

        var cpu = new ChipVerdict { Chip = "CPU" };
        var cpuRaw = Cpu(s, r, sensors, cpu);
        cpu.Now = Hold(_cpuRecent, cpuRaw);
        if (cpu.Now.HasFlag(Slowdown.Thermal)) _cpuHeat += dt;
        if (cpu.Now.HasFlag(Slowdown.Power)) _cpuPower += dt;
        if (cpu.Now.HasFlag(Slowdown.Unexplained)) _cpuSlow += dt;
        (cpu.ThermalTime, cpu.PowerTime, cpu.SlowTime) = (_cpuHeat, _cpuPower, _cpuSlow);
        DescribeCpu(s, r, cpu);

        var gpu = new ChipVerdict { Chip = "GPU" };
        var gpuRaw = Gpu(s, r, sensors, gpu);
        gpu.Now = Hold(_gpuRecent, gpuRaw);
        if (gpu.Now.HasFlag(Slowdown.Thermal)) _gpuHeat += dt;
        if (gpu.Now.HasFlag(Slowdown.Power)) _gpuPower += dt;
        (gpu.ThermalTime, gpu.PowerTime, gpu.SlowTime) = (_gpuHeat, _gpuPower, _gpuSlow);
        DescribeGpu(s, r, gpu);

        return Last = new ThrottleReport { Cpu = cpu, Gpu = gpu };
    }

    private static Slowdown Hold(Queue<Slowdown> recent, Slowdown now)
    {
        recent.Enqueue(now);
        while (recent.Count > Window) recent.Dequeue();
        var held = Slowdown.None;
        foreach (var f in new[] { Slowdown.Thermal, Slowdown.Power, Slowdown.Unexplained })
            if (recent.Count(x => x.HasFlag(f)) >= Needed)
                held |= f;
        if (held.HasFlag(Slowdown.Unexplained) && (held & (Slowdown.Thermal | Slowdown.Power)) != 0)
            held &= ~Slowdown.Unexplained;
        return held;
    }

    // ---------- CPU ----------

    public static double TjMaxOf(HardwareFacts f) => f.CpuTjMax ?? (f.CpuVendor == "AMD" ? 95 : 100);

    private static Slowdown Cpu(Snapshot s, Roles r, IReadOnlyList<SensorInfo> sensors, ChipVerdict v)
    {
        var f = s.Facts;
        var temp = s[r.CpuTemp];
        var load = s[r.CpuLoad];
        var clock = r.CpuClockNow(s);
        var baseMhz = f.CpuBaseMhz;
        var power = s[r.CpuPower];
        var tj = TjMaxOf(f);
        v.Present = sensors.Any(x => x.ComponentKind == ComponentKind.Cpu) || f.CpuName is not null;
        v.Known = temp is not null || f.CpuLimits is not null || (load is not null && clock is not null && baseMhz is not null);

        var result = Slowdown.None;
        var slowClock = load >= 50 && clock is { } c && baseMhz is { } b && b > 0 && c < 0.8 * b;
        var limits = f.CpuLimits ?? IntelLimitBits.None;
        if (temp >= tj - 3 || (limits & (IntelLimitBits.Prochot | IntelLimitBits.Thermal | IntelLimitBits.PackageThermal | IntelLimitBits.VrThermal)) != 0 || (slowClock && temp >= tj - 10))
            result |= Slowdown.Thermal;
        var ppt = s[r.CpuPpt];
        var pptLimit = s[r.CpuPptLimit];
        if ((limits & (IntelLimitBits.Pl1 | IntelLimitBits.Pl2 | IntelLimitBits.Current)) != 0
            || (f.CpuPl1W is { } pl1 && pl1 > 0 && power >= 0.97 * pl1 && load >= 50)
            || (f.CpuPl2W is { } pl2 && pl2 > 0 && power >= 0.97 * pl2)
            || (ppt is { } p && pptLimit is { } pl && pl > 0 && p >= 0.97 * pl && load >= 50))
            result |= Slowdown.Power;
        if (slowClock && result == Slowdown.None)
            result |= Slowdown.Unexplained;
        return result;
    }

    private static void DescribeCpu(Snapshot s, Roles r, ChipVerdict v)
    {
        var f = s.Facts;
        var temp = s[r.CpuTemp];
        var load = s[r.CpuLoad];
        var clock = r.CpuClockNow(s);
        var baseMhz = f.CpuBaseMhz;
        var power = s[r.CpuPower];
        var tj = TjMaxOf(f);
        var tjText = f.CpuTjMaxFromChip ? $"{tj:0} °C" : $"about {tj:0} °C";
        var limits = f.CpuLimits ?? IntelLimitBits.None;
        var d = v.Details;
        string Ghz(double mhz) => $"{mhz / 1000:0.0#} GHz";

        if (!v.Present)
        {
            v.Summary = "No CPU sensors found.";
            return;
        }

        if (!v.Known)
        {
            v.Summary = "Can't tell for the CPU: its temperature, clocks and power need the PawnIO driver and administrator rights.";
            return;
        }

        if (v.Now.HasFlag(Slowdown.Thermal))
        {
            v.Summary = v.Now.HasFlag(Slowdown.Power)
                ? "The CPU is slowing itself down: it's too hot and at its power limit."
                : "The CPU is slowing itself down because it's too hot.";
            if (temp is { } t) d.Add($"It's at {t:0} °C and starts slowing down at {tjText} (its TjMax).");
            if ((limits & (IntelLimitBits.Prochot | IntelLimitBits.Thermal | IntelLimitBits.PackageThermal)) != 0)
                d.Add("The CPU itself reports a thermal limit (PROCHOT / thermal status).");
            if (clock is { } c && baseMhz is { } b && load is { } l && c < b)
                d.Add($"Under {l:0} % load it runs at {Ghz(c)}, below its rated {Ghz(b)}.");
            d.Add("Check the CPU cooler: are its fans spinning, is the heatsink or pump seated firmly, is there dust in the fins or filters? Old thermal paste can be the cause too.");
        }

        if (v.Now.HasFlag(Slowdown.Power))
        {
            if (!v.Now.HasFlag(Slowdown.Thermal))
                v.Summary = "The CPU is held back by its power limit, not by heat.";
            if (power is { } p && f.CpuPl1W is { } pl1 && p >= 0.97 * pl1)
                d.Add($"It's drawing {p:0} W and its long-term power limit (PL1) is {pl1:0} W" + (f.CpuPl2W is { } pl2 ? $" (short-term PL2: {pl2:0} W)." : "."));
            else if (power is { } p2 && f.CpuPl2W is { } pl2b)
                d.Add($"It's drawing {p2:0} W, at its short-term power limit (PL2) of {pl2b:0} W.");
            else if (s[r.CpuPpt] is { } ppt && s[r.CpuPptLimit] is { } pptl)
                d.Add($"It's drawing {ppt:0} W of its {pptl:0} W package power limit (PPT).");
            if ((limits & (IntelLimitBits.Pl1 | IntelLimitBits.Pl2)) != 0)
                d.Add("The CPU itself reports that it's at its power limit.");
            if (!v.Now.HasFlag(Slowdown.Thermal) && temp is { } t2)
                d.Add($"It's at {t2:0} °C, below its {tjText} limit, so heat isn't the problem.");
            d.Add("This is normal during long heavy work on many PCs and most laptops. The limit is set by the motherboard or laptop maker; it can often be raised in the BIOS if the cooling can take it.");
        }

        if (v.Now.HasFlag(Slowdown.Unexplained))
        {
            v.Summary = "The CPU is running well below its rated speed under load.";
            if (clock is { } c && baseMhz is { } b && load is { } l)
                d.Add($"It runs at {Ghz(c)} under {l:0} % load; its rated speed is {Ghz(b)}.");
            d.Add(temp is { } t ? $"It isn't hot ({t:0} °C), so it's not heat." : "Its temperature can't be read without the PawnIO driver, so heat can't be ruled out.");
            d.Add("Likely causes: a power-saving plan in Windows, a laptop running on battery, or a power or current limit set by the motherboard. Try the Balanced or a performance power plan and plug the charger in.");
        }

        if (v.Now == Slowdown.None)
        {
            v.Summary = temp is null
                ? "The CPU isn't slowing down as far as Windows can tell."
                : "The CPU is running normally.";
            if (temp is { } t) d.Add($"{t:0} °C, {tj - t:0} °C below the {tjText} where it would slow down.");
            if (clock is { } c && baseMhz is { } b) d.Add($"Clock {Ghz(c)} (rated {Ghz(b)})" + (load is { } l ? $" at {l:0} % load." : "."));
            if (power is { } p && f.CpuPl1W is { } pl1) d.Add($"Power {p:0} W of its {pl1:0} W long-term limit.");
            if (temp is null) d.Add("Its temperature needs the PawnIO driver and administrator rights, so heat can't be checked.");
        }

        AddTimes(v, "heat", "its power limit", "below its rated clock");
    }

    // ---------- GPU ----------

    private static Slowdown Gpu(Snapshot s, Roles r, IReadOnlyList<SensorInfo> sensors, ChipVerdict v)
    {
        var f = s.Facts;
        var temp = s[r.GpuTemp];
        var hot = s[r.GpuHotSpot];
        var load = s[r.GpuLoad];
        var power = s[r.GpuPower];
        var reasons = f.GpuReasons ?? GpuReasons.None;
        v.Present = sensors.Any(x => x.ComponentKind == ComponentKind.Gpu) || f.GpuName is not null;
        v.Known = temp is not null || f.GpuReasons is not null;

        var result = Slowdown.None;
        var slowdownAt = f.GpuSlowdownTempC;
        if ((reasons & (GpuReasons.SwThermal | GpuReasons.HwThermal | GpuReasons.HwSlowdown)) != 0
            || (slowdownAt is { } sd && temp >= sd - 1)
            || (slowdownAt is null && temp >= 88)
            || hot >= 105)
            result |= Slowdown.Thermal;
        if ((reasons.HasFlag(GpuReasons.SwPowerCap) && load >= 50)
            || reasons.HasFlag(GpuReasons.HwPowerBrake)
            || (f.GpuPowerLimitW is { } lim && lim > 0 && power >= 0.97 * lim && load >= 50))
            result |= Slowdown.Power;
        return result;
    }

    private static void DescribeGpu(Snapshot s, Roles r, ChipVerdict v)
    {
        var f = s.Facts;
        var temp = s[r.GpuTemp];
        var hot = s[r.GpuHotSpot];
        var load = s[r.GpuLoad];
        var power = s[r.GpuPower];
        var reasons = f.GpuReasons ?? GpuReasons.None;
        var d = v.Details;

        if (!v.Present)
        {
            v.Summary = "No graphics card sensors found.";
            return;
        }

        if (!v.Known)
        {
            v.Summary = "Can't tell for the graphics card: it reports no temperature.";
            return;
        }

        var temps = temp is { } t ? $"GPU {t:0} °C" + (hot is { } h ? $", hot spot {h:0} °C" : "") : null;
        if (v.Now.HasFlag(Slowdown.Thermal))
        {
            v.Summary = v.Now.HasFlag(Slowdown.Power)
                ? "The graphics card is slowing itself down: it's hot and at its power limit."
                : "The graphics card is slowing itself down because it's too hot.";
            if (temps is not null) d.Add(temps + (f.GpuSlowdownTempC is { } sd ? $"; it slows down from {sd:0} °C." : "."));
            if ((reasons & (GpuReasons.SwThermal | GpuReasons.HwThermal)) != 0) d.Add("The NVIDIA driver reports a thermal slowdown.");
            if (reasons.HasFlag(GpuReasons.HwSlowdown)) d.Add("The card's hardware slowdown is on (heat, or its power supply can't keep up).");
            d.Add("Check that its fans spin, blow the dust out of the cooler, and give the case more airflow.");
        }

        if (v.Now.HasFlag(Slowdown.Power))
        {
            if (!v.Now.HasFlag(Slowdown.Thermal))
                v.Summary = "The graphics card is at its power limit.";
            if (power is { } p && f.GpuPowerLimitW is { } lim)
                d.Add($"It's drawing {p:0} W of its {lim:0} W limit" + (load is { } l ? $" at {l:0} % load." : "."));
            if (reasons.HasFlag(GpuReasons.SwPowerCap)) d.Add("The NVIDIA driver reports it's capping the clock to stay under the power limit.");
            if (reasons.HasFlag(GpuReasons.HwPowerBrake))
                d.Add("Its power brake is on: the power supply or cable signalled it can't deliver more. Check the PCIe power cables.");
            else
                d.Add("This is normal under heavy gaming: it trims the boost clock a little and does no harm.");
        }

        if (v.Now == Slowdown.None)
        {
            v.Summary = "The graphics card is running normally.";
            if (temps is not null) d.Add(temps + (f.GpuSlowdownTempC is { } sd ? $"; it would slow down from {sd:0} °C." : "."));
            if (power is { } p && f.GpuPowerLimitW is { } lim) d.Add($"Power {p:0} W of its {lim:0} W limit" + (load is { } l ? $" at {l:0} % load." : "."));
        }

        AddTimes(v, "heat", "its power limit", "");
    }

    private static void AddTimes(ChipVerdict v, string heat, string power, string slow)
    {
        var parts = new List<string>();
        if (v.ThermalTime >= TimeSpan.FromSeconds(1)) parts.Add($"{Span(v.ThermalTime)} by {heat}");
        if (v.PowerTime >= TimeSpan.FromSeconds(1)) parts.Add($"{Span(v.PowerTime)} by {power}");
        if (slow.Length > 0 && v.SlowTime >= TimeSpan.FromSeconds(1)) parts.Add($"{Span(v.SlowTime)} {slow}");
        if (parts.Count > 0) v.Details.Add("Since start: slowed " + string.Join(", ", parts) + ".");
    }

    public static string Span(TimeSpan t) =>
        t.TotalHours >= 1 ? $"{(int)t.TotalHours} h {t.Minutes} min" : t.TotalMinutes >= 1 ? $"{(int)t.TotalMinutes} min {t.Seconds} s" : $"{t.Seconds} s";
}
