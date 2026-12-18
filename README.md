# GoVee Smart Dashboard

Run a fan from the weather on your lanai. This Windows app reads two GoVee temperature sensors, one inside and one outside, and turns a GoVee smart plug on and off for you. When it is cooler outside than your limit, the fan runs. When it is not, it stops.

## Screenshots
**Main**: the fan's state and why, the AUTO / ON / OFF buttons, a gauge and a bar chart of today's readings for each sensor, and a countdown to the next check.

![Main tab](docs/images/main.png)

**Sensors**: every device with its latest readings.

![Sensors tab](docs/images/sensors.png)

**History**: when the fan switched and what caused it.

![History tab](docs/images/history.png)

**Settings**: your API key (hidden) and the rules the fan follows.

![Settings tab](docs/images/settings.png)

## What you need
- A Windows 10 or 11 PC with Bluetooth
- A GoVee **H5086** smart plug (the fan plugs into this)
- Two GoVee **H5110** temperature sensors, one named **Inside** and one named **Lanai**
- A GoVee **API key** (see below)
- The [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0)

## Get started
1. Download the latest zip from the [Releases page](../../releases) and unzip it anywhere.
2. Run `GoVeeSmartDashboard.exe`.
3. Open the **Settings** tab, paste your API key. Settings save automatically.
4. Press **Find / Refresh Devices** (top right). Your plug and sensors should appear within a minute.

**Getting an API key:** request one in the GoVee Home app (usually under Settings, About Us, Apply for API Key) or at [developer.govee.com](https://developer.govee.com). GoVee emails it to you.

Your devices should be named **Plug 1**, **Inside** and **Lanai**. The fan rules look for those names.

## Using it
The **Main** tab shows everything at a glance:

- **FAN ON / FAN OFF** in large letters, with a plain sentence saying why. If the app can't tell, it says **FAN UNKNOWN** with a warning sign.
- **AUTO / ON / OFF** buttons. AUTO lets the temperature rules decide. ON or OFF forces the fan and pauses the rules until you go back to AUTO. If the plug doesn't answer, the app keeps retrying.
- Two **gauges** for Inside and Lanai, coloured by temperature, each with a **bar chart** of today's readings.
- A **countdown ring** to the next automatic check, and the time the plug's state was last confirmed.

Other tabs:
- **Sensors**: every device and its latest reading.
- **History**: when the fan switched, what caused it (auto, you, or outside the app) and how long it ran today.
- **Settings**: your API key, the rules below, and the device list.
- **Log**: what the app has been doing.

Hover over almost anything for a tip.

## How AUTO decides
| Rule | Default | What it does |
|---|---|---|
| Turn on when Lanai is below | 75°F | The fan runs while it is cooler than this outside. |
| Gap between on and off | 2°F | The fan turns off once Lanai is this much above the on temperature. In between, it stays as it is, so it doesn't flip on and off. |
| Turn off when Inside is at or below | 60°F | Stops the house from getting too cold. |
| Checks in a row | 1 | The fan only switches after this many checks in a row agree. |
| Wait between switches | 180 s | After switching, it waits this long before switching again. |
| Safety shut-off | 10 min | If no sensor readings arrive for this long, the fan is turned off. |
| How often to check | 15 s | Time between automatic checks. |

Change any of these in **Settings**. **Restore Defaults** puts them back.

## Troubleshooting
- **FAN UNKNOWN:** the app can't read the plug. Check your API key, that the plug is powered and on Wi-Fi, and press Find / Refresh Devices.
- **No reading on a gauge:** check Bluetooth is on and the sensor is in range and has battery.
- **Inside and Lanai swapped:** both sensors look the same to the app. In **Settings, Devices**, put each sensor's Bluetooth address on the correct row.
- **The fan keeps going back after I use the plug's buttons:** that's AUTO working. Use the ON or OFF buttons on the Main tab instead.
- **Something else:** open the **Log** tab, it says what failed.

## Your data
Stored on your PC in `%LOCALAPPDATA%\GoveeSmartDashboard\`:
- `settings.json`: settings, fan mode and window size. **The API key is stored as plain text here**, so keep this folder private.
- `history.json`: fan on/off history
- `temps.json`: today's readings for the charts

Log files are in `Documents\GoVeeSmartDashboard\Logs`.

---

## For developers
Windows Avalonia MVVM app on .NET 10.

```powershell
dotnet restore
dotnet run
```

- **Plug:** the H5086 is polled and controlled through GoVee's cloud REST API: GET `/router/api/v1/user/devices`, POST `/router/api/v1/device/state` and POST `/router/api/v1/device/control`. The plug alone is re-checked every few seconds, without a Bluetooth scan.
- **Sensors:** the H5110 readings come locally over Bluetooth LE. The app uses the Windows `BluetoothLEAdvertisementWatcher` and decodes the H5110 advertisement. Both units advertise the same model, so their Bluetooth addresses are saved to tell Inside and Lanai apart.
- **Credentials:** for production, replace the plain-text API key storage with DPAPI or Windows Credential Manager.
- The BLE parsing is based on the maintained `Bluetooth-Devices/GoVee-ble` implementation.
