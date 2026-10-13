# F3 — Media tab

## Goal
Control whatever is playing — Spotify, YouTube/Netflix in Chrome/Edge/Firefox, VLC, Windows Media Player, etc.

## Key API
`Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager` (GSMTC).
Browsers expose their media through it automatically, so this covers browser + desktop apps.

| Need | Call |
|---|---|
| Sessions | `RequestAsync()` → `GetSessions()`, `GetCurrentSession()`; events `SessionsChanged`, `CurrentSessionChanged` |
| Info | `TryGetMediaPropertiesAsync()` → Title, Artist, AlbumTitle, Thumbnail (`IRandomAccessStreamReference`) |
| State | `GetPlaybackInfo()` → PlaybackStatus, Controls (IsNextEnabled…); event `PlaybackInfoChanged`, `MediaPropertiesChanged` |
| Timeline | `GetTimelineProperties()` → Position, EndTime, LastUpdatedTime; event `TimelinePropertiesChanged` |
| Control | `TryTogglePlayPauseAsync`, `TrySkipNextAsync`, `TrySkipPreviousAsync`, `TryChangePlaybackPositionAsync` |
| App name/icon | `SourceAppUserModelId` → resolve display name (e.g. "chrome.exe" → "Google Chrome"; "Spotify.exe"…) |

Master volume / mute: NAudio `MMDeviceEnumerator().GetDefaultAudioEndpoint(Render, Multimedia).AudioEndpointVolume`
(subscribe `OnVolumeNotification`). Per-app volume (nice-to-have): `AudioSessionManager.Sessions`.

## UI behaviors
- Session chips at top when >1 session (app icon + name); selected session drives the card.
- Seek bar: position is **extrapolated locally** (Position + (now − LastUpdatedTime)) with a 1 s
  `DispatcherQueueTimer` that runs **only while tab visible AND playing**.
- Thumbnail decoded at 120 px (and a 24 px copy for the pill). Blurred background = same bitmap
  scaled with a XAML `AcrylicBrush`/opacity layer — no extra decode.
- Disabled controls greyed when the app does not support them.
- Empty state: "Nothing playing".

## Pill integration
`MediaService` is a singleton that keeps the GSMTC subscription alive (events are cheap) and exposes
`NowPlaying` for the pill. No timers when hidden.

## Acceptance
- YouTube in Chrome, Spotify desktop, VLC: title/art/play-pause/next work.
- Session closes → UI updates within 1 s via events.
