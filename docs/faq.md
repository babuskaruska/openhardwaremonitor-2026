# Questions, safety and sensor access

Common questions, why the original Open Hardware Monitor was flagged by antivirus, and the two levels of sensor access.

[Back to the README](../README.md)

## Frequently asked questions

**Is OHM Bench safe? Why did antivirus flag it?**
The original 0.9.6 installed the WinRing0 driver
([CVE-2020-14979](https://nvd.nist.gov/vuln/detail/CVE-2020-14979)), which
Microsoft Defender reports as `VulnerableDriver:WinNT/Winring0`, and it ran
machine code from writable memory. This edition does neither; see
[Why the original was flagged as malware](#why-the-original-was-flagged-as-malware).

**Why does it not show my CPU temperature?**
Reading CPU temperatures needs a kernel driver, and this edition ships none.
Install PawnIO from **Settings › Hardware access** to see CPU temperatures,
CPU power and motherboard sensors. Load, clock speeds, GPU, memory and NVMe
health work without it.

**Does it work with Intel 12th, 13th and 14th generation and Core Ultra?**
Yes, including hybrid P-core/E-core topology, clocks, power limits and VIDs.
It was tested on a Core i7-14700KF. On 13th and 14th generation desktop
processors, the recording report also shows whether Intel's Vmin shift
microcode fix (0x12F) is installed.

**Does it support AMD Ryzen?**
Yes, from Zen 1 to Zen 5. With PawnIO installed it shows Tctl/Tdie, per-CCD
temperatures, package and core power, and PPT/TDC/EDC with their limits. Load
and clock speeds work without it. AMD support has so far been checked with
tests, not yet on a real Ryzen PC; reports are welcome.

**Which motherboards are supported?**
More than 400 boards are *recognised*: they have their own sensor names, and
every board with a supported ITE, Nuvoton, Fintek or Winbond chip shows its
readings. ASUS boards with an embedded controller also show VRM, chipset and
water temperatures. So far *one* board has been checked on real hardware, a
Gigabyte B760M GAMING PLUS WIFI DDR4 with the ITE IT8689E; the others come
from LibreHardwareMonitor's tables and tests. A
[hardware report](https://github.com/babuskaruska/openhardwaremonitor-2026/issues/new?template=hardware-report.yml)
from your board helps.

**Can it control fan speed on Windows 11?**
Yes, with curves, fixed speeds and profiles. It has been checked on
motherboard fans of the ITE IT8689E chip (through PawnIO) and on an NVIDIA
RTX 3070. Every other motherboard chip, AMD graphics cards and the NZXT Kraken
are recognised but not yet checked on real hardware: OHM Bench changes them
only after you turn on **Settings › Fan control › Experimental fan control**,
and marks them *experimental* on the Fans page. Fans always return to
automatic control when it exits.

**Can it control RGB lighting?**
Yes, through OpenRGB's SDK server. Start OpenRGB and its SDK server, then turn
on **Control lighting** on the Lighting page.

**How is it different from LibreHardwareMonitor?**
LibreHardwareMonitor is another actively maintained fork of the same project.
Since 0.14 this edition includes much of its hardware support (both use the
Mozilla Public License). This edition focuses on:
- a new interface;
- running with no driver by default;
- fan curves and RGB lighting in the same application;
- reports for AI assistants.

**How do I know if my PC needs cleaning or new thermal paste?**
Open the **Health** page (Ctrl+4). OHM Bench learns, in the
background and on this PC only, how warm each part runs above room
temperature at idle and under load in its first week. When the same work
later runs clearly warmer, the part turns **Watch** or **Worse**, with a
sentence that says by how much and what usually causes it. Dust shows as a
slow rise over weeks; drying paste or a failing fan more suddenly; a growing
gap between a graphics card's hot spot and its core points to paste or pads.
After cleaning or repasting, choose **I cleaned / repasted it** so the
improvement is shown and later weeks are compared with the new state. See
[Cooling health](guide.md#cooling-health).

**Is it free?**
Yes. It is open source under the Mozilla Public License 2.0, with no ads,
accounts or telemetry. On its own it connects only to GitHub, once a day, to
check for updates. Everything else it can contact is listed below.

## What it connects to

Every connection OHM Bench can make, and when. **Settings › Trust and
privacy** shows which of them are on right now. None of them sends sensor
readings, the computer's name or an identifier unless the table says so.

| Service | When | What is sent |
|---|---|---|
| **GitHub** (api.github.com), update check | Once a day while **Check for updates** is on (the default) | A request for the latest release, with the program's name and version |
| **GitHub** (release downloads) | When you install an update, or by itself if you turned on automatic installing (off by default) | A download request |
| **Elering** (Estonia, Latvia, Lithuania, Finland) or **Energy-Charts** (other European zones) | Only while the electricity price is set to the exchange price: about once an hour, every 15 minutes while tomorrow's prices are not out yet | The price zone and the dates |
| **Energy-Charts** (CO₂ intensity) | Only if you choose hourly grid CO₂ values: about once an hour | Your country only |
| **GitHub** (namazso/PawnIO.Modules) | Only when you set up full sensor access and agree to download PawnIO's modules | A download request |
| **winget** (Microsoft's package source, which downloads PawnIO's installer) | Only when you choose to install PawnIO from OHM Bench | Whatever winget sends; it runs with your normal rights. Without winget, the PawnIO website opens in your browser instead |
| **ntfy** (ntfy.sh or your own server), **Discord**, **Home Assistant** or a **webhook** | Only when you set one up: when an alert fires, when you send a test, and daily or weekly if you turned the summary on | The alert or summary text; the computer's name only if you turned that on |
| **Your MQTT broker** | Only while MQTT is on | Sensor values, every 10 seconds unless you set another interval; the topics use the computer's name unless you set another id |
| **Other PCs on your network** | A small announcement every 15 seconds while remote access is on and you allow this PC to be found; listening only while the PCs page is open; requests every few seconds to PCs you added | The name you chose for this PC (or a generic one, never the Windows name), the web server port and a random id; never the pairing code |
| **Your browser and tools** (the web server) | Only while the web server is on: this PC only, or your network if you allow it | Readings, to whoever has the pairing code |
| **OpenRGB** and **RTSS** | Only while lighting or the RTSS overlay is on | Nothing leaves the PC: both run on this computer |

Links such as **Report a problem**, the releases page or the PawnIO website
open in your own browser, and only when you click them. Report a problem and
Export for AI only write files; they leave the PC only if you send them.

## Why the original was flagged as malware

The detections were **not false positives**.

1. **WinRing0.** The original Open Hardware Monitor extracted `WinRing0.sys` / `WinRing0x64.sys`
   to disk and installed it as a kernel service. WinRing0 lets *any* program
   on the machine read and write CPU MSRs, I/O ports and physical memory
   ([CVE-2020-14979](https://nvd.nist.gov/vuln/detail/CVE-2020-14979)). It is on
   Microsoft's vulnerable driver blocklist, and Defender reports it as
   `VulnerableDriver:WinNT/Winring0`. On a PC with the blocklist enabled, which is
   the Windows 11 default, the driver is refused anyway, so the original
   triggered the warning *and* read nothing through it.
2. **Executable memory.** `Opcode.cs` allocated read-write-execute memory, copied
   raw x86 machine code into it and called it. That is a classic heuristic
   for malicious code.

Both are gone. CPUID is read through the .NET `X86Base.CpuId` intrinsic, and all
low-level hardware access goes through a pluggable backend that is disabled
unless you install PawnIO (see below). CI fails the build if a `.sys`, `.inf` or
`.cat` file ever reappears in the published output.

## Access tiers

The application calls the two levels **Basic** and **Full** sensor access;
`tools/SensorDump` and older notes call them Base and Deep tier.

| Tier | Requires | Provides |
|---|---|---|
| **Basic / Base** (default) | nothing | CPU name, hybrid topology, per-core load and clock speeds; NVIDIA and AMD Radeon GPU temperature, load, clocks, memory, power and fan speed, NVIDIA fan control, and the engine loads and video memory of every GPU; NVMe health (temperature, wear, spare, errors, data written); per-module memory information; memory usage; network adapters; laptop batteries; USB coolers and power supplies |
| **Full / Deep** (optional) | [PawnIO](https://pawnio.eu), its signed modules, and administrator rights | Intel and AMD CPU temperatures and power; Intel PL1/PL2 and AMD PPT/TDC/EDC; memory module temperatures; motherboard Super I/O fans, voltages and temperatures; ASUS embedded controller sensors |

Base tier needs no driver. The CPU, GPU, NVMe, memory and network sensors
listed above are also read without administrator rights. Like the original, the
application still asks for administrator permission when it starts, because
SATA SMART data, Deep tier, listening for remote web connections and changing
fan speeds need it. The NVIDIA driver rejects fan changes from programs
running without administrator rights.

The quickest way to enable Deep tier is **Settings › Hardware access › Full
sensor access › Set up**. It installs PawnIO with winget, downloads the signed
modules and restarts OHM Bench as administrator; Windows asks for
permission along the way.

To enable Deep tier by hand:

1. Install PawnIO, a signed driver that is not on the blocklist and is used by
   LibreHardwareMonitor, FanControl and OpenRGB:

   ```bash
   winget install -e --id namazso.PawnIO
   ```

2. Download the signed modules from the
   [PawnIO.Modules releases](https://github.com/namazso/PawnIO.Modules/releases)
   (`release_x_y_z.zip`) and copy the `.bin` files into
   `%LOCALAPPDATA%\OpenHardwareMonitor\PawnIOModules`. Intel CPU sensors
   need `IntelMSR.bin`; motherboard sensors need `LpcIO.bin`. The driver checks each module's signature before loading it.
3. Start OHM Bench as administrator. By default PawnIO refuses
   programs without administrator rights.

If Deep tier is still unavailable, `tools/SensorDump` prints the exact reason
under "Low-level access" (for example a missing module or missing
administrator rights).
