using System.Text.Json;

namespace pxdHardwareMonitor.Core;

public sealed class SavedThreshold
{
    public double? Warn { get; set; }
    public double? Bad { get; set; }
    public bool LowerIsWorse { get; set; }
}

/// <summary>The app's settings in %APPDATA%\pxdHardwareMonitor\settings.json.</summary>
public sealed class Settings
{
    public Dictionary<string, SavedThreshold> Thresholds { get; set; } = [];
    public string? Selected { get; set; }
    public bool LogCsv { get; set; }
    public string? LogFolder { get; set; }

    public static string FilePath => Path.Combine(Program.DataFolder, "settings.json");
    public string Logs => LogFolder is { Length: > 0 } f ? f : Path.Combine(Program.DataFolder, "Logs");

    public static Settings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new Settings();
        }
        catch
        {
            /* damaged: defaults */
        }

        return new Settings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Program.DataFolder);
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(tmp, FilePath, overwrite: true);
        }
        catch
        {
            /* next change tries again */
        }
    }
}
