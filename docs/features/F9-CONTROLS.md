# F9 — Controls tab (quick settings + media)

## Tiles (3×2) — tap left part toggles, chevron opens a list inside the panel
| Tile | Toggle API | Chevron list |
|---|---|---|
| Wi-Fi | `Windows.Devices.Radios.Radio` (Kind=WiFi) `SetStateAsync` | `WiFiAdapter.FindAllAdaptersAsync` → `ScanAsync` → networks (signal, secured); connect to saved profile via `ConnectAsync`; "Wi-Fi settings" → `ms-settings:network-wifi` |
| Bluetooth | `Radio` (Kind=Bluetooth) | Paired devices via `DeviceInformation.FindAllAsync(BluetoothDevice.GetDeviceSelectorFromPairingState(true))`, show battery if available; tap → `ms-settings:bluetooth` (connecting audio devices programmatically is unreliable — open settings) |
| Sound output | — (tile shows current device) | List render endpoints (NAudio `MMDeviceEnumerator`); switching default device uses the **undocumented** `IPolicyConfig` COM interface — isolate in `Interop/PolicyConfig.cs`, catch failures and fall back to `ms-settings:sound` |
| Night light | **No public API.** Toggle by writing the CloudStore registry blob (`HKCU\Software\Microsoft\Windows\CurrentVersion\CloudStore\Store\DefaultAccount\Current\default$windows.data.bluelightreduction.bluelightreductionstate\...`) — undocumented; implement behind `INightLightService` with a fallback that opens `ms-settings:nightlight`. Ask the user before shipping the registry approach. | schedule info (read-only) |
| Dark mode | Same as F6 (AppsUseLightTheme/SystemUsesLightTheme + `WM_SETTINGCHANGE`) | — |
| Mobile hotspot | `NetworkOperatorTetheringManager.CreateFromConnectionProfile(...).StartTetheringAsync/StopTetheringAsync` (may need capability; fall back to `ms-settings:network-mobilehotspot`) | — |

Each tile reflects real state on activation and via events (`Radio.StateChanged`, audio endpoint notifications).
Never poll.

## Sliders
- Volume: NAudio `AudioEndpointVolume.MasterVolumeLevelScalar` (+ mute on icon click).
- Brightness: laptops → WMI `WmiMonitorBrightnessMethods` **only on drag** (one call per change, debounced 50 ms;
  read once on activation — no WMI polling). External monitors → DDC/CI `SetMonitorBrightness` (dxva2.dll). Hide slider if neither is supported.

## Media card
Uses `MediaService` from F3 (GSMTC): art, title, artist, source app, prev/play-pause/next, seek, "N more playing" → dropdown to switch session.

## Acceptance
- Toggling Wi-Fi/Bluetooth reflects within 1 s and survives panel reopen.
- Unsupported features are hidden or show a link to the Settings page — never a dead button.
