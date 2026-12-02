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
using System.Security.Cryptography;
using System.Text;
using OpenHardwareMonitor.Hardware.Maintenance;

namespace OpenHardwareMonitor.Hardware.Panels {

  /// <summary>A panel the user can pick: ready-made, or a file in the panels folder.</summary>
  public sealed class PanelEntry {
    public PanelEntry(string key, string name, bool readyMade, int width, int height) {
      Key = key;
      Name = name;
      ReadyMade = readyMade;
      Width = width;
      Height = height;
    }

    /// <summary>"builtin:&lt;id&gt;" for a ready-made panel, else the file name in the panels folder.</summary>
    public string Key { get; }
    public string Name { get; }
    public bool ReadyMade { get; }
    public int Width { get; }
    public int Height { get; }

    public override string ToString() {
      return Name + " (" + Width + " × " + Height + ")";
    }
  }

  /// <summary>
  /// The panels folder in the data folder: one JSON file per panel, and the
  /// images panels use in panels\images (copied there, named after their
  /// content so two panels never overwrite each other's logo).
  /// </summary>
  public sealed class PanelStore {

    public const string BuiltInPrefix = "builtin:";
    public const string FolderName = "panels";

    public PanelStore(string folder) {
      Folder = folder;
    }

    /// <summary>The panels folder of the data folder.</summary>
    public static PanelStore Default() {
      return new PanelStore(Path.Combine(AppDataPaths.Root, FolderName));
    }

    public string Folder { get; }

    public string ImagesFolder {
      get { return Path.Combine(Folder, "images"); }
    }

    /// <summary>A plain PNG file name: letters, digits, space, '.', '-' and '_', at most 96 characters.</summary>
    public static bool IsSafeImageName(string? name) {
      if (string.IsNullOrEmpty(name) || name!.Length > 96 || name.Contains("..", StringComparison.Ordinal))
        return false;
      if (!name.EndsWith(".png", StringComparison.OrdinalIgnoreCase) || name.Length <= 4)
        return false;
      if (!char.IsAsciiLetterOrDigit(name[0]))
        return false;
      foreach (char c in name)
        if (!(char.IsAsciiLetterOrDigit(c) || c == ' ' || c == '.' || c == '-' || c == '_'))
          return false;
      return !IsReservedDeviceName(Path.GetFileNameWithoutExtension(name));
    }

    /// <summary>A plain panel file name ("Name.json"), never a path.</summary>
    public static bool IsSafeFileName(string? name) {
      if (string.IsNullOrEmpty(name) || name!.Length > 96 || name.Contains("..", StringComparison.Ordinal))
        return false;
      if (!name.EndsWith(".json", StringComparison.OrdinalIgnoreCase) || name.Length <= 5)
        return false;
      foreach (char c in name)
        if (!(char.IsLetterOrDigit(c) || c == ' ' || c == '.' || c == '-' || c == '_' || c == '(' || c == ')'))
          return false;
      return !IsReservedDeviceName(Path.GetFileNameWithoutExtension(name));
    }

    private static bool IsReservedDeviceName(string stem) {
      string s = stem.Trim().ToUpperInvariant();
      int dot = s.IndexOf('.');
      if (dot >= 0)
        s = s.Substring(0, dot);
      if (s == "CON" || s == "PRN" || s == "AUX" || s == "NUL")
        return true;
      return s.Length == 4 && (s.StartsWith("COM", StringComparison.Ordinal) ||
        s.StartsWith("LPT", StringComparison.Ordinal)) && char.IsDigit(s[3]);
    }

    /// <summary>A full path inside <paramref name="folder"/> for a checked name, or null.</summary>
    private static string? Inside(string folder, string name) {
      string root = Path.GetFullPath(folder);
      string full = Path.GetFullPath(Path.Combine(root, name));
      string prefix = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;
      return full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(Path.GetDirectoryName(full), root.TrimEnd(Path.DirectorySeparatorChar),
          StringComparison.OrdinalIgnoreCase) ? full : null;
    }

