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
using System.IO;
using System.IO.Compression;
using System.Text;
using OpenHardwareMonitor.Hardware.Maintenance;

namespace OpenHardwareMonitor.Hardware.Reports {

  /// <summary>One file inside the bundle.</summary>
  public sealed class BundleFile {
    public BundleFile(string name, byte[] data) {
      Name = DiagnosticBundle.SafeName(name);
      Data = data;
    }

    public BundleFile(string name, string text) : this(name, new UTF8Encoding(false).GetBytes(text)) { }

    /// <summary>The path inside the ZIP, with forward slashes, such as "history/cpu.csv".</summary>
    public string Name { get; }
    public byte[] Data { get; }
  }

  /// <summary>
  /// The diagnostic bundle: one ZIP with exactly the parts the user ticked,
  /// and a README that lists every file and what it holds. The parts are
  /// collected by the application; this writes them and keeps the names
  /// safe.
  /// </summary>
  public static class DiagnosticBundle {

    public const string FileStem = "OHM-diagnostic-bundle-";
    public const string ReadmeName = "README.txt";

    // The parts, in the order of the dialog.
    public const string Inventory = "inventory";
    public const string Health = "health";
    public const string History = "history";
    public const string Tests = "tests";
    public const string Certificates = "certificates";
    public const string WindowsErrors = "windows-errors";
    public const string ApplicationLog = "app-log";
    public const string ExportForAi = "export-for-ai";

    public static string FileName(DateTime localTime) {
      return FileStem + localTime.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + ".zip";
    }

    /// <summary>A path inside the ZIP without drive letters, "..", or characters Windows cannot hold.</summary>
    public static string SafeName(string name) {
      string[] parts = name.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
      List<string> clean = new List<string>();
      char[] invalid = Path.GetInvalidFileNameChars();
      foreach (string part in parts) {
        string p = part.Trim();
        if (p == "." || p == ".." || p.Length == 0)
          continue;
        StringBuilder sb = new StringBuilder(p.Length);
        foreach (char ch in p)
          sb.Append(Array.IndexOf(invalid, ch) >= 0 ? '_' : ch);
        clean.Add(sb.ToString());
      }
      return clean.Count == 0 ? "file" : string.Join("/", clean);
    }

    /// <summary>
    /// Writes the ZIP with a README first. Two files with the same name get
    /// a number. Returns the files as written (README included).
    /// </summary>
    public static List<BundleFile> Write(string path, IEnumerable<BundleFile> files, string appVersion, DateTime nowUtc) {
      List<BundleFile> list = new List<BundleFile>();
      HashSet<string> names = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ReadmeName };
      foreach (BundleFile f in files) {
        string name = f.Name;
        for (int n = 2; !names.Add(name); n++)
          name = Path.ChangeExtension(f.Name, null) + "-" + n.ToString(CultureInfo.InvariantCulture) + Path.GetExtension(f.Name);
        list.Add(name == f.Name ? f : new BundleFile(name, f.Data));
      }
      BundleFile readme = new BundleFile(ReadmeName, Readme(list, appVersion, nowUtc));
      list.Insert(0, readme);
      string? folder = Path.GetDirectoryName(Path.GetFullPath(path));
      if (!string.IsNullOrEmpty(folder))
        Directory.CreateDirectory(folder);
      string temporary = path + ".partial";
      Maintenance.DataPathGuard.Check(temporary);
      Maintenance.DataPathGuard.Check(path);
      using (FileStream stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
      using (ZipArchive zip = new ZipArchive(stream, ZipArchiveMode.Create)) {
        DateTimeOffset stamp = new DateTimeOffset(DateTime.SpecifyKind(nowUtc, DateTimeKind.Utc));
        foreach (BundleFile f in list) {
          ZipArchiveEntry entry = zip.CreateEntry(f.Name, CompressionLevel.Optimal);
          entry.LastWriteTime = stamp;
          using (Stream s = entry.Open())
            s.Write(f.Data, 0, f.Data.Length);
        }
      }
      File.Move(temporary, path, true);
      return list;
    }

    public static string Readme(IReadOnlyList<BundleFile> files, string appVersion, DateTime nowUtc) {
      StringBuilder sb = new StringBuilder();
      sb.Append("OHM Bench diagnostic bundle\r\n");
      sb.Append("Made ").Append(nowUtc.ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture))
        .Append(" by OHM Bench ").Append(appVersion).Append(".\r\n\r\n");
      sb.Append("It holds only the parts that were ticked when it was made:\r\n\r\n");
      foreach (BundleFile f in files)
        sb.Append("  ").Append(f.Name).Append("  (").Append(Size(f.Data.Length)).Append(")  ").Append(Describe(f.Name)).Append("\r\n");
      sb.Append("\r\nPrivacy: user names, the computer name, e-mail addresses and paths in your profile folder are replaced ")
        .Append("with placeholders such as %USERNAME%. No serial numbers are included. Nothing was sent anywhere; you choose ")
        .Append("who gets this file.\r\n");
      return sb.ToString();
    }

