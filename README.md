# AuraBar

A lightweight control center for Windows 10 and 11. A small black **dewdrop notch** hangs from the
top edge of the screen; click it (or press `Ctrl+Alt+Space`) and the same shape grows into a panel
with nine tabs. Two things drive every decision: a polished, fluid UI, and very low RAM and CPU use.

![The Controls tab](docs/screenshots/v3-controls.png)

> **Status — version 0.1.0.** Phases 0–9 of [docs/05-BUILD-PHASES.md](docs/05-BUILD-PHASES.md) are
> done. Not finished yet: **Ask**, **Folders**, **Wallpaper** and **Power** work but still use the
> previous layout inside the new shell. See
> [Known gaps](#known-gaps).

## What it does

| Tab | What you get |
|---|---|
| **Controls** | Wi-Fi, Bluetooth, sound output (pick the device), dark mode and mobile hotspot tiles; Night light opens its Windows settings page; volume and brightness sliders; a media card for whatever is playing. |
| **Today** | Clock, weather (Open-Meteo, no key needed), this week with your events, a focus timer that keeps counting in the notch, and a to-do list. |
| **Ask** | A Gemini chat with optional Google Search grounding; if the chosen model is busy, over quota or not answering, it carries on with another model your key may use. **Voice** mode is a spoken conversation over the Gemini Live API — it carries on in the notch when the panel closes and ends by itself after 15 seconds of silence. Optional **Wake on “Aura”** (Settings, off by default) starts one by voice; it keeps the microphone on while AuraBar runs, recognised on the PC by Windows. Voice model and voice are chosen in Settings. You bring your own API key. |
| **Folders** | Pinned folders: open, open in Terminal or VS Code, copy the path, drop files to copy or move. |
| **Stats** | CPU, GPU and RAM rings with the last two minutes, the top five apps by CPU, RAM or GPU (end a task after a confirmation), disk, live network speed, uptime, and an internet speed test (Cloudflare). It samples only while the tab is open. |
| **Clipboard** | Clipboard history with search, type filters, pins and a preview; Enter pastes into the app you came from. **Off until you turn it on**, stored encrypted. |
| **Apps** | A launcher: installed apps, indexed files and folders, pinned folders and your own text snippets. |
| **Wallpaper** | Pictures on this PC and an **Online** gallery (photos from Unsplash via picsum.photos, no account): one click downloads a photo at your screen's size and sets it, per monitor. Also Windows light/dark mode and the AuraBar accent and theme. Nothing online is contacted until you open the Online gallery. |
| **Power** | Lock, sleep, hibernate, sign out, restart, shut down (hold to confirm) and a shutdown timer. |

The closed notch is not just a button. It shows what is playing (hover it for previous / pause /
next), a running focus timer, a shutdown countdown, "Answer ready" when a chat answer arrives while
the panel is closed, and optionally the time.

| | |
|---|---|
| ![Today](docs/screenshots/v3-today.png) | ![Clipboard](docs/screenshots/v3-clipboard.png) |
| ![Apps](docs/screenshots/v3-apps.png) | ![Ask](docs/screenshots/v3-ask.png) |

## Using it

| Action | How |
|---|---|
| Open / close the panel | `Ctrl+Alt+Space`, click the notch, or left-click the tray icon |
| Switch tab | `Ctrl+1` … `Ctrl+9`; `Ctrl+Tab` / `Ctrl+Shift+Tab`; arrow keys on the tab bar |
| Settings | `Ctrl+,`, or the gear that appears when you hover the tab bar |
| Close | `Esc`, or click outside |
| Control what is playing | hover the notch |
| Cancel a shutdown timer | click the countdown in the notch (or Cancel on the Power tab) |
| Quit, hide the notch, start with Windows | right-click the tray icon |

In **Clipboard** and **Apps** the keyboard stays in the search box: `↑` `↓` move, `Enter` pastes or
opens, `Tab` changes the filter (Clipboard) or hands what you typed to Ask (Apps). The footer of
each tab lists the rest.

Launching AuraBar a second time opens the panel of the running copy. `AuraBar.exe --background`
starts with only the tray icon and the notch — that is what "Start with Windows" uses.

### The Ask tab

Open Settings, paste a Gemini API key from <https://aistudio.google.com/apikey> and press **Save**.
The key is encrypted for your Windows account (DPAPI), never shown again and never written to the
log. **Test key** lists the Flash models your key can use; the model is a setting, not something
built into the app.

### Trying the Power tab safely

Every action except Lock needs a full one-second hold; letting go early cancels. To try the tiles
without consequences, start AuraBar in dry-run mode — confirmed actions are then only logged and
announced, never carried out:

```powershell
$env:AURABAR_POWER_DRYRUN = '1'; dotnet run --project src/AuraBar.App
```

## Install

There is no published download yet. Build a release yourself (next section); it gives you a folder
and a zip that run on any 64-bit Windows 10 21H2+ or Windows 11 PC with nothing else installed, and
— if Inno Setup 6 is on the build PC — a per-user installer that needs no administrator rights.

## Build

Requirements: Windows 10 21H2+ or Windows 11, and the **.NET 10 SDK**. Visual Studio is not needed;
the Windows App SDK comes from NuGet and ships next to the exe.

```powershell
dotnet restore
dotnet build -c Debug
dotnet run --project src/AuraBar.App     # run
dotnet test                              # unit tests (Core)
```

If `dotnet` reports that no SDK was found, a runtime-only .NET install is earlier on your `PATH`
than the SDK. Call the SDK's `dotnet.exe` by its full path (a per-user install lives in
`%LOCALAPPDATA%\Microsoft\dotnet`) and set `DOTNET_ROOT` to that folder before starting a Debug
build of the exe directly.

