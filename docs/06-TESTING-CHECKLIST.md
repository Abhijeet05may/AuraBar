# 06 — Testing Checklist

## Automated (AuraBar.Core.Tests)
- [ ] Settings: defaults, save/load round-trip, migration from older schemaVersion, corrupt file → backup + defaults
- [ ] DPAPI protect/unprotect round-trip
- [ ] Gemini SSE parser: multi-chunk text, grounding metadata, error JSON, partial lines
- [ ] Markdown parser: bold/italic/code/lists/links/code blocks
- [ ] CPU% delta math, process grouping & sorting
- [ ] Speed test math: Mbps calc, sample trimming, jitter
- [ ] Hotkey string parse/format ("Ctrl+Alt+Space")

## Manual — functional
| Area | Check |
|---|---|
| Shell | Hotkey toggle, tray left/right click, pill click, Esc, click outside, Ctrl+1..7, second launch shows panel |
| Shell | 2 monitors with different DPI (100% + 150%), unplug monitor while running, sleep/resume |
| Folders | Add/rename/color/reorder/unpin; missing folder state; drop file copy/move; network path |
| Chat | No key → empty state; wrong key → clear error; streaming; stop; search toggle shows sources; offline |
| Media | YouTube (Chrome, Edge), Spotify, VLC; multiple sessions; seek; volume; nothing playing |
| Speed | Full run; cancel mid-test; offline; Wi-Fi vs Ethernet label |
| System | Matches Task Manager roughly; grouping; sort; end task confirm; protected processes blocked |
| Style | Set wallpaper per monitor; fit modes; light/dark toggle updates taskbar; accent swap live |
| Power | Hold-to-confirm cancel on early release; each action works (test in VM for shutdown/restart) |
| Settings | All options persist after restart |

## Manual — UI quality
- [ ] Dark + Light both look right (no hardcoded colors)
- [ ] 100%, 125%, 150%, 200% scaling crisp
- [ ] Reduce motion respected
- [ ] Keyboard-only navigation of every tab
- [ ] Narrator reads icon buttons
- [ ] Windows 10 fallback (no Mica → acrylic/solid) still looks good

## Manual — performance (see 04-PERFORMANCE-BUDGET.md)
- [ ] Idle hidden 60 s → 0% CPU, ≤ 60 MB private WS
- [ ] 50× open/close → memory flat (±5 MB)
- [ ] Each tab within its budget row
- [ ] Cold start < 1.2 s (Release, R2R)
