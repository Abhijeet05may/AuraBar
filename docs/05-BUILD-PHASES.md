# 05 — Build Phases (do ONE phase per session, then STOP and report)

> **Updated for design v3** (`docs/design-v3/DESIGN-V3.md`). Tab list is now: Controls, Today, Ask, Folders,
> Stats, Clipboard, Apps, Wallpaper, Power. The shell (Phase 1–2) must implement the notch-that-grows-into-panel
> from DESIGN-V3 §1 and §6. Extra phases for the new tabs are at the end; do them after Phase 8.

Each phase ends with: `dotnet build` clean → run that phase's checks in `06-TESTING-CHECKLIST.md` →
short summary (what was built, files changed, how to test, known gaps) → **stop and wait for the user**.

---
## Phase 0 — Scaffold
- Create solution per `02-ARCHITECTURE.md` §1 (App = WinUI 3 blank app, unpackaged, self-contained WinAppSDK; Core = class library; tests = xUnit).
- `Directory.Build.props` (nullable, latest C#, warnings as errors for new code), `.editorconfig`, `.gitignore`, `README.md`.
- Add only the NuGet packages listed in `CLAUDE.md`.
- `runtimeconfig` GC settings from `04-PERFORMANCE-BUDGET.md` §2.10.
- `Themes/Tokens.xaml` with **all** tokens from `03-DESIGN-SYSTEM.md` §3 (dark + light ThemeDictionaries) + `Accents/*.xaml`.
- `SettingsService` (load/save/defaults/migration) + JSON source-gen context + unit tests.
- Tiny file logger.
✅ App launches an empty window; settings.json created; tests pass.

## Phase 1 — Shell (F0)
- Tray icon, single instance, global hotkey, PanelWindow (glass, rounded, hidden by default, Esc/deactivate closes), PillWindow (top-center, tool window, always on top, hover grow).
- TabRail with 7 placeholder pages + header (title, settings gear), `IFeatureModule` registry, lazy page creation, `Ctrl+1..7`.
- Open/close/tab-switch animations (composition).
- Trim-on-hide logic.
✅ Hotkey toggles panel < 150 ms; idle RAM within budget; 0% CPU hidden.

## Phase 2 — Design polish of the shell
- Build reusable controls: GlassCard, IconButton, PrimaryButton, segmented control style, Inline Toast, Empty state.
- Dark/light + accent switching works live. Study `docs/inspiration/` screenshots if present.
✅ A "Design gallery" debug page (Debug builds only) shows every component in both themes.

## Phase 3 — Power (F7) + Folders (F1)
Simple, high-value tabs first. HoldToConfirmButton. Folder tiles, picker, drag-drop, context menu.

## Phase 4 — Media (F3) + pill now-playing
GSMTC service, media card, seek, volume, session chips, pill marquee + visualizer.

## Phase 5 — System monitor (F5)
Overall cards with sparklines, process list grouping, GPU via PDH, end task with confirm.

## Phase 6 — Chat (F2) + Settings (F8)
Settings page first (API key/DPAPI, model, test key). Then Gemini streaming client (unit-test the SSE parser with recorded samples), Markdown renderer, chat UI, grounding sources, stop/regenerate.

## Phase 7 — Speed test (F4)
Provider interface + Cloudflare provider, gauge control, phases, cancel.

## Phase 8 — Style (F6)
Wallpaper gallery + IDesktopWallpaper per-monitor, Windows light/dark, app accent picker.

## Phase 8b — Controls (F9)
Radios, sound output, dark mode, sliders, media card reusing MediaService. Ask before the undocumented night-light / IPolicyConfig parts.

## Phase 8c — Today (F10)
Clock, weather (Open-Meteo), local events + week strip, focus timer with notch countdown, to-do list.

## Phase 8d — Clipboard (F11)
Listener, privacy exclusions, encrypted store, UI, paste-back.

## Phase 8e — Apps launcher (F12)
AppsFolder enumeration + cache, fuzzy search, Windows Search files, snippets, Ask-AI fallback.

## Phase 9 — Hardening & release
- Run full `06-TESTING-CHECKLIST.md`; fix perf regressions.
- App icon, About page, version from assembly.
- `dotnet publish` ReadyToRun win-x64 (+ arm64), Inno Setup or MSIX packaging script (`build/package.ps1`).
- Update README with screenshots placeholders, features, build steps.
