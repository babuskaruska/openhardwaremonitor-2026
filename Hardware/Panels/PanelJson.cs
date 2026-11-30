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
using System.Text;
using System.Text.Json;

namespace OpenHardwareMonitor.Hardware.Panels {

  /// <summary>A panel file or package that cannot be used, with the reason in plain words.</summary>
  public sealed class PanelFormatException : Exception {
    public PanelFormatException(string message) : base(message) { }
    public PanelFormatException(string message, Exception inner) : base(message, inner) { }
  }

  /// <summary>
  /// The panel layout as JSON. A panel imported from somewhere else is read
  /// <em>strictly</em>: only the known element types and properties, finite
  /// numbers in range, short plain strings, safe image file names; anything
  /// else rejects the whole file. A panel from the user's own panels folder
  /// is read leniently, so a hand edit with a typo loses only that property.
  /// Nothing in a panel is ever run: there is no script, expression or link.
  /// </summary>
  public static class PanelJson {

    public const string FormatName = "ohm-bench-panel";
    public const int MaxJsonBytes = 1024 * 1024;
    public const int MaxStringLength = 256;
    public const int MaxNameLength = 80;

    private static readonly HashSet<string> DocumentProperties = new HashSet<string>(StringComparer.Ordinal) {
      "format", "version", "name", "width", "height", "palette", "background", "backgroundImage", "grid", "elements"
    };

    private static readonly HashSet<string> ElementProperties = new HashSet<string>(StringComparer.Ordinal) {
      "type", "id", "x", "y", "w", "h", "text", "sensor", "decimals", "unit", "font", "fontSize", "bold", "align",
      "color", "fill", "border", "min", "max", "seconds", "segments", "vertical", "thickness", "image", "thresholds",
      "hidden", "locked"
    };

    private static readonly HashSet<string> SensorProperties = new HashSet<string>(StringComparer.Ordinal) {
      "id", "name", "type", "hardware", "alternatives"
    };

    private static readonly HashSet<string> ThresholdProperties = new HashSet<string>(StringComparer.Ordinal) {
      "at", "color", "below"
    };

    private static readonly string[] Aligns = { "left", "center", "right" };

    // ---- Writing -----------------------------------------------------------------------

    public static byte[] Write(PanelDocument document) {
      using MemoryStream stream = new MemoryStream();
      using (Utf8JsonWriter w = new Utf8JsonWriter(stream, new JsonWriterOptions {
        Indented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
      })) {
        w.WriteStartObject();
        w.WriteString("format", FormatName);
        w.WriteNumber("version", PanelDocument.FormatVersion);
        w.WriteString("name", document.Name);
        w.WriteNumber("width", document.Width);
        w.WriteNumber("height", document.Height);
        w.WriteString("palette", document.IsDark ? "dark" : "light");
        w.WriteString("background", document.Background);
        if (!string.IsNullOrEmpty(document.BackgroundImage))
          w.WriteString("backgroundImage", document.BackgroundImage);
        w.WriteNumber("grid", document.Grid);
        w.WriteStartArray("elements");
        foreach (PanelElement e in document.Elements)
          WriteElement(w, e);
        w.WriteEndArray();
        w.WriteEndObject();
      }
      return stream.ToArray();
    }

    public static string WriteString(PanelDocument document) {
      return Encoding.UTF8.GetString(Write(document));
    }

    private static void WriteNumber(Utf8JsonWriter w, string name, float value) {
      w.WriteNumber(name, Math.Round((double)value, 3));
    }

