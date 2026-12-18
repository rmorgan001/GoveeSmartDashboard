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

    private bool? _checkTarget;
    private int _checkCount;
    private void ResetStreak() { _checkTarget = null; _checkCount = 0; }

    [ObservableProperty] public partial string FanStatement { get; set; } = "The fan's state is currently unknown because the app hasn't received its first readings yet";
    // 0 = Auto, 1 = On, 2 = Off
    [ObservableProperty] public partial int FanModeIndex { get; set; }
    private bool IsOverride => FanModeIndex != 0;
    private bool OverrideOn => FanModeIndex == 1;
    [ObservableProperty] public partial string FanHeadline { get; set; } = "FAN UNKNOWN";
    [ObservableProperty] public partial string FanHeadlineColor { get; set; } = "#C77700";
    [ObservableProperty] public partial string ModeBannerText { get; set; } = "AUTO: the temperature rules are in control";
    [ObservableProperty] public partial string ModeBannerBg { get; set; } = "#2F4F4F";
    [ObservableProperty] public partial string ModeBannerFg { get; set; } = "Gold";
    [ObservableProperty] public partial string InsideChartPath { get; set; } = "M0,0";
    [ObservableProperty] public partial string InsideChartLabel { get; set; } = "Today: no data yet";
    [ObservableProperty] public partial string LanaiChartPath { get; set; } = "M0,0";
    [ObservableProperty] public partial string LanaiChartLabel { get; set; } = "Today: no data yet";
    [ObservableProperty] public partial string ChartNowPath { get; set; } = "M0,0";
    [ObservableProperty] public partial string HistorySummary { get; set; } = "";
    public ObservableCollection<FanHistoryItem> HistoryItems { get; } = [];
    [ObservableProperty] public partial string InsideBand { get; set; } = "No reading";
    [ObservableProperty] public partial string LanaiBand { get; set; } = "No reading";
    [ObservableProperty] public partial double InsideSweep { get; set; }
    [ObservableProperty] public partial double InsideNeedle { get; set; } = -135;
    [ObservableProperty] public partial string InsideColor { get; set; } = "#8A9099";
    [ObservableProperty] public partial string InsideValue { get; set; } = "--";
    [ObservableProperty] public partial string InsideCaption { get; set; } = "";
    [ObservableProperty] public partial double LanaiSweep { get; set; }
    [ObservableProperty] public partial double LanaiNeedle { get; set; } = -135;
    [ObservableProperty] public partial string LanaiColor { get; set; } = "#8A9099";
    [ObservableProperty] public partial string LanaiValue { get; set; } = "--";
    [ObservableProperty] public partial string LanaiCaption { get; set; } = "";
    [ObservableProperty] public partial string FanProgress { get; set; } = "";
    [ObservableProperty] public partial double CountdownSweep { get; set; }
    [ObservableProperty] public partial string CountdownText { get; set; } = "";
    [ObservableProperty] public partial string CountdownCaption { get; set; } = "until next check";
    [ObservableProperty] public partial string FanConfirmed { get; set; } = "";
    [ObservableProperty] public partial string FanLastCommand { get; set; } = "";
    [ObservableProperty] public partial string FanLastError { get; set; } = "";
    public bool IsAutoMode => FanModeIndex == 0;
    private string _fanProgress = "";
    private int _powerInFlight;
    private DateTime _lastPowerSuccess = DateTime.MinValue;
    private DateTime _lastStateChange = DateTime.MinValue;   // last time the plug actually switched
    private DateTime _lastGoodData = DateTime.Now;           // last time both temperatures were available
    private DispatcherTimer? _retryTimer;
    private readonly FanHistoryService _history = new();
    private readonly TempHistoryService _temps = new();
    private int _tempSaveTicks;
    private bool? _lastRecordedOn;
    private DispatcherTimer? _plugTimer;
    private DispatcherTimer? _countdownTimer;
    private long _cycleStartTicks = DateTime.Now.Ticks;      // when the current wait for the next check began
    private int _cycleSeconds = 10;                          // how long that wait is
    private volatile bool _checkingNow;                      // true while a poll and check is running
    private int _plugReadInFlight;
    private DateTime _lastPlugRead = DateTime.MinValue;      // last time we asked the cloud for the plug's state
    private DateTime _lastPlugConfirm = DateTime.MinValue;   // last time the cloud answered with the plug's state
    private bool _plugStale;
    private bool? _pendingTarget;                            // command sent, waiting for the plug to report it
    private DateTime _pendingSince = DateTime.MinValue;
    private string _lastPlugReadError = "";
    private string _fanReason = "the app hasn't received its first readings yet";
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
        Settings=new SettingsViewModel(SaveSettingsAsync, ReapplyRules);
        LogFilePath = _loggingService.LogFilePath;
        LogToFile = _loggingService.LogToFile;
        _loggingService.FilePathChanged += (_, path) => Dispatcher.UIThread.Post(() => LogFilePath = path);
        _loggingService.LogMessage(LogCategory.Info,$"Application started at {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        _retryTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _retryTimer.Tick += (_, _) => RetryOverride();
        _retryTimer.Start();
        _plugTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        _plugTimer.Tick += (_, _) => _ = PlugTickAsync();
        _plugTimer.Start();
        _countdownTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        _countdownTimer.Tick += (_, _) => UpdateCountdown();
        _countdownTimer.Start();
        RefreshHistory();
        RefreshCharts();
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
                NotePlugRead(c, snapshot);
                if (snapshot?.TemperatureC is { } celsius) _temps.Add(c.Name, DateTime.Now, celsius * 1.8 + 32);
            }

            await SaveSettingsAsync();
            RefreshCharts();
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

    private static bool IsPlugConfig(ConfiguredDevice c) =>
        c.Transport == DeviceTransport.Rest && c.Model.Equals("H5086", StringComparison.OrdinalIgnoreCase);

    // Records that the cloud told us the plug's state, and clears the pending command if it matches.
    private void NotePlugRead(ConfiguredDevice c, DeviceSnapshot? snapshot)
    {
        if (!IsPlugConfig(c) || snapshot is null) return;
        _lastPlugRead = _lastPlugConfirm = DateTime.Now;
        _lastPlugReadError = "";
        if (snapshot.PowerOn is { } now && _lastRecordedOn != now)
        {
            // Work out who changed it: us (auto or the user's override) or something outside the app.
            var source = _lastRecordedOn is null ? "App started"
                : _pendingTarget == now ? (IsOverride ? "You" : "Auto")
                : "Outside the app";
            _history.Add(new FanEvent(DateTime.Now, now, source));
            _lastRecordedOn = now;
            RefreshHistory();
        }
        if (_pendingTarget is { } p && snapshot.PowerOn == p) _pendingTarget = null;
    }

    private const double ChartW = 160, ChartH = 64, ChartPad = 4;

    // Draws today's readings (midnight to midnight) as bars, plus a thin marker for "now".
    private void RefreshCharts()
    {
        var insideName = Devices.FirstOrDefault(u => string.Equals(u.Name, "INSIDE", StringComparison.OrdinalIgnoreCase))?.Name ?? "Inside";
        var lanaiName = Devices.FirstOrDefault(u => string.Equals(u.Name, "LANAI", StringComparison.OrdinalIgnoreCase))?.Name ?? "Lanai";
        (InsideChartPath, InsideChartLabel) = BuildChart(_temps.Today(insideName));
        (LanaiChartPath, LanaiChartLabel) = BuildChart(_temps.Today(lanaiName));
        var nowX = DateTime.Now.TimeOfDay.TotalSeconds / 86400 * ChartW;
        ChartNowPath = string.Create(CultureInfo.InvariantCulture, $"M{nowX:0.#},0 L{nowX:0.#},{ChartH:0.#}");
    }

    private static (string Path, string Label) BuildChart(IReadOnlyList<TempSample> samples)
    {
        if (samples.Count < 2) return ("M0,0", samples.Count == 0 ? "Today: no data yet" : "Today: collecting…");

        // Average the readings into half-hour slots across the day: one bar per slot.
        const int slots = 48;
        var sums = new double[slots];
        var counts = new int[slots];
        foreach (var s in samples)
        {
            var slot = Math.Clamp((int)(s.Time.TimeOfDay.TotalSeconds / 86400 * slots), 0, slots - 1);
            sums[slot] += s.TempF;
            counts[slot]++;
        }
        var points = Enumerable.Range(0, slots).Where(i => counts[i] > 0).Select(i => (Slot: i, Temp: sums[i] / counts[i])).ToList();

        var min = samples.Min(s => s.TempF);
        var max = samples.Max(s => s.TempF);
        var range = Math.Max(max - min, 10);          // never zoom in so far that noise looks dramatic
        var lo = (max + min) / 2 - range / 2;

        // Each slot is a vertical bar from the bottom of the chart up to its average temperature.
        var sb = new System.Text.StringBuilder();
        var bottom = ChartH - ChartPad;
        foreach (var (slot, temp) in points)
        {
            var x = (slot + 0.5) / slots * ChartW;
            var y = Math.Min(bottom - 1, bottom - (temp - lo) / range * (ChartH - 2 * ChartPad));
            sb.Append('M').Append(x.ToString("0.##", CultureInfo.InvariantCulture)).Append(',').Append(bottom.ToString("0.#", CultureInfo.InvariantCulture))
              .Append(" L").Append(x.ToString("0.##", CultureInfo.InvariantCulture)).Append(',').Append(y.ToString("0.#", CultureInfo.InvariantCulture)).Append(' ');
        }
        return (sb.ToString().Trim(), $"Today: {min:0}°–{max:0}°F");
    }

    private void RefreshHistory()
    {
        var today = DateTime.Today;
        HistoryItems.Clear();
        foreach (var e in _history.Snapshot().Reverse().Take(40))
        {
            var when = e.Time.Date == today ? e.Time.ToString("HH:mm:ss") : e.Time.ToString("MMM d HH:mm");
            var state = e.On ? "ON" : "OFF";
            var text = e.Source switch
            {
                "App started" => $"App started: the fan was {state}",
                "App stopped" => "App closed",
                _ => $"Fan turned {state} ({e.Source})"
            };
            HistoryItems.Add(new FanHistoryItem(when, text, e.Source == "App stopped" ? "#5A6470" : e.On ? "#2E7D32" : "#3A3A3A"));
        }
        UpdateHistorySummary();
    }

    private void UpdateHistorySummary()
    {
        var (onTime, switches) = _history.Today(DateTime.Now);
        HistorySummary = $"Today: fan on for {FanHistoryService.FormatDuration(onTime)}, switched {switches} {(switches == 1 ? "time" : "times")} (while the app was running)";
    }

    // Fast plug-only check (no Bluetooth scan): 3s while a command is unconfirmed, otherwise every 5s.
    private async Task PlugTickAsync()
    {
        UpdateFanStatement(); // keeps ages and warnings current even when nothing else changes
        if (++_tempSaveTicks >= 40) { _tempSaveTicks = 0; _temps.SaveIfDirty(); } // about every 2 minutes
        if (!Settings.IsPolling || string.IsNullOrWhiteSpace(Settings.ApiKey)) return;
        var wait = TimeSpan.FromSeconds(_pendingTarget is null ? 5 : 3);
        if (DateTime.Now - _lastPlugRead < wait) return;
        if (Interlocked.Exchange(ref _plugReadInFlight, 1) == 1) return;
        try
        {
            var c = Settings.Devices.FirstOrDefault(d => d.Enabled && IsPlugConfig(d) && !string.IsNullOrWhiteSpace(d.DeviceId));
            if (c is null) return;
            _lastPlugRead = DateTime.Now;
            var snapshot = await _api.GetStateAsync(Settings.ApiKey, c, CancellationToken.None);
            UpdateCard(c, snapshot);
            NotePlugRead(c, snapshot);
            UpdateFanStatement();
        }
        catch (Exception ex)
        {
            if (ex.Message != _lastPlugReadError) // log a repeating failure once, not every few seconds
            {
                _lastPlugReadError = ex.Message;
                _loggingService.LogMessage(LogCategory.Warning, $"Couldn't read the plug's state: {ex.Message}");
            }
        }
        finally { Interlocked.Exchange(ref _plugReadInFlight, 0); }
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
            FanLastCommand = $"Last command sent to the plug: turn {(on ? "ON" : "OFF")} at {DateTime.Now:HH:mm:ss}";
            FanLastError = "";
            if (Devices.FirstOrDefault(x=>x.Name==c.Name)?.PowerOn != on) _lastStateChange = DateTime.Now;
            // Don't assume the plug switched: wait for the cloud to report it (checked every few seconds).
            _pendingTarget = on;
            _pendingSince = DateTime.Now;
            UpdateFanStatement();
            StatusMessage=$"{c.Name}: {(on ? "ON" : "OFF")}";
            _loggingService.LogMessage(LogCategory.Info,StatusMessage);
        }
        catch(Exception ex)
        {
            StatusMessage=$"Couldn't reach the plug: {ex.Message}";
            FanLastError = $"⚠ The last command to the plug failed at {DateTime.Now:HH:mm:ss} ({ex.Message}). The app will keep trying.";
            UpdateFanStatement();
            _loggingService.LogMessage(LogCategory.Error,StatusMessage);
        }
        finally { Interlocked.Decrement(ref _powerInFlight); }
    }

    // Drives the countdown ring: how far we are through the wait until the next automatic check.
    private void UpdateCountdown()
    {
        if (!Settings.IsPolling)
        {
            CountdownSweep = 0; CountdownText = "paused"; CountdownCaption = "polling is turned off";
            return;
        }
        if (_checkingNow)
        {
            CountdownSweep = 359.9; CountdownText = "…"; CountdownCaption = "checking now";
            return;
        }
        var length = Math.Max(1, Volatile.Read(ref _cycleSeconds));
        var elapsed = (DateTime.Now - new DateTime(Interlocked.Read(ref _cycleStartTicks))).TotalSeconds;
        var fraction = Math.Clamp(elapsed / length, 0, 1);
        CountdownSweep = Math.Min(fraction * 360, 359.9);
        CountdownText = $"{Math.Ceiling(Math.Max(0, length - elapsed)):0}s";
        CountdownCaption = "until next check";
    }

    private void StartPolling()
    {
        _pollCts?.Cancel();
        _pollCts=new CancellationTokenSource();
        var ct=_pollCts.Token;
        _=Task.Run(async()=>{
            while(!ct.IsCancellationRequested)
            {
                var wait = Math.Clamp(Settings.PollingIntervalSeconds,2,300);
                _checkingNow = false;
                Volatile.Write(ref _cycleSeconds, wait);
                Interlocked.Exchange(ref _cycleStartTicks, DateTime.Now.Ticks);
                try { await Task.Delay(TimeSpan.FromSeconds(wait),ct); }
                catch(OperationCanceledException ex)
                {
                    StatusMessage=$"OperationCanceledException: {ex.Message}";
                    _loggingService.LogMessage(LogCategory.Error,StatusMessage);
                    break;
                }
                _checkingNow = true;
                await Dispatcher.UIThread.InvokeAsync(async()=>await FindAndPollAsync());
                Dispatcher.UIThread.Invoke(RunActionChecks);
            }
        },ct);
    }

    private Task SaveSettingsAsync() => _settings.SaveAsync(Settings.ToSettings());

    partial void OnFanStatementChanged(string value) => _loggingService.LogMessage(LogCategory.Action, $"Fan: {value}");

    private bool _fanModeLoaded;

    partial void OnFanModeIndexChanged(int value)
    {
        OnPropertyChanged(nameof(IsAutoMode));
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
            _fanProgress = "";
        _loggingService.LogMessage(LogCategory.Action, "Manual fan override off, automatic control resumes");
            SetFanReason("automatic control just resumed and is waiting for the next check", null);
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
        var inside = Devices.FirstOrDefault(u => string.Equals(u.Name, "INSIDE", StringComparison.OrdinalIgnoreCase));
        var lanai = Devices.FirstOrDefault(u => string.Equals(u.Name, "LANAI", StringComparison.OrdinalIgnoreCase));

        // The state is only trusted while the cloud keeps answering.
        var now = DateTime.Now;
        var staleAfter = TimeSpan.FromSeconds(Math.Max(30, Settings.PollingIntervalSeconds * 2));
        _plugStale = _lastPlugConfirm != DateTime.MinValue && now - _lastPlugConfirm > staleAfter;
        var known = plug is { Online: true, PowerOn: not null } && !_plugStale;
        var actual = known && plug!.PowerOn == true;
        var unconfirmedFor = _pendingTarget is not null ? now - _pendingSince : TimeSpan.Zero;
        var unconfirmed = unconfirmedFor > TimeSpan.FromSeconds(30);

        FanConfirmed = _lastPlugConfirm == DateTime.MinValue ? ""
            : _plugStale ? $"⚠ Plug last confirmed at {_lastPlugConfirm:HH:mm:ss} ({(now - _lastPlugConfirm).TotalSeconds:0}s ago): this state may be out of date"
            : $"✓ Plug state confirmed at {_lastPlugConfirm:HH:mm:ss}";
        UpdateHistorySummary();

        // Headline: the plug's real state, colour coded.
        FanHeadline = (!known ? "⚠ FAN UNKNOWN" : actual ? "FAN ON" : "FAN OFF") + (known && unconfirmed ? " ⚠" : "");
        FanHeadlineColor = !known || unconfirmed ? "#C77700" : actual ? "#2E7D32" : "#5A6470";

        // Mode banner.
        if (IsOverride)
        {
            ModeBannerText = $"MANUAL OVERRIDE: fan forced {(OverrideOn ? "ON" : "OFF")}, automatic control is paused";
            ModeBannerBg = "#C77700"; ModeBannerFg = "White";
        }
        else
        {
            ModeBannerText = "AUTO: the temperature rules are in control";
            ModeBannerBg = "#2F4F4F"; ModeBannerFg = "Gold";
        }

        // Readings next to the thresholds that drive the decision.
        var gap = Math.Max(0, Settings.TempHysteresis);
        (InsideSweep, InsideColor, InsideValue, InsideBand) = Gauge(inside?.TemperatureF);
        InsideNeedle = -135 + InsideSweep;
        InsideCaption = $"{inside?.Name ?? "Inside"}: fan stays off at {Settings.LowTempLimit:0.##}°F or lower";
        (LanaiSweep, LanaiColor, LanaiValue, LanaiBand) = Gauge(lanai?.TemperatureF);
        LanaiNeedle = -135 + LanaiSweep;
        LanaiCaption = $"{lanai?.Name ?? "Lanai"}: fan on below {Settings.HighTempLimit:0.##}°F, off at {Settings.HighTempLimit + gap:0.##}°F or higher";

        // Progress: what is happening right now.
        var want = IsOverride ? OverrideOn : _fanDesired;
        if (unconfirmed) FanProgress = $"⚠ The plug hasn't confirmed turning the fan {(_pendingTarget == true ? "on" : "off")} after {unconfirmedFor.TotalSeconds:0} seconds. It may be offline; the app will keep checking.";
        else if (IsOverride && !known) FanProgress = "⚠ Waiting for the plug to respond, retrying every 2 seconds";
        else if (known && want is { } w && w != actual) FanProgress = $"Turning the fan {(w ? "on" : "off")}: waiting for the plug to confirm (retrying every 2 seconds if needed)";
        else FanProgress = _fanProgress;

        FanStatement = BuildFanStatement(known ? plug : null);
    }

    private string BuildFanStatement(DeviceCardViewModel? plug)
    {
        if (IsOverride)
        {
            // Pending (and retried every check) until the plug reports the requested state, then confirmed.
            if (plug is not { Online: true, PowerOn: not null })
                return "The fan's state is currently unknown because the app can't read the plug right now";
            return plug.PowerOn == OverrideOn
                ? $"You turned the fan {(OverrideOn ? "on" : "off")}"
                : $"The fan has been turned {(OverrideOn ? "on" : "off")}";
        }
        if (plug is not { Online: true, PowerOn: not null })
            return "The fan's state is currently unknown because the app can't read the plug right now";

        var actual = plug.PowerOn.Value;
        var state = actual ? "on" : "off";
        var text = $"The fan is on auto and is currently {state} because {_fanReason}";
        if (_fanDesired is { } want && want != actual)
            text += $" (switching {(want ? "on" : "off")})";
        return text;
    }

    // Gauge for a temperature: how far round the dial (270 degrees spans 30-110°F), a colour for how warm it is, and the text.
    private static (double Sweep, string Color, string Text, string Band) Gauge(double? f)
    {
        if (f is not { } t) return (0, "#8A9099", "--", "No reading");
        var sweep = Math.Clamp((t - 30) / 80, 0, 1) * 269.9;
        var color = t switch
        {
            < 50 => "#2F6FDE",   // cold: blue
            < 62 => "#1E9BB5",   // cool: teal
            < 72 => "#2E9E55",   // comfortable: green
            < 80 => "#E0A100",   // warm: amber
            < 88 => "#E8730C",   // hot: orange
            _ => "#C62828"       // very hot: red
        };
        var band = t switch { < 50 => "Cold", < 62 => "Cool", < 72 => "Comfortable", < 80 => "Warm", < 88 => "Hot", _ => "Very hot" };
        return (sweep, color, $"{t:F1}°F", band);
    }

    // Failsafe: if sensor data has been unavailable too long, turn the fan off rather than leave it running blind.
    private bool TryFailsafe(DeviceCardViewModel? plug, string cause)
    {
        var minutes = Math.Max(1, Settings.SensorLossMinutes);
        if (DateTime.Now - _lastGoodData < TimeSpan.FromMinutes(minutes)) return false;
        _fanProgress = "Safety shut-off: the sensors have not reported in time";
        SetFanReason($"{cause} for over {minutes} minutes, so the fan is being turned off to be safe", false);
        StatusMessage = $"No sensor data for over {minutes} minutes: turning the fan off";
        _loggingService.LogMessage(LogCategory.Warning, StatusMessage);
        if (plug is not null && plug.PowerOn != false && DateTime.Now - _lastPowerSuccess >= TimeSpan.FromSeconds(10))
            plug.TurnOffCommand.Execute(null);
        return true;
    }

    // The temperature rules were edited: start the consecutive-check count afresh and re-decide with the new values now.
    private void ReapplyRules()
    {
        ResetStreak();
        RunActionChecks();
    }

    private void RunActionChecks()
    {
        try
        {
            _fanProgress = "";
            var plug1 = Devices.FirstOrDefault(u => string.Equals(u.Name, "PLUG 1", StringComparison.OrdinalIgnoreCase));
            var inside = Devices.FirstOrDefault(u => string.Equals(u.Name, "INSIDE", StringComparison.OrdinalIgnoreCase));
            var lanai = Devices.FirstOrDefault(u => string.Equals(u.Name, "LANAI", StringComparison.OrdinalIgnoreCase));

        if (IsOverride)
        {
            ResetStreak();
            // Manual override: skip automatic control, just keep the plug matching the switch.
            if (plug1 is not null && plug1.PowerOn != OverrideOn)
                (OverrideOn ? plug1.TurnOnCommand : plug1.TurnOffCommand).Execute(null);
            SetFanReason($"you turned it {(OverrideOn ? "on" : "off")}", OverrideOn);
            StatusMessage = $"Manual override: fan {(OverrideOn ? "ON" : "OFF")}";
            return;
        }

        if (plug1 == null || inside == null || lanai == null)
        {
            StatusMessage="Some sensors can't be found right now";
            ResetStreak();
            if (TryFailsafe(plug1, "some sensors have not been found")) return;
            SetFanReason("some sensors can't be found right now, so the fan is staying as it is", null);
            _loggingService.LogMessage(LogCategory.Warning,StatusMessage);
            return; /* log any sensors that are null */
        }

        if (plug1 is { Online: false } && inside is { Online: false } && lanai is { Online: false })
        {
            StatusMessage="The sensors are offline";
            ResetStreak();
            if (TryFailsafe(plug1, "the sensors have been offline")) return;
            SetFanReason("the sensors are offline, so the fan is staying as it is", null);
            _loggingService.LogMessage(LogCategory.Warning,StatusMessage);
            return; /* log any sensors that are not online */
        }

        if (inside.TemperatureF == null || lanai.TemperatureF == null)
        {
            ResetStreak();
            var missing = new List<string>();
            if (inside.TemperatureF == null) missing.Add(inside.Name);
            if (lanai.TemperatureF == null) missing.Add(lanai.Name);
            var names = string.Join(" or ", missing);
            StatusMessage=$"No temperature reading from {names}";
            if (TryFailsafe(plug1, $"there has been no temperature reading from {names}")) return;
            SetFanReason($"there is no temperature reading from {names}, so the fan is staying as it is", null);
            _loggingService.LogMessage(LogCategory.Warning,StatusMessage);
            return; /* log temp data is missing from sensor */
        }

        _lastGoodData = DateTime.Now;

        // Decide what the fan should be doing. There is a gap (TempHysteresis) between the on and off
        // thresholds so the fan doesn't flap; inside the gap the current state is simply kept.
        // Then require HighTempContCnt consecutive checks agreeing on the same target before switching.
        var gap = Math.Max(0, Settings.TempHysteresis);
        var offAbove = Settings.HighTempLimit + gap;
        var onAbove = Settings.LowTempLimit + gap;
        bool target;
        string now, held;
        string? hold = null;
        if (inside.TemperatureF <= Settings.LowTempLimit)
        {
            target = false;
            now = $"{inside.Name} is {inside.TemperatureF:F1}°F, at or below your {Settings.LowTempLimit:0.##}°F minimum";
            held = $"{inside.Name} has been at or below your {Settings.LowTempLimit:0.##}°F minimum (now {inside.TemperatureF:F1}°F)";
        }
        else if (lanai.TemperatureF >= offAbove)
        {
            target = false;
            now = $"{lanai.Name} is {lanai.TemperatureF:F1}°F, at or above {offAbove:0.##}°F";
            held = $"{lanai.Name} has been at or above {offAbove:0.##}°F (now {lanai.TemperatureF:F1}°F)";
        }
        else if (lanai.TemperatureF < Settings.HighTempLimit)
        {
            target = true;
            now = $"{lanai.Name} is {lanai.TemperatureF:F1}°F, below {Settings.HighTempLimit:0.##}°F";
            held = $"{lanai.Name} has been below {Settings.HighTempLimit:0.##}°F (now {lanai.TemperatureF:F1}°F)";
            if (inside.TemperatureF <= onAbove && plug1.PowerOn != true)
                hold = $"{inside.Name} is {inside.TemperatureF:F1}°F and needs to be above {onAbove:0.##}°F before the fan can turn back on";
        }
        else
        {
            target = false;
            now = held = "";
            hold = $"{lanai.Name} is {lanai.TemperatureF:F1}°F, between {Settings.HighTempLimit:0.##}°F and {offAbove:0.##}°F";
        }

        if (hold is not null)
        {
            ResetStreak();
            StatusMessage = "The fan is staying as it is";
            _fanProgress = "The fan keeps its current state while the temperature is between the on and off points";
            SetFanReason($"{hold}, so the fan is staying as it is", null);
            _loggingService.LogMessage(LogCategory.Action, StatusMessage);
            return;
        }

        if (_checkTarget != target) { _checkTarget = target; _checkCount = 0; }
        var need = Math.Max(1, Settings.HighTempContCnt);
        _checkCount = Math.Min(_checkCount + 1, need);

        if (_checkCount < need)
        {
            StatusMessage = $"Waiting to turn the fan {(target ? "ON" : "OFF")}: check {_checkCount} of {need}";
            _fanProgress = $"Check {_checkCount} of {need} before the fan turns {(target ? "on" : "off")}";
            SetFanReason($"{now}, but the fan waits for {need} checks in a row ({_checkCount} so far)", null);
            _loggingService.LogMessage(LogCategory.Action, StatusMessage);
            return;
        }

        StatusMessage = $"Fan {(target ? "ON" : "OFF")}: confirmed after {need} checks";
        _loggingService.LogMessage(LogCategory.Action, StatusMessage);

        if (plug1.PowerOn == target)
        {
            SetFanReason($"{held} for {need} checks in a row", target);
            return;
        }

        // The plug needs to change. Respect the minimum on/off time after the last switch.
        var minTime = TimeSpan.FromSeconds(Math.Max(0, Settings.MinStateSeconds));
        var left = minTime - (DateTime.Now - _lastStateChange);
        if (plug1.PowerOn is not null && left > TimeSpan.Zero)
        {
            _fanProgress = $"The fan switched recently: waiting {Math.Ceiling(left.TotalSeconds):0} more seconds before it can turn {(target ? "on" : "off")}";
            SetFanReason($"{held} for {need} checks in a row, but the fan switched recently and will wait {Math.Ceiling(left.TotalSeconds):0} more seconds before changing", null);
            return;
        }

        SetFanReason($"{held} for {need} checks in a row", target);
        // Allow the cloud time to report a command that just succeeded before sending again.
        if (DateTime.Now - _lastPowerSuccess >= TimeSpan.FromSeconds(10))
            (target ? plug1.TurnOnCommand : plug1.TurnOffCommand).Execute(null);
        }
        catch (Exception ex)
        {
            StatusMessage=$"{ex.Message}";
            _loggingService.LogMessage(LogCategory.Error,StatusMessage);
        }
    }

    // Remembers the window size so the app opens the same size next time.
    public void SaveWindowSize(double width, double height)
    {
        Settings.WindowWidth = width;
        Settings.WindowHeight = height;
        try { Task.Run(SaveSettingsAsync).GetAwaiter().GetResult(); }
        catch (Exception ex) { _loggingService.LogMessage(LogCategory.Error, $"Could not save window size: {ex.Message}"); }
    }

    public void Dispose()
    {
        if (_lastRecordedOn is { } on) _history.Add(new FanEvent(DateTime.Now, on, "App stopped"));
        _temps.SaveIfDirty();
        _pollCts?.Cancel(); _retryTimer?.Stop(); _plugTimer?.Stop(); _countdownTimer?.Stop();
    }
}

