using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GoVeeSmartDashboard.Models;
using System.Collections.ObjectModel;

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

    public ObservableCollection<ConfiguredDevice> Devices { get; } = [];
    public void Load(AppSettings s)
    {
        ApiKey=s.ApiKey; PollingIntervalSeconds=s.PollingIntervalSeconds; LowTempLimit=s.LowTempLimit; HighTempLimit=s.HighTempLimit; IsPolling=s.IsPolling;
        HighTempContCnt=s.HighTempContCnt; FanMode=Math.Clamp(s.FanMode,0,2); WindowWidth=s.WindowWidth; WindowHeight=s.WindowHeight;
        TempHysteresis=s.TempHysteresis; MinStateSeconds=s.MinStateSeconds; SensorLossMinutes=s.SensorLossMinutes; Devices.Clear();
        foreach (var d in s.Devices)
            Devices.Add(new ConfiguredDevice { Name=d.Name, Model=d.Model, Transport=d.Transport, DeviceId=d.DeviceId, Enabled=d.Enabled });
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
    [RelayCommand] private Task SaveAsync() => save();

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
