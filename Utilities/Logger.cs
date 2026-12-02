/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2011-2013 Michael Möller <mmoeller@openhardwaremonitor.org>
  Copyright (C) 2026 Open Hardware Monitor contributors

*/

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using OpenHardwareMonitor.Hardware;

namespace OpenHardwareMonitor.Utilities {
  public class Logger {

    private const string fileNameFormat =
      "OpenHardwareMonitorLog-{0:yyyy-MM-dd}.csv";

    private readonly IComputer computer;

    private DateTime day = DateTime.MinValue;
    private string fileName;
    private string[] identifiers;
    private ISensor[] sensors;

    private DateTime lastLoggedTime = DateTime.MinValue;

    // The sensors to log, by identifier; null logs every sensor. Replaced
    // as a whole from the UI thread and read on the sensor thread.
    private volatile HashSet<string> selection;
    private volatile bool selectionChanged;

    /// <summary>
    /// Chooses the sensors to log; null or empty logs all of them. A change
    /// starts a new file (the day's name with -2, -3 ...) on the next sample,
    /// because the columns of the current one no longer match.
    /// </summary>
    /// <param name="changed">False when restoring the saved selection at
    /// start-up, so the day's file is continued.</param>
    public void SetSelection(IEnumerable<string> identifiers, bool changed = true) {
      HashSet<string> chosen = identifiers == null ? null
        : new HashSet<string>(identifiers, StringComparer.Ordinal);
      selection = chosen == null || chosen.Count == 0 ? null : chosen;
      if (changed)
        selectionChanged = true;
    }

    /// <summary>Whether a sensor is written to the log (all are without a selection).</summary>
    public bool IsLogged(ISensor sensor) {
      HashSet<string> chosen = selection;
      return chosen == null || chosen.Contains(sensor.Identifier.ToString());
    }

    public bool LogsAllSensors {
      get { return selection == null; }
    }

    public int SelectedCount {
      get {
        HashSet<string> chosen = selection;
        // "/none" stands for an empty choice, which would otherwise mean "all".
        return chosen == null ? 0 : chosen.Count - (chosen.Contains("/none") ? 1 : 0);
      }
    }

    public Logger(IComputer computer) {
      this.computer = computer;
      this.computer.HardwareAdded += HardwareAdded;
      this.computer.HardwareRemoved += HardwareRemoved;
    }

    /// <summary>
    /// Where the daily CSV logs are written.
    ///
    /// They used to go to AppDomain.BaseDirectory, beside the executable.
    /// Inside Program Files that is not writable without elevation, and the
    /// file creation was not guarded, so enabling logging there threw from the
    /// update timer and brought up the crash dialog.
    /// </summary>
    public static string LogDirectory {
      get {
        return Hardware.Maintenance.AppDataPaths.Combine("Logs");
      }
    }

    private void HardwareRemoved(IHardware hardware) {
      hardware.SensorAdded -= SensorAdded;
      hardware.SensorRemoved -= SensorRemoved;
      foreach (ISensor sensor in hardware.Sensors)
        SensorRemoved(sensor);
      foreach (IHardware subHardware in hardware.SubHardware)
        HardwareRemoved(subHardware);
    }

    private void HardwareAdded(IHardware hardware) {
      foreach (ISensor sensor in hardware.Sensors)
        SensorAdded(sensor);
      hardware.SensorAdded += SensorAdded;
      hardware.SensorRemoved += SensorRemoved;
      foreach (IHardware subHardware in hardware.SubHardware)
        HardwareAdded(subHardware);
    }

    private void SensorAdded(ISensor sensor) {
      if (sensors == null)
        return;

      for (int i = 0; i < sensors.Length; i++) {
        if (sensor.Identifier.ToString() == identifiers[i])
          sensors[i] = sensor;
      }
    }

    private void SensorRemoved(ISensor sensor) {
      if (sensors == null)
        return;

      for (int i = 0; i < sensors.Length; i++) {
        if (sensor == sensors[i])
          sensors[i] = null;
      }
    }

    private static string GetFileName(DateTime date, int part = 1) {
      string name = string.Format(CultureInfo.InvariantCulture, fileNameFormat, date);
      if (part > 1)
        name = Path.GetFileNameWithoutExtension(name) + "-" +
          part.ToString(CultureInfo.InvariantCulture) + Path.GetExtension(name);
      return Path.Combine(LogDirectory, name);
    }

    /// <summary>The identifiers a new file would get, in tree order.</summary>
    private List<ISensor> SensorsToLog() {
      List<ISensor> list = new List<ISensor>();
      HashSet<string> chosen = selection;
      SensorVisitor visitor = new SensorVisitor(sensor => {
        if (chosen == null || chosen.Contains(sensor.Identifier.ToString()))
          list.Add(sensor);
      });
      visitor.VisitComputer(computer);
      return list;
    }

