/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Generic;

namespace OpenHardwareMonitor.Hardware.Panels {

  /// <summary>The kinds of element a sensor panel can hold. Nothing else is accepted.</summary>
  public enum PanelElementType {
    /// <summary>A fixed text label.</summary>
    Text,
    /// <summary>A sensor reading: number and unit.</summary>
    Value,
    /// <summary>A segmented (or solid) meter between Min and Max.</summary>
    Bar,
    /// <summary>An arc meter with the reading in its middle.</summary>
    Gauge,
    /// <summary>A line of the last Seconds of readings.</summary>
    Graph,
    /// <summary>A PNG the user added (copied into the panel folder).</summary>
    Image,
    /// <summary>The time or date in a fixed format.</summary>
    Clock,
    /// <summary>A frame with an optional title, to group elements.</summary>
    Group
  }

  /// <summary>
  /// The sensor an element shows. <see cref="Id"/> (the sensor identifier,
  /// which a rename never changes) is tried first; when it is not found (the
  /// panel came from another PC, or the hardware order changed) the sensor
  /// with the same <see cref="Name"/> as its default name and the same type
  /// is used, then the <see cref="Alternatives"/> (for example the AMD name
  /// of a CPU temperature in a ready-made panel).
  /// </summary>
  public sealed class PanelSensorRef {
    public string? Id { get; set; }
    public string? Name { get; set; }
    public SensorType? Type { get; set; }
    public HardwareType? Hardware { get; set; }
    public List<string> Alternatives { get; set; } = new List<string>();

    public PanelSensorRef Clone() {
      return new PanelSensorRef {
        Id = Id, Name = Name, Type = Type, Hardware = Hardware,
        Alternatives = new List<string>(Alternatives)
      };
    }

    public override string ToString() {
      return Name ?? Id ?? "(no sensor)";
    }
  }

  /// <summary>
  /// A colour change at a value. Thresholds are checked in order and the
  /// last one that matches wins: <c>value &gt;= At</c>, or
  /// <c>value &lt;= At</c> when <see cref="Below"/> is set.
  /// </summary>
  public sealed class PanelThreshold {
    public float At { get; set; }
    public string Color { get; set; } = "@warm";
    public bool Below { get; set; }

    public PanelThreshold Clone() {
      return new PanelThreshold { At = At, Color = Color, Below = Below };
    }
  }

  /// <summary>One element on the canvas, in canvas pixels.</summary>
  public sealed class PanelElement {

    public PanelElementType Type { get; set; }
    /// <summary>Unique in the document; generated when missing.</summary>
    public string Id { get; set; } = "";
    public float X { get; set; }
    public float Y { get; set; }
    public float W { get; set; } = 160;
    public float H { get; set; } = 48;

    /// <summary>
    /// Label text, a value's caption-free prefix, a graph or gauge caption,
    /// a group title, or a clock's format (see <see cref="PanelClockFormat"/>).
    /// </summary>
    public string? Text { get; set; }

    public PanelSensorRef? Sensor { get; set; }
    /// <summary>Digits after the point, or -1 for the sensor type's usual number.</summary>
    public int Decimals { get; set; } = -1;
    /// <summary>"auto" (from the sensor type and the temperature unit), "none", or literal text.</summary>
    public string Unit { get; set; } = "auto";

    /// <summary>A font role (display, figure, caption, text, mono) or a family name.</summary>
    public string Font { get; set; } = "figure";
    public float FontSize { get; set; } = 24;
    public bool Bold { get; set; }
    /// <summary>left, center or right.</summary>
    public string Align { get; set; } = "left";

    /// <summary>Text, line or lit-segment colour: "#RRGGBB", "#AARRGGBB" or a role such as "@signal".</summary>
    public string Color { get; set; } = "@text";
    /// <summary>Fill behind the element (or a meter's unlit track); null for none.</summary>
    public string? Fill { get; set; }
    /// <summary>Hairline around the element; null for none.</summary>
    public string? Border { get; set; }

