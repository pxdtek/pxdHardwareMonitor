using System.Globalization;
using System.Text;

namespace pxdHardwareMonitor.Core;

/// <summary>
/// Writes one row per read: the time, then one column per sensor ("Component / Name [unit]"). Invariant numbers
/// (a dot for decimals) so every spreadsheet reads them; an empty cell when a sensor had no value that second.
/// </summary>
public sealed class CsvLog : IDisposable
{
    private readonly StreamWriter _w;
    private readonly List<SensorInfo> _sensors;

    public string Path { get; }
    public long Rows { get; private set; }

    public CsvLog(string path, IReadOnlyList<SensorInfo> sensors)
    {
        Path = path;
        _sensors = sensors.ToList();
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path))!);
        _w = new StreamWriter(new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read), new UTF8Encoding(true));
        var head = new StringBuilder("Time");
        foreach (var s in _sensors)
            head.Append(',').Append(Quote($"{s.Component} / {s.Name}" + (s.Unit.Length > 0 ? $" [{s.Unit}]" : "")));
        _w.WriteLine(head.ToString());
        _w.Flush();
    }

    /// <summary>A file name for a new log: pxdHM-yyyyMMdd-HHmmss.csv.</summary>
    public static string NewPath(string folder, DateTime now) => System.IO.Path.Combine(folder, $"pxdHM-{now:yyyyMMdd-HHmmss}.csv");

    public void Append(Snapshot s)
    {
        var row = new StringBuilder(s.Time.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
        foreach (var sensor in _sensors)
        {
            row.Append(',');
            if (s.Values.TryGetValue(sensor.Id, out var v))
                row.Append(Math.Round(v, 3).ToString("0.###", CultureInfo.InvariantCulture));
        }

        _w.WriteLine(row.ToString());
        _w.Flush();
        Rows++;
    }

    public static string Quote(string f) =>
        f.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? "\"" + f.Replace("\"", "\"\"") + "\"" : f;

    /// <summary>Splits one CSV line (quoted fields allowed). Used by the self-test to read a log back.</summary>
    public static List<string> Split(string line)
    {
        var cells = new List<string>();
        var cur = new StringBuilder();
        var quoted = false;
        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (quoted)
            {
                if (c == '"' && i + 1 < line.Length && line[i + 1] == '"') { cur.Append('"'); i++; }
                else if (c == '"') quoted = false;
                else cur.Append(c);
            }
            else if (c == '"') quoted = true;
            else if (c == ',') { cells.Add(cur.ToString()); cur.Clear(); }
            else cur.Append(c);
        }

        cells.Add(cur.ToString());
        return cells;
    }

    public void Dispose() => _w.Dispose();
}