    /// <summary>
    /// Opens today's file, or the first numbered one whose columns match the
    /// current selection, or starts a new numbered file. Without a selection
    /// today's file is continued as before, unless the selection was just
    /// cleared: then a file holding every current sensor is needed.
    /// </summary>
    private void OpenLogFile(DateTime date, bool afterSelectionChange) {
      HashSet<string> chosen = selection;
      string[] wanted = chosen != null || afterSelectionChange
        ? SensorsToLog().Select(s => s.Identifier.ToString()).ToArray() : null;
      if (wanted != null && wanted.Length == 0) {
        // Every logged sensor was unticked (or is gone): a file without
        // columns would collect all samples on one endless line, and a new
        // one would be started each time. Write nothing until there is
        // something to write.
        fileName = null;
        identifiers = null;
        sensors = null;
        return;
      }
      for (int part = 1; part <= 100; part++) {
        fileName = GetFileName(date, part);
        if (!File.Exists(fileName) || new FileInfo(fileName).Length == 0) {
          CreateNewLogFile();
          return;
        }
        if (!OpenExistingLogFile())
          continue;   // unreadable: leave it alone and use the next name
        if (wanted == null ||
          (chosen != null ? identifiers.SequenceEqual(wanted) : wanted.All(identifiers.Contains)))
          return;
      }
      // A hundred files in one day: keep adding to the last one.
      if (!OpenExistingLogFile())
        CreateNewLogFile();
    }

    private bool OpenExistingLogFile() {
      if (!File.Exists(fileName))
        return false;

      try {
        String line;
        using (StreamReader reader = new StreamReader(fileName))
          line = reader.ReadLine();

        if (string.IsNullOrEmpty(line))
          return false;

        identifiers = line.Split(',').Skip(1).ToArray();
      } catch {
        identifiers = null;
        return false;
      }

      if (identifiers.Length == 0) {
        identifiers = null;
        return false;
      }

      sensors = new ISensor[identifiers.Length];
      SensorVisitor visitor = new SensorVisitor(sensor => {
        for (int i = 0; i < identifiers.Length; i++)
          if (sensor.Identifier.ToString() == identifiers[i])
            sensors[i] = sensor;
      });
      visitor.VisitComputer(computer);
      return true;
    }

    /// <summary>
    /// Writes the two header rows: identifiers, then names with their unit
    /// ("CPU Package (°C)"). Values are always in these units: temperatures
    /// in Celsius whatever the display setting. The file starts with a UTF-8
    /// byte order mark so spreadsheet programs read the units correctly.
    /// </summary>
    private void CreateNewLogFile() {
      sensors = SensorsToLog().ToArray();
      identifiers = sensors.Select(s => s.Identifier.ToString()).ToArray();

      Hardware.Maintenance.DataPathGuard.Check(fileName);
      using (StreamWriter writer = new StreamWriter(fileName, false,
        new System.Text.UTF8Encoding(true))) {
        writer.Write(",");
        writer.WriteLine(string.Join(",", identifiers));

        writer.Write("Time");
        for (int i = 0; i < sensors.Length; i++) {
          string unit = Hardware.SensorTypeInfo.Unit(sensors[i].SensorType);
          string header = unit.Length > 0 ? sensors[i].Name + " (" + unit + ")" : sensors[i].Name;
          // A quote inside a sensor name would otherwise end the CSV field.
          writer.Write(",\"");
          writer.Write(header.Replace("\"", "\"\""));
          writer.Write('"');
        }
        writer.WriteLine();
      }
    }

    public TimeSpan LoggingInterval { get; set; }

    public void Log() {
      var now = DateTime.Now;

      // A clock set back (the end of daylight saving time) must not pause
      // logging until the clock catches up.
      if (now >= lastLoggedTime && lastLoggedTime + LoggingInterval - new TimeSpan(5000000) > now)
        return;

      try {
        bool reselect = selectionChanged;
        if (day != now.Date || !File.Exists(fileName) || reselect) {
          Directory.CreateDirectory(LogDirectory);
          selectionChanged = false;
          day = now.Date;
          OpenLogFile(day, reselect);
        }

        if (sensors == null)
          return;

        Hardware.Maintenance.DataPathGuard.Check(fileName);
        using (StreamWriter writer = new StreamWriter(new FileStream(fileName,
          FileMode.Append, FileAccess.Write, FileShare.ReadWrite))) {
          writer.Write(now.ToString("G", CultureInfo.InvariantCulture));
          writer.Write(",");
          for (int i = 0; i < sensors.Length; i++) {
            if (sensors[i] != null) {
              float? value = sensors[i].Value;
              if (value.HasValue)
                writer.Write(
                  value.Value.ToString("R", CultureInfo.InvariantCulture));
            }
            if (i < sensors.Length - 1)
              writer.Write(",");
            else
              writer.WriteLine();
          }
        }
      } catch (Exception ex) when (ex is IOException ||
        ex is UnauthorizedAccessException) {
        // Skip this sample and retry on the next tick. Forcing a fresh file
        // check means a transient failure while creating it is recovered from.
        day = DateTime.MinValue;
        return;
      }

      lastLoggedTime = now;
    }
  }
}
