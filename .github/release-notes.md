Much more hardware: AMD Ryzen temperatures and power limits, 400+ motherboards, Radeon and Intel GPUs, memory temperatures, network, laptop batteries and USB coolers. Updates now roll back by themselves if a new version fails to start.

## Download

- **OpenHardwareMonitor.exe**: Windows 10 and 11, x64. One self-contained file with no installer and no .NET runtime to install.
- **OpenHardwareMonitor-win-x64.zip**: the same executable with its licence files.
- **OpenHardwareMonitor-win-arm64-experimental.zip**: Windows on ARM. Untested.
- **SHA256SUMS.txt**: checksums for the files above.

From 0.12.0 or 0.13.0, choose **Install** under Settings › Updates. From an older version, download the exe once and run it: the newer copy takes over Start with Windows.

The executable is not code-signed, so SmartScreen may say "Windows protected your PC"; choose **More info**, then **Run anyway**.

For CPU temperatures, motherboard sensors and memory temperatures, run **Settings › Hardware access › Full sensor access › Set up** again after updating. It adds the PawnIO modules this version uses for your processor and board.

## New in 0.14.0

Much of the new hardware support comes from LibreHardwareMonitor (also under the Mozilla Public License). It was ported and adapted to this edition's PawnIO-only, driver-free design.

- **AMD Ryzen, Zen 1 to Zen 5** (with PawnIO):
  - Tctl/Tdie and per-CCD temperatures;
  - package and per-core power, voltages and VIDs, and effective clocks;
  - from the Ryzen SMU power table: PPT, TDC and EDC with their limits, SoC power, and FCLK, UCLK and MCLK;
  - limit flags, in the spec sheet and in recording reports.

  Older AMD processors (families 0Fh to 16h) also work through PawnIO now.
- **Motherboards:** every ITE, Nuvoton, Fintek and Winbond chip LibreHardwareMonitor supports, and named sensors for more than 400 boards.
  - ASUS embedded controller sensors: VRM, chipset, T_Sensor, water temperature and flow.
  - The Gigabyte second fan controller.
- **GPUs:**
  - Every GPU now shows its 3D, copy and video engine loads and its dedicated and shared video memory, as Task Manager does, with no driver needed.
  - AMD Radeon support is upgraded to modern ADL2 sensors.
  - Intel integrated and Arc GPUs appear.
- **Memory:** DDR4/DDR5 module temperatures and SPD timings (with PawnIO). The memory bus is only ever read.
- **Intel:** Bartlett Lake and Wildcat Lake processors, "CPU Core Max" and "CPU Core Average" temperatures, and platform power.
- **New hardware groups:**
  - network adapters (speed, data transferred, link use);
  - laptop batteries (charge, wear, rate, remaining time);
  - USB coolers and power supplies: NZXT Kraken, Aqua Computer, Corsair HXi/RMi, MSI MEG Ai1300P.
- **New overview modules** for network, battery, power supply and cooler. The GPU module now shows its engines.
- **Safer updates:**
  - The install window shows where the update comes from (only this repository's GitHub release) and that it is checked against SHA-256 checksums.
  - The previous version is kept until the new one has run for a minute. If a new version fails to start three times, the previous one comes back by itself.
  - No update error can crash the application.

## Please report

AMD processors, Radeon and Intel GPUs, boards other than the test PC's, embedded controllers, laptop batteries and USB devices are covered by tests but have not yet run on real hardware. If something reads wrong, use **Report a problem** in the ⋯ menu, or open an issue with the output of `tools/SensorDump`.

The README has full details and the verification status.
