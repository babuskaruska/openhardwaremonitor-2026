Recording for benchmarks, a fan control on/off switch, much more processor data, and updates that install themselves when you choose to.

## Download

- **OpenHardwareMonitor.exe**: Windows 10 and 11, x64. One self-contained file with no installer and no .NET runtime to install.
- **OpenHardwareMonitor-win-x64.zip**: the same executable with its licence file.
- **OpenHardwareMonitor-win-arm64-experimental.zip**: Windows on ARM. Untested.
- **SHA256SUMS.txt**: checksums for the files above.

From 0.11.0, choose **Install** under Settings › Updates. From 0.10.0, download the exe once and put it where your old copy is, or just run it: the newer copy takes over Start with Windows.

The executable is not code-signed, so SmartScreen may say "Windows protected your PC"; choose **More info**, then **Run anyway**.

## New in 0.12.0

- **Record a benchmark.** Press **Record** in the top bar (or Ctrl+Shift+R, or the tray menu), run Cinebench or a game, press **Stop**. You get a report on the clipboard for an AI assistant and a CSV of every sample. The report has:
  - power limits and microcode;
  - peaks and when they happened, and values under load;
  - how long each limit held the hardware back;
  - questions about throttling, cooling, undervolting, power limits and overclocking.

  Minimum and maximum values reset when a recording starts; Ctrl+R resets them at any time.
- **Fan control switch.** One switch on the Fans page, in Settings › Fans and in the tray menu turns fan control off completely. Every fan goes back to the motherboard and graphics driver, and nothing is applied, even after a restart. Turn it back on to restore your profile.
- **More processor data (Intel, with PawnIO):**
  - PL1 and PL2 power limits, tau, TDP and the current limit (IccMax);
  - the requested voltage (VID) of every core;
  - **Limits** sensors for thermal throttling, power limits and PROCHOT.

  The microcode revision is shown without a driver.
- **More graphics card data (NVIDIA):** the power limit, and Limits sensors for reaching the power limit, thermal slowdown and hardware slowdown.
- **Updates install in place.** **Install** downloads the new exe from this release, checks it against SHA256SUMS.txt, replaces the running copy and restarts, so Start with Windows keeps working.

## Fixes

- Starting with Windows kept launching an older copy, which kept asking to be updated. A newer copy now takes over Start with Windows when it starts.

The README has full details and the verification status.
