namespace pxdHardwareMonitor.Core;

/// <summary>
/// A recorded or made-up sensor feed: a fixed sensor list and a function that gives the values (and facts) for read
/// number n. Each read is one second after the last. Used by the self-test and the README screenshots.
/// </summary>
public sealed class FakeSource : ISensorSource
{
    private readonly Func<int, Dictionary<string, double>> _values;
    private readonly Func<int, HardwareFacts> _facts;
    private int _n;

    public FakeSource(IReadOnlyList<SensorInfo> sensors, Func<int, Dictionary<string, double>> values, Func<int, HardwareFacts> facts, SourceHealth? health = null, DateTime? start = null)
    {
        Sensors = sensors;
        _values = values;
        _facts = facts;
        Health = health ?? new SourceHealth(true, "2.0.1", true, true);
        Start = start ?? new DateTime(2026, 11, 15, 20, 0, 0);
    }

    public string Description => "Made-up sensor data";
    public SourceHealth Health { get; }
    public IReadOnlyList<SensorInfo> Sensors { get; }
    public DateTime Start { get; }
    public int Count => _n;

    public Snapshot Read()
    {
        var n = _n++;
        return new Snapshot(Start.AddSeconds(n), _values(n), _facts(n));
    }

    public void Dispose()
    {
    }
}
