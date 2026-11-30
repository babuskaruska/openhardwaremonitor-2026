/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Generic;

namespace OpenHardwareMonitor.Hardware.Maintenance {

  /// <summary>One line of "what is new": a short title and one plain sentence.</summary>
  public sealed class ReleaseHighlight {

    public ReleaseHighlight(string title, string text) {
      Title = title;
      Text = text;
    }

    public string Title { get; }
    public string Text { get; }
  }

  /// <summary>
  /// The highlights of each minor version, shown in the application after an
  /// update. Each version lists what a user notices, in plain words; the
  /// release notes on GitHub keep the full list. A patch release with news of
  /// its own ("1.0.1") has its own list; other patch releases show their
  /// minor version's.
  /// </summary>
  public static class ReleaseHighlights {

    private static readonly Dictionary<string, ReleaseHighlight[]> highlights =
      new Dictionary<string, ReleaseHighlight[]>(StringComparer.Ordinal) {
        ["1.1"] = new[] {
          new ReleaseHighlight("Game lab",
            "Frame rate, frame times and 1 % lows the PresentMon way, with nothing injected. Each game " +
            "session is kept with its temperatures, power, cost and what held it back."),
          new ReleaseHighlight("A year of sensor history",
            "Readings kept for up to a year in a few MB, compared at the same load with a week, a month or " +
            "a year ago. A timeline lists updates, new parts and problems in words."),
          new ReleaseHighlight("PC doctor",
            "Crashes and sudden restarts next to the temperatures and power of that moment, power supply " +
            "readings, and what changed after a BIOS or driver update."),
          new ReleaseHighlight("Desktop widgets and a sensor panel",
            "Widgets on the desktop with the readings you choose, and a full-screen panel for a small " +
            "second screen: four ready-made panels and a designer for your own."),
          new ReleaseHighlight("Your overview, your style",
            "Drag, hide and widen modules, pick a display profile such as Gaming, and choose the Bench, " +
            "Minimal, Professional or Ultra Dark style with one of seven accents."),
          new ReleaseHighlight("Smarter fan curves",
            "A curve can follow several sensors at once. The curve tuner tests your PC under load and " +
            "suggests the quietest curve that holds your target temperature."),
          new ReleaseHighlight("Cooling score and thermal map",
            "A cooling efficiency score from 0 to 100 with the evidence behind it, and a map of the PC " +
            "that shows where the heat is (Health, Map)."),
          new ReleaseHighlight("Other PCs and your phone",
            "Every PC on your network on one page, a phone paired by QR code with the dashboard as an " +
            "app, and alerts through ntfy, Discord or Home Assistant if you want them.")
        },
        ["1.0.1"] = new[] {
          new ReleaseHighlight("Now called OHM Bench",
            "Open Hardware Monitor 2026 is now OHM Bench. Your settings, data, fan curves and Start with " +
            "Windows stay exactly as they were."),
          new ReleaseHighlight("Updates that cannot be faked",
            "Every update is checked against the OHM Bench signing key before it is installed. An update " +
            "without a valid signature is refused."),
          new ReleaseHighlight("Fans safe when things go wrong",
            "If OHM Bench is ended or freezes, a small watchdog hands the fans back to the hardware. A fan " +
            "whose sensor disappears goes to full speed."),
          new ReleaseHighlight("Check my PC",
            "One plain answer: what is fine, what needs attention and what could not be measured, each " +
            "with how sure it is."),
          new ReleaseHighlight("Before and after maintenance",
            "Tell OHM Bench before you clean or repaste; a few days later it shows whether the parts " +
            "really run cooler at the same load."),
          new ReleaseHighlight("Help verify your hardware",
            "A 60-second anonymous sensor report you can read, save and send as a ready-filled GitHub " +
            "report. Nothing is uploaded by itself."),
          new ReleaseHighlight("A hardened release pipeline",
            "Releases are built by GitHub Actions pinned to exact versions, with build provenance for " +
            "every file.")
        },
        ["1.0"] = new[] {
          new ReleaseHighlight("A Test page for stability",
            "Processor, core-by-core, memory, graphics card and power tests that check every result, not only " +
            "the heat, with safety limits. Open it with Ctrl+6."),
          new ReleaseHighlight("Certificates for long passes",
            "A passed 30- or 60-minute run earns a certificate with your system, the run and its peaks, and a " +
            "checksum so it can be verified."),
          new ReleaseHighlight("Benchmarks and storage speed",
            "Quick processor, memory and graphics benchmarks and a drive speed test, each compared with your " +
            "earlier runs, so a loss of speed is noticed."),
          new ReleaseHighlight("Every reading says where it is from",
            "Measured, estimated or calibrated, with a warning for stuck or jumping readings. Rename, hide or " +
            "correct a sensor, or calibrate it against a meter."),
          new ReleaseHighlight("Alerts that do something",
            "Besides the notification, an alert can play a sound, run a program, or put the PC to sleep or shut " +
            "it down after a countdown you can cancel."),
          new ReleaseHighlight("Reports for a sale or a repair",
            "A hardware report, a PC health report with its evidence, a comparison of two reports, and a " +
            "diagnostic bundle with exactly what you choose."),
          new ReleaseHighlight("Settings in categories",
            "Fifteen categories with search (Ctrl+F) instead of one long page. Trust and privacy lists what is " +
            "read, changed, kept and sent."),
          new ReleaseHighlight("Safe mode, portable, backups",
            "After repeated crashes it starts without fan control or lighting. Data can live next to the program, " +
            "and one file backs up everything.")
        },
        ["0.17"] = new[] {
          new ReleaseHighlight("What your PC draws from the wall",
            "The whole PC in watts, on the overview and the new Energy page (Ctrl+5): processor, " +
            "graphics card, the rest and the power supply's losses."),
          new ReleaseHighlight("What it costs to run",
            "Today, this month with a forecast, and all time. A fixed price, day and night " +
            "rates, or the hourly exchange price for your area, with extras and VAT."),
          new ReleaseHighlight("The cheapest hours",
            "With exchange prices, the price curve for today and tomorrow and the cheapest " +
            "three hours, a good time for a long render, a game download or a backup."),
          new ReleaseHighlight("Matched to a wall meter",
            "Calibrate once with a plug-in meter and every figure follows. Power supplies that " +
            "measure themselves are read directly."),
          new ReleaseHighlight("How long your SSDs last",
            "The Health page learns how much you write to each SSD a day and forecasts how long " +
            "its rated endurance lasts. Media errors and low spare blocks are flagged."),
          new ReleaseHighlight("Network data per month",
            "Downloads and uploads per day and per billing month, on the network module. Set a " +
            "monthly cap to be told at 80 and 100 %."),
          new ReleaseHighlight("What held your PC back",
            "A throttling log: when heat or a power limit slowed the processor or graphics card, " +
            "for how long, and which program was running."),
          new ReleaseHighlight("Name and version on top",
            "The name and version now stay in the top bar and the title bar, and the tabs fit " +
            "narrow windows.")
        },
        ["0.16"] = new[] {
          new ReleaseHighlight("Cooling health",
            "Learns how warm each part runs at each load and tells you when cooling gets worse: " +
            "dust, dried thermal paste, a weaker fan or pump. Open the new Health page (Ctrl+4)."),
          new ReleaseHighlight("Measured above room temperature",
            "Steady minutes only, compared above room temperature and per watt, so summer or a " +
            "heavier game is not mistaken for worse cooling."),
          new ReleaseHighlight("Cleaned it? See the difference",
            "After cleaning or new paste, set a new baseline. The trend marks the day, and the " +
            "page shows how much cooler each part runs."),
          new ReleaseHighlight("Told once, not nagged",
            "When a part gets clearly worse, one notification a week at most, and a small chip " +
            "on the overview. Everything learned stays on this PC.")
        },
        ["0.15"] = new[] {
          new ReleaseHighlight("A new look for the icon",
            "One mark everywhere: the window, taskbar, notification area, About and the web " +
            "dashboard. A processor with a live reading, which is what the application shows."),
          new ReleaseHighlight("A welcome for new users",
            "A short tour explains the two levels of sensor access and the first settings. " +
            "Open it again any time from ⋯ › Welcome."),
          new ReleaseHighlight("Grafana, Home Assistant, game overlay",
            "Prometheus metrics at /metrics, MQTT with Home Assistant discovery, and sensors on top " +
            "of games through RivaTuner. All off until you turn them on in Settings."),
          new ReleaseHighlight("Updates without freezing",
            "From now on, installing an update shows its progress and keeps the window " +
            "responsive. Installing this version from 0.14 could still look frozen for a while."),
          new ReleaseHighlight("An overview that scales",
            "Up to four columns on wide screens, memory modules inside the memory module, and " +
            "network, battery, power and cooling folded to a compact strip when there are many."),
          new ReleaseHighlight("Results you can act on",
            "Record, Export for AI and saved reports end on a short sheet with the findings and " +
            "the files, instead of a message box."),
          new ReleaseHighlight("Calmer dialogs",
            "Alert rules, recent alerts, the PawnIO setup and the crash report now look and read " +
            "like the rest of the application."),
          new ReleaseHighlight("Better on scaled screens",
            "Dialogs stay inside the screen at 125, 150 and 200 %, and the sensor list keeps its " +
            "proportions when the window moves to a monitor with another scale.")
        },
        ["0.14"] = new[] {
          new ReleaseHighlight("AMD Ryzen, Zen 1 to Zen 5",
            "Temperatures per CCD, package and core power, and PPT, TDC and EDC with their limits, " +
            "through PawnIO."),
          new ReleaseHighlight("More than 400 motherboards",
            "Named fan, voltage and temperature sensors for ASUS, MSI, Gigabyte, ASRock and more, " +
            "plus ASUS embedded controller sensors."),
          new ReleaseHighlight("Every GPU, every engine",
            "3D, copy and video engine load and video memory for NVIDIA, AMD and Intel, and " +
            "modern Radeon sensors."),
          new ReleaseHighlight("Network, battery, USB coolers",
            "Network speed, laptop batteries, NZXT Kraken, Aqua Computer and Corsair and MSI " +
            "power supplies."),
          new ReleaseHighlight("Memory temperatures and timings",
            "DDR4 and DDR5 module temperatures and SPD timings over SMBus, read only.")
        }
      };