    /// <summary>The ready-made panels first, then the user's panels by name.</summary>
    public List<PanelEntry> List() {
      List<PanelEntry> list = new List<PanelEntry>();
      foreach (PanelPresets.Preset preset in PanelPresets.All)
        list.Add(new PanelEntry(BuiltInPrefix + preset.Id, preset.Name, true, preset.Width, preset.Height));
      List<PanelEntry> mine = new List<PanelEntry>();
      try {
        if (Directory.Exists(Folder)) {
          foreach (string path in Directory.GetFiles(Folder, "*.json")) {
            string file = Path.GetFileName(path);
            if (!IsSafeFileName(file))
              continue;
            try {
              PanelDocument d = PanelJson.Read(SafeFile.ReadAllBytes(path), false);
              mine.Add(new PanelEntry(file, d.Name, false, d.Width, d.Height));
            } catch (Exception ex) when (ex is PanelFormatException || ex is IOException ||
              ex is UnauthorizedAccessException) {
              // A damaged file is not offered; the designer can still open it to see why.
            }
          }
        }
      } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
      }
      mine.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
      list.AddRange(mine);
      return list;
    }

    /// <summary>Loads a panel by <see cref="PanelEntry.Key"/>; throws <see cref="PanelFormatException"/> or an IO error.</summary>
    public PanelDocument Load(string key) {
      if (key.StartsWith(BuiltInPrefix, StringComparison.Ordinal)) {
        PanelDocument? preset = PanelPresets.Create(key.Substring(BuiltInPrefix.Length));
        if (preset == null)
          throw new PanelFormatException("There is no ready-made panel \"" + key + "\".");
        return preset;
      }
      string? path = IsSafeFileName(key) ? Inside(Folder, key) : null;
      if (path == null)
        throw new PanelFormatException("\"" + key + "\" is not a panel file name.");
      return PanelJson.Read(SafeFile.ReadAllBytes(path), false);
    }

    public bool Exists(string key) {
      if (key.StartsWith(BuiltInPrefix, StringComparison.Ordinal))
        return PanelPresets.Find(key.Substring(BuiltInPrefix.Length)) != null;
      string? path = IsSafeFileName(key) ? Inside(Folder, key) : null;
      return path != null && File.Exists(path);
    }

    /// <summary>
    /// Saves the panel. <paramref name="fileName"/> null makes a new file
    /// named after the panel. Returns the file name (the key).
    /// </summary>
    public string Save(PanelDocument document, string? fileName) {
      if (fileName == null || !IsSafeFileName(fileName))
        fileName = UniqueFileName(document.Name);
      string path = Inside(Folder, fileName) ?? throw new IOException("Not a panel file name.");
      document.EnsureIds();
      SafeFile.WriteAtomic(path, PanelJson.Write(document));
      return fileName;
    }

    /// <summary>A file name for <paramref name="panelName"/> that no panel uses yet.</summary>
    public string UniqueFileName(string panelName) {
      StringBuilder b = new StringBuilder();
      foreach (char c in panelName) {
        if (char.IsAsciiLetterOrDigit(c) || c == ' ' || c == '-' || c == '_')
          b.Append(c);
        if (b.Length >= 48)
          break;
      }
      string stem = b.ToString().Trim();
      if (stem.Length == 0 || IsReservedDeviceName(stem))
        stem = "Panel";
      string name = stem + ".json";
      for (int i = 2; File.Exists(Path.Combine(Folder, name)); i++)
        name = stem + " (" + i + ").json";
      return name;
    }

