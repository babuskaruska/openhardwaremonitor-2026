# Bench — the design language of OHM Bench

OHM Bench is a measuring instrument. The interface should feel like
a good piece of lab equipment or an instrument cluster: it is quiet until
something matters, every number is easy to read at a glance, and the detail is
there when you lean in. We call the language **Bench**, after the workbench
instruments (multimeters, oscilloscopes, bench supplies) it borrows from.

## Where it comes from

These are the references and what we took from each. Nothing is copied; each
one taught a principle.

| Reference | What we kept |
|---|---|
| Dieter Rams / Braun (ET66 calculator, T3 radio) | Less but better. One signal colour on a neutral body. Controls look like what they do. |
| Bench instruments (Fluke and Keysight meters, scopes) | Readings dominate, labels are tiny uppercase captions, ranges and limits are drawn as scales with tick marks. |
| Car instrument clusters and avionics primary flight displays | Thin, large numerals; a red zone on a scale instead of a warning dialog; motion only for things that move in reality. |
| F1 telemetry graphics | Dense rows of tabular data, delta colouring, sparklines with a "now" marker. |
| Teenage Engineering (OP-1, TX-6) | Numbered functions, condensed caps labels, a playful but strict grid. |
| Nothing OS | Monochrome surfaces where colour is an event, not decoration. |
| watchOS complications | A reading must work at a glance: one number, one unit, one caption. |
| High-end audio gear (segmented VU and LED meters) | Segmented meters that read as hardware, not as web progress bars. |

## Principles

1. **Data first.** The reading is the largest thing on screen. Chrome (frames,
   buttons, labels) recedes in weight and colour.
2. **Colour means state.** Surfaces and controls are neutral (ink on paper,
   or light ink on graphite). Colour appears only to say something: nominal
   (signal mint), warm (amber), hot (red), recording (red dot).
3. **Simple on top, deep underneath.** Every module has one headline reading
   for anyone. A Details sheet opens in place with every specification an
   enthusiast wants (limits, IDs, firmware, per-core values).
4. **Structure from a ruled grid.** Modules sit in a rack separated by
   hairlines, not floating cards with soft shadows. Elevation is reserved for
   things that really float (menus, popups).
5. **Motion explains change.** Numbers roll like an odometer when they change,
   meters fill segment by segment, new content draws in. Nothing loops or
   bounces for decoration. Motion stops entirely when the window is hidden,
   when Windows animations are off, or when the app setting is off.
6. **Calm at idle.** A steady reading repaints only its own pixels; an idle
   window costs almost no CPU.

## Colour roles

All colours live in `GUI/Modern/ThemePalette.cs` and reach pages through
`GUI/Modern/Theme.cs`. Names are roles, not hues. The table is the Bench style
with the Teal accent; styles and accents below change some of the values.

| Role | Light ("Paper") | Dark ("Graphite") | Use |
|---|---|---|---|
| `Background` | `#F2F1ED` | `#0E0F11` | Window ground, title bar |
| `Surface` | `#FAFAF8` | `#16171A` | Modules, dialogs |
| `SurfaceHover` | `#F5F4F0` | `#1B1C20` | Hovered module or row |
| `SurfaceSunken` | `#E7E5DF` | `#212327` | Meter tracks, chips, pressed |
| `Border` (hairline) | `#DEDBD3` | `#26282D` | Module frames, rules |
| `BorderStrong` | `#C6C2B8` | `#3A3C42` | Hovered frames, scale ticks |
| `Text` (ink) | `#141414` | `#ECEBE7` | Readings, titles |
| `TextSecondary` | `#5E5C57` | `#A3A29C` | Body, values in lists |
| `TextTertiary` | `#6E6B66` | `#86857F` | Captions, units, axis labels |
| `Accent` (ink) | `#141414` | `#ECEBE7` | Interactive: primary buttons, toggles, selection, focus |
| `OnAccent` | `#FFFFFF` | `#0E0F11` | Text on an accent fill |
| `Signal` | `#0E816B` | `#4FD1B5` | Nominal data: sparklines, meters, "ok" dots |
| `Warm` | `#A26100` | `#F2B33D` | Approaching a limit |
| `Hot` | `#D7261E` | `#FF5A4E` | At or over a limit, recording |

Rules: never put two state colours next to each other without a label; never
use a state colour for a control that has no state; text on Signal/Warm/Hot
uses `OnAccent`. Every text colour, captions and state colours included,
keeps a contrast of at least 4.5:1 (WCAG AA) on `Surface`, and the text
colours on `Background` too, because captions are small. The interactive colour is ink, so in this app a coloured
thing is always a reading, never a button. `ThemeContrastTests` computes these
ratios for every style, accent and colour mode.

