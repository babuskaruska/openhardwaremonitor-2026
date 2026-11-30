/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace OpenHardwareMonitor.Hardware.FanSafety {

  /// <summary>How a fan under software control is handed back.</summary>
  public enum FanRestoreKind {
    /// <summary>Not known to the watchdog; it is left as it is (a cooler's own minimum duty still applies).</summary>
    Unknown,
    /// <summary>A motherboard Super I/O channel: its saved registers are written back, or full speed when they are not known.</summary>
    SuperIO,
    /// <summary>An NVIDIA graphics card: the driver's automatic mode.</summary>
    Nvidia,
    /// <summary>An AMD graphics card: the driver's automatic mode.</summary>
    Amd
  }

  /// <summary>
  /// One fan under software control and what is needed to hand it back to
  /// the hardware from another process: the control sensor's identifier, the
  /// kind of hardware and, for a Super I/O channel, the chip and the register
  /// state it had before software control took it.
  /// </summary>
  public sealed class FanRestoreRecord : IEquatable<FanRestoreRecord> {

    /// <summary>Longest state accepted; a Super I/O channel needs four bytes.</summary>
    public const int MaxStateBytes = 16;

    public FanRestoreRecord(string sensorIdentifier, FanRestoreKind kind, string chip, byte[]? state) {
      SensorIdentifier = sensorIdentifier ?? throw new ArgumentNullException(nameof(sensorIdentifier));
      Kind = kind;
      Chip = chip ?? "";
      State = state ?? Array.Empty<byte>();
    }

    /// <summary>The control sensor, for example /lpc/nct6798d/control/1.</summary>
    public string SensorIdentifier { get; }

    public FanRestoreKind Kind { get; }

    /// <summary>The Super I/O chip (Chip enum name); empty for other kinds.</summary>
    public string Chip { get; }

    /// <summary>The saved register state; empty when not known.</summary>
    public byte[] State { get; }

    /// <summary>Whether opening the motherboard group is needed to restore it.</summary>
    public bool NeedsMainboard {
      get { return Kind == FanRestoreKind.SuperIO; }
    }

    /// <summary>Whether opening the graphics card group is needed to restore it.</summary>
    public bool NeedsGpu {
      get { return Kind == FanRestoreKind.Nvidia || Kind == FanRestoreKind.Amd; }
    }

    /// <summary>One line: identifier|kind|chip|state in hex.</summary>
    public string Serialize() {
      StringBuilder text = new StringBuilder(SensorIdentifier.Length + 32);
      text.Append(SensorIdentifier).Append('|').Append(Kind.ToString()).Append('|')
        .Append(Chip).Append('|');
      foreach (byte b in State)
        text.Append(b.ToString("x2", CultureInfo.InvariantCulture));
      return text.ToString();
    }

    /// <summary>
    /// Reads a line written by <see cref="Serialize"/>. The handover file is
    /// writable by the user, so anything unusual is refused rather than
    /// guessed at.
    /// </summary>
    public static bool TryParse(string? line, out FanRestoreRecord? record) {
      record = null;
      if (string.IsNullOrEmpty(line) || line.Length > 400)
        return false;
      string[] parts = line.Trim().Split('|');
      if (parts.Length != 4)
        return false;
      if (!IsIdentifier(parts[0]))
        return false;
      if (!Enum.TryParse(parts[1], false, out FanRestoreKind kind) ||
        !Enum.IsDefined(typeof(FanRestoreKind), kind) ||
        kind.ToString() != parts[1])
        return false;
      string chip = parts[2];
      if (chip.Length > 32)
        return false;
      foreach (char c in chip)
        if (!char.IsAsciiLetterOrDigit(c))
          return false;
      string hex = parts[3];
      if (hex.Length % 2 != 0 || hex.Length > MaxStateBytes * 2)
        return false;
      byte[] state = new byte[hex.Length / 2];
      for (int i = 0; i < state.Length; i++) {
        if (!byte.TryParse(hex.AsSpan(i * 2, 2), NumberStyles.AllowHexSpecifier,
          CultureInfo.InvariantCulture, out state[i]))
          return false;
      }
      record = new FanRestoreRecord(parts[0], kind, chip, state);
      return true;
    }

    private static bool IsIdentifier(string text) {
      if (text.Length < 2 || text.Length > 200 || text[0] != '/')
        return false;
      foreach (char c in text)
        if (!(char.IsAsciiLetterOrDigit(c) || c == '/' || c == '-' || c == '_' || c == '.'))
          return false;
      return true;
    }

    public bool Equals(FanRestoreRecord? other) {
      return other != null && SensorIdentifier == other.SensorIdentifier && Kind == other.Kind &&
        Chip == other.Chip && State.AsSpan().SequenceEqual(other.State);
    }

    public override bool Equals(object? obj) {
      return Equals(obj as FanRestoreRecord);
    }

    public override int GetHashCode() {
      return HashCode.Combine(SensorIdentifier, Kind, Chip, State.Length);
    }

    public override string ToString() {
      return Serialize();
    }
  }

  /// <summary>The list of fans under software control, one record per line.</summary>
  public static class FanRestoreList {

    /// <summary>More are never handed over; no PC has that many fan outputs.</summary>
    public const int MaxRecords = 64;

    public static string Serialize(IEnumerable<FanRestoreRecord> records) {
      StringBuilder text = new StringBuilder();
      foreach (FanRestoreRecord record in records)
        text.Append(record.Serialize()).Append('\n');
      return text.ToString();
    }

    /// <summary>Reads what <see cref="Serialize"/> wrote; lines that do not parse are skipped.</summary>
    public static List<FanRestoreRecord> Parse(string? text) {
      List<FanRestoreRecord> records = new List<FanRestoreRecord>();
      if (string.IsNullOrEmpty(text))
        return records;
      foreach (string line in text.Split('\n')) {
        if (records.Count >= MaxRecords)
          break;
        if (FanRestoreRecord.TryParse(line.TrimEnd('\r'), out FanRestoreRecord? record) && record != null &&
          !records.Exists(r => r.SensorIdentifier == record.SensorIdentifier))
          records.Add(record);
      }
      return records;
    }

    public static bool SequenceEqual(IReadOnlyList<FanRestoreRecord> a, IReadOnlyList<FanRestoreRecord> b) {
      if (a.Count != b.Count)
        return false;
      for (int i = 0; i < a.Count; i++)
        if (!a[i].Equals(b[i]))
          return false;
      return true;
    }
  }
}
