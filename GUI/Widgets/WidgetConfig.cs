/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using OpenHardwareMonitor.Hardware;

namespace OpenHardwareMonitor.GUI.Widgets {

  /// <summary>What a desktop widget shows.</summary>
  public enum WidgetKind { Cpu, Gpu, Memory, Disk, Network, Power, Custom }

  public enum WidgetSize { Compact, Normal, Large }

  /// <summary>Auto follows the theme of the application.</summary>
  public enum WidgetTheme { Auto, Dark, Light }

  /// <summary>Desktop: under every normal window, like part of the wallpaper. OnTop: above them.</summary>
  public enum WidgetLayer { Desktop, OnTop }

  /// <summary>
  /// One desktop widget as the user set it up. Positions are kept per monitor
  /// configuration (see <see cref="MonitorLayout.Key"/>), in physical pixels
  /// of the virtual screen, so docking a laptop and undocking it again puts
  /// every widget back where it was on each setup.
  /// </summary>
  public sealed class WidgetConfig {

    public const int MinOpacity = 20;
    public const int MaxSensors = 24;

    public int Id { get; set; }
    public WidgetKind Kind { get; set; }
    public WidgetSize Size { get; set; } = WidgetSize.Normal;
    public WidgetTheme Theme { get; set; } = WidgetTheme.Auto;
    public WidgetLayer Layer { get; set; } = WidgetLayer.Desktop;

    private int opacity = 100;

    /// <summary>Percent, <see cref="MinOpacity"/> to 100.</summary>
    public int Opacity {
      get { return opacity; }
      set { opacity = Math.Max(MinOpacity, Math.Min(100, value)); }
    }

    /// <summary>No card behind the readings, only the text on the wallpaper.</summary>
    public bool Transparent { get; set; }

    /// <summary>The widget cannot be dragged (it still takes clicks, unlike click-through).</summary>
    public bool Locked { get; set; }

    /// <summary>The hardware identifier to show, or null for the first one of the kind.</summary>
    public string? Hardware { get; set; }

    /// <summary>For <see cref="WidgetKind.Custom"/>: sensor identifiers, in the order chosen.</summary>
    public List<string> Sensors { get; } = new List<string>();

    /// <summary>For <see cref="WidgetKind.Custom"/>: a caption above each device's sensors.</summary>
    public bool HardwareNames { get; set; } = true;

    /// <summary>Monitor configuration key to top-left corner.</summary>
    public Dictionary<string, Point> Positions { get; } = new Dictionary<string, Point>(StringComparer.Ordinal);

    /// <summary>Where it was last placed on any configuration; the fallback for a new one.</summary>
    public Point? LastPosition { get; set; }

    public static string KindName(WidgetKind kind) {
      switch (kind) {
        case WidgetKind.Cpu: return Tr("Processor");
        case WidgetKind.Gpu: return Tr("Graphics");
        case WidgetKind.Memory: return Tr("Memory");
        case WidgetKind.Disk: return Tr("Drive");
        case WidgetKind.Network: return Tr("Network");
        case WidgetKind.Power: return Tr("PC power and cost");
        default: return Tr("Sensors");
      }
    }

    /// <summary>The caption code in the hairline box, as on the overview.</summary>
    public static string Badge(WidgetKind kind) {
      switch (kind) {
        case WidgetKind.Cpu: return "CPU";
        case WidgetKind.Gpu: return "GPU";
        case WidgetKind.Memory: return "RAM";
        case WidgetKind.Disk: return "SSD";
        case WidgetKind.Network: return "NET";
        case WidgetKind.Power: return "PWR";
        default: return "SEN";
      }
    }

    public static string SizeName(WidgetSize size) {
      return size == WidgetSize.Compact ? Tr("Compact") : size == WidgetSize.Large ? Tr("Large") : Tr("Normal");
    }

    public static string ThemeName(WidgetTheme theme) {
      return theme == WidgetTheme.Dark ? Tr("Dark") : theme == WidgetTheme.Light ? Tr("Light") : Tr("Auto");
    }

