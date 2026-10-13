# F12 — Apps tab (launcher)

## Sources
- Installed apps: enumerate `shell:AppsFolder` (`SHGetKnownFolderItem(FOLDERID_AppsFolder)` → `IShellItem` children) —
  covers Win32 + Store apps with display name, AppUserModelID / path and icon. Cache to `apps.json`; refresh
  on tab open if older than 1 h (background) — no file watchers.
- Files & folders: Windows Search index via the `Search.CollatorDSO` OLE DB provider (`SystemIndex`), top 5,
  only after 2+ characters and 150 ms debounce. Pinned folders (F1) always match first.
- Snippets: user-defined text expansions (`@email`, `@address`…) stored in settings → selecting copies/pastes the text.
- Fallbacks: "Ask AI about “…”" (Tab) → Ask tab; "Search the web" → default browser.

## Ranking
Fuzzy match (prefix > word start > substring), + boost for starred and recent launches (store launch counts).
Sections: Top hit · Apps · Files & folders · Snippets.

## Actions
Enter open · Ctrl+Enter run as admin (`runas` verb) · Shift+Enter open file location · Ctrl+S star/unstar.
Opening hides the panel. Optional global hotkey to open directly on this tab (default `Ctrl+Alt+A` — do NOT use `Win+A`, Windows reserves it).

## Acceptance
Results update < 50 ms per keystroke for apps (in-memory), < 300 ms including files.
