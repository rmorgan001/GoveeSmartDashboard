using System.Text.Json;

namespace GoVeeSmartDashboard.Services;

public sealed record TempSample(DateTime Time, double TempF);

/// <summary>Keeps today's temperature readings per sensor so the Main tab can chart them, and survives restarts.</summary>
public sealed class TempHistoryService
{
    private static readonly TimeSpan MinGap = TimeSpan.FromSeconds(30);
    private readonly string _file = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GoveeSmartDashboard", "temps.json");
    private readonly Dictionary<string, List<TempSample>> _data = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _lock = new();
    private bool _dirty;

    public TempHistoryService()
    {
        try
        {
            if (!File.Exists(_file)) return;
            var loaded = JsonSerializer.Deserialize<Dictionary<string, List<TempSample>>>(File.ReadAllText(_file));
            if (loaded is null) return;
            foreach (var (name, list) in loaded)
                _data[name] = [.. list.Where(s => s.Time.Date == DateTime.Today).OrderBy(s => s.Time)];
        }
        catch { /* a missing or damaged file just starts today's chart fresh */ }
    }

    /// <summary>Records a reading, at most one every 30 seconds per sensor, and only keeps today's.</summary>
    public void Add(string sensor, DateTime time, double tempF)
    {
        lock (_lock)
        {
            if (!_data.TryGetValue(sensor, out var list)) _data[sensor] = list = [];
            list.RemoveAll(s => s.Time.Date != time.Date);
            if (list.Count > 0 && time - list[^1].Time < MinGap) return;
            list.Add(new TempSample(time, tempF));
            _dirty = true;
        }
    }

    public IReadOnlyList<TempSample> Today(string sensor)
    {
        lock (_lock)
            return _data.TryGetValue(sensor, out var list) ? [.. list.Where(s => s.Time.Date == DateTime.Today)] : [];
    }

    public void SaveIfDirty()
    {
        lock (_lock)
        {
            if (!_dirty) return;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
                File.WriteAllText(_file, JsonSerializer.Serialize(_data));
                _dirty = false;
            }
            catch { /* charts are a nice-to-have, never break the app for them */ }
        }
    }
}
