using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GoVeeSmartDashboard.Models;
using GoVeeSmartDashboard.Services;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Reflection;

namespace GoVeeSmartDashboard.ViewModels;

public partial class MainWindowViewModel : ObservableObject
{
    private readonly SettingsService _settings;
    private readonly LoggingService _loggingService;
    private readonly GoVeeApiClient _api;
    private readonly GoVeeBleService _ble;
    private CancellationTokenSource? _pollCts;

    private int _highTempChecks = 1;

    [ObservableProperty] public partial string FanStatement { get; set; } = "The fan's state is currently unknown because no data has been collected yet";
    // 0 = Auto, 1 = On, 2 = Off
    [ObservableProperty] public partial int FanModeIndex { get; set; }
    private bool IsOverride => FanModeIndex != 0;
    private bool OverrideOn => FanModeIndex == 1;
    private int _powerInFlight;
    private DateTime _lastPowerSuccess = DateTime.MinValue;
    private DispatcherTimer? _retryTimer;
    private string _fanReason = "the sensor data has not been collected yet";
    private bool? _fanDesired;
    [ObservableProperty] public partial bool IsBusy { get; set; } 
    [ObservableProperty] public partial string StatusMessage { get; set; } = "Info| Starting…";
    [ObservableProperty] public partial  DateTime LastPollTime { get; set; } = DateTime.Now;    
    [ObservableProperty] public partial string MessageToLog { get; set; }  = "Hello from the first tab!";
    [ObservableProperty] public partial string LogFilePath { get; set; }
    [ObservableProperty] public partial bool LogToFile { get; set; }
    [ObservableProperty] public partial string AssemblyVersion { get; set; } = Assembly.GetEntryAssembly()?.GetName().Version?.ToString() ?? "Unknown";

    public ObservableCollection<DeviceCardViewModel> Devices { get; } = [];
    public ObservableCollection<LogEntry> Entries => _loggingService.Entries;
    public SettingsViewModel Settings { get; }

