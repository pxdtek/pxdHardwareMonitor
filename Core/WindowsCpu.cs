using System.Diagnostics;
using Microsoft.Win32;

namespace pxdHardwareMonitor.Core;

/// <summary>
/// What Windows itself knows about the CPU without any driver: its name and rated clock (from the registry) and
/// "% Processor Performance" (the speed as a share of the rated clock, the same counter Task Manager's speed uses).
/// </summary>
public sealed class WindowsCpu : IDisposable
{
    private PerformanceCounter? _perf;

    public string? Name { get; }
    public string Vendor { get; }
    public double? BaseMhz { get; }

    public WindowsCpu()
    {
        try
        {
            using var k = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
            Name = (k?.GetValue("ProcessorNameString") as string)?.Trim();
            if (k?.GetValue("~MHz") is int mhz && mhz > 0) BaseMhz = mhz;
            var id = k?.GetValue("VendorIdentifier") as string ?? "";
            Vendor = id.Contains("Intel", StringComparison.OrdinalIgnoreCase) ? "Intel" : id.Contains("AMD", StringComparison.OrdinalIgnoreCase) ? "AMD" : "";
        }
        catch
        {
            Vendor = "";
        }

        try
        {
            _perf = new PerformanceCounter("Processor Information", "% Processor Performance", "_Total", readOnly: true);
            _perf.NextValue();   // the first read is always 0
        }
        catch
        {
            _perf?.Dispose();
            _perf = null;
        }
    }

    public bool HasPerformance => _perf is not null;

    /// <summary>The CPU's speed now as a percentage of its rated clock (above 100 when boosting).</summary>
    public double? PerformancePct()
    {
        try
        {
            return _perf?.NextValue() is { } v and > 0 ? v : null;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>AMD's Tctl limit by generation (Ryzen 5000 desktop: 90 °C, others 95 °C); Intel's comes from the chip.</summary>
    public static double? KnownTjMax(string? name, string vendor)
    {
        if (vendor != "AMD") return null;
        if (name is not null && System.Text.RegularExpressions.Regex.IsMatch(name, @"Ryzen \d+ 5\d{3}(X3D|X|G)?\b") && !name.Contains("HS") && !name.Contains(" U")) return 90;
        return 95;
    }

    public void Dispose() => _perf?.Dispose();
}
