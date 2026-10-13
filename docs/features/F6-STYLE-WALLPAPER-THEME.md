# F6 — Style tab (Wallpaper + Theme)

## Wallpaper
- Gallery from user-chosen folders (default `%USERPROFILE%\Pictures` + `C:\Windows\Web\Wallpaper`).
  Supported: jpg, jpeg, png, bmp, webp (webp only if Windows codec present).
- Thumbnails via `StorageFile.GetThumbnailAsync(ThumbnailMode.PicturesView, 160)` → virtualized grid.
  Load max 300 items; folder picker to add more folders.
- Set wallpaper: COM `IDesktopWallpaper` (CLSID `C2CF3110-460E-4fc1-B9D0-8A1C0C9CC4BD`):
  `GetMonitorDevicePathCount/At` for per-monitor, `SetWallpaper(monitorId|null, path)`, `SetPosition(Fill/Fit/Span…)`.
  Fallback: `SystemParametersInfo(SPI_SETDESKWALLPAPER, …, SPIF_UPDATEINIFILE|SPIF_SENDCHANGE)`.
- Monitor selector chips (All / Monitor 1 / Monitor 2…), fit mode dropdown.
- Current wallpaper highlighted (`IDesktopWallpaper.GetWallpaper`).
- Nice-to-have: slideshow (every N min) — implement via `IDesktopWallpaper.SetSlideshow` with a shell item
  array of a folder (Windows does the timing → zero cost to AuraBar). Bing image of the day: download
  `https://www.bing.com/HPImageArchive.aspx?format=js&idx=0&n=1` → save to `%LOCALAPPDATA%\AuraBar\wallpapers`.

## Windows theme
- Segmented [Light | Dark]: write HKCU `Software\Microsoft\Windows\CurrentVersion\Themes\Personalize`
  `AppsUseLightTheme` and `SystemUsesLightTheme` (DWORD 1/0), then broadcast
  `SendMessageTimeout(HWND_BROADCAST, WM_SETTINGCHANGE, 0, "ImmersiveColorSet", SMTO_ABORTIFHUNG, 100)`.
- Toggle "Show accent color on taskbar" (`ColorPrevalence`) — optional.
- Auto dark mode at set times (nice-to-have): one `ThreadPoolTimer` scheduled to the next switch time (not polling).

## App theme (AuraBar itself)
- App theme [System | Light | Dark] → `FrameworkElement.RequestedTheme` on both windows.
- Accent swatches (Aurora, Sunset, Mint, Ocean, Mono, System) → swap `Themes/Accents/*.xaml` merged dictionary at runtime; persist.

## Acceptance
- Setting wallpaper applies instantly on the chosen monitor.
- Light/Dark toggle changes Explorer/taskbar without sign-out.
- Gallery with 300 images keeps RAM < +40 MB and frees it on hide.