    /// <summary>What a file in the bundle holds, by its name.</summary>
    public static string Describe(string name) {
      string n = name.ToLowerInvariant();
      if (n.StartsWith("hardware-report", StringComparison.Ordinal))
        return "Hardware inventory";
      if (n.StartsWith("health-report", StringComparison.Ordinal))
        return "PC health report";
      if (n.StartsWith("sensor-history/", StringComparison.Ordinal))
        return "Sensor history (up to 24 hours)";
      if (n.StartsWith("tests/", StringComparison.Ordinal))
        return "Benchmarks and test history";
      if (n.StartsWith("certificates/", StringComparison.Ordinal))
        return "Stability certificate";
      if (n.StartsWith("windows-errors", StringComparison.Ordinal))
        return "Windows hardware errors, unexpected restarts and stop errors";
      if (n.StartsWith("app-log", StringComparison.Ordinal))
        return "Application log, scrubbed";
      if (n.StartsWith("export-for-ai/", StringComparison.Ordinal))
        return "Export for AI (sensors and findings)";
      return "";
    }

    public static string Size(long bytes) {
      CultureInfo c = CultureInfo.InvariantCulture;
      if (bytes < 1024)
        return bytes.ToString(c) + " B";
      if (bytes < 1024 * 1024)
        return (bytes / 1024.0).ToString("0", c) + " KB";
      return (bytes / (1024.0 * 1024)).ToString("0.0", c) + " MB";
    }

    // ---- parts -------------------------------------------------------------------------

    /// <summary>The application log (and its previous file), with personal details replaced.</summary>
    public static List<BundleFile> ScrubbedLog(string? logPath, PrivacyFilter privacy) {
      List<BundleFile> list = new List<BundleFile>();
      if (string.IsNullOrEmpty(logPath))
        return list;
      foreach (string path in new[] { logPath, Path.ChangeExtension(logPath, ".1" + Path.GetExtension(logPath)) }) {
        if (!File.Exists(path))
          continue;
        try {
          string text;
          using (FileStream s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
          using (StreamReader r = new StreamReader(s, Encoding.UTF8))
            text = r.ReadToEnd();
          StringBuilder sb = new StringBuilder(text.Length);
          foreach (string line in text.Split('\n'))
            sb.Append(privacy.Scrub(line.TrimEnd('\r'))).Append("\r\n");
          list.Add(new BundleFile("app-log/" + Path.GetFileName(path), sb.ToString()));
        } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
          list.Add(new BundleFile("app-log/" + Path.GetFileName(path) + ".txt", "The log could not be read: " + ex.Message));
        }
      }
      return list;
    }

    /// <summary>Copies of data files (benchmarks, test history, certificates) when they exist.</summary>
    public static List<BundleFile> DataFiles(string folder, string prefix, params string[] patterns) {
      List<BundleFile> list = new List<BundleFile>();
      if (!Directory.Exists(folder))
        return list;
      foreach (string pattern in patterns) {
        string[] files;
        try {
          files = Directory.GetFiles(folder, pattern);
        } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
          continue;
        }
        Array.Sort(files, StringComparer.OrdinalIgnoreCase);
        foreach (string file in files) {
          try {
            list.Add(new BundleFile(prefix + Path.GetFileName(file), File.ReadAllBytes(file)));
          } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
          }
        }
      }
      return list;
    }

    /// <summary>
    /// The recorded history of the chosen sensors (up to 24 hours, one
    /// averaged sample every few seconds) as one CSV in long form: time,
    /// part, sensor, kind, value. Call on the thread that owns the sensors.
    /// </summary>
    public static string SensorHistoryCsv(IEnumerable<ISensor> sensors) {
      CultureInfo c = CultureInfo.InvariantCulture;
      StringBuilder sb = new StringBuilder();
      sb.Append("Time (UTC),Part,Sensor,Kind,Value,Unit\r\n");
      foreach (ISensor sensor in sensors) {
        string part = InventoryReport.Csv(sensor.Hardware?.Name ?? "");
        string name = InventoryReport.Csv(sensor.Name);
        string kind = sensor.SensorType.ToString();
        string unit = Diagnostics.DiagnosticFormat.Unit(sensor.SensorType);
        IEnumerable<SensorValue>? values;
        try {
          values = sensor.Values;
        } catch (Exception) {
          values = null;
        }
        if (values == null)
          continue;
        foreach (SensorValue v in values) {
          if (!float.IsFinite(v.Value))
            continue;
          DateTime t = v.Time.Kind == DateTimeKind.Local ? v.Time.ToUniversalTime() : v.Time;
          sb.Append(t.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", c)).Append(',').Append(part).Append(',').Append(name).Append(',')
            .Append(kind).Append(',').Append(v.Value.ToString("0.###", c)).Append(',').Append(InventoryReport.Csv(unit)).Append("\r\n");
        }
      }
      return sb.ToString();
    }
  }
}
