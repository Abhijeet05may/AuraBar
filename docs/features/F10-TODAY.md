# F10 — Today tab (clock, weather, week, focus timer, to-do)

## Clock
Stacked `HH` · three amber dots · `mm`, caption "PM · Tue 13 Oct". Updates with a timer aligned to the next
minute boundary (one tick per minute, only while the tab is visible). 12/24 h follows Windows setting.

## Weather
- Open-Meteo (no API key): `https://api.open-meteo.com/v1/forecast?latitude=..&longitude=..&current=temperature_2m,weather_code,is_day`.
- Location: user sets city in Settings (geocode once with `https://geocoding-api.open-meteo.com/v1/search?name=...`);
  optional `Geolocator` if the user allows. Cache result 30 min; fetch only when tab opens and cache is stale.
- Map `weather_code` → Fluent glyph + text ("Clear", "Rain"…). Unit °C/°F setting.
> Agent: verify the Open-Meteo parameters against its docs before coding.

## Week strip + next event
- v1: local events stored in `%LOCALAPPDATA%\AuraBar\events.json` (title, start, end, color) with a small add dialog.
- Optional later: import an `.ics` URL (Google/Outlook "secret iCal address") refreshed every 30 min while the app runs (cheap HTTP GET).
- Days with events show a pink dot. Next event row: color bar, time, title, relative "in 14 h".

## Focus timer
- Presets 5m / 15m / 25m / 45m / 1h + custom (h/min fields on click of the ring).
- Ring shows progress; Pause/Resume, Reset. Runs even when panel is closed — **one** `DispatcherQueueTimer` at 1 s
  only while running; the notch shows the countdown (see design-v3 notch "Focus timer").
- On finish: toast notification (`AppNotificationManager`) + soft sound + notch pulse.

## To-do
- Stored in `%LOCALAPPDATA%\AuraBar\todos.json`. Add (Enter), toggle done, edit (double-click), delete (hover ×), drag to reorder.
- Done items move to bottom, strike-through; "Clear done" in a menu. Counter chip "1 / 4".

## Acceptance
- No network call when the weather cache is fresh. Timer accurate within 1 s over 60 min (compute from start time, not by counting ticks).
