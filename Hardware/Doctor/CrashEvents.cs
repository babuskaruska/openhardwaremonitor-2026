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
using System.IO;
using System.Net;
using System.Text.RegularExpressions;
using OpenHardwareMonitor.Hardware.Maintenance;
using OpenHardwareMonitor.Hardware.Stress;

namespace OpenHardwareMonitor.Hardware.Doctor {

  public enum CrashEventKind {
    /// <summary>Kernel-Power 41: Windows started again without having shut down cleanly.</summary>
    UnexpectedRestart,
    /// <summary>A stop error (blue screen), BugCheck / WER-SystemErrorReporting 1001.</summary>
    StopError,
    /// <summary>A WHEA-Logger record: the hardware reported an error.</summary>
    HardwareError,
    /// <summary>Display 4101: the graphics driver stopped responding and was reset (TDR).</summary>
    DisplayDriverReset,
    /// <summary>A disk or storage controller error (bad block, controller error, paging error, retried I/O).</summary>
    DiskError,
    /// <summary>NTFS found corruption or asked for a repair.</summary>
    FileSystemError,
    /// <summary>OHM Bench itself crashed (Application Error, .NET Runtime, or its own crash report).</summary>
    AppCrash
  }

  /// <summary>One event from the Windows logs (or an OHM Bench crash report) that the crash analysis looks at.</summary>
  public sealed class CrashEvent {
    public DateTime TimeUtc { get; init; }
    public CrashEventKind Kind { get; init; }
    public string Provider { get; init; } = "";
    public int EventId { get; init; }
    /// <summary>1 critical, 2 error, 3 warning, 4 information.</summary>
    public int Level { get; init; }
    /// <summary>The stop code of a blue screen, from BugCheck 1001 or Kernel-Power 41; null when there was none.</summary>
    public long? StopCode { get; init; }
    /// <summary>Kernel-Power 41 noted the power button was pressed or held: someone switched the PC off.</summary>
    public bool PowerButton { get; init; }
    /// <summary>A WHEA record of an error the hardware corrected itself.</summary>
    public bool Corrected { get; init; }
    /// <summary>The driver ("nvlddmkm"), disk ("Harddisk1"), volume ("C:") or component the event names.</summary>
    public string? Device { get; init; }
    /// <summary>The event's message, scrubbed of personal details; may be empty.</summary>
    public string Message { get; init; } = "";

    /// <summary>True for the events that end a Windows session: an unexpected restart or a stop error.</summary>
    public bool IsRestart => Kind == CrashEventKind.UnexpectedRestart || Kind == CrashEventKind.StopError;

    public string KindText {
      get {
        switch (Kind) {
          case CrashEventKind.UnexpectedRestart: return Tr("Unexpected restart");
          case CrashEventKind.StopError: return Tr("Stop error (blue screen)");
          case CrashEventKind.HardwareError: return Corrected ? Tr("Corrected hardware error") : Tr("Hardware error");
          case CrashEventKind.DisplayDriverReset: return Tr("Display driver reset");
          case CrashEventKind.DiskError: return Tr("Disk error");
          case CrashEventKind.FileSystemError: return Tr("File system error");
          default: return Tr("OHM Bench crash");
        }
      }
    }

    /// <summary>"Kernel-Power 41", "Display 4101".</summary>
    public string SourceText {
      get {
        string p = Provider.StartsWith("Microsoft-Windows-", StringComparison.Ordinal) ? Provider.Substring(18) : Provider;
        return EventId > 0 ? p + " " + EventId.ToString(CultureInfo.InvariantCulture) : p;
      }
    }
  }

  /// <summary>Turns a log record (with its XML) into a <see cref="CrashEvent"/>.</summary>
  public static class CrashEventParser {

