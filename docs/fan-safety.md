# Fan safety when things go wrong

Fan control must not depend on the application closing properly. This page
describes what happens when the application is ended by force, stops
responding, loses a temperature sensor, or Windows itself stops. The code is
in `Hardware/FanSafety/` and `Hardware/FanCurveController.cs`.

## The fan watchdog

While at least one fan is under software control (a fixed speed, a curve, a
profile or fan detection), a second copy of the executable runs as the
watchdog: `OpenHardwareMonitor.exe --fan-watchdog <pid> <token>`.

- It is started through a short-lived helper (`--fan-watchdog-launch`) that
  exits at once, so the watchdog has no living parent. Ending the application
  in Task Manager (End task or End process tree) does not end the watchdog.
- It has the same elevation as the application, no window, below-normal
  priority, and it opens no hardware until it has to act. It wakes once a
  second to read a few bytes of shared memory.
- It exits by itself when no fan is under software control any more, and when
  the application closes properly.

### What the application hands over

| Where | What | When |
|---|---|---|
| Shared memory `Local\OpenHardwareMonitor.FanWatchdog.<token>` (8 KB) | a heartbeat counter and time, the update interval, the list of fans under control, a clean-exit flag | heartbeat after every sensor update; list when it changes |
| `fans-under-control.txt` in the data folder | the same list, the session token, the Windows start it belongs to, whether the watchdog already handed the fans back | when the list changes; deleted when the list becomes empty or on a clean exit |

For every fan the list holds what another process needs to hand it back:

- **Super I/O (motherboard):** the chip and the register state the channel had
  before software control took it (IT87xx: PWM control, output mode, 8-bit
  duty, Gigabyte controller state; NCT67xx: mode and PWM command). A fresh
  process has nothing saved, so this state is loaded into the chip driver and
  written back. Only a state that hands the channel to the chip's automatic
  control, or holds it at 50 % or more, is ever loaded; otherwise (and for the
  Fintek and Winbond chips, whose automatic states are not verified) the fan
  goes to full speed.
- **NVIDIA and AMD graphics cards:** the driver's automatic mode. The driver
  keeps a manual level after the process that set it is gone.
- **Coolers without an automatic mode (NZXT Kraken):** left as they are. Their
  duty never goes below the cooler's own minimum (20 to 60 %).

### Timings

| Situation | What the watchdog does | When |
|---|---|---|
| The application process ends without the clean-exit flag | opens only the hardware groups the fans belong to, hands every listed fan back, logs it, marks the file, exits | within about 1 s, plus 1 to 3 s to open the hardware |
| The heartbeat stands still while the process lives | takes the Super I/O bus lock (`Global\Access_ISABUS.HTP.Method`, 2 s timeout); if it gets it, hands the fans back and logs it; if not, logs once and tries again every 5 s | after 10 s (or 3 update intervals if longer: 15 s at 5 s) |
| The application responds again after such a hand back | the application notices, pauses fan control for the session and shows a notice | at its next sensor update |
| Clean exit, or no fan under control any more | exits, touching nothing | within about 1 s |

The bus lock is the one every Super I/O access of the application holds for
the whole access, so the watchdog never writes while the application is in the
middle of a chip access. Graphics cards need no lock. The heartbeat clock does
not run while the PC sleeps, so waking up is never taken for a hang.

## A curve that loses its sensor

When the temperature a curve follows has no value, is not a number, or is gone
for 5 seconds (and at least 2 updates), its fan goes to a safe duty:

- processor, pump and case fans (motherboard, coolers): **full speed**;
- graphics card fans: **the driver's automatic control**, which reads the
  card's own temperature.

The user is told once. When the sensor reports again, the curve takes over.

A curve can follow several temperatures (for example the processor package,
the graphics core, the VRM and an NVMe drive), each with its own points. The
rule then applies per source:

- a source that misses a reading is not combined any more, but the duty it
  last asked for is a floor: while it is missing the fan never goes below
  that duty, so a gap in the hottest sensor never lowers the fan. It is a
  floor, not a hold: the fan still rises with the sources that report, and a
  slow ramp-up rate does not delay it;
- a source missing for 5 seconds (and at least 2 updates) while another still
  reports is left out, logged, and the user is told once; its floor stays
  until it reports again, and then it joins at once;