    private static void WriteElement(Utf8JsonWriter w, PanelElement e) {
      w.WriteStartObject();
      w.WriteString("type", TypeName(e.Type));
      w.WriteString("id", e.Id);
      WriteNumber(w, "x", e.X);
      WriteNumber(w, "y", e.Y);
      WriteNumber(w, "w", e.W);
      WriteNumber(w, "h", e.H);
      if (e.Text != null)
        w.WriteString("text", e.Text);
      if (e.UsesSensor && e.Sensor != null) {
        w.WriteStartObject("sensor");
        if (e.Sensor.Id != null)
          w.WriteString("id", e.Sensor.Id);
        if (e.Sensor.Name != null)
          w.WriteString("name", e.Sensor.Name);
        if (e.Sensor.Type.HasValue)
          w.WriteString("type", e.Sensor.Type.Value.ToString());
        if (e.Sensor.Hardware.HasValue)
          w.WriteString("hardware", e.Sensor.Hardware.Value.ToString());
        if (e.Sensor.Alternatives.Count > 0) {
          w.WriteStartArray("alternatives");
          foreach (string a in e.Sensor.Alternatives)
            w.WriteStringValue(a);
          w.WriteEndArray();
        }
        w.WriteEndObject();
      }
      bool text = e.Type == PanelElementType.Text || e.Type == PanelElementType.Value ||
        e.Type == PanelElementType.Gauge || e.Type == PanelElementType.Clock || e.Type == PanelElementType.Group ||
        e.Type == PanelElementType.Graph;
      if (e.Type == PanelElementType.Value || e.Type == PanelElementType.Gauge) {
        w.WriteNumber("decimals", e.Decimals);
        w.WriteString("unit", e.Unit);
      }
      if (text) {
        w.WriteString("font", e.Font);
        WriteNumber(w, "fontSize", e.FontSize);
        if (e.Bold)
          w.WriteBoolean("bold", true);
        w.WriteString("align", e.Align);
      }
      if (e.Type != PanelElementType.Image)
        w.WriteString("color", e.Color);
      if (e.Fill != null)
        w.WriteString("fill", e.Fill);
      if (e.Border != null)
        w.WriteString("border", e.Border);
      if (e.Type == PanelElementType.Bar || e.Type == PanelElementType.Gauge || e.Type == PanelElementType.Graph) {
        WriteNumber(w, "min", e.Min);
        WriteNumber(w, "max", e.Max);
      }
      if (e.Type == PanelElementType.Graph)
        w.WriteNumber("seconds", e.Seconds);
      if (e.Type == PanelElementType.Bar) {
        w.WriteNumber("segments", e.Segments);
        if (e.Vertical)
          w.WriteBoolean("vertical", true);
      }
      if ((e.Type == PanelElementType.Gauge || e.Type == PanelElementType.Graph) && e.Thickness > 0)
        WriteNumber(w, "thickness", e.Thickness);
      if (e.Type == PanelElementType.Image && e.Image != null)
        w.WriteString("image", e.Image);
      if (e.UsesSensor && e.Thresholds.Count > 0) {
        w.WriteStartArray("thresholds");
        foreach (PanelThreshold t in e.Thresholds) {
          w.WriteStartObject();
          WriteNumber(w, "at", t.At);
          w.WriteString("color", t.Color);
          if (t.Below)
            w.WriteBoolean("below", true);
          w.WriteEndObject();
        }
        w.WriteEndArray();
      }
      if (e.Hidden)
        w.WriteBoolean("hidden", true);
      if (e.Locked)
        w.WriteBoolean("locked", true);
      w.WriteEndObject();
    }

    public static string TypeName(PanelElementType type) {
      return type.ToString().ToLowerInvariant();
    }

    public static bool TryParseType(string? name, out PanelElementType type) {
      type = PanelElementType.Text;
      if (string.IsNullOrEmpty(name))
        return false;
      // Exact lower-case names only: "Value", "1" or "value " are not types.
      foreach (PanelElementType t in Enum.GetValues<PanelElementType>()) {
        if (string.Equals(TypeName(t), name, StringComparison.Ordinal)) {
          type = t;
          return true;
        }
      }
      return false;
    }

    // ---- Reading -----------------------------------------------------------------------

    public static PanelDocument Read(string json, bool strict) {
      return Read(Encoding.UTF8.GetBytes(json), strict);
    }

