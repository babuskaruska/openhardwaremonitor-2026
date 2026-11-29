Faster and lighter: an idle window now uses about 1.4 % of one processor core instead of 8.9 %, and the hardware is ready in under half a second. Sensors can go to Grafana, Home Assistant and an in-game overlay. New users get a short welcome.

## Download

- **OpenHardwareMonitor.exe**: Windows 10 and 11, x64. One self-contained file with no installer and no .NET runtime to install.
- **OpenHardwareMonitor-win-x64.zip**: the same executable with its licence files.
- **OpenHardwareMonitor-win-arm64-experimental.zip**: Windows on ARM. Untested.
- **SHA256SUMS.txt**: checksums for the files above.

From 0.12.0, 0.13.0 or 0.14.0, choose **Install** under Settings › Updates. From an older version, download the exe once and run it: the newer copy takes over Start with Windows.

**Installing from 0.14.0 or earlier can make the window look frozen.** Those versions redraw the settings page for every piece of the download, so the window may stop responding for a minute or more while the download runs. Wait: it finishes, checks the file and restarts by itself. Or close it and download the exe from this page instead. 0.15.0 fixes this for later updates. Automatic updates are not affected, because they show no progress.

The executable is not code-signed, so SmartScreen may say "Windows protected your PC"; choose **More info**, then **Run anyway**.

If you use full sensor access and a reading that needs it is missing after the update, run **Settings › Hardware access › Full sensor access › Set up** again. It adds any PawnIO modules this version uses that are not installed yet.

## New in 0.15.0

- **Performance**, measured on the test PC without administrator rights, against 0.14.0:
  - idle CPU with the overview open: about 1.4 % of one core instead of 8.9 %; about 0.2 % minimised and 0.5 % in the tray;
  - hardware detected 0.43 s after start instead of 0.87 s: graphics cards, drives, network, batteries and USB devices are detected in parallel with the processor and board;
  - memory: about 133 MB working set and 67 MB private, and it stays flat over a long run (0.14: 146 MB and 79 MB, rising);
  - the overview repaints only the readings that change, and does nothing while it cannot be seen;
  - an NVIDIA graphics card update takes 2.7 ms instead of 6.6–8.3 ms and allocates no memory.
- **Integrations**, all off until you turn them on in Settings:
  - **Prometheus metrics** at `/metrics` on the web server, for Grafana;
  - **MQTT with Home Assistant discovery**: chosen sensors appear in Home Assistant as devices by themselves; TLS is supported and the password is stored encrypted for your Windows account;
  - **in-game overlay** through RivaTuner Statistics Server: processor and graphics temperature, load and power on top of games;
  - **CSV logging** of the sensors you choose, with units in the header.

  The README has the settings, topics, metric names and examples.
- **Welcome and what is new.** On the first start, a short tour explains the two levels of sensor access and the first settings. After an update, a notice above the overview offers what is new. Both are in the ⋯ menu.
- **An overview that scales** from two modules to a dozen: up to four columns on wide screens, memory modules inside the memory module, and network, battery, power and cooling folded to a compact strip when there are seven modules or more.
- **Results as sheets.** Record, Export for AI and saved reports end on a short sheet with the findings and the files, instead of a message box.
- **Redesigned dialogs**: alert rules (read back as a sentence), recent alerts, the PawnIO setup and the crash report now look like the rest of the application.
- **Scaled screens**: dialogs stay inside the screen at 125, 150 and 200 %, and the sensor list keeps its proportions when the window moves to a monitor with another scale.
- **One logo everywhere**: a processor with a live reading, for the window, taskbar, notification area, About and the web dashboard.
- **Web dashboard** in the application's colours and type, with stronger contrast for small text, and calm: limit chips pulse three times, then stay still.
- **Reliability, from a full audit of the code before this release:**
  - updates: a virus scanner briefly locking the new file can no longer leave the folder without `OpenHardwareMonitor.exe`; nothing is installed while Windows shuts down; restarting as administrator no longer interferes with the roll-back; a normal close after ten seconds confirms a new version, so a few quick restarts cannot roll back a good one;
  - AMD Radeon: a buffer handed to the driver at start was too small, so the driver could overwrite memory;
  - Gigabyte boards with a second ITE chip: detection now only reads; the chipset is switched to the fan controller only when fan control uses it;
  - the shared bus locks other tools also use (HWiNFO, AIDA64) are released on every path, and the ASUS embedded controller's bank is always restored;
  - one device that fails to update or to be detected no longer stops the others, and fans are still handed back at exit;
  - the web server limits queued requests, and CSV logging writes nothing until a sensor is chosen.
- **Keyboard and contrast:** Tab moves through dialogs in reading order and skips text that cannot be used; F10 opens the ⋯ menu; the menu key or Shift+F10 opens a sensor's menu.
- **Smaller fixes:**
  - installing an update reports its progress once per percent and keeps the window responsive;
  - memory timings with two decimals (0.94 ns, 13.75 ns);
  - no scroll bar on the overview when the modules fit;
  - a full drive no longer colours its temperature as warm: the meter shows the fill level, the text the temperature and wear;
  - captions and amber and green readings meet the WCAG AA contrast of 4.5:1;
  - the sensor menu loses Pen colour, which did nothing since the plot was removed in 0.13.

## Not yet tested

- MQTT with a real Mosquitto broker and Home Assistant, and the overlay with a real RivaTuner Statistics Server in a game. Both were tested against local test servers and with unit tests.
- Display scaling above 100 % on screen. The code was audited, but every screenshot was rendered at 100 %.
- The welcome, what is new, the result sheets and the redesigned dialogs were checked as off-screen renders in light and dark, not clicked through on screen.
- The performance figures come from one PC (Intel Core i7-14700KF, RTX 3070).
- As in 0.14: AMD processors, Radeon and Intel GPUs, boards other than the test PC's, embedded controllers, laptop batteries and USB devices are covered by tests but have not run on real hardware.

If something reads wrong, use **Report a problem** in the ⋯ menu, or open an issue with the output of `tools/SensorDump`.

The README has full details and the verification status.
