OHM Bench 1.1.0: games, a year of history, the desktop, smart cooling and several PCs. Most of what the roadmap planned as 1.1 to 1.5 arrives in one release: Game lab, a long sensor history with a timeline, the PC doctor, desktop widgets and a sensor panel, a customisable overview with styles, multi-sensor fan curves with a curve tuner, a cooling score and thermal map, and other PCs and your phone.

## Download

- **OpenHardwareMonitor.exe**: Windows 10 and 11, x64. One self-contained file with no installer and no .NET runtime to install. The file keeps its old name, so updates and Start with Windows keep working.
- **OpenHardwareMonitor-win-x64.zip**: the same executable with its licence files.
- **OpenHardwareMonitor-win-arm64-experimental.zip**: Windows on ARM. Untested.
- **SHA256SUMS.txt**: checksums for the files above.
- **SHA256SUMS.txt.sig**: the signature of SHA256SUMS.txt (ECDSA P-256, see docs/code-signing.md).

From 1.0.1, choose **Install** under Settings › Updates, or let automatic updates install it: 1.0.1 checks the signature before it installs anything. From 0.15.0 to 1.0.0 the same works with the checksum check. From 0.12.0, 0.13.0 or 0.14.0 the same works, but the window can look frozen for a minute while the download runs; wait, it restarts by itself. From an older version, download the exe once and run it: the newer copy takes over Start with Windows.

Your settings, fan curves, alert rules, lighting profiles and everything learned (cooling health, energy, drive wear, network data, throttling log, test history) are kept. A desktop gadget you had becomes a desktop widget with the same sensors. To be extra safe, save a backup first under Settings › Data and backup › Back up.

The executable is not code-signed yet, so SmartScreen may say "Windows protected your PC"; choose **More info**, then **Run anyway**. Settings › Trust and privacy shows the SHA-256 of the running program, to compare with SHA256SUMS.txt.

## New in 1.1.0

