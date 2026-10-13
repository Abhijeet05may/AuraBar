# Design v2 — "Frosted Glass + Dewdrop notch" (REPLACES the v1 look)

> **Agent:** the user rejected the v1 UI (flat slate panel + left icon rail). The PNGs in this folder are
> the new visual target. Match them closely. Where this file conflicts with `03-DESIGN-SYSTEM.md`,
> **this file wins** — update `Themes/Tokens.xaml` and `03-DESIGN-SYSTEM.md` to these values first.
> `mockup-source.html` contains the exact CSS values used for the images.

| Image | Tab |
|---|---|
| `00-notch.png` | Dewdrop notch — all states |
| `01-folders.png` | Folders |
| `02-chat.png` | Ask (Gemini chat) |
| `03-media.png` | Media |
| `04-speed.png` | Speed test |
| `05-system.png` | System monitor |
| `06-style.png` | Wallpaper & theme |
| `07-power.png` | Power |

The title text, the black annotation boxes and the fake taskbar are **not** part of the app.

## What changed vs v1
1. **Left rail removed** → a floating **segmented tab capsule** at top-left of the panel. Inactive tabs
   show only the icon; the active tab shows icon + label on a lighter pill, icon stroked with the accent gradient.
   Right side of the header: two round icon buttons (Search, Settings).
2. **Real glass**: panel = DesktopAcrylic, tint `#181A22` at ~58%, 1 px stroke white 12%, top inner highlight
   white 8%, radius **26**, large soft shadow. The wallpaper colours must visibly show through.
3. **Dewdrop notch** (replaces the floating pill — see `00-notch.png` for every state). It is glued to the
   **top edge of the screen** (y = 0), centred, like a phone's waterdrop camera notch:
   - Shape: flat top merged with the screen edge → **concave shoulders** (quadratic curve, radius 12–20)
     flaring out into the screen edge → straight sides → **fully round bottom** (radius = height − shoulder).
   - Fill `#050507` (opaque, no glass), soft drop shadow. Content never wraps (single line).
   - States and sizes (content width × height, shoulder):
     | State | Size | Content |
     |---|---|---|
     | Idle | 36 × 32, s 12 | small accent-gradient dot |
     | Idle + clock (setting) | 86 × 30, s 12 | `HH:mm` + dot |
     | Media playing | 290 × 40, s 18 | round art 22, "Title · Artist", 4 animated bars, time |
     | Hover while playing | 360 × 58, s 20 | art 38 rounded 10, title/artist/app, thin progress, prev/pause/next |
     | Answer ready | 270 × 38, s 18 | sparkle avatar, "Answer ready", hotkey hint; violet glow + one pulse |
     | Shutdown timer | 210 × 38, s 18 | red power icon, "Shut down in", red countdown |
   - Width/height morph between states with a spring (~280 ms). Click → panel opens 14 px below it.
   - **WinUI implementation**: a borderless, always-on-top, tool-window, **transparent** window positioned at
     the top of the monitor's work area (not the taskbar area). Draw the shape with a XAML `Path`
     (`PathGeometry`: line, `QuadraticBezierSegment` shoulders, `ArcSegment` bottom corners) or a Composition
     `CompositionPathGeometry` so it can animate. Make the window transparent via `WS_EX_LAYERED` +
     `DwmExtendFrameIntoClientArea` / `TransparentTintBackdrop`-style approach; hit-test only the drop
     (`SetWindowRgn` or region updates on resize) so clicks next to it reach the desktop.
4. **Tiles with hierarchy** (not identical cards): radius 16, fill white 7%, stroke white 7%, padding 16.
   Highlighted/hovered tile = white 12%. Sizes differ per tab (see images).
5. **Accent gradient** violet `#8B7CFF` → cyan `#5EE1F0`, used only for: active tab icon, progress bars,
   gauge arc, sparklines, send button, selected chips, primary buttons.
6. Chips and segmented controls are fully rounded capsules.
7. Panel size **860 × 560** epx, padding 16/20/20, gap between tiles 12.

## Tokens (update Tokens.xaml)
| Token | Value |
|---|---|
| Glass tint | `#181A22` @ 58% |
| Tile | `#FFFFFF` @ 7% · hover/selected @ 12% |
| Stroke | `#FFFFFF` @ 12% (panel) · @ 7% (tiles) |
| Text primary / secondary / tertiary | `#F4F5F7` / `#EBEBF5` @ 62% / @ 38% |
| Accent / Accent 2 | `#8B7CFF` / `#5EE1F0` |
| Good / Warn / Danger | `#4ADE80` / `#FBBF24` / `#FF6B6B` |
| Radius S / M / L / pill | 10 / 16 / 26 / 999 |
| Font | Segoe UI Variable (Display for numbers ≥ 26 px), tabular numbers for all stats |
| Sizes | big stat 34–58 semibold, title 15 semibold, body 13–14, caption 12, micro 11.5 |
| Icons | Segoe Fluent Icons, 17 px in tab bar, 1.8 stroke look |

Light theme: same layout; tint `#F6F6FA` @ 70%, tile `#FFFFFF` @ 65%, stroke black 6%, text `#1D1D1F`.

## Per-tab notes
- **Folders**: 4-column tiles (168 tall). Tinted rounded-square folder icon (colour @ 13%), count top-right,
  name + path bottom-left. Hover → Terminal / Copy path mini buttons replace the count. Last tile dashed
  "Pin a folder". Footer row: Quick chips (Desktop, Downloads, Documents) + hint text.
- **Ask**: user bubble right, accent-tinted, radius 18/18/6/18. Assistant: gradient sparkle avatar + tile bubble
  radius 6/18/18/18 with Markdown, source chips, copy/regenerate icons. Composer = dark capsule at bottom
  with "Search web" (on = accent chip), Image, New chat, model name caption, round gradient send button.
- **Media**: big left tile whose background is the album art, heavily blurred (~60 px) at ~40% opacity.
  App chip (Spotify green dot), output device caption, art 196 radius 18 with shadow, title 26 bold,
  white progress bar, white 60 px round play button. Right column: Volume tile, Other sessions list.
- **Speed**: left tile = 270° arc gauge, stroke 16, gradient + glow, huge number 58. Phase chip + Cancel.
  Right: 2×2 stat tiles, network tile, "Recent tests" bars (latest bar gradient).
- **System**: 3 stat tiles (CPU / Memory / GPU) with big % and edge-to-edge sparkline with 16% fill.
  "Top apps" tile: segmented CPU/Memory/GPU, rows = app icon 30, name + process count, gradient bar,
  %, memory; hovered row shows red outline "End task" chip.
- **Style**: wallpaper grid 3 columns 16:10 thumbnails, current = cyan outline + "Current" badge,
  monitor chips, fit segmented, shuffle chip. Right: Windows mode preview cards (Light/Dark) + auto switch
  toggle, accent swatches (circles, selected = white ring), Bing image toggle.
- **Power**: 3×2 tiles, each with 58 px icon circle inside an 80 px ring track. While holding, the ring fills
  (red for shut down) and the tile tints red with caption "Keep holding…". Bottom bar: "Shut down later" chips + Start timer.

## Motion (unchanged principles)
Panel grows out of the island (scale 0.96 → 1 from top-centre + fade, 320 ms spring-ish). Active tab pill
slides between tabs (220 ms). Island bars animate only while media is playing.
