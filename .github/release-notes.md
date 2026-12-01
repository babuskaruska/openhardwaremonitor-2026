OHM Bench 1.1.1: fixes from a full code audit and from testing on real hardware. If 1.1.0 ever closed at start with a crash report, this release fixes it. No new features; everything you set up and everything learned carries over.

## Download

- **OpenHardwareMonitor.exe**: Windows 10 and 11, x64. One self-contained file with no installer and no .NET runtime to install.
- **OpenHardwareMonitor-win-x64.zip**: the same executable with its licence files.
- **OpenHardwareMonitor-win-arm64-experimental.zip**: Windows on ARM. Untested.
- **SHA256SUMS.txt** and **SHA256SUMS.txt.sig**: checksums and their signature (ECDSA P-256, see docs/code-signing.md).

To update, choose **Install** under Settings › Updates, or let automatic updates install it; the signature is checked before anything is installed. Settings, fan curves, alert rules and everything learned are kept. The executable is not code-signed yet, so SmartScreen may ask: choose **More info**, then **Run anyway**.

## Fixed

**Start-up and stability**
- OHM Bench could close at start with a crash report when Windows was slow to confirm the colour mode.
- Signing out or shutting down Windows now counts as a clean exit, so it no longer counts towards safe mode.
- Opening Sensor history could show the crash dialog.

**Fans**
- A device that failed to read no longer skipped fan curves, the fan watchdog and alerts; one failing curve no longer stops the others.
- Motherboard fan speeds that could not be written at once are retried instead of dropped.
- Readings that stop updating now show "no reading" instead of the last value (motherboard, embedded controller, AMD and NVIDIA sensors).
- Winbond boards: a slow fan could read 0 RPM for good.

**Sensors and devices**
- Drives and network adapters plugged in after start are found.
- Core clocks without the driver could spike to impossible values.
- Liquid coolers (Aqua Computer, NZXT Kraken X) showed readings up to half a minute old.
- A sensor you renamed was no longer checked by alerts, Check my PC and reports.
- Fixes for Game lab on hybrid Intel processors, terabytes written on large drives, and processor temperature names in reports.

**Interface**
- Settings search froze the page for a few seconds on the first letter and could draw rows over each other; it now responds at once.
- Input dialogs (phone services, lighting) ran past the right edge.
- A maximized window came back as a normal one; desktop widgets vanished behind ordinary windows; the tray icon was black on a dark taskbar.
- Show desktop widgets in the ⋯ menu did nothing when no widget existed yet; it now adds one.
- Reset in the overview layout editor named the layout Custom instead of the profile.
- The memory bandwidth benchmark could report 0 GB/s with one thread.

**Security**
- When running as administrator, an alert starts only programs you confirmed.

## Changed

- **T-Balancer and Heatmaster fan controllers are no longer searched for by default.** The search opens every serial port and could reset an Arduino or disturb a 3D printer. A PC where one was found before keeps it on; others can turn it on under Settings › Sensors.

## Tested on real hardware

Fan detection and calibration, Silent, Balanced and Performance profiles, the curve tuner and a CPU-and-GPU fan curve ran on the test PC's real fans; a 30-minute processor stability run passed with 0 errors and a verified certificate. Game sessions, backup and restore, safe mode, Start with Windows, phone notifications through ntfy, hourly CO₂ values, desktop widgets and Windows notifications were also checked. The full list is in [docs/verification.md](https://github.com/babuskaruska/openhardwaremonitor-2026/blob/master/docs/verification.md).

If something reads wrong, use **Report a problem** in the ⋯ menu, or open an issue with the output of `tools/SensorDump`.
