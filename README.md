<p align="center"><img src="docs/images/logo.png" alt="OHM Bench logo: a processor with a live sensor reading" width="96" height="96"></p>

<h1 align="center">OHM Bench</h1>

<p align="center">
  <b>Free, open-source hardware monitor for Windows 10 and 11. Public beta.</b><br>
  Tells you when your cooling is getting worse and what your PC costs to run, with temperatures, fans, game FPS and stability tests in the same program.
</p>

<p align="center">
  <a href="https://github.com/babuskaruska/openhardwaremonitor-2026/releases/latest"><img alt="Latest release" src="https://img.shields.io/github/v/release/babuskaruska/openhardwaremonitor-2026?label=download&color=2f81f7"></a>
  <a href="https://github.com/babuskaruska/openhardwaremonitor-2026/releases"><img alt="Downloads" src="https://img.shields.io/github/downloads/babuskaruska/openhardwaremonitor-2026/total?color=3fb950"></a>
  <img alt="Windows 10 and 11, x64" src="https://img.shields.io/badge/Windows-10%20%7C%2011-0078d4">
  <img alt=".NET 10" src="https://img.shields.io/badge/.NET-10-512bd4">
  <a href="LICENSE"><img alt="License: MPL 2.0" src="https://img.shields.io/badge/license-MPL%202.0-orange"></a>
</p>

<p align="center">
  <a href="https://github.com/babuskaruska/openhardwaremonitor-2026/releases/latest/download/OHM-Bench-Setup.exe"><img alt="Download the installer" src="https://img.shields.io/badge/Download-Installer-2bb57f?style=for-the-badge&logo=windows&logoColor=white"></a>
  <a href="https://github.com/babuskaruska/openhardwaremonitor-2026/releases/latest/download/OHMBench.exe"><img alt="Download the single exe" src="https://img.shields.io/badge/Download-Single%20.exe-30363d?style=for-the-badge&logo=windows&logoColor=white"></a>
  <a href="https://babuskaruska.github.io/openhardwaremonitor-2026/"><img alt="Website" src="https://img.shields.io/badge/Website-ohm%20bench-30363d?style=for-the-badge"></a>
</p>

<p align="center">
  <a href="https://github.com/babuskaruska/openhardwaremonitor-2026/releases/latest"><b>Releases</b></a> ·
  <a href="#quick-start">Quick start</a> ·
  <a href="#screenshots">Screenshots</a> ·
  <a href="docs/features.md">Features</a> ·
  <a href="docs/guide.md">User guide</a> ·
  <a href="docs/faq.md">FAQ</a> ·
  <a href="ROADMAP.md">Roadmap</a>
</p>

<p align="center">
  <img src="docs/images/demo.gif" alt="OHM Bench running on a real PC: overview, sensor list, energy, tests and Game lab with live readings" width="900">
</p>

