/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2009-2014 Michael Möller <mmoeller@openhardwaremonitor.org>
  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable disable

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text;
using System.Xml;
using OpenHardwareMonitor.Hardware;
using OpenHardwareMonitor.Hardware.Maintenance;

namespace OpenHardwareMonitor {

  /// <summary>
  /// Key/value settings stored as an XML appSettings file.
  ///
  /// Thread-safe: sensors update on a background thread (fan curves and
  /// controls read and write their settings there) while the interface reads
  /// and writes settings on the UI thread.
  /// </summary>
  public class PersistentSettings : ISettings {

    private readonly object sync = new object();

    private readonly IDictionary<string, string> settings =
      new Dictionary<string, string>();

    /// <summary>
    /// Reads the settings. Nothing is ever deleted: a damaged file is moved
    /// aside (OpenHardwareMonitor.corrupt-&lt;time&gt;.config) and the copy from
    /// the previous save (".bak", or ".backup" from versions before 1.0) is
    /// read instead; a file that exists but cannot be read (another program
    /// holds it) is tried again briefly and, failing that, is never
    /// overwritten without a copy (see <see cref="SafeFile"/>).
    /// </summary>
    public void Load(string fileName) {
      LoadProblem = null;
      XmlDocument doc = TryLoad(fileName, true);
      if (doc == null) {
        foreach (string backup in new[] { fileName + ".bak", fileName + ".backup" }) {
          doc = TryLoad(backup, false);
          if (doc != null) {
            LoadProblem = (LoadProblem ?? "") + " The settings from the previous save were used.";
            break;
          }
        }
      }
      if (doc == null)
        return;

      XmlNodeList list = doc.GetElementsByTagName("appSettings");
      lock (sync) {
        foreach (XmlNode node in list) {
          XmlNode parent = node.ParentNode;
          if (parent != null && parent.Name == "configuration" &&
            parent.ParentNode is XmlDocument) {
            foreach (XmlNode child in node.ChildNodes) {
              if (child.Name == "add") {
                XmlAttributeCollection attributes = child.Attributes;
                XmlAttribute keyAttribute = attributes["key"];
                XmlAttribute valueAttribute = attributes["value"];
                if (keyAttribute != null && valueAttribute != null &&
                  keyAttribute.Value != null) {
                  settings[keyAttribute.Value] = valueAttribute.Value;
                }
              }
            }
          }
        }
      }
    }

    /// <summary>What went wrong at the last <see cref="Load"/>, in a sentence; null when nothing did.</summary>
    public string LoadProblem { get; private set; }

    private XmlDocument TryLoad(string fileName, bool main) {
      if (!File.Exists(fileName))
        return null;
      byte[] data;
      try {
        data = SafeFile.ReadAllBytes(fileName);
      } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
        if (main) {
          SafeFile.MarkUnread(fileName);
          LoadProblem = "The settings file could not be read: " + ex.Message;
        }
        return null;
      }
      XmlDocument doc = new XmlDocument { XmlResolver = null };
      try {
        using (MemoryStream stream = new MemoryStream(data))
        using (XmlReader reader = XmlReader.Create(stream, new XmlReaderSettings {
          DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null }))
          doc.Load(reader);
        return doc;
      } catch (XmlException) {
        string kept = SafeFile.MoveAside(fileName, ".corrupt-" + SafeFile.Stamp(DateTime.UtcNow));
        if (main)
          LoadProblem = "The settings file was damaged" + (kept != null ? " and was kept as " + kept : "") + ".";
        return null;
      }
    }

    public void Save(string fileName) {
      // Sensor history is also saved periodically from a background thread;
      // one save at a time keeps two writers from racing over the file and its
      // backup, and an older snapshot from landing after a newer one.
      lock (fileSync)
        SaveUnderFileLock(fileName);
    }

    private readonly object fileSync = new object();

