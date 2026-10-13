# CLAUDE.md — Project memory for the AI coding agent

> Claude Code reads this file automatically at the start of every session.
> Keep it short and authoritative. Detailed specs live in `/docs`.

## What we are building
**AuraBar** — a lightweight Windows 10/11 desktop utility. A black **dewdrop notch** hangs from the top
edge of the screen; on click / hotkey the same shape grows into a panel with 9 tabs:

1. **Controls** – Wi-Fi, Bluetooth, sound output, night light, dark mode, hotspot, volume, brightness, media card
2. **Today** – clock, weather, week + next event, focus timer, to-do list
3. **Ask** – AI chatbot powered by the Google Gemini Flash API (with Google Search grounding)
4. **Folders** – quick access to pinned important folders
5. **Stats** – CPU / GPU / RAM, top apps by RAM/CPU/GPU, disk, network, uptime + internet speed test
6. **Clipboard** – clipboard history with search, pins and preview
7. **Apps** – launcher for apps, files, folders, snippets
8. **Wallpaper** – wallpaper carousel per monitor, Windows light/dark, AuraBar accent
9. **Power** – Lock, Sleep, Hibernate, Sign out, Restart, Shut down (+ shutdown timer)

Media playback is controlled from the Controls tab and the notch (no separate Media tab).

**Two non-negotiable priorities:** (1) beautiful, polished, fluid UI; (2) very low RAM/CPU usage.

## Tech stack (decided — do not change without asking)
- **C# / .NET (latest LTS, .NET 8 or newer)** + **WinUI 3 (Windows App SDK, latest stable)**
- MVVM with **CommunityToolkit.Mvvm**
- **H.NotifyIcon.WinUI** for the tray icon
- **NAudio** (CoreAudio API only) for volume
- **System.Security.Cryptography.ProtectedData** (DPAPI) for storing the Gemini API key
- Raw `HttpClient` for Gemini REST (no heavy SDKs), `System.Text.Json` with source generators
- **No WebView2, no Electron, no WMI polling loops** (they cost RAM/CPU)
- Unpackaged app (WindowsAppSDKSelfContained) + optional MSIX later

## Where the specs are (read the relevant one BEFORE coding a feature)
| File | Purpose |
|---|---|
| `docs/01-PRODUCT-SPEC.md` | What the app does, user stories, acceptance criteria |
| `docs/02-ARCHITECTURE.md` | Solution layout, services, threading, data/settings |
| `docs/design-v3/DESIGN-V3.md` + `*.png` | **Current visual target — overrides 03 and design-v2 (obsolete)** |
| `docs/03-DESIGN-SYSTEM.md` | Colors, typography, spacing, motion, components |
| `docs/04-PERFORMANCE-BUDGET.md` | RAM/CPU limits and mandatory techniques |
| `docs/features/F0..F12-*.md` | One spec per feature/tab, with Windows APIs to use (F9 Controls, F10 Today, F11 Clipboard, F12 Apps) |
| `docs/05-BUILD-PHASES.md` | Ordered phases — build ONE phase at a time |
| `docs/06-TESTING-CHECKLIST.md` | Manual + perf test checklist |

## Working rules for the agent
1. **One phase at a time.** Follow `docs/05-BUILD-PHASES.md`. At the end of a phase: build,
   fix all warnings you introduced, run the checklist for that phase, then summarize and STOP.
2. **Read before writing.** Before a feature, read its `docs/features/*.md` and `03-DESIGN-SYSTEM.md`.
3. **Never hardcode** colors, radii, durations or font sizes in pages — use the resources in
   `Themes/Tokens.xaml` (defined in the design system doc).
4. **Performance rules are hard rules** (see `04-PERFORMANCE-BUDGET.md`): no timers or polling
   while the panel is hidden; every timer must be tied to tab visibility; dispose/unsubscribe on hide.
5. **All Win32/COM interop** lives in `AuraBar.Core/Interop/` with `LibraryImport` (source-generated
   P/Invoke), never scattered in UI code.
6. **No secrets in code or logs.** The Gemini API key is DPAPI-encrypted in settings; never log it.
7. **Async everywhere** for I/O; never block the UI thread. Use `DispatcherQueue` to marshal back.
8. **Verify external API details** (Gemini model IDs, request JSON fields) against the official docs
   at https://ai.google.dev/gemini-api/docs before implementing — they change often.
   The model ID must be a user setting, never a constant baked into logic.
9. Ask the user before: adding a new NuGet package not listed above, changing the stack,
   or doing anything destructive (process kill logic, power actions) without a confirmation UI.
10. Keep code small and readable. Prefer composition over big base classes. XML-doc public services.

## Commands
```powershell
dotnet restore
dotnet build -c Debug
dotnet run --project src/AuraBar.App          # run
dotnet test                                   # unit tests (Core only)
dotnet publish src/AuraBar.App -c Release -r win-x64 -p:PublishReadyToRun=true
```

## Definition of done (every feature)
- Matches the design system (spacing, radius, motion, dark+light)
- Works with keyboard (Tab/Enter/Esc) and has AutomationProperties.Name on icon buttons
- No exceptions on cold start, sleep/resume, monitor change, DPI 100–200%
- Respects the performance budget (measure with Task Manager → Details → Memory (private working set))
