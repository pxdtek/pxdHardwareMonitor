namespace pxdHardwareMonitor.Core;

/// <summary>
/// Reads the sensor layer once a second and keeps everything the window shows: per-sensor min / max / average and
/// history, the throttle verdict, and the optional CSV log. Works the same on real and recorded/fake sensors.
/// </summary>
public sealed class SensorHub : IDisposable
{
    private readonly object _lock = new();
    private readonly Dictionary<string, SensorStats> _stats = [];

    public ISensorSource Source { get; }
    public IReadOnlyList<SensorInfo> Sensors { get; }
    public Roles Roles { get; }
    public ThrottleDetector Detector { get; } = new();
    public Snapshot? Last { get; private set; }
    public ThrottleReport Report => Detector.Last;
    public CsvLog? Log { get; private set; }
    public long Reads { get; private set; }

    public SensorHub(ISensorSource source)
    {
        Source = source;
        Sensors = source.Sensors;
        Roles = Roles.Find(Sensors);
        foreach (var s in Sensors)
            _stats[s.Id] = new SensorStats();
    }

    public SensorStats? Stats(string id)
    {
        lock (_lock) return _stats.GetValueOrDefault(id);
    }

    /// <summary>One read: values, stats, verdict, CSV row. Safe to call from a worker thread.</summary>
    public Snapshot Tick()
    {
        var snap = Source.Read();
        lock (_lock)
        {
            foreach (var (id, v) in snap.Values)
                if (_stats.TryGetValue(id, out var st))
                    st.Add(snap.Time, v);
            Detector.Evaluate(snap, Roles, Sensors);
            Last = snap;
            Reads++;
            try
            {
                Log?.Append(snap);
            }
            catch
            {
                /* disk full or file gone: stop logging rather than crash */
                Log?.Dispose();
                Log = null;
            }
        }

        return snap;
    }

    public void ResetStats()
    {
        lock (_lock)
        {
            foreach (var s in _stats.Values) s.ResetStats();
            Detector.ResetTimes();
        }
    }

    public string StartLog(string folder)
    {
        lock (_lock)
        {
            Log?.Dispose();
            Log = new CsvLog(CsvLog.NewPath(folder, DateTime.Now), Sensors);
            return Log.Path;
        }
    }

    public void StopLog()
    {
        lock (_lock)
        {
            Log?.Dispose();
            Log = null;
        }
    }

    public void Dispose()
    {
        StopLog();
        Source.Dispose();
    }
}
