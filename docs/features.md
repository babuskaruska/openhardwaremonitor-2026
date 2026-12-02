# Features

Everything OHM Bench does, what changed since the original 0.9.6, and how light it runs.

[Back to the README](../README.md)

## What it does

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
- **Motherboards**: Super I/O fans, voltages and temperatures recognised on
  **more than 400 boards** from ASUS, MSI, Gigabyte, ASRock, EVGA, Biostar and
  others, with ITE, Nuvoton, Fintek and Winbond chips (one board checked on
  real hardware so far; see [verification](verification.md)). **ASUS embedded controller** sensors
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
- **Fan control** for motherboard and NVIDIA fans (checked on the ITE IT8689E
  and an RTX 3070; other chips, AMD cards and the NZXT Kraken are experimental
  and need **Experimental fan control** in Settings):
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
    first (see [docs/fan-safety.md](fan-safety.md)).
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
  limit) with its evidence. See [Game lab](guide.md#game-lab-fps-and-1--lows).
- The frame rate and 1 % low as the first line of the **in-game overlay**
  (RivaTuner Statistics Server).
- A **fan profile for games**: stronger cooling while a game runs, quiet at the
  desktop, switched by itself (off until you turn it on).

**Testing**
- **Stability tests** on the Test page (Ctrl+6): processor, core by core (for
  an undervolt or Curve Optimizer offset), memory, graphics card and power
  (processor and graphics card together). Every result is checked, safety
  limits stop a run by themselves, and Windows hardware errors (WHEA) are
  counted. The tests and their certificates are marked *experimental* until a
  run has caught a real fault. See [Stability tests and benchmarks](guide.md#stability-tests-and-benchmarks).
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
  [docs/translation.md](translation.md)).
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
  [Energy and electricity cost](guide.md#energy-and-electricity-cost).
- **SSD wear forecast, network data per month and a throttling log**: see
  [Drives, throttling and network data](guide.md#drives-throttling-and-network-data).
- **Cooling health**: learns over months how warm each part runs at each load
  and tells you when cooling gets worse (dust, dried thermal paste, a weaker
  fan or pump). See [Cooling health](guide.md#cooling-health).
- **Sensor history** for 24 hours on every sensor, and a **long history**
  of up to a year for the important ones, with **same-load comparisons**
  against a week, a month and a year ago. See
  [Long history and the timeline](guide.md#long-history-and-the-timeline).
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

**Integrations** (all off until you turn them on; see [Integrations](integrations.md#integrations))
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
  (`gh attestation verify`, see [SECURITY.md](../SECURITY.md)).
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
  [docs/design-language.md](design-language.md)). It is modelled on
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
    [Fan control](guide.md#fan-control)).
  - **Lighting:** RGB effects for every device OpenRGB supports, with live
    previews (see [RGB lighting](guide.md#rgb-lighting)).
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
  [Access tiers](faq.md#access-tiers)).
- **Alerts** with Windows notifications (see [Alerts](guide.md#alerts)).
- **24-hour sensor history** (see [Sensor history](guide.md#sensor-history)).
- **Ready for long runs:** update notifications, crash reports, an application
  log and Report a problem (see
  [Long runs and problem reports](guide.md#long-runs-and-problem-reports)).
- **Export for AI:** a diagnostics snapshot in one click (see below).
- Settings are stored in `%LOCALAPPDATA%\OHMBench\`, not next to the
  executable. Logs are in `%LOCALAPPDATA%\OHMBench\Logs`
  (Settings → Logging → Log folder). Up to 1.1.2 the folder was called
  `OpenHardwareMonitor`; 1.1.3 renames it once at its first start, with
  everything in it.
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
