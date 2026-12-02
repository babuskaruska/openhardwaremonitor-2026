# User guide

How each part of OHM Bench works: games, recording, fans, lighting, widgets, alerts, energy, health, tests, history and problem reports.

[Back to the README](../README.md)

## Game lab: FPS and 1 % lows

<img src="images/gamelab-dark.png" alt="Game lab: the game being played with its frame rate, 1 % and 0.1 % lows, frame time and average, a frame time graph, a bottleneck hint, the table of games and the sessions of one game" width="900">

Open it from ⋯ › **Game lab**, from the **Playing · 92 FPS** chip on the
overview, or from the Game lab module that appears on the overview while a
game runs (the **Gaming** display profile puts it right after the graphics
card).

- **How it measures:** a Windows event session (Event Tracing for Windows) on
  the DXGI, Direct3D 9 and graphics kernel providers, the method PresentMon
  uses. Nothing is injected into the game. It needs OHM Bench to run as administrator; without it the page says so.
- **What counts as a game:** a full-screen or borderless window that draws at
  least 20 frames a second, or a program you list. Browsers and video players
  never count; Settings › Game lab has *Always games* and *Never games*.
  At the desktop it costs a foreground-window check once a second.
- **The figures:** frame rate now, average (frames over time), **1 % and
  0.1 % lows** (1000 divided by the 99th and 99.9th percentile frame time, as
  PresentMon's percentile and CapFrameX's P1), frame time, stability, frames
  per watt of the PC and of the graphics card, energy and cost (with a price
  on the Energy page), and the presentation (flip model, exclusive full
  screen, V-Sync).
- **Sessions** are kept per game for two years in `game-sessions.json`: time
  played, averages and lows, temperatures, power and throttling, with a chart
  of each session.
- **Bottleneck hints** name what most likely held the frame rate back
  (graphics card bound, processor bound, heat or a power limit) with the
  evidence and a confidence; they are hints, not verdicts.
- **Overlay and fans:** the first line of the RivaTuner overlay shows
  `FPS 92  1% 61  10.9ms`, and a game fan profile can switch, for example,
  to Performance 30 seconds after a game starts and back to Silent after it
  ends (Settings › Game lab, off by default, needs fan control).

## Recording a benchmark

Press **Record** in the top bar (or Ctrl+Shift+R, or **Start recording** in the
tray menu), run Cinebench, a game or anything else, then press **Stop**. By
default the minimum and maximum values are reset when a recording starts, so
the peaks belong to that run (Settings › Recording). Ctrl+R resets them at
any time, as does **Reset minimum and maximum** in the tray menu.

Stopping writes three files to `Documents\OpenHardwareMonitor\Recordings`,
shows a short summary and puts the report on the clipboard, ready to paste
into an AI assistant:
- **The report (`.md`)**:
  - a summary in plain words, for example "the CPU ran at 100 % load but
    stayed below PL1" or "the GPU spent most of the run at its power limit";
  - the processor's power configuration (PL1, PL2, tau, TDP, IccMax, TjMax)
    with the microcode and BIOS versions;
  - key results with minimum, average, 95th percentile, maximum and the
    values under load, and when each peak happened;
  - how long each limit held the hardware back;
  - plain observations, for example thermal headroom or time spent at PL1
    and PL2;
  - questions for the assistant about throttling, cooling, undervolting,
    power limits, overclocking and fan curves;
  - every sensor's statistics.
- **All samples (`.csv`)**, one row per update, for a spreadsheet.
- **The analysis (`.json`)**, the same results for scripts.

On 13th and 14th generation Intel Core desktop processors the report reminds
the assistant not to suggest raising core voltage, and it notes whether
Intel's Vmin shift microcode fixes (up to 0x12F) are loaded. A recording stops
by itself after 20,000 samples (about 5.5 hours at one per second), and a
recording in progress is saved when the application closes.

## Fan control

Everything is on the **Fans** page. Each fan card shows the fan's speed and a
choice of **Automatic** (the motherboard or graphics driver decides),
**Fixed speed** or **Curve**.

