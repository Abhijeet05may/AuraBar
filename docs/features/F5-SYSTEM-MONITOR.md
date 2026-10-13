# F5 — System Monitor tab (RAM / CPU / GPU)

## Goal
Show which applications use the most RAM, CPU and GPU — like a beautiful mini Task Manager.

## Overall stats (top cards)
| Metric | API |
|---|---|
| CPU % total | `GetSystemTimes` (idle/kernel/user deltas) |
| RAM used / total | `GlobalMemoryStatusEx` |
| GPU % | PDH `\GPU Engine(*engtype_3D)\Utilization Percentage` summed per adapter (max of engines) |
| GPU memory (optional) | PDH `\GPU Process Memory(*)\Dedicated Usage` |
Each card has a 60-point sparkline (2 min history at 2 s ticks), kept only while tab visible.

## Per-process
- Every 2 s (only while tab visible): enumerate processes **once** (`Process.GetProcesses()` or
  `NtQuerySystemInformation`), compute CPU% = Δ(TotalProcessorTime) / (Δwall × logical cores).
- RAM = private working set (`PROCESS_MEMORY_COUNTERS_EX2.PrivateWorkingSetSize` via `GetProcessMemoryInfo`, fallback `WorkingSet64`).
- GPU per process: PDH instance names contain `pid_<PID>_...engtype_3D` → sum utilization by PID.
  Create the PDH query once on activation; `PdhCollectQueryData` per tick; close on deactivation.
- **Group by app** (toggle, default ON): group by executable name (e.g. all `chrome.exe` → "Google Chrome",
  sum values, show count badge). Display name from `FileVersionInfo.FileDescription` (cached by path).
- Icons: `SHGetFileInfo`/`ExtractIconEx` → cached `SoftwareBitmapSource` by exe path (LRU 64).
- Access denied processes (system/elevated) → still show with name, skip what fails.
- Sort by segmented control [CPU | RAM | GPU]; show top 8; "Show all" expands to scroll list.

## Actions (hover row)
- **End task** → confirmation flyout ("End Chrome (12 processes)?") → `Process.Kill(entireProcessTree:false)` per PID.
  Never allow ending: `System`, `csrss`, `wininit`, `winlogon`, `services`, `lsass`, `smss`, `dwm`, AuraBar itself.
- Open file location → `explorer.exe /select,"path"`.

## Performance
- No allocations per tick beyond reused lists/dictionaries; reuse ViewModel row objects (update props instead of recreating).
- Stop everything on deactivate (timer, PDH query, process handles disposed).

## Acceptance
- Values roughly match Task Manager (±5 percentage points).
- Tab open costs < 2% CPU on a 4-core machine.
