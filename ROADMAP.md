# Roadmap

OHM Bench aims to be one trustworthy application for what
today takes several: a sensor monitor, fan control, drive health, stability
testing and energy cost, and to explain what the numbers mean.

Principles, in this order:
1. **Accurate.** Every reading says whether it is measured, estimated,
   calibrated or unsupported. Nothing is guessed silently.
2. **Stable and safe.** No kernel driver of our own; safety limits on
   everything that loads or controls hardware; a safe mode and roll-back.
3. **Private.** Everything stays on the PC. Network use is opt-in and listed.
4. **Light.** About 1 % of one CPU core at idle, and it should stay there.
5. **Then** beautiful and smart.

Every diagnostic conclusion shows its **evidence, confidence and limits**.
The application never calls a part faulty on too little sensor data.

Status: ✅ released · 🔨 in progress · 📋 planned.

## ✅ Released so far (0.10 – 0.17)

Sensors for current Intel and AMD processors, NVIDIA, AMD and Intel graphics,
400+ motherboards, memory, NVMe and SATA drives, network, batteries and USB
coolers; fan control with curves; RGB lighting through OpenRGB; alerts;
recording and Export for AI; web dashboard, Prometheus, MQTT/Home Assistant
and an in-game overlay; cooling health over months; whole-PC power and
electricity cost with exchange prices; SSD wear forecast, network data usage
and a throttling log; verified in-place updates with automatic roll-back.

## ✅ 1.0 — Everything in one place

- Settings in clear categories, with search.
- **Test page:** processor, core-by-core, memory, graphics card and power
  stability tests that check results, not only heat; Windows hardware error
  (WHEA) monitoring; safety limits; **certificates** for passed 30- and
  60-minute runs; quick benchmarks with history; storage speed test;
  **automatic comparison** of every new benchmark with earlier runs, so a
  loss of performance is noticed.
- **Test history:** every stability run is kept, with its result and any
  Windows hardware errors, so memory and processor stability can be followed
  over time (for example after a BIOS update or a new memory setting).
- **Sensor confidence and data quality:** every reading marked measured,
  estimated, calibrated or unsupported, with its quality: gaps, unstable or
  stuck readings, and the limits of the measurement.
- Sensor customisation: rename, hide, offsets, an average column, reset of
  minimum, maximum and average.
- **Calibration wizard:** step by step, compare a reading with a physical
  meter (a plug-in wall meter for power, a probe thermometer for a
  temperature) and store the correction, marked as calibrated.
- Alert actions: run a program, play a sound, sleep or shut down.
- **Hardware report and PC health report:** full inventory (HTML, CSV, XML)
  and a health report with component health, sensor coverage, problems found
  and test results, measured values clearly apart from estimates. Useful when
  selling or buying a used PC. **Compare two reports**, for example before and
  after a repair or an upgrade.
- **Diagnostic bundle:** one ZIP with the inventory, chosen sensor history,
  benchmarks, the health report and relevant Windows hardware errors; you
  choose exactly what goes in.
- **Trust Center** (Settings › Trust and privacy): what the application can access, what it stores and
  where, what uses the network, update verification and driver status.
- Back up and restore all settings and learned data; **portable mode**
  (data next to the executable).
- **Safe mode and recovery:** start without fan control, lighting and
  integrations after repeated crashes or on request; fan profiles that return
  to automatic when temperatures run away.
- Upgrade tests: every data file and setting from 0.12 onwards survives an
  update.
- A full audit of hardware access, safety, data, updates, security and the
  interface.

## ✅ 1.0.1 — Trust and safety first

Released on 30 November 2026. Before new features: updates that cannot be
faked, fans that stay safe when something goes badly wrong, and real hardware
verified by the community. Code signing through the SignPath Foundation was
prepared; the programme declined the first application in December 2026 (see
1.2).

- **Signed updates:** every release's checksum list is signed with a key only
  the release workflow holds; the application checks the signature with the
  public key built into it and installs nothing unsigned.
- **A new name:** Open Hardware Monitor 2026 becomes OHM Bench; the program
  file, data, settings and integrations stay as they are
  ([docs/naming.md](docs/naming.md)), and the repository moves to
  babuskaruska/ohm-bench after the release.