    /// <summary>
    /// The highlights of a version's own patch release when it has a list,
    /// else of its minor release; empty when none are written.
    /// </summary>
    public static IReadOnlyList<ReleaseHighlight> For(SemanticVersion version) {
      if (highlights.TryGetValue(version.Major + "." + version.Minor + "." + version.Patch,
        out ReleaseHighlight[]? patch))
        return patch;
      string key = version.Major + "." + version.Minor;
      return highlights.TryGetValue(key, out ReleaseHighlight[]? list)
        ? list : Array.Empty<ReleaseHighlight>();
    }
  }

  /// <summary>
  /// Decides, once per start, whether to welcome a new user or to mention
  /// what is new after an update, and remembers what was seen in the
  /// settings:
  ///
  /// * <c>onboarding.version</c>: the welcome version that was shown, so a
  ///   later, reworked welcome can be offered to people who saw an older one.
  /// * <c>app.lastVersion</c>: the version that ran last.
  /// * <c>whatsNew.pending</c>: an update whose highlights the user has not
  ///   opened or dismissed yet; it survives restarts until then.
  /// </summary>
  public sealed class Introduction {

    /// <summary>Raise when the welcome changes enough to show it again.</summary>
    public const int WelcomeVersion = 1;

    public const string WelcomeKey = "onboarding.version";
    public const string LastVersionKey = "app.lastVersion";
    public const string PendingKey = "whatsNew.pending";