    private void SaveUnderFileLock(string fileName) {
      // Copy under the lock, write the file outside it, so a slow disk never
      // holds up a reader on another thread.
      List<KeyValuePair<string, string>> snapshot;
      lock (sync)
        snapshot = new List<KeyValuePair<string, string>>(settings);

      XmlDocument doc = new XmlDocument();
      doc.AppendChild(doc.CreateXmlDeclaration("1.0", "utf-8", null));
      XmlElement configuration = doc.CreateElement("configuration");
      doc.AppendChild(configuration);
      XmlElement appSettings = doc.CreateElement("appSettings");
      configuration.AppendChild(appSettings);
      foreach (KeyValuePair<string, string> keyValuePair in snapshot) {
        XmlElement add = doc.CreateElement("add");
        add.SetAttribute("key", XmlSafe(keyValuePair.Key));
        add.SetAttribute("value", XmlSafe(keyValuePair.Value));
        appSettings.AppendChild(add);
      }

      // Line breaks and tabs in a value are written as character references:
      // as raw characters the reader turns them into spaces.
      byte[] file;
      using (var memory = new MemoryStream()) {
        using (XmlWriter writer = XmlWriter.Create(memory, new XmlWriterSettings {
          Encoding = new UTF8Encoding(true), Indent = true,
          NewLineHandling = NewLineHandling.Entitize })) {
          doc.Save(writer);
        }
        file = memory.ToArray();
      }

      // A temporary file, then a replace that keeps the previous file as
      // ".bak": a crash or a full disk mid-write never leaves a half file.
      SafeFile.WriteAtomic(fileName, file);
    }

    /// <summary>
    /// The text with every character XML 1.0 cannot hold (control characters
    /// other than tab and line breaks, lone surrogates, U+FFFE and U+FFFF)
    /// replaced by U+FFFD. A renamed sensor or a device name read from the
    /// hardware can contain them, and written as they are they made the file
    /// unreadable: after two saves the .bak too, and every setting was lost.
    /// </summary>
    internal static string XmlSafe(string text) {
      if (string.IsNullOrEmpty(text))
        return text ?? "";
      StringBuilder clean = null;
      for (int i = 0; i < text.Length; i++) {
        char c = text[i];
        if (char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1])) {
          clean?.Append(c).Append(text[i + 1]);
          i++;
          continue;
        }
        bool valid = c == '\t' || c == '\n' || c == '\r' ||
          (c >= 0x20 && c <= 0xD7FF) || (c >= 0xE000 && c <= 0xFFFD);
        if (valid) {
          clean?.Append(c);
        } else {
          if (clean == null)
            clean = new StringBuilder(text, 0, i, text.Length);
          clean.Append('\uFFFD');
        }
      }
      return clean == null ? text : clean.ToString();
    }

    public bool Contains(string name) {
      lock (sync)
        return settings.ContainsKey(name);
    }

    public void SetValue(string name, string value) {
      lock (sync)
        settings[name] = value;
    }

    /// <summary>A snapshot of every setting's name, for features that keep a family of keys (desktop widgets).</summary>
    public string[] GetNames() {
      lock (sync) {
        string[] names = new string[settings.Count];
        settings.Keys.CopyTo(names, 0);
        return names;
      }
    }

    public string GetValue(string name, string value) {
      lock (sync) {
        string result;
        return settings.TryGetValue(name, out result) ? result : value;
      }
    }

    public void Remove(string name) {
      lock (sync)
        settings.Remove(name);
    }

    public void SetValue(string name, int value) {
      SetValue(name, value.ToString(CultureInfo.InvariantCulture));
    }

    public int GetValue(string name, int value) {
      string str;
      lock (sync) {
        if (!settings.TryGetValue(name, out str))
          return value;
      }
      int parsedValue;
      return int.TryParse(str, NumberStyles.Integer, CultureInfo.InvariantCulture,
        out parsedValue) ? parsedValue : value;
    }

    public void SetValue(string name, float value) {
      SetValue(name, value.ToString(CultureInfo.InvariantCulture));
    }

    public float GetValue(string name, float value) {
      string str;
      lock (sync) {
        if (!settings.TryGetValue(name, out str))
          return value;
      }
      float parsedValue;
      return float.TryParse(str, NumberStyles.Float,
        CultureInfo.InvariantCulture, out parsedValue) ? parsedValue : value;
    }

    public void SetValue(string name, bool value) {
      SetValue(name, value ? "true" : "false");
    }

    public bool GetValue(string name, bool value) {
      string str;
      lock (sync) {
        if (!settings.TryGetValue(name, out str))
          return value;
      }
      return str == "true";
    }

    public void SetValue(string name, Color color) {
      SetValue(name, color.ToArgb().ToString("X8"));
    }

    public Color GetValue(string name, Color value) {
      string str;
      lock (sync) {
        if (!settings.TryGetValue(name, out str))
          return value;
      }
      int parsedValue;
      return int.TryParse(str, NumberStyles.HexNumber,
        CultureInfo.InvariantCulture, out parsedValue)
        ? Color.FromArgb(parsedValue) : value;
    }
  }
}
