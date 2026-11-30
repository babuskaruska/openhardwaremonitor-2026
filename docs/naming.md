# Naming: OHM Bench and the technical name

From version 1.0.1 the application is called **OHM Bench**. It was called
Open Hardware Monitor 2026 before, and it is still a fork of
[Open Hardware Monitor](https://openhardwaremonitor.org) 0.9.6 by Michael
Möller (see [NOTICE.md](../NOTICE.md)). The GitHub repository moves from
`babuskaruska/openhardwaremonitor-2026` to `babuskaruska/ohm-bench` after
1.0.1 is released; GitHub forwards the old addresses.

## What shows the new name

Everything a person sees: the window title ("OHM Bench 1.0.1"), the navigation
bar, About, Settings, the tray icon and its menu, notifications, dialogs, the
welcome, What's new, the crash dialog, reports, certificates and their web
pages, the web dashboard, Export for AI, the release title, the assembly
metadata (product, company "OHM Bench contributors", file description) and
the description of the Start with Windows task.

## What keeps the old technical name, on purpose

Changing any of these would break something for people who already use the
application, for no visible gain:

| Kept | Why |
|---|---|
| `OpenHardwareMonitor.exe` and the release asset names (`OpenHardwareMonitor-win-x64.zip`, `SHA256SUMS.txt`, …) | 1.0.0 updates itself by looking for exactly `OpenHardwareMonitor.exe` in a release; shortcuts and the logon task point at the file. |
| `%LOCALAPPDATA%\OpenHardwareMonitor` and `OpenHardwareMonitor.config` | Settings, fan curves, alert rules and everything learned live there. |
| Settings keys | Every key from 0.12 onwards is tested to survive an update. |
| Namespaces, assembly names, project and solution names | Internal; renaming them only costs merge conflicts. |
| The single-instance mutex names | An old and a new copy must still see each other. |
| The Start with Windows task (folder "Open Hardware Monitor", task "Startup") and the Run value `OpenHardwareMonitor` | They are the task's identity: renaming would leave the old task behind and start the application twice. Only the description changed. |
| MQTT topic prefix `openhardwaremonitor`, the node id and the Home Assistant device name | Home Assistant derives entity ids from them; changing them would create new entities and break dashboards and automations. |
| Prometheus metric names (`ohm_…`) | Dashboards and alert rules use them. "OHM" still fits. |
| The JSON and CSV formats of reports, certificates and backups | Older files must keep opening and verifying. |

The logo stays as it is.

## For contributors

Write "OHM Bench" in any text a user can see, and keep the technical name in
code identifiers, file names and formats. The source files keep their
existing copyright lines.