    public MainWindowViewModel(SettingsService settings, GoVeeApiClient api, GoVeeBleService ble, LoggingService loggingService)
    {
        _settings=settings; _api=api; _ble = ble; _loggingService = loggingService;
        Settings=new SettingsViewModel(SaveSettingsAsync);
        LogFilePath = _loggingService.LogFilePath;
        LogToFile = _loggingService.LogToFile;
        _loggingService.FilePathChanged += (_, path) => Dispatcher.UIThread.Post(() => LogFilePath = path);
        _loggingService.LogMessage(LogCategory.Info,$"Application started at {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        _retryTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _retryTimer.Tick += (_, _) => RetryOverride();
        _retryTimer.Start();
        _ =InitializeAsync();
    }

    private async Task InitializeAsync()
    {
        LastPollTime = DateTime.Now;
        var s=await _settings.LoadAsync();
        Settings.Load(s);
        FanModeIndex = Settings.FanMode; // restore saved mode (also re-applies ON/OFF to the plug)
        _fanModeLoaded = true;
        _loggingService.LogMessage(LogCategory.Info, "Settings Loaded");
        await FindAndPollAsync();
        StartPolling();
    }

    partial void OnLogToFileChanged(bool value)
    {
        _loggingService.LogToFile = value;
        StatusMessage = value ? "File logging enabled" : "File logging disabled";
        _loggingService.LogMessage(LogCategory.Info, StatusMessage);
    }

    [RelayCommand]
    private void ClearLog()
    {
        _loggingService.ClearVisibleLog();
        StatusMessage = "Visible log cleared. Existing log files were not deleted.";
        _loggingService.LogMessage(LogCategory.Info, StatusMessage);
    }

    [RelayCommand]
    private void ApplyLogFilePath()
    {
        try
        {
            _loggingService.SetLogFilePath(LogFilePath);
            StatusMessage = $"Log file base path set to: {LogFilePath}";
            _loggingService.LogMessage(LogCategory.Info, StatusMessage);
        }
        catch (Exception ex)
        {
            StatusMessage = $"Invalid log path: {ex.Message}";
            _loggingService.LogMessage(LogCategory.Error, StatusMessage);
        }
    }

    [RelayCommand]
    private async Task FindAndPollAsync()
    {
        if (IsBusy)
        {
            StatusMessage=$"Busy {IsBusy}"; /* log status */
            _loggingService.LogMessage(LogCategory.Warning, StatusMessage);
            return;
        }
        if (!Settings.IsPolling)
        {
            StatusMessage=$"Polling {Settings.IsPolling}"; /* log status */
            _loggingService.LogMessage(LogCategory.Warning, StatusMessage);
            return;
        }
        IsBusy=true;
        try
        {
            await SaveSettingsAsync();
            var configs = Settings.Devices.Where(d => d.Enabled).ToList();
            var ble = configs.Where(d => d.Transport == DeviceTransport.Bluetooth).ToList();

            List<GoVeeRestDevice> restDevices = string.IsNullOrWhiteSpace(Settings.ApiKey)
                ? []
                : [.. (await _api.GetDevicesAsync(Settings.ApiKey, CancellationToken.None))];

            GoVeeBleService.BleReading[] readings = ble.Count == 0
                ? []
                : [.. (await _ble.ScanAsync(TimeSpan.FromSeconds(7), _loggingService, CancellationToken.None))];

            var unassignedBle = readings
                .OrderBy(r => r.BluetoothAddress, StringComparer.OrdinalIgnoreCase)
                .ToList();

            foreach (var c in configs)
            {
                DeviceSnapshot? snapshot = null;
                if (c.Transport == DeviceTransport.Rest)
                {
                    var match = restDevices.FirstOrDefault(d =>
                        d.Sku.Equals(c.Model, StringComparison.OrdinalIgnoreCase) &&
                        (string.IsNullOrWhiteSpace(c.DeviceId)
                            ? d.DeviceName.Equals(c.Name, StringComparison.OrdinalIgnoreCase)
                            : d.DeviceId.Equals(c.DeviceId, StringComparison.OrdinalIgnoreCase)));
                    if (match is not null)
                    {
                        if (string.IsNullOrWhiteSpace(c.DeviceId)) c.DeviceId = match.DeviceId;
                        snapshot = await _api.GetStateAsync(Settings.ApiKey, c, CancellationToken.None);
                    }
                }
                else
                {
                    var match = !string.IsNullOrWhiteSpace(c.DeviceId)
                        ? readings.FirstOrDefault(r =>
                            r.BluetoothAddress.Equals(c.DeviceId, StringComparison.OrdinalIgnoreCase))
                        : unassignedBle.FirstOrDefault(r =>
                            r.LocalName.Contains(c.Model, StringComparison.OrdinalIgnoreCase));

                    if (match is not null)
                    {
                        if (string.IsNullOrWhiteSpace(c.DeviceId))
                        {
                            c.DeviceId = match.BluetoothAddress;
                            unassignedBle.Remove(match);
                        }

                        snapshot = new DeviceSnapshot
                        {
                            Name = c.Name, Model = c.Model, DeviceId = match.BluetoothAddress, Online = true,
                            TemperatureC = match.TemperatureC, TemperatureF=match.TemperatureC * 1.8 + 32, Humidity = match.Humidity,
                            BatteryPercent = match.BatteryPercent,
                            Transport = "Bluetooth LE", Detail = match.LocalName, Timestamp = match.LastSeen
                        };
                    }
                }

                UpdateCard(c, snapshot);
            }

            await SaveSettingsAsync();
            UpdateFanStatement();
            LastPollTime = DateTime.Now;
            StatusMessage="Poll Completed";
            _loggingService.LogMessage(LogCategory.Info,StatusMessage);

        }
        catch (Exception ex)
        {
            StatusMessage=$"{ex.Message}";
            _loggingService.LogMessage(LogCategory.Error,StatusMessage);
        }
        finally { IsBusy=false; }
    }

    private void UpdateCard(ConfiguredDevice c, DeviceSnapshot? s)
    {
        var card=Devices.FirstOrDefault(x=>x.Name==c.Name);
        if(card is null)
        {
            card=new DeviceCardViewModel(c,
                c.Transport==DeviceTransport.Rest && c.Model.Equals("H5086",StringComparison.OrdinalIgnoreCase)
                    ? on=>SetPowerAsync(c,on) : null);
            Devices.Add(card);
        }
        card.Apply(s ?? new DeviceSnapshot
        {
            Name=c.Name, Model=c.Model, DeviceId=c.DeviceId, Online=false,
            Transport=c.TransportDisplay, Detail="Not discovered"
        });
    }

    // While ON/OFF is selected, resend the command every 2 seconds until the plug confirms.
    // After a successful send, allow 10 seconds for the Govee cloud to report the new state before retrying.
    private void RetryOverride()
    {
        if (!IsOverride || Volatile.Read(ref _powerInFlight) != 0) return;
        if (DateTime.Now - _lastPowerSuccess < TimeSpan.FromSeconds(10)) return;
        var plug = Devices.FirstOrDefault(u => string.Equals(u.Name, "PLUG 1", StringComparison.OrdinalIgnoreCase));
        if (plug is null || (plug is { Online: true, PowerOn: not null } && plug.PowerOn == OverrideOn)) return;
        (OverrideOn ? plug.TurnOnCommand : plug.TurnOffCommand).Execute(null);
    }

    private async Task SetPowerAsync(ConfiguredDevice c,bool on)
    {
        Interlocked.Increment(ref _powerInFlight);
        try
        {
            await _api.SetPowerAsync(Settings.ApiKey,c,on,CancellationToken.None);
            _lastPowerSuccess = DateTime.Now;
            Devices.FirstOrDefault(x=>x.Name==c.Name)?.SetPowerKnown(on);
            UpdateFanStatement();
            StatusMessage=$"{c.Name}: {(on ? "ON" : "OFF")}";
            _loggingService.LogMessage(LogCategory.Info,StatusMessage);
            await FindAndPollAsync();
        }
        catch(Exception ex)
        {
            StatusMessage=$"Error| Power command failed: {ex.Message}";
            _loggingService.LogMessage(LogCategory.Error,StatusMessage);
        }
        finally { Interlocked.Decrement(ref _powerInFlight); }
    }

    private void StartPolling()
    {
        _pollCts?.Cancel();
        _pollCts=new CancellationTokenSource();
        var ct=_pollCts.Token;
        _=Task.Run(async()=>{
            while(!ct.IsCancellationRequested)
            {
                try { await Task.Delay(TimeSpan.FromSeconds(Math.Clamp(Settings.PollingIntervalSeconds,2,300)),ct); }
                catch(OperationCanceledException ex)
                {
                    StatusMessage=$"OperationCanceledException: {ex.Message}";
                    _loggingService.LogMessage(LogCategory.Error,StatusMessage);
                    break;
                }
                await Dispatcher.UIThread.InvokeAsync(async()=>await FindAndPollAsync());
                Dispatcher.UIThread.Invoke(RunActionChecks);
            }
        },ct);
    }

    private Task SaveSettingsAsync() => _settings.SaveAsync(Settings.ToSettings());

    private bool _fanModeLoaded;

    partial void OnFanModeIndexChanged(int value)
    {
        ApplyOverride();
        if (!_fanModeLoaded) return;
        Settings.FanMode = value;
        _ = SaveFanModeAsync();
    }

    private async Task SaveFanModeAsync()
    {
        try { await SaveSettingsAsync(); }
        catch (Exception ex) { _loggingService.LogMessage(LogCategory.Error, $"Could not save fan mode: {ex.Message}"); }
    }

    private void ApplyOverride()
    {
        var plug = Devices.FirstOrDefault(u => string.Equals(u.Name, "PLUG 1", StringComparison.OrdinalIgnoreCase));
        if (!IsOverride)
        {
            _loggingService.LogMessage(LogCategory.Action, "Manual fan override off, automatic control resumes");
            SetFanReason("automatic control is resuming and has not made a decision yet", null);
            return;
        }

        _loggingService.LogMessage(LogCategory.Action, $"Manual fan override: {(OverrideOn ? "ON" : "OFF")}");
        SetFanReason($"you turned it {(OverrideOn ? "on" : "off")}", OverrideOn);
        if (plug is null)
        {
            _loggingService.LogMessage(LogCategory.Warning, "Manual override: PLUG 1 not found yet, will apply at the next check");
            return;
        }
        // Always send the command on a click: the cached plug state can be stale.
        (OverrideOn ? plug.TurnOnCommand : plug.TurnOffCommand).Execute(null);
    }

    private void SetFanReason(string reason, bool? desired)
    {
        _fanReason = reason;
        _fanDesired = desired;
        UpdateFanStatement();
    }

    // Builds the statement from the plug's real reported state plus the last decision made.
    private void UpdateFanStatement()
    {
        var plug = Devices.FirstOrDefault(u => string.Equals(u.Name, "PLUG 1", StringComparison.OrdinalIgnoreCase));
        if (IsOverride)
        {
            // Pending (and retried every check) until the plug reports the requested state, then confirmed.
            if (plug is not { Online: true, PowerOn: not null })
            {
                FanStatement = "The fan's state is currently unknown because the plug's state could not be read";
                return;
            }
            FanStatement = plug.PowerOn == OverrideOn
                ? $"You turned the fan {(OverrideOn ? "on" : "off")}"
                : $"The fan has been turned {(OverrideOn ? "on" : "off")}";
            return;
        }
        if (plug is not { Online: true, PowerOn: not null })
        {
            FanStatement = "The fan's state is currently unknown because the plug's state could not be read";
            return;
        }

        var actual = plug.PowerOn.Value;
        var state = actual ? "on" : "off";
        var text = $"The fan is on auto and is currently {state} because {_fanReason}";
        if (_fanDesired is { } want && want != actual)
            text += $" (switching {(want ? "on" : "off")})";
        FanStatement = text;
    }

    private void RunActionChecks()
    {
        try
        {
            var plug1 = Devices.FirstOrDefault(u => string.Equals(u.Name, "PLUG 1", StringComparison.OrdinalIgnoreCase));
            var inside = Devices.FirstOrDefault(u => string.Equals(u.Name, "INSIDE", StringComparison.OrdinalIgnoreCase));
            var lanai = Devices.FirstOrDefault(u => string.Equals(u.Name, "LANAI", StringComparison.OrdinalIgnoreCase));

        if (IsOverride)
        {
            _highTempChecks = 1; // streak broken
            // Manual override: skip automatic control, just keep the plug matching the switch.
            if (plug1 is not null && plug1.PowerOn != OverrideOn)
                (OverrideOn ? plug1.TurnOnCommand : plug1.TurnOffCommand).Execute(null);
            SetFanReason($"you turned it {(OverrideOn ? "on" : "off")}", OverrideOn);
            StatusMessage = $"Manual override: fan {(OverrideOn ? "ON" : "OFF")}";
            return;
        }

        if (plug1 == null || inside == null || lanai == null)
        {
            StatusMessage="Some sensors are missing ";
            _highTempChecks = 1; // streak broken
            SetFanReason("some sensors are missing, so the plug was left unchanged", null);
            _loggingService.LogMessage(LogCategory.Warning,StatusMessage);
            return; /* log any sensors that are null */
        }

        if (plug1 is { Online: false } && inside is { Online: false } && lanai is { Online: false })
        {
            StatusMessage="Some sensors not online ";
            _highTempChecks = 1; // streak broken
            SetFanReason("the sensors are not online, so the plug was left unchanged", null);
            _loggingService.LogMessage(LogCategory.Warning,StatusMessage);
            return; /* log any sensors that are not online */
        }

        if (inside.TemperatureF == null || lanai.TemperatureF == null)
        {
            _highTempChecks = 1; // streak broken
            var missing = new List<string>();
            if (inside.TemperatureF == null) missing.Add(inside.Name);
            if (lanai.TemperatureF == null) missing.Add(lanai.Name);
            var what = missing.Count == 1 ? $"{missing[0]} temperature is" : $"{string.Join(" and ", missing)} temperatures are";
            StatusMessage=$"{what} missing";
            SetFanReason($"the {what} missing, so the plug was left unchanged", null);
            _loggingService.LogMessage(LogCategory.Warning,StatusMessage);
            return; /* log temp data is missing from sensor */
        }

        if (inside.TemperatureF <= Settings.LowTempLimit) { 
            _highTempChecks = 1; // streak broken
            StatusMessage=$"{inside.Name}: {inside.TemperatureF} <= {Settings.LowTempLimit} = Off";
            SetFanReason($"the {inside.Name} temp of {inside.TemperatureF:F1}° is at or below {Settings.LowTempLimit}°", false);
            _loggingService.LogMessage(LogCategory.Action,StatusMessage);
            plug1.TurnOffCommand.Execute(null); /* log temp is below inside limit */ 
            return; }

        // Checks if the outside temp is lower than the inside temp to turn on the plug
        // This check to happens # of (HighTempContCnt) times to activate
        if (lanai.TemperatureF < Settings.HighTempLimit)
        {
            if (_highTempChecks >= Settings.HighTempContCnt)
            {
                StatusMessage=$"{lanai.Name}: {lanai.TemperatureF} count: {_highTempChecks}";
                SetFanReason($"the {lanai.Name} temp of {lanai.TemperatureF:F1}° has been below {Settings.HighTempLimit}° for {Settings.HighTempContCnt} checks", true);
                _highTempChecks = 1;
                plug1.TurnOnCommand.Execute(null); /* log temp is above lanai limit */
            }
            else
            {
                StatusMessage=$"{lanai.Name}: {lanai.TemperatureF} < {Settings.HighTempLimit} count: {_highTempChecks}";
                SetFanReason($"the {lanai.Name} temp of {lanai.TemperatureF:F1}° is below {Settings.HighTempLimit}° but has only held for {_highTempChecks}/{Settings.HighTempContCnt} checks, so the plug was left unchanged", null);
                _highTempChecks++;
            }

            _loggingService.LogMessage(LogCategory.Action,StatusMessage);
            return;
        }

        if (lanai.TemperatureF >= Settings.HighTempLimit)
        {
            _highTempChecks = 1; // streak broken
            StatusMessage=$"{lanai.Name}: {lanai.TemperatureF} >= {Settings.HighTempLimit}  = Off";
            SetFanReason($"the {lanai.Name} temp of {lanai.TemperatureF:F1}° is at or above {Settings.HighTempLimit}°", false);
            _loggingService.LogMessage(LogCategory.Action,StatusMessage);
            plug1.TurnOffCommand.Execute(null); /* log temp is above lanai limit */
            return;
        }
        
        StatusMessage="All checks passed no actions ";
        _loggingService.LogMessage(LogCategory.Action,StatusMessage);

        
        }
        catch (Exception ex)
        {
            StatusMessage=$"{ex.Message}";
            _loggingService.LogMessage(LogCategory.Error,StatusMessage);
        }
    }

    public void Dispose() { _pollCts?.Cancel(); _retryTimer?.Stop(); }
}