    /// <summary>"Compact · dark · on top · 80 %", for the list in Settings.</summary>
    public string Summary() {
      string text = SizeName(Size) + "  ·  " + ThemeName(Theme).ToLowerInvariant() +
        (Transparent ? Tr(", no background") : "") + "  ·  " +
        (Layer == WidgetLayer.OnTop ? Tr("on top of windows") : Tr("on the desktop"));
      if (Opacity < 100)
        text += "  ·  " + Opacity.ToString(CultureInfo.CurrentCulture) + " %";
      if (Locked)
        text += "  ·  " + Tr("locked");
      if (Kind == WidgetKind.Custom)
        text += "  ·  " + TrN(Sensors.Count, "{0} sensor", "{0} sensors");
      return text;
    }
  }

  /// <summary>
  /// Reads and writes the widgets in the settings file as flat keys
  /// ("widgets.3.size" = "Compact"), so the file stays readable and the
  /// integration and backup code needs nothing new. The master switch keeps
  /// the key of the old gadget ("gadgetMenuItem").
  /// </summary>
  public static class WidgetStore {

    public const string IdsKey = "widgets.ids";
    public const string NextIdKey = "widgets.nextId";
    public const string ClickThroughKey = "widgets.clickThrough";
    public const string SnapKey = "widgets.snap";
    public const string HideFullScreenKey = "widgets.hideFullScreen";
    public const string MigratedKey = "widgets.migrated";
    /// <summary>The master switch, shared with the gadget of versions before 1.3.</summary>
    public const string VisibleKey = "gadgetMenuItem";

    public const int MaxWidgets = 12;

    private static string Key(int id, string name) {
      return "widgets." + id.ToString(CultureInfo.InvariantCulture) + "." + name;
    }

    private static string PositionPrefix(int id) {
      return Key(id, "pos.");
    }

    public static List<WidgetConfig> Load(ISettings settings, IEnumerable<string> names) {
      List<WidgetConfig> widgets = new List<WidgetConfig>();
      HashSet<int> seen = new HashSet<int>();
      foreach (string part in settings.GetValue(IdsKey, "").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries)) {
        if (!int.TryParse(part, NumberStyles.Integer, CultureInfo.InvariantCulture, out int id) || id <= 0 ||
          !seen.Add(id) || widgets.Count >= MaxWidgets)
          continue;
        WidgetConfig? config = LoadOne(settings, id);
        if (config != null)
          widgets.Add(config);
      }
      if (widgets.Count > 0) {
        Dictionary<int, WidgetConfig> byId = new Dictionary<int, WidgetConfig>();
        foreach (WidgetConfig config in widgets)
          byId[config.Id] = config;
        foreach (string name in names) {
          // widgets.<id>.pos.<layout>
          if (!name.StartsWith("widgets.", StringComparison.Ordinal))
            continue;
          int dot = name.IndexOf('.', 8);
          if (dot < 0 || !int.TryParse(name.Substring(8, dot - 8), NumberStyles.Integer, CultureInfo.InvariantCulture,
            out int id) || !byId.TryGetValue(id, out WidgetConfig? config))
            continue;
          string prefix = PositionPrefix(id);
          if (!name.StartsWith(prefix, StringComparison.Ordinal) || name.Length == prefix.Length)
            continue;
          if (TryParsePoint(settings.GetValue(name, ""), out Point point))
            config.Positions[name.Substring(prefix.Length)] = point;
        }
      }
      return widgets;
    }