### Release

```powershell
.\build\package.ps1                          # tests, then publish + zip for win-x64
.\build\package.ps1 -Runtime win-x64, win-arm64
.\build\package.ps1 -FrameworkDependent      # smaller; needs the .NET 10 Desktop Runtime on the target PC
```

Output goes to `artifacts\`: `publish\<rid>\AuraBar.exe` (Release, ReadyToRun), a portable
`AuraBar-<version>-<rid>.zip`, and `AuraBar-<version>-<rid>-setup.exe` when
[Inno Setup 6](https://jrsoftware.org/isdl.php) is installed (script: `build\installer.iss`).
The win-x64 build is about 285 MB on disk (105 MB zipped) — most of it is the Windows App SDK and
the .NET runtime, which are included so the target PC needs nothing.

The version comes from `Version` in [Directory.Build.props](Directory.Build.props) and is shown
under Settings → About. The icon is drawn by `build\make-icon.ps1`.

## Performance

Measured on the win-x64 Release build (Core i5-6400, Windows 10), against
[docs/04-PERFORMANCE-BUDGET.md](docs/04-PERFORMANCE-BUDGET.md):

| Check | Result | Budget |
|---|---|---|
| Start to notch on screen | 0.5–0.7 s | < 1.2 s |
| Idle, panel closed, 60 s | 0.00 % CPU, 25 MB private working set | ~0 %, ≤ 60 MB |
| After opening and closing the panel 50 times | back below the idle figure once the trim has run | within 5 MB |
| Panel open (Controls, Today, Folders, Clipboard, Apps, Power) | 31–42 MB; 0 % CPU at rest | ≤ 90 MB, < 1 % |

Nothing polls. While the panel is closed the app only reacts to events (media, clipboard, hotkey);
timers exist only for what is visibly changing — a clock, a countdown, the hover card.

## Layout

```
src/AuraBar.App/         WinUI 3 app: the shell window, pages, view models, controls, Themes/
src/AuraBar.Core/        UI-free services, models, Win32/COM interop, JSON contexts (unit-tested)
tests/AuraBar.Core.Tests xUnit tests for Core
build/                   package.ps1 (release), installer.iss (Inno Setup), make-icon.ps1
docs/                    product spec, architecture, design (design-v3 is current), feature specs
```

Every visual value (colour, radius, spacing, duration, font size) lives in
[src/AuraBar.App/Themes/Tokens.xaml](src/AuraBar.App/Themes/Tokens.xaml) and the accent
dictionaries in [src/AuraBar.App/Themes/Accents/](src/AuraBar.App/Themes/Accents/); pages never
hardcode them. All Win32 and COM calls are in `src/AuraBar.Core/Interop/`.

## Your data

Everything is per-user under `%LOCALAPPDATA%\AuraBar`; nothing leaves the PC except what you send
yourself (a chat message to Gemini, a city name and coordinates to Open-Meteo).

| Path | Contents |
|---|---|
| `settings.json` | All settings, snippets, starred apps. The Gemini API key is DPAPI-encrypted. |
| `todos.json`, `events.json`, `weather.json` | The Today tab's lists, and the weather city with its last reading. |
| `clips.dat`, `clips\` | Clipboard history and copied images — DPAPI-encrypted, readable only by your Windows account. Only exists if you turned the history on. |
| `apps.json` | Cached list of installed apps (re-read when older than an hour). |
| `logs\aurabar.log` | Rolling log, capped at 1 MB. Never contains keys, chat text or anything you copied. |

A corrupt `settings.json` is renamed to `settings.corrupt-<timestamp>.json` and replaced by defaults.
Uninstalling with the installer asks whether to delete this folder; it is kept by default.

## Languages

AuraBar ships in English, हिन्दी, Español, Français, Deutsch, Português, Русский and 日本語. It follows
the Windows display language; **Settings → Appearance → Language** overrides it (the app restarts to
apply). Gemini itself answers in whatever language you write or speak.

Each language is one text file in `src/AuraBar.App/Assets/Lang`, line for line against `en.txt`
(`id⇥English`). To add a language: translate the file, add its code and name to `Loc.Languages`
in `AuraBar.Core`, and the tests check that every line is there and keeps its `{0}` placeholders.
In markup a text is `{l:T K=Id}`; in code it is `Loc.T("English text")`.

The translations were written without a native speaker's review. Not translated yet: the full
weekday names read by screen readers, key names (Ctrl, Enter), and the unit labels (Mbps, GB, min).
## Known gaps

- **Ask, Folders, Wallpaper, Power** and **Settings** are not restyled to design v3 yet.
- The launcher shows coloured letter tiles, not the apps' real icons.
- Night light can only be opened in Windows Settings — Windows has no public switch for it.
- Switching the sound output uses an undocumented Windows interface (as every audio switcher
  does); if Windows refuses, AuraBar opens the Sound settings instead.
- The panel always opens on the primary monitor.
- The win-arm64 build and the installer script have not been run on real hardware.

## Documentation

Start with [CLAUDE.md](CLAUDE.md), then [docs/01-PRODUCT-SPEC.md](docs/01-PRODUCT-SPEC.md),
[docs/02-ARCHITECTURE.md](docs/02-ARCHITECTURE.md) and
[docs/design-v3/DESIGN-V3.md](docs/design-v3/DESIGN-V3.md).
