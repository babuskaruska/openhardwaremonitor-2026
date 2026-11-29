A new look built like a measuring instrument, RGB lighting through OpenRGB, a faster start, optional automatic updates, and error reporting that keeps the app running.

## Download

- **OpenHardwareMonitor.exe**: Windows 10 and 11, x64. One self-contained file with no installer and no .NET runtime to install.
- **OpenHardwareMonitor-win-x64.zip**: the same executable with its licence file.
- **OpenHardwareMonitor-win-arm64-experimental.zip**: Windows on ARM. Untested.
- **SHA256SUMS.txt**: checksums for the files above.

From 0.12.0, choose **Install** under Settings › Updates. From 0.10.0 or 0.11.0, download the exe once and run it: the newer copy takes over Start with Windows.

The executable is not code-signed, so SmartScreen may say "Windows protected your PC"; choose **More info**, then **Run anyway**.

## New in 0.13.0

- **A new design, "Bench".** It is modelled on lab instruments, not web dashboards:
  - graphite or paper surfaces, with colour used only to report a state;
  - readings in a DIN-style face whose digits roll like an odometer;
  - segment meters instead of progress bars;
  - spring motion, and page changes with depth.

  Every page, the dialogs, the history window and the desktop gadget were redrawn. The old 2010 dialogs and the separate plot window are gone.
- **Spec sheets.** Each overview module opens a sheet of details for enthusiasts. For the CPU it shows:
  - family, model and stepping, and the microcode;
  - PL1, tau, PL2, TDP, IccMax and TjMax;
  - whether the limits are locked.
- **RGB lighting (new Lighting page).** Through OpenRGB's SDK server it works with motherboards, memory, graphics cards, fans, LED strips and peripherals.
  - Effects: Static, Breathing, Colour cycle, Rainbow, and two driven by your sensors: **Temperature** and **Load**.
  - Each effect can apply to all devices or to one device, with live LED previews and profiles.
  - **Control lighting** is off by default. Until you turn it on, nothing is sent to any device.
- **Faster and lighter.**
  - The window appears in about 0.2 s.
  - Sensor updates take 3–4 ms and allocate no memory.
  - Sensor history uses half the memory.
  - Tray icons are redrawn only when their value changes.
- **Automatic updates (optional).** Settings › Updates › Install updates automatically downloads and checks a new release in the background. It installs when you exit or at the next start, and never interrupts a recording or fan detection. It is off by default.
- **Error reporting that keeps working.**
  - If one part fails (a sensor, a fan curve, an alert, the lighting), it is logged and skipped while everything else keeps updating.
  - Crash reports say what the app was doing. The crash dialog can **Copy report** and, when it is safe, **Keep running**.
- **Better recording reports.**
  - A plain-language summary, for example "100 % CPU load but below PL1" or "GPU held at its power limit".
  - Duplicate sensors are merged.
  - A JSON file for scripts is added.
- **Web dashboard redesigned** for a phone or second screen:
  - rings with five-minute trends;
  - chips for active limits;
  - collapsible sensor cards, a filter, and a switch between °C and °F.

## Notes

- The executable is now stored uncompressed (about 120 MB). It starts faster and uses less memory.
- Windows Dynamic Lighting devices are not controlled yet. Windows lets only packaged apps drive them in the background.

The README has full details and the verification status.
