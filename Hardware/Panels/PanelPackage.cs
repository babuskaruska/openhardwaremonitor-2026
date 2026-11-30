/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;

namespace OpenHardwareMonitor.Hardware.Panels {

  /// <summary>A PNG checked by its header, without decoding it.</summary>
  public static class PanelImage {

    public const int MaxBytes = 8 * 1024 * 1024;
    public const int MaxSide = 4096;

    private static readonly byte[] Signature = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };

    /// <summary>
    /// Null when <paramref name="data"/> is a PNG within the limits, else the
    /// reason. Only PNG is accepted: no SVG (which can hold script), no other
    /// format that would need another decoder.
    /// </summary>
    public static string? Check(byte[] data, out int width, out int height) {
      width = height = 0;
      if (data.Length > MaxBytes)
        return "The image is larger than " + (MaxBytes / (1024 * 1024)) + " MB.";
      if (data.Length < 33)
        return "The file is not a PNG image.";
      for (int i = 0; i < Signature.Length; i++)
        if (data[i] != Signature[i])
          return "The file is not a PNG image.";
      // The first chunk must be IHDR, 13 bytes long.
      if (BigEndian(data, 8) != 13 || data[12] != 'I' || data[13] != 'H' || data[14] != 'D' || data[15] != 'R')
        return "The PNG image is damaged.";
      long w = BigEndian(data, 16), h = BigEndian(data, 20);
      if (w <= 0 || h <= 0)
        return "The PNG image is damaged.";
      if (w > MaxSide || h > MaxSide)
        return "The image is larger than " + MaxSide + " × " + MaxSide + " pixels.";
      width = (int)w;
      height = (int)h;
      return null;
    }