- when that source is the curve's processor temperature (the package or
  Tctl reading if the curve follows several processor temperatures) and it
  has been missing for 30 seconds, the fan goes to the same safe duty as
  when every source is lost (full speed, or the graphics driver for a
  graphics card fan), and the user is told; the curve takes over again when
  the processor temperature reports;
- when no source reports, the fail-safe above applies (full speed, or the
  graphics driver).

The run-away rule looks at every source that reports: the one nearest its
limit decides, and the fan only leaves full speed once every limited source
is 10 °C below its limit and none of them is missing. Ramp rates (a curve
may limit how fast it speeds up, at most 30 s for 0 to 100 %, and slows down)
never delay the fail-safe or the run-away rule: both write full speed at once.

## The fan curve tuner

The tuner (Fans page, "Find quietest curve") runs only when the user presses
Start in its window, and applies nothing until the user presses Apply. The
code is in `Hardware/FanTuner/`. While it runs:

- it needs the fan's calibration and never writes a duty below the measured
  start duty;
- the fan stays under software control, so the watchdog covers it like any
  curve; curves and detection keep their hands off the fan;
- it stops at once, ends its test load and gives the fan its previous setting
  back when the processor or graphics card comes within 5 °C of the stress
  test's limits, the tuned temperature is 15 °C above the target (or above
  where the user's own setting settled), a temperature is missing for 5 s, the
  fan reads stopped for 4 s, the test load ends by itself, an error happens,
  the 22-minute budget runs out, the user cancels or closes the window, fan
  control is turned off, a profile is applied, or the application exits;
- if anything else changes the fan, it stops and leaves the fan as that set it.

An applied curve keeps the previous setting in the settings file
(`<control>/curve.beforeTuner`); "Put back the previous setting" restores it,
also after a restart.

## The start after a session that ended badly

If the last session did not close properly (its session marker is still
there) and `fans-under-control.txt` exists, fans were under control when it
ended:

1. Fans recorded in the same Windows start that the watchdog did not already
   hand back are handed back as soon as the hardware is open, before any curve
   or fixed speed runs.
2. Fan control is then paused for the session: saved fixed speeds and curves
   are not applied. A notice says so; clicking it, or turning fan control on in
   Settings, applies them again. Settings › Fan control › "Use saved fan
   settings after a crash" skips the pause.
3. Before that, the start waits up to 10 s for the previous session's watchdog
   if it is still running.

## Windows crash, power loss, restart

At every power-on and restart the firmware (BIOS/UEFI) resets the Super I/O
chip and the embedded controller to the fan curves set in the BIOS, and the
graphics driver starts its fans on automatic. A manual duty cannot survive a
restart. What matters is that nothing applies a dangerous state again at the
next start:

- `fans-under-control.txt` records the Windows start (`BootId`). After a
  restart nothing is written back to the chips, because the firmware already
  reset them.
- Fan control is paused for that session (see above), so a saved fixed speed
  or curve is only applied once the user turns fan control on again.
- With fan control turned off, or in safe mode, nothing is applied either.

## Test switches

These are compiled into every build but do nothing unless given on the command
line (or as environment variables):

| Switch | Environment variable | Effect |
|---|---|---|
| `--debug-freeze-sensor-thread-after <s>` | `OHM_DEBUG_FREEZE_SENSOR_THREAD_AFTER` | the sensor thread stops that many seconds after the start, once, as if hung |
| `--debug-freeze-for <s>` | `OHM_DEBUG_FREEZE_FOR` | how long it stays stopped (default 60) |
| `--debug-freeze-hold-bus` | `OHM_DEBUG_FREEZE_HOLD_BUS=1` | also holds the Super I/O bus lock while stopped, so the watchdog has to wait |
| `--debug-lose-fan-sources-after <s>` | `OHM_DEBUG_LOSE_FAN_SOURCES_AFTER` | every fan curve's temperature reads as missing that many seconds after the start |
| `--debug-lose-fan-sources-for <s>` | `OHM_DEBUG_LOSE_FAN_SOURCES_FOR` | for this long (default 20) |

Each switch writes a line to the application log when it is set and when it
acts.