    private static WidgetConfig? LoadOne(ISettings settings, int id) {
      if (!Enum.TryParse(settings.GetValue(Key(id, "kind"), ""), true, out WidgetKind kind) ||
        !Enum.IsDefined(typeof(WidgetKind), kind))
        return null;
      WidgetConfig config = new WidgetConfig { Id = id, Kind = kind };
      config.Size = ParseEnum(settings.GetValue(Key(id, "size"), ""), WidgetSize.Normal);
      config.Theme = ParseEnum(settings.GetValue(Key(id, "theme"), ""), WidgetTheme.Auto);
      config.Layer = ParseEnum(settings.GetValue(Key(id, "layer"), ""), WidgetLayer.Desktop);
      if (int.TryParse(settings.GetValue(Key(id, "opacity"), "100"), NumberStyles.Integer,
        CultureInfo.InvariantCulture, out int opacity))
        config.Opacity = opacity;
      config.Transparent = settings.GetValue(Key(id, "transparent"), "false") == "true";
      config.Locked = settings.GetValue(Key(id, "locked"), "false") == "true";
      config.HardwareNames = settings.GetValue(Key(id, "names"), "true") != "false";
      string hardware = settings.GetValue(Key(id, "hardware"), "");
      config.Hardware = hardware.Length > 0 ? hardware : null;
      foreach (string sensor in settings.GetValue(Key(id, "sensors"), "").Split(new[] { ' ' },
        StringSplitOptions.RemoveEmptyEntries)) {
        if (config.Sensors.Count < WidgetConfig.MaxSensors && !config.Sensors.Contains(sensor))
          config.Sensors.Add(sensor);
      }
      if (TryParsePoint(settings.GetValue(Key(id, "position"), ""), out Point last))
        config.LastPosition = last;
      return config;
    }

    private static T ParseEnum<T>(string text, T fallback) where T : struct, Enum {
      return Enum.TryParse(text, true, out T value) && Enum.IsDefined(typeof(T), value) ? value : fallback;
    }

    /// <summary>Writes every key of one widget (positions included).</summary>
    public static void Save(ISettings settings, WidgetConfig config) {
      int id = config.Id;
      settings.SetValue(Key(id, "kind"), config.Kind.ToString());
      settings.SetValue(Key(id, "size"), config.Size.ToString());
      settings.SetValue(Key(id, "theme"), config.Theme.ToString());
      settings.SetValue(Key(id, "layer"), config.Layer.ToString());
      settings.SetValue(Key(id, "opacity"), config.Opacity.ToString(CultureInfo.InvariantCulture));
      settings.SetValue(Key(id, "transparent"), config.Transparent ? "true" : "false");
      settings.SetValue(Key(id, "locked"), config.Locked ? "true" : "false");
      if (config.Hardware != null)
        settings.SetValue(Key(id, "hardware"), config.Hardware);
      else
        settings.Remove(Key(id, "hardware"));
      if (config.Kind == WidgetKind.Custom) {
        settings.SetValue(Key(id, "sensors"), string.Join(" ", config.Sensors));
        settings.SetValue(Key(id, "names"), config.HardwareNames ? "true" : "false");
      }
      foreach (KeyValuePair<string, Point> position in config.Positions)
        settings.SetValue(PositionPrefix(id) + position.Key, FormatPoint(position.Value));
      if (config.LastPosition.HasValue)
        settings.SetValue(Key(id, "position"), FormatPoint(config.LastPosition.Value));
    }

    /// <summary>Remembers where a widget sits on the current monitor configuration.</summary>
    public static void SavePosition(ISettings settings, WidgetConfig config, string layoutKey, Point position) {
      config.Positions[layoutKey] = position;
      config.LastPosition = position;
      settings.SetValue(PositionPrefix(config.Id) + layoutKey, FormatPoint(position));
      settings.SetValue(Key(config.Id, "position"), FormatPoint(position));
    }

    public static void SaveList(ISettings settings, IEnumerable<WidgetConfig> widgets) {
      List<string> ids = new List<string>();
      foreach (WidgetConfig config in widgets)
        ids.Add(config.Id.ToString(CultureInfo.InvariantCulture));
      settings.SetValue(IdsKey, string.Join(" ", ids));
    }

    /// <summary>Removes every key of a widget.</summary>
    public static void Delete(ISettings settings, WidgetConfig config, IEnumerable<string> names) {
      string prefix = "widgets." + config.Id.ToString(CultureInfo.InvariantCulture) + ".";
      List<string> doomed = new List<string>();
      foreach (string name in names)
        if (name.StartsWith(prefix, StringComparison.Ordinal))
          doomed.Add(name);
      foreach (string name in doomed)
        settings.Remove(name);
    }

