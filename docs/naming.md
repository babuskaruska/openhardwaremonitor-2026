# Naming: OHM Bench and its technical names

From version 1.0.1 the application is called **OHM Bench**. It was called
Open Hardware Monitor 2026 before, and it is still a fork of
[Open Hardware Monitor](https://openhardwaremonitor.org) 0.9.6 by Michael
Möller (see [NOTICE.md](../NOTICE.md)).

With 1.1.3, while only a handful of copies were installed, the technical
names followed, so there is one name everywhere a person can see it.

## What changed in 1.1.3

| Before (up to 1.1.2) | From 1.1.3 | What happens to an existing copy |
|---|---|---|
| Repository `babuskaruska/openhardwaremonitor-2026` | `babuskaruska/ohm-bench` | GitHub forwards the old addresses. Updates ask the new name first and the old one if the new one is not found. |
| Website `babuskaruska.github.io/openhardwaremonitor-2026` | `babuskaruska.github.io/ohm-bench` | The old address is not forwarded. |
| Program file `OpenHardwareMonitor.exe` and release assets `OpenHardwareMonitor.exe`, `OpenHardwareMonitor-win-x64.zip`, … | `OHMBench.exe`, `OHMBench-win-x64.zip`, `OHMBench-win-arm64-experimental.zip` | 1.1.2 and earlier look for `OpenHardwareMonitor.exe` in a release, find none, and point to the release page: they are updated by hand once. A copy still called `OpenHardwareMonitor.exe` is the same program and updates in place under its own name; setup removes the old file when installing over 1.1.2. |
| Data folder `%LOCALAPPDATA%\OpenHardwareMonitor` | `%LOCALAPPDATA%\OHMBench` | Moved once, whole, at the first start of 1.1.3. If a file in it is in use, the old folder stays in use and the next start tries again; a folder already called `OHMBench` is never overwritten. |
| Start with Windows: task `Open Hardware Monitor\Startup`, Run value `OpenHardwareMonitor` | Task `OHM Bench\Start with Windows`, Run value `OHM Bench` | An entry under the old name is read and replaced by the new one, so the program never starts twice. Turning the option off and uninstalling remove both. |

The app makes no firewall rule of its own, so there was none to rename.

## What keeps the old name, on purpose

| Kept | Why |
|---|---|
| `OpenHardwareMonitor.config` and the names of the files in the data folder | Backups, restores, portable copies and the upgrade tests all use them; a different file name would gain nothing a person sees. |
| Settings keys | Every key from 0.12 onwards is tested to survive an update. |
| The single-instance lock (`Local\OpenHardwareMonitor.SingleInstance`) and the show-window signal | An old and a new copy must still see each other; the data folder move relies on it. |
| MQTT topic prefix `openhardwaremonitor`, the node id and the Home Assistant device name | Home Assistant derives entity ids from them; changing them would create new entities and break dashboards and automations. |
| Prometheus metric names (`ohm_…`) | Dashboards and alert rules use them. "OHM" still fits. |
| The JSON and CSV formats of reports, certificates and backups | Older files must keep opening and verifying. |
| Namespaces, project and solution names, `OpenHardwareMonitorLib.dll` | Internal; renaming them only costs merge conflicts. |
| Documents\OpenHardwareMonitor (reports, recordings and diagnostics you save) | Still used: these are your own files, and moving them would break the places you keep or link them. |

The logo stays as it is.

## For contributors

Write "OHM Bench" in any text a user can see, `OHMBench` where a name cannot
contain a space, and keep the technical names in the table above. The source
files keep their existing copyright lines.
