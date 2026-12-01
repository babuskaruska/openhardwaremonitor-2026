<p align="center"><img src="docs/images/logo.png" alt="OHM Bench logo: a processor with a live sensor reading" width="96" height="96"></p>

<h1 align="center">OHM Bench</h1>

<p align="center">
  <b>OHM Bench (formerly Open Hardware Monitor 2026): free open-source hardware monitor, FPS counter, stress test and energy cost tool for Windows.</b><br>
  For Windows 11 and 10.
  It shows Intel and AMD Ryzen CPU temperatures, power and limits (PL1/PL2, PPT/TDC/EDC),
  NVIDIA, AMD Radeon and Intel GPUs, fan speeds and voltages on 400+ motherboards, memory
  and NVMe drive health, network and battery. It measures game frame rates and 1 % lows
  without injecting anything, keeps a year of sensor history with a timeline of driver,
  BIOS and hardware changes, explains crashes, and runs CPU, memory, GPU and power
  stability tests with certificates. It shows what the whole PC draws from the wall and
  what it costs to run (fixed, day/night or Nord Pool exchange prices), controls fans with
  multi-sensor curves and a curve tuner, puts desktop widgets and a sensor panel on your
  screens, watches the other PCs at home, and uses no WinRing0 driver.
</p>

<p align="center">
  <a href="https://github.com/babuskaruska/openhardwaremonitor-2026/releases/latest"><img alt="Latest release" src="https://img.shields.io/github/v/release/babuskaruska/openhardwaremonitor-2026?label=download&color=2f81f7"></a>
  <a href="https://github.com/babuskaruska/openhardwaremonitor-2026/releases"><img alt="Downloads" src="https://img.shields.io/github/downloads/babuskaruska/openhardwaremonitor-2026/total?color=3fb950"></a>
  <img alt="Windows 10 and 11, x64" src="https://img.shields.io/badge/Windows-10%20%7C%2011-0078d4">
  <img alt=".NET 10" src="https://img.shields.io/badge/.NET-10-512bd4">
  <a href="LICENSE"><img alt="License: MPL 2.0" src="https://img.shields.io/badge/license-MPL%202.0-orange"></a>
</p>

<p align="center">
  <a href="https://github.com/babuskaruska/openhardwaremonitor-2026/releases/latest"><b>Download OpenHardwareMonitor.exe</b></a> ·
  <a href="#quick-start">Quick start</a> ·
  <a href="#screenshots">Screenshots</a> ·
  <a href="#features">Features</a> ·
  <a href="#game-lab-fps-and-1--lows">Game lab</a> ·
  <a href="#stability-tests-and-benchmarks">Stability tests</a> ·
  <a href="#energy-and-electricity-cost">Energy and cost</a> ·
  <a href="#frequently-asked-questions">FAQ</a> ·
  <a href="ROADMAP.md">Roadmap</a>
</p>

<p align="center">
  <img src="docs/images/overview-dark.png" alt="OHM Bench overview: CPU temperature, load and power, GPU temperature and power, memory use, NVMe drive temperatures, network and motherboard fans on Windows 11" width="900">
</p>

OHM Bench was called Open Hardware Monitor 2026 until version 1.0.1; the
program file is still `OpenHardwareMonitor.exe`, and settings and data carry
over unchanged (see [docs/naming.md](docs/naming.md)).