### Games
- **Game lab** (⋯ › Game lab, the overview's "Playing" chip, or the Game lab module while a game runs): frame rate, frame times, 1 % and 0.1 % lows measured from Windows' own graphics events, the PresentMon method, with nothing injected into games. Needs OHM Bench to run as administrator.
- **Game sessions** per game, kept for two years: time played, average and lows, temperatures, power, energy, cost and frames per watt, with a chart of each session and a **bottleneck hint** (graphics card, processor, heat or power limit) with its evidence.
- The frame rate and 1 % low as the first line of the **in-game overlay** (RivaTuner Statistics Server), and an optional **game fan profile** that switches, for example, to Performance while a game runs and back to Silent at the desktop.

### History and diagnosis
- **Long sensor history:** the important sensors kept for 7, 30, 90 or 365 days (about 11 MB a year, with a storage limit), shown as 7 d, 30 d, 90 d and 1 y on the history page, with **same-load comparisons** against a week, a month and a year ago.
- **Timeline** (⋯ › Timeline): BIOS, microcode, driver, Windows and hardware changes (detected by themselves), tests, maintenance and problems on one line, and **What changed** in words, such as "the graphics card runs 5 °C warmer at the same load since the driver update", only with readings on several days before and after. **Unusual lately** on the Health page.
- **PC doctor** on the Health page: crashes, unexpected restarts and driver resets of the last 30 days with the readings just before them; power supply telemetry (USB power supplies) and rails (approximate, from the motherboard); and what changed after a BIOS or driver update. Patterns are correlations with a confidence, never proof.

### Smart cooling
- **Fan curves from several sensors** (up to eight), combined by the highest, the average or a weighting, with offsets and ramp times. A sensor that disappears is left out after a few seconds with a notice; with none left the fail-safe takes over.
- **Find the quietest curve** on a motherboard fan: a moderate processor stress test you start, the fan stepped down, a thermal model, and the quietest curve that holds your target temperature. Nothing changes until you apply it, and it can be undone.
- **Cooling efficiency score** (0 to 100) per part, with its evidence and confidence, and a **thermal map** of the PC (Health › Map).

### The desktop and the overview
- **Desktop widgets** replace the gadget: processor, graphics card, memory, drives, network, power and cost, or sensors you pick; three sizes, dark, light or no background, snapping, click-through (Ctrl+Alt+Shift+W) and hiding during full-screen games.
- **Sensor panel** for a small second screen, with four ready-made panels (Minimal, Gaming, Technical, Wide), a **panel designer** with live values, and `.ohmpanel` import and export. It never takes the focus from a game.
- **Customisable overview:** drag, hide and widen modules, favourite sensors, a layout per window width, and **display profiles** (Standard, Gaming, Troubleshooting, Everyday, Small screen).
- **Styles:** Bench, Minimal, Professional and Ultra Dark (true black for OLED), with seven accent colours.

### Several PCs and your phone
- **PCs on your network** (⋯ menu): every PC running OHM Bench at home on one page, each paired once with a code. Announcing and finding PCs on the network are separate switches, both off by default.
- **Pair a phone** by QR code; the web dashboard can be installed as an app.
- **Phone notifications** through ntfy, Discord, Home Assistant or a webhook, with an optional daily or weekly summary; rate limited, secrets encrypted for your Windows account, no user name in messages.
- **CO₂ estimate** of the electricity used, from yearly averages per country, or the hourly figure if you allow that download (docs/co2.md).

### Health, Check my PC and the PC doctor
- **Reliability score** (0 to 100) in Check my PC, on the Health page and in the PC health report: cooling, drives, stability, power, throttling and changes over time, always with what it rests on and what was not measured. With less than a week of readings or fewer than three measured parts it says "not enough data yet".
- **Fan wear:** each fan's speed at the same setting over weeks; fans that turn slower, faster, or stop while asked to turn.
- **Check my PC** now also uses the long history's findings, fan wear and cooling efficiency, one item per issue.
- **The PC doctor reads the long history** (up to a year), so older crashes get the readings from just before them, and BIOS or driver updates are compared over the weeks around them.

### Languages
- **OHM Bench speaks Estonian, Polish and German** (Settings › General › Language; English stays the default). Texts were written to read naturally, with each language's usual terms, plural forms, number and date formats. Adding a language is one file (docs/translation.md).

### More
- **Drive activity:** how busy each drive is and its read and write speed, like Task Manager, without administrator rights; on the overview, the Disk widget and the sensor panel.
- **The curve tuner works on NVIDIA graphics card fans**, never letting a zero-RPM fan stop, with a moderate graphics test or your own game as the load.
- **What is supported on this PC** (⋯ menu, Trust and privacy): every part, verified on a real PC or only recognised, what it reads, and what needs PawnIO.
- Phone notifications: choose the hour of the daily or weekly summary.

### Smaller changes
- The ⋯ menu is grouped (go to, view, reports, care, help), with Check my PC first and a switch for the sensor panel.
- Settings has 17 categories: the sensor panel sits next to the desktop widgets (Widgets and sensor panel), and Game lab has its own.
- The overview header keeps the PC power readout, Check my PC and the status chips apart at every window width.
- The Game lab and PCs pages work with the keyboard: Tab reaches the lists, the arrow keys choose, Enter opens, and the menu key opens a PC's menu.

## Not yet tested

Almost everything new in 1.1.0 is covered by automated tests and was checked as off-screen renders in every style, light and dark, at several window widths. Very little of it has run on real hardware yet:

- **Game lab** has not measured a real game. The event session was started on the test PC without administrator rights (it reports that it needs them, as intended); frame rates, lows and the present mode have not been compared with PresentMon or CapFrameX, and the graphics kernel path for Vulkan and OpenGL is unverified.
- **Multi-sensor curves and the curve tuner** (motherboard and graphics card fans) ran only against simulated fans and temperatures, not on real fans. **Drive activity** was read on the test PC without administrator rights, but not yet compared with Task Manager.
- **The translations** were written to read naturally but have not yet been reviewed by native speakers; please report awkward texts.
- **Desktop widgets and the sensor panel** were rendered and exercised off-screen; dragging, snapping, click-through, several monitors, display scaling and a real second screen are untested.
- **The overview editor** (dragging modules) has not been tried with a mouse on screen.
- **PCs on your network, pairing and the phone dashboard** have not been tried with two real PCs or a real phone; the QR code is tested against an independent decoder.
- **Phone notifications** have not been sent to real ntfy, Discord or Home Assistant services, and the hourly CO₂ source has not been called from the application.
- **Long history and the timeline** read the test PC's BIOS, microcode, drivers and drives, but have not yet run for weeks; the **PC doctor** read the test PC's Windows logs, but no real crash or USB power supply was tested.
- The **cooling efficiency score** uses rough reference ranges that are not yet checked against real PCs.
- As before: AMD processors, Radeon and Intel GPUs, boards other than the test PC's, embedded controllers, laptop batteries and USB devices are covered by tests but have not run on real hardware. The wall power figure is an estimate unless calibrated or read from a power supply that measures itself.

If something reads wrong, use **Report a problem** in the ⋯ menu, or open an issue with the output of `tools/SensorDump`. To help verify your hardware, use ⋯ › Help verify your hardware.

The README has full details and the verification status; the [roadmap](https://github.com/babuskaruska/openhardwaremonitor-2026/blob/master/ROADMAP.md) says what comes next.
