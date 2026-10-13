# F1 — Folders tab

## Goal
One-click access to the user's important folders.

## Features
- Grid of pinned folder tiles (alias, tinted glyph, path caption, item count lazily computed).
- Add: "+" tile → `FolderPicker` (WinRT; initialize with panel HWND via `InitializeWithWindow`) or drag a folder from Explorer onto the tab.
- Click tile → open in Explorer (`Process.Start("explorer.exe", path)` with `UseShellExecute=true`).
- Right-click / "…" menu: Rename alias, Change color, Open in Terminal (`wt.exe -d "path"` fallback `powershell`), Open in VS Code (`code "path"` if on PATH), Copy path, Unpin.
- Drag to reorder (ItemsRepeater + reorder or GridView CanReorderItems).
- Drop files onto a tile → copy (Ctrl held → move) using `IFileOperation` (shows native progress / conflict UI).
- Missing folder (deleted / drive unplugged) → tile greyed + "Locate" / "Remove" actions.
- Suggestions row (optional): Desktop, Downloads, Documents via `SHGetKnownFolderPath`.

## Data
Persisted in `settings.folders` (path, alias, color). Max 24 pins.

## Performance
No `FileSystemWatcher` by default. Item counts computed once on tab activation with `Directory.EnumerateFileSystemEntries(...).Take(10_000).Count()` on a background thread and cached 60 s.

## Acceptance
- Pin, reorder, restart app → order preserved.
- Paths with Unicode / spaces / network shares (`\\server\share`) work.