    /// <summary>Reads a panel; throws <see cref="PanelFormatException"/> with the reason.</summary>
    public static PanelDocument Read(byte[] utf8, bool strict) {
      if (utf8.Length > MaxJsonBytes)
        throw new PanelFormatException("The panel layout is larger than " + (MaxJsonBytes / 1024) + " KB.");
      JsonDocument json;
      try {
        json = JsonDocument.Parse(utf8, new JsonDocumentOptions { MaxDepth = 16, CommentHandling =
          strict ? JsonCommentHandling.Disallow : JsonCommentHandling.Skip, AllowTrailingCommas = !strict });
      } catch (JsonException ex) {
        throw new PanelFormatException("The panel layout is not valid JSON: " + ex.Message, ex);
      }
      using (json) {
        return new Reader(strict).Document(json.RootElement);
      }
    }

    private sealed class Reader {

      private readonly bool strict;

      public Reader(bool strict) {
        this.strict = strict;
      }

      private void Problem(string message) {
        if (strict)
          throw new PanelFormatException(message);
      }

      public PanelDocument Document(JsonElement root) {
        if (root.ValueKind != JsonValueKind.Object)
          throw new PanelFormatException("The panel layout is not a JSON object.");
        PanelDocument d = new PanelDocument();
        if (root.TryGetProperty("format", out JsonElement format) &&
          (format.ValueKind != JsonValueKind.String || format.GetString() != FormatName))
          throw new PanelFormatException("This is not an OHM Bench panel.");
        if (strict && !root.TryGetProperty("format", out _))
          throw new PanelFormatException("This is not an OHM Bench panel (the format name is missing).");
        if (root.TryGetProperty("version", out JsonElement version)) {
          if (version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out int v) || v < 1)
            throw new PanelFormatException("The panel version is not valid.");
          if (v > PanelDocument.FormatVersion)
            throw new PanelFormatException("This panel was made by a newer version of OHM Bench.");
        }
        foreach (JsonProperty p in root.EnumerateObject()) {
          switch (p.Name) {
            case "format":
            case "version":
              break;
            case "name": {
              string? name = String(p, MaxNameLength);
              if (name != null && name.Trim().Length > 0)
                d.Name = name.Trim();
              break;
            }
            case "width": d.Width = Int(p, PanelDocument.MinCanvas, PanelDocument.MaxCanvas, d.Width); break;
            case "height": d.Height = Int(p, PanelDocument.MinCanvas, PanelDocument.MaxCanvas, d.Height); break;
            case "palette": {
              string? palette = String(p, 8);
              if (palette == "dark" || palette == "light")
                d.Palette = palette;
              else
                Problem("The palette must be dark or light.");
              break;
            }
            case "background": d.Background = Color(p) ?? d.Background; break;
            case "backgroundImage": d.BackgroundImage = ImageName(p); break;
            case "grid": d.Grid = Int(p, 1, 256, d.Grid); break;
            case "elements":
              if (p.Value.ValueKind != JsonValueKind.Array) {
                Problem("The elements must be a list.");
                break;
              }
              if (p.Value.GetArrayLength() > PanelDocument.MaxElements)
                throw new PanelFormatException("The panel has more than " + PanelDocument.MaxElements + " elements.");
              foreach (JsonElement item in p.Value.EnumerateArray()) {
                PanelElement? e = Element(item);
                if (e != null)
                  d.Elements.Add(e);
              }
              break;
            default:
              Problem("Unknown panel property \"" + Shorten(p.Name) + "\".");
              break;
          }
        }
        if (strict) {
          HashSet<string> ids = new HashSet<string>(StringComparer.Ordinal);
          foreach (PanelElement e in d.Elements)
            if (e.Id.Length > 0 && !ids.Add(e.Id))
              throw new PanelFormatException("Two elements have the id \"" + Shorten(e.Id) + "\".");
        }
        d.EnsureIds();
        return d;
      }

