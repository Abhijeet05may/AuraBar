# Design v3 — "Notch Panel" (CURRENT — overrides v1 `03-DESIGN-SYSTEM.md` and `design-v2/`)

> **Agent:** this is the visual target. Match the PNGs in this folder closely. Exact CSS values used for
> the images are in `mockup-source.html`. The big title bottom-left, the black annotation boxes and the
> fake taskbar in the images are **not** part of the app. `design-v2/` is obsolete — ignore it.

| Image | Tab / state |
|---|---|
| `00-notch.png` | Closed notch — all 8 states |
| `01-controls.png` | Controls (NEW) |
| `02-today.png` | Today (NEW) |
| `03-ask.png` | Ask = Gemini chat (was "Chat") |
| `04-folders.png` | Folders |
| `05-stats.png` | Stats = System monitor + Speed test merged |
| `06-clipboard.png` | Clipboard (NEW) |
| `07-apps.png` | Apps launcher (NEW) |
| `08-wallpaper.png` | Wallpaper + theme + accent (was "Style") |
| `09-power.png` | Power |

Media control now lives in **Controls** (media card) and the **notch** — there is no separate Media tab.

## 1. The core idea: the notch IS the panel
- Closed: a small black **dewdrop notch** glued to the top edge of the screen (states in `00-notch.png`).
- Opened: the **same black shape grows** downward and sideways into the panel. The panel keeps the notch's
  geometry: flat top merged with the screen edge, **concave shoulders** (radius 26) flaring into the edge,
  straight sides, rounded bottom corners (radius 30). There is no gap between screen edge and panel.
- Open/close animation: width + height morph from notch size to panel size (spring, ~320 ms), content fades
  in after 120 ms. Switching tabs animates the panel **height** to the new tab's height (each tab has its own
  height, see §4) — width stays the same unless noted.
- Fill: solid near-black `#0A0A0B` (no acrylic — this is what makes it feel like hardware). Big soft shadow.

## 2. Tab bar
Centered text labels, no icons: `Controls · Today · Ask · Folders · Stats · Clipboard · Apps · Wallpaper · Power`.
13 px semibold, inactive = text 58%. Active = pill `rgba(230,184,105,.16)` with text `#F3CF8C`.
The active pill slides between tabs (220 ms). `Ctrl+1…9` switch tabs, `Ctrl+Tab` next.
A gear icon for Settings appears only on hover at the far right of the tab row (keep it subtle).

## 3. Tokens (replace Themes/Tokens.xaml)
| Token | Value |
|---|---|
| Panel | `#0A0A0B` |
| Tile / Tile-2 / Tile-3 | `#161618` / `#1E1E21` / `#26262A` |
| Stroke | white 6% |
| Text 1 / 2 / 3 | `#F5F3EF` / same @ 58% / @ 36% |
| **Accent (amber)** | `#E6B869` · light `#F3CF8C` · dark tint `#3A2F1C` · text-on-accent `#2A1F0B` |
| Green / Violet / Blue / Red / Pink | `#8FD67E` / `#C9A2F5` / `#7CB8F5` / `#FF6F61` / `#F07FB0` |
| Radius | tile 18 · button 12 · chip/pill 999 · small 8 |
| Spacing | panel padding 12 top / 22 sides / 22 bottom · tile gap 10 · tile padding 16 |
| Type | Segoe UI Variable (Display for big numbers). Weights: 600 labels, 700 titles, 800 numbers. Tabular numbers for all stats/times. |
| Sizes | huge clock 54 · big stat 22–26 · title 14 · body 13–13.5 · caption 12 · micro 11.5 |
| Icons | Segoe Fluent Icons, 15–17 px, outline style |

**ON state = solid amber fill with dark text** (toggles, selected chips, primary buttons, today's date).
OFF = Tile color with light text. Accent swatches (Wallpaper tab) swap amber for blue/green/pink/violet.

Light theme: panel `#F4F2EE`, tiles `#FFFFFF`, text `#1C1A17`; accent unchanged.

## 4. Per-tab layout & height (width = content width without shoulders)
| Tab | W × H | Layout |
|---|---|---|
| Controls | 900 × 404 | 3×2 toggle tiles (66 h; split tiles have a chevron section), 2 sliders (volume, brightness; amber fill = value), media card (art 64, title, source, controls, progress, "N more playing") |
| Today | 980 × 424 | col 1: stacked clock (HH / three dots / mm) + weather; col 2: week strip with event dots + next event, focus-timer (ring + presets + pause/reset); col 3: to-do list + add field |
| Ask | 900 × 470 | messages (user = amber-tint bubble right, AI = tile bubble left with sparkle avatar, source chips), quick-prompt chips, composer (Web toggle, image, mic, model name, amber send) |
| Folders | 900 × 368 | 4-col tiles 122 h: tinted folder icon, name, path, count; hover → Terminal / VS Code / Copy path; dashed "Pin a folder"; Quick chips row |
| Stats | 960 × 500 | 3 ring tiles (CPU amber, GPU violet, RAM green) + chips + 2-min sparkline; right column: Top apps (CPU/RAM/GPU switch, bars) + Internet speed card; bottom row: Disk, Network, Up for |
| Clipboard | 940 × 470 | search + type filters; left list grouped Pinned/Today/Yesterday; right preview with metadata + Paste / Pin / Ask AI; shortcut hints footer |
| Apps | 860 × 580 | search field (focused, amber border), snippet chips, results grouped Top hit / Apps / Files & folders, last row "Ask AI about …" |
| Wallpaper | 1000 × 420 | source chips (Recent / My folders / Bing daily), monitor chip, slanted carousel (center card 300×176 with amber outline + "Current"), bottom row: fit segmented, shuffle, Theme (Light/Dark/Auto), accent swatches |
| Power | 940 × 256 | 6 tiles in a row (Lock click; others hold 1 s with red ring progress), "Shut down later" bar with chips + Start timer |

## 5. Notch states (closed) — see `00-notch.png`
| State | Size (content w × h, shoulder) |
|---|---|
| Idle | 36 × 32, 12 — amber dot |
| Idle + clock | 86 × 30, 12 |
| Media playing | 290 × 40, 18 — art, title · artist, amber bars, time |
| Hover while playing | 280 × 60, 20 — art 38, title, source, progress, prev/pause/next |
| Focus timer | 200 × 38, 18 — mini ring + "Focus" + countdown |
| Answer ready | 250 × 38, 18 — amber glow + single pulse |
| Copied | 170 × 36, 16 — shown 1.2 s after a copy (setting) |
| Shutdown timer | 210 × 38, 18 — red |
Priority when several apply: Shutdown timer > Answer ready > Copied (transient) > Focus timer > Media > Idle.

## 6. WinUI implementation notes
- One borderless, always-on-top, tool-window, **transparent** window at the top of the monitor work area,
  sized to the largest panel; draw the shape with a Composition `CompositionPathGeometry` / `ShapeVisual`
  (animatable) or XAML `Path`. Update the window region (`SetWindowRgn`) or use `WM_NCHITTEST` so only the
  black shape receives clicks — the transparent area must pass clicks to the desktop.
- Collapsed notch and panel are the **same window and the same path**, animated — never two windows.
- Respect "reduce motion": cross-fade instead of morphing.