- **Hardened release pipeline:** GitHub Actions pinned to exact commits and
  kept current by Dependabot; build provenance attestations on every file;
  code signing prepared for the SignPath Foundation programme.
- **Fan safety when things go wrong:** a small watchdog hands the fans back to
  the hardware's own control when OHM Bench is killed or stops
  responding; a fan that loses its temperature sensor goes to a safe speed; at
  start, fans left in manual mode by a crash are reset first. Tested by
  killing and freezing the application and removing sensors on purpose.
- **Help verify your hardware:** one button collects an anonymous hardware and
  sensor report, shows exactly what is in it, and opens a ready-made report on
  GitHub; the goal is physically verified support for Intel, AMD, NVIDIA,
  Radeon and many boards.
- **Check my PC:** one button with a plain answer: what is fine, what needs
  attention, what could not be measured, and how sure each conclusion is.
- **Before and after maintenance:** "I am about to clean or repaste" saves a
  snapshot and a new cooling baseline; afterwards the application shows
  whether temperatures really improved, at the same loads.
- **Lighter in the tray:** when the window stays hidden, the interface frees
  what it does not need, so the background cost is as small as possible.

## ✅ 1.1.0 — Games, history, the desktop, smart cooling and several PCs

Most of what was planned as 1.1 to 1.5 arrives together in 1.1.0. Each part
is covered by automated tests and was checked as off-screen renders; most of
it has not yet run on real hardware (see the README's verification status).

**Game lab** (planned as 1.1)
- ✅ Frame rate, frame times, 1 % and 0.1 % lows (PresentMon method, no
  injection into games), also in the in-game overlay.
- ✅ Game sessions per game: average frame rate, lows, temperatures, power,
  energy and cost.
- ✅ Bottleneck hints (graphics card, processor, heat, power limit) with
  their evidence.
- ✅ Performance per watt.
- ✅ One-click game profile: a quiet desktop profile and stronger cooling
  while a game runs, switched automatically.
- ✅ Game lab as an overview module in the Gaming display profile.

**Long history and the PC doctor** (planned as 1.2)
- ✅ Sensor history over 7, 30, 90 or 365 days, with the sampling interval
  and a storage limit you choose.
- ✅ Crash analysis: Windows crashes, unexpected restarts and hardware errors
  next to the temperatures and power at that moment.
- ✅ Timeline of benchmarks, BIOS, driver, Windows and hardware changes
  (detected automatically), tests, maintenance and problems.
- ✅ Temperature anomalies against earlier readings at a similar load.
- ✅ Compare with the past: the same load a week, a month or a year ago.
- ✅ Power supply indicators: rail drift and anomalies, marked approximate
  when read through the motherboard, and USB power supply diagnostics (load,
  efficiency, temperature, fan).
- ✅ Before and after a BIOS or driver change, at the same load.
- ✅ An automatic problem timeline in words, always with the evidence.

**Desktop and panels** (planned as 1.3)
- ✅ Desktop widgets: on the desktop or on top, click-through, your choice of
  cards (they replace the old gadget).
- ✅ A sensor panel for a small second screen, with four ready-made panels
  and a designer.
- ✅ A customisable overview: drag, hide and widen modules, favourites, a
  layout per window width.
- ✅ Styles (Bench, Minimal, Professional, Ultra Dark) and seven accents,
  without making the application heavier.
- ✅ Display profiles for gaming, troubleshooting, everyday use and a small
  screen.

**Smart cooling** (planned as 1.4)
- ✅ A fan curve tuner that finds the quietest curve for a target
  temperature, only when you start it and within safety limits.
- ✅ A cooling efficiency score and a 2D thermal map.
- ✅ Fan curves from several sensors at once.

**Several PCs and your phone** (planned as 1.5)
- ✅ Every PC on the home network on one page, paired with a code.
- ✅ An installable phone dashboard, paired by QR code.
- ✅ Opt-in notifications through ntfy, Discord, Home Assistant or a webhook.
- ✅ The CO₂ footprint of the electricity used.

## ✅ Also in 1.1.0

- **Long-term reliability score** (0 to 100) in Check my PC, on the Health
  page and in the PC health report, always with the data it rests on and what
  was not measured; no score on too little data.
- **Fan wear:** each fan's speed at the same setting over weeks.
- **The PC doctor on the long history**, so readings before older crashes and
  restarts are found too; **Check my PC** uses every source, one item per issue.
- **The curve tuner for NVIDIA graphics card fans.**
- **Drive activity** (busy %, read and write speed) without administrator rights.
- **What is supported on this PC:** every part, verified or recognised, what it
  reads and what needs PawnIO.
- The hour of the daily phone summary is a setting.
- **Translations:** English (default), Estonian, Polish and German, with a
  simple way to add more languages (docs/translation.md).

## ✅ 1.1.1 — Fixes from a full audit and real-hardware testing

- A start-up crash, fan-safety and stale-reading fixes, and faster settings
  search; see the release notes.
- Verified on the test PC: fan detection, profiles, the curve tuner and a
  multi-sensor curve on real fans, a 30-minute stability run, game sessions,
  backup and restore, safe mode, phone notifications through ntfy, hourly CO₂,
  desktop widgets and Windows notifications (docs/verification.md).

## ✅ 1.1.2 — Installer, Scoop and a website

- An installer (`OHM-Bench-Setup.exe`, per user or for all users) next to the
  single executable, a Scoop bucket in this repository, winget manifests ready
  to submit, and a project website. No changes to the application itself.

## How the next months work

OHM Bench is a technically strong public beta: it has many features, one
daily user who wrote it, and has been verified on one PC. The next six months
go to trust, not to new features. Three decisions:

1. **Every feature stays.** Each gets an honest status (verified, partly
   verified, experimental) in [docs/verification.md](docs/verification.md)
   and in the app.
2. **Prove what exists before adding more.** No new features until ten people
   outside the project use OHM Bench on at least five different motherboards.
3. **Architecture before looks.** A small elevated core is split from
   everything else before a 3D view or a new interface.

**Where OHM Bench can be the best:** cooling health over weeks (dust, dried
thermal paste, a tired fan) and what the PC costs at exchange electricity
prices, in one open-source program with safe fan control. The first audience
is Estonia and the Nordic countries, where exchange-price electricity and the
Estonian translation matter; ten real users there are worth more than a
thousand downloads by bots.

A phase ends when a measurable condition is met, not on a date:

| Gate | Condition |
|---|---|
| 1 (after 1.1.3) | No known privilege-escalation issue; no fan writes on an unverified chip without the user's consent |
| 2 (after 1.2) | Signed executable; 10 users outside the project on at least 5 different motherboards, each with a hardware report |
| 3 (after 1.3) | Only a small core runs as administrator; under 40 MB of memory with the window closed |

Working rules:

1. Code that runs as administrator or writes to hardware is reviewed by
   someone (or a fresh session) that did not write it.
2. At most one release a week; each runs for 48 hours on the test PC first.
3. A new test must fail before the fix it covers.
4. Every claim in the README points to evidence; anything not verified on
   real hardware says so.
5. Code that writes to hardware changes only together with a check on real
   hardware.
6. Work starts from a line on this roadmap.
7. Security issues are described publicly together with their fix.

Measures (the one that matters most each week: how many PCs outside the
project have sent a hardware report):

| Measure | Now | Target | When |
|---|---|---|---|
| Known privilege-escalation issues | open | 0 | Gate 1 |
| Fan writes on an unverified chip without consent | possible | impossible | Gate 1 |
| Users outside the project | about 0 | 10 | Gate 2 |
| Motherboards verified on real hardware | 1 | 5 | Gate 2 |
| Code-signed executable | no | yes | Gate 2 |
| Mutation score on safety and fan code | not measured | at least 70 % | Gate 2 |
| CI time on a pull request | not measured | under 10 minutes | 1.2 |
| Code running as administrator | the whole program | the core only | Gate 3 |
| Memory with the window closed | about 130 MB | under 40 MB | Gate 3 |
| Smallest download | 127 MB | under 20 MB | Gate 3 |

## 📋 1.1.3 — Security, safety, honesty and one name (no new features)

**Security**
- Hardening of elevated start-up, updates and the installer's uninstall, with
  tests for each. Details are published with the fix as a GitHub security
  advisory (see [SECURITY.md](SECURITY.md)).
- Alert programs: the approval also covers the program file itself.
- Web server: a **New pairing code** button, a clear note that access from
  other devices uses plain HTTP (the phone's offline mode needs a secure
  connection and does not work over it), and tests for the access checks.
- Review every place where the elevated program acts on data a normal user can
  change.

**Safety**
- Fan control on chips not yet verified on real hardware (all but the ITE
  IT8689E and NVIDIA graphics cards) needs a separate opt-in marked
  experimental.
- Stability tests and certificates say "experimental", on the certificate
  itself too, until the method has caught a real fault.

**Honesty**
- README, website and window title say *public beta*; the version number
  stays.
- The README leads with cooling health and energy cost, not with the missing
  WinRing0 driver.
- "400+ motherboards" says recognised, with how many are verified.
- The CO₂ figure says it is an estimate based on an estimated power draw.
- The FAQ lists every service the app can contact, and when.
- One evening on the test PC: every ⚠️ line in docs/verification.md that daily
  use already covers is checked and marked.

**One name everywhere** (now, while there are two users)
- Repository `ohm-bench`, executable `OHMBench.exe`, data folder
  `OHMBench`; settings and history move once on the first start, and the
  Start with Windows entry, firewall rule and update asset names follow.
- Before any code signing certificate, which is tied to the repository
  address.
- The two existing installations are updated by hand once; GitHub's redirect
  from the old address is checked anyway.

**Process**
- Pull requests only build and test; the SDK is pinned (`global.json`);
  ARM64 is built for releases only.
- `master` changes only through a pull request with green CI.
- Tests that pass without running (at least six StressSmokeTests) report as
  skipped.

## 📋 1.2 — Trust (January–February 2027)

Goal: a stranger dares to install it, and there is evidence it works on their
hardware.

- **Code signing:** the SignPath Foundation declined the first application
  (December 2026) because the project is not yet widely known. Apply again
  once there are outside users (gate 2 counts them); if that is not enough,
  a paid certificate. Every release checked with Microsoft Defender and
  VirusTotal before publishing.
- **Hardware report in one click:** with the user's consent, an anonymous
  sensor snapshot; every report is stored and replayed as a regression test.
- **A one-week experiment:** can `LibreHardwareMonitorLib` from NuGet be the
  sensor base instead of 30,000+ hand-maintained lines? A written decision
  either way (fan hand-back and NativeAOT are the open questions).
- **Verify every partly verified feature on real hardware:**
  - Game lab against PresentMon or CapFrameX in the same game, difference
    written down;
  - the wall-power estimate and its calibration against a plug-in meter,
    error in per cent written down;
  - stability tests with a deliberately unstable setting (low voltage, a too
    fast memory profile or a faulty module), and a 60-minute run;
  - benchmarks and disk speed against one well-known tool;
  - a real OpenRGB device, a real Mosquitto and Home Assistant;
  - two real PCs and a real phone with the pairing code;
  - alert actions sleep and shut down;
  - a stalled fan restarting (not possible on the test PC's CPU fan);
  - the history page on screen, display scaling above 100 %, Narrator;
  - weeks of real drive wear, network data and throttling data checked for
    plausible numbers;
  - a real health report read critically;
  - a real cooling health chart from the test PC published in the README.
- **What blocks trimming goes:** Reflection.Emit P/Invoke, the Task Scheduler
  COM layer, reflection-based JSON, `Activator.CreateInstance` for drives;
  `LibraryImport` or CsWin32 instead of 151 `DllImport` declarations and the
  repeated Win32 declarations. Then measure `TrimMode=partial`.
- **Dead code goes** (Unix and Mono remains, the empty timer, `Collections/`,
  five copies of `Flatten`); no feature is removed. T-Balancer, Heatmaster
  and ARM64 stay, marked untested.
- **Language catalogues embedded compressed** (about 1 MB smaller).
- **Tests:** categories (Slow, Integration, Perf; timing assertions only in
  Perf), xUnit v3 and Microsoft.Testing.Platform, `TimeProvider` instead of
  fixed waits, in-memory streams instead of temporary folders and sockets
  where possible, mutation testing (Stryker.NET) on safety and fan code, the
  20 slowest tests printed in CI.
- **CI:** x64 and ARM64 in parallel, NuGet cache.
- **Reproducible builds:** lock files, central package versions,
  `ContinuousIntegrationBuild`, an SBOM with every release; analyzers enforced
  (`TreatWarningsAsErrors`, `EnforceCodeStyleInBuild`); modern C# in one
  mechanical commit listed in `.git-blame-ignore-revs`.
- **Every `catch (Exception)` logs.**
- **Memory:** compare `System.GC.ConserveMemory` and non-concurrent GC with
  today's manual young-generation collections.
- **docs/architecture.md** and "good first issue" labels, so others can help.
- **An independent security review** before gate 2.
- **The first ten users**, starting with Estonian communities; each sends a
  hardware report.
- Polish and German translations marked as waiting for a native speaker's
  review.

## 📋 1.3 — The core (March–April 2027)

Goal: only a small core runs as administrator, and under 40 MB stays in
memory with the window closed.

- **Sensor snapshots:** the sensor thread never waits for the window, and
  consumers read a copy outside the hardware lock.
- **Modules** instead of 44 MainForm partial files: each feature registers
  itself through one interface; energy, alerts, reports, health and
  integrations move out of the sensor library into their own project.
- **A small elevated core (NativeAOT)** for sensors and fans, reached over a
  named pipe with three commands: read a snapshot, set a fan, hand fans back.
  The window and every network feature run without administrator rights, and
  `highestAvailable` leaves the manifest.
- **The fan watchdog as a small native program.**
- **A smaller download**, size and memory measured before and after.
- **Fuzz tests** for the pipe protocol and every parser.

## 📋 2.0 — A new face (from May 2027)

Goal: one interface for the phone and the desktop, and hardware support users
can extend.

- **Pages in a web view (WebView2)**, one at a time, starting with a 3D
  thermal map (three.js); memory and opening time measured for each, and the
  GDI page removed when the web page is as good.
- **Server-sent events and gzip** for the web API.
- **Motherboard tables as signed data files** that can be updated without a
  release, so users can add their board without writing C#.
- **An encrypted phone and multi-PC connection** (needs research first: a
  browser does not trust a certificate on a home network).
- **Game library:** find installed games so Game lab lists them before the
  first session (a new feature, so after gate 2).

## Throughout

- **Code signing** of releases (for example through the SignPath Foundation
  programme for open-source projects) and build provenance attestations.
- **Community hardware lab:** an anonymous sensor report and an issue template,
  so AMD, Radeon, Intel Arc and more boards get verified on real hardware.
- A per-device view of what is supported (✅ 1.1.0).
- **Hardware support matrix:** a public list that separates hardware verified
  on a real PC from hardware that is only recognised, kept up to date from
  community reports.
- Translations (✅ 1.1.0: Estonian, Polish, German; more welcome).

## Not planned, and why

- **A chat assistant or cloud analysis inside the app:** it would mean
  sending your data away. Export for AI lets you choose what to share.
- **Cloud accounts, a plugin store, community benchmark comparisons:** they
  need servers and would break the promise that nothing leaves the PC.
  Plugins would also be a security risk.
- **Driver updaters and "one-click optimisation":** these are the traits of
  unwanted software, and nothing measurable comes from them.
- **3D digital twin, upgrade or what-if simulators:** impressive in a demo,
  but without data to make them accurate.
- **Electron, Avalonia or WinUI:** a second complete rewrite; the web view
  that already exists is the one path.
- **A rewrite in Rust or C++:** the problems are not the language.
- **Our own kernel driver:** PawnIO is the right choice.
- **A cloud service, accounts or telemetry by default:** everything stays on
  the PC.
- **Our own phone app:** the web view and ntfy do the same job.

Ideas and hardware reports are welcome as
[issues](https://github.com/babuskaruska/ohm-bench/issues).