      private PanelElement? Element(JsonElement item) {
        if (item.ValueKind != JsonValueKind.Object) {
          Problem("An element is not a JSON object.");
          return null;
        }
        if (!item.TryGetProperty("type", out JsonElement typeValue) || typeValue.ValueKind != JsonValueKind.String ||
          !TryParseType(typeValue.GetString(), out PanelElementType type)) {
          string shown = typeValue.ValueKind == JsonValueKind.String ? typeValue.GetString() ?? "" : "(none)";
          Problem("Element type \"" + Shorten(shown) + "\" is not allowed. Allowed: text, value, bar, gauge, " +
            "graph, image, clock and group.");
          return null;
        }
        PanelElement e = new PanelElement { Type = type };
        if (type == PanelElementType.Clock)
          e.Text = "HH:mm";
        foreach (JsonProperty p in item.EnumerateObject()) {
          switch (p.Name) {
            case "type": break;
            case "id": {
              string? id = String(p, 40);
              if (id != null && IsSafeId(id))
                e.Id = id;
              else if (id != null)
                Problem("Element id \"" + Shorten(id) + "\" may only use letters, digits, - and _.");
              break;
            }
            case "x": e.X = Number(p, -PanelDocument.MaxCanvas, 2 * PanelDocument.MaxCanvas, e.X); break;
            case "y": e.Y = Number(p, -PanelDocument.MaxCanvas, 2 * PanelDocument.MaxCanvas, e.Y); break;
            case "w": e.W = Number(p, 1, PanelDocument.MaxCanvas, e.W); break;
            case "h": e.H = Number(p, 1, PanelDocument.MaxCanvas, e.H); break;
            case "text": e.Text = String(p, MaxStringLength) ?? e.Text; break;
            case "sensor": e.Sensor = Sensor(p.Value); break;
            case "decimals": e.Decimals = Int(p, -1, 3, e.Decimals); break;
            case "unit": e.Unit = String(p, 16) ?? e.Unit; break;
            case "font": {
              string? font = String(p, 64);
              if (font != null && font.Trim().Length > 0)
                e.Font = font.Trim();
              break;
            }
            case "fontSize": e.FontSize = Number(p, 4, 600, e.FontSize); break;
            case "bold": e.Bold = Bool(p, e.Bold); break;
            case "align": {
              string? align = String(p, 8);
              if (align != null && Array.IndexOf(Aligns, align) >= 0)
                e.Align = align;
              else
                Problem("Align must be left, center or right.");
              break;
            }
            case "color": e.Color = Color(p) ?? e.Color; break;
            case "fill": e.Fill = Color(p); break;
            case "border": e.Border = Color(p); break;
            case "min": e.Min = Number(p, -1e9f, 1e9f, e.Min); break;
            case "max": e.Max = Number(p, -1e9f, 1e9f, e.Max); break;
            case "seconds": e.Seconds = Int(p, 5, PanelDocument.MaxSeconds, e.Seconds); break;
            case "segments": e.Segments = Int(p, 0, 100, e.Segments); break;
            case "vertical": e.Vertical = Bool(p, e.Vertical); break;
            case "thickness": e.Thickness = Number(p, 0, 400, e.Thickness); break;
            case "image": e.Image = ImageName(p); break;
            case "thresholds": e.Thresholds = Thresholds(p.Value); break;
            case "hidden": e.Hidden = Bool(p, e.Hidden); break;
            case "locked": e.Locked = Bool(p, e.Locked); break;
            default:
              Problem("Unknown element property \"" + Shorten(p.Name) + "\".");
              break;
          }
        }
        if (type == PanelElementType.Clock && !PanelFormat.IsValidClockFormat(e.Text)) {
          Problem("The clock format \"" + Shorten(e.Text ?? "") + "\" is not valid.");
          e.Text = "HH:mm";
        }
        return e;
      }