    public float Min { get; set; }
    public float Max { get; set; } = 100;
    /// <summary>History shown by a graph.</summary>
    public int Seconds { get; set; } = 60;
    /// <summary>Segments of a bar, 0 for a solid bar.</summary>
    public int Segments { get; set; } = 20;
    /// <summary>A bar fills upward instead of to the right.</summary>
    public bool Vertical { get; set; }
    /// <summary>Arc or line thickness in canvas pixels; 0 for the default.</summary>
    public float Thickness { get; set; }

    /// <summary>The image file name in the panel images folder.</summary>
    public string? Image { get; set; }

    public List<PanelThreshold> Thresholds { get; set; } = new List<PanelThreshold>();

    /// <summary>Hidden on the panel and in the preview (still listed in the designer).</summary>
    public bool Hidden { get; set; }
    /// <summary>Not moved by the mouse in the designer.</summary>
    public bool Locked { get; set; }

    public bool UsesSensor {
      get {
        return Type == PanelElementType.Value || Type == PanelElementType.Bar ||
          Type == PanelElementType.Gauge || Type == PanelElementType.Graph;
      }
    }

    public PanelElement Clone() {
      PanelElement copy = (PanelElement)MemberwiseClone();
      copy.Sensor = Sensor?.Clone();
      copy.Thresholds = new List<PanelThreshold>(Thresholds.Count);
      foreach (PanelThreshold t in Thresholds)
        copy.Thresholds.Add(t.Clone());
      return copy;
    }
  }

  /// <summary>
  /// A sensor panel: a fixed canvas for a small second screen and the
  /// elements on it. Saved as JSON in the panels folder (see
  /// <see cref="PanelJson"/>, <see cref="PanelStore"/>).
  /// </summary>
  public sealed class PanelDocument {

    public const int FormatVersion = 1;
    public const int MinCanvas = 64;
    public const int MaxCanvas = 7680;
    public const int MaxElements = 400;
    public const int MaxThresholds = 8;
    public const int MaxSeconds = 3600;

    public string Name { get; set; } = "Panel";
    public int Width { get; set; } = 1280;
    public int Height { get; set; } = 800;
    /// <summary>dark or light: what the colour roles (@text, @signal…) stand for.</summary>
    public string Palette { get; set; } = "dark";
    public string Background { get; set; } = "@background";
    /// <summary>An image file name in the panel images folder, stretched over the canvas.</summary>
    public string? BackgroundImage { get; set; }
    /// <summary>Snap grid of the designer, in canvas pixels.</summary>
    public int Grid { get; set; } = 8;

    public List<PanelElement> Elements { get; set; } = new List<PanelElement>();

    public bool IsDark {
      get { return !string.Equals(Palette, "light", StringComparison.OrdinalIgnoreCase); }
    }

    public PanelDocument Clone() {
      PanelDocument copy = (PanelDocument)MemberwiseClone();
      copy.Elements = new List<PanelElement>(Elements.Count);
      foreach (PanelElement e in Elements)
        copy.Elements.Add(e.Clone());
      return copy;
    }

    /// <summary>Gives every element without one (or with a duplicate) a unique id.</summary>
    public void EnsureIds() {
      HashSet<string> used = new HashSet<string>(StringComparer.Ordinal);
      int next = 1;
      foreach (PanelElement e in Elements) {
        if (string.IsNullOrEmpty(e.Id) || !used.Add(e.Id)) {
          string id;
          do {
            id = "e" + next.ToString(System.Globalization.CultureInfo.InvariantCulture);
            next++;
          } while (used.Contains(id));
          e.Id = id;
          used.Add(id);
        }
      }
    }

    /// <summary>A fresh id that no element uses.</summary>
    public string NewId() {
      HashSet<string> used = new HashSet<string>(StringComparer.Ordinal);
      foreach (PanelElement e in Elements)
        used.Add(e.Id);
      for (int i = Elements.Count + 1; ; i++) {
        string id = "e" + i.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (!used.Contains(id))
          return id;
      }
    }

    /// <summary>Every image file the document refers to.</summary>
    public IEnumerable<string> ImageNames() {
      if (!string.IsNullOrEmpty(BackgroundImage))
        yield return BackgroundImage!;
      foreach (PanelElement e in Elements)
        if (e.Type == PanelElementType.Image && !string.IsNullOrEmpty(e.Image))
          yield return e.Image!;
    }
  }
}
