OHM Bench 1.0.1 (formerly Open Hardware Monitor 2026): trust and safety first. Updates are signed and checked before they are installed, the release pipeline is pinned to exact versions, and the application has a new name.

## Download

- **OpenHardwareMonitor.exe**: Windows 10 and 11, x64. One self-contained file with no installer and no .NET runtime to install. The file keeps its old name, so updates from 1.0.0 and Start with Windows keep working.
- **OpenHardwareMonitor-win-x64.zip**: the same executable with its licence files.
- **OpenHardwareMonitor-win-arm64-experimental.zip**: Windows on ARM. Untested.
- **SHA256SUMS.txt**: checksums for the files above.
- **SHA256SUMS.txt.sig**: the signature of SHA256SUMS.txt (ECDSA P-256, see docs/code-signing.md).

From 0.15.0 or later, choose **Install** under Settings › Updates, or let automatic updates install it. From 0.12.0, 0.13.0 or 0.14.0 the same works, but the window can look frozen for a minute while the download runs; wait, it restarts by itself. From an older version, download the exe once and run it: the newer copy takes over Start with Windows.

Your settings, fan curves, alert rules, lighting profiles and everything learned (cooling health, energy, drive wear, network data, throttling log) are kept. To be extra safe, save a backup first under Settings › Data and backup › Back up.

The executable is not code-signed yet, so SmartScreen may say "Windows protected your PC"; choose **More info**, then **Run anyway**. Settings › Trust and privacy shows the SHA-256 of the running program, to compare with SHA256SUMS.txt.

## New in 1.0.1

- **New name: OHM Bench.** Open Hardware Monitor 2026 is now OHM Bench, in the window, the tray, notifications, reports, certificates and the web dashboard. The program file, the data folder, settings, Start with Windows, MQTT topics and Home Assistant entities and the Prometheus metrics stay exactly as they were (docs/naming.md). The repository moves to github.com/babuskaruska/ohm-bench after this release; old links keep working.
- **Signed updates:** every release's SHA256SUMS.txt is signed by the release workflow with a key only it holds. From this version on, the application checks that signature against the key built into it and installs no later release without a valid one; Settings › Updates says so plainly. The checksum check stays.
- **Hardened release pipeline:** every GitHub Action is pinned to a full commit and runs on Node 24; Dependabot proposes updates. Code signing through the SignPath Foundation is prepared (docs/code-signing.md).
<!-- Other 1.0.1 work (fan watchdog and sensor-loss safety, Help verify your hardware, Check my PC, before and after maintenance, lighter tray) adds its lines here. -->

## Not yet tested

- The signing step ran with a throwaway key on the development PC, not yet on a real tag with the real key; 1.0.1 is the first signed release. The check in the application is covered by tests (valid, tampered, wrong key, missing, two keys).
- The move to github.com/babuskaruska/ohm-bench is tested against a simulated GitHub, including its redirect, not yet against the renamed repository.
- Stability runs of 30 or 60 minutes, the calibration wizard with a real meter and alert actions that sleep or shut down the PC are still untested on real hardware, as in 1.0.0.
- As before: AMD processors, Radeon and Intel GPUs, boards other than the test PC's, embedded controllers, laptop batteries and USB devices are covered by tests but have not run on real hardware. The wall power figure is an estimate unless calibrated or read from a power supply that measures itself.

If something reads wrong, use **Report a problem** in the ⋯ menu, or open an issue with the output of `tools/SensorDump`.

The README has full details and the verification status; the [roadmap](https://github.com/babuskaruska/openhardwaremonitor-2026/blob/master/ROADMAP.md) says what comes next.
