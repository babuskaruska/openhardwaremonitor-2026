Energy and electricity cost: Open Hardware Monitor now shows what your whole PC draws from the wall and what it costs to run, with a fixed price, day and night rates or the hourly exchange price (Nord Pool), and the cheapest hours of today and tomorrow. Plus an SSD wear forecast, network data per month and a throttling log.

## Download

- **OpenHardwareMonitor.exe**: Windows 10 and 11, x64. One self-contained file with no installer and no .NET runtime to install.
- **OpenHardwareMonitor-win-x64.zip**: the same executable with its licence files.
- **OpenHardwareMonitor-win-arm64-experimental.zip**: Windows on ARM. Untested.
- **SHA256SUMS.txt**: checksums for the files above.

From 0.15.0 or later, choose **Install** under Settings › Updates, or let automatic updates install it. From 0.12.0, 0.13.0 or 0.14.0 the same works, but the window can look frozen for a minute while the download runs; wait, it restarts by itself. From an older version, download the exe once and run it: the newer copy takes over Start with Windows.

The executable is not code-signed, so SmartScreen may say "Windows protected your PC"; choose **More info**, then **Run anyway**.

## New in 0.17.0

- **Energy page** (Ctrl+5) and a **PC POWER** readout at the top of the overview:
  - what the whole PC draws **from the wall**, split into processor, graphics card, the rest of the PC and the power supply's losses, with the last five minutes;
  - **energy and cost** now, today, this month (with where the month is heading) and all time; energy per hour, day or month, split by part;
  - **good to know**: what idling around the clock costs a month, what an hour of gaming costs, what sleeping instead of idling overnight would save, typical idle and heavy draw.
- **Electricity prices** in Settings › Energy: none, a fixed price, day and night rates (with weekends as night if you like), or the **day-ahead exchange price** for your area: Elering for Estonia, Latvia, Lithuania and Finland, Energy-Charts for about 35 other European areas, in 15-minute or hourly steps, plus your margin and network fee and VAT. The price chart for today and tomorrow names the **cheapest three hours**. Only this mode uses the network, to download the public price list; nothing about the PC is sent.
- **Accurate when you want it:** calibrate once with a plug-in wall meter and every figure follows. Power supplies that measure themselves (Corsair HXi/RMi, MSI MEG Ai1300P) are read directly. Each hour keeps the price it was used at, so later price changes do not rewrite past costs.
- **Everywhere else:** a new **This PC** hardware item with *PC power (wall)*, *CPU*, *GPU*, *Rest*, *Power supply losses* and energy *Today* and *Total*, so the tray icon, gadget, logging, the in-game overlay, Prometheus (`ohm_pc_power_watts`, `ohm_energy_kwh_total`) and MQTT show them. Home Assistant gets kWh sensors that fit its **Energy dashboard**. The full report is at `GET /api/v1/energy`, and Export for AI has an energy section.
- **SSD wear forecast** (Health page › Drives): how much you write each day, and how long the drive's rated endurance lasts at that pace ("about 41 more years"), from the drive's own wear indicator where it has one. New media errors, low spare blocks and heavy wear are flagged.
- **Network data usage:** downloads and uploads per adapter per day, today and this month (or your billing cycle), on the overview's network module, with an optional monthly cap that alerts at 80 % and 100 %. `GET /api/v1/network-usage`.
- **Throttling log** (Health page › Throttling): every time heat, a power or current limit, or PROCHOT held the processor or graphics card back, for how long, its peak temperature and power, and which program was in front. Heat throttling becomes a finding in Export for AI.
- **Name and version on top:** the top bar keeps the name and version as long as the window allows, the version is in the title bar too, and seven tabs fit narrow windows.
- **Smaller fixes:** NVMe drives report their thermal throttle events; a lighting test that failed now and then on build machines is fixed.
- The tabs are now Overview, Sensors, Fans, Health, Energy, Lighting and Settings (Ctrl+1 to Ctrl+7).

## Not yet tested

- **The wall power figure is an estimate** unless calibrated with a wall meter or read from a power supply that measures itself. It was checked against the test PC's own sensors (about 82 W idle at Base tier), not yet against a wall meter. Without full sensor access the processor's power is estimated from its load.
- Exchange prices were downloaded live for Estonia; the other areas are covered by tests with recorded responses.
- The Energy page, the drive and throttling sections and the network dialog were checked as off-screen renders in light and dark at three window widths with sample data, not clicked through on screen.
- The drive wear forecast, network data usage and throttling log are covered by tests with simulated weeks; real weeks will tell. If Intel's power-limit flag reads active at idle on some processor, the log would show idle "power-limited" episodes: please report it.
- As before: AMD processors, Radeon and Intel GPUs, boards other than the test PC's, embedded controllers, laptop batteries and USB devices are covered by tests but have not run on real hardware.

If something reads wrong, use **Report a problem** in the ⋯ menu, or open an issue with the output of `tools/SensorDump`.

The README has full details and the verification status.
