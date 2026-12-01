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
verified by the community. Code signing through the SignPath Foundation is
prepared and waits for the programme's approval (see *Throughout*).

- **Signed updates:** every release's checksum list is signed with a key only
  the release workflow holds; the application checks the signature with the
  public key built into it and installs nothing unsigned.
- **A new name:** Open Hardware Monitor 2026 becomes OHM Bench; the program
  file, data, settings and integrations stay as they are
  ([docs/naming.md](docs/naming.md)), and the repository moves to
  babuskaruska/ohm-bench after the release.
- **Hardened release pipeline:** GitHub Actions pinned to exact commits and
  kept current by Dependabot; build provenance attestations on every file;
  code signing through the SignPath Foundation programme once approved.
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

OHM Bench has many features and has been verified on one PC. The next
releases are about proving what exists, not adding more. Every feature
stays; each gets an honest status (verified, partly verified, experimental)
in [docs/verification.md](docs/verification.md) and in the app.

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

## 📋 1.1.3 — Security and safety (fixes only)

- **Hardening of elevated start-up and updates**, with tests. Details are
  published with the fix (see [SECURITY.md](SECURITY.md)).
- **Fan control on chips not yet verified on real hardware** (all but the
  ITE IT8689E and NVIDIA graphics cards) needs a separate opt-in marked
  experimental.
- **Stability tests and certificates** say "experimental" until the method has
  caught a real fault (an undervolt, a too-fast memory profile or a faulty
  module).
- **Web server:** a New pairing code button and a clear note that access from
  other devices uses plain HTTP; tests for the access checks.
- **Honest labels:** README, website and window title say *public beta*; the
  README leads with cooling health and energy cost; the FAQ lists every
  service the app can contact.
- **Tests that pass without running** report as skipped.
- **Process:** pull requests only build and test, the SDK is pinned
  (`global.json`), ARM64 is built for releases only, and `master` changes
  only through a pull request with green CI.

## 📋 1.2 — Trust (January–February 2027)

- **One name everywhere:** repository, executable and data folder renamed
  (`ohm-bench`, `OHMBench.exe`) with a one-time move of settings, before the
  code signing certificate is tied to the repository. Older versions must
  still find the update.
- **Code signing** (SignPath Foundation application sent); every release
  checked with Microsoft Defender and VirusTotal before publishing.
- **Hardware report in one click:** with the user's consent, an anonymous
  sensor snapshot; every report becomes a replayed regression test.
- **A one-week experiment:** can `LibreHardwareMonitorLib` from NuGet be the
  sensor base instead of a hand-maintained copy? A written decision either
  way.
- **Verify every partly verified feature** on real hardware: Game lab against
  PresentMon or CapFrameX, the wall-power estimate against a plug-in meter, a
  real OpenRGB device, a real Mosquitto and Home Assistant, two real PCs and a
  phone, display scaling above 100 %, Narrator, a real health report.
- **What blocks trimming goes:** Reflection.Emit P/Invoke, the Task Scheduler
  COM layer, reflection-based JSON; `LibraryImport` or CsWin32 instead of
  `DllImport`.
- **Dead code goes** (Unix and Mono remains, the empty timer, `Collections/`);
  no feature is removed. T-Balancer, Heatmaster and ARM64 stay, marked
  untested.
- **Tests:** categories (Slow, Integration, Perf), xUnit v3 and
  Microsoft.Testing.Platform, `TimeProvider` instead of fixed waits, mutation
  testing (Stryker.NET) on safety and fan code, the 20 slowest tests printed
  in CI.
- **Reproducible builds:** lock files, central package versions,
  `ContinuousIntegrationBuild`, an SBOM with every release.
- **Every `catch (Exception)` logs.**
- **An independent security review** before gate 2.
- **The first ten users**, starting with Estonian communities.
- Polish and German translations marked as waiting for a native speaker's
  review.

## 📋 1.3 — The core (March–April 2027)

- **Sensor snapshots:** the sensor thread never waits for the window, and
  consumers read a copy outside the hardware lock.
- **Modules** instead of 44 MainForm partial files: each feature registers
  itself through one interface.
- **A small elevated core (NativeAOT)** for sensors and fans, reached over a
  named pipe with three commands: read a snapshot, set a fan, hand fans back.
  The window and every network feature run without administrator rights.
- **The fan watchdog as a small native program.**
- **A smaller download**, measured before and after.
- **Fuzz tests** for the pipe protocol and every parser.

## 📋 2.0 — A new face (from May 2027)

- **Pages in a web view (WebView2)**, one at a time, starting with a 3D
  thermal map; memory and opening time measured for each, and the GDI page
  removed when the web page is as good.
- **Server-sent events and gzip** for the web API.
- **Motherboard tables as signed data files** that can be updated without a
  release.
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

Ideas and hardware reports are welcome as
[issues](https://github.com/babuskaruska/openhardwaremonitor-2026/issues).
