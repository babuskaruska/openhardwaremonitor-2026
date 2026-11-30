/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Generic;
using System.Text;

namespace OpenHardwareMonitor.Hardware.Reports {

  /// <summary>How sure the project is that a part reads right.</summary>
  public enum SupportLevel {
    /// <summary>Someone ran it on that hardware and the readings were checked.</summary>
    Verified,
    /// <summary>The code knows the hardware and tests cover it; no report from a real PC yet.</summary>
    Recognised,
    /// <summary>Not on the list in docs/HARDWARE.md: it may work through a general path.</summary>
    Unlisted
  }

  /// <summary>A part of this PC as the support view sees it: type, name, identifier and its sub-parts (sensor chips, modules).</summary>
  public sealed class SupportInput {
    public HardwareType Type { get; init; }
    public string Name { get; init; } = "";
    public string Identifier { get; init; } = "";
    public IReadOnlyList<SupportInput> Subs { get; init; } = Array.Empty<SupportInput>();
  }

  /// <summary>A sensor chip or controller under a part, with its own support level.</summary>
  public sealed class SupportChip {
    public string Name { get; init; } = "";
    public SupportLevel Level { get; init; }
  }

  /// <summary>What this PC's part reads, how sure that is, and what it needs.</summary>
  public sealed class PartSupport {
    public string Part { get; init; } = "";
    /// <summary>The caption code: CPU, GPU, MB, RAM, SSD, BAT, USB.</summary>
    public string Kind { get; init; } = "";
    public SupportLevel Level { get; init; }
    /// <summary>Why it has that level: "Verified on the test PC", "Recognised: NVIDIA through NVAPI and NVML".</summary>
    public string Basis { get; init; } = "";
    public IReadOnlyList<SupportChip> Chips { get; init; } = Array.Empty<SupportChip>();
    public IReadOnlyList<string> Reads { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> Estimated { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> Missing { get; init; } = Array.Empty<string>();
    /// <summary>What it needs: no driver, administrator rights, or PawnIO and administrator rights for some readings.</summary>
    public string Access { get; init; } = "";
    /// <summary>True when some readings of this part need PawnIO and administrator rights and they are not on now.</summary>
    public bool NeedsDeepAccess { get; init; }
  }

  /// <summary>
  /// The support list of docs/HARDWARE.md, embedded: what is verified on a
  /// real PC, and the chips, boards and graphics families the code
  /// recognises. Keep it in step with the document (a test compares them).
  /// </summary>
  public static class HardwareSupportList {

    /// <summary>The test PC's parts, verified on real hardware (docs/HARDWARE.md, "Verified on real hardware").</summary>
    public static readonly IReadOnlyList<(HardwareType Type, string Model)> Verified = new[] {
      (HardwareType.CPU, "i7-14700KF"),
      (HardwareType.GpuNvidia, "RTX 3070"),
      (HardwareType.SuperIO, "IT8689E"),
      (HardwareType.Mainboard, "B760M GAMING PLUS WIFI DDR4"),
      (HardwareType.HDD, "990 PRO"),
    };

    /// <summary>Super I/O chips (docs/HARDWARE.md, "Motherboard sensor chips"; its "IT879xE" and "NCT610x" written out).</summary>
    public static readonly IReadOnlyList<string> Chips = new[] {
      // ITE
      "IT8613E", "IT8620E", "IT8625E", "IT8628E", "IT8631E", "IT8638E", "IT8655E", "IT8665E", "IT8686E", "IT8688E",
      "IT8689E", "IT8696E", "IT8705F", "IT8712F", "IT8716F", "IT8718F", "IT8720F", "IT8721F", "IT8726F", "IT8728F",
      "IT8771E", "IT8772E", "IT8790E", "IT8791E", "IT8792E", "IT8795E", "IT87952E",
      // Nuvoton
      "NCT5585D", "NCT6102D", "NCT6104D", "NCT6106D", "NCT6683D", "NCT6686D", "NCT6687D", "NCT6687DR", "NCT6701D", "NCT6771F", "NCT6776F",
      "NCT6779D", "NCT6791D", "NCT6792D", "NCT6792DA", "NCT6793D", "NCT6795D", "NCT6796D", "NCT6796DR", "NCT6796DS",
      "NCT6797D", "NCT6798D", "NCT6799D",
      // Fintek
      "F71808E", "F71811", "F71858", "F71862", "F71869", "F71869A", "F71878AD", "F71882", "F71889AD", "F71889ED",
      "F71889F",
      // Winbond
      "W83627DHG", "W83627DHG-P", "W83627EHF", "W83627HF", "W83627THF", "W83667HG", "W83667HG-B", "W83687THF",
      // ASUS, through ACPI
      "ATK0110"
    };

    /// <summary>Graphics families and how they are read (docs/HARDWARE.md, "Graphics cards").</summary>
    public static string? GraphicsPath(HardwareType type) {
      switch (type) {
        case HardwareType.GpuNvidia: return Tr("NVIDIA graphics through NVAPI and NVML");
        case HardwareType.GpuAti: return Tr("AMD Radeon graphics through ADL");
        case HardwareType.GpuIntel: return Tr("Intel graphics through the Windows graphics kernel");
        default: return null;
      }
    }

    /// <summary>
    /// Upper case, single spaces, no trademark signs or hyphens:
    /// "Intel(R) Core(TM)  i7-14700KF" → "INTEL CORE I714700KF",
    /// "NCT6687D-R" → "NCT6687DR".
    /// </summary>
    internal static string Normalize(string text) {
      StringBuilder b = new StringBuilder(text.Length);
      bool space = false;
      for (int i = 0; i < text.Length; i++) {
        char c = text[i];
        if (c == '(' && i + 2 < text.Length && (text.Substring(i).StartsWith("(R)", StringComparison.OrdinalIgnoreCase) ||
          text.Substring(i).StartsWith("(TM)", StringComparison.OrdinalIgnoreCase))) {
          i = text.IndexOf(')', i);
          continue;
        }
        if (c == '-' || c == '®' || c == '™')
          continue;
        if (char.IsWhiteSpace(c) || c == '_') {
          space = b.Length > 0;
          continue;
        }
        if (space) {
          b.Append(' ');
          space = false;
        }
        b.Append(char.ToUpperInvariant(c));
      }
      return b.ToString();
    }

    /// <summary>
    /// Whether <paramref name="model"/> appears in <paramref name="name"/> as
    /// whole words, and not as a different model that starts the same way
    /// ("RTX 3070" is not "RTX 3070 Ti" or "RTX 3070 Laptop GPU"; "990 PRO"
    /// is not "990 PRO X"). An
    /// "x" in the model stands for one digit.
    /// </summary>
    public static bool Names(string name, string model) {
      string n = Normalize(name), m = Normalize(model);
      if (m.Length == 0)
        return false;
      for (int start = 0; start + m.Length <= n.Length; start++) {
        if (!At(n, start, m))
          continue;
        bool before = start == 0 || !char.IsLetterOrDigit(n[start - 1]);
        int end = start + m.Length;
        bool after = end == n.Length || !char.IsLetterOrDigit(n[end]);
        if (!before || !after)
          continue;
        // A suffix word that makes it a different model.
        string rest = n.Substring(end).TrimStart();
        if (StartsWithWord(rest, "TI") || StartsWithWord(rest, "SUPER") || StartsWithWord(rest, "X") ||
          StartsWithWord(rest, "PLUS") || StartsWithWord(rest, "EVO") || StartsWithWord(rest, "LAPTOP") ||
          StartsWithWord(rest, "MOBILE"))
          continue;
        return true;
      }
      return false;
    }

    private static bool At(string n, int start, string m) {
      for (int i = 0; i < m.Length; i++) {
        char want = m[i], have = n[start + i];
        if (want == 'X' && i > 0 && char.IsDigit(m[i - 1]) && char.IsDigit(have))
          continue; // "IT879xE": any digit
        if (want != have)
          return false;
      }
      return true;
    }

    private static bool StartsWithWord(string text, string word) {
      return text.StartsWith(word, StringComparison.Ordinal) &&
        (text.Length == word.Length || !char.IsLetterOrDigit(text[word.Length]));
    }

    /// <summary>The verified model a part's name matches, or null.</summary>
    public static string? VerifiedModel(HardwareType type, string name) {
      foreach ((HardwareType t, string model) in Verified)
        if (t == type && Names(name, model))
          return model;
      return null;
    }

    /// <summary>The recognised chip a sensor chip's name matches, or null.</summary>
    public static string? RecognisedChip(string name) {
      foreach (string chip in Chips)
        if (Names(name, chip))
          return chip;
      return null;
    }
  }

  /// <summary>
  /// "What is supported on this PC": for each part, what it reads (from
  /// <see cref="SensorCoverage"/>), whether that is verified on real hardware
  /// or only recognised (<see cref="HardwareSupportList"/>), and what needs
  /// PawnIO or administrator rights.
  /// </summary>
  public static class HardwareSupport {

    /// <summary>The parts of the sensor tree, without network adapters (their names can be personal) and the computed PC power.</summary>
    public static List<SupportInput> Inputs(IComputer computer) {
      List<SupportInput> parts = new List<SupportInput>();
      IHardware[] roots;
      try {
        roots = computer.Hardware ?? Array.Empty<IHardware>();
      } catch (Exception) {
        return parts;
      }
      foreach (IHardware h in roots)
        if (h.HardwareType != HardwareType.Network && h.HardwareType != HardwareType.PowerMonitor)
          parts.Add(Input(h));
      return parts;
    }

    private static SupportInput Input(IHardware h) {
      List<SupportInput> subs = new List<SupportInput>();
      foreach (IHardware sub in h.SubHardware ?? Array.Empty<IHardware>())
        subs.Add(Input(sub));
      return new SupportInput { Type = h.HardwareType, Name = h.Name ?? "", Identifier = h.Identifier?.ToString() ?? "", Subs = subs };
    }

    public static List<PartSupport> Build(IReadOnlyList<SupportInput> parts, IReadOnlyList<CoverageRow> coverage, AccessTier tier) {
      List<PartSupport> result = new List<PartSupport>();
      foreach (SupportInput part in parts) {
        CoverageRow? row = null;
        foreach (CoverageRow r in coverage)
          if (r.Part == part.Name) {
            row = r;
            break;
          }
        List<SupportChip> chips = new List<SupportChip>();
        foreach (SupportInput sub in part.Subs)
          if (sub.Type == HardwareType.SuperIO || sub.Type == HardwareType.EmbeddedController)
            chips.Add(new SupportChip { Name = sub.Name, Level = ChipLevel(sub) });
        (SupportLevel level, string basis) = Judge(part, chips);
        (string access, bool deepPart) = Access(part.Type, tier);
        List<string> reads = new List<string>();
        if (row != null) {
          reads.AddRange(row.Measured);
          foreach (string c in row.Calibrated)
            if (!reads.Contains(c))
              reads.Add(c);
        }
        IReadOnlyList<string> missing = row?.Unsupported ?? Array.Empty<string>();
        // A memory module (SPD) has temperatures and timings, never a load of its own.
        if (part.Type == HardwareType.RAM && part.Identifier.Contains("/dimm/")) {
          List<string> kept = new List<string>();
          foreach (string m in missing)
            if (m != SensorCoverage.KindName(SensorType.Load))
              kept.Add(m);
          missing = kept;
        }
        result.Add(new PartSupport {
          Part = part.Name,
          Kind = SensorCoverage.Code(part.Type),
          Level = level,
          Basis = basis,
          Chips = chips,
          Reads = reads,
          Estimated = row?.Estimated ?? Array.Empty<string>(),
          Missing = missing,
          Access = access,
          // Only flagged when something is actually missing for want of it.
          NeedsDeepAccess = deepPart && tier != AccessTier.Deep && missing.Count > 0
        });
      }
      return result;
    }

    private static SupportLevel ChipLevel(SupportInput chip) {
      if (HardwareSupportList.VerifiedModel(HardwareType.SuperIO, chip.Name) != null)
        return SupportLevel.Verified;
      if (chip.Type == HardwareType.EmbeddedController)
        return SupportLevel.Recognised; // only boards in the code's list get one
      return HardwareSupportList.RecognisedChip(chip.Name) != null ? SupportLevel.Recognised : SupportLevel.Unlisted;
    }

    private static (SupportLevel, string) Judge(SupportInput part, List<SupportChip> chips) {
      if (HardwareSupportList.VerifiedModel(part.Type, part.Name) != null)
        return (SupportLevel.Verified, Tr("Verified on a real PC."));
      string name = HardwareSupportList.Normalize(part.Name);
      switch (part.Type) {
        case HardwareType.CPU:
          if (name.Contains("INTEL") || name.Contains("CORE") || name.Contains("XEON") || name.Contains("PENTIUM") ||
            name.Contains("CELERON") || name.Contains("ATOM"))
            return (SupportLevel.Recognised, Tr("Recognised: Intel processors."));
          if (name.Contains("AMD") || name.Contains("RYZEN") || name.Contains("ATHLON") || name.Contains("EPYC") ||
            name.Contains("THREADRIPPER") || name.Contains("PHENOM"))
            return (SupportLevel.Recognised, Tr("Recognised: AMD processors."));
          return (SupportLevel.Unlisted, Tr("Not on the list; read through the general processor path."));
        case HardwareType.GpuNvidia:
        case HardwareType.GpuAti:
        case HardwareType.GpuIntel:
          return (SupportLevel.Recognised, TrF("Recognised: {0}.", HardwareSupportList.GraphicsPath(part.Type)));
        case HardwareType.Mainboard: {
          SupportChip? best = null;
          foreach (SupportChip chip in chips)
            if (best == null || chip.Level < best.Level)
              best = chip;
          if (best == null)
            return (SupportLevel.Unlisted, Tr("No sensor chip was found (it may need PawnIO and administrator rights)."));
          if (best.Level == SupportLevel.Verified)
            return (SupportLevel.Recognised, Tr("Its sensor chip is verified; this board's labels are not."));
          return best.Level == SupportLevel.Recognised
            ? (SupportLevel.Recognised, Tr("Recognised through its sensor chip."))
            : (SupportLevel.Unlisted, Tr("Its sensor chip is not on the list."));
        }
        case HardwareType.HDD:
          return part.Identifier.StartsWith("/nvme", StringComparison.Ordinal)
            ? (SupportLevel.Recognised, Tr("Recognised: NVMe drives through the Windows NVMe interface."))
            : (SupportLevel.Recognised, Tr("Recognised: SATA drives through SMART."));
        case HardwareType.RAM:
          return (SupportLevel.Recognised, Tr("Recognised: module details from SMBIOS; SPD over SMBus with PawnIO."));
        case HardwareType.Battery:
          return (SupportLevel.Recognised, Tr("Recognised: batteries through Windows."));
        case HardwareType.Cooler:
        case HardwareType.Psu:
        case HardwareType.TBalancer:
        case HardwareType.Heatmaster:
          return (SupportLevel.Recognised, Tr("Recognised: a USB or serial device in the list."));
        default:
          return (SupportLevel.Unlisted, Tr("Not on the list."));
      }
    }

    /// <summary>What a part needs, and whether some of it needs PawnIO and administrator rights.</summary>
    private static (string Text, bool Deep) Access(HardwareType type, AccessTier tier) {
      bool on = tier == AccessTier.Deep;
      switch (type) {
        case HardwareType.CPU:
          return (on ? Tr("Load and clocks need nothing; temperatures, power and voltages use PawnIO, which is on.")
            : Tr("Load and clocks need nothing; temperatures, power and voltages need PawnIO and administrator rights."), true);
        case HardwareType.Mainboard:
        case HardwareType.SuperIO:
        case HardwareType.EmbeddedController:
          return (on ? Tr("Uses PawnIO, which is on.") : Tr("Needs PawnIO and administrator rights."), true);
        case HardwareType.RAM:
          return (on ? Tr("Use and module details need nothing; module temperatures use PawnIO, which is on.")
            : Tr("Use and module details need nothing; module temperatures need PawnIO and administrator rights."), true);
        case HardwareType.GpuNvidia:
          return (Tr("Needs no driver of ours; fan control needs administrator rights."), false);
        case HardwareType.HDD:
          return (Tr("Needs no driver or administrator rights."), false);
        default:
          return (Tr("Needs no driver of ours."), false);
      }
    }

    /// <summary>"Verified", "Recognised", "Not on the list".</summary>
    public static string LevelName(SupportLevel level) {
      switch (level) {
        case SupportLevel.Verified: return Tr("Verified");
        case SupportLevel.Recognised: return Tr("Recognised");
        default: return Tr("Not on the list");
      }
    }
  }
}
