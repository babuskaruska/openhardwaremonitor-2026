Cooling health: Open Hardware Monitor now learns how warm each part of your PC runs at each load, over weeks and months, and tells you when cooling gets worse: dust, dried thermal paste, a weaker fan or pump. A new Health page shows what it learned.

## Download

- **OpenHardwareMonitor.exe**: Windows 10 and 11, x64. One self-contained file with no installer and no .NET runtime to install.
- **OpenHardwareMonitor-win-x64.zip**: the same executable with its licence files.
- **OpenHardwareMonitor-win-arm64-experimental.zip**: Windows on ARM. Untested.
- **SHA256SUMS.txt**: checksums for the files above.

From 0.15.0, choose **Install** under Settings › Updates, or let automatic updates install it. From 0.12.0, 0.13.0 or 0.14.0 the same works, but the window can look frozen for a minute while the download runs; wait, it restarts by itself. From an older version, download the exe once and run it: the newer copy takes over Start with Windows.

The executable is not code-signed, so SmartScreen may say "Windows protected your PC"; choose **More info**, then **Run anyway**.

## New in 0.16.0

- **Cooling health**, on by default, quietly in the background:
  - it learns, per part, how warm it runs **above room temperature** at **idle, light, medium and heavy** load: the processor, the graphics card (core and hot spot), each drive, the motherboard's power stage (VRM) and chipset, and memory modules with a sensor;
  - only **steady minutes** count, so warm-ups, spikes and the minutes after a game are left out; the processor and graphics card are also compared **per watt** under load, so a heavier game is not mistaken for worse cooling;
  - the **first week is the baseline**; after that, the last seven days of use are compared with it every ten minutes;
  - **Watch** means a moderate change on several days (for example idle 4 °C warmer above room temperature, or 8 % more heat per watt); **Worse** a clear one (7 °C, or 15 %). Fans that spin faster for the same temperature or slower at the same setting, and a widening gap between a graphics card's hot spot and its core, are found too;
  - boards without a room temperature sensor compare the parts with each other instead, with wider margins, and the page says so;
  - daily statistics only, about 2 MB a year in `cooling-history.json` in the data folder, kept for two years. Nothing leaves the PC.
- **The Health page** (between Fans and Lighting, Ctrl+4): one module per part with the main change, a table of the four loads (baseline, now, change), the reason in a sentence with its usual causes, and a weekly trend over the months with the baseline and every new start marked. **Details** has °C per watt, fan speeds, days and steady hours per load and the sensors used. While it learns, it shows how far each load is.
- **After cleaning or new thermal paste**, choose **I cleaned / repasted it: set new baseline** on a module, or for all parts at the bottom of the page. The history is kept, the trend marks the day, and the module shows how much cooler the part runs once a few days are learned.
- **Told once, not nagged:** when a part becomes Worse, a Windows notification (at most once a week per part, rule "Cooling got worse" in Settings › Alerts) that opens the part on the Health page, and a small "Cooling: CPU worse" chip on the overview.
- **Everywhere else:** Export for AI and `/api/v1/diagnostics` gain a Cooling health section and findings; the web server serves the full report, with trends, at `GET /api/v1/cooling`; a recording report compares the run's heavy-load cooling with the learned baseline.
- Settings › Cooling health turns learning off (what was learned is kept), starts a new baseline or deletes everything learned.
- **Smaller fixes:**
  - changing MQTT settings no longer freezes the window for up to 1.5 s while an unreachable broker times out, and the new connection opens only after the old one has closed, so Home Assistant does not briefly show the PC as offline;
  - the network module's download reading uses kbit/s, Mbit/s or Gbit/s like its rows (no more "0.0 Mbit/s" next to "71 kbit/s");
  - AMD processors: register reads reuse their buffers, so a sensor update no longer creates over a hundred small arrays on a 16-core Ryzen.
- The tabs are now Overview, Sensors, Fans, Health, Lighting and Settings (Ctrl+1 to Ctrl+6).

## Not yet tested

- **The cooling health thresholds are tuned on simulations, not yet on real months.** The engine was run through simulated years of use: seasons, weather, changing games, fan curves, zero-RPM graphics card fans, sleep, clock changes, missing room sensors, and slowly clogging, suddenly failing or repasted coolers. Healthy simulated PCs never raised Watch, and every simulated fault was found. Real PCs over real months will tell whether the margins are right; until then, treat Watch as a hint. Reports of false alarms, or of problems it missed, are very welcome.
- The Health page was checked as off-screen renders in light and dark at three window widths, not clicked through on screen, and only with simulated data.
- As in 0.15: AMD processors, Radeon and Intel GPUs, boards other than the test PC's, embedded controllers, laptop batteries and USB devices are covered by tests but have not run on real hardware.

If something reads wrong, use **Report a problem** in the ⋯ menu, or open an issue with the output of `tools/SensorDump`.

The README has full details and the verification status.
