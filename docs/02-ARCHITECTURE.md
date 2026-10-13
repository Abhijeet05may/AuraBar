# 02 — Architecture

## 1. Solution layout
```
AuraBar/
├─ CLAUDE.md
├─ docs/                         ← specs (this folder)
├─ AuraBar.sln
├─ Directory.Build.props         ← Nullable=enable, LangVersion=latest, TreatWarningsAsErrors (new code), InvariantGlobalization
├─ src/
│  ├─ AuraBar.App/               ← WinUI 3 project (UI only)
│  │  ├─ App.xaml(.cs)           ← composition root, single-instance, tray, hotkey
│  │  ├─ Windows/
│  │  │  ├─ PillWindow.xaml      ← tiny top-center capsule
│  │  │  └─ PanelWindow.xaml     ← main glass panel with tab rail
│  │  ├─ Pages/                  ← FoldersPage, ChatPage, MediaPage, SpeedPage, SystemPage, StylePage, PowerPage, SettingsPage
│  │  ├─ ViewModels/             ← one VM per page (CommunityToolkit.Mvvm [ObservableProperty]/[RelayCommand])
│  │  ├─ Controls/               ← GlassCard, IconButton, Gauge, Sparkline, HoldToConfirmButton, TabRail, MarkdownBlock
│  │  ├─ Themes/
│  │  │  ├─ Tokens.xaml          ← ALL design tokens (see 03-DESIGN-SYSTEM.md)
│  │  │  ├─ Controls.xaml        ← styles for custom controls
│  │  │  └─ Accents/*.xaml       ← accent theme dictionaries
│  │  └─ Assets/                 ← icons (.ico, Segoe Fluent Icons glyphs preferred over images)
│  ├─ AuraBar.Core/              ← no UI references; testable
│  │  ├─ Abstractions/           ← IFeatureModule, interfaces for every service
│  │  ├─ Services/               ← FolderService, GeminiClient, MediaService, SpeedTestService,
│  │  │                            ProcessMonitorService, GpuMonitor, WallpaperService, ThemeService,
│  │  │                            PowerService, SettingsService, HotkeyService, StartupService
│  │  ├─ Interop/                ← all P/Invoke (LibraryImport) + COM interfaces
│  │  ├─ Models/                 ← records (immutable)
│  │  └─ Json/                   ← JsonSerializerContext (source-gen) for settings + Gemini DTOs
└─ tests/
   └─ AuraBar.Core.Tests/        ← xUnit; pure logic (parsers, aggregators, settings migration)
```

## 2. Composition
- `App.xaml.cs` builds a tiny DI container (`Microsoft.Extensions.DependencyInjection` is OK — small) and
  registers services as **singletons**, ViewModels as **transients**.
- Pages are created **lazily** the first time a tab is opened, and cached. Heavy pages (Chat history,
  Style gallery) release thumbnails/bitmaps when the panel hides.

## 3. The feature contract
Every tab implements:
```csharp
public interface IFeatureModule
{
    string Id { get; }             // "folders", "chat", ...
    string Title { get; }
    string Glyph { get; }          // Segoe Fluent Icons code point
    Type PageType { get; }
    void OnActivated();            // tab became visible  → start timers/subscriptions
    void OnDeactivated();          // tab hidden or panel hidden → STOP everything
}
```
`PanelWindow` calls `OnDeactivated()` on the active module whenever the panel hides. This is the
backbone of the performance budget.

## 4. Windows
| Window | Notes |
|---|---|
| PillWindow | Borderless, `OverlappedPresenter` with `IsResizable=false`, no title bar, always-on-top, tool-window style (`WS_EX_TOOLWINDOW` so it is not in Alt+Tab/taskbar), DesktopAcrylic backdrop, rounded via `DwmSetWindowAttribute(DWMWA_WINDOW_CORNER_PREFERENCE)` + XAML clip. Repositions on `DisplayArea` change. Hidden when a fullscreen app/game is active (check `SHQueryUserNotificationState`). |
| PanelWindow | Created once, then shown/hidden (never re-created). Mica Alt / DesktopAcrylic backdrop. Size 720×480 epx default. Opens anchored under the pill (or centered top on hotkey). Hides on `Activated` with `WindowActivationState.Deactivated`. |

## 5. Threading
- UI thread only touches UI. Services expose `async Task` / `IAsyncEnumerable<T>` / events.
- ViewModels marshal with `DispatcherQueue.TryEnqueue`.
- Long work (speed test, process enumeration) runs on `Task.Run` or naturally async I/O.
- Use `CancellationToken` everywhere; cancel on `OnDeactivated()`.

## 6. Settings & data
- Path: `%LOCALAPPDATA%\AuraBar\settings.json` (System.Text.Json source-gen; versioned with `SchemaVersion`).
- Chat history (optional): `%LOCALAPPDATA%\AuraBar\chats\*.json`, max 50 chats, trimmed on start.
- Logs: `%LOCALAPPDATA%\AuraBar\logs\aurabar.log` — tiny rolling file logger (write own, 1 MB cap, no Serilog).
- `AppSettings` record:
```jsonc
{
  "schemaVersion": 1,
  "hotkey": "Ctrl+Alt+Space",
  "startWithWindows": true,
  "pill": { "enabled": true, "position": "TopCenter", "hideInFullscreen": true },
  "theme": { "appTheme": "System", "accent": "Aurora" },
  "gemini": { "apiKeyProtected": "<DPAPI base64>", "model": "gemini-3.6-flash", "groundingEnabled": true, "systemPrompt": "" },
  "folders": [ { "path": "D:\\Projects", "alias": "Projects", "color": "#7C5CFF" } ],
  "wallpaper": { "galleryFolders": ["%USERPROFILE%\\Pictures"], "slideshowMinutes": 0 },
  "lastTab": "chat"
}
```

## 7. Single instance & startup
- Single instance via `AppInstance.FindOrRegisterForKey("AuraBar")`; second launch → redirect activation → show panel.
- Start with Windows: `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` value (unpackaged) or
  `StartupTask` (if MSIX later). Launch with `--background` so only tray + pill appear.

## 8. Error handling
- Every service returns results or throws typed exceptions caught in the VM → shown as a small inline
  "toast" in the panel (see design system). Never crash on network/COM errors.
- Global handlers: `UnhandledException`, `TaskScheduler.UnobservedTaskException` → log + keep alive.
