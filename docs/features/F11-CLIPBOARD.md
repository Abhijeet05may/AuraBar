# F11 — Clipboard tab (history)

## Capture
- `AddClipboardFormatListener` on a message-only window → `WM_CLIPBOARDUPDATE` (event-driven, zero polling).
- Read via WinRT `Clipboard.GetContent()`; store: text, links (detected), code (heuristic: braces/semicolons/indent or copied from VS Code/terminal), images (save PNG to `%LOCALAPPDATA%\AuraBar\clips\`, thumbnail 160 px), file lists.
- Source app: `GetClipboardOwner` → process name (best effort).
- **Privacy (mandatory):** skip items that carry `ExcludeClipboardContentFromMonitorProcessing`,
  `CanIncludeInClipboardHistory = 0` or `Clipboard Viewer Ignore` formats (password managers set these).
  Settings: pause capture, exclude apps list, auto-delete after N days (default 7), max 200 items, "Clear all".
- Storage: `clips.json` index + files, encrypted with DPAPI (CurrentUser).

## UI (see `design-v3/06-clipboard.png`)
- Search (instant filter), type chips All/Text/Images/Links/Code, groups Pinned / Today / Yesterday / Older.
- Preview pane: full text (or image), metadata (type, size, copied time, source app).
- Actions: **Paste** (sets clipboard, hides panel, restores previous foreground window, sends `Ctrl+V` via `SendInput`), Copy, Pin, Remove, **Ask AI** (opens Ask tab with "Explain/Summarize this: …").
- Keyboard: ↑↓ move, Enter paste, Ctrl+C copy, Ctrl+P pin, Del remove, Tab cycles filters. Optional global hotkey `Ctrl+Shift+V`.
- Notch "Copied" state (setting, default off).

## Performance
List virtualized; images loaded as thumbnails only; index loaded lazily on first tab open.
