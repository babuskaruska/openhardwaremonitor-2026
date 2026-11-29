/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Globalization;
using System.IO;
using System.Text.Json;

namespace OpenHardwareMonitor.Hardware.Health {

  /// <summary>
  /// What the small history files of drive wear, network usage and the
  /// throttling log share: atomic writes with a ".bak" of the previous save,
  /// reading with a fallback to that backup, moving a damaged or newer file
  /// aside instead of overwriting it, compact JSON helpers and local dates.
  /// </summary>
  internal static class HealthFile {

    /// <summary>Thrown by a parser for a file that is damaged or not of its kind.</summary>
    public sealed class CorruptException : Exception {
      public CorruptException(string message) : base(message) { }
    }

    /// <summary>Thrown by a parser for a file written by a newer version.</summary>
    public sealed class NewerVersionException : Exception {
      public NewerVersionException(int version) : base("The file was written by a newer version (format " +
        version.ToString(CultureInfo.InvariantCulture) + ").") {
        Version = version;
      }

      public int Version { get; }
    }

    /// <summary>Writes atomically: a temporary file, then a replace that keeps the old file as ".bak".</summary>
    public static void Write(string path, byte[] data) {
      CoolingStore.WriteFile(path, data);
    }

    /// <summary>
    /// Reads and parses <paramref name="path"/>, falling back to its ".bak".
    /// Returns null when the file does not exist or neither copy could be
    /// read; <paramref name="problem"/> then says what happened in a sentence.
    /// </summary>
    public static T? Read<T>(string path, string what, Func<byte[], T> parse, out string? problem) where T : class {
      problem = null;
      if (!File.Exists(path))
        return null;
      T? loaded = TryRead(path, what, parse, out problem);
      if (loaded == null && File.Exists(path + ".bak")) {
        loaded = TryRead(path + ".bak", what, parse, out string? backupProblem);
        if (loaded != null)
          problem += " The previous save was restored.";
        else if (backupProblem != null)
          problem += " The backup could not be read either.";
      }
      return loaded;
    }

