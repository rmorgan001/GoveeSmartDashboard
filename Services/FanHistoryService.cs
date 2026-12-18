using System.Text.Json;

namespace GoVeeSmartDashboard.Services;

/// <summary>One change in the fan's state. Source is Auto, You, Outside the app, App started or App stopped.</summary>
public sealed record FanEvent(DateTime Time, bool On, string Source);

/// <summary>A line in the History tab.</summary>
public sealed record FanHistoryItem(string When, string Text, string Color);

/// <summary>Keeps a short history of fan on/off changes in a small file so "ran today" survives restarts.</summary>
public sealed class FanHistoryService
{
    private const int MaxEvents = 500;
    private readonly string _file = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GoveeSmartDashboard", "history.json");
    private readonly List<FanEvent> _events = [];
    private readonly object _lock = new();

    public FanHistoryService()
    {
        try
        {
            if (!File.Exists(_file)) return;
            var list = JsonSerializer.Deserialize<List<FanEvent>>(File.ReadAllText(_file));
            if (list is not null) _events.AddRange(list.OrderBy(e => e.Time));
        }
        catch { /* a missing or damaged history file just starts a fresh history */ }
    }

    public void Add(FanEvent e)
    {
        lock (_lock)
        {
            _events.Add(e);
            if (_events.Count > MaxEvents) _events.RemoveRange(0, _events.Count - MaxEvents);
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
                File.WriteAllText(_file, JsonSerializer.Serialize(_events));
            }
            catch { /* history is a nice-to-have, never break the app for it */ }
        }
    }

    public IReadOnlyList<FanEvent> Snapshot()
    {
        lock (_lock) return [.. _events];
    }

    /// <summary>How long the fan was on today and how many times it switched, counting only time the app was watching.</summary>
    public (TimeSpan OnTime, int Switches) Today(DateTime now)
    {
        var dayStart = now.Date;
        var total = TimeSpan.Zero;
        var switches = 0;
        var on = false;
        var since = dayStart;

        void Close(DateTime end)
        {
            if (!on) return;
            var s = since < dayStart ? dayStart : since;
            var e = end > now ? now : end;
            if (e > s) total += e - s;
        }

        foreach (var ev in Snapshot())
        {
            Close(ev.Time);
            if (ev.Time >= dayStart && ev.Source is "Auto" or "You" or "Outside the app") switches++;
            on = ev.Source != "App stopped" && ev.On;
            since = ev.Time;
        }
        Close(now);
        return (total, switches);
    }

    public static string FormatDuration(TimeSpan t) =>
        t.TotalMinutes < 1 ? "less than a minute" : $"{(int)t.TotalHours} h {t.Minutes} m";
}
