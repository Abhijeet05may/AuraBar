# 03 — Design System (UI source of truth)

> **Superseded by design v3 — read `docs/design-v3/DESIGN-V3.md` first.** The shell and
> `Themes/Tokens.xaml` already follow v3: the notch and the panel are one window and one shape,
> the tab bar is nine centred text labels, the surface is solid near-black (`#0A0A0B`, no acrylic)
> and the accent is amber (`#E6B869`). Everything below describes the v2 look and remains only as
> a reference for the tab pages that have not been rebuilt yet (Ask, Folders, Wallpaper, Power,
> Settings); where it disagrees with DESIGN-V3, v3 wins.

## v2 reference — "Frosted Glass + Dewdrop notch"

> This document was updated to design v2. The visual target is the set of images in
> `docs/design-v2/` (`DESIGN-V2.md` + `00…07-*.png`); if this file and those images ever
> disagree, the images win and this file must be corrected.
> **Every value below lives in `Themes/Tokens.xaml`** (accents in `Themes/Accents/*.xaml`) and is
> referenced via `{StaticResource}` / `{ThemeResource}`. Pages never hardcode visual values.

## 1. Look & feel principles
1. **Real glass** — the panel is DesktopAcrylic with a light tint; the wallpaper's colours must
   visibly show through. A 1 px stroke and a top inner highlight give it an edge.
2. **A dewdrop notch** — a near-black drop hangs from the top screen edge, like a phone's camera notch;
   the panel opens just below it.
3. **Tiles with hierarchy** — content sits in rounded tiles of different sizes, not a uniform card grid.
4. **One accent gradient** (violet → cyan), used sparingly: active tab icon, progress bars, gauge arc,
   sparklines, send button, selected chips, primary buttons.
5. **Capsules** — tabs, chips, segmented controls and buttons are fully rounded.
6. **Motion with purpose** — everything that appears scales/fades in; nothing pops.

## 2. Layout
```
═════════════════════════╮           ╭═════════════════════════  ← top edge of the screen
                         ╰╮    ●    ╭╯   ← notch: hangs from the edge (idle 36 × 32)
                          ╰─────────╯
                               14 gap
╭──────────────────────────── 860 × 560 ────────────────────────────╮
│ ╭──────────────────────────────╮                        ( ⌕ ) ( ⚙ ) │  ← top bar
│ │ [▣ Folders] ◯  ♪  ◔  ▦  ◕  ⏻ │                                    │
│ ╰──────────────────────────────╯                                    │
│                              16 gap                                 │
│  ╭───────────╮ ╭───────────╮ ╭───────────╮ ╭───────────╮            │
│  │   tile    │ │   tile    │ │   tile    │ │   tile    │  12 gap    │
│  ╰───────────╯ ╰───────────╯ ╰───────────╯ ╰───────────╯            │
╰─────────────────────────────────────────────────────────────────────╯
   panel padding: 16 top, 20 left/right/bottom
```
- **No left rail and no title text.** The active tab's label inside the capsule is the title.
- **Tab capsule** (top-left): well `black 25%`, stroke `white 7%`, padding 4, gap 2. Each tab is 34 high,
  min-width 38, padding 0 10, icon 17. Inactive = icon only, secondary text colour. Active = icon + label
  (13 semibold) on a `white 14%` thumb, icon painted with the accent gradient. The thumb slides between
  tabs (220 ms).
- **Header buttons** (top-right): Search and Settings, 34 px circles, tile fill, tile stroke, glyph 16, gap 6.
- **Notch** (`docs/design-v2/00-notch.png`): glued to the top of the work area (y = 0), centred.
  Flat top merged with the screen edge → concave shoulders (quadratic curve) → straight sides → round
  bottom (radius = height − shoulder, at most half the width). Fill `#050507`, opaque, the same in both
  themes; soft drop shadow. Content is one line, 12.5 semibold, gap 8, side padding 14.
  | State | Body w × h, shoulder | Content |
  |---|---|---|
  | Idle | 36 × 32, 12 | 8 px accent-gradient dot |
  | Idle + clock (setting) | 86 × 30, 12 | `HH:mm` + 6 px accent dot |
  | Media playing | 290 × 40, 18 | round art 22, "Title · Artist", 4 stepped bars, time |
  | Hover while playing | 360 × 58, 20 | art 38 (radius 10), title, "Artist · App", 3 px progress, prev / pause / next |
  | Answer ready | 270 × 38, 18 | gradient sparkle avatar 20, "Answer ready", hotkey hint; accent glow, one pulse |
  | Shutdown timer | 210 × 38, 18 | red power icon 14, "Shut down in", red countdown; click cancels |

  Priority when several apply: shutdown timer → answer ready → media → clock / idle. The drop morphs
  between sizes with a light spring (280 ms). While the panel is open the drop stays compact (no hover
  card), and the panel sits 14 below it.
  The window is transparent and clipped to the drop (plus 10 px for its shadow, 16 for the glow), so
  clicks beside it go to whatever is behind.