    /// <summary>Moves a panel file into panels\deleted (kept, not destroyed).</summary>
    public void Delete(string fileName) {
      string? path = IsSafeFileName(fileName) ? Inside(Folder, fileName) : null;
      if (path == null || !File.Exists(path))
        return;
      string deleted = Path.Combine(Folder, "deleted");
      Directory.CreateDirectory(deleted);
      string target = Path.Combine(deleted, Path.GetFileNameWithoutExtension(fileName) + "-" +
        SafeFile.Stamp(DateTime.UtcNow) + ".json");
      for (int i = 2; File.Exists(target); i++)
        target = Path.Combine(deleted, Path.GetFileNameWithoutExtension(fileName) + "-" +
          SafeFile.Stamp(DateTime.UtcNow) + "-" + i + ".json");
      Maintenance.DataPathGuard.Check(path);
      Maintenance.DataPathGuard.Check(target);
      File.Move(path, target);
    }

    // ---- Images ----

    /// <summary>The full path of a panel image, or null for a name that is not a plain PNG name.</summary>
    public string? ImagePath(string name) {
      return IsSafeImageName(name) ? Inside(ImagesFolder, name) : null;
    }

    public byte[]? ReadImage(string name) {
      string? path = ImagePath(name);
      if (path == null || !File.Exists(path))
        return null;
      try {
        if (new FileInfo(path).Length > PanelImage.MaxBytes)
          return null;
        return File.ReadAllBytes(path);
      } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
        return null;
      }
    }

    /// <summary>
    /// Copies a PNG into the images folder and returns its name there:
    /// the original name (made plain) and a short hash of the content.
    /// Throws <see cref="PanelFormatException"/> when it is not a PNG within the limits.
    /// </summary>
    public string AddImage(byte[] data, string originalName) {
      string? problem = PanelImage.Check(data, out _, out _);
      if (problem != null)
        throw new PanelFormatException(problem);
      StringBuilder b = new StringBuilder();
      foreach (char c in Path.GetFileNameWithoutExtension(originalName)) {
        if (char.IsAsciiLetterOrDigit(c) || c == '-' || c == '_')
          b.Append(c);
        if (b.Length >= 40)
          break;
      }
      string stem = b.Length > 0 && char.IsAsciiLetterOrDigit(b[0]) ? b.ToString() : "image";
      string hash = Convert.ToHexString(SHA256.HashData(data), 0, 4).ToLowerInvariant();
      string name = stem + "-" + hash + ".png";
      string path = Inside(ImagesFolder, name) ?? throw new IOException("Not an image name.");
      if (!File.Exists(path)) {
        Directory.CreateDirectory(ImagesFolder);
        SafeFile.WriteAtomic(path, data);
      }
      return name;
    }

    public string AddImage(string sourcePath) {
      FileInfo info = new FileInfo(sourcePath);
      if (info.Length > PanelImage.MaxBytes)
        throw new PanelFormatException("The image is larger than " + (PanelImage.MaxBytes / (1024 * 1024)) + " MB.");
      return AddImage(File.ReadAllBytes(sourcePath), info.Name);
    }

    // ---- Packages ----

    /// <summary>Imports a checked package: its images are copied, the layout saved as a new panel. Returns the key.</summary>
    public string Import(PanelPackageContent content) {
      PanelDocument d = content.Document.Clone();
      Dictionary<string, string> renamed = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
      foreach (KeyValuePair<string, byte[]> image in content.Images)
        renamed[image.Key] = AddImage(image.Value, image.Key);
      if (d.BackgroundImage != null)
        d.BackgroundImage = renamed.TryGetValue(d.BackgroundImage, out string? bg) ? bg : null;
      foreach (PanelElement e in d.Elements)
        if (e.Image != null)
          e.Image = renamed.TryGetValue(e.Image, out string? n) ? n : null;
      return Save(d, null);
    }

    public void Export(PanelDocument document, string path) {
      using MemoryStream buffer = new MemoryStream();
      PanelPackage.Write(document, ReadImage, buffer);
      Maintenance.DataPathGuard.Check(path);
      File.WriteAllBytes(path, buffer.ToArray());
    }
  }
}