      private PanelSensorRef? Sensor(JsonElement value) {
        if (value.ValueKind == JsonValueKind.Null)
          return null;
        if (value.ValueKind != JsonValueKind.Object) {
          Problem("A sensor must be a JSON object.");
          return null;
        }
        PanelSensorRef s = new PanelSensorRef();
        foreach (JsonProperty p in value.EnumerateObject()) {
          switch (p.Name) {
            case "id": {
              string? id = String(p, MaxStringLength);
              if (id != null && id.StartsWith("/", StringComparison.Ordinal) && id.IndexOf(' ') < 0)
                s.Id = id;
              else if (id != null)
                Problem("Sensor id \"" + Shorten(id) + "\" is not a sensor identifier.");
              break;
            }
            case "name": s.Name = String(p, MaxStringLength); break;
            case "type": {
              string? type = String(p, 32);
              if (type != null && Enum.TryParse(type, false, out SensorType t) && Enum.IsDefined(t) &&
                !char.IsDigit(type[0]))
                s.Type = t;
              else
                Problem("Sensor type \"" + Shorten(type ?? "") + "\" is unknown.");
              break;
            }
            case "hardware": {
              string? hardware = String(p, 32);
              if (hardware != null && Enum.TryParse(hardware, false, out HardwareType h) && Enum.IsDefined(h) &&
                !char.IsDigit(hardware[0]))
                s.Hardware = h;
              else
                Problem("Hardware type \"" + Shorten(hardware ?? "") + "\" is unknown.");
              break;
            }
            case "alternatives":
              if (p.Value.ValueKind != JsonValueKind.Array || p.Value.GetArrayLength() > 8) {
                Problem("Sensor alternatives must be a list of at most 8 names.");
                break;
              }
              foreach (JsonElement a in p.Value.EnumerateArray()) {
                string? name = a.ValueKind == JsonValueKind.String ? Checked(a.GetString(), MaxStringLength) : null;
                if (name != null)
                  s.Alternatives.Add(name);
                else
                  Problem("A sensor alternative is not a short text.");
              }
              break;
            default:
              Problem("Unknown sensor property \"" + Shorten(p.Name) + "\".");
              break;
          }
        }
        if (s.Id == null && s.Name == null) {
          Problem("A sensor needs an id or a name.");
          return null;
        }
        return s;
      }

      private List<PanelThreshold> Thresholds(JsonElement value) {
        List<PanelThreshold> list = new List<PanelThreshold>();
        if (value.ValueKind != JsonValueKind.Array) {
          Problem("Thresholds must be a list.");
          return list;
        }
        if (value.GetArrayLength() > PanelDocument.MaxThresholds) {
          Problem("An element has more than " + PanelDocument.MaxThresholds + " thresholds.");
          return list;
        }
        foreach (JsonElement item in value.EnumerateArray()) {
          if (item.ValueKind != JsonValueKind.Object) {
            Problem("A threshold must be a JSON object.");
            continue;
          }
          PanelThreshold t = new PanelThreshold();
          bool hasAt = false, hasColor = false;
          foreach (JsonProperty p in item.EnumerateObject()) {
            switch (p.Name) {
              case "at":
                if (p.Value.ValueKind == JsonValueKind.Number && p.Value.TryGetDouble(out double at) &&
                  double.IsFinite(at) && Math.Abs(at) <= 1e9) {
                  t.At = (float)at;
                  hasAt = true;
                } else {
                  Problem("A threshold value is not a number in range.");
                }
                break;
              case "color": {
                string? color = Color(p);
                if (color != null) {
                  t.Color = color;
                  hasColor = true;
                }
                break;
              }
              case "below": t.Below = Bool(p, false); break;
              default:
                Problem("Unknown threshold property \"" + Shorten(p.Name) + "\".");
                break;
            }
          }
          if (hasAt && hasColor)
            list.Add(t);
          else
            Problem("A threshold needs a value (at) and a colour.");
        }
        return list;
      }

      // ---- Values ----

