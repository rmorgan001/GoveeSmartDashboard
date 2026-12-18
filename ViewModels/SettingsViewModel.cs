using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GoVeeSmartDashboard.Models;
using System.Collections.ObjectModel;
using System.ComponentModel;

namespace GoVeeSmartDashboard.ViewModels;

public partial class SettingsViewModel(Func<Task> save) : ObservableObject
{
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
        if (!_loading && SaveStatus.StartsWith("Saved")) SaveStatus = "";
        Validate();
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

    [RelayCommand] private async Task AddDeviceAsync()
    {
        Devices.Add(new ConfiguredDevice { Name="New Device", Model="H5110", Transport=DeviceTransport.Bluetooth });
        await save();
    }
    [RelayCommand] private async Task RemoveDeviceAsync(ConfiguredDevice? d)
    {
        if (d is null) return; Devices.Remove(d); await save();
    }
    [RelayCommand] private async Task SaveAsync()
    {
        Validate();
        try { await save(); SaveStatus = $"Saved ✓ {DateTime.Now:HH:mm:ss}"; }
        catch (Exception ex) { SaveStatus = $"Couldn't save: {ex.Message}"; }
    }

    // Resets the tuning values only; your API key, devices and fan mode are left alone.
    [RelayCommand] private void RestoreDefaults()
    {
        var d = new AppSettings();
        PollingIntervalSeconds = d.PollingIntervalSeconds; LowTempLimit = d.LowTempLimit; HighTempLimit = d.HighTempLimit;
        HighTempContCnt = d.HighTempContCnt; TempHysteresis = d.TempHysteresis; MinStateSeconds = d.MinStateSeconds;
        SensorLossMinutes = d.SensorLossMinutes;
        SaveStatus = "Defaults restored. Press Save Settings to keep them.";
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
