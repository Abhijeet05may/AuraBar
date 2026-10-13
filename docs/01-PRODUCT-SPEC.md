# 01 — Product Specification: AuraBar

## 1. Vision
A macOS-style control center for Windows: one elegant, always-available glass panel that
replaces 7 different trips into Explorer, Task Manager, Settings, browser tabs and the Start menu.
It must feel **instant, fluid and premium**, and must be so light that users forget it is running.

## 2. Target user
Power users and students on Windows 10 (21H2+) / Windows 11 who like Mac-style polish,
keep many folders/projects open, play music/videos in browsers, and want quick AI answers.

## 3. Entry points (how the panel opens)
| Entry | Behavior |
|---|---|
| **Pill** (top-center, Dynamic-Island style) | Always-on-top small glass capsule. Hover → subtle grow. Click → expands into panel. Shows live mini info (now playing title/visualizer, or clock). Can be disabled in settings. |
| **Global hotkey** | Default `Ctrl + Alt + Space` (configurable). Toggles panel. Opens on last used tab. |
| **Tray icon** | Left click toggles panel; right click → Settings, Pause pill, Start with Windows, Quit. |
| **Tab hotkeys** | While panel open: `Ctrl+1..7` switch tabs, `Esc` closes. |

Panel closes on: `Esc`, click outside (focus lost), hotkey again, or after a power action.

## 4. Features (summary — details in `docs/features/`)
| # | Tab | Must-have | Nice-to-have |
|---|---|---|---|
| F1 | Folders | Pin/unpin folders, open in Explorer, reorder, show size of recents list | Drop files onto a folder card to copy/move; open in Terminal/VS Code |
| F2 | Chat | Gemini Flash streaming chat, Markdown, copy, new chat, Google Search grounding toggle, stop generating | Paste image/screenshot into chat (multimodal), saved chat history |
| F3 | Media | Now playing (art, title, artist, app), play/pause, next, prev, seek bar, master volume | Switch between multiple sessions, per-app volume |
| F4 | Speed | Download, upload, ping, jitter with animated gauge | History of last 10 tests |
| F5 | System | Overall CPU/RAM/GPU, top 8 processes sortable by CPU/RAM/GPU, grouped by app | End task (with confirm), open file location |
| F6 | Style | Set wallpaper from user folders gallery, per-monitor, Windows light/dark toggle, app accent theme | Slideshow interval, Bing image of the day, auto dark mode at set time |
| F7 | Power | Lock, Log off, Sleep, Hibernate, Restart, Shut down with hold-to-confirm | Scheduled shutdown timer |
| F8 | Settings | API key, model ID, hotkey, start with Windows, pill on/off & position, theme | Export/import settings |

## 5. Key user stories & acceptance criteria
- **US-1** As a user I press `Ctrl+Alt+Space` and the panel appears in < 150 ms with an animation.
- **US-2** I type a question in Chat and see the first streamed words in < 1.5 s (network permitting).
- **US-3** YouTube is playing in Chrome; Media tab shows its title and thumbnail and Pause works.
- **US-4** I click "Start test" and get download/upload/ping in ≤ 20 s total.
- **US-5** System tab shows which app is using most RAM; values refresh every 2 s only while visible.
- **US-6** I pick an image and it becomes my wallpaper on the chosen monitor immediately.
- **US-7** I press-and-hold "Shut down" for 1 s; releasing early cancels. No accidental shutdowns.
- **US-8** With the panel hidden, AuraBar uses ~0% CPU and stays within the idle RAM budget.

## 6. Out of scope (v1)
Notifications mirroring, Bluetooth/Wi-Fi toggles, clipboard manager, multi-user sync, macOS/Linux.
(Keep architecture open so a new tab can be added by implementing one interface — see architecture.)

## 7. Inspiration
- macOS Control Center & Dynamic Island (shape, glass, motion)
- https://hitodama.in/ (the user's reference app). **Agent:** if screenshots exist in
  `docs/inspiration/`, study them before Phase 2 and align layout/spacing/feel with them while
  keeping the tokens in `03-DESIGN-SYSTEM.md`. Do not copy logos, names or assets.
