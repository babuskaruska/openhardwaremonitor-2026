# Verification status

What was checked on real hardware, what only by automated tests, and what is still open.

[Back to the README](../README.md)

Which processors, graphics cards, motherboard chips and devices are verified on real hardware, and which are only recognised by the code, is listed in [docs/HARDWARE.md](HARDWARE.md). To help verify yours, send a [hardware report](https://github.com/babuskaruska/ohm-bench/issues/new?template=hardware-report.yml).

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
| Fan control on other hardware (every motherboard chip but the ITE IT8689E, AMD graphics cards, NZXT Kraken): from 1.1.3 only after **Experimental fan control** is turned on in Settings, and marked experimental on the Fans page | ⚠️ experimental: not checked on real hardware; the consent itself has unit tests |
| Guided full sensor access setup: status and dialog against the real PawnIO 2.2.0 installation | ✅ verified (the winget install and module download were not run) |
| Full sensor access setup from 1.1.3: as administrator, winget is started with the user's normal rights (PawnIO's installer asks for its own), and the PawnIO page opens in the normal browser | ✅ unit tests; ⚠️ not yet run as administrator |
| Update check against the real GitHub release | ✅ verified |
| Alert engine: debounce, cooldown, recovery, media-error baseline, custom rules | ✅ unit tests |
| The crash dialog after a real crash (a start-up crash of 1.1.0, fixed since) | ✅ seen on screen with its saved report |
| Custom alert rule added on screen and raised by a real sensor; sent on to the phone | ✅ verified |
| Windows notifications from alerts | ✅ seen on the test PC |
| The history page, the alert dialog, Report a problem and the curve editor on screen | ⚠️ not yet tested on screen |
| Welcome, What is new, result sheets, alert, PawnIO setup and crash dialogs; overview with 2 to 12 modules at 760 to 1600 pixels | ✅ verified (off-screen, light and dark, synthetic hardware for the larger racks) |
| Every page and dialog of 1.0 (Settings categories and search, Test page states, certificates, reports, comparison, diagnostic bundle, Trust and privacy, calibration wizard, alert actions, sensor customization, backup and restore sheets, safe mode banner, portable rows, Energy and Health) at 760, 1120 and 1600 pixels | ✅ verified (off-screen, light and dark, sample data); Settings search, backup and restore, the safe mode banner, Energy, Health, Game lab and Timeline also used in the running application with the test PC's real data; ⚠️ the rest not yet clicked through |
| Display scaling above 100 % with the Bench interface | ⚠️ not yet tested (the code was audited; off-screen renders cannot change the DPI) |
| Keyboard paths: Ctrl+1 to Ctrl+8, Esc and F10 in the running application | ✅ verified |
| Tab order in dialogs and screen reader names | ⚠️ checked in the code; not yet tried with a screen reader |
| Stability tests: processor, core by core, memory, graphics card (D3D11 compute and video memory) and power, short runs on the test PC with 0 errors | ✅ verified (8 to 15 s runs) and unit tests |
| A 30-minute processor stability run (medium, 28 threads): passed with 0 wrong results and 0 WHEA errors, about 10,500 MB/s verified work, 44 °C average and 49 °C peak at 56 W average; its certificate's page, image and data verified | ✅ verified (requires administrator) |
| A 30-minute power run at Extreme intensity (processor on 28 threads and graphics card together, 1.1.1): passed with 0 wrong results and 0 WHEA errors; processor 63 °C peak at about 84 W (held at about 3.5 GHz by a limit outside OHM Bench, Windows' own counter agreed), graphics card 86 °C peak, held back by heat 91 % of the run, whole PC about 400 W | ✅ verified once (requires administrator) |
| A 60-minute run; a real Windows hardware error (WHEA) | ⚠️ not yet tested (WHEA parsing is covered by unit tests) |
| Certificates: checksum, verification of the image, page and data, refusal of an edited file | ✅ unit tests; rendered off-screen from sample data |
| Stability tests as a method: from 1.1.3 the Test page and every new certificate (data, page and image) say *experimental*, because no run has yet caught a real fault; certificates from 1.1.2 and earlier still verify | ⚠️ experimental: passing runs only, no known faulty part tested yet; the mark has unit tests and was seen on the test PC (page, new certificate, and a 1.1.1 certificate still verifying) |
| Quick benchmarks and storage speed (temporary file) on the test PC | ✅ verified (short runs) and unit tests |
| Sensor confidence, quality marks, customization and corrections | ✅ unit tests; marks and dialogs rendered off-screen |
| Stuck, jumping and gap thresholds on real sensors over days | ⚠️ unit tests only |
| Calibration wizard with a real wall meter or probe thermometer | ⚠️ not yet tested (rendered off-screen) |
| Alert actions: sound, program (as administrator only a confirmed program file, unchanged since; from 1.1.3), sleep and shut down | ✅ unit tests; ⚠️ sleep and shut down never executed; the 1.1.3 file check not yet run in the application |
| Hardware report on the test PC (without administrator rights); PC health report, comparison and diagnostic bundle | ✅ verified (hardware report) and unit tests; the others from sample data |
| Upgrade: every data file and settings key from 0.12 onwards read by 1.0; a settings file that cannot be read is set aside, not deleted | ✅ unit tests |
| Safe mode with `--safe` and on its own after two unclean starts in 15 minutes; Start normally | ✅ verified on screen |
| From 1.1.3, as administrator: no write, move or delete in the data folder goes through a junction or link, or changes a file with other hard links | ✅ unit tests with real junctions and hard links; ⚠️ not yet run as administrator |
| Backup and restore: a backup of the real data saved, a setting changed, the backup restored with the automatic restart; the setting was back and the replaced files kept in Backups | ✅ verified on screen |
| Setup over a 1.1.1 copy and the data folder move (1.1.3): setup installed `OHMBench.exe` per user; the first start moved the data folder to `OHMBench` whole (settings, history, certificates kept) and the title says *public beta* | ✅ verified on the test PC (CI build of c0e010a) |
| Portable mode | ✅ unit tests; the data folder next to the program was chosen and created; ⚠️ not run in full, as one copy per Windows session runs and the installed copy was open |
| Intel PL1 150 W, tau 28 s, PL2 225 W, TDP 125 W, IccMax 380 A, per-core VIDs and limit flags read on the test PC; microcode 0x12F and BIOS F9 in the report | ✅ verified (requires administrator) |
| RTX 3070 power limit (270 W) and NVML limit flags | ✅ verified |
| Recording: Record and Stop in the running application, and a 40-second recording under real CPU load with Deep tier | ✅ verified |
| Fan control switch: switching off in the running application handed control back and was logged | ✅ verified |
| Installing an update in place, and automatic updates: download, checksum, staging and file swap | ✅ unit tests and an end-to-end run of the real executable (an update from GitHub needs the next release) |
| Run On Windows Startup: turning it on created the logon task (highest privileges, no time limit), a new start read it back as on, turning it off removed it | ✅ verified up to 1.1.2 (requires administrator) |
| Run On Windows Startup from 1.1.3: the task starts the copy in Program Files, made after checking the signed checksums; an older task is moved to it; turning it off removes the copy | ✅ unit tests; on the test PC a 1.1.3 development build moved the 1.1.1 task off the executable on the Desktop, refused to make a copy it could not check against a signed release, said so and turned the option off; ⚠️ a copy made from a signed release and a real sign-in not yet verified |
| Remote web access with token | ✅ unit tests of the access check (this PC, other devices, wrong or missing token, DNS rebinding) and of New pairing code (1.1.3); ⚠️ not yet tested from another device |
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
| Cooling health: learning how warm each part runs, and Watch or Worse when the same work runs warmer later (dust, paste, a failing fan) | ✅ unit tests and simulations over months of data; ⚠️ not yet seen on a real PC whose cooling got worse |
| Cooling efficiency score and thermal map | ✅ unit tests and off-screen renders; ⚠️ reference ranges not yet checked against real PCs |
| Desktop widgets (and the move from the gadget), sensor panel and panel designer | ✅ unit tests, off-screen renders and an off-screen designer run; on screen: a widget shown from the menu and dragged on the desktop, the sensor panel opened in a window; ⚠️ click-through, several monitors and a real second screen not yet tried |
| Overview layout editor, display profiles, four styles and seven accents | ✅ unit tests and off-screen renders in every style, light and dark, at 760, 1120 and 1600 pixels; a module dragged with the mouse on screen, and Reset |
| PCs on your network, pairing, QR code, installable phone dashboard | ✅ unit tests (the QR code against an independent decoder) and web tests; ⚠️ not yet tried with two real PCs or a real phone |
| Phone notifications (ntfy, Discord, Home Assistant, webhook) and the CO₂ estimate | ✅ unit tests with fake services; the test message and an alert delivered through the real ntfy.sh (read back from the topic; no computer name); hourly CO₂ values for Estonia downloaded from Energy-Charts by the application and shown on the Energy page; ⚠️ Discord, Home Assistant and webhooks not tried with real services |
| ARM64 | ⚠️ untested |

"Verified" means it was run on the test PC above; "off-screen" means the page
was rendered by a test harness without opening a window; "unit tests" means
automated tests only (2,974 tests in `tests/OpenHardwareMonitor.Tests`, all
passing). What comes next is in the [roadmap](../ROADMAP.md).

Reports from other hardware are welcome. Please include the output of
`tools/SensorDump`, or a report from ⋯ › Hardware report.
