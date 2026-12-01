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
More than 400 boards have their own sensor names, and every board with a
supported ITE, Nuvoton, Fintek or Winbond chip shows its readings. ASUS boards
with an embedded controller also show VRM, chipset and water temperatures.

**Can it control fan speed on Windows 11?**
Yes. It controls motherboard fans through PawnIO, and NVIDIA graphics card
fans from the RTX 20 series onwards (tested on an RTX 3070), with curves,
fixed speeds and profiles. Fans always return to automatic control when it
exits.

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
check for updates. It also connects to OpenRGB on this PC once you turn
lighting on, and to your MQTT broker once you turn MQTT on.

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