## Styles, accents and profiles

On top of light, dark or the Windows setting, Settings › Appearance offers a
**style** and an **accent**. Both are token sets in `ThemePalette`, chosen once
at start (`Theme.Configure`, from `Program.ReadColorMode`), so a page never
asks which is active and never hardcodes a colour or a gap.

| Style | What changes |
|---|---|
| Bench (default) | The table above. |
| Minimal | Fewer borders, more air: modules stand off the ground by tone and the hairline fades; page margin 32, gutter 16, module padding 20. |
| Professional | Denser: every font at 92 % (`Theme.TypeScale`), page margin 16, gutter 8, module padding 12, firmer rules so dense rows stay apart. |
| Ultra Dark | True black ground (`#000000`), modules `#0A0A0B`, ink slightly below white so it does not smear on OLED; always dark. |

The **accent** is the hue of nominal readings (`Signal`): Teal (default),
Blue, Violet, Amber, Rose, Green or Graphite. Controls stay ink, and Warm and
Hot keep their meaning in every accent: with Amber, Warm moves to orange so
nominal, warm and hot remain three different things; Rose sits well away from
Hot's red. Every accent is dark enough on paper and light enough on graphite
for 4.5:1.

A **display profile** is a ready overview layout plus a style and an accent:
Gaming (graphics, processor and the frame rate first; Ultra Dark, Violet),
Troubleshooting (every module open; Professional), Everyday (temperatures,
load, power, storage; Minimal), Small screen (compact strips with large
figures) and Standard. Profiles are data in `GUI/Modern/OverviewLayout.cs`.

## The overview layout

The rack's order, visibility and width come from a layout kept per window
width (narrow, medium, wide: one, two, three or more columns). Edit layout
(the ⋯ menu, a module's right-click menu, or Settings › Appearance) shows
every module with a dashed frame and a grip; drag one and a dashed
placeholder glides to where it would land. A module's buttons hide it (it
stays dimmed while editing) or make it wide (two columns). The favourite
sensors module shows readings people pick; modules of other features (Game
lab) take a slot that appears only while their data exists. A hidden module
costs nothing per update.

## Typography

| Token | Family | Size (pt @96 dpi) | Use |
|---|---|---|---|
| Display | Bahnschrift SemiLight | 34 | Hero reading of a module |
| Figure | Bahnschrift | 13 | Secondary readings |
| Figure small | Bahnschrift | 10 | Table values, spec sheet values |
| Caption | Bahnschrift SemiBold SemiCondensed, UPPERCASE | 7.5 | Labels above readings, column heads, tab numbers |
| Title | Segoe UI Variable Text Semibold | 10.5 | Module and dialog titles |
| Body | Segoe UI Variable Text | 9.5 | Sentences, descriptions, menus |
| Heading | Segoe UI Variable Display Semibold | 17 | Page titles |
| Mono | Cascadia Mono (Consolas fallback) | 9 | Identifiers: microcode, PCI IDs, serials |

Bahnschrift is Windows' DIN: the typeface of signage and instruments, shipped
with every Windows since 10. Its digits are proportional, so changing readings
are drawn in **fixed digit cells** (the odometer) and table values are
right-aligned; numbers never shift sideways while they update.

## Spacing and grid

* Base unit 4 px (logical, scaled by DPI). Allowed steps: 4, 8, 12, 16, 24, 32.
* Page margins 24. Module gutter 12 (a rack is tight). Module padding 16.
* Rows in lists: 32 tall at 100 %, caption-to-reading gap 4.
* Radii: modules and dialogs 6, controls 5, meters and chips 2. Nothing pill
  shaped except toggles and the record dot.

## Elevation

Level 0 is the page ground. Level 1 (modules, dialogs) is a flat surface with a
1 px hairline; there is **no drop shadow** on anything inside the window. Hover
is shown by a tone step and a stronger hairline. Level 2 (menus, tooltips,
popups) uses the system shadow and rounded corners.

## Iconography

Line icons on a 16 px grid, 1.5 px stroke, square caps, no fills except a
single accent dot (`GUI/Modern/ModernIcons.cs`). Hardware is labelled with a
caption code (CPU, GPU, RAM, MB, SSD) in a hairline box rather than a picture:
codes scale, read instantly and match the instrument vocabulary. No emoji.

## Motion

Defined in `GUI/Modern/Animator.cs` (`Motion` constants and `Easing`).