**Fan control switch.** To try fan control and turn it off again, use the
**Fan control** switch at the top of the Fans page (also under Settings › Fans
and in the tray icon's Fan profile menu). When it is off, Open Hardware
Monitor never changes a fan speed: every fan it was driving goes back to
automatic control at once, and saved fixed speeds, curves, profiles and
detection are not applied, even after a restart. Your settings are kept;
turning the switch on applies the active profile again.

**Experimental fan control.** Fan control has been checked on real hardware
only on the ITE IT8689E motherboard chip and NVIDIA graphics cards. Fans on any
other chip, AMD graphics cards and the NZXT Kraken are marked *experimental* on
the Fans page and stay on automatic until you turn on **Settings › Fan control ›
Experimental fan control** (it asks first). A wrong register on an unchecked
chip could stop a fan or hold it at one speed, so watch the speeds after each
change. Turning the setting off hands those fans back to automatic at once.

**Detect and calibrate.** OHM Bench can find out which speed
sensor belongs to which fan output and how slowly each motherboard fan can
turn. It asks first, because fan speeds change for a short time:
- **Detect speed sensor** drives the output to a clearly different speed and
  watches which speed sensor follows. Graphics card fans only get this step;
  their driver decides how slowly they turn.
- **Detect and calibrate** then steps a motherboard fan down 5 % at a time.
  If the fan stops, it finds the lowest speed that starts it again. A fan stays
  stopped for at most about 6 seconds.
- **Detect and calibrate all** does every fan in turn.

Detection stops at once and hands the fan back to automatic control if you
choose **Cancel**, if any CPU or GPU temperature passes 80 °C, if a reading goes
missing, if a stopped fan does not restart, after 4 minutes on one fan, or when
the application closes. It does not start above 75 °C. Afterwards, curves and
fixed speeds never go below the speed that keeps the fan turning.

**Curve editor.** Choosing **Curve** opens the editor inside the card. Drag a
point, double-click to add one, and right-click or press Delete to remove one;
the arrow keys move the selected point. Any temperature sensor can be the
source. A marker shows the current temperature and the resulting speed, and a
shaded band marks speeds too slow to keep the fan turning.

**Several sensors.** A curve can follow up to eight sensors, each with its own
points, an offset and a weight: a case fan can react to the processor, the
graphics card and an NVMe drive at once. The fan takes the highest of their
speeds (or the average, or a weighted mix); an offset and ramp-up and
ramp-down times are under **Options**. A sensor that disappears holds its last
speed for a few seconds and is then left out, with a notice; if none is left,
the fail-safe below takes over.

**Find the quietest curve.** On a motherboard fan's card, **Find quietest
curve** measures how the processor's temperature follows the fan at a steady
load: it starts a moderate processor stress test (about 25 minutes), steps the
fan down from full speed, fits a thermal model and proposes the quietest curve
that holds your target temperature with a margin. Nothing is applied until
you choose **Apply curve**, and the previous curve can be restored. The run
stops at once and hands the fan back if a temperature runs away. Graphics
card fans are not tuned.

**Profiles.** Silent, Balanced and Performance each hold a setting for every
fan. Switch profiles at the top of the Fans page or from the tray icon's
**Fan profile** menu. **Save current settings as…** stores the current fan
setup in a profile; a profile that was never saved starts from defaults based
on calibration.

How curves behave:

- **Interpolation:** the duty cycle is interpolated linearly between the
  points you enter.

- **Hysteresis:** 3 °C by default, so a fan does not hunt up and down around a
  point.
- **Clamping:** the duty is always kept inside the range the hardware reports
  as valid, so a curve can never stop a fan the hardware does not allow to stop.
- **Fail-safe:** if no source of a curve reports for 5 seconds, processor,
  pump and case fans go to full speed and graphics card fans go back to the
  driver, until a reading returns (see [docs/fan-safety.md](fan-safety.md)).
- **On exit, including after a crash**, every fan a curve was driving is
  handed back to automatic control.
- Choosing **Automatic** or **Fixed speed** for the fan removes the curve.

For NVIDIA GPUs, OHM Bench returns the fans to automatic control on
exit only if it changed them during that session. That way it does not
override another utility, such as MSI Afterburner, that is managing the fans.

## RGB lighting

The **Lighting** page sets the RGB lighting of motherboards, memory, graphics
cards, fans, LED strips, keyboards, mice and other peripherals. It talks to
[OpenRGB](https://openrgb.org), which supports most RGB hardware, through
OpenRGB's SDK server, so OHM Bench itself adds no driver.

Setting up:
1. Install OpenRGB (free and open source) and start it.
2. In OpenRGB, open **SDK Server** and choose **Start Server**. Open Hardware
   Monitor finds it on this PC, port 6742; another address can be set under
   Settings › Lighting › OpenRGB address.
3. Turn on **Control lighting** on the Lighting page or under Settings ›
   Lighting. It is off by default: until you turn it on, nothing is ever sent
   to a lighting device and the page shows previews only.

Using it:
- Pick an effect for **All devices**, or click a device to give it its own.
  Changes apply at once, and every device has a live preview of its LEDs.
- Effects: Off, Static, Breathing, Colour cycle, Rainbow, and two that
  follow your hardware: **Temperature** picks a colour from a gradient as a
  sensor moves between two values (35 to 85 °C by default), and **Load**
  fills the LEDs like a meter. Each takes any sensor and one of three
  gradients (ice to fire, green to red, aurora). Speed and brightness are
  adjustable.
- **Profiles** save every device's effect under a name.
- **When lighting control ends** (Settings › Lighting) chooses what happens
  when you turn control off or exit: keep the colours, turn the LEDs off, or
  hand each device back to the effect it ran before.

Windows Dynamic Lighting devices are set up in Windows Settings; Settings ›
Lighting has a shortcut there. OHM Bench does not control them
yet, because Windows lets only packaged apps drive them in the background.

## Desktop widgets and the sensor panel

<img src="images/sensor-panel.png" alt="Gaming sensor panel for a 1280 × 800 screen: processor and graphics card temperature gauges, clocks, power and a graphics load graph" width="720">

**Desktop widgets** (Settings › Widgets and sensor panel, or ⋯ › Show desktop
widgets) replace the gadget of earlier versions, whose sensors carry over.
Each widget is a card for the processor, graphics card, memory, drives,
network, power and cost, or sensors you pick, in three sizes, dark, light or
without a background. Widgets live on the desktop under your windows, or on
top; they snap to each other and to the screen edges, remember their place
per monitor setup, can let clicks through (**Ctrl+Alt+Shift+W** toggles it),
and hide while a game runs full screen.

**Sensor panel** fills a small second screen (for example a 7" 1024 × 600
display, a 1280 × 800 screen or a 1920 × 480 bar) with readings. Choose one
of four ready-made panels (Minimal, Gaming, Technical, Wide) or make your own
in the **panel designer**: drag readings, gauges, graphs, images and clocks
onto a canvas with live values, with undo, alignment and colour thresholds.
Panels are shared as `.ohmpanel` files, which are checked strictly on import.
The panel never takes the focus from a game. Try it in a window first
(Settings › Widgets and sensor panel › Choose the screen).

## Overview layout, styles and display profiles

<img src="images/styles.png" alt="The overview in four styles: Bench, Minimal, Professional and Ultra Dark" width="900">

- **Edit layout** (⋯ › Edit overview layout): drag modules into place, hide
  them, make one span two columns, and pin favourite sensors into a module of
  their own. Each window width (narrow, medium, wide) keeps its own layout.
- **Display profiles** (⋯ › Display profile): **Standard**, **Gaming**
  (graphics and processor first, the Game lab module while a game runs, Ultra
  Dark with a violet accent), **Troubleshooting** (every module open, densely
  set), **Everyday** (temperatures, load, power and storage) and **Small
  screen** (compact strips with big figures).
- **Styles** (Settings › Appearance): **Bench**, hairline modules on paper or
  graphite; **Minimal**, fewer lines and more room; **Professional**, denser
  with smaller type; **Ultra Dark**, a true black ground for OLED screens.
  **Accents**: teal, blue, violet, amber, rose, green and graphite. The
  accent colours normal readings; warm and hot keep their colours. Styles and
  accents apply at the next start.

## Export for AI

**Export for AI** (the button in the top bar, Ctrl+E, Settings → Diagnostics
and about, or the tray menu) saves a diagnostics snapshot in one click. It
writes two files to `Documents\OpenHardwareMonitor\Diagnostics`:
`OHM-diagnostics-<date>-<time>.md` and `.json`. The Markdown is copied to the
clipboard, ready to paste into an AI assistant, and Explorer opens with the
file selected.

The snapshot contains:
- Windows version, uptime, how long OHM Bench has been running,
  and the sensor access tier.
- Every sensor with its current value, its minimum and maximum since the app
  started, and statistics from its history.
- **Findings**: rule-based checks with a severity and a plain explanation, for
  example:
  - CPU temperatures close to TjMax, and hot GPUs or drives;
  - NVMe wear, low spare capacity and media errors;
  - voltage rails outside ±5 %, a weak CMOS battery;
  - fans stopped while hot, full memory or drives;
  - missing sensor access.
- The recent alert log.
- The full technical report as an appendix.

Without the GUI:

```bash
dotnet run --project tools/SensorDump/SensorDump.csproj -c Release -- --export <folder> --seconds 10
```

## Alerts

**Settings › Alerts** turns alerts and their Windows notifications on or off,
rule by rule. A condition has to last for the time shown before it alerts.
After an alert, the same rule stays quiet for 15 minutes unless it becomes
critical, and it clears only once the reading is back past the limit by a
margin.

| Rule | Alerts when | Lasting |
|---|---|---|
| Processor near its temperature limit | a core comes within 15 °C of its TjMax | 30 s |
| Graphics card hot | the GPU core reaches 83 °C (critical at 90 °C) | 30 s |
| Drive hot | a drive reaches 70 °C | 60 s |
| Fan stopped while hot | a fan that has been turning stops while its hardware is above 60 °C | 30 s |
| New drive media errors | the error count rises above the last value seen | at once |
| SSD spare capacity low | the available spare falls below 20 % or below the drive's own warning threshold | at once |
| Supply voltage out of range | a supply rail is more than 5 % off its nominal voltage | 10 s |
| CMOS battery low | the battery reads below 2.8 V | 60 s |

Existing media errors do not alert on every start; only new ones do. **Custom
rules** (Settings › Alerts › Custom rules) watch any sensor above or below a
value for a chosen time. While an alert is active, the overview's status chip
shows it; click the chip for the recent alerts. Export for AI includes the last
100 alerts.

## Energy and electricity cost

<img src="images/energy-dark.png" alt="Energy page: wall power now with its breakdown, cost tiles, hourly energy bars with the exchange price line, and a price chart for today and tomorrow with the cheapest three hours marked" width="900">

*The Energy page with sample data and Estonian exchange prices.*

The **Energy** page (Ctrl+5) and the **PC POWER** readout at the top of the
overview show what the whole PC draws from the wall, and what that costs.

How the figure is made:
- the processor's and each graphics card's **own power sensors** (with Base
  tier, without full sensor access, the processor's power is estimated from
  its load, and the page says so);
- an estimate for the **rest of the PC**: motherboard and chipset, memory
  modules, drives and fans, from what was detected (or a fixed figure you set);
- the **power supply's losses**, from its efficiency (88 % by default, a little
  worse at light load), and a **monitor** if you add its watts;
- **exact with a wall meter**: plug the PC into a plug-in energy meter once,
  choose *Calibrate with a wall meter…* and type what it shows; every figure
  follows from then on;
- a **power supply that measures itself** (Corsair HXi/RMi, MSI MEG Ai1300P) is
  read directly, and the page says *Measured by PSU*.

What it shows:
- **now**: watts with the last five minutes, the split between processor,
  graphics card, rest and losses, and the cost of an hour like this;
- **today, this month** (with where the month is heading), **all time**;
- **energy use** per hour (last 48 hours), per day or per month, split by part,
  with the exchange price drawn over the hours;
- **good to know**: what idling around the clock costs a month, what an hour
  of gaming costs, what sleeping instead of idling overnight would save,
  typical idle and heavy draw, this month against last month.

Electricity prices (Settings › Energy):
- **None**: energy only;
- **Fixed**: one price per kWh;
- **Day and night**: two prices, the night hours, and weekends as night if your
  contract says so;
- **Exchange price**: the day-ahead price for your bidding area, from
  [Elering](https://dashboard.elering.ee) (Estonia, Latvia, Lithuania, Finland)
  or [Energy-Charts](https://www.energy-charts.info) (about 35 other European
  areas), in 15-minute or hourly steps, plus your seller's margin and network
  fee per kWh, plus VAT (the area's usual rate by default). Today's and
  tomorrow's prices are drawn as a chart, and the **cheapest three hours** are
  named: a good time for a long render, a game download or a backup. Exchange
  prices are in euros.

Each hour remembers the price it was used at, so changing the price later does
not rewrite past costs; energy counted before any price was set is priced once
one is. Energy is counted while OHM Bench runs, in
`energy-history.json` in the data folder (hours for 400 days, then days; under
1 MB a year). Only the exchange price mode uses the network, to download the
public price list once or twice a day; nothing about the PC is sent.

The figures are also ordinary sensors under **This PC** (*PC power (wall)*,
*CPU*, *GPU*, *Rest*, *Power supply losses*, energy *Today* and *Total*), so
the tray icon, desktop widgets, the sensor panel, logging, the in-game overlay, Prometheus
(`ohm_pc_power_watts`, `ohm_energy_kwh_total`) and MQTT can show them. In Home
Assistant the energy sensors are published as kWh with `total_increasing`, so
they can be added to the **Energy dashboard**. The full report is at
`GET /api/v1/energy`.

## Cooling health

<img src="images/health-dark.png" alt="Health page: the processor and graphics card modules with a cooling efficiency badge, a table of temperatures above room per load band against the first week, and a weekly chart against the baseline" width="900">

*The Health page with simulated months of data: a graphics card whose thermal paste is drying out.*

OHM Bench usually runs all day, so it can remember how warm your
PC runs and notice when that changes. The **Health** page (between Fans and
Energy, Ctrl+4) shows one module per part: the processor, the graphics card
(core and hot spot), each drive, the motherboard's power stage (VRM) and
chipset, and memory modules with a sensor.

What it learns:
- **Per load band.** Every part's readings are sorted into Idle, Light,
  Medium and Heavy load, so a gaming evening is never compared with a quiet
  afternoon.
- **Steady state only.** Only minutes when the load and temperature have
  settled count; warm-up, spikes and the minutes after a game are left out.
- **Above room temperature.** Temperatures are measured against a motherboard
  sensor that follows the room (for example System 1), so summer and winter
  do not look like a cooling change. Under medium and heavy load the
  processor and graphics card are also compared per watt, so a heavier game
  is not mistaken for worse cooling. Boards without such a sensor compare the
  parts with each other's idle temperatures instead, with wider margins; the
  page says so.
- **The first week is the baseline.** A day counts once a band has 20 minutes
  of steady use (10 for medium and heavy). After 7 such days, the last 7 days
  of use (within a month) are compared with the baseline. Heavy load only
  appears after a game or a benchmark.
- **A new baseline after cleaning.** **I cleaned / repasted it: set new
  baseline** on a module (or for all parts at the bottom of the page, or in
  Settings › Cooling health) starts a new baseline from the next day. The
  history is kept: the trend marks the day, and the module shows what the
  cleaning changed once a few days are learned.

What the verdicts mean:
- **Learning**: fewer than 7 days so far; the page shows how far each band
  is.
- **Good**: as cool as in the baseline, or cooler.
- **Watch**: a moderate change on at least 3 of the recent days, for example
  idle 4 °C warmer above room temperature, 8 % more heat per watt under load,
  a fan turning 15 % faster for the same temperature, or a hot spot gap 5 °C
  wider. Worth keeping an eye on.
- **Worse**: a clear change, for example idle 7 °C warmer above room
  temperature, 15 % more heat per watt, or a hot spot gap 10 °C wider. A
  Windows notification says so, at most once a week per part (Settings ›
  Alerts › Cooling got worse); clicking it opens the part on the Health page,
  and the overview shows a small "Cooling: CPU worse" chip.

Each module shows the main change, a table of the four bands (baseline, now,
change), up to two sentences with the numbers and the usual causes, and a
weekly trend over the months with the baseline and every new start marked.
**Details** adds °C per watt, fan speeds, days and steady hours per band, and
which sensors were used.

The thresholds were tuned on simulated months of use (seasons, weather,
changing games, fan curves, sleep and clock changes, and slowly or suddenly
failing coolers), not yet on many real PCs over many months. Reports of false
alarms, or of problems it missed, are welcome.

Data: daily statistics in `cooling-history.json` in the data folder
(`%LOCALAPPDATA%\OpenHardwareMonitor`, or `OHM_DATA_DIR`), about 2 MB a year,
kept for two years. Nothing leaves the PC. Settings › Cooling health turns
learning off (what was learned is kept) or deletes everything learned. Export
for AI includes a Cooling health section, and the web server offers the
report at `/api/v1/cooling`.

### Cooling efficiency and the thermal map

<img src="images/thermal-map-dark.png" alt="Thermal map: a schematic PC with the processor, graphics card, memory, two NVMe drives, chipset, power stage, SATA drive and power supply, each coloured by its temperature against its own limits, with fan speeds and a parts list" width="900">

Each health module shows a **cooling efficiency score** from 0 to 100: how
far above the room a part runs at heavy load for its power, against
reference ranges for its class (a desktop processor, a high-end graphics card
and so on). It needs at least an hour of heavy load over two days; until then
it says it is still learning. The room comes from a room sensor if there is
one, else from the idle readings of the same day, else an assumed 24 °C, and
the confidence says which. The evidence and what could improve the score are
in the module's details.

**Health › Map** draws the PC as a schematic: processor, graphics card,
memory, drives, chipset, power stage and power supply, each coloured against
its own limits, with the fans and their speeds. Positions are typical, not
your exact board, and fan directions are assumed.

### Drives, throttling and network data

Three more things the app learns in the background, each in its own small file
in the data folder. Nothing leaves the PC; Settings turns each off.

- **Drive wear forecast** (Health page › Drives): one row a day per SSD with its
  lifetime writes and health counters (`drive-wear.json`). It learns how much
  you write a day over 30 and 90 days and says, for example, "At your pace of
  38 GB a day, this drive's rated endurance lasts about 41 more years." The
  forecast uses the drive's own wear indicator: measured on this drive once the
  indicator has moved twice while the app watched, else its lifetime writes
  against the percentage used, else a typical endurance for its capacity
  (labelled as typical). New media errors are Worse; spare blocks near the
  drive's limit, an old error count or a worn indicator are worth watching;
  unsafe shutdowns and heat slowdowns of the drive are noted.
- **Throttling log** (Health page › Throttling): every time the processor or
  graphics card is held back, from the limit flags the drivers report (Intel
  thermal, PL1/PL2 and PROCHOT; AMD PPT, TDC, EDC and thermal; NVIDIA power,
  thermal and hardware slowdown), with its length, peak temperature and power,
  and the program in front when it started (`throttle-log.json`, 90 days or
  5000 episodes). "Today: CPU power-limited 4 min (PL1) during 'game.exe'".
  Export for AI includes it, and heat throttling becomes a finding.
- **Network data usage** (the overview's network module, Settings › Network
  data usage): downloads and uploads per adapter per day, across restarts and
  reboots (`network-usage.json`); today, this month (or billing cycle) and the
  last 30 days, with an optional monthly data cap that alerts at 80 % and 100 %.

## Stability tests and benchmarks

<img src="images/test-dark.png" alt="Test page during a core-by-core run: a ring of minute ticks around the elapsed time, verified work a second, one error on core 7, a grid of 20 cores with core 7 marked failed, and live temperature, power and clock charts" width="900">

*The Test page with simulated data: a core-by-core run that found an unstable P-core.*

The **Test** page (Ctrl+6) checks whether your PC is stable, the way an
overclocker or a repair shop would. The stability tests are *experimental*:
so far they have only passed on a healthy PC and have not yet caught a real
fault, and their certificates say so.


- **Processor**: every core runs verified math with the widest instructions
  it has (AVX2 or AVX-512), at Small, Medium or Extreme intensity.
- **Core by core**: one core at a time at its highest boost clock, to find
  the single core an undervolt or Curve Optimizer offset is too aggressive for.
- **Memory**: most of the free memory, filled and checked with patterns.
- **Graphics card**: verified compute and video memory.
- **Power**: processor and graphics card together, for the power supply and
  the cooling.

Every result is checked, so a test reports a wrong result instead of only
getting hot. Safety limits (just above the processor's own thermal limit,
which it is built to run at, a few degrees under the graphics card's, a
stopped fan, a power problem) stop a run by itself, and Stop or Esc stops it
any time; the rest of the app stays usable while it runs. The result says in
plain words what happened and what to do, for example "P-core 7 returned a
wrong result after 14 min", and names possible causes without calling a part
faulty after a single run. A passed 30- or 60-minute run earns a
**certificate**: an image and a web page with the system, the run and its
peaks, and a checksum that shows whether the file was edited.

The same page has **benchmarks** of about a minute (processor on one and all
cores, memory bandwidth and latency, the graphics card) with every earlier
run as a trend, so a score that drops after a few months points to cooling
or a setting; **storage speed** (sequential and random reads and writes on a
temporary file); and a **test history** with the BIOS version and memory
speed of each run, so "first pass since the BIOS changed" is easy to see.

<img src="images/certificate-dark.png" alt="Stability certificate: Processor stability, passed 60 minutes of verified math at Extreme intensity, with the computer, processor, graphics card, memory, motherboard, BIOS and Windows, the errors, verified work, peak temperature, power, clock and fan speed, a temperature trace and a SHA-256 checksum" width="720">

*A certificate made from sample data. Choose Verify on the Test page, or open
the web page, to check that nothing was changed.*

What has been checked on real hardware so far: short runs (8 to 15 seconds)
of every test on an i7-14700KF, RTX 3070, DDR4-3200 and a Samsung 990 PRO.
A full 30- or 60-minute run on real hardware, and a real Windows hardware
error, have not been seen yet.

## Sensor history

Every sensor keeps 24 hours of readings. Open a sensor's history by clicking the
trend line on an overview card, by double-clicking a sensor on the Sensors page
(or right-click › Show history), or from ⋯ › Sensor history.

The history page shows 10 minutes, 1 hour, 6 hours or 24 hours: the range of
readings, the average, the lowest and highest values with the times they
happened, and the exact value under the pointer. **Compare** overlays a second
sensor of the same kind. Gaps mark times when OHM Bench was not
running.

History is saved every 10 minutes as well as on exit, so a crash during a long
run loses at most the last 10 minutes. A full day for 200 busy sensors takes
about 6 MB in the settings file.

Longer ranges (7 days, 30 days, 90 days and a year) come from the long
history: see the next section.

## Long history and the timeline

<img src="images/timeline-dark.png" alt="Timeline with what changed: the graphics card runs 5.1 °C warmer at the same load since a driver update, the processor's all-core score is 8 % lower since a BIOS update, and the processor ran warmer than usual at light load in the last day" width="900">

**Long history.** The important sensors (processor and graphics card
temperature, power and load, drive temperatures, fan speeds and the PC's
power) are kept for 7, 30, 90 or 365 days (a year by default) in compact
files in the `history` folder: every sample for a day, one-minute
summaries for 30 days and 15-minute summaries for the rest. A year takes
about 11 MB, and a storage limit (200 MB by default) removes the oldest
first. Add or remove a sensor with **Record long-term** under its history
chart; Settings › Logging and recording › Long sensor history sets the
period, interval and limit.

The history page then offers **7 d, 30 d, 90 d and 1 y**, and **Same load,
compared with the past**: each load band now against a week, a month and a
year ago, from steady minutes only.

**Timeline** (⋯ › Timeline, or the Readings | Timeline switch on the history
page): BIOS, microcode, graphics driver, Windows and hardware changes (a new
graphics card, memory or drive is detected by itself), stability tests and
benchmarks, maintenance, Windows hardware errors and crashes on one line,
filtered by Changes, Problems, Tests and Care. **What changed** turns the
history into sentences such as "the graphics card runs 5 °C warmer at the
same load since the driver update on 9 Nov", only when there are readings on
several days before and after at the same load, always with the figures and
the limits. **Unusual lately** (also on the Health page) compares the last day
with the 30 days before at the same load. Nothing here raises an alert.

## PC doctor: crashes, power supply, BIOS and drivers

On the Health page, below the cooling modules:

- **Crashes and restarts:** blue screens with their stop code, unexpected
  restarts, display driver resets and disk errors of the last 30 days from the
  Windows logs, each with the temperatures, load and power just before it
  (when OHM Bench was running then) and the program in front. A pattern shared by several crashes (for example
  all under heavy graphics load above 450 W) is named with a confidence, never
  as proof.
- **Power supply:** for power supplies that report over USB (Corsair HXi/RMi,
  MSI MEG Ai1300P) the load, efficiency, temperature and fan; otherwise the
  +12 V, +5 V and +3.3 V rails from the motherboard, marked approximate. Rails
  alone never make the power supply "faulty".
- **BIOS and driver changes:** each change is recorded with the load-band
  readings before it, and a few days later compared at the same load, with
  benchmark results where there are any.

These findings also go into the PC health report.

## Long runs and problem reports

- **Updates:** once a day, OHM Bench checks GitHub for a newer
  release and shows a notification. Unless you turn on automatic updates,
  nothing is installed until you choose **Install** under Settings ›
  Updates. Install then:
  1. downloads the release's `SHA256SUMS.txt` and checks its signature
     (`SHA256SUMS.txt.sig`) against the OHM Bench key built into the
     application; a release after 1.0.1 without a valid signature is not
     installed;
  2. downloads the new `OpenHardwareMonitor.exe` and checks it against
     `SHA256SUMS.txt`;
  3. replaces the running copy in the same place, and restarts.

  Shortcuts therefore keep starting the new version. Settings › Updates also
  has **Check now**, **Release page** and **Skip this version**.
- **Start with Windows** as administrator starts a copy of OHM Bench in
  `C:\Program Files\OHM Bench`, a folder only administrators can change.
  Turning the option on makes that copy from the running program, but only
  after checking it against the release's signed `SHA256SUMS.txt` (this needs
  a connection to GitHub once; a development build cannot be used). When a
  newer version runs, it refreshes the copy the same way. Turning the option
  off removes the copy again (a copy installed by setup for all users is
  kept). Without administrator rights the option uses the Run key and starts
  the program where it is. Uninstalling with setup offers to turn the option
  off as well; that asks for administrator rights once.
- **Automatic updates** (Settings › Updates › Install updates automatically,
  off by default): a new release is downloaded and checked in the
  background, then installed at a quiet moment, when OHM Bench
  exits or at the next start before any window opens. A recording or fan
  detection in progress is never interrupted. It is off by default because
  replacing a program that runs as administrator should be your choice; the
  same signature check applies, and it is repeated just before installing
  (from the signed list kept with the download, without a connection).
- **Crash reports:** an unexpected error is written to
  `%LOCALAPPDATA%\OpenHardwareMonitor\Crashes` before anything is shown. The
  report says what the application was doing (page, last sensor update,
  fan control, recording, active alerts). A dialog then offers to open the
  report, copy it or report it on GitHub, and, when the error did not break
  the application, to **Keep running**. The newest 20 reports are kept.
- **Errors that are not crashes:** if one part fails, for example a sensor,
  a fan curve, an alert rule or the lighting, that part is logged and skipped
  and everything else keeps updating.
- **Application log:** `%LOCALAPPDATA%\OpenHardwareMonitor\Logs\app.log` records
  starts and stops, the access tier, sensor errors, web server failures and fan
  fail-safe events. It is capped at 1 MB, with one previous file kept.
- **Report a problem** (Settings › Diagnostics and about, or ⋯) saves an Export
  for AI snapshot, copies it to the clipboard, shows it in Explorer and opens a
  new GitHub issue with the version, Windows version and access tier filled in.
  Nothing is sent until you submit the issue.

Crash reports, the log and issue links replace your user name, computer name and
profile folder with placeholders.
