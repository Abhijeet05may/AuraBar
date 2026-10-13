# 04 — Performance Budget (hard rules)

## 1. Budget
| State | Private working set | CPU |
|---|---|---|
| Idle, panel hidden, pill visible | **≤ 60 MB** (target 45) | **~0%** (no wakeups except events) |
| Panel open, Folders/Power tab | ≤ 90 MB | < 1% |
| System tab open (2 s refresh) | ≤ 100 MB | < 2% avg |
| Chat streaming | ≤ 110 MB | < 3% |
| Speed test running | ≤ 120 MB | network-bound; UI < 5% |
| Cold start to tray+pill | < 1.2 s | |
| Hotkey → panel visible | < 150 ms (panel is pre-created) | |

Measure: Task Manager → Details → "Memory (private working set)", and `dotnet-counters monitor`.

## 2. Mandatory techniques
1. **Nothing runs while hidden.** All `DispatcherQueueTimer`s / `PeriodicTimer`s start in
   `OnActivated()` and stop in `OnDeactivated()`. The pill only reacts to events (media session
   events), never polls.
2. **Event-driven over polling**: media (`GlobalSystemMediaTransportControlsSessionManager` events),
   theme (`UISettings.ColorValuesChanged`), display (`DisplayArea` / `WM_DISPLAYCHANGE`), power broadcast.
3. **Trim on hide**: after the panel hides for 10 s → release page caches (thumbnails, art bitmaps),
   call `GC.Collect(2, GCCollectionMode.Optimized, blocking:false)` once, then
   `SetProcessWorkingSetSize(-1,-1)` via `EmptyWorkingSet`. Never in a loop.
4. **Images decoded at display size**: `BitmapImage.DecodePixelWidth/Height` always set. Wallpaper
   thumbnails via `StorageFile.GetThumbnailAsync` (Explorer cache) instead of full decode.
5. **Virtualized lists** (`ItemsRepeater`/`ListView`) for chat messages, gallery, processes.
6. **Process monitoring**: use `NtQuerySystemInformation(SystemProcessInformation)` or
   `Process.GetProcesses()` once per tick with **delta of TotalProcessorTime**; cache process icons
   by exe path; never WMI. GPU via PDH counters `\GPU Engine(*)\Utilization Percentage` opened once,
   collected per tick (see F5).
7. **Speed test** streams bytes into a discard buffer (reuse a single 64 KB `ArrayPool` buffer);
   never keep the downloaded payload in memory.
8. **Gemini**: `HttpClient` singleton with `SocketsHttpHandler { PooledConnectionLifetime = 5 min }`,
   `HttpCompletionOption.ResponseHeadersRead`, parse SSE line by line.
9. **Startup**: ReadyToRun publish, `TieredPGO` on, `InvariantGlobalization=true`, trimmed where
   WinUI allows, lazy page creation, no reflection-based JSON (source-gen only).
10. **GC config** (`runtimeconfig`): `ServerGarbageCollector=false`, `ConcurrentGarbageCollection=false`,
    `System.GC.ConserveMemory=5`, optionally `GCHeapHardLimit` not set (avoid OOM).
11. **No WebView2, no Win2D, no Lottie** unless the user approves (each adds 20–100 MB).
12. Pill animations (visualizer bars) run only while `PlaybackStatus == Playing` and pill is visible.

## 3. Perf checklist per PR/phase
- [ ] Hidden for 60 s → CPU column shows 0 in Task Manager
- [ ] Open/close panel 50× → memory returns within +5 MB of baseline
- [ ] No timer left running (log `Timer started/stopped` in Debug builds)