| Token | Duration | Curve | Use |
|---|---|---|---|
| Micro | 120 ms | OutCubic | Hover, press |
| Short | 320 ms | Spring (slightly under-damped, one small settle) | Toggles, segmented controls, tab indicator |
| Medium | 320 ms | OutCubic | Odometer roll, meter segments, value glide |
| Page | 300 ms | OutQuint | Page transition: outgoing view recedes (scale 0.985, fade), incoming slides 24 px |
| Long | 560 ms | OutQuint | Entrance, sparkline draw-in |
| Stagger | 45 ms per item | | Modules entering a page |

* The odometer rolls only the digits that change; each digit cell slides one
  step with a short motion blur fade.
* Meters light segment by segment toward the new value.
* Recording pulses the red dot at 1 Hz (opacity, not size).
* An alert chip pulses three times when it appears, then stays still.
* Every animation snaps to its end when motion is disabled, and the frame
  clock stops when nothing moves or the window is minimised or hidden.

## Data visualisation

* **Sparkline:** 1.25 px line in the state colour, no area fill, a 3 px "now"
  dot, a faint min/max band. Vertical range never smaller than the sensor's
  noise floor (8 °C, 20 %), so jitter is not drawn as drama.
* **Segmented meter:** fixed count of segments (2 px gaps), lit in the state
  colour, unlit in `SurfaceSunken`. A meter with a limit shows the limit as a
  tick and the zone past it tinted Hot.
* **Scale:** a hero temperature with a known limit (TjMax) shows a thin scale
  under the number with ticks every 10 °C and the hot zone from limit-10.
* **Charts (History):** hairline grid, captions in Caption type, crosshair with
  a readout, series colours from the neutral-to-signal ramp, never rainbow.
* Units are always shown, in TextTertiary, at a smaller size than the number.

## Do

* Lead with the number. One hero per module.
* Use captions in uppercase Bahnschrift for labels; sentences in Segoe.
* Put enthusiast data in Details sheets, grouped and labelled.
* Keep keyboard paths: Ctrl+1..8 for pages (shown as numbers in the bar),
  Escape to go back or close a dialog, Enter to open a module, Space for its
  Details, F10 for the ⋯ menu, the menu key (Shift+F10) for a sensor's menu.
  Tab stops only where something can be done,
  in reading order, with a visible focus ring.
* Cache fonts, brushes, paths and bitmaps; repaint only what changed.

## Don't

* No gradient washes, no purple/blue gradients, no glass or blur.
* No drop shadows on modules, no "rounded card with soft shadow" grids.
* No emoji, no centered hero marketing text, no decorative illustrations.
* No colour for decoration, no colour on buttons other than ink.
* No animation while hidden, no looping motion except the recording dot.

## Adding a page (for example Lighting)

1. Add the tab name to `NavigationBar.Tabs` in `MainForm.Pages.cs` and the page
   control to `pages`; the bar numbers tabs automatically and Ctrl+N follows.
2. Build the page from `PageHeader` (title, one-line summary), modules drawn on
   `Theme.Surface` with a `Theme.Border` hairline and radius `Theme.RadiusModule`,
   and the shared controls in `GUI/Modern/Controls.cs` (`ModernButton`,
   `ToggleSwitch`, `SegmentedControl`, `ModernSlider`).
3. Use `Theme.CaptionFont`/`FigureFont` helpers for text, `Theme.Signal/Warm/Hot`
   only for state. A colour swatch for lighting is content, so it may show any
   colour; the chrome around it stays neutral.
4. Respect `Animator.Enabled` and `Animator.IsOnScreen`, and call
   `Theme.ApplyScrollbars` on any scrollable control.

## Adding a drill-in page (sensor history, Game lab, PCs)

A page that is not a tab opens over the current page and goes back to it.

1. Open it with `ViewTransition.Switch(CurrentView, page, true)`
   (`MainForm.Pages.cs`), so a drill-in opened from another drill-in replaces
   it instead of showing beside it; add its `Visible…Page` to `CurrentView`.
2. Back sits 16 px from the top in a 34 px row, outlined, labelled with the
   page it returns to; Esc and Alt+Left do the same (a `Process…Key` in
   `MainForm.ProcessCmdKey`). The title follows 14 px below.
3. A painted list must work with the keyboard: Tab reaches it, the arrow keys,
   Home and End choose, Enter opens, the menu key opens the item's menu, and
   the chosen row has the focus ring (`RowKeys.cs`).
4. Put the entry in the ⋯ menu's first group (go to) and, if it has settings,
   a section in the category where people would look for it.

## The overview header

From the left: the PC name, the system line and the status chips (access or
alerts, cooling, playing); from the right: the PC power readout and Check my
PC. Chips never run under the readout: the cooling chip shortens to
"Cooling", then pushes Check my PC out; the playing chip gives way first.
Check my PC and Game lab are also in the ⋯ menu, so nothing is lost on a narrow
window.
