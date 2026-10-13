# F0 — Shell: Pill, Panel, Tray, Hotkey

## Goal
The "container" every tab lives in. Must feel instant and native.

## Behaviors
1. App starts → tray icon + PillWindow (if enabled). PanelWindow is created **hidden** at startup.
2. Toggle panel: pill click, global hotkey, tray left-click, second app launch.
3. Panel anchors below the pill on the monitor where the cursor is (`DisplayArea.GetFromPoint`).
4. Panel hides on: Esc, deactivation (click outside), hotkey, power action.
5. Remember last tab; `Ctrl+1..7` switch tabs; `Ctrl+,` opens Settings.
6. Pill auto-hides when a fullscreen app/game/presentation is active
   (`SHQueryUserNotificationState` → `QUNS_BUSY` / `QUNS_RUNNING_D3D_FULL_SCREEN` / `QUNS_PRESENTATION_MODE`),
   checked on `EVENT_SYSTEM_FOREGROUND` (`SetWinEventHook`, out-of-context) — not by polling.

## Windows APIs
| Need | API |
|---|---|
| Global hotkey | `RegisterHotKey` on a message-only window (or the panel HWND) + `WM_HOTKEY` via `SetWindowSubclass` |
| Tray icon | `H.NotifyIcon.WinUI` (`TaskbarIcon`) |
| Hide from Alt+Tab | `SetWindowLongPtr(GWL_EXSTYLE, WS_EX_TOOLWINDOW)`; `AppWindow.IsShownInSwitchers = false` |
| Always on top | `OverlappedPresenter.IsAlwaysOnTop = true` |
| Rounded corners | `DwmSetWindowAttribute(DWMWA_WINDOW_CORNER_PREFERENCE, DWMWCP_ROUND)` |
| Backdrop | `DesktopAcrylicBackdrop` (pill+panel); fallback `MicaBackdrop` / solid on Win10 |
| No title bar | `AppWindow.TitleBar.ExtendsContentIntoTitleBar = true`, presenter `SetBorderAndTitleBar(false,false)` |
| DPI | Per-monitor v2 (default in WinUI 3); convert epx↔px with `XamlRoot.RasterizationScale` |
| Single instance | `AppInstance.FindOrRegisterForKey` + `RedirectActivationToAsync` |

## Pill content states
| State | Shows |
|---|---|
| Idle | clock `HH:mm` + small app glyph |
| Media playing | album art 24 circle + marquee "Title — Artist" + 3-bar visualizer |
| Chat answer ready while panel closed | accent dot pulse once |

## Acceptance
- Hotkey conflict → show toast in Settings "Hotkey in use, choose another".
- Works across 2+ monitors with different DPI; pill moves to primary monitor by default (setting: follow cursor).
- Memory after 100 open/close cycles stays flat.