    private static T? TryRead<T>(string path, string what, Func<byte[], T> parse, out string? problem) where T : class {
      problem = null;
      byte[] data;
      try {
        data = File.ReadAllBytes(path);
      } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
        problem = "The " + what + " could not be read: " + ex.Message;
        return null;
      }
      try {
        return parse(data);
      } catch (NewerVersionException ex) {
        problem = ex.Message + " It was kept as " + MoveAside(path, ".v" +
          ex.Version.ToString(CultureInfo.InvariantCulture)) + "; recording starts over.";
      } catch (CorruptException ex) {
        problem = ex.Message + " It was kept as " + MoveAside(path, ".corrupt-" +
          DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)) + "; recording starts over.";
      }
      return null;
    }

    private static string MoveAside(string path, string suffix) {
      string directory = Path.GetDirectoryName(path) ?? "";
      string name = Path.GetFileName(path);
      if (name.EndsWith(".bak", StringComparison.OrdinalIgnoreCase))
        name = name.Substring(0, name.Length - 4);
      string target = Path.Combine(directory, Path.GetFileNameWithoutExtension(name) + suffix + ".json");
      try {
        File.Move(path, target, true);
        return Path.GetFileName(target);
      } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
        return Path.GetFileName(path);
      }
    }

    /// <summary>
    /// Parses the JSON document and checks its "format" and "version";
    /// hands the root to <paramref name="read"/>, turning its failures into
    /// <see cref="CorruptException"/>.
    /// </summary>
    public static T Parse<T>(byte[] data, string format, int maxVersion, Func<JsonElement, int, T> read) {
      JsonDocument document;
      try {
        document = JsonDocument.Parse(data, new JsonDocumentOptions { MaxDepth = 16 });
      } catch (JsonException ex) {
        throw new CorruptException("The file is damaged: " + ex.Message);
      }
      using (document) {
        JsonElement root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object || ReadString(root, "format") != format)
          throw new CorruptException("Not a " + format + " file.");
        int version = ReadInt(root, "version");
        if (version > maxVersion)
          throw new NewerVersionException(version);
        if (version < 1)
          throw new CorruptException("Unknown format version.");
        try {
          return read(root, version);
        } catch (Exception ex) when (ex is InvalidOperationException || ex is System.Collections.Generic.KeyNotFoundException ||
          ex is ArgumentException || ex is OverflowException || ex is FormatException ||
          ex is IndexOutOfRangeException) {
          throw new CorruptException("The file is damaged: " + ex.Message);
        }
      }
    }

    // ---- JSON helpers -------------------------------------------------------------

    public static string? ReadString(JsonElement parent, string name) {
      return parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(name, out JsonElement e) &&
        e.ValueKind == JsonValueKind.String ? e.GetString() : null;
    }

    public static int ReadInt(JsonElement parent, string name) {
      return parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(name, out JsonElement e) &&
        e.ValueKind == JsonValueKind.Number && e.TryGetInt32(out int value) ? value : 0;
    }

    public static double ReadDouble(JsonElement parent, string name) {
      return parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(name, out JsonElement e)
        ? Number(e) : double.NaN;
    }

    /// <summary>A number, or NaN for null or anything else.</summary>
    public static double Number(JsonElement e) {
      return e.ValueKind == JsonValueKind.Number && e.TryGetDouble(out double value) &&
        !double.IsInfinity(value) ? value : double.NaN;
    }

    /// <summary>The <paramref name="i"/>-th number of an array, NaN when missing or null.</summary>
    public static double At(JsonElement array, int i) {
      return i < array.GetArrayLength() ? Number(array[i]) : double.NaN;
    }

    public static DateTime? ParseDate(string? text) {
      return text != null && DateTime.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture,
        DateTimeStyles.None, out DateTime value) ? value : (DateTime?)null;
    }

    public static DateTime? ReadDate(JsonElement parent, string name) {
      return ParseDate(ReadString(parent, name));
    }

    public static DateTime? ParseUtc(string? text) {
      return text != null && DateTime.TryParseExact(text, "yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture,
        DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out DateTime value)
        ? DateTime.SpecifyKind(value, DateTimeKind.Utc) : (DateTime?)null;
    }

    public static DateTime? ReadUtc(JsonElement parent, string name) {
      return ParseUtc(ReadString(parent, name));
    }

    public static string Utc(DateTime value) {
      return DateTime.SpecifyKind(value, DateTimeKind.Utc).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'",
        CultureInfo.InvariantCulture);
    }

    public static string Date(DateTime value) {
      return value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    }

    /// <summary>A number rounded to <paramref name="digits"/>, or null for NaN.</summary>
    public static void WriteNumber(Utf8JsonWriter w, double value, int digits) {
      if (double.IsNaN(value) || double.IsInfinity(value))
        w.WriteNullValue();
      else
        w.WriteNumberValue(Math.Round(value, digits));
    }

    public static void WriteNumber(Utf8JsonWriter w, string name, double value, int digits) {
      w.WritePropertyName(name);
      WriteNumber(w, value, digits);
    }

    // ---- calendar -----------------------------------------------------------------

    /// <summary>The local date of a UTC moment.</summary>
    public static DateTime LocalDate(DateTime utc, TimeZoneInfo zone) {
      return TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), zone).Date;
    }

    /// <summary>The local time of a UTC moment.</summary>
    public static DateTime LocalTime(DateTime utc, TimeZoneInfo zone) {
      return TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), zone);
    }

    /// <summary>The UTC moment a local date starts (skipping a time that does not exist).</summary>
    public static DateTime StartOfDayUtc(DateTime localDate, TimeZoneInfo zone) {
      DateTime t = DateTime.SpecifyKind(localDate.Date, DateTimeKind.Unspecified);
      for (int i = 0; i < 6 && zone.IsInvalidTime(t); i++)
        t = t.AddMinutes(30);
      try {
        return TimeZoneInfo.ConvertTimeToUtc(t, zone);
      } catch (ArgumentException) {
        return DateTime.SpecifyKind(t, DateTimeKind.Utc);
      }
    }
  }
}