It is a modernised fork of [Open Hardware Monitor](https://openhardwaremonitor.org)
0.9.6, which was last released in December 2020. Compared with the original, it:

- **ships no kernel driver and generates no machine code at runtime**, which
  were the two reasons antivirus products flagged the original;
- runs on **.NET 10** as a single self-contained executable, with no separate
  runtime to install;
- understands **2026-era hardware**: hybrid Intel CPUs with P-cores and E-cores,
  NVMe drives, current NVIDIA GPUs and DDR5 memory;
- has a new interface with fan control, RGB lighting, benchmark recording,
  alerts, a year of sensor history, desktop widgets, a sensor panel for a
  second screen and a web dashboard you can install on your phone;
- measures **games**: frame rate, frame times and 1 % lows the PresentMon way,
  per game and session, with what held the frame rate back;
- tests whether the PC is **stable** (processor, single cores, memory,
  graphics card, power) by checking every result, and gives a **certificate**
  for a passed 30- or 60-minute run;
- learns in the background: **what the PC costs to run**, whether **cooling
  gets worse** over the months, how long each **SSD** lasts at your pace,
  what **held the processor or graphics card back**, and what changed after a
  **BIOS or driver update** or before a **crash**;
- says for **every reading whether it is measured, estimated or calibrated**,
  and lists what it reads, changes, keeps and sends under **Trust and
  privacy**.

## Quick start

1. Download **`OpenHardwareMonitor.exe`** from the
   [latest release](https://github.com/babuskaruska/openhardwaremonitor-2026/releases/latest).
   It is one file for 64-bit Windows 10 and 11, with nothing to install and no
   .NET runtime needed.
2. Run it. The file is not code-signed yet, so SmartScreen may say "Windows
   protected your PC": choose **More info**, then **Run anyway**. Windows then
   asks for administrator permission, which drive SMART data, fan control and
   full sensor access need.
3. Optional: for CPU temperatures and power, and for motherboard fans and
   voltages, choose **Settings › Hardware access › Full sensor access ›
   Set up**. This installs the signed PawnIO driver (see
   [Access tiers](#access-tiers)).

Updates arrive through **Settings › Updates**: choose **Install**, or turn on
**Install updates automatically**. Settings, learned data and test results
are kept across updates; **Settings › Data and backup** saves all of it to one
file.

Keyboard: **Ctrl+1** to **Ctrl+8** open the pages (Overview, Sensors, Fans,
Health, Energy, Test, Lighting, Settings), **Ctrl+F** searches the settings,
**Ctrl+Shift+R** records, **Ctrl+E** exports for AI, **F10** opens the ⋯ menu
and **Esc** goes back.

## Screenshots

| | |
|---|---|
| <img src="docs/images/overview-light.png" alt="Overview page in the light theme" width="440"><br>**Overview** in the light theme. Every module opens a spec sheet. | <img src="docs/images/sensors-dark.png" alt="Sensor list with per-core clock speeds, temperatures and loads of an Intel Core i7-14700KF" width="440"><br>**Sensors**: every reading with its minimum, maximum and, if you want, average. Estimates and doubtful readings are marked. |
| <img src="docs/images/test-dark.png" alt="Test page during a core-by-core stability test: elapsed time ring, verified work, one error on P-core 7 and live temperature, power and clock charts" width="440"><br>**Test**: stability tests that check every result, with safety limits. | <img src="docs/images/certificate-dark.png" alt="Stability certificate for a passed 60-minute processor test with the system, the results and a checksum" width="440"><br>**Certificate** for a passed 30- or 60-minute run, with a checksum. |
| <img src="docs/images/lighting-dark.png" alt="RGB lighting page with live LED previews of motherboard, memory and fan lighting through OpenRGB" width="440"><br>**Lighting**: RGB effects through OpenRGB, with live LED previews (demo devices). | <img src="docs/images/fan-curve-dark.png" alt="Fan curve editor: GPU fan speed following the GPU core temperature" width="440"><br>**Fan curves**: drag the points. Hysteresis and a fail-safe are built in. |
| <img src="docs/images/energy-dark.png" alt="Energy page: 224 W from the wall split into processor, graphics card, rest of PC and power supply losses; cost now, today, this month and all time; hourly energy bars with the exchange price; today's and tomorrow's electricity prices with the cheapest hours" width="440"><br>**Energy**: watts from the wall, kWh and cost, with exchange prices and the cheapest hours (sample data). | <img src="docs/images/health-dark.png" alt="Health page with per-part cooling verdicts, efficiency badges, a band table and a weekly trend" width="440"><br>**Health**: cooling health with an efficiency score, the PC doctor, SSD wear forecasts and a throttling log (simulated data). |
| <img src="docs/images/fans-dark.png" alt="Fans page with automatic, fixed speed and curve modes and Silent, Balanced and Performance profiles" width="440"><br>**Fans**: Automatic, Fixed speed or Curve for each fan, profiles, and one switch that hands every fan back to the hardware. | <img src="docs/images/web-dashboard.png" alt="Web dashboard showing CPU package temperature, power and VID, GPU temperature and active power limit chips" width="440"><br>**Web dashboard** for a phone or second screen. Active limits appear as chips (sample values). |
| <img src="docs/images/gamelab-dark.png" alt="Game lab page: Cyberpunk 2077 at 84 FPS with 1 % low 61 and 0.1 % low 48, a frame time graph, a graphics card bound hint and a table of games with average FPS, 1 % lows and cost" width="440"><br>**Game lab**: FPS, frame times and 1 % lows, every session kept, and what held the frame rate back (sample data). | <img src="docs/images/timeline-dark.png" alt="Timeline: the graphics card runs 5 °C warmer at the same load since a driver update, the processor scores 8 % lower since a BIOS update, and unusual temperatures of the last day" width="440"><br>**Timeline**: BIOS, driver and hardware changes, tests and problems on one line, with what changed since (sample data). |
| <img src="docs/images/thermal-map-dark.png" alt="Thermal map of a PC: processor, graphics card, memory, NVMe drives, chipset, power stage and power supply coloured by temperature against their limits, with fans and a parts list" width="440"><br>**Thermal map** on the Health page, every part coloured against its own limits (sample data). | <img src="docs/images/sensor-panel.png" alt="Sensor panel for a 1280 × 800 second screen with processor and graphics card temperature gauges, clocks, power and a GPU load graph" width="440"><br>**Sensor panel** for a small second screen: four ready-made panels and a designer (sample data). |
| <img src="docs/images/widgets.png" alt="Desktop widgets on a wallpaper: processor, network and power cards in dark and light, without a background" width="440"><br>**Desktop widgets** with the readings you choose, on the desktop or on top (sample data). | <img src="docs/images/styles.png" alt="The overview in four styles: Bench light, Minimal, Professional and Ultra Dark with a violet accent" width="440"><br>**Styles and accents**: Bench, Minimal, Professional and Ultra Dark, seven accents, display profiles. |
| <img src="docs/images/settings-dark.png" alt="Settings page with a rail of categories, a search box and the General category" width="440"><br>**Settings** in 17 categories with search. | <img src="docs/images/pcs-dark.png" alt="PCs on your network: three PCs with their processor and graphics card temperatures, power, cooling state and alerts, and one PC found on the network" width="440"><br>**PCs on your network**, paired with a code; a phone pairs by QR code (sample data). |

The application screenshots are rendered off-screen from sample data (the
computer is called GAMING-PC); they are not measurements of a real PC.

## Features

**Monitoring**
- **Intel CPUs** up to Core Ultra (Alder Lake, Raptor Lake, Meteor Lake, Arrow
  Lake, Lunar Lake, Panther Lake):
  - per-core clock speed and load, with P-cores and E-cores grouped correctly;
  - core and package temperatures and package power;
  - **PL1, PL2, tau, TDP and IccMax**, and the requested voltage (VID) of every
    core;
  - **thermal throttling, power limit and PROCHOT flags**, and the microcode
    revision.
- **AMD Ryzen and older AMD CPUs** (Zen 1 to Zen 5, families 0Fh to 1Ah):
  - Tctl/Tdie and per-CCD temperatures;
  - package and per-core power, SVI2 voltages and VIDs;
  - effective clock speeds;
  - from the Ryzen SMU power table: **PPT, TDC and EDC** with their limits,
    SoC power, and the Fabric (FCLK), Uncore (UCLK) and Memory (MCLK) clocks;
  - limit flags.
- **GPUs**:
  - NVIDIA: temperature, load, clocks, memory, power, the enforced power limit,
    power-limit and thermal-slowdown flags, PCIe throughput and fan speed;
  - AMD Radeon: edge, hotspot and memory temperatures, power, clocks, fans and
    VRAM (modern ADL2 sensors);
  - Intel integrated and Arc;
  - for every GPU, with no driver: the load of each engine (3D, copy, video
    decode and encode) and dedicated and shared video memory, as Task Manager
    shows them.
- **Memory**: each module's maker, size, type (DDR4/DDR5), speed, rank and
  voltage from SMBIOS, plus DDR4/DDR5 **module temperatures and SPD timings**
  over SMBus.
- **Motherboards**: Super I/O fans, voltages and temperatures for **more than
  400 boards** from ASUS, MSI, Gigabyte, ASRock, EVGA, Biostar and others, with
  ITE, Nuvoton, Fintek and Winbond chips. **ASUS embedded controller** sensors
  (VRM, chipset, T_Sensor, water temperature and flow) and the Gigabyte second
  fan controller.
- **NVMe and SATA drives**: temperature, remaining life, spare capacity, data
  written and media errors.
- **Network adapters**: upload and download speed, data transferred, link use.
- **Laptop batteries**: charge, wear level, capacity, charge and discharge rate,
  voltage, current and remaining time.
- **USB coolers and power supplies**: NZXT Kraken, Aqua Computer (D5 NEXT,
  OCTO, QUADRO, high flow NEXT, Aquastream ULTIMATE), Corsair HXi/RMi and MSI
  MEG Ai1300P.

**Control**
- **Fan control** for motherboard and NVIDIA fans:
  - Automatic, Fixed speed or a temperature **curve**;
  - Silent, Balanced and Performance profiles;
  - automatic fan detection and calibration, and a fail-safe;
  - one switch that turns fan control off;
  - **curves from several sensors at once** (for example processor, graphics
    card and an NVMe drive), combined by the highest, the average or a
    weighting, with an offset and ramp times;
  - a **curve tuner** that tests the PC under a load you start and proposes
    the quietest curve that keeps your target temperature, which you can apply
    or undo.
  - **fans stay safe when something goes wrong**: a watchdog hands the fans
    back to the hardware if OHM Bench is ended or freezes, a fan whose sensor
    disappears goes to full speed, and after a crash fans are handed back
    first (see [docs/fan-safety.md](docs/fan-safety.md)).
- **RGB lighting** for motherboards, memory, graphics cards, fans, LED strips
  and peripherals through [OpenRGB](https://openrgb.org). Effects include
  static, breathing and rainbow, and colours that follow a temperature or a
  load.

**Games**
- **Game lab** (⋯ › Game lab, or the overview while a game runs): frame rate,
  frame times, 1 % and 0.1 % lows measured from Windows' own graphics events,
  the PresentMon method, with nothing injected into the game. Each session is
  kept per game with its temperatures, power, energy, cost and frames per
  watt, and a **bottleneck hint** (graphics card, processor, heat or power
  limit) with its evidence. See [Game lab](#game-lab-fps-and-1--lows).
- The frame rate and 1 % low as the first line of the **in-game overlay**
  (RivaTuner Statistics Server).
- A **fan profile for games**: stronger cooling while a game runs, quiet at the
  desktop, switched by itself (off until you turn it on).

**Testing**
- **Stability tests** on the Test page (Ctrl+6): processor, core by core (for
  an undervolt or Curve Optimizer offset), memory, graphics card and power
  (processor and graphics card together). Every result is checked, safety
  limits stop a run by themselves, and Windows hardware errors (WHEA) are
  counted. See [Stability tests and benchmarks](#stability-tests-and-benchmarks).
- **Certificates** for passed 30- and 60-minute runs, as an image and a web
  page with a checksum, and a **test history** with the BIOS version and
  memory speed of every run.
- **Benchmarks** of about a minute (processor, memory, graphics card) and a
  **storage speed** test, each compared with your earlier runs, so a loss of
  speed is noticed.

**Trust and reports**
- **Sensor confidence**: every reading is marked measured, estimated or
  calibrated, and readings that look wrong (stuck, jumping, gaps, out of
  range) are flagged with the reason.
- **Sensor customization**: rename, hide, correct with a factor and offset,
  an average column, and reset of minimum, maximum and average.
- **Calibration wizard**: compare a reading with a plug-in wall meter or a
  probe thermometer and store the correction, marked calibrated.
- **Hardware report** (HTML, CSV, XML) and **PC health report** with the
  evidence, confidence and limits of every verdict, for example when selling
  a used PC; **compare two reports**, before and after a repair.
- **Diagnostic bundle**: one ZIP with exactly the parts you choose, with user
  and computer names replaced.
- **Trust and privacy** in Settings: what the application can read, what it
  changes, what it keeps and where, what uses the network, and the checksum
  of the running program.

**Analysis**
- **Record a benchmark** (Cinebench, a game, a stress test) and get a report
  for an AI assistant of your choice. It covers peaks, time spent
  at each power limit and throttling, and asks about undervolting,
  overclocking and cooling.
- **Reliability score** (0 to 100): how the PC has done over time (cooling,
  drives, stability, power, throttling, changes after updates), always with the
  data it rests on and what was not measured.
- **Fan wear**: each fan's speed at the same setting over weeks.
- **Drive activity**: how busy each drive is and its read and write speed,
  without administrator rights.
- **Languages**: English, Estonian (eesti), Polish (polski) and German
  (Deutsch); adding one is a single file (see
  [docs/translation.md](docs/translation.md)).
- **What is supported on this PC**: every part, verified or recognised, what it
  reads and what needs PawnIO.
- **Check my PC**: one plain answer (fine, needs attention, not measured),
  each with how sure it is and what it rests on.
- **Before and after maintenance**: shows whether cleaning or new thermal
  paste really made the parts cooler at the same load.
- **Help verify your hardware**: an anonymous 60-second sensor report you can
  read first and send as a ready-filled GitHub report.
- **Export for AI**: a one-click diagnostics snapshot with automatic findings.
- **Alerts** with Windows notifications: a CPU near TjMax, a hot GPU or drive,
  a stopped fan, a voltage out of range, NVMe errors. An alert can also play a
  sound, run a program, or sleep or shut down the PC after a countdown you can
  cancel.
- **Energy and electricity cost**: what the whole PC draws from the wall, kWh
  per hour, day and month, and what it costs at a fixed price, day and night
  rates or the hourly exchange price (Nord Pool and other European areas),
  with the cheapest hours of today and tomorrow. See
  [Energy and electricity cost](#energy-and-electricity-cost).
- **SSD wear forecast, network data per month and a throttling log**: see
  [Drives, throttling and network data](#drives-throttling-and-network-data).
- **Cooling health**: learns over months how warm each part runs at each load
  and tells you when cooling gets worse (dust, dried thermal paste, a weaker
  fan or pump). See [Cooling health](#cooling-health).
- **Sensor history** for 24 hours on every sensor, and a **long history**
  of up to a year for the important ones, with **same-load comparisons**
  against a week, a month and a year ago. See
  [Long history and the timeline](#long-history-and-the-timeline).
- **Timeline**: BIOS, microcode, driver, Windows and hardware changes, tests,
  maintenance and problems on one line, with findings in words such as "the
  graphics card runs 5 °C warmer at the same load since the driver update",
  always with the evidence.
- **PC doctor** on the Health page: Windows crashes, unexpected restarts and
  driver resets next to the temperatures and power of that moment; power
  supply telemetry and rails; and what changed after a BIOS or driver
  update. A shared pattern is shown as a correlation, never as proof.
- **Cooling efficiency score** (0 to 100) for each cooled part, with the
  evidence and how sure it is, and a **thermal map** of the PC
  (Health › Map).
- **Web dashboard and JSON API** for Home Assistant, Grafana or Rainmeter,
  installable on a phone as an app.
- **CO₂ estimate** of the electricity used, from yearly averages per country
  or, if you allow it, the hourly figure for your country.

**Desktop and display**
- **Desktop widgets** (replacing the old gadget): processor, graphics card,
  memory, drives, network, power and cost, or sensors you pick; three sizes,
  dark, light or no background, snapping, click-through
  (Ctrl+Alt+Shift+W) and hiding during full-screen games.
- **Sensor panel** for a small second screen (7" 1024 × 600, 1280 × 800 or a
  1920 × 480 bar): four ready-made panels, a **panel designer** with live
  values, and import and export as `.ohmpanel` files. The panel never takes
  the focus from a game.
- **Customisable overview**: drag, hide and widen modules, pin favourite
  sensors, a layout per window width, and **display profiles** (Standard,
  Gaming, Troubleshooting, Everyday, Small screen).
- **Styles and accents**: Bench, Minimal, Professional and Ultra Dark (true
  black for OLED), and seven accent colours.

**Integrations** (all off until you turn them on; see [Integrations](#integrations))
- **Prometheus metrics** at `/metrics` for Grafana dashboards.
- **MQTT with Home Assistant discovery**: every chosen sensor appears in Home
  Assistant by itself, grouped into a device per CPU, GPU, drive and board.
- **In-game overlay** through RivaTuner Statistics Server: CPU and GPU
  temperature, load and power on top of your games, with the frame rate and
  1 % low from Game lab.
- **PCs on your network**: every PC running OHM Bench at home on one page,
  each paired once with a code; finding them on the network is optional.
- **Phone notifications** through ntfy, Discord, Home Assistant or a webhook,
  with a daily or weekly summary if you want one; rate limited, with no user
  name, and the PC's name only if you allow it.
- **CSV logging** of all or chosen sensors, one file per day, with units.

**Built to be trusted**
- No WinRing0 and no runtime code generation. Low-level access goes only
  through PawnIO, a signed driver, and only if you install it.
- Updates are checked against the release's SHA-256 checksums, and every
  release file carries a GitHub build provenance attestation
  (`gh attestation verify`, see [SECURITY.md](SECURITY.md)).
- Exports, reports and the diagnostic bundle leave out serial numbers and the
  system UUID unless you ask for them in the hardware report.
- Crash reports and logs replace your user name and computer name with
  placeholders.
- The web server listens on localhost only unless you allow other devices.
- **Settings in 17 categories with search**, and **Reset to defaults** where
  it makes sense; your prices and passwords are never reset.
- **Back up and restore** settings and everything learned in one file;
  updates keep it all, and every data file from 0.12 onwards is tested to
  survive an update.
- **Portable mode** keeps the data next to the program, for a USB stick.
- **Safe mode** starts without fan control, lighting and integrations after
  repeated crashes, or when you hold Shift or start with `--safe`.

## Frequently asked questions

**Is OHM Bench safe? Why did antivirus flag it?**
The original 0.9.6 installed the WinRing0 driver
([CVE-2020-14979](https://nvd.nist.gov/vuln/detail/CVE-2020-14979)), which
Microsoft Defender reports as `VulnerableDriver:WinNT/Winring0`, and it ran
machine code from writable memory. This edition does neither; see
[Why the original was flagged as malware](#why-the-original-was-flagged-as-malware).

**Why does it not show my CPU temperature?**
Reading CPU temperatures needs a kernel driver, and this edition ships none.
Install PawnIO from **Settings › Hardware access** to see CPU temperatures,
CPU power and motherboard sensors. Load, clock speeds, GPU, memory and NVMe
health work without it.

**Does it work with Intel 12th, 13th and 14th generation and Core Ultra?**
Yes, including hybrid P-core/E-core topology, clocks, power limits and VIDs.
It was tested on a Core i7-14700KF. On 13th and 14th generation desktop
processors, the recording report also shows whether Intel's Vmin shift
microcode fix (0x12F) is installed.

**Does it support AMD Ryzen?**
Yes, from Zen 1 to Zen 5. With PawnIO installed it shows Tctl/Tdie, per-CCD
temperatures, package and core power, and PPT/TDC/EDC with their limits. Load
and clock speeds work without it. AMD support has so far been checked with
tests, not yet on a real Ryzen PC; reports are welcome.

**Which motherboards are supported?**
More than 400 boards have their own sensor names, and every board with a
supported ITE, Nuvoton, Fintek or Winbond chip shows its readings. ASUS boards
with an embedded controller also show VRM, chipset and water temperatures.

**Can it control fan speed on Windows 11?**
Yes. It controls motherboard fans through PawnIO, and NVIDIA graphics card
fans from the RTX 20 series onwards (tested on an RTX 3070), with curves,
fixed speeds and profiles. Fans always return to automatic control when it
exits.

**Can it control RGB lighting?**
Yes, through OpenRGB's SDK server. Start OpenRGB and its SDK server, then turn
on **Control lighting** on the Lighting page.

**How is it different from LibreHardwareMonitor?**
LibreHardwareMonitor is another actively maintained fork of the same project.
Since 0.14 this edition includes much of its hardware support (both use the
Mozilla Public License). This edition focuses on:
- a new interface;
- running with no driver by default;
- fan curves and RGB lighting in the same application;
- reports for AI assistants.

**How do I know if my PC needs cleaning or new thermal paste?**
Open the **Health** page (Ctrl+4). OHM Bench learns, in the
background and on this PC only, how warm each part runs above room
temperature at idle and under load in its first week. When the same work
later runs clearly warmer, the part turns **Watch** or **Worse**, with a
sentence that says by how much and what usually causes it. Dust shows as a
slow rise over weeks; drying paste or a failing fan more suddenly; a growing
gap between a graphics card's hot spot and its core points to paste or pads.
After cleaning or repasting, choose **I cleaned / repasted it** so the
improvement is shown and later weeks are compared with the new state. See
[Cooling health](#cooling-health).

**Is it free?**
Yes. It is open source under the Mozilla Public License 2.0, with no ads,
accounts or telemetry. On its own it connects only to GitHub, once a day, to
check for updates. It also connects to OpenRGB on this PC once you turn
lighting on, and to your MQTT broker once you turn MQTT on.

## Why the original was flagged as malware

The detections were **not false positives**.

1. **WinRing0.** The original Open Hardware Monitor extracted `WinRing0.sys` / `WinRing0x64.sys`
   to disk and installed it as a kernel service. WinRing0 lets *any* program
   on the machine read and write CPU MSRs, I/O ports and physical memory
   ([CVE-2020-14979](https://nvd.nist.gov/vuln/detail/CVE-2020-14979)). It is on
   Microsoft's vulnerable driver blocklist, and Defender reports it as
   `VulnerableDriver:WinNT/Winring0`. On a PC with the blocklist enabled, which is
   the Windows 11 default, the driver is refused anyway, so the original
   triggered the warning *and* read nothing through it.
2. **Executable memory.** `Opcode.cs` allocated read-write-execute memory, copied
   raw x86 machine code into it and called it. That is a classic heuristic
   for malicious code.

Both are gone. CPUID is read through the .NET `X86Base.CpuId` intrinsic, and all
low-level hardware access goes through a pluggable backend that is disabled
unless you install PawnIO (see below). CI fails the build if a `.sys`, `.inf` or
`.cat` file ever reappears in the published output.

## Access tiers

The application calls the two levels **Basic** and **Full** sensor access;
`tools/SensorDump` and older notes call them Base and Deep tier.

| Tier | Requires | Provides |
|---|---|---|
| **Basic / Base** (default) | nothing | CPU name, hybrid topology, per-core load and clock speeds; NVIDIA and AMD Radeon GPU temperature, load, clocks, memory, power and fan speed, NVIDIA fan control, and the engine loads and video memory of every GPU; NVMe health (temperature, wear, spare, errors, data written); per-module memory information; memory usage; network adapters; laptop batteries; USB coolers and power supplies |
| **Full / Deep** (optional) | [PawnIO](https://pawnio.eu), its signed modules, and administrator rights | Intel and AMD CPU temperatures and power; Intel PL1/PL2 and AMD PPT/TDC/EDC; memory module temperatures; motherboard Super I/O fans, voltages and temperatures; ASUS embedded controller sensors |

Base tier needs no driver. The CPU, GPU, NVMe, memory and network sensors
listed above are also read without administrator rights. Like the original, the
application still asks for administrator permission when it starts, because
SATA SMART data, Deep tier, listening for remote web connections and changing
fan speeds need it. The NVIDIA driver rejects fan changes from programs
running without administrator rights.

The quickest way to enable Deep tier is **Settings › Hardware access › Full
sensor access › Set up**. It installs PawnIO with winget, downloads the signed
modules and restarts OHM Bench as administrator; Windows asks for
permission along the way.

To enable Deep tier by hand:

1. Install PawnIO, a signed driver that is not on the blocklist and is used by
   LibreHardwareMonitor, FanControl and OpenRGB:

   ```bash
   winget install -e --id namazso.PawnIO
   ```

2. Download the signed modules from the
   [PawnIO.Modules releases](https://github.com/namazso/PawnIO.Modules/releases)
   (`release_x_y_z.zip`) and copy the `.bin` files into
   `%LOCALAPPDATA%\OpenHardwareMonitor\PawnIOModules`. Intel CPU sensors
   need `IntelMSR.bin`; motherboard sensors need `LpcIO.bin`. The driver checks each module's signature before loading it.
3. Start OHM Bench as administrator. By default PawnIO refuses
   programs without administrator rights.

If Deep tier is still unavailable, `tools/SensorDump` prints the exact reason
under "Low-level access" (for example a missing module or missing
administrator rights).

## What is new compared with 0.9.6

**Hardware**
- Intel: model table through Alder Lake, Raptor Lake, Meteor Lake, Arrow Lake,
  Lunar Lake and Panther Lake. Hybrid CPUs are grouped correctly into
  **P-cores and E-cores** using CPUID leaves 0x1A and 0x1F (0.9.6 put the
  threads under the wrong cores). Per-core clock speeds come from Windows
  performance counters, so they work without a driver.
- Intel power and voltage details with PawnIO: the configured **PL1** and
  **PL2** power limits, PL1's time window (tau), TDP, the current limit
  (IccMax), the requested core voltage (**VID**) of every core, and
  **Limits** sensors that show when thermal throttling, a power limit or
  PROCHOT holds the processor back. The microcode revision is read from
  Windows without a driver.
- NVIDIA: the enforced **GPU power limit** and **Limits** sensors for
  reaching the power limit, thermal slowdown and hardware slowdown (NVML).
- AMD: Zen 1 to Zen 5 through PawnIO's AMDFamily17 and RyzenSMU modules
  (temperatures, CCDs, power, voltages, PPT/TDC/EDC); families 0Fh to 16h
  through their own modules. The original read AMD temperatures with raw PCI
  writes, which current systems refuse.
- GPUs: Radeon on modern ADL2, Intel integrated and Arc, and per-engine load
  and video memory for every GPU through Windows' D3D statistics.
- Storage: a new **NVMe** path (Identify plus the SMART/Health log, read without
  administrator rights). In 0.9.6 NVMe drives appeared as "Generic Hard Disk".
- NVIDIA: clock speeds read with `GetAllClockFrequencies`; the old call returned
  garbage on current GPUs. **Fan control on Turing and later** through the
  client fan cooler interface; the old interface returns "not supported" there,
  so fan control had silently disappeared.
- Memory: SMBIOS is read directly from firmware, with no WMI. Size, type
  (DDR4/DDR5), speed, rank and voltage per module, including the SMBIOS 3.3
  extended fields. The memory node is named after the kit, for example
  "Corsair 32 GB DDR4-3200".
- Super I/O through PawnIO:
  - An adapter maps the Super I/O code onto PawnIO's LpcIO module. It uses
    one module instance per chip slot and discovers each chip's I/O ranges
    during detection.
  - The ITE IT8689E is fully supported (10 voltages, 6 temperatures, 6 fans,
    6 fan outputs), with a mapping for the Gigabyte B760M GAMING PLUS WIFI
    DDR4.
  - Ported from LibreHardwareMonitor: every ITE, Nuvoton, Fintek and Winbond
    chip it supports, its table of more than 400 boards, the Gigabyte second
    fan controller and the ASUS embedded controller sensors.

**Application**
- **A new interface** with its pages along the top (Ctrl+1 to Ctrl+8),
  drawn in its own design language, "Bench" (see
  [docs/design-language.md](docs/design-language.md)). It is modelled on
  measuring instruments rather than web dashboards: graphite or paper
  surfaces, colour only where it reports a state, readings in a DIN-style
  face with digits that roll like an odometer, and segment meters instead of
  progress bars.
  - **Overview:** one module each for the CPU, every GPU, memory (with its
    modules), motherboard and storage, then network, batteries, coolers and
    power supplies, with the readings that matter, a five-minute trend and
    colour cues when something runs warm or hot. Up to four columns on wide
    screens; with seven modules or more, network, battery, cooling and power
    fold to a compact strip that unfolds with Details. Each module also opens a **spec
    sheet** with the details enthusiasts look for (for the CPU, for example,
    family, model and stepping, microcode, PL1, tau, PL2, IccMax, TjMax and
    whether the limits are locked). **More info** on a module opens
    its sensors.
  - **Sensors:** the full sensor list, without grid or tree lines and with
    vector icons. Esc returns to the overview.
  - **Fans:** every controllable fan with its speed, a choice of **Automatic**,
    **Fixed speed** or **Curve** with an inline curve editor, fan detection and
    calibration, and Silent / Balanced / Performance profiles (see
    [Fan control](#fan-control)).
  - **Lighting:** RGB effects for every device OpenRGB supports, with live
    previews (see [RGB lighting](#rgb-lighting)).
  - **Settings:** every option on one page, grouped into General, Appearance,
    Recording, Fans, Lighting, Sensors, Alerts, Logging, Web server, MQTT and
    Home Assistant, In-game overlay, Hardware access, Updates, and Diagnostics
    and about.

  The ⋯ button (or F10) holds the less common actions: technical report,
  reset minimum and maximum, sensor history, desktop gadget, hidden sensors,
  rescan hardware, report a problem, the welcome tour, what is new, about and
  exit.
  Light and dark themes, crisp at any display scaling. Motion is subtle,
  follows the Windows animation effects setting and can be turned off under
  Settings → Appearance:
  - modules glide to their new places when one grows or shrinks;
  - digits roll to new values and meters fill segment by segment;
  - the page you leave recedes while the next one slides in from the
    direction you are moving.
- **A short welcome** on the first start explains the two levels of sensor
  access and the first settings; after an update, a notice above the overview
  offers **What is new**. Both are in the ⋯ menu.
- **Results as sheets:** Record, Export for AI and saved reports end on a short
  sheet with the findings and the files, instead of a message box.
- **Fast and light:** sensors are read on a background thread, so the window
  never waits for hardware (see [Performance](#performance)).
- **Full sensor access in a few clicks** from Settings › Hardware access (see
  [Access tiers](#access-tiers)).
- **Alerts** with Windows notifications (see [Alerts](#alerts)).
- **24-hour sensor history** (see [Sensor history](#sensor-history)).
- **Ready for long runs:** update notifications, crash reports, an application
  log and Report a problem (see
  [Long runs and problem reports](#long-runs-and-problem-reports)).
- **Export for AI:** a diagnostics snapshot in one click (see below).
- Settings are stored in `%LOCALAPPDATA%\OpenHardwareMonitor\`, not next to the
  executable. Logs are in `%LOCALAPPDATA%\OpenHardwareMonitor\Logs`
  (Settings → Logging → Log folder).
- Only one instance runs at a time. Settings → General → Start with Windows
  starts it when you sign in, and Settings → Hardware access → Restart as
  administrator enables the sensors and fan control that need it.
- The legacy WMI provider has been removed: its API does not exist on modern .NET.

## Performance

Hardware is read on a dedicated background thread; the window never waits for
it. Measured on the test PC described under Verification status, using the
published executable without administrator rights (0.15.0 against 0.14.0 on
the same PC):

| Measurement | Result |
|---|---|
| Window visible after launch | 0.22–0.38 s (not measured again for 0.15) |
| Hardware detected | 0.43 s after start (0.87 s in 0.14); the overview shows "Detecting hardware…" until then |
| Memory | about 133 MB working set and 67 MB private, flat over a long run (0.14: 146 MB and 79 MB, rising) |
| One update of the NVIDIA GPU, the most expensive device | 2.7 ms (6.6–8.3 ms in 0.14), with no memory allocated once the first update has run |
| Idle CPU with the overview open | about 1.4 % of one core (8.9 % in 0.14); about 0.2 % minimised and 0.5 % in the tray |
| UI thread response while sensors update | median 0.3 ms, worst 1.5 ms (measured on 0.12.0) |
| Moving the window | worst frame 2.8 ms, none over 16 ms (measured on 0.12.0) |
| Handles and threads over a run | stable |
| Closing | under 0.1 s, clean exit |

What made the difference:
- Sensor updates moved off the UI thread. They used to block it for up to a
  few hundred milliseconds every second, which made dragging the window stutter.
- Per-core clocks are read with one PDH query instead of 28 .NET
  `PerformanceCounter` objects, which cost 0.4 s on every start and about 5 s
  after a cold boot.
- Drive letters come from each volume's disk extents instead of WMI (0.7 s).
- Hardware detection itself runs on the sensor thread.
- Overview modules cache their static artwork, repaint only the readings
  that changed and draw their text in one batch (0.15). Animations run only
  while something moves and pause while the window is being dragged. While
  the overview cannot be seen, it only records the trends.
- Graphics cards, drives, network, batteries and USB devices are detected in
  parallel with the processor and motherboard (0.15).
- NVIDIA clocks are read through NVML, which answers in microseconds, idle
  GPU engines are polled less often, and nothing is allocated per update
  (0.15).
- The young garbage generation is collected every 4 MB, so memory stays flat,
  and the JIT's profile-guided tier is off, which halves the CPU use of the
  first minute (0.15).
- Sensor updates allocate nothing in steady state: sensors are looked up
  through an index instead of walking the tree, and the tray icons, overview
  and history reuse their buffers. History stores each reading in 8 bytes.
- One failing part (a sensor, the fan curves, alerts, lighting, logging) is
  reported and skipped instead of stopping the update loop.
- The published executable is precompiled (ReadyToRun) and stored
  uncompressed inside the single file. That makes the file larger (about
  120 MB) but saves the memory and time spent unpacking it at every start.

## Game lab: FPS and 1 % lows

<img src="docs/images/gamelab-dark.png" alt="Game lab: the game being played with its frame rate, 1 % and 0.1 % lows, frame time and average, a frame time graph, a bottleneck hint, the table of games and the sessions of one game" width="900">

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
  driver, until a reading returns (see [docs/fan-safety.md](docs/fan-safety.md)).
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

<img src="docs/images/sensor-panel.png" alt="Gaming sensor panel for a 1280 × 800 screen: processor and graphics card temperature gauges, clocks, power and a graphics load graph" width="720">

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

<img src="docs/images/styles.png" alt="The overview in four styles: Bench, Minimal, Professional and Ultra Dark" width="900">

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

<img src="docs/images/energy-dark.png" alt="Energy page: wall power now with its breakdown, cost tiles, hourly energy bars with the exchange price line, and a price chart for today and tomorrow with the cheapest three hours marked" width="900">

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

<img src="docs/images/health-dark.png" alt="Health page: the processor and graphics card modules with a cooling efficiency badge, a table of temperatures above room per load band against the first week, and a weekly chart against the baseline" width="900">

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

<img src="docs/images/thermal-map-dark.png" alt="Thermal map: a schematic PC with the processor, graphics card, memory, two NVMe drives, chipset, power stage, SATA drive and power supply, each coloured by its temperature against its own limits, with fan speeds and a parts list" width="900">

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

<img src="docs/images/test-dark.png" alt="Test page during a core-by-core run: a ring of minute ticks around the elapsed time, verified work a second, one error on core 7, a grid of 20 cores with core 7 marked failed, and live temperature, power and clock charts" width="900">

*The Test page with simulated data: a core-by-core run that found an unstable P-core.*

The **Test** page (Ctrl+6) checks whether your PC is stable, the way an
overclocker or a repair shop would:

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

<img src="docs/images/certificate-dark.png" alt="Stability certificate: Processor stability, passed 60 minutes of verified math at Extreme intensity, with the computer, processor, graphics card, memory, motherboard, BIOS and Windows, the errors, verified work, peak temperature, power, clock and fan speed, a temperature trace and a SHA-256 checksum" width="720">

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

<img src="docs/images/timeline-dark.png" alt="Timeline with what changed: the graphics card runs 5.1 °C warmer at the same load since a driver update, the processor's all-core score is 8 % lower since a BIOS update, and the processor ran warmer than usual at light load in the last day" width="900">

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

  Shortcuts and Start with Windows therefore keep starting the new version.
  If Start with Windows points at an older copy, the newer copy takes it over
  when it starts. Settings › Updates also has **Check now**, **Release page**
  and **Skip this version**.
- **Automatic updates** (Settings › Updates › Install updates automatically,
  off by default): a new release is downloaded and checked in the
  background, then installed at a quiet moment, when OHM Bench
  exits or at the next start before any window opens. A recording or fan
  detection in progress is never interrupted. It is off by default because
  replacing a program that runs as administrator should be your choice; the
  same signature check applies.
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

## Web server and JSON API

Settings → Web server → Run the web server starts a local web server with a
live dashboard at `http://localhost:8085/`, for a phone, tablet or second
screen. It shows rings for the main readings with a five-minute trend under
each, chips for any limit that is holding the hardware back, and every
sensor in collapsible cards with a filter. It refreshes every 1, 2 or 5
seconds and switches between °C and °F. The port can be changed under
Settings → Web server → Port and connection link.

| Endpoint | Description |
|---|---|
| `GET /api/v1/sensors` | Versioned JSON sensor tree, for Home Assistant, Grafana, Rainmeter and similar |
| `GET /data.json` | The 0.9.6 format, for existing integrations |
| `GET /api/v1/diagnostics` | The Export for AI snapshot as JSON |
| `GET /api/v1/diagnostics.md` | The same snapshot as Markdown |
| `GET /api/v1/cooling` | The cooling health report: verdicts, bands, findings and weekly trends (see [Cooling health](#cooling-health)) |
| `GET /api/v1/energy` | Power now with its parts, energy and cost per hour, day and month, prices and the cheapest hours (see [Energy and electricity cost](#energy-and-electricity-cost)) |
| `GET /api/v1/network-usage` | Network data usage: today, the billing cycle and 30 days per adapter, daily bytes and the data cap |
| `GET /metrics` | Prometheus metrics, when turned on (see [Integrations](#integrations)) |

Security defaults:
- The server listens on **localhost only**.
- **Remote access is opt-in** (Settings → Web server → Allow connections from
  other devices). Remote clients must present an access token (`?token=…`);
  the link containing the token is shown under Settings → Web server → Port
  and connection link. Listening on all interfaces requires running Open
  Hardware Monitor as administrator.
- JSON is generated with a real JSON writer, so sensor names cannot inject
  script. The dashboard is served with a strict Content Security Policy and
  only from a fixed list of embedded files.

## Several PCs and your phone

**PCs on your network** (⋯ › PCs on your network) shows every PC running OHM
Bench at home with its processor and graphics card temperatures, power,
cooling state, today's energy and alerts, refreshed every 5 seconds while the
page is open. A PC is added with its address and a pairing code from its
Settings › Integrations › **Pair a phone or PC**; nothing is shared until you
pair. Each PC must allow connections from other devices (Settings ›
Integrations › Web server). Announcing a PC and finding others on the network
are two separate switches, both off by default; the pairing code is never
announced. There is no HTTPS on the local web server, so pair only on a
network you trust.

**Your phone:** the same Pair dialog shows a **QR code**; open it with the
phone's camera and the web dashboard opens with its access code. It can be
installed as an app from the browser menu (Add to Home screen).

**Phone notifications** (Settings › Alerts › Phone notifications) send chosen
alerts through **ntfy**, **Discord**, **Home Assistant** (the companion app
through the REST API, or an event entity over MQTT) or a **webhook**, with a
note when a problem clears and an optional daily or weekly summary. Secrets
are stored encrypted for your Windows account, messages carry no user name
and the PC's name only if you allow it, and sending is rate limited. Details
in [docs/phone-notifications.md](docs/phone-notifications.md).

## Integrations

Everything in this section is **off by default** and costs nothing while it is
off. When on, the sensor thread only copies a few values; all network work
happens on separate threads, so a slow or missing broker never delays sensor
updates or the window.

### Prometheus and Grafana

Settings → Web server → **Prometheus metrics** adds `GET /metrics` to the web
server (which must be running) in the Prometheus text format. The endpoint
follows the same rules as the API: this PC only by default, and the access
token from other devices.

- One gauge family per sensor type, in base units: `ohm_temperature_celsius`,
  `ohm_power_watts`, `ohm_voltage_volts`, `ohm_current_amperes`,
  `ohm_clock_hertz`, `ohm_frequency_hertz`, `ohm_fan_rpm`,
  `ohm_data_bytes` (data and memory), `ohm_throughput_bytes_per_second`,
  `ohm_timing_seconds`, `ohm_energy_joules`, `ohm_limit_active` (1 while a
  limit holds the hardware back) and others.
- **Loads, fan outputs, levels and humidity are ratios from 0 to 1**
  (`ohm_load_ratio`, `ohm_control_ratio`, `ohm_level_ratio`,
  `ohm_humidity_ratio`), as Prometheus conventions ask; multiply by 100 in
  Grafana for percent.
- Labels: `hardware` (name), `hardware_type` (`cpu`, `gpu_nvidia`, `hdd`, …),
  `sensor` (name, as renamed by you) and `id` (stable, e.g.
  `/intelcpu/0/temperature/0`). Sensors without a reading are left out.
- `ohm_sensor_info{id="…",source="…"} 1` says where each reading comes from
  (`measured`, `computed`, `estimated` or `calibrated`). It is a series of
  its own, so calibrating a sensor does not start a new reading series; join
  it when you need it:
  `ohm_power_watts * on(id) group_left(source) ohm_sensor_info`.
- `ohm_build_info{version="…"} 1` carries the version.

`prometheus.yml` for this PC:

```yaml
scrape_configs:
  - job_name: openhardwaremonitor
    scrape_interval: 10s
    static_configs:
      - targets: ["localhost:8085"]
```

From another machine (allow connections from other devices, and copy the
token from Settings → Web server → Port and connection link):

```yaml
scrape_configs:
  - job_name: openhardwaremonitor
    scrape_interval: 10s
    authorization:
      type: Bearer
      credentials: "<access token>"
    static_configs:
      - targets: ["gaming-pc.lan:8085"]
```

Grafana queries (Prometheus data source):

```promql
# CPU package temperature
ohm_temperature_celsius{hardware_type="cpu", sensor="CPU Package"}
# GPU load in percent
100 * ohm_load_ratio{hardware_type=~"gpu_.*", sensor="GPU Core"}
# Total power of CPU and GPU
sum(ohm_power_watts{sensor=~"CPU Package|GPU Power"})
# Hottest drive
max(ohm_temperature_celsius{hardware_type="hdd"})
```

### MQTT and Home Assistant

Settings → **MQTT and Home Assistant** publishes sensors to an MQTT broker,
such as the Mosquitto add-on of Home Assistant. Turn on **Publish to an MQTT
broker**, enter the broker's address and (optionally) a user name and
password, and the sensors appear in Home Assistant under Settings → Devices
through MQTT discovery: one device per processor, graphics card, drive, memory
and board, each sensor with the right device class and unit, so Home Assistant
graphs it, converts °C to °F and keeps long-term statistics.

- **Sensors**: by default the dashboard readings: processor and graphics
  temperatures, total load and power, every fan, memory load and use, drive
  temperatures and used space. Right-click any sensor under Sensors and choose
  **Publish to MQTT** to add or remove it; **Use defaults** goes back.
- **Topics**: each value is a plain number on
  `<prefix>/<computer>/<sensor>`, for example
  `openhardwaremonitor/gaming_pc/intelcpu_0_temperature_0`, so Node-RED and
  other MQTT tools can use it too. Discovery configs are retained under
  `homeassistant/sensor/<computer>/<sensor>/config`. The prefix, the computer
  ID (default: the computer's name) and the discovery prefix (empty turns
  discovery off) can be changed under Topics.
- **Availability**: `<prefix>/<computer>/availability` is `online` while
  publishing and `offline` when OHM Bench exits; the broker sets it
  to `offline` by itself (last will) if the computer crashes or loses the
  network. A sensor that stops updating shows as unavailable after a minute
  (or three intervals, whichever is longer).
- **Interval**: 5 s, 10 s (default), 30 s or 1 min. **Retain values** makes the
  broker keep the last value for clients that connect later.
- **TLS**: turn on Encrypt with TLS (port 8883). The broker's certificate is
  always validated: for a self-signed certificate, import its CA into the
  Windows certificate store (Trusted Root Certification Authorities).
- **Test connection** connects once and reports what went wrong (address,
  port, password, certificate). The Status line shows the live state;
  failures are retried with backoff from 2 s up to a minute.
- The password is stored encrypted with Windows DPAPI for your Windows account
  and is never written to the log.
- Sensors you stop publishing are removed from Home Assistant. Unchecking
  hardware under Settings → Sensors removes its sensors too.

No YAML is needed: the entities are created automatically. To use one in an
automation (the entity ID is the device name plus the sensor name):

```yaml
automation:
  - alias: GPU too hot
    trigger:
      - platform: numeric_state
        entity_id: sensor.nvidia_geforce_rtx_3070_gpu_core
        above: 85
    action:
      - service: notify.mobile_app_phone
        data:
          message: "GPU at {{ states('sensor.nvidia_geforce_rtx_3070_gpu_core') }} °C"
```

The MQTT client is built in (MQTT 3.1.1, QoS 0 for values and QoS 1 for
discovery and availability); no extra software is installed.

### In-game overlay (RivaTuner Statistics Server)

Settings → **In-game overlay** → Show sensors in games puts a compact overlay
on top of games:

```
CPU  62°C  35%  88W
GPU  71°C  98%  211W
```

It needs [RivaTuner Statistics Server](https://www.guru3d.com/download/rtss-rivatuner-statistics-server-download/)
(RTSS, free, also installed with MSI Afterburner) running. Open Hardware
Monitor hands RTSS the text through its documented shared memory, the same
way HWiNFO and Afterburner do; RTSS draws it, and nothing is injected into
games by OHM Bench. It takes its own overlay slot, so it works
next to Afterburner's, and gives the slot back when you turn it off or exit.

- **Sensors**: by default the processor's and the first graphics card's
  temperature, load and power. Right-click any sensor and choose **Show in
  game** to change the list.
- **Layout**: a line per device, or everything on one line.
- Temperatures follow the °C/°F setting. The Status line says whether RTSS
  was found.

### CSV logging

Settings → Logging → **Log sensors to a file** writes a CSV file per day to the
log folder (`%LOCALAPPDATA%\OpenHardwareMonitor\Logs`), at an interval from 1 s
to 30 min.

- The first row holds sensor identifiers, the second the names with units, for
  example `CPU Package (°C)`; values are always in those units (Celsius,
  whatever the display setting). New files start with a UTF-8 byte order mark
  so Excel shows the units correctly.
- Every sensor is logged by default. Right-click a sensor and choose **Log to
  file** to log only the ones you choose; a changed selection continues in a
  numbered file of the same day (`…-2.csv`) so the columns always match.

### Settings keys

For scripted setups, these keys live in `OpenHardwareMonitor.config`:

| Key | Default | Meaning |
|---|---|---|
| `webServer.prometheus` | `false` | Serve `/metrics` |
| `mqtt.enabled` | `false` | Publish to MQTT |
| `mqtt.host`, `mqtt.port` | empty, 1883 (8883 with TLS) | Broker |
| `mqtt.tls` | `false` | TLS with certificate validation |
| `mqtt.username` | empty | Sign-in; empty connects anonymously |
| `mqtt.password` | empty | DPAPI-encrypted (`dpapi:…`); set it in the app |
| `mqtt.topicPrefix` | `openhardwaremonitor` | State and availability topics |
| `mqtt.nodeId` | the computer's name | Computer ID in topics and unique IDs |
| `mqtt.discoveryPrefix` | `homeassistant` | Empty turns discovery off |
| `mqtt.interval` | `10` | Seconds: 5, 10, 30 or 60 |
| `mqtt.retain` | `false` | Retain values |
| `mqtt.sensors` | empty | Sensor IDs, comma-separated; empty = defaults |
| `rtss.enabled` | `false` | In-game overlay |
| `rtss.layout` | `0` | 0 = a line per device, 1 = one line |
| `rtss.sensors` | empty | Sensor IDs; empty = defaults |
| `logSensors.sensors` | empty | Logged sensor IDs; empty = all |
| `energy.enabled` | `true` | Count energy and cost |
| `energy.priceMode` | `None` | `None`, `Fixed`, `DayNight` or `Spot` |
| `energy.price` | empty | Fixed price per kWh |
| `energy.dayPrice`, `energy.nightPrice` | empty | Day and night prices per kWh |
| `energy.nightStart`, `energy.nightEnd` | `22`, `7` | Night hours |
| `energy.weekendIsNight` | `false` | Weekends at the night price |
| `energy.spotArea` | from the region | Bidding area, for example `EE` |
| `energy.spotExtra` | `0` | Added to the exchange price per kWh (margin, network fee) |
| `energy.vatPercent` | the area's rate | VAT on the exchange price and extra |
| `energy.currency` | from the region | ISO code; exchange prices are always EUR |
| `energy.psuEfficiency` | `88` | Power supply efficiency, percent |
| `energy.restWatts` | `auto` | Watts for board, memory, drives and fans |
| `energy.monitorWatts` | `0` | Watts added for a monitor |
| `energy.calibration` | `1` | Factor from a wall meter reading |

## Building

Requires the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```bash
dotnet build OpenHardwareMonitor.slnx -c Release
```

```bash
dotnet test tests/OpenHardwareMonitor.Tests/OpenHardwareMonitor.Tests.csproj -c Release
```

Self-contained single-file build. The output goes to `artifacts/publish/win-x64/`;
it runs on a PC without .NET installed and is precompiled (ReadyToRun) and
uncompressed (about 120 MB), so it starts quickly:

```bash
dotnet publish OpenHardwareMonitor.csproj -c Release -p:PublishProfile=SelfContained-win-x64
```

A `SelfContained-win-arm64` profile also exists. It is **experimental and
untested** on ARM hardware.

`tools/SensorDump` is a console tool that prints every detected sensor. It is
useful for bug reports and for checking hardware support without the GUI:

```bash
dotnet run --project tools/SensorDump/SensorDump.csproj -c Release
```

GitHub Actions (`.github/workflows/build.yml`) builds, tests and publishes both
architectures, checks for driver files, and attaches the executable and zipped
builds with SHA-256 checksums to releases tagged `v*`. `packaging/winget` holds
winget manifests for the portable executable; `update-manifest.ps1` fills in a
release's download address and checksum before submission.

## Verification status

Which processors, graphics cards, motherboard chips and devices are verified on real hardware, and which are only recognised by the code, is listed in [docs/HARDWARE.md](docs/HARDWARE.md). To help verify yours, send a [hardware report](https://github.com/babuskaruska/openhardwaremonitor-2026/issues/new?template=hardware-report.yml).

Tested on an Intel Core i7-14700KF, NVIDIA GeForce RTX 3070, Samsung 990 PRO
NVMe and Corsair DDR4-3200 memory on a Gigabyte B760M GAMING PLUS WIFI DDR4
board, running Windows 11 (builds 26200 and 26300). Everything except the Deep tier row
was tested with no driver installed:

| Area | Status |
|---|---|
| No driver installed or loaded; no `.sys`, `.inf` or `.cat` in the published output | ✅ verified |
| No detection by the installed antivirus (Malwarebytes; Microsoft Defender was disabled on the test PC, so it was not tested) | ✅ verified |
| Self-contained executable starts without .NET installed | ✅ verified |
| Base-tier sensors read by `SensorDump` without administrator rights | ✅ verified |
| 8 P-cores + 12 E-cores grouped and labelled; per-core load and clocks | ✅ verified |
| NVMe health on two drives | ✅ verified |
| RTX 3070 temperature, load, clocks, memory, power, fan speed | ✅ verified |
| Memory module names and details from SMBIOS | ✅ verified |
| New interface (overview, sensor list, light and dark themes), rendered from the real sensors | ✅ verified |
| Overview, Sensors, Fans and Settings pages in the running application, light and dark | ✅ verified |
| Performance figures above, measured on the published executable (private desktop, separate settings folder) | ✅ verified |
| Bench interface: every page, spec sheets and the new dialogs rendered from the real sensors, light and dark | ✅ verified (off-screen) |
| Lighting page without devices; effect engine and OpenRGB protocol | ✅ verified (off-screen) and unit tests |
| Lighting with real OpenRGB devices | ⚠️ not yet tested |
| Export for AI through SensorDump, including a real finding (NVMe media errors on a test drive) | ✅ verified |
| Web dashboard; localhost-only binding; JSON escaping | ✅ verified |
| Fan curve engine (interpolation, hysteresis, parsing) | ✅ unit tests |
| RTX 3070 fan control: Manual 65 % (0 → 1446 RPM), 40 % (→ 402 RPM), back to automatic | ✅ verified (requires administrator) |
| Deep tier with PawnIO 2.2.0 and the IntelMSR module, as administrator: P-cores 32–42 °C, E-cores 33 °C, package 40 °C, TjMax 100 °C read from the CPU, package power 37.9 W | ✅ verified |
| Motherboard sensors through PawnIO (ITE IT8689E, Gigabyte B760M GAMING PLUS WIFI DDR4): +12V 11.95 V, +5V 5.13 V, +3.3V 3.36 V, VBat 3.05 V, six temperatures, two fans | ✅ verified |
| Motherboard fan control through PawnIO: the ITE IT8689E CPU fan driven from 100 % down to 0 % in 5 % steps (1,378 → 370 RPM) and handed back to automatic | ✅ verified (requires administrator) |
| Fan detection: RTX 3070 fan paired with its speed sensor (2,621 RPM response); the CPU fan paired and calibrated; Cancel part-way returns the fan to automatic | ✅ verified (requires administrator) |
| Fan detection of all five controls in one run (180 s): CPU fan and System Fan #1 paired and calibrated, the two empty headers reported as having no speed sensor, the RTX 3070 fan paired | ✅ verified (requires administrator) |
| Fan profiles on a real fan: Silent, Balanced and Performance curves from the CPU package temperature drove the CPU fan (20 %, 25 % and 46–65 % at 39–49 °C) and handed it back to automatic | ✅ verified (requires administrator) |
| A fan that stops at low speed: stall detection and restart | ⚠️ unit tests only (the CPU fan on the test PC keeps turning at 0 %) |
| Guided full sensor access setup: status and dialog against the real PawnIO 2.2.0 installation | ✅ verified (the winget install and module download were not run) |
| Update check against the real GitHub release | ✅ verified |
| Alert engine: debounce, cooldown, recovery, media-error baseline, custom rules | ✅ unit tests |
| The crash dialog after a real crash (a start-up crash of 1.1.0, fixed since) | ✅ seen on screen with its saved report |
| Custom alert rule added on screen and raised by a real sensor; sent on to the phone | ✅ verified |
| Windows notifications, the history page, the alert dialog, Report a problem and the curve editor on screen | ⚠️ not yet tested on screen (Windows held notifications back during the test) |
| Welcome, What is new, result sheets, alert, PawnIO setup and crash dialogs; overview with 2 to 12 modules at 760 to 1600 pixels | ✅ verified (off-screen, light and dark, synthetic hardware for the larger racks) |
| Every page and dialog of 1.0 (Settings categories and search, Test page states, certificates, reports, comparison, diagnostic bundle, Trust and privacy, calibration wizard, alert actions, sensor customization, backup and restore sheets, safe mode banner, portable rows, Energy and Health) at 760, 1120 and 1600 pixels | ✅ verified (off-screen, light and dark, sample data); Settings search, backup and restore, the safe mode banner, Energy, Health, Game lab and Timeline also used in the running application with the test PC's real data; ⚠️ the rest not yet clicked through |
| Display scaling above 100 % with the Bench interface | ⚠️ not yet tested (the code was audited; off-screen renders cannot change the DPI) |
| Keyboard paths: Ctrl+1 to Ctrl+8, Esc and F10 in the running application | ✅ verified |
| Tab order in dialogs and screen reader names | ⚠️ checked in the code; not yet tried with a screen reader |
| Stability tests: processor, core by core, memory, graphics card (D3D11 compute and video memory) and power, short runs on the test PC with 0 errors | ✅ verified (8 to 15 s runs) and unit tests |
| A 30-minute processor stability run (medium, 28 threads): passed with 0 wrong results and 0 WHEA errors, about 10,500 MB/s verified work, 44 °C average and 49 °C peak at 56 W average; its certificate's page, image and data verified | ✅ verified (requires administrator) |
| A 60-minute run; a run at Extreme intensity; a real Windows hardware error (WHEA) | ⚠️ not yet tested (WHEA parsing is covered by unit tests) |
| Certificates: checksum, verification of the image, page and data, refusal of an edited file | ✅ unit tests; rendered off-screen from sample data |
| Quick benchmarks and storage speed (temporary file) on the test PC | ✅ verified (short runs) and unit tests |
| Sensor confidence, quality marks, customization and corrections | ✅ unit tests; marks and dialogs rendered off-screen |
| Stuck, jumping and gap thresholds on real sensors over days | ⚠️ unit tests only |
| Calibration wizard with a real wall meter or probe thermometer | ⚠️ not yet tested (rendered off-screen) |
| Alert actions: sound, program, sleep and shut down | ✅ unit tests; ⚠️ sleep and shut down never executed |
| Hardware report on the test PC (without administrator rights); PC health report, comparison and diagnostic bundle | ✅ verified (hardware report) and unit tests; the others from sample data |
| Upgrade: every data file and settings key from 0.12 onwards read by 1.0; a settings file that cannot be read is set aside, not deleted | ✅ unit tests |
| Safe mode with `--safe` and on its own after two unclean starts in 15 minutes; Start normally | ✅ verified on screen |
| Backup and restore: a backup of the real data saved, a setting changed, the backup restored with the automatic restart; the setting was back and the replaced files kept in Backups | ✅ verified on screen |
| Portable mode | ✅ unit tests; the data folder next to the program was chosen and created; ⚠️ not run in full, as one copy per Windows session runs and the installed copy was open |
| Intel PL1 150 W, tau 28 s, PL2 225 W, TDP 125 W, IccMax 380 A, per-core VIDs and limit flags read on the test PC; microcode 0x12F and BIOS F9 in the report | ✅ verified (requires administrator) |
| RTX 3070 power limit (270 W) and NVML limit flags | ✅ verified |
| Recording: Record and Stop in the running application, and a 40-second recording under real CPU load with Deep tier | ✅ verified |
| Fan control switch: switching off in the running application handed control back and was logged | ✅ verified |
| Installing an update in place, and automatic updates: download, checksum, staging and file swap | ✅ unit tests and an end-to-end run of the real executable (an update from GitHub needs the next release) |
| Run On Windows Startup: turning it on created the logon task (highest privileges, no time limit) for the running program, a new start read it back as on, turning it off removed it | ✅ verified (requires administrator) |
| Remote web access with token | ⚠️ not yet tested |
| GPU engine loads and video memory through D3D (RTX 3070, without administrator rights): matches Windows' own counters | ✅ verified |
| Network adapters: speed and data transferred | ✅ verified |
| No battery on a desktop: the battery group stays empty | ✅ verified |
| AMD Ryzen through PawnIO, the Ryzen SMU power table, memory temperatures over SMBus, Super I/O chips and boards ported from LibreHardwareMonitor, ASUS and Framework embedded controllers, Radeon, Intel GPUs, laptop batteries, USB coolers and power supplies | ⚠️ unit tests only; reports from real hardware are welcome |
| Prometheus `/metrics` from the real web server and real sensors (404 while off, valid exposition when on); format and escaping | ✅ verified and unit tests |
| MQTT: real sensors published to a local test broker with discovery, availability, last will and DISCONNECT on exit; client against an in-process broker (TLS, refusals, drops, reconnect with backoff) | ✅ verified and unit tests |
| MQTT with a real Mosquitto broker and Home Assistant | ⚠️ not yet tested |
| In-game overlay: real sensors written to an RTSS-format shared memory block, slot claimed and released | ✅ verified and unit tests |
| In-game overlay with real RivaTuner Statistics Server in a game | ⚠️ not yet tested |
| CSV logging with a sensor selection and units in the header | ✅ verified |
| Energy: wall power estimate from the real CPU, RTX 3070, memory and drives (about 82 W idle at Base tier); Elering exchange prices for Estonia (192 quarter hours) | ✅ verified (no wall meter comparison yet) and unit tests |
| Energy page, overview power readout, Settings › Energy; drive wear, throttling log and network data usage | ✅ verified (off-screen, light and dark, sample data) and unit tests |
| Drive wear forecast, network data usage and throttling log over real weeks; Intel PL1/PL2 flags at idle | ⚠️ unit tests only so far |
| Game lab: event session, frame math (lows as PresentMon and CapFrameX P1), game detection, sessions, bottleneck hints, overlay line, game fan profile | ✅ unit tests and off-screen renders; two real game sessions recorded on the test PC (17 and 65 minutes, DXGI flip model, 76.6 and 92.2 FPS average, energy per session); ⚠️ not yet compared with PresentMon |
| Long sensor history (storage format, crash recovery, pruning), timeline, What changed and Unusual lately | ✅ unit tests and off-screen renders; the test PC's BIOS, microcode, graphics driver and drives were read for the timeline; ⚠️ not yet run for weeks on real hardware |
| PC doctor: crashes and restarts, power supply telemetry and rails, BIOS and driver changes | ✅ unit tests and off-screen renders; the test PC's real history read from the Windows logs (10 unexpected restarts and a blue screen since September 2026); ⚠️ no USB power supply tested |
| Multi-sensor fan curves and the curve tuner | ✅ unit tests with simulated fans and temperatures, off-screen renders; on real fans: the tuner stepped the CPU fan from 100 % to 0 % (1,480 → 375 RPM) under its test load and proposed a curve, and a CPU-and-GPU curve with ramps drove the CPU fan through a 30-minute run (requires administrator); ⚠️ the test load (about 60 W on this processor) was too light for the tuner to find a real limit |
| Cooling efficiency score and thermal map | ✅ unit tests and off-screen renders; ⚠️ reference ranges not yet checked against real PCs |
| Desktop widgets (and the move from the gadget), sensor panel and panel designer | ✅ unit tests, off-screen renders and an off-screen designer run; on screen: a widget shown from the menu and the sensor panel opened in a window; ⚠️ dragging, snapping, click-through, several monitors and a real second screen not yet tried |
| Overview layout editor, display profiles, four styles and seven accents | ✅ unit tests and off-screen renders in every style, light and dark, at 760, 1120 and 1600 pixels; a module dragged with the mouse on screen, and Reset |
| PCs on your network, pairing, QR code, installable phone dashboard | ✅ unit tests (the QR code against an independent decoder) and web tests; ⚠️ not yet tried with two real PCs or a real phone |
| Phone notifications (ntfy, Discord, Home Assistant, webhook) and the CO₂ estimate | ✅ unit tests with fake services; the test message and an alert delivered through the real ntfy.sh (read back from the topic; no computer name); hourly CO₂ values for Estonia downloaded from Energy-Charts by the application and shown on the Energy page; ⚠️ Discord, Home Assistant and webhooks not tried with real services |
| ARM64 | ⚠️ untested |

"Verified" means it was run on the test PC above; "off-screen" means the page
was rendered by a test harness without opening a window; "unit tests" means
automated tests only (2,887 tests in `tests/OpenHardwareMonitor.Tests`, all
passing). What comes next is in the [roadmap](ROADMAP.md).

Reports from other hardware are welcome. Please include the output of
`tools/SensorDump`, or a report from ⋯ › Hardware report.

## License

Mozilla Public License 2.0; see [LICENSE](LICENSE), and [NOTICE.md](NOTICE.md)
for the bundled components and their licences. The original Open Hardware
Monitor is copyright © 2009–2020 Michael Möller and contributors. Much of the hardware
support since 0.14 comes from
[LibreHardwareMonitor](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor)
(MPL 2.0), copyright LibreHardwareMonitor and contributors. USB devices use
[HidSharp](https://www.zer7.com/software/hidsharp) (Apache 2.0).

To report a security problem, see [SECURITY.md](SECURITY.md); to contribute,
see [CONTRIBUTING.md](CONTRIBUTING.md) and the
[code of conduct](CODE_OF_CONDUCT.md).