- **Panel**: radius 26, stroke `white 12%`, top inner highlight `white 8%`.

## 3. Tokens
### Colors (dark / light)
| Token | Dark | Light | Use |
|---|---|---|---|
| `Surface.Base` (glass tint) | `#181A22` @ 58% | `#F6F6FA` @ 70% | panel backdrop |
| `Surface.Tile` | `#FFFFFF` @ 7% | `#FFFFFF` @ 65% | tiles, chips, round buttons |
| `Surface.TileHover` | `#FFFFFF` @ 12% | `#FFFFFF` @ 85% | hovered / highlighted tile |
| `Surface.Well` | `#000000` @ 25% | `#000000` @ 6% | tab capsule, segmented control track |
| `Surface.Thumb` | `#FFFFFF` @ 14% | `#FFFFFF` @ 90% | selected tab / segment |
| `Surface.Highlight` | `#FFFFFF` @ 8% | `#FFFFFF` @ 60% | panel top inner highlight |
| `Stroke.Panel` | `#FFFFFF` @ 12% | `#000000` @ 10% | panel border |
| `Stroke.Subtle` | `#FFFFFF` @ 7% | `#000000` @ 6% | tile, chip, capsule border |
| `Text.Primary` | `#F4F5F7` | `#1D1D1F` | |
| `Text.Secondary` | `#EBEBF5` @ 62% | `#3C3C43` @ 62% | captions, inactive tabs |
| `Text.Tertiary` | `#EBEBF5` @ 38% | `#3C3C43` @ 38% | micro text, hints |
| `Status.Good` | `#4ADE80` | `#059669` | |
| `Status.Warn` | `#FBBF24` | `#D97706` | |
| `Status.Danger` | `#FF6B6B` | `#DC2626` | shut down, end task |
| `Notch.Fill` | `#050507` | same | the notch (opaque, not theme-dependent) |
| `Island.Base` | `#08090E` | same | toast and other always-dark surfaces |
| `Island.Stroke` | `#FFFFFF` @ 10% | same | their border |

> **Glass tint in code.** The 58% above is the mockup's plain CSS alpha. Windows acrylic has two knobs
> (`TintOpacity`, `LuminosityOpacity`) that do not map to it one-to-one, so `Tokens.xaml` uses
> `Surface.BaseTintOpacity` 0.74 and `Surface.BaseLuminosityOpacity` 0.86 — tuned by eye to look like the
> mockup over a dark wallpaper while staying readable over a bright one.

### Icons
Thin rounded line icons on a 24 × 24 grid with a 1.8 stroke — the exact paths of the v2 mockup, drawn
as vectors (`Controls/Icon.cs`, `IconPathStyle`). Not an icon font, so they look identical on Windows 10
and 11. Sizes: 17 in the tab capsule, 16 in round buttons, 14 in mini buttons, 13 in chips.

### Accent themes (Style tab)
| Name | Accent | Accent-2 (gradient end) |
|---|---|---|
| Aurora (default) | `#8B7CFF` | `#5EE1F0` |
| Sunset | `#FF7A59` | `#FF3D7F` |
| Mint | `#10B981` | `#A3E635` |
| Ocean | `#3B82F6` | `#06B6D4` |
| Mono | `#E5E5EA` (dark) / `#1D1D1F` (light) | same |
| System | Windows accent | lighter variant |

Each accent dictionary defines: `Accent.Brush`, `Accent2.Brush`, `Accent.GradientBrush`, `Accent.OnBrush`
(text on accent), `Accent.TintBrush` (accent @ 22% — selected chip fill) and `Accent.TintStrokeBrush`
(accent @ 50% — selected chip border).

### Typography (Segoe UI Variable; fallback Segoe UI)
Use the **Display** cut for numbers and titles of 26 px and up, and **tabular numerals** for every stat.
| Token | Size / weight | Use |
|---|---|---|
| `Type.Hero` | 58 / Semibold, tabular | speed gauge number |
| `Type.Display` | 34 / Semibold, tabular | big stats (CPU %, Mbps) |
| `Type.Headline` | 26 / Bold | media title |
| `Type.Title` | 15 / Semibold | tile headings |
| `Type.Body` | 14 / Regular | |
| `Type.BodyStrong` | 14 / Semibold | |
| `Type.Label` | 13 / Semibold, tabular | tabs, chips, buttons |
| `Type.Notch` / `Type.NotchQuiet` | 12.5 / Semibold · Medium + Text.Secondary, tabular | notch text · artist, time |
| `Type.Caption` | 12 / Regular, Text.Secondary | |
| `Type.Micro` | 11.5 / Regular, Text.Tertiary | hints, units |