    private static readonly Regex NamedData = new Regex(@"<Data\s+Name=['""]([^'""]+)['""]\s*>([^<]*)</Data>",
      RegexOptions.CultureInvariant);
    private static readonly Regex NamedEmpty = new Regex(@"<Data\s+Name=['""]([^'""]+)['""]\s*/>", RegexOptions.CultureInvariant);
    private static readonly Regex PlainData = new Regex(@"<Data>([^<]*)</Data>", RegexOptions.CultureInvariant);
    private static readonly Regex ProviderName = new Regex(@"<Provider\s+Name=['""]([^'""]+)['""]", RegexOptions.CultureInvariant);
    private static readonly Regex Hex = new Regex(@"0x([0-9A-Fa-f]{1,16})", RegexOptions.CultureInvariant);
    private static readonly Regex BugcheckText = new Regex(@"bug\s*check\s+was:?\s*0x([0-9A-Fa-f]{1,16})",
      RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
    private static readonly Regex Harddisk = new Regex(@"(Harddisk\d+)", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
    private static readonly Regex DiskNumber = new Regex(@"\bDisk\s+(\d+)\b", RegexOptions.CultureInvariant);
    private static readonly Regex Volume = new Regex(@"\b([A-Za-z]:)", RegexOptions.CultureInvariant);
    private static readonly Regex DisplayDriver = new Regex(@"Display driver\s+(\S+)\s+stopped", RegexOptions.CultureInvariant |
      RegexOptions.IgnoreCase);
    private static readonly Regex Component = new Regex(@"component:\s*([^\r\n]+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>The named event data ("BugcheckCode" → "159").</summary>
    public static Dictionary<string, string> Named(string? xml) {
      Dictionary<string, string> data = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
      if (string.IsNullOrEmpty(xml))
        return data;
      foreach (Match m in NamedData.Matches(xml))
        data[m.Groups[1].Value] = WebUtility.HtmlDecode(m.Groups[2].Value).Trim();
      foreach (Match m in NamedEmpty.Matches(xml))
        if (!data.ContainsKey(m.Groups[1].Value))
          data[m.Groups[1].Value] = "";
      return data;
    }

    /// <summary>The unnamed event data, in order.</summary>
    public static List<string> Plain(string? xml) {
      List<string> data = new List<string>();
      if (string.IsNullOrEmpty(xml))
        return data;
      foreach (Match m in PlainData.Matches(xml))
        data.Add(WebUtility.HtmlDecode(m.Groups[1].Value).Trim());
      return data;
    }

    /// <summary>The provider named in the XML, or null.</summary>
    public static string? Provider(string? xml) {
      if (string.IsNullOrEmpty(xml))
        return null;
      Match m = ProviderName.Match(xml);
      return m.Success ? m.Groups[1].Value : null;
    }

    /// <summary>The first hexadecimal number in a text ("0x0000009f (0x3, …)" → 0x9F), or null.</summary>
    public static long? ParseStopCode(string? text) {
      if (string.IsNullOrWhiteSpace(text))
        return null;
      Match m = Hex.Match(text);
      if (!m.Success)
        return null;
      return ulong.TryParse(m.Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ulong v) && v > 0
        ? (long)(v & 0xFFFFFFFF) : null;
    }

    /// <summary>Reads one record; <paramref name="scrub"/> removes personal details from the message.</summary>
    internal static CrashEvent Parse(WheaRecord record, CrashEventKind kind, string provider, Func<string, string>? scrub = null) {
      scrub ??= s => s;
      string? xml = record.Xml;
      string description = record.Description ?? "";
      Dictionary<string, string> named = Named(xml);
      List<string> plain = Plain(xml);
      long? stop = null;
      bool button = false;
      string? device = null;
      switch (kind) {
        case CrashEventKind.UnexpectedRestart: {
          if (named.TryGetValue("BugcheckCode", out string? code) &&
            ulong.TryParse(code, NumberStyles.Integer, CultureInfo.InvariantCulture, out ulong value) && value > 0)
            stop = (long)(value & 0xFFFFFFFF);
          button = NonZero(named, "PowerButtonTimestamp") || IsTrue(named, "LongPowerButtonPressDetected");
          break;
        }
        case CrashEventKind.StopError: {
          string? param = named.TryGetValue("param1", out string? p1) ? p1 : plain.Count > 0 ? plain[0] : null;
          stop = ParseStopCode(param);
          if (!stop.HasValue) {
            Match m = BugcheckText.Match(description);
            if (m.Success && long.TryParse(m.Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out long v))
              stop = v;
          }
          break;
        }
        case CrashEventKind.HardwareError: {
          Match m = Component.Match(description);
          device = m.Success ? m.Groups[1].Value.Trim().TrimEnd('.') : null;
          break;
        }
        case CrashEventKind.DisplayDriverReset: {
          Match m = DisplayDriver.Match(description);
          device = m.Success ? m.Groups[1].Value : plain.Count > 0 && plain[0].Length > 0 ? plain[0] : null;
          break;
        }
        case CrashEventKind.DiskError: {
          string text = string.Join(" ", plain) + " " + description;
          Match m = Harddisk.Match(text);
          if (m.Success) {
            device = char.ToUpperInvariant(m.Groups[1].Value[0]) + m.Groups[1].Value.Substring(1).ToLowerInvariant();
          } else {
            m = DiskNumber.Match(text);
            device = m.Success ? "Harddisk" + m.Groups[1].Value : null;
          }
          break;
        }
        case CrashEventKind.FileSystemError: {
          string text = (named.TryGetValue("DriveName", out string? drive) ? drive + " " : "") + string.Join(" ", plain) + " " +
            description;
          Match m = Volume.Match(text);
          device = m.Success ? m.Groups[1].Value.ToUpperInvariant() : null;
          break;
        }
        case CrashEventKind.AppCrash: {
          if (named.TryGetValue("ExceptionCode", out string? ex))
            device = ex;
          else if (plain.Count > 6)
            device = plain[6];
          break;
        }
      }
      return new CrashEvent {
        TimeUtc = record.TimeUtc,
        Kind = kind,
        Provider = Provider(xml) ?? provider,
        EventId = record.EventId,
        Level = record.Level,
        StopCode = stop,
        PowerButton = button,
        Corrected = kind == CrashEventKind.HardwareError && record.Level == 3,
        Device = device != null ? scrub(device) : null,
        Message = Shorten(scrub(description))
      };
    }

    private static bool NonZero(Dictionary<string, string> data, string name) {
      return data.TryGetValue(name, out string? v) && v.Length > 0 && v != "0" &&
        !(ulong.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out ulong n) && n == 0);
    }

    private static bool IsTrue(Dictionary<string, string> data, string name) {
      return data.TryGetValue(name, out string? v) && (v == "1" || v.Equals("true", StringComparison.OrdinalIgnoreCase));
    }

    internal static string Shorten(string text) {
      text = text.Replace("\r\n", " ").Replace('\n', ' ').Trim();
      return text.Length > 600 ? text.Substring(0, 600) + "…" : text;
    }
  }

  /// <summary>What a stop code means, in a word and a sentence.</summary>
  public sealed class StopCodeInfo {
    public long Code { get; init; }
    public string Name { get; init; } = "";
    /// <summary>Hardware, Memory, Storage, Graphics, Power, Driver or System.</summary>
    public string Category { get; init; } = "";

    private readonly string hint = "";
    /// <summary>What usually lies behind the code, in the current language.</summary>
    public string Hint { get => HintSource?.Invoke() ?? hint; init => hint = value; }
    /// <summary>The hint made with Tr when it is read, so it follows the language in use.</summary>
    internal Func<string>? HintSource { get; init; }

    /// <summary>"0x0000009F DRIVER_POWER_STATE_FAILURE".</summary>
    public string Title => StopCodes.Hex(Code) + (Name.Length > 0 ? " " + Name : "");
  }

  /// <summary>The names of common stop codes (Microsoft's bug check code reference) and what usually lies behind them.</summary>
  public static class StopCodes {

    private static readonly Dictionary<long, StopCodeInfo> Table = Build();

    private static Dictionary<long, StopCodeInfo> Build() {
      Dictionary<long, StopCodeInfo> t = new Dictionary<long, StopCodeInfo>();
      // The hints are made with Tr when read (the table itself is built once).
      void Add(long code, string name, string category, Func<string> hint) =>
        t[code] = new StopCodeInfo { Code = code, Name = name, Category = category, HintSource = hint };
      static string Driver() => Tr("Usually a driver bug; a recently installed or updated driver is the first suspect.");
      static string Memory() => Tr("Often unstable or faulty memory, or memory settings (XMP/EXPO) too fast for this system; drivers can cause it too.");
      Add(0x0A, "IRQL_NOT_LESS_OR_EQUAL", "Driver", () => Driver() + " " + Tr("Unstable memory can also cause it."));
      Add(0x19, "BAD_POOL_HEADER", "Memory", Memory);
      Add(0x1A, "MEMORY_MANAGEMENT", "Memory", Memory);
      Add(0x1E, "KMODE_EXCEPTION_NOT_HANDLED", "Driver", Driver);
      Add(0x24, "NTFS_FILE_SYSTEM", "Storage", () => Tr("A problem in the file system or the drive under it; check the drive's health."));
      Add(0x3B, "SYSTEM_SERVICE_EXCEPTION", "Driver", () => Driver() + " " + Tr("Graphics drivers are common culprits."));
      Add(0x4E, "PFN_LIST_CORRUPT", "Memory", Memory);
      Add(0x50, "PAGE_FAULT_IN_NONPAGED_AREA", "Memory", Memory);
      Add(0x77, "KERNEL_STACK_INPAGE_ERROR", "Storage", () => Tr("Windows could not read memory back from the page file: a failing drive, cable or controller, or memory."));
      Add(0x7A, "KERNEL_DATA_INPAGE_ERROR", "Storage", () => Tr("Windows could not read memory back from the page file: a failing drive, cable or controller, or memory."));
      Add(0x7B, "INACCESSIBLE_BOOT_DEVICE", "Storage", () => Tr("Windows could not reach the system drive: a storage driver, BIOS storage mode change or a drive problem."));
      Add(0x7E, "SYSTEM_THREAD_EXCEPTION_NOT_HANDLED", "Driver", Driver);
      Add(0x7F, "UNEXPECTED_KERNEL_MODE_TRAP", "Hardware", () => Tr("Often hardware: unstable overclock, memory or overheating; drivers can cause it too."));
      Add(0x9F, "DRIVER_POWER_STATE_FAILURE", "Power", () => Tr("A driver did not handle sleep, wake or a power state change; often a driver or firmware update fixes it."));
      Add(0xA0, "INTERNAL_POWER_ERROR", "Power", () => Tr("A fatal error in Windows power management, often during sleep or hibernation."));
      Add(0xC2, "BAD_POOL_CALLER", "Driver", Driver);
      Add(0xC5, "DRIVER_CORRUPTED_EXPOOL", "Driver", Driver);
      Add(0xD1, "DRIVER_IRQL_NOT_LESS_OR_EQUAL", "Driver", () => Driver() + " " + Tr("Network and graphics drivers are common culprits."));
      Add(0xEF, "CRITICAL_PROCESS_DIED", "System", () => Tr("A process Windows needs ended: damaged system files, a drive problem or malware."));
      Add(0xED, "UNMOUNTABLE_BOOT_VOLUME", "Storage", () => Tr("The system volume could not be mounted: a drive, cable or file system problem."));
      Add(0xF4, "CRITICAL_OBJECT_TERMINATION", "Storage", () => Tr("A process Windows needs ended, often because the system drive stopped responding."));
      Add(0xFC, "ATTEMPTED_EXECUTE_OF_NOEXECUTE_MEMORY", "Driver", Driver);
      Add(0x101, "CLOCK_WATCHDOG_TIMEOUT", "Hardware", () => Tr("A processor core stopped responding: often an unstable overclock or undervolt, or too little voltage."));
      Add(0x109, "CRITICAL_STRUCTURE_CORRUPTION", "Memory", () => Tr("Kernel data was changed: a driver, or faulty memory."));
      Add(0x116, "VIDEO_TDR_FAILURE", "Graphics", () => Tr("The graphics driver did not recover from a reset: a driver problem, an unstable or overheating graphics card, or its power."));
      Add(0x117, "VIDEO_TDR_TIMEOUT_DETECTED", "Graphics", () => Tr("The graphics card stopped responding: driver, graphics card stability or power."));
      Add(0x119, "VIDEO_SCHEDULER_INTERNAL_ERROR", "Graphics", () => Tr("The graphics scheduler failed: usually the graphics driver."));
      Add(0x124, "WHEA_UNCORRECTABLE_ERROR", "Hardware", () => Tr("The hardware reported an error it could not correct: unstable overclock or undervolt, overheating, memory, or power delivery."));
      Add(0x133, "DPC_WATCHDOG_VIOLATION", "Driver", () => Tr("A driver took too long: often storage (SSD firmware) or older drivers."));
      Add(0x139, "KERNEL_SECURITY_CHECK_FAILURE", "Driver", () => Driver() + " " + Tr("Memory errors can also cause it."));
      Add(0x13A, "KERNEL_MODE_HEAP_CORRUPTION", "Driver", Driver);
      Add(0x144, "BUGCODE_USB3_DRIVER", "Driver", () => Tr("A USB 3 driver or device problem."));
      Add(0x154, "UNEXPECTED_STORE_EXCEPTION", "Storage", () => Tr("A memory compression store error: often the drive, sometimes memory."));
      Add(0x1E0, "ILLEGAL_ATS_INITIALIZATION", "Driver", Driver);
      return t;
    }

    /// <summary>A category (kept in English, as tests and the documentation name it) in lower case, in the current language.</summary>
    public static string CategoryText(string category) {
      switch (category) {
        case "Hardware": return Tr("hardware");
        case "Memory": return Tr("memory");
        case "Storage": return Tr("storage");
        case "Graphics": return Tr("graphics");
        case "Power": return Tr("power");
        case "Driver": return Tr("driver");
        case "System": return Tr("system");
        default: return category.ToLowerInvariant();
      }
    }

    /// <summary>"0x0000009F".</summary>
    public static string Hex(long code) => "0x" + (code & 0xFFFFFFFF).ToString("X8", CultureInfo.InvariantCulture);

    /// <summary>
    /// The entry for a code; the 0x10000000 flag Windows sets on some codes
    /// (0x1000007E is 0x7E) is ignored. Unknown codes get their number and a generic sentence.
    /// </summary>
    public static StopCodeInfo Describe(long code) {
      long plain = code & 0xFFFFFFFF & ~0x10000000L;
      if (Table.TryGetValue(plain, out StopCodeInfo? info))
        return info;
      return new StopCodeInfo {
        Code = plain, Name = "", Category = "System",
        HintSource = () => Tr("A less common stop code; search for it with the word \"bug check\" on Microsoft's site.")
      };
    }

    /// <summary>The codes in the table, for tests and the documentation.</summary>
    public static IEnumerable<StopCodeInfo> All => Table.Values;
  }

  /// <summary>Reads the events the crash analysis looks at.</summary>
  public interface ICrashEventSource {
    /// <summary>The events since <paramref name="sinceUtc"/>, newest first, and why a log could not be read (null when it could).</summary>
    (List<CrashEvent> Events, string? Problem) Read(DateTime sinceUtc);
  }

  /// <summary>
  /// Reads the Windows System and Application logs through the Event Log
  /// API the stability tests use (no administrator rights needed), and
  /// OHM Bench's own crash reports.
  /// </summary>
  public sealed class WindowsCrashEventSource : ICrashEventSource {

    public const string KernelPower = "Microsoft-Windows-Kernel-Power";
    public const string StopErrorProvider = "Microsoft-Windows-WER-SystemErrorReporting";
    public const string BugCheckProvider = "BugCheck";
    public const string DisplayProvider = "Display";
    /// <summary>The program file from 1.1.3, and up to 1.1.2.</summary>
    public static readonly string[] AppNames = { "OHMBench.exe", "OpenHardwareMonitor.exe" };
    /// <summary>Records one query keeps at most, the newest.</summary>
    public const int MaxPerQuery = 200;

    /// <summary>One query: provider, event ids, channel, kind.</summary>
    internal sealed class Query {
      public string Provider = "";
      public int[] EventIds = Array.Empty<int>();
      public string Channel = "System";
      public CrashEventKind Kind;
      /// <summary>Only records at this level or more severe (lower numbers); 0 for all.</summary>
      public int MaxLevel;
    }

    internal static readonly Query[] Queries = {
      new Query { Provider = KernelPower, EventIds = new[] { 41 }, Kind = CrashEventKind.UnexpectedRestart },
      new Query { Provider = StopErrorProvider, EventIds = new[] { 1001 }, Kind = CrashEventKind.StopError },
      new Query { Provider = BugCheckProvider, EventIds = new[] { 1001 }, Kind = CrashEventKind.StopError },
      new Query { Provider = WheaWatcher.Provider, Kind = CrashEventKind.HardwareError, MaxLevel = 3 },
      new Query { Provider = DisplayProvider, EventIds = new[] { 4101 }, Kind = CrashEventKind.DisplayDriverReset },
      new Query { Provider = "disk", EventIds = new[] { 7, 11, 51, 153 }, Kind = CrashEventKind.DiskError, MaxLevel = 3 },
      new Query { Provider = "stornvme", EventIds = new[] { 11 }, Kind = CrashEventKind.DiskError, MaxLevel = 3 },
      new Query { Provider = "storahci", EventIds = new[] { 11, 129 }, Kind = CrashEventKind.DiskError, MaxLevel = 3 },
      new Query { Provider = "Ntfs", EventIds = new[] { 55, 98 }, Kind = CrashEventKind.FileSystemError, MaxLevel = 3 },
      new Query { Provider = "Microsoft-Windows-Ntfs", EventIds = new[] { 55, 98 }, Kind = CrashEventKind.FileSystemError, MaxLevel = 3 },
      new Query { Provider = "Application Error", EventIds = new[] { 1000 }, Channel = "Application", Kind = CrashEventKind.AppCrash },
      new Query { Provider = ".NET Runtime", EventIds = new[] { 1026 }, Channel = "Application", Kind = CrashEventKind.AppCrash },
    };

    private readonly Func<string, string, string, IEnumerable<WheaRecord>> reader;
    private readonly string? crashFolder;
    private readonly PrivacyFilter privacy;

    public WindowsCrashEventSource() : this(null, CrashReport.DefaultDirectory, null) { }

    /// <param name="reader">(query, provider, channel) → records with their XML; null reads the real logs.</param>
    internal WindowsCrashEventSource(Func<string, string, string, IEnumerable<WheaRecord>>? reader, string? crashFolder,
      PrivacyFilter? privacy) {
      this.reader = reader ?? ((q, p, c) => WheaWatcher.ReadLog(q, p, MaxPerQuery, c, true, true));
      this.crashFolder = crashFolder;
      this.privacy = privacy ?? PrivacyFilter.Current;
    }

    internal static string XPath(Query q, DateTime sinceUtc) {
      string time = sinceUtc.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);
      string ids = "";
      if (q.EventIds.Length > 0) {
        List<string> parts = new List<string>();
        foreach (int id in q.EventIds)
          parts.Add("EventID=" + id.ToString(CultureInfo.InvariantCulture));
        ids = " and (" + string.Join(" or ", parts) + ")";
      }
      string level = q.MaxLevel > 0 ? " and Level<=" + q.MaxLevel.ToString(CultureInfo.InvariantCulture) + " and Level>=1" : "";
      return "*[System[Provider[@Name='" + q.Provider + "']" + ids + level + " and TimeCreated[@SystemTime>='" + time + "']]]";
    }

    public (List<CrashEvent> Events, string? Problem) Read(DateTime sinceUtc) {
      List<CrashEvent> events = new List<CrashEvent>();
      string? problem = null;
      foreach (Query q in Queries) {
        try {
          foreach (WheaRecord r in reader(XPath(q, sinceUtc), q.Provider, q.Channel)) {
            if (r.TimeUtc < sinceUtc)
              continue;
            if (q.MaxLevel > 0 && (r.Level < 1 || r.Level > q.MaxLevel))
              continue;
            if (q.Kind == CrashEventKind.AppCrash && !IsOurs(r))
              continue;
            events.Add(CrashEventParser.Parse(r, q.Kind, q.Provider, privacy.Scrub));
          }
        } catch (Exception ex) when (ex is Win32Exception || ex is DllNotFoundException ||
          ex is EntryPointNotFoundException || ex is UnauthorizedAccessException) {
          // A provider that never wrote to this PC's log is not an error (ERROR_EVT_CHANNEL / no matches);
          // only a log that cannot be opened is.
          if (ex is Win32Exception w && (w.NativeErrorCode == 15007 || w.NativeErrorCode == 2))
            continue;
          problem ??= TrF("The Windows {0} log could not be read: {1}", q.Channel, ex.Message);
        }
      }
      events.AddRange(ReadCrashReports(crashFolder, sinceUtc));
      Deduplicate(events);
      events.Sort((a, b) => b.TimeUtc.CompareTo(a.TimeUtc));
      return (events, problem);
    }

    private static bool IsOurs(WheaRecord r) {
      return MentionsUs(r.Xml) || MentionsUs(r.Description);
    }

    /// <summary>True when <paramref name="text"/> names the program file, under either name.</summary>
    public static bool MentionsUs(string? text) {
      if (text == null)
        return false;
      foreach (string name in AppNames)
        if (text.IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0)
          return true;
      return false;
    }

    /// <summary>
    /// The same crash is often both in the Application log and in OHM
    /// Bench's own report, a minute apart: keep one of them.
    /// </summary>
    internal static void Deduplicate(List<CrashEvent> events) {
      events.Sort((a, b) => a.TimeUtc.CompareTo(b.TimeUtc));
      for (int i = events.Count - 1; i > 0; i--) {
        CrashEvent e = events[i];
        if (e.Kind != CrashEventKind.AppCrash)
          continue;
        for (int j = i - 1; j >= 0 && (e.TimeUtc - events[j].TimeUtc).TotalMinutes <= 2; j--) {
          if (events[j].Kind == CrashEventKind.AppCrash) {
            // Keep the one with a message.
            if (events[j].Message.Length == 0 && e.Message.Length > 0)
              events[j] = e;
            events.RemoveAt(i);
            break;
          }
        }
      }
    }

    /// <summary>OHM Bench's own crash reports (crash-yyyyMMdd-HHmmss.txt, local time).</summary>
    internal static List<CrashEvent> ReadCrashReports(string? folder, DateTime sinceUtc) {
      List<CrashEvent> list = new List<CrashEvent>();
      if (string.IsNullOrEmpty(folder))
        return list;
      try {
        if (!Directory.Exists(folder))
          return list;
        foreach (string path in Directory.GetFiles(folder, CrashReport.FilePrefix + "*.txt")) {
          string stem = Path.GetFileNameWithoutExtension(path).Substring(CrashReport.FilePrefix.Length);
          if (stem.Length < 15 || !DateTime.TryParseExact(stem.Substring(0, 15), "yyyyMMdd-HHmmss", CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeLocal | DateTimeStyles.AdjustToUniversal, out DateTime utc))
            continue;
          if (utc < sinceUtc)
            continue;
          list.Add(new CrashEvent {
            TimeUtc = DateTime.SpecifyKind(utc, DateTimeKind.Utc), Kind = CrashEventKind.AppCrash,
            Provider = "OHM Bench crash report", Level = 2, Device = Path.GetFileName(path)
          });
        }
      } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
      }
      return list;
    }
  }
}
