namespace pxdHardwareMonitor.Core;

public enum Level { None, Ok, Warn, Bad }

/// <summary>When a value turns amber (warn) or red (bad). <see cref="LowerIsWorse"/> for things like battery charge.</summary>
public sealed record Threshold(double? Warn, double? Bad, bool LowerIsWorse = false)
{
    public static readonly Threshold Empty = new(null, null);

    public bool IsEmpty => Warn is null && Bad is null;

    public Level Of(double? v)
    {
        if (v is not { } x) return Level.None;
        if (IsEmpty) return Level.None;
        if (LowerIsWorse)
        {
            if (Bad is { } b && x <= b) return Level.Bad;
            if (Warn is { } w && x <= w) return Level.Warn;
        }
        else
        {
            if (Bad is { } b && x >= b) return Level.Bad;
            if (Warn is { } w && x >= w) return Level.Warn;
        }

        return Level.Ok;
    }
}

public static class Thresholds
{
    /// <summary>The built-in thresholds for a sensor (CPU ones follow its TjMax).</summary>
    public static Threshold Default(SensorInfo s, HardwareFacts? facts)
    {
        var n = s.Name;
        bool Has(string part) => n.Contains(part, StringComparison.OrdinalIgnoreCase);
        switch (s.Kind)
        {
            case SensorKind.Temperature:
                if (Has("Distance to TjMax")) return new Threshold(15, 5, LowerIsWorse: true);
                switch (s.ComponentKind)
                {
                    case ComponentKind.Cpu:
                        var tj = facts?.CpuTjMax ?? 100;
                        return new Threshold(tj - 15, tj - 5);
                    case ComponentKind.Gpu:
                        if (Has("Hot Spot") || Has("Junction") || Has("Memory")) return new Threshold(95, 105);
                        return new Threshold(80, 87);
                    case ComponentKind.Storage:
                        return new Threshold(55, 65);
                    case ComponentKind.Battery:
                        return new Threshold(45, 55);
                    case ComponentKind.Memory:
                        return new Threshold(70, 85);
                    default:
                        return new Threshold(70, 85);
                }
            case SensorKind.Level when s.ComponentKind == ComponentKind.Battery && (Has("Charge") || Has("Level")) && !Has("Degradation") && !Has("Wear"):
                return new Threshold(20, 10, LowerIsWorse: true);
            case SensorKind.Level when s.ComponentKind == ComponentKind.Storage && (Has("Life") || Has("Available Spare")):
                return new Threshold(20, 10, LowerIsWorse: true);
            case SensorKind.Load when s.ComponentKind == ComponentKind.Storage && Has("Used Space"):
                return new Threshold(85, 95);
            case SensorKind.Load when s.ComponentKind == ComponentKind.Memory && (Has("Memory") && !Has("Virtual")):
                return new Threshold(85, 95);
            default:
                return Threshold.Empty;
        }
    }

    /// <summary>The user's own threshold when set, otherwise the default.</summary>
    public static Threshold For(SensorInfo s, HardwareFacts? facts, Settings settings) =>
        settings.Thresholds.TryGetValue(s.Id, out var t) ? new Threshold(t.Warn, t.Bad, t.LowerIsWorse) : Default(s, facts);
}
