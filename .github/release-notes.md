OHM Bench 1.1.2 adds new ways to install it. The application itself is the same as 1.1.1, so there is no need to update if you already run 1.1.1.

## Download

- **OHM-Bench-Setup.exe**: the new installer. Installs for the current user without administrator rights (or for all users if you choose), adds a Start menu entry and an uninstaller. Settings and history are kept on uninstall.
- **OHMBench.exe**: the single self-contained file (called OpenHardwareMonitor.exe up to 1.1.2). Nothing to install.
- **OHMBench-win-x64.zip**: the same executable with its licence files.
- **OHMBench-win-arm64-experimental.zip**: Windows on ARM. Untested.
- **SHA256SUMS.txt** and **SHA256SUMS.txt.sig**: checksums and their signature (ECDSA P-256, see docs/code-signing.md).

Neither file is code-signed yet, so SmartScreen may ask: choose **More info**, then **Run anyway**. Smart App Control, if it is on, blocks unsigned programs with no way around it; code signing is being set up.

## New

- **Installer** built by the release workflow from the same executable. The application keeps updating itself from Settings › Updates.
- **Scoop**: `scoop bucket add ohmbench https://github.com/babuskaruska/openhardwaremonitor-2026`, then `scoop install ohmbench`.
- **Website**: https://babuskaruska.github.io/openhardwaremonitor-2026/
- README and website screenshots are now taken on the test PC with real readings.

If something reads wrong, use **Report a problem** in the ⋯ menu, or open an issue with the output of `tools/SensorDump`.

Code signing policy: https://github.com/babuskaruska/openhardwaremonitor-2026/blob/master/docs/code-signing-policy.md