### Spacing / radius
- Spacing scale: 4, 8, 12, 16, 20, 24, 32
- Panel padding 16 / 20 / 20 (top / sides / bottom); top bar → page gap 16; gap between tiles 12; tile padding 16
- Radius: `Radius.Small` 10, `Radius.Medium` 16 (tiles), `Radius.Large` 26 (panel)
- Capsules are fully rounded: `Radius.Capsule28/34/36/40/44` = exactly half the element's height.
  (XAML draws an ellipse, not a capsule, when given an oversized radius such as 999 — never use one.)

### Sizes
| Token | Value |
|---|---|
| Panel | 860 × 560 (Compact 720 × 480, Large 1000 × 640) |
| Notch | six states, see §2 (`Notch.*Width/Height/Shoulder`); 0 from the screen top; 14 above the panel |
| Tab | 34 high, min-width 38, icon 17 |
| Round button | 34 |
| Chip | 28 high · Button 36 high · Progress bar 6 high |
| Folder tile | 168 high |
| Media art | 196, radius 18 · Play button 60 |
| Power icon circle / ring | 58 / 80 |
| Gauge | 270° arc, stroke 16 |
| App icon (System) | 30 |

### Motion
| Token | Value | Use |
|---|---|---|
| `Motion.Fast` | 120 ms | hover, press |
| `Motion.Normal` | 220 ms | tab thumb slide, page enter |
| `Motion.Slow` | 320 ms | panel open |
| Panel close | 180 ms | |
| Easing | cubic-bezier(0.2, 0.9, 0.1, 1) ("spring-ish") | all |
- Panel open: grows out from under the notch — scale 0.96 → 1 from top-centre + fade + translateY −8 → 0. Close is the reverse.
- Tab switch: the thumb slides to the new tab; the page fades and slides 12 px in the direction of travel.
- Notch: width, height and shoulders morph together (`Notch.MorphMs` 280, light spring, ~2% overshoot);
  the incoming content fades in. Its bars step (4 poses a second) only while media is playing.
- Use **Composition animations** — they run on the compositor thread. Respect `UISettings.AnimationsEnabled`.

## 4. Components
| Component | Spec |
|---|---|
| **Tile** | Radius.Medium, Surface.Tile, Stroke.Subtle 1 px, padding 16; hovered/selected → Surface.TileHover |
| **Tab capsule** | see §2 |
| **Round icon button** | 34 circle, Surface.Tile + Stroke.Subtle, glyph 16 secondary; hover → TileHover + primary glyph; tooltip + automation name required |
| **Chip** | height 28, capsule, Surface.Tile + Stroke.Subtle, 12 px text secondary; selected → Accent.Tint fill, Accent.TintStroke border, primary text |
| **Segmented control** | capsule well (Surface.Well), padding 3; segment 28 high; selected → Surface.Thumb |
| **Primary button** | height 36, capsule, accent gradient fill, Accent.On text 13 semibold |
| **Progress bar** | height 6, capsule, track white 8%, fill accent gradient (Media seek bar: white) |
| **Gauge** (Speed) | 270° arc, stroke 16, accent gradient with glow, Type.Hero number in the centre |
| **Sparkline** (System) | edge-to-edge in its tile, 1.5 px accent line, 16% area fill |
| **App row** (System) | icon 30, name + process count, gradient bar, %, memory; hover → red-outline "End task" chip |
| **Hold-to-confirm tile** (Power) | 58 icon circle inside an 80 ring track; holding fills the ring (danger colour for shut down) and tints the tile, caption "Keep holding…"; release early cancels |
| **Chat bubbles** | user: accent-tinted, right, radius 18/18/6/18 · assistant: gradient sparkle avatar + tile bubble, radius 6/18/18/18 |
| **Composer** (Chat) | dark capsule at the bottom: chips, model caption, round gradient send button |
| **Inline toast** | bottom-centre in the panel, capsule, auto-dismiss 3 s |
| **Empty state** | glyph 40 (Text.Tertiary) + one line + primary action, centred in a tile |

## 5. Per-tab layout notes
See `docs/design-v2/DESIGN-V2.md` § "Per-tab notes" and the matching image for each tab.

## 6. Accessibility
- Contrast ≥ 4.5:1 for text on tiles in both themes.
- All icon-only buttons: `AutomationProperties.Name` + `ToolTipService.ToolTip`.
- Full keyboard: focus visuals on, tab order logical, `Esc` closes the panel, `Ctrl+1…7` switch tabs.
- Honour "reduce animations" and High Contrast (fall back to system brushes).