      private string? Checked(string? s, int maxLength) {
        if (s == null)
          return null;
        if (s.Length > maxLength) {
          Problem("A text is longer than " + maxLength + " characters.");
          return strict ? null : s.Substring(0, maxLength);
        }
        foreach (char c in s) {
          if (char.IsControl(c) || c == (char)0x2028 || c == (char)0x2029 || (c >= (char)0x202A && c <= (char)0x202E) ||
            (c >= (char)0x2066 && c <= (char)0x2069)) {
            Problem("A text contains control characters.");
            return null;
          }
        }
        if (strict && LooksLikeMarkup(s))
          throw new PanelFormatException("A text in the panel looks like a script or markup, which panels never contain.");
        return s;
      }

      private string? String(JsonProperty p, int maxLength) {
        if (p.Value.ValueKind == JsonValueKind.Null)
          return null;
        if (p.Value.ValueKind != JsonValueKind.String) {
          Problem("\"" + p.Name + "\" must be a text.");
          return null;
        }
        return Checked(p.Value.GetString(), maxLength);
      }

      private string? Color(JsonProperty p) {
        string? s = String(p, 16);
        if (s == null)
          return null;
        if (!PanelColor.IsValid(s)) {
          Problem("\"" + Shorten(s) + "\" is not a colour.");
          return null;
        }
        return s.Trim();
      }

      private string? ImageName(JsonProperty p) {
        string? s = String(p, 96);
        if (s == null)
          return null;
        if (!PanelStore.IsSafeImageName(s)) {
          Problem("Image \"" + Shorten(s) + "\" is not a plain PNG file name.");
          return null;
        }
        return s;
      }

      private float Number(JsonProperty p, float min, float max, float fallback) {
        if (p.Value.ValueKind != JsonValueKind.Number || !p.Value.TryGetDouble(out double v) || !double.IsFinite(v)) {
          Problem("\"" + p.Name + "\" must be a number.");
          return fallback;
        }
        if (v < min || v > max) {
          Problem("\"" + p.Name + "\" is out of range (" + min.ToString(CultureInfo.InvariantCulture) + " to " +
            max.ToString(CultureInfo.InvariantCulture) + ").");
          return (float)Math.Clamp(v, min, max);
        }
        return (float)v;
      }

      private int Int(JsonProperty p, int min, int max, int fallback) {
        if (p.Value.ValueKind != JsonValueKind.Number || !p.Value.TryGetDouble(out double v) || !double.IsFinite(v) ||
          v != Math.Floor(v)) {
          Problem("\"" + p.Name + "\" must be a whole number.");
          return fallback;
        }
        if (v < min || v > max) {
          Problem("\"" + p.Name + "\" is out of range (" + min + " to " + max + ").");
          return (int)Math.Clamp(v, min, max);
        }
        return (int)v;
      }

      private bool Bool(JsonProperty p, bool fallback) {
        if (p.Value.ValueKind == JsonValueKind.True)
          return true;
        if (p.Value.ValueKind == JsonValueKind.False)
          return false;
        Problem("\"" + p.Name + "\" must be true or false.");
        return fallback;
      }
    }

    private static bool IsSafeId(string id) {
      if (id.Length == 0)
        return false;
      foreach (char c in id)
        if (!(c < 128 && (char.IsLetterOrDigit(c) || c == '-' || c == '_')))
          return false;
      return true;
    }

    /// <summary>Script or markup, which an imported panel never needs.</summary>
    internal static bool LooksLikeMarkup(string s) {
      string lower = s.ToLowerInvariant();
      if (lower.Contains("javascript:") || lower.Contains("vbscript:") || lower.Contains("data:text/html"))
        return true;
      for (int i = 0; i + 1 < lower.Length; i++) {
        if (lower[i] == '<' && (char.IsLetter(lower[i + 1]) || lower[i + 1] == '/' || lower[i + 1] == '!' ||
          lower[i + 1] == '?'))
          return true;
      }
      return false;
    }

    private static string Shorten(string s) {
      StringBuilder b = new StringBuilder();
      foreach (char c in s) {
        if (b.Length >= 40) {
          b.Append('…');
          break;
        }
        b.Append(char.IsControl(c) ? '?' : c);
      }
      return b.ToString();
    }
  }
}
