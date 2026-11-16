namespace pxdHardwareMonitor.Core;

/// <summary>Min / max / average since start (or the last reset) and the last 10 minutes of one sensor.</summary>
public sealed class SensorStats
{
    public const int HistoryLength = 600;   // 10 minutes at one read a second

    private readonly (DateTime Time, double Value)[] _ring = new (DateTime, double)[HistoryLength];
    private int _start;
    private double _sum;

    public double? Last { get; private set; }
    public double? Min { get; private set; }
    public double? Max { get; private set; }
    public long Count { get; private set; }
    public double? Average => Count == 0 ? null : _sum / Count;
    public int HistoryCount { get; private set; }

    public void Add(DateTime time, double v)
    {
        if (double.IsNaN(v) || double.IsInfinity(v)) return;
        Last = v;
        Min = Min is { } m ? Math.Min(m, v) : v;
        Max = Max is { } x ? Math.Max(x, v) : v;
        _sum += v;
        Count++;
        var i = (_start + HistoryCount) % HistoryLength;
        _ring[i] = (time, v);
        if (HistoryCount < HistoryLength) HistoryCount++;
        else _start = (_start + 1) % HistoryLength;
    }

    /// <summary>Clears min / max / average (the graph keeps its history).</summary>
    public void ResetStats()
    {
        Min = Max = Last;
        _sum = Last ?? 0;
        Count = Last is null ? 0 : 1;
    }

    /// <summary>The kept history, oldest first.</summary>
    public List<(DateTime Time, double Value)> History()
    {
        var list = new List<(DateTime, double)>(HistoryCount);
        for (var i = 0; i < HistoryCount; i++)
            list.Add(_ring[(_start + i) % HistoryLength]);
        return list;
    }
}