    private readonly ISettings settings;

    private Introduction(ISettings settings, SemanticVersion running) {
      this.settings = settings;
      Running = running;
    }

    /// <summary>The running version without pre-release or build parts.</summary>
    public SemanticVersion Running { get; }

    /// <summary>The version that ran before this start, if it is known.</summary>
    public SemanticVersion? Previous { get; private set; }

    /// <summary>A first start: show the welcome.</summary>
    public bool ShowWelcome { get; private set; }

    /// <summary>An update not yet acknowledged: offer what is new, unasked only as a banner.</summary>
    public bool ShowWhatsNew {
      get { return settings.GetValue(PendingKey, "") == Running.ToString(); }
    }

    public IReadOnlyList<ReleaseHighlight> Highlights {
      get { return ReleaseHighlights.For(Running); }
    }

    /// <summary>
    /// Reads the state for this start and records the running version.
    /// </summary>
    /// <param name="usedBefore">The settings show an earlier session (for
    /// example a saved window position), so this is not a first start even
    /// when a version from before this mechanism ran.</param>
    /// <param name="installedUpdate">This start completes an update the
    /// application installed itself.</param>
    public static Introduction Evaluate(ISettings settings, string runningVersion,
      bool usedBefore, bool installedUpdate) {
      if (!SemanticVersion.TryParse(runningVersion, out SemanticVersion? parsed))
        parsed = new SemanticVersion(0, 0, 0);
      Introduction state = new Introduction(settings, parsed!.Core);
      SemanticVersion.TryParse(settings.GetValue(LastVersionKey, ""), out SemanticVersion? previous);
      state.Previous = previous;

      bool seenWelcome = settings.Contains(WelcomeKey);
      bool firstStart = !usedBefore && previous == null && !seenWelcome;
      state.ShowWelcome = firstStart;

      // An earlier session without a recorded version ran a version from
      // before this mechanism, so it was older.
      bool updated = installedUpdate ||
        (previous != null ? state.Running > previous : usedBefore);
      if (updated && !firstStart)
        settings.SetValue(PendingKey, state.Running.ToString());
      settings.SetValue(LastVersionKey, state.Running.ToString());
      return state;
    }

    public void MarkWelcomeSeen() {
      settings.SetValue(WelcomeKey, WelcomeVersion.ToString(System.Globalization.CultureInfo.InvariantCulture));
      ShowWelcome = false;
    }

    public void MarkWhatsNewSeen() {
      settings.Remove(PendingKey);
    }
  }
}
