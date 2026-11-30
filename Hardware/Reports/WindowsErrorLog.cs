/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Text;
using OpenHardwareMonitor.Hardware.Maintenance;
using OpenHardwareMonitor.Hardware.Stress;

namespace OpenHardwareMonitor.Hardware.Reports {

  public enum WindowsErrorKind {
    /// <summary>A hardware error record from Microsoft-Windows-WHEA-Logger.</summary>
    HardwareError,
    /// <summary>Kernel-Power event 41: Windows restarted without shutting down cleanly.</summary>
    UnexpectedRestart,
    /// <summary>A stop error (blue screen), event 1001 from WER-SystemErrorReporting.</summary>
    StopError
  }

  /// <summary>One relevant record from the Windows System log.</summary>
  public sealed class WindowsErrorRecord {
    public DateTime TimeUtc { get; init; }
    public WindowsErrorKind Kind { get; init; }
    public int EventId { get; init; }
    /// <summary>1 critical, 2 error, 3 warning (corrected hardware errors are warnings), 4 information.</summary>
    public int Level { get; init; }
    /// <summary>The event's message, scrubbed of personal details; may be empty.</summary>
    public string Message { get; init; } = "";

    public string KindText {
      get {
        switch (Kind) {
          case WindowsErrorKind.HardwareError:
            return Level == 3 ? "Corrected hardware error (WHEA)" : Level == 1 ? "Fatal hardware error (WHEA)" : "Hardware error (WHEA)";
          case WindowsErrorKind.UnexpectedRestart: return "Unexpected restart (Kernel-Power 41)";
          default: return "Stop error (blue screen)";
        }
      }
    }
  }

  /// <summary>
  /// Reads the Windows hardware error records, unexpected restarts and stop
  /// errors from the System log, through the same Event Log reader the
  /// stability tests use for WHEA. Needs no administrator rights.
  /// </summary>
  public static class WindowsErrorLog {

    public const string KernelPower = "Microsoft-Windows-Kernel-Power";
    public const string StopErrorProvider = "Microsoft-Windows-WER-SystemErrorReporting";
    public const int MaxRecords = 200;

    private static string Time(DateTime sinceUtc) =>
      sinceUtc.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);

    internal static string Query(string provider, int? eventId, DateTime sinceUtc) {
      string id = eventId.HasValue ? " and EventID=" + eventId.Value.ToString(CultureInfo.InvariantCulture) : "";
      return "*[System[Provider[@Name='" + provider + "']" + id + " and TimeCreated[@SystemTime>='" + Time(sinceUtc) + "']]]";
    }

    /// <summary>
    /// The records since <paramref name="sinceUtc"/>, newest first, and why
    /// the log could not be read (null when it could).
    /// </summary>
    public static (List<WindowsErrorRecord> Records, string? Problem) Read(DateTime sinceUtc, PrivacyFilter? privacy = null) {
      // Newest first: when a part logs errors by the hundred, the limit must
      // drop the oldest. Read oldest first, the newest were cut off, and
      // "none since Windows started" was said in the middle of a storm.
      return Read(sinceUtc, privacy ?? PrivacyFilter.Current,
        (q, p) => WheaWatcher.ReadLog(q, p, MaxRecords, "System", true, false));
    }

    internal static (List<WindowsErrorRecord> Records, string? Problem) Read(DateTime sinceUtc, PrivacyFilter privacy,
      Func<string, string, IEnumerable<WheaRecord>> source) {
      List<WindowsErrorRecord> list = new List<WindowsErrorRecord>();
      string? problem = null;
      void Collect(string provider, int? eventId, WindowsErrorKind kind) {
        try {
          foreach (WheaRecord r in source(Query(provider, eventId, sinceUtc), provider)) {
            if (kind == WindowsErrorKind.HardwareError && !WheaWatcher.IsError(r.Level))
              continue;
            list.Add(new WindowsErrorRecord {
              TimeUtc = r.TimeUtc,
              Kind = kind,
              EventId = r.EventId,
              Level = r.Level,
              Message = Shorten(privacy.Scrub(r.Description ?? ""))
            });
          }
        } catch (Exception ex) when (ex is Win32Exception || ex is DllNotFoundException ||
          ex is EntryPointNotFoundException || ex is UnauthorizedAccessException) {
          problem = TrF("The Windows System log could not be read: {0}", ex.Message);
        }
      }
      Collect(WheaWatcher.Provider, null, WindowsErrorKind.HardwareError);
      Collect(KernelPower, 41, WindowsErrorKind.UnexpectedRestart);
      Collect(StopErrorProvider, 1001, WindowsErrorKind.StopError);
      list.Sort((a, b) => b.TimeUtc.CompareTo(a.TimeUtc));
      return (list, problem);
    }

    private static string Shorten(string text) {
      text = text.Replace("\r\n", " ").Replace('\n', ' ').Trim();
      return text.Length > 600 ? text.Substring(0, 600) + "…" : text;
    }

    /// <summary>The records as plain text, one block per record, for the diagnostic bundle.</summary>
    public static string ToText(IReadOnlyList<WindowsErrorRecord> records, DateTime sinceUtc, string? problem) {
      StringBuilder sb = new StringBuilder();
      sb.Append("Windows hardware errors, unexpected restarts and stop errors since ")
        .Append(sinceUtc.ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture)).Append("\r\n");
      sb.Append("From the System log: WHEA-Logger (all), Kernel-Power 41, WER-SystemErrorReporting 1001.\r\n\r\n");
      if (problem != null)
        sb.Append(problem).Append("\r\n\r\n");
      if (records.Count == 0)
        sb.Append("None found.\r\n");
      foreach (WindowsErrorRecord r in records) {
        sb.Append(r.TimeUtc.ToString("yyyy-MM-dd HH:mm:ss 'UTC'", CultureInfo.InvariantCulture)).Append("  ")
          .Append(r.KindText).Append(" (event ").Append(r.EventId.ToString(CultureInfo.InvariantCulture)).Append(")\r\n");
        if (r.Message.Length > 0)
          sb.Append("  ").Append(r.Message).Append("\r\n");
        sb.Append("\r\n");
      }
      return sb.ToString();
    }
  }
}
