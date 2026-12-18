using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GoVeeSmartDashboard.Models;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;

namespace GoVeeSmartDashboard.ViewModels;

public partial class SettingsViewModel : ObservableObject
{
    private readonly Func<Task> _save;
    private readonly Action? _rulesChanged;
    private CancellationTokenSource? _autoSave;
    private bool _rulesDirty;

    // rulesChanged runs once edits to the temperature rules settle, so the fan decision and its explanation use the new values.
    public SettingsViewModel(Func<Task> save, Action? rulesChanged = null)
    {
        _save = save;
        _rulesChanged = rulesChanged;
        Devices.CollectionChanged += OnDevicesChanged;
    }

    [ObservableProperty] public partial string ApiKey { get; set; } = "";
    [ObservableProperty] public partial int PollingIntervalSeconds { get; set; } = 15;
    [ObservableProperty] public partial double LowTempLimit { get; set; } = 60.0;
    [ObservableProperty] public partial double HighTempLimit { get; set; } = 75.0;
    [ObservableProperty] public partial bool IsPolling { get; set; } = true;
    [ObservableProperty] public partial int HighTempContCnt { get; set; } = 1;
    [ObservableProperty] public partial int FanMode { get; set; }
    public double WindowWidth { get; set; }
    public double WindowHeight { get; set; }
    [ObservableProperty] public partial double TempHysteresis { get; set; } = 2.0;
    [ObservableProperty] public partial int MinStateSeconds { get; set; } = 180;
    [ObservableProperty] public partial int SensorLossMinutes { get; set; } = 10;

    [ObservableProperty] public partial string SaveStatus { get; set; } = "";
    [ObservableProperty] public partial string Warnings { get; set; } = "";
    private bool _loading;

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName is nameof(SaveStatus) or nameof(Warnings)) return;
        if (e.PropertyName is nameof(LowTempLimit) or nameof(HighTempLimit) or nameof(TempHysteresis) or nameof(HighTempContCnt))
            _rulesDirty = true;
        Validate();
        QueueAutoSave();
    }

    private void OnDevicesChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.OldItems is not null)
            foreach (ConfiguredDevice d in e.OldItems) d.PropertyChanged -= OnDeviceChanged;
        if (e.NewItems is not null)
            foreach (ConfiguredDevice d in e.NewItems) d.PropertyChanged += OnDeviceChanged;
        if (_loading) return;
        Validate();
        QueueAutoSave();
    }

    private void OnDeviceChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_loading) return;
        Validate();
        QueueAutoSave();
    }

    // Settings are written shortly after the last edit, so typing a number doesn't save every keystroke.
    private void QueueAutoSave()
    {
        if (_loading) return;
        _autoSave?.Cancel();
        var cts = _autoSave = new CancellationTokenSource();
        _ = AutoSaveAsync(cts.Token);
    }

    private async Task AutoSaveAsync(CancellationToken ct)
    {
        try
        {
            await Task.Delay(600, ct);
            if (_rulesDirty) { _rulesDirty = false; _rulesChanged?.Invoke(); }
            await _save();
            SaveStatus = $"Saved ✓ {DateTime.Now:HH:mm:ss}";
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { SaveStatus = $"Couldn't save: {ex.Message}"; }
    }

    // Gentle warnings about values that are legal but probably not what you want.
    private void Validate()
    {
        var w = new List<string>();
        if (string.IsNullOrWhiteSpace(ApiKey))
            w.Add("Add your Govee API key above so the app can read and control the plug.");
        if (!Devices.Any(d => d.Enabled && d.Transport == DeviceTransport.Rest))
            w.Add("No enabled plug in the device list, so the fan can't be controlled.");
        if (PollingIntervalSeconds < 5)
            w.Add("Checking more often than every 5 seconds may hit Govee's request limits.");
        if (TempHysteresis <= 0 && MinStateSeconds <= 0)
            w.Add("With no gap and no minimum time, the fan can switch on and off rapidly.");
        Warnings = string.Join("\n", w.Select(x => "⚠ " + x));
    }

    public ObservableCollection<ConfiguredDevice> Devices { get; } = [];
    public void Load(AppSettings s)
    {
        _loading = true;
        ApiKey=s.ApiKey; PollingIntervalSeconds=s.PollingIntervalSeconds; LowTempLimit=s.LowTempLimit; HighTempLimit=s.HighTempLimit; IsPolling=s.IsPolling;
        HighTempContCnt=s.HighTempContCnt; FanMode=Math.Clamp(s.FanMode,0,2); WindowWidth=s.WindowWidth; WindowHeight=s.WindowHeight;
        TempHysteresis=s.TempHysteresis; MinStateSeconds=s.MinStateSeconds; SensorLossMinutes=s.SensorLossMinutes; Devices.Clear();
        foreach (var d in s.Devices)
            Devices.Add(new ConfiguredDevice { Name=d.Name, Model=d.Model, Transport=d.Transport, DeviceId=d.DeviceId, Enabled=d.Enabled });
        _loading = false;
        Validate();
    }

    [RelayCommand] private void AddDevice() =>
        Devices.Add(new ConfiguredDevice { Name="New Device", Model="H5110", Transport=DeviceTransport.Bluetooth });
    [RelayCommand] private void RemoveDevice(ConfiguredDevice? d)
    {
        if (d is not null) Devices.Remove(d);
    }

    // Resets the tuning values only; your API key, devices and fan mode are left alone.
    [RelayCommand] private void RestoreDefaults()
    {
        var d = new AppSettings();
        PollingIntervalSeconds = d.PollingIntervalSeconds; LowTempLimit = d.LowTempLimit; HighTempLimit = d.HighTempLimit;
        HighTempContCnt = d.HighTempContCnt; TempHysteresis = d.TempHysteresis; MinStateSeconds = d.MinStateSeconds;
        SensorLossMinutes = d.SensorLossMinutes;
        SaveStatus = "Defaults restored.";
    }

    public AppSettings ToSettings() => new()
    {
        ApiKey=ApiKey.Trim(), PollingIntervalSeconds=Math.Clamp(PollingIntervalSeconds,2,300), LowTempLimit=Math.Round(LowTempLimit, 2), HighTempLimit=Math.Round(HighTempLimit, 2), IsPolling=IsPolling, HighTempContCnt=HighTempContCnt, FanMode=FanMode, WindowWidth=WindowWidth, WindowHeight=WindowHeight, TempHysteresis=Math.Max(0, Math.Round(TempHysteresis, 2)), MinStateSeconds=Math.Max(0, MinStateSeconds), SensorLossMinutes=Math.Max(1, SensorLossMinutes), Devices=
        [
            .. Devices.Select(d => new ConfiguredDeviceData
            {
                Name = d.Name, Model = d.Model.Trim(), Transport = d.Transport, DeviceId = d.DeviceId.Trim(),
                Enabled = d.Enabled
            })
        ]
    };
}