    /// <summary>A new id, never reused, so stale keys of a deleted widget cannot leak into a new one.</summary>
    public static int NextId(ISettings settings, IEnumerable<WidgetConfig> existing) {
      int next = 1;
      if (int.TryParse(settings.GetValue(NextIdKey, "1"), NumberStyles.Integer, CultureInfo.InvariantCulture,
        out int stored))
        next = Math.Max(1, stored);
      foreach (WidgetConfig config in existing)
        next = Math.Max(next, config.Id + 1);
      settings.SetValue(NextIdKey, (next + 1).ToString(CultureInfo.InvariantCulture));
      return next;
    }

    /// <summary>
    /// Turns the desktop gadget of versions before 1.3 into a Sensors widget
    /// with the same sensors, place, opacity, layer and lock, once. The old
    /// keys are left in place, so going back to an older version (the
    /// updater can roll back) still finds its gadget. Returns the new widget,
    /// or null when there was nothing to migrate or it ran before.
    /// </summary>
    public static WidgetConfig? MigrateLegacyGadget(ISettings settings, IEnumerable<string> names, string layoutKey) {
      if (settings.Contains(MigratedKey))
        return null;
      settings.SetValue(MigratedKey, "1");
      if (settings.Contains(IdsKey))
        return null;

      const string suffix = "/gadget";
      List<string> sensors = new List<string>();
      foreach (string name in names) {
        if (name.Length > suffix.Length && name.EndsWith(suffix, StringComparison.Ordinal) &&
          name[0] == '/' && settings.GetValue(name, "false") == "true") {
          string sensor = name.Substring(0, name.Length - suffix.Length);
          if (!sensors.Contains(sensor) && sensors.Count < WidgetConfig.MaxSensors)
            sensors.Add(sensor);
        }
      }
      sensors.Sort(StringComparer.Ordinal);
      bool shown = settings.GetValue(VisibleKey, "false") == "true";
      bool placed = settings.Contains("sensorGadget.Location.X");
      if (sensors.Count == 0 && !shown && !placed)
        return null;

      WidgetConfig config = new WidgetConfig { Id = NextId(settings, Array.Empty<WidgetConfig>()), Kind = WidgetKind.Custom };
      config.Sensors.AddRange(sensors);
      // The old gadget was always graphite.
      config.Theme = WidgetTheme.Dark;
      float fontSize = ReadFloat(settings, "sensorGadget.FontSize", 7.5f);
      config.Size = fontSize < 7f ? WidgetSize.Compact : fontSize < 8.5f ? WidgetSize.Normal : WidgetSize.Large;
      config.Layer = settings.GetValue("sensorGadget.AlwaysOnTop", "false") == "true"
        ? WidgetLayer.OnTop : WidgetLayer.Desktop;
      config.Locked = settings.GetValue("sensorGadget.LockPositionAndSize", "false") == "true";
      config.HardwareNames = settings.GetValue("sensorGadget.Hardwarenames", "true") != "false";
      int alpha = (int)ReadFloat(settings, "sensorGadget.Opacity", 255);
      config.Opacity = (int)Math.Round(Math.Max(0, Math.Min(255, alpha)) * 100 / 255.0);
      if (placed) {
        Point position = new Point((int)ReadFloat(settings, "sensorGadget.Location.X", 100),
          (int)ReadFloat(settings, "sensorGadget.Location.Y", 100));
        config.Positions[layoutKey] = position;
        config.LastPosition = position;
      }
      Save(settings, config);
      SaveList(settings, new[] { config });
      return config;
    }

    private static float ReadFloat(ISettings settings, string name, float fallback) {
      return float.TryParse(settings.GetValue(name, ""), NumberStyles.Float, CultureInfo.InvariantCulture,
        out float value) ? value : fallback;
    }

    internal static string FormatPoint(Point point) {
      return point.X.ToString(CultureInfo.InvariantCulture) + "," + point.Y.ToString(CultureInfo.InvariantCulture);
    }

    internal static bool TryParsePoint(string text, out Point point) {
      point = Point.Empty;
      int comma = text.IndexOf(',');
      if (comma <= 0)
        return false;
      if (!int.TryParse(text.Substring(0, comma), NumberStyles.Integer, CultureInfo.InvariantCulture, out int x) ||
        !int.TryParse(text.Substring(comma + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out int y))
        return false;
      point = new Point(x, y);
      return true;
    }
  }
}
