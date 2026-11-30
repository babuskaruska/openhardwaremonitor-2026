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
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace OpenHardwareMonitor.Hardware.Stress {

  /// <summary>A Windows hardware error record (WHEA) found during a run.</summary>
  internal sealed class WheaRecord {
    public long RecordId;
    public int EventId;
    public int Level;
    public DateTime TimeUtc;
    /// <summary>The event's message, when Windows could format it.</summary>
    public string? Description;
    /// <summary>The processor's APIC id from the event data, when the record names one.</summary>
    public uint? ApicId;
    /// <summary>The event's XML, when the reader was asked to keep it.</summary>
    public string? Xml;
  }

  /// <summary>What a hardware error record means for a stability test.</summary>
  internal enum WheaClass {
    /// <summary>A processor, cache, memory or machine-check error, or any uncorrected error: the run fails.</summary>
    Failing,
    /// <summary>A corrected error reported by a device (PCI Express and the like): a note, not a failure.</summary>
    DeviceCorrected
  }

  /// <summary>
  /// Watches the System event log for records from
  /// Microsoft-Windows-WHEA-Logger written since the run started. Windows
  /// writes one when the hardware reports an error it corrected itself (a
  /// processor cache or core error, a PCI Express link error); corrected
  /// errors under load are a classic sign of an unstable undervolt or
  /// overclock. Reading the System log needs no administrator rights; it
  /// goes through the Windows Event Log API (wevtapi.dll) directly.
  /// </summary>
  internal sealed class WheaWatcher {

    public const string Provider = "Microsoft-Windows-WHEA-Logger";

    /// <summary>Records one read of the log returns at most (see <see cref="ReadLog"/>); a full page is followed by the next.</summary>
    internal const int PageSize = 200;

    private readonly DateTime sinceUtc;
    private DateTime cursorUtc;
    private readonly HashSet<long> seen = new HashSet<long>();
    private readonly Func<string, IEnumerable<WheaRecord>> source;

    public WheaWatcher(DateTime sinceUtc, Func<string, IEnumerable<WheaRecord>>? source = null) {
      this.sinceUtc = sinceUtc;
      cursorUtc = sinceUtc;
      this.source = source ?? (query => ReadLog(query));
    }

    /// <summary>Why the log could not be read, once it failed; null while it works.</summary>
    public string? Problem { get; private set; }

    /// <summary>The XPath query for WHEA records at or after <paramref name="sinceUtc"/>.</summary>
    public static string BuildQuery(DateTime sinceUtc) {
      return "*[System[Provider[@Name='" + Provider + "'] and TimeCreated[@SystemTime>='" + XmlTimeOf(sinceUtc) + "']]]";
    }

    /// <summary>The query for WHEA records from <paramref name="fromUtc"/> up to (not including) <paramref name="untilUtc"/>.</summary>
    public static string BuildQuery(DateTime fromUtc, DateTime untilUtc) {
      return "*[System[Provider[@Name='" + Provider + "'] and TimeCreated[@SystemTime>='" + XmlTimeOf(fromUtc) +
        "' and @SystemTime<'" + XmlTimeOf(untilUtc) + "']]]";
    }

    private static string XmlTimeOf(DateTime utc) {
      return utc.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);
    }

    /// <summary>Records new since the last call that count as errors (critical, error or warning).</summary>
    public List<WheaRecord> Poll() {
      var list = new List<WheaRecord>();
      try {
        // One read returns at most a page; a storm of records is read page
        // by page from the newest time seen, so none is missed.
        for (int page = 0; page < 1000; page++) {
          int count = 0, fresh = 0;
          foreach (WheaRecord r in source(BuildQuery(cursorUtc))) {
            count++;
            if (r.TimeUtc < sinceUtc || !seen.Add(r.RecordId))
              continue;
            fresh++;
            if (r.TimeUtc > cursorUtc)
              cursorUtc = r.TimeUtc;
            if (IsError(r.Level))
              list.Add(r);
          }
          if (count < PageSize || fresh == 0)
            break;
        }
        Problem = null;
      } catch (Exception ex) when (ex is Win32Exception || ex is DllNotFoundException ||
        ex is EntryPointNotFoundException || ex is UnauthorizedAccessException) {
        Problem = TrF("Windows hardware error records could not be read: {0}", ex.Message);
      }
      return list;
    }

    /// <summary>
    /// Error records from <paramref name="fromUtc"/> up to <paramref name="untilUtc"/>
    /// (for comparing a run with the same time before it); empty when the log cannot be read.
    /// </summary>
    public List<WheaRecord> ReadBetween(DateTime fromUtc, DateTime untilUtc) {
      var list = new List<WheaRecord>();
      try {
        foreach (WheaRecord r in source(BuildQuery(fromUtc, untilUtc)))
          if (r.TimeUtc >= fromUtc && r.TimeUtc < untilUtc && IsError(r.Level))
            list.Add(r);
      } catch (Exception ex) when (ex is Win32Exception || ex is DllNotFoundException ||
        ex is EntryPointNotFoundException || ex is UnauthorizedAccessException) {
      }
      return list;
    }

    private static readonly Regex TextVendorDevice = new Regex(@"Vendor ID:Device ID:\s*(0x[0-9A-Fa-f]+:0x[0-9A-Fa-f]+)",
      RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>
    /// Sorts a record: uncorrected errors (critical or error level), and
    /// corrected processor, cache, memory or machine-check errors, fail a
    /// run; corrected errors a device reports (event 17, PCI Express) do not,
    /// since they say nothing about the processor or memory under test.
    /// The component names the device, for example "PCI Express Root Port (0x8086:0x7ABA)".
    /// </summary>
    public static (WheaClass Class, string Component) Classify(WheaRecord record) {
      string? component = null;
      string? device = null;
      if (!string.IsNullOrEmpty(record.Description)) {
        Match m = TextComponent.Match(record.Description);
        if (m.Success)
          component = m.Groups[1].Value.Trim().TrimEnd('.');
        m = TextVendorDevice.Match(record.Description);
        if (m.Success)
          device = m.Groups[1].Value;
      }
      string name = component ?? (record.EventId == 17 ? Tr("PCI Express device")
        : record.EventId == 47 ? Tr("Memory") : record.EventId == 19 || record.EventId == 18 ? Tr("Processor") : Tr("Hardware"));
      if (device != null)
        name += " (" + device + ")";
      if (record.Level != 3)
        return (WheaClass.Failing, name);
      string c = component ?? "";
      bool coreOrMemory = c.IndexOf("Processor", StringComparison.OrdinalIgnoreCase) >= 0 ||
        c.IndexOf("Cache", StringComparison.OrdinalIgnoreCase) >= 0 ||
        c.IndexOf("Memory", StringComparison.OrdinalIgnoreCase) >= 0 ||
        c.IndexOf("Machine Check", StringComparison.OrdinalIgnoreCase) >= 0;
      bool deviceReport = !coreOrMemory && (record.EventId == 17 ||
        c.IndexOf("PCI", StringComparison.OrdinalIgnoreCase) >= 0);
      return (deviceReport ? WheaClass.DeviceCorrected : WheaClass.Failing, name);
    }

    /// <summary>A device's corrected errors during a run is "clearly more" than the same time before it.</summary>
    public static bool ClearlyMore(int during, int before) => during >= 5 && during >= 3 * Math.Max(1, before);

    /// <summary>
    /// The note for a device's corrected errors: "PCI Express Root Port
    /// (0x8086:0x7ABA) reported 12 corrected errors during the test …".
    /// </summary>
    public static string DeviceNote(string component, int during, int before) {
      CultureInfo c = CultureInfo.InvariantCulture;
      string text = string.Format(c, TrNFormat(during,
        "{1} reported {0} corrected error during the test (Windows hardware error log). This is a device report, not a " +
        "processor or memory error, so it does not fail the test.",
        "{1} reported {0} corrected errors during the test (Windows hardware error log). This is a device report, not a " +
        "processor or memory error, so it does not fail the test."), during.ToString("#,0", c), component);
      if (ClearlyMore(during, before))
        text += " " + TrF("That is clearly more than in the same time before the test ({0}): check that device and its " +
          "connection.", before.ToString("#,0", c));
      return text;
    }

    /// <summary>Critical (1), error (2) and warning (3) count; corrected errors are logged as warnings. Information (4) does not.</summary>
    public static bool IsError(int level) => level >= 1 && level <= 3;

    // ---- parsing ----------------------------------------------------------------

    private static readonly Regex XmlEventId = new Regex(@"<EventID[^>]*>(\d+)</EventID>", RegexOptions.CultureInvariant);
    private static readonly Regex XmlLevel = new Regex(@"<Level>(\d+)</Level>", RegexOptions.CultureInvariant);
    private static readonly Regex XmlRecordId = new Regex(@"<EventRecordID>(\d+)</EventRecordID>", RegexOptions.CultureInvariant);
    private static readonly Regex XmlTime = new Regex(@"<TimeCreated\s+SystemTime=['""]([^'""]+)['""]", RegexOptions.CultureInvariant);
    private static readonly Regex XmlApicId = new Regex(@"<Data\s+Name=['""]ApicId['""]>\s*(\d+)\s*</Data>", RegexOptions.CultureInvariant);

    /// <summary>Reads one event's XML (as EvtRender writes it); null when it is not an event.</summary>
    public static WheaRecord? ParseXml(string xml, string? description) {
      Match id = XmlEventId.Match(xml);
      if (!id.Success)
        return null;
      CultureInfo c = CultureInfo.InvariantCulture;
      var r = new WheaRecord { EventId = int.Parse(id.Groups[1].Value, c), Description = description };
      Match m = XmlLevel.Match(xml);
      if (m.Success)
        r.Level = int.Parse(m.Groups[1].Value, c);
      m = XmlRecordId.Match(xml);
      if (m.Success)
        r.RecordId = long.Parse(m.Groups[1].Value, c);
      m = XmlTime.Match(xml);
      r.TimeUtc = m.Success && DateTime.TryParse(m.Groups[1].Value, c,
        DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out DateTime t) ? t : DateTime.UtcNow;
      m = XmlApicId.Match(xml);
      if (m.Success && uint.TryParse(m.Groups[1].Value, NumberStyles.Integer, c, out uint apic))
        r.ApicId = apic;
      return r;
    }

    private static readonly Regex TextApicId = new Regex(@"APIC ID:\s*(\d+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex TextComponent = new Regex(@"component:\s*([^\r\n]+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex TextErrorType = new Regex(@"Error Type:\s*([^\r\n]+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>
    /// A sentence for the record and the logical processor it names (from
    /// the event data's APIC id, or "Processor APIC ID: n" in the message),
    /// or -1. "Windows logged a corrected hardware error (event 19):
    /// Processor Core, Internal Timer Error, on P-Core #3 (logical processor 4)."
    /// </summary>
    public static (string Message, int Logical) Describe(WheaRecord record, CpuTopology? topology) {
      CultureInfo c = CultureInfo.InvariantCulture;
      string id = record.EventId.ToString(c);
      string message = record.Level == 3 ? TrF("Windows logged a corrected hardware error (event {0})", id)
        : record.Level == 1 ? TrF("Windows logged a fatal hardware error (event {0})", id)
        : TrF("Windows logged a hardware error (event {0})", id);
      int logical = -1;
      var parts = new List<string>();
      uint? apic = record.ApicId;
      string? text = record.Description;
      if (!string.IsNullOrEmpty(text)) {
        Match m = TextComponent.Match(text);
        if (m.Success)
          parts.Add(m.Groups[1].Value.Trim().TrimEnd('.'));
        m = TextErrorType.Match(text);
        if (m.Success)
          parts.Add(m.Groups[1].Value.Trim().TrimEnd('.'));
        m = TextApicId.Match(text);
        if (!apic.HasValue && m.Success && uint.TryParse(m.Groups[1].Value, NumberStyles.Integer, c, out uint parsed))
          apic = parsed;
      }
      if (apic.HasValue) {
        logical = topology?.FindByApicId(apic.Value) ?? -1;
        parts.Add(logical >= 0 ? TrF("on {0}", topology!.Describe(logical)) : TrF("processor APIC ID {0}", apic.Value.ToString(c)));
      }
      if (parts.Count > 0)
        message += ": " + string.Join(", ", parts);
      return (message + ".", logical);
    }

    // ---- reading ----------------------------------------------------------------

    /// <summary>
    /// Reads System log records matching an XPath query, with messages
    /// formatted by <paramref name="provider"/>; the hardware reports use it
    /// for unexpected restarts and stop errors too.
    /// </summary>
    internal static List<WheaRecord> ReadLog(string query, string provider = Provider, int max = 200) {
      return ReadLog(query, provider, max, "System", false, false);
    }

    /// <summary>
    /// Reads records of <paramref name="channel"/> ("System", "Application"),
    /// newest first when asked (so the cap keeps the latest), keeping each
    /// event's XML when asked (the crash analysis reads its event data).
    /// </summary>
    internal static List<WheaRecord> ReadLog(string query, string provider, int max, string channel, bool newestFirst,
      bool keepXml) {
      var list = new List<WheaRecord>();
      IntPtr results = NativeMethods.EvtQuery(IntPtr.Zero, channel, query, NativeMethods.EvtQueryChannelPath |
        (newestFirst ? NativeMethods.EvtQueryReverseDirection : NativeMethods.EvtQueryForwardDirection));
      if (results == IntPtr.Zero)
        throw new Win32Exception(Marshal.GetLastWin32Error());
      IntPtr publisher = IntPtr.Zero;
      try {
        publisher = NativeMethods.EvtOpenPublisherMetadata(IntPtr.Zero, provider, null, 0, 0);
        IntPtr[] events = new IntPtr[16];
        while (list.Count < max) {
          if (!NativeMethods.EvtNext(results, events.Length, events, 0, 0, out int returned)) {
            int error = Marshal.GetLastWin32Error();
            if (error == NativeMethods.ErrorNoMoreItems)
              break;
            throw new Win32Exception(error);
          }
          for (int i = 0; i < returned; i++) {
            try {
              string? xml = Render(events[i]);
              if (xml == null)
                continue;
              WheaRecord? r = ParseXml(xml, publisher != IntPtr.Zero ? Format(publisher, events[i]) : null);
              if (r != null) {
                if (keepXml)
                  r.Xml = xml;
                list.Add(r);
              }
            } finally {
              NativeMethods.EvtClose(events[i]);
            }
          }
        }
      } finally {
        if (publisher != IntPtr.Zero)
          NativeMethods.EvtClose(publisher);
        NativeMethods.EvtClose(results);
      }
      return list;
    }

    private static string? Render(IntPtr evt) {
      NativeMethods.EvtRender(IntPtr.Zero, evt, NativeMethods.EvtRenderEventXml, 0, null, out int used, out _);
      if (used <= 0)
        return null;
      byte[] buffer = new byte[used];
      if (!NativeMethods.EvtRender(IntPtr.Zero, evt, NativeMethods.EvtRenderEventXml, buffer.Length, buffer, out used, out _))
        return null;
      return Encoding.Unicode.GetString(buffer, 0, used).TrimEnd('\0');
    }

    private static string? Format(IntPtr publisher, IntPtr evt) {
      NativeMethods.EvtFormatMessage(publisher, evt, 0, 0, IntPtr.Zero, NativeMethods.EvtFormatMessageEvent, 0, null, out int used);
      if (used <= 0 || used > 1 << 16)
        return null;
      char[] buffer = new char[used];
      if (!NativeMethods.EvtFormatMessage(publisher, evt, 0, 0, IntPtr.Zero, NativeMethods.EvtFormatMessageEvent,
        buffer.Length, buffer, out used))
        return null;
      return new string(buffer, 0, Math.Max(0, used - 1));
    }

    private static class NativeMethods {
      public const int EvtQueryChannelPath = 0x1;
      public const int EvtQueryForwardDirection = 0x100;
      public const int EvtQueryReverseDirection = 0x200;
      public const int EvtRenderEventXml = 1;
      public const int EvtFormatMessageEvent = 1;
      public const int ErrorNoMoreItems = 259;

      [DllImport("wevtapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
      public static extern IntPtr EvtQuery(IntPtr session, string path, string query, int flags);

      [DllImport("wevtapi.dll", SetLastError = true)]
      [return: MarshalAs(UnmanagedType.Bool)]
      public static extern bool EvtNext(IntPtr resultSet, int eventArraySize, [Out] IntPtr[] eventArray,
        int timeout, int flags, out int returned);

      [DllImport("wevtapi.dll", SetLastError = true)]
      [return: MarshalAs(UnmanagedType.Bool)]
      public static extern bool EvtRender(IntPtr context, IntPtr fragment, int flags, int bufferSize,
        [Out] byte[]? buffer, out int bufferUsed, out int propertyCount);

      [DllImport("wevtapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
      public static extern IntPtr EvtOpenPublisherMetadata(IntPtr session, string publisherId, string? logFilePath,
        int locale, int flags);

      [DllImport("wevtapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
      [return: MarshalAs(UnmanagedType.Bool)]
      public static extern bool EvtFormatMessage(IntPtr publisherMetadata, IntPtr evt, uint messageId, int valueCount,
        IntPtr values, int flags, int bufferSize, [Out] char[]? buffer, out int bufferUsed);

      [DllImport("wevtapi.dll")]
      [return: MarshalAs(UnmanagedType.Bool)]
      public static extern bool EvtClose(IntPtr handle);
    }
  }
}