    private static long BigEndian(byte[] d, int offset) {
      return ((long)d[offset] << 24) | ((long)d[offset + 1] << 16) | ((long)d[offset + 2] << 8) | d[offset + 3];
    }
  }

  /// <summary>A panel read from a package: the layout and the images it uses.</summary>
  public sealed class PanelPackageContent {
    public PanelPackageContent(PanelDocument document, Dictionary<string, byte[]> images) {
      Document = document;
      Images = images;
    }

    public PanelDocument Document { get; }
    /// <summary>By the file name the layout uses, case-insensitive.</summary>
    public Dictionary<string, byte[]> Images { get; }
  }

  /// <summary>
  /// The .ohmpanel file: a zip with panel.json and the PNG images it uses
  /// under images/. Reading one is strict: only those entries, plain file
  /// names (no folders, no "..", no drive or absolute paths, so nothing can
  /// be written outside the panels folder), size limits checked on the bytes
  /// actually read (a zip can lie about sizes), PNG signatures, and the
  /// layout read with <see cref="PanelJson"/> in strict mode.
  /// </summary>
  public static class PanelPackage {

    public const string Extension = ".ohmpanel";
    public const string LayoutEntry = "panel.json";
    public const string ImagesPrefix = "images/";
    public const long MaxPackageBytes = 32L * 1024 * 1024;
    public const int MaxEntries = 64;
    public const long MaxTotalBytes = 64L * 1024 * 1024;
    /// <summary>A higher ratio of unpacked to packed size is treated as a zip bomb.</summary>
    public const int MaxRatio = 200;

    /// <summary>Writes the package. <paramref name="readImage"/> returns an image's bytes, or null when missing.</summary>
    public static void Write(PanelDocument document, Func<string, byte[]?> readImage, Stream output) {
      using ZipArchive zip = new ZipArchive(output, ZipArchiveMode.Create, true);
      ZipArchiveEntry layout = zip.CreateEntry(LayoutEntry, CompressionLevel.Optimal);
      using (Stream s = layout.Open()) {
        byte[] json = PanelJson.Write(document);
        s.Write(json, 0, json.Length);
      }
      HashSet<string> written = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
      foreach (string name in document.ImageNames()) {
        if (!PanelStore.IsSafeImageName(name) || !written.Add(name))
          continue;
        byte[]? data = readImage(name);
        if (data == null)
          continue;
        // PNG is already compressed.
        ZipArchiveEntry entry = zip.CreateEntry(ImagesPrefix + name, CompressionLevel.NoCompression);
        using Stream s = entry.Open();
        s.Write(data, 0, data.Length);
      }
    }

    public static PanelPackageContent Read(string path) {
      FileInfo info = new FileInfo(path);
      if (!info.Exists)
        throw new PanelFormatException("The file does not exist.");
      if (info.Length > MaxPackageBytes)
        throw new PanelFormatException("The panel file is larger than " + (MaxPackageBytes / (1024 * 1024)) + " MB.");
      using FileStream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
      return Read(stream);
    }

    /// <summary>Reads and checks a package; throws <see cref="PanelFormatException"/> with the reason.</summary>
    public static PanelPackageContent Read(Stream input) {
      if (input.CanSeek && input.Length - input.Position > MaxPackageBytes)
        throw new PanelFormatException("The panel file is larger than " + (MaxPackageBytes / (1024 * 1024)) + " MB.");
      try {
        using ZipArchive zip = new ZipArchive(input, ZipArchiveMode.Read, true);
        if (zip.Entries.Count > MaxEntries)
          throw new PanelFormatException("The panel file has more than " + MaxEntries + " entries.");
        byte[]? layout = null;
        Dictionary<string, byte[]> images = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long total = 0;
        foreach (ZipArchiveEntry entry in zip.Entries) {
          string name = entry.FullName;
          if (!seen.Add(name))
            throw new PanelFormatException("The panel file has the entry \"" + Short(name) + "\" twice.");
          if (name == ImagesPrefix || name == "images")
            continue; // the folder entry some zip tools write
          if (!IsAllowedEntry(name))
            throw new PanelFormatException("The panel file contains \"" + Short(name) + "\", which a panel never " +
              "contains. Only panel.json and PNG images under images/ are allowed.");
          long limit = name == LayoutEntry ? PanelJson.MaxJsonBytes : PanelImage.MaxBytes;
          if (entry.Length > limit)
            throw new PanelFormatException("\"" + Short(name) + "\" is too large.");
          if (entry.CompressedLength > 0 && entry.Length / entry.CompressedLength > MaxRatio)
            throw new PanelFormatException("\"" + Short(name) + "\" is compressed suspiciously well (a zip bomb?).");
          byte[] data = ReadBounded(entry, limit, name);
          total += data.Length;
          if (total > MaxTotalBytes)
            throw new PanelFormatException("The panel file unpacks to more than " +
              (MaxTotalBytes / (1024 * 1024)) + " MB.");
          if (name == LayoutEntry) {
            layout = data;
          } else {
            string file = name.Substring(ImagesPrefix.Length);
            string? problem = PanelImage.Check(data, out _, out _);
            if (problem != null)
              throw new PanelFormatException(file + ": " + problem);
            images[file] = data;
          }
        }
        if (layout == null)
          throw new PanelFormatException("The panel file has no panel.json.");
        PanelDocument document = PanelJson.Read(layout, true);
        Dictionary<string, byte[]> used = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        foreach (string image in document.ImageNames()) {
          if (!images.TryGetValue(image, out byte[]? data))
            throw new PanelFormatException("The panel uses the image \"" + Short(image) + "\", which is not in the file.");
          used[image] = data;
        }
        return new PanelPackageContent(document, used);
      } catch (InvalidDataException ex) {
        throw new PanelFormatException("The panel file is not a valid zip file: " + ex.Message, ex);
      } catch (NotSupportedException ex) {
        throw new PanelFormatException("The panel file uses a zip feature that is not supported: " + ex.Message, ex);
      }
    }

    /// <summary>panel.json, or images/ followed by a plain PNG file name. Nothing else.</summary>
    public static bool IsAllowedEntry(string name) {
      if (name == LayoutEntry)
        return true;
      if (!name.StartsWith(ImagesPrefix, StringComparison.Ordinal))
        return false;
      return PanelStore.IsSafeImageName(name.Substring(ImagesPrefix.Length));
    }

    private static byte[] ReadBounded(ZipArchiveEntry entry, long limit, string name) {
      using Stream s = entry.Open();
      using MemoryStream copy = new MemoryStream();
      byte[] buffer = new byte[81920];
      int read;
      while ((read = s.Read(buffer, 0, buffer.Length)) > 0) {
        if (copy.Length + read > limit)
          throw new PanelFormatException("\"" + Short(name) + "\" is too large.");
        copy.Write(buffer, 0, read);
      }
      return copy.ToArray();
    }

    private static string Short(string s) {
      s = s.Replace('\0', '?');
      return s.Length > 60 ? s.Substring(0, 60) + "…" : s;
    }
  }
}
