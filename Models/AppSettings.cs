namespace GoVeeSmartDashboard.Models;

public sealed class AppSettings
{
    public string ApiKey { get; set; } = "";
    public int PollingIntervalSeconds { get; set; } = 15;
    public double LowTempLimit { get; set; } =  60.0;
    public double HighTempLimit { get; set; } = 75.0;
    public bool IsPolling { get; set; } = true;
    public int HighTempContCnt { get; set; } = 1;
    /// <summary>Fan mode: 0 = Auto, 1 = On, 2 = Off.</summary>
    public int FanMode { get; set; } = 0;
    /// <summary>Last window size, restored on start. 0 = use the default size.</summary>
    public double WindowWidth { get; set; }
    public double WindowHeight { get; set; }
    /// <summary>Degrees F of gap between the on and off thresholds, to stop the fan flapping.</summary>
    public double TempHysteresis { get; set; } = 2.0;
    /// <summary>Minimum seconds the fan stays on or off after an automatic change.</summary>
    public int MinStateSeconds { get; set; } = 180;
    /// <summary>Minutes without sensor data before the fan is turned off as a failsafe.</summary>
    public int SensorLossMinutes { get; set; } = 10;

    public List<ConfiguredDeviceData> Devices { get; set; } =
    [
        new() { Name = "Plug 1", Model = "H5086", Transport = DeviceTransport.Rest },
        new() { Name = "Inside", Model = "H5110", Transport = DeviceTransport.Bluetooth },
        new() { Name = "Lanai", Model = "H5110", Transport = DeviceTransport.Bluetooth }
    ];
}
public sealed class ConfiguredDeviceData
{
    public string Name { get; set; } = "";
    public string Model { get; set; } = "";
    public DeviceTransport Transport { get; set; }
    public string DeviceId { get; set; } = "";
    public bool Enabled { get; set; } = true;
}
