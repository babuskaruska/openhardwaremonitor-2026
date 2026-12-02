# Hardware support

OHM Bench separates two kinds of support:

- **Verified on real hardware**: someone ran it on that hardware and the
  readings were checked.
- **Recognised**: the code knows the hardware and unit tests cover it, but
  nobody has confirmed the readings on a real PC yet. It will probably work;
  a report tells us for sure.

Have hardware from the second list, or something missing entirely? Please
send a [hardware report](https://github.com/babuskaruska/openhardwaremonitor-2026/issues/new?template=hardware-report.yml):
it takes a few minutes and moves your hardware to the first list. The
hardware report in the app (⋯ › Hardware report…) and the `SensorDump` tool
contain no user name, computer name or serial numbers.

Access tiers: **Base** works without a driver or administrator rights
(graphics cards, drives, batteries, USB devices, Windows counters). **Deep**
needs the PawnIO driver and administrator rights (processor temperatures and
power, motherboard sensors and fans, memory temperatures).

## Verified on real hardware

The test PC: Windows 11, Intel Core i7-14700KF, Gigabyte B760M GAMING PLUS
WIFI DDR4, NVIDIA GeForce RTX 3070, Samsung 990 PRO NVMe, Corsair DDR4-3200.

| Part | What was verified | Tier |
|---|---|---|
| Intel Core i7-14700KF (Raptor Lake refresh, 8 P + 12 E) | Per-core load and clocks, P/E grouping; core and package temperatures, TjMax 100 °C, package power; PL1/PL2/TDP/IccMax, per-core VIDs, limit flags, microcode | Base, Deep |
| NVIDIA GeForce RTX 3070 | Temperature, hot spot, load, clocks, memory, power and power limit, NVML limit flags, fan speed; fan control (manual and back to automatic); D3D engine loads and video memory | Base (fan control as administrator) |
| ITE IT8689E on the Gigabyte B760M GAMING PLUS WIFI DDR4 | +12 V, +5 V, +3.3 V, VBat, six temperatures, two fans; CPU fan control 100 % to 0 % and back to automatic; fan pairing and calibration | Deep |
| Samsung 990 PRO 2TB (NVMe) and a second NVMe drive | SMART health, wear, temperatures, media errors; storage speed test; PCI Express link in the hardware report | Base |
| Corsair DDR4-3200 (2 modules) | Module names, size, speed and voltage from SMBIOS | Base |
| Intel and Realtek network adapters | Speed and data transferred | Base |
| Desktop without a battery | Battery group stays empty | Base |

Stability tests (processor with AVX2, core by core, memory, Direct3D 11
graphics, power) and the quick benchmarks were run on the same PC.

## Recognised (code and unit tests, not yet confirmed on real hardware)

### Processors

- **Intel**: Core 2 and older NetBurst parts, Atom (Silvermont, Airmont,
  Goldmont, Goldmont Plus, Tremont, Crestmont, Darkmont), Nehalem, Sandy
  Bridge, Ivy Bridge, Haswell, Broadwell, Skylake, Kaby Lake (and Coffee Lake),
  Cannon Lake, Ice Lake, Comet Lake, Tiger Lake, Rocket Lake, Alder Lake,
  Raptor Lake, Meteor Lake, Arrow Lake, Lunar Lake, Panther Lake, Nova Lake;
  Xeon Sapphire Rapids, Emerald Rapids, Granite Rapids, Diamond Rapids.
  Hybrid parts are grouped into P-cores and E-cores.
- **AMD**: families 0Fh, 10h–16h (Athlon, Phenom, FX and APUs), and Ryzen
  families 17h (Zen, Zen+, Zen 2), 19h (Zen 3, Zen 4) and 1Ah (Zen 5),
  including the Ryzen SMU power table and PPT/TDC/EDC limits.

### Graphics cards

- **NVIDIA** through NVAPI and NVML (GeForce and RTX; the RTX 3070 above is
  verified).
- **AMD Radeon** through ADL.
- **Intel** integrated and Arc graphics through the Windows graphics kernel
  (D3D engine loads, memory, power where reported).
- Any other WDDM adapter: engine loads and video memory through D3D.

### Motherboard sensor chips (Super I/O)

- **ITE**: IT8613E, IT8620E, IT8625E, IT8628E, IT8631E, IT8638E, IT8655E,
  IT8665E, IT8686E, IT8688E, IT8689E (verified), IT8696E, IT8705F, IT8712F,
  IT8716F, IT8718F, IT8720F, IT8721F, IT8726F, IT8728F, IT8771E, IT8772E,
  IT8790E, IT879xE, IT87952E; Gigabyte boards with a second ITE chip.
- **Nuvoton**: NCT5585D, NCT610x, NCT6683D, NCT6686D, NCT6687D, NCT6687DR,
  NCT6701D, NCT6771F, NCT6776F, NCT6779D, NCT6791D, NCT6792D, NCT6792DA,
  NCT6793D, NCT6795D, NCT6796D, NCT6796DR, NCT6796DS, NCT6797D, NCT6798D,
  NCT6799D.
- **Fintek**: F71808E, F71811, F71858, F71862, F71869, F71869A, F71878AD,
  F71882, F71889AD, F71889ED, F71889F.
- **Winbond**: W83627DHG, W83627DHG-P, W83627EHF, W83627HF, W83627THF,
  W83667HG, W83667HG-B, W83687THF.
- **ASUS ATK0110** (older ASUS boards, through ACPI).
- Board-specific labels and voltage scaling for more than 400 boards from
  ASRock, ASUS, Biostar, EVGA, Gigabyte, MSI and others. These boards are
  recognised; only the Gigabyte B760M GAMING PLUS WIFI DDR4 has been checked
  on real hardware so far. Fan control on every chip but the ITE IT8689E is
  experimental and needs **Experimental fan control** in Settings.

### Embedded controllers

- **ASUS** boards with extra EC sensors (chipset, VRM, T-sensor, water
  in/out, pump and fan speeds): PRIME X470-PRO, PRIME X570-PRO, PRIME
  Z690-A, ProArt X570-CREATOR WIFI, Pro WS X570-ACE, ROG CROSSHAIR VIII
  (Dark Hero, Formula, Hero, Hero Wi-Fi, Impact), ROG CROSSHAIR X670E
  (Extreme, Gene, Hero), ROG CROSSHAIR X870E (Apex, Dark Hero, Hero, Hero
  BTF), ROG MAXIMUS XI (Formula, Hero), ROG MAXIMUS XII (Hero Wi-Fi, Z490
  Formula), ROG MAXIMUS Z690 (Extreme Glacial, Formula, Hero), ROG MAXIMUS
  Z790 (Dark Hero, Formula, Hero), ROG STRIX B550-E and B550-I GAMING, ROG
  STRIX B850-E GAMING WIFI, ROG STRIX X570-E, X570-E II, X570-F and X570-I
  GAMING, ROG STRIX X670E-E and X670E-F GAMING WIFI, ROG STRIX X870E-E,
  X870E-H, X870-F and X870-I GAMING WIFI, ROG STRIX Z370-G, Z390-E, Z390-F
  and Z390-I GAMING, ROG STRIX Z690-A GAMING WIFI D4, Z690-G GAMING WIFI,
  ROG STRIX Z790-E, Z790-E II and Z790-I GAMING WIFI, ROG STRIX Z890-E
  GAMING WIFI, TUF GAMING X870-PLUS WIFI, Z170-A, Z170 PRO GAMING.
- **Framework** laptops (ChromeOS embedded controller).
- **Gigabyte** boards with the TAMG ACPI table.

### Memory

- Module details from SMBIOS on every PC (verified above).
- SPD details and module temperature sensors over SMBus (DDR4 and DDR5,
  JEDEC timings), through PawnIO.

### Drives

- NVMe drives through the Windows NVMe interface (verified above).
- SATA SSDs and hard disks through SMART, with vendor-specific attributes
  for Samsung, Intel, Micron/Crucial, Plextor, SandForce and Indilinx
  controllers.

### USB and serial devices

- **Coolers**: NZXT Kraken (X series and current Kraken and Kraken Elite), Aqua Computer D5
  NEXT, OCTO, QUADRO, high flow NEXT and Aquastream ULTIMATE.
- **Power supplies**: Corsair HX550i, HX650i, HX750i, HX850i, HX1000i,
  HX1200i, HX1500i, RM550i, RM650i, RM750i, RM850i, RM1000i (and other
  Corsair PSUs with a USB link); MSI MEG Ai1300P and other MSI PSUs with a
  USB link.
- **Fan controllers**: T-Balancer bigNG, Heatmaster. Off by default, because
  looking for them opens every serial port; turn on Settings → Sensors →
  External fan controllers. A PC where one was found before keeps it on.

### Laptops

- Batteries through Windows (charge, wear, capacities, charge and
  discharge rate).

## What is not supported

- Reading or changing BIOS settings, clocks or voltages (by design: the
  application never writes them).
- macOS and Linux (the code has old Linux paths, but nothing is tested).
- ARM64 Windows is built but untested.
