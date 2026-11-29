Open Hardware Monitor 1.0: a stability test lab with certificates, benchmarks and a storage speed test; every reading marked measured, estimated or calibrated; hardware and PC health reports; Settings in categories with search; Trust and privacy; and safe mode, portable mode and backups, so nothing is lost on an update.

## Download

- **OpenHardwareMonitor.exe**: Windows 10 and 11, x64. One self-contained file with no installer and no .NET runtime to install.
- **OpenHardwareMonitor-win-x64.zip**: the same executable with its licence files.
- **OpenHardwareMonitor-win-arm64-experimental.zip**: Windows on ARM. Untested.
- **SHA256SUMS.txt**: checksums for the files above.

From 0.15.0 or later, choose **Install** under Settings › Updates, or let automatic updates install it. From 0.12.0, 0.13.0 or 0.14.0 the same works, but the window can look frozen for a minute while the download runs; wait, it restarts by itself. From an older version, download the exe once and run it: the newer copy takes over Start with Windows.

Your settings, fan curves, alert rules, lighting profiles and everything learned (cooling health, energy, drive wear, network data, throttling log) are kept. To be extra safe, save a backup first under Settings › Data and backup › Back up.

The executable is not code-signed, so SmartScreen may say "Windows protected your PC"; choose **More info**, then **Run anyway**. Settings › Trust and privacy shows the SHA-256 of the running program, to compare with SHA256SUMS.txt.

## New in 1.0.0

- **Test page** (Ctrl+6) with stability tests that check every result, not only the heat:
  - **Processor**: every core runs verified math with the widest instructions it has (AVX2 or AVX-512), at Small, Medium or Extreme intensity;
  - **Core by core**: one core at a time at its highest boost clock, to find the core an undervolt or Curve Optimizer offset does not hold on;
  - **Memory**: most of the free memory, filled and checked with patterns;
  - **Graphics card**: verified compute and video memory through Direct3D 11;
  - **Power**: processor and graphics card together, for the power supply and the cooling.
  - Safety limits stop a run by themselves (just above the processor's own thermal limit, which it is built to run at; a few degrees under the graphics card's; a stopped fan; a power problem); Stop or Esc stops it any time, and the rest of the app stays usable. The result says how long the processor sat at its thermal limit.
  - Windows hardware errors (WHEA) during the run are classified: uncorrected errors and corrected processor, cache or memory errors fail the run; a corrected PCI Express error becomes a note naming the device.
  - Without full sensor access the result says the processor temperature was not measured, instead of claiming no limit was reached.
- **Certificates** for passed 30- and 60-minute runs: an image and a web page with the system, the run and its peaks, and a checksum. **Verify** shows whether a certificate was edited.
- **Test history**: every run is kept with its result, the BIOS version and the memory speed, so "first pass since the BIOS changed" or "failed after the memory speed changed" is visible.
- **Benchmarks** of about a minute (processor on one and all cores, memory bandwidth and latency, graphics card) and a **storage speed** test on a temporary file, each compared with your earlier runs, so a loss of speed is noticed.
- **Sensor confidence**: every reading is marked measured, estimated or calibrated, on the Sensors page, in reports and in the API. Readings that look wrong (stuck, jumping, gaps, out of range) get a mark with the reason.
- **Sensor customization**: rename, hide, correct with a factor and an offset, an average column, and reset of minimum, maximum and average. A **calibration wizard** compares a reading with a plug-in wall meter or a probe thermometer and stores the correction.
- **Alert actions**: besides the notification, an alert can play a sound, run a program, or put the PC to sleep or shut it down after a countdown you can cancel.
- **Reports** (⋯ menu): a **hardware report** (HTML, CSV, XML) without serial numbers unless you ask; a **PC health report** where every verdict lists its evidence, how sure it is and what it cannot tell; **compare two health reports**, for example before and after a repair; and a **diagnostic bundle**, one ZIP with exactly the parts you choose and user and computer names replaced.
- **Settings in 15 categories** with search (Ctrl+F), and Reset to defaults where it makes sense. Energy's reset keeps your prices.
- **Trust and privacy**: what the application can read, what it changes on your hardware, what it keeps and where, what uses the network, and how updates are verified.
- **Nothing lost on updates**: every data file and settings key from 0.12 onwards is tested to survive an update; a settings file that cannot be read is set aside and the backup used, never deleted. **Back up and restore** saves settings and everything learned in one file.
- **Portable mode** keeps the data next to the program, for a USB stick. **Safe mode** starts without fan control, lighting and integrations after repeated crashes, or when you hold Shift or start with `--safe`.
- **Security and privacy:** Export for AI, Report a problem, the technical report and `SensorDump --report` no longer carry serial numbers or the system UUID; Windows DLLs are loaded from System32 only; every release file has a GitHub build provenance attestation (`gh attestation verify`, see SECURITY.md). The repository now has LICENSE, NOTICE.md, SECURITY.md, CONTRIBUTING.md and a code of conduct.
- **Renamed sensors keep working:** the stress safety limits, cooling health, drive wear, the power estimate, reports, MQTT, the overview, recordings, fan curve defaults and temperature lighting find their sensors by the hardware's name, so a sensor you renamed is not lost.
- **Prometheus:** where each reading comes from is in a separate `ohm_sensor_info` series, so calibrating a sensor no longer breaks its series.
- **Smaller changes:** right after a start or an update the Health page shows what it learned at once (in 0.17 it said "Nothing learned yet" for two minutes, although nothing was lost); the Record button shrinks to its dot in narrow windows and the window keeps at least 760 × 480 pixels, so the eight tabs never sit under the buttons; empty energy fields show the default they stand for; dates read the same everywhere; the top bar is readable by screen readers.
- The tabs are now Overview, Sensors, Fans, Health, Energy, Test, Lighting and Settings (Ctrl+1 to Ctrl+8).

## Not yet tested

- **No 30- or 60-minute stability run has been made on real hardware yet.** Every test ran for 8 to 15 seconds on the test PC (Core i7-14700KF, RTX 3070, DDR4-3200, Samsung 990 PRO) with no errors, and certificates are covered by tests. A real Windows hardware error (WHEA) has not been seen yet.
- The storage speed test reads below the drive's rated sequential speed on the test PC (about 4.3 against about 7 GB/s in a 2-second run); compare runs of the same size with each other rather than with the box.
- The thresholds for stuck and jumping readings are tested with simulated data; real sensors over days may need tuning. Please report a mark that seems wrong.
- The calibration wizard has not been used with a real wall meter or probe thermometer. Alert actions that sleep or shut down the PC were never executed during testing.
- Safe mode, portable mode and backup and restore are covered by tests and off-screen renders, not yet run end to end on screen.
- Every page and dialog was checked as off-screen renders in light and dark at 760, 1120 and 1600 pixels with sample data, not clicked through in the running application. Display scaling above 100 % and screen readers were checked in the code only.
- As before: AMD processors, Radeon and Intel GPUs, boards other than the test PC's, embedded controllers, laptop batteries and USB devices are covered by tests but have not run on real hardware. The wall power figure is an estimate unless calibrated or read from a power supply that measures itself.

If something reads wrong, use **Report a problem** in the ⋯ menu, or open an issue with the output of `tools/SensorDump`.

The README has full details and the verification status; the [roadmap](https://github.com/babuskaruska/openhardwaremonitor-2026/blob/master/ROADMAP.md) says what comes next.
