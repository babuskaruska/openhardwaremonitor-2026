> **Release candidate.** A pre-release for testers: the updater does not offer it. Install it by hand from the files below. Remove this paragraph for the final 1.1.3.

OHM Bench 1.1.3 is a trust and safety release: one name everywhere, fan control only where it is verified unless you say otherwise, and features that run as administrator no longer trust files other programs can change. OHM Bench is a **public beta**.

## Update by hand once

1.1.2 and earlier look for `OpenHardwareMonitor.exe` in a release and cannot find it, because the program is now `OHMBench.exe`. They point you to this page instead: download the installer or the executable below once; later versions update themselves again.

## Download

- **OHM-Bench-Setup.exe**: installer, for the current user without administrator rights (or for all users if you choose). Installed over an older copy, it removes the old program file.
- **OHMBench.exe**: the single self-contained file. Nothing to install.
- **OHMBench-win-x64.zip**: the same executable with its licence files.
- **OHMBench-win-arm64-experimental.zip**: Windows on ARM. Untested.
- **SHA256SUMS.txt** and **SHA256SUMS.txt.sig**: checksums and their signature (ECDSA P-256, see docs/code-signing.md).

The files are not code-signed yet (the SignPath Foundation asks for a better-known project; we will apply again), so SmartScreen may ask: choose **More info**, then **Run anyway**. Smart App Control, if it is on, blocks unsigned programs.

## One name: OHM Bench

- Program file `OHMBench.exe`, data folder `%LOCALAPPDATA%\OHMBench`, repository `babuskaruska/ohm-bench`, website https://babuskaruska.github.io/ohm-bench/.
- The data folder is moved once, whole, at the first start. If a file in it is in use, the old folder stays in use and the next start tries again.
- Start with Windows becomes the task `OHM Bench\Start with Windows`; an entry under the old name is replaced, so the program never starts twice.
- Settings, MQTT and Home Assistant names, Prometheus metrics and report formats keep their names on purpose: see docs/naming.md.

## Safety

- **Fan control on unverified hardware needs your consent.** Fans are controlled as before on verified hardware (the ITE IT8689E and NVIDIA graphics cards). Everything else (other motherboard chips, AMD graphics cards, NZXT Kraken) is read but not written until you turn on **Experimental fan control** in Settings; the Fans page marks those fans.
- **Stability tests are marked experimental**, on the Test page and on every new certificate (page, image and data), because no run has yet caught a real faulty part. Certificates from 1.1.2 and earlier still verify.
- **Security hardening of everything that runs as administrator**, including Start with Windows, updates, alert programs, the data folder, the PawnIO setup and remote web access. Details are in a security advisory published with the final 1.1.3.
- **Start with Windows** now starts a copy in `Program Files\OHM Bench`, made only after checking it against this release's signed checksums. A development build cannot be checked, says so, and leaves the option off.

## Certificates

- The card shows the graphics card's temperature when both parts were tested, and result names are no longer cut short.
- Processor tests list the processor's configured limits (PL1, PL2 and IccMax, or PPT, TDC and EDC) and say when it stayed far below them and its thermal limit, so something else held it back.
- The power test says "at full load": the test sets the load, the hardware decides the power.

## Honest claims

- README, website and window title say *public beta*; "400+ motherboards" says recognised, with how many are verified.
- The FAQ lists every service the app can contact, and when.

If something reads wrong, use **Report a problem** in the ⋯ menu, or open an issue with the output of `tools/SensorDump`.

Code signing policy: https://github.com/babuskaruska/ohm-bench/blob/master/docs/code-signing-policy.md