OHM Bench is a modernised fork of [Open Hardware Monitor](https://openhardwaremonitor.org)
0.9.6, which was last released in 2020. It was called Open Hardware Monitor 2026
until version 1.0.1. From 1.1.3 the program file is `OHMBench.exe` and the data
folder `%LOCALAPPDATA%\OHMBench`; settings carry over ([why the name changed](docs/naming.md)).

**Status: public beta.** OHM Bench is written by one person and has been
checked on one PC so far (see [Tested on](#tested-on)). Every feature has a
status in the [verification list](docs/verification.md): checked on real
hardware, covered by tests only, or experimental. Fan control on hardware other
than the ITE IT8689E and NVIDIA graphics cards, and the stability tests, are
experimental. [Hardware reports](https://github.com/babuskaruska/openhardwaremonitor-2026/issues/new?template=hardware-report.yml)
from other PCs are the most useful help right now.

## Highlights

- **Cooling health**: learns how warm each part runs on your PC and says when the same work later runs clearly warmer, the usual sign of dust, drying paste or a failing fan. Tested with simulated months of data; it has not yet watched a real PC get worse.
- **Energy and cost**: what the PC draws from the wall, kWh and cost with fixed, day/night or Nord Pool exchange prices, and a rough CO₂ estimate. The wall power is estimated from the parts' sensors unless the power supply measures it.
- **Health over time**: SSD wear forecasts, a throttling log, a year of sensor history and a timeline of BIOS, driver and hardware changes.
- **Sensors**: Intel and AMD Ryzen CPUs (hybrid P-cores and E-cores, power limits), NVIDIA, AMD Radeon and Intel GPUs, memory, NVMe health, network and batteries. Motherboard sensors are recognised on more than 400 boards; one of them (a Gigabyte B760M) has been checked on real hardware so far.
- **Fan control**: fixed speeds, curves from one or several sensors, profiles and a curve tuner, with a fail-safe that hands fans back to the hardware. Checked on the ITE IT8689E and NVIDIA cards; on other hardware it is experimental and off until you allow it.
- **Game lab**: frame rate, frame times and 1 % lows for every game session, measured the PresentMon way without injecting anything.
- **Stability tests** (experimental): processor, single cores, memory, graphics card and power, with every result checked and a certificate for a passed run. No run has yet caught a real fault, so the certificates say *experimental*.
- **No risky driver**: nothing to install for the basics; full sensor access through the signed PawnIO driver when you want it.
- **On every screen**: desktop widgets, a sensor panel for a second screen, a web dashboard for your phone, alerts and phone notifications.

## Quick start

1. Download the **[installer](https://github.com/babuskaruska/openhardwaremonitor-2026/releases/latest/download/OHM-Bench-Setup.exe)**, or **[`OHMBench.exe`](https://github.com/babuskaruska/openhardwaremonitor-2026/releases/latest/download/OHMBench.exe)** if you prefer one file with nothing to install. Both are for 64-bit Windows 10 and 11 and need no .NET. With [Scoop](https://scoop.sh): `scoop bucket add ohmbench https://github.com/babuskaruska/openhardwaremonitor-2026` and `scoop install ohmbench`.
2. Run it. The file is not code-signed yet, so SmartScreen may say "Windows protected your PC": choose **More info**, then **Run anyway**. If **Smart App Control** blocks it, Windows offers no way to run it anyway; see the [FAQ](#faq).
3. Optional: for CPU temperatures and motherboard fans, choose **Settings › Hardware access › Full sensor access › Set up**.

Updates install from **Settings › Updates**, and **Settings › Data and backup** saves everything to one file. **Ctrl+1** to **Ctrl+8** open the pages, **Ctrl+F** searches the settings and **F10** opens the menu.

## Screenshots

| | |
|---|---|
| <img src="docs/images/sensors-dark.png" alt="Sensor list with per-core clock speeds, temperatures and loads of an Intel Core i7-14700KF" width="420"><br>**Sensors** with minimum, maximum and marks for estimated readings | <img src="docs/images/fan-curve-dark.png" alt="Fan curve editor: GPU fan speed following the GPU core temperature" width="420"><br>**Fan curves** with hysteresis and a fail-safe |
| <img src="docs/images/gamelab-dark.png" alt="Game lab page: frame rate, 1 % and 0.1 % lows, a frame time graph and a table of games" width="420"><br>**Game lab**: FPS, frame times and 1 % lows per session | <img src="docs/images/test-dark.png" alt="Test page during a core-by-core stability test with live temperature, power and clock charts" width="420"><br>**Stability tests** that check every result |
| <img src="docs/images/energy-dark.png" alt="Energy page: power from the wall split into parts, cost and exchange prices" width="420"><br>**Energy**: watts, kWh, cost and the cheapest hours | <img src="docs/images/health-dark.png" alt="Health page with cooling verdicts, efficiency badges and a weekly trend" width="420"><br>**Health**: cooling, SSD wear and throttling over time |
| <img src="docs/images/timeline-dark.png" alt="Timeline of driver and BIOS updates with what changed since" width="420"><br>**Timeline** of changes, tests and problems | <img src="docs/images/widgets.png" alt="Desktop widgets with processor, network and power readings" width="420"><br>**Desktop widgets**, plus a sensor panel and four styles |

The animation and the overview, sensor, Game lab and energy screenshots are from the test PC with real readings (its name hidden); the others are rendered from sample data. More in the [feature list](docs/features.md).

## Sensor access

| Level | Needs | Gives |
|---|---|---|
| **Basic** (default) | nothing | CPU load and clocks; GPU temperature, load, power and fans; NVMe health; memory, network, batteries, USB coolers and power supplies |
| **Full** (optional) | [PawnIO](https://pawnio.eu) and administrator rights | CPU temperatures and power, Intel and AMD power limits, memory temperatures, motherboard fans, voltages and temperatures |

The original Open Hardware Monitor was flagged by antivirus because it installed
the vulnerable WinRing0 driver and ran machine code from writable memory. OHM
Bench does neither, and its build fails if a driver file ever appears in the
output. Details in [Questions, safety and sensor access](docs/faq.md).

## FAQ

**Why is my CPU temperature missing?** Windows only lets programs read it through a driver. Set up full sensor access under **Settings › Hardware access**.

**Can it control my fans?** Yes, checked on a board with the ITE IT8689E chip (with full sensor access) and on an NVIDIA RTX 3070. Other motherboard chips and AMD graphics cards are recognised but not yet checked on real hardware, so OHM Bench changes them only after you turn on **Experimental fan control** in Settings. Fans go back to automatic control whenever OHM Bench exits.

**Does it support AMD Ryzen?** Yes, Zen 1 to Zen 5. AMD support is covered by tests but not yet confirmed on a real Ryzen PC; [reports are welcome](https://github.com/babuskaruska/openhardwaremonitor-2026/issues/new?template=hardware-report.yml).

**Is it free?** Yes, open source under the Mozilla Public License 2.0, with no ads, accounts or telemetry. On its own it only checks GitHub for updates once a day; everything else it can contact, and when, is [listed in the FAQ](docs/faq.md#what-it-connects-to).

**Smart App Control blocked it. Is it a virus?** No: Smart App Control blocks every program that is not code-signed and not yet known to Microsoft, and unlike SmartScreen it has no "run anyway". Code signing is being set up. Until then, either wait for a signed release or turn Smart App Control off in Windows Security (on some Windows versions it cannot be turned back on without resetting Windows).

[More questions](docs/faq.md)

## Documentation

| | |
|---|---|
| [Features](docs/features.md) | Everything it does, and what changed since 0.9.6 |
| [User guide](docs/guide.md) | Games, fans, lighting, widgets, alerts, energy, health, tests and history |
| [Integrations](docs/integrations.md) | Web dashboard and JSON API, phone, Prometheus, MQTT and Home Assistant, RTSS overlay, CSV |
| [Supported hardware](docs/HARDWARE.md) | Processors, graphics cards, boards and devices, and which were tested |
| [Verification status](docs/verification.md) | What was checked on real hardware and what is still open |
| [Fan safety](docs/fan-safety.md) · [Stability tests](docs/stress-tests.md) · [CO₂ estimate](docs/co2.md) · [Phone notifications](docs/phone-notifications.md) | How these work in detail |
| [Building from source](docs/building.md) · [Translating](docs/translation.md) | For developers and translators |

## Tested on

An Intel Core i7-14700KF, NVIDIA GeForce RTX 3070, Samsung 990 PRO and DDR4
memory on a Gigabyte B760M GAMING PLUS WIFI DDR4 board with Windows 11. Fan
control, a 30-minute stability run, game sessions, backup and restore, safe mode
and phone notifications were run on that PC; 2,974 automated tests cover the
rest. The [verification status](docs/verification.md) lists every item.

## Building

Requires the [.NET 10 SDK](https://dotnet.microsoft.com/download):

```bash
dotnet build OpenHardwareMonitor.slnx -c Release
dotnet test tests/OpenHardwareMonitor.Tests/OpenHardwareMonitor.Tests.csproj -c Release
```

Publishing, ARM64 and the SensorDump tool are described in [Building from source](docs/building.md).

## License

Mozilla Public License 2.0; see [LICENSE](LICENSE), and [NOTICE.md](NOTICE.md)
for the bundled components and their licences. The original Open Hardware
Monitor is copyright © 2009–2020 Michael Möller and contributors. Much of the hardware
support since 0.14 comes from
[LibreHardwareMonitor](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor)
(MPL 2.0), copyright LibreHardwareMonitor and contributors. USB devices use
[HidSharp](https://www.zer7.com/software/hidsharp) (Apache 2.0).

**Code signing policy:** free code signing provided by [SignPath.io](https://about.signpath.io), certificate by [SignPath Foundation](https://signpath.org); see the [code signing policy](docs/code-signing-policy.md) for what is signed, the team roles and privacy.

To report a security problem, see [SECURITY.md](SECURITY.md); to contribute,
see [CONTRIBUTING.md](CONTRIBUTING.md) and the
[code of conduct](CODE_OF_CONDUCT.md).
