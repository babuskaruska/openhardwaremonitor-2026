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
using System.Linq;
using System.Text;

namespace OpenHardwareMonitor.GUI.Modern {

  /// <summary>Settings keys of the theme choices, read at start (Program.ReadColorMode).</summary>
  public static class ThemeSettings {
    public const string StyleKey = "theme.style";
    public const string AccentKey = "theme.accent";
  }

  /// <summary>
  /// Window widths the overview remembers a layout for, by how many module
  /// columns fit: one, two, or three and more.
  /// </summary>
  public enum WidthClass {
    Narrow = 0,
    Medium = 1,
    Wide = 2
  }

  /// <summary>When modules fold to a compact strip with their headline reading.</summary>
  public enum FoldMode {
    /// <summary>Secondary modules fold once the rack is crowded (the default).</summary>
    Auto = 0,
    /// <summary>Every module stays open.</summary>
    Never = 1,
    /// <summary>Every module is a strip; Details unfolds one.</summary>
    Always = 2
  }

  /// <summary>
  /// Stable names of the overview modules. A kind names the module ("gpu");
  /// a second module of the same kind adds "#2". Hardware identifiers are
  /// not used, so a layout or profile works on any PC.
  /// </summary>
  public static class ModuleKeys {
    public const string Cpu = "cpu";
    public const string Gpu = "gpu";
    public const string Memory = "memory";
    public const string Board = "board";
    public const string Storage = "storage";
    public const string Network = "network";
    public const string Battery = "battery";
    public const string Cooler = "cooler";
    public const string Psu = "psu";
    public const string Device = "device";
    public const string Favorites = "favorites";
    /// <summary>The Game lab module, present while a game's frame rate is measured.</summary>
    public const string GameLab = "gamelab";

    /// <summary>The order of the rack before anyone changes it.</summary>
    public static readonly string[] DefaultOrder = {
      Cpu, Gpu, GameLab, Memory, Board, Storage, Network, Battery, Cooler, Psu, Device, Favorites
    };

    /// <summary>"gpu" for the first module of a kind, "gpu#2" for the second.</summary>
    public static string For(string kind, int index) {
      return index <= 0 ? kind : kind + "#" + (index + 1).ToString(CultureInfo.InvariantCulture);
    }

    public static string KindOf(string key) {
      int hash = key.IndexOf('#');
      return hash < 0 ? key : key.Substring(0, hash);
    }

    /// <summary>A name for menus: "Graphics", "Graphics 2".</summary>
    public static string Title(string key) {
      string kind = KindOf(key);
      string name;
      switch (kind) {
        case Cpu: name = Tr("Processor"); break;
        case Gpu: name = Tr("Graphics"); break;
        case Memory: name = Tr("Memory"); break;
        case Board: name = Tr("Motherboard"); break;
        case Storage: name = Tr("Storage"); break;
        case Network: name = Tr("Network"); break;
        case Battery: name = Tr("Battery"); break;
        case Cooler: name = Tr("Cooling"); break;
        case Psu: name = Tr("Power supply"); break;
        case Device: name = Tr("Controller"); break;
        case Favorites: name = Tr("Favorite sensors"); break;
        case GameLab: name = Tr("Game lab"); break;
        default: name = kind; break;
      }
      return kind.Length == key.Length ? name : name + " " + key.Substring(kind.Length + 1);
    }

    internal static bool IsValid(string key) {
      if (key.Length == 0 || key.Length > 24)
        return false;
      foreach (char c in key)
        if (!(c >= 'a' && c <= 'z') && !(c >= '0' && c <= '9') && c != '#')
          return false;
      return true;
    }
  }

  /// <summary>One module of a layout: its place comes from the list order.</summary>
  public sealed class LayoutEntry {
    public LayoutEntry(string key, bool hidden = false, bool wide = false) {
      Key = key;
      Hidden = hidden;
      Wide = wide;
    }

    public string Key { get; }
    public bool Hidden { get; set; }
    /// <summary>Spans two columns where there are at least two.</summary>
    public bool Wide { get; set; }

    public LayoutEntry Clone() {
      return new LayoutEntry(Key, Hidden, Wide);
    }
  }

  /// <summary>
  /// The order, visibility and width of the overview modules, plus how they
  /// fold. Stored as one short line of text, such as
  /// "v1;fold=auto;large=0;gpu:w,cpu,-network".
  /// </summary>
  public sealed class LayoutSpec {

    private const string Version = "v1";

    public List<LayoutEntry> Entries { get; } = new List<LayoutEntry>();
    public FoldMode Fold { get; set; }
    /// <summary>Larger headline figures, for small screens and across a room.</summary>
    public bool LargeFigures { get; set; }

    public LayoutSpec Clone() {
      LayoutSpec copy = new LayoutSpec { Fold = Fold, LargeFigures = LargeFigures };
      foreach (LayoutEntry entry in Entries)
        copy.Entries.Add(entry.Clone());
      return copy;
    }

    public LayoutEntry? Find(string key) {
      foreach (LayoutEntry entry in Entries)
        if (entry.Key == key)
          return entry;
      return null;
    }

    /// <summary>The layout before anyone changes it: every module in the default order, favourites off.</summary>
    public static LayoutSpec Default() {
      LayoutSpec spec = new LayoutSpec();
      foreach (string key in ModuleKeys.DefaultOrder)
        spec.Entries.Add(new LayoutEntry(key, key == ModuleKeys.Favorites));
      return spec;
    }

    // ---- text form ------------------------------------------------------------------

    public string Serialize() {
      StringBuilder text = new StringBuilder(Version);
      text.Append(";fold=").Append(Fold.ToString().ToLowerInvariant());
      text.Append(";large=").Append(LargeFigures ? '1' : '0').Append(';');
      for (int i = 0; i < Entries.Count; i++) {
        if (i > 0)
          text.Append(',');
        LayoutEntry entry = Entries[i];
        if (entry.Hidden)
          text.Append('-');
        text.Append(entry.Key);
        if (entry.Wide)
          text.Append(":w");
      }
      return text.ToString();
    }

    /// <summary>Reads <see cref="Serialize"/>'s text; null when it is empty or not a layout.</summary>
    public static LayoutSpec? Parse(string? text) {
      if (string.IsNullOrWhiteSpace(text))
        return null;
      string[] parts = text!.Split(';');
      if (parts[0] != Version)
        return null;
      LayoutSpec spec = new LayoutSpec();
      HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
      for (int p = 1; p < parts.Length; p++) {
        string part = parts[p];
        if (part.StartsWith("fold=", StringComparison.Ordinal)) {
          if (Enum.TryParse(part.Substring(5), true, out FoldMode fold) &&
            Enum.IsDefined(typeof(FoldMode), fold))
            spec.Fold = fold;
          continue;
        }
        if (part.StartsWith("large=", StringComparison.Ordinal)) {
          spec.LargeFigures = part.Substring(6) == "1";
          continue;
        }
        foreach (string raw in part.Split(',')) {
          string item = raw.Trim();
          bool hidden = item.StartsWith("-", StringComparison.Ordinal);
          if (hidden)
            item = item.Substring(1);
          bool wide = item.EndsWith(":w", StringComparison.Ordinal);
          if (wide)
            item = item.Substring(0, item.Length - 2);
          if (!ModuleKeys.IsValid(item) || !seen.Add(item))
            continue;
          spec.Entries.Add(new LayoutEntry(item, hidden, wide));
        }
      }
      return spec;
    }

    // ---- arranging the modules of this PC --------------------------------------------

    /// <summary>
    /// The modules this PC has, in layout order. Modules the layout does not
    /// name yet (new hardware, a second graphics card) go next to their kind
    /// and take its visibility, or else next to their neighbour in the default
    /// order, shown. <paramref name="present"/> is in the default order.
    /// </summary>
    public List<LayoutEntry> Arrange(IReadOnlyList<string> present) {
      HashSet<string> here = new HashSet<string>(present, StringComparer.Ordinal);
      List<LayoutEntry> result = new List<LayoutEntry>();
      foreach (LayoutEntry entry in Entries)
        if (here.Contains(entry.Key))
          result.Add(entry.Clone());
      for (int i = 0; i < present.Count; i++) {
        string key = present[i];
        if (result.Any(e => e.Key == key))
          continue;
        string kind = ModuleKeys.KindOf(key);
        int lastOfKind = result.FindLastIndex(e => ModuleKeys.KindOf(e.Key) == kind);
        LayoutEntry? kindEntry = Find(kind);
        if (lastOfKind >= 0) {
          LayoutEntry sibling = result[lastOfKind];
          result.Insert(lastOfKind + 1, new LayoutEntry(key, sibling.Hidden));
          continue;
        }
        if (kindEntry != null) {
          // The kind is named but not present under that key: keep its choices.
          result.Insert(InsertionPoint(result, present, i), new LayoutEntry(key, kindEntry.Hidden, kindEntry.Wide));
          continue;
        }
        result.Insert(InsertionPoint(result, present, i), new LayoutEntry(key));
      }
      return result;
    }

    /// <summary>After the nearest module that precedes it in the default order, else first.</summary>
    private static int InsertionPoint(List<LayoutEntry> result, IReadOnlyList<string> present, int index) {
      for (int j = index - 1; j >= 0; j--) {
        int at = result.FindIndex(e => e.Key == present[j]);
        if (at >= 0)
          return at + 1;
      }
      for (int j = index + 1; j < present.Count; j++) {
        int at = result.FindIndex(e => e.Key == present[j]);
        if (at >= 0)
          return at;
      }
      return result.Count;
    }

    /// <summary>
    /// A copy with the present modules in <paramref name="order"/> (after a
    /// drag) and every module this PC lacks kept after the module it
    /// followed, so a layout carried to another PC keeps its shape.
    /// </summary>
    public LayoutSpec Reordered(IReadOnlyList<LayoutEntry> order) {
      LayoutSpec next = new LayoutSpec { Fold = Fold, LargeFigures = LargeFigures };
      HashSet<string> present = new HashSet<string>(order.Select(e => e.Key), StringComparer.Ordinal);
      // Absent entries keyed by the present entry before them ("" for the start).
      Dictionary<string, List<LayoutEntry>> anchored = new Dictionary<string, List<LayoutEntry>>(StringComparer.Ordinal);
      string anchor = "";
      foreach (LayoutEntry entry in Entries) {
        if (present.Contains(entry.Key)) {
          anchor = entry.Key;
          continue;
        }
        if (!anchored.TryGetValue(anchor, out List<LayoutEntry>? list))
          anchored[anchor] = list = new List<LayoutEntry>();
        list.Add(entry.Clone());
      }
      if (anchored.TryGetValue("", out List<LayoutEntry>? first))
        next.Entries.AddRange(first);
      foreach (LayoutEntry entry in order) {
        next.Entries.Add(entry.Clone());
        if (anchored.TryGetValue(entry.Key, out List<LayoutEntry>? after))
          next.Entries.AddRange(after);
      }
      return next;
    }

    /// <summary>Moves one item of a list from one index to another, the reorder of a drag.</summary>
    public static void Move<T>(IList<T> list, int from, int to) {
      if (from < 0 || from >= list.Count)
        throw new ArgumentOutOfRangeException(nameof(from));
      to = Math.Max(0, Math.Min(list.Count - 1, to));
      if (from == to)
        return;
      T item = list[from];
      list.RemoveAt(from);
      list.Insert(to, item);
    }

    /// <summary>
    /// Where a dragged module lands among the others: before the module under
    /// the pointer when the pointer is in its upper half, after it in the lower
    /// half; away from every module, beside the nearest one.
    /// <paramref name="others"/> are the places of the other modules, in order.
    /// </summary>
    public static int DropIndex(IReadOnlyList<Rectangle> others, Point pointer) {
      if (others.Count == 0)
        return 0;
      int best = -1;
      long bestDistance = long.MaxValue;
      for (int i = 0; i < others.Count; i++) {
        Rectangle r = others[i];
        if (r.Contains(pointer)) {
          best = i;
          break;
        }
        long dx = Math.Max(Math.Max(r.Left - pointer.X, 0), pointer.X - r.Right);
        long dy = Math.Max(Math.Max(r.Top - pointer.Y, 0), pointer.Y - r.Bottom);
        long distance = dx * dx + dy * dy;
        if (distance < bestDistance) {
          bestDistance = distance;
          best = i;
        }
      }
      Rectangle target = others[best];
      return pointer.Y < target.Top + target.Height / 2 ? best : best + 1;
    }

    /// <summary>The width class for the number of module columns that fit the window.</summary>
    public static WidthClass ClassFor(int columnsThatFit) {
      return columnsThatFit <= 1 ? WidthClass.Narrow
        : columnsThatFit == 2 ? WidthClass.Medium : WidthClass.Wide;
    }
  }

  /// <summary>
  /// A ready layout and look for one way of using the PC: module order and
  /// visibility, theme style and accent.
  /// </summary>
  public sealed class DisplayProfile {
    public DisplayProfile(string id, string name, string description, ThemeStyle style,
      AccentColor accent, LayoutSpec layout) {
      Id = id;
      this.name = name;
      this.description = description;
      Style = style;
      Accent = accent;
      Layout = layout;
    }

    private readonly string name, description;

    public string Id { get; }
    /// <summary>The name in the current language (the English text is the catalog key).</summary>
    public string Name => Tr(name);
    public string Description => Tr(description);
    public ThemeStyle Style { get; }
    public AccentColor Accent { get; }
    public LayoutSpec Layout { get; }
  }

  public static class DisplayProfiles {

    public const string StandardId = "standard";
    public const string GamingId = "gaming";
    public const string TroubleshootingId = "troubleshooting";
    public const string EverydayId = "everyday";
    public const string SmallScreenId = "small";
    /// <summary>The profile setting after the layout was changed by hand.</summary>
    public const string CustomId = "custom";

    public static readonly DisplayProfile Standard = new DisplayProfile(StandardId, "Standard",
      "Every module in the usual order.", ThemeStyle.Bench, AccentColor.Teal, LayoutSpec.Default());

    public static readonly DisplayProfile Gaming = new DisplayProfile(GamingId, "Gaming",
      "Graphics and processor first, the frame rate when a game runs; true black.",
      ThemeStyle.UltraDark, AccentColor.Violet,
      Build("gpu:w,cpu,gamelab:w,memory,storage,network,-board,-battery,-cooler,-psu,-device,-favorites"));

    public static readonly DisplayProfile Troubleshooting = new DisplayProfile(TroubleshootingId,
      "Troubleshooting", "Temperatures, limits and every module open, densely set.",
      ThemeStyle.Professional, AccentColor.Teal,
      Build("cpu,gpu,board,memory,storage,cooler,psu,battery,network,device,-favorites,-gamelab", FoldMode.Never));

    public static readonly DisplayProfile Everyday = new DisplayProfile(EverydayId, "Everyday",
      "Temperatures, load, power and storage, and nothing else.",
      ThemeStyle.Minimal, AccentColor.Teal,
      Build("cpu,gpu,memory,storage,battery,-board,-network,-cooler,-psu,-device,-favorites,-gamelab"));

    public static readonly DisplayProfile SmallScreen = new DisplayProfile(SmallScreenId, "Small screen",
      "Compact strips with big figures, for a small window or a second screen.",
      ThemeStyle.Bench, AccentColor.Teal,
      Build("cpu,gpu,memory,storage,battery,-gamelab,-board,-network,-cooler,-psu,-device,-favorites",
        FoldMode.Always, true));

    public static readonly IReadOnlyList<DisplayProfile> All = new[] {
      Standard, Gaming, Troubleshooting, Everyday, SmallScreen
    };

    public static DisplayProfile? Find(string? id) {
      foreach (DisplayProfile profile in All)
        if (profile.Id == id)
          return profile;
      return null;
    }

    private static LayoutSpec Build(string entries, FoldMode fold = FoldMode.Auto, bool large = false) {
      LayoutSpec spec = LayoutSpec.Parse("v1;" + entries)!;
      spec.Fold = fold;
      spec.LargeFigures = large;
      return spec;
    }
  }

  /// <summary>
  /// Where the overview layout lives in the settings: a base layout (the
  /// last profile, or the default) and one layout per window width that was
  /// edited. Kept behind two delegates so the tests use a dictionary.
  /// </summary>
  public sealed class OverviewLayoutStore {

    public const string BaseKey = "overview.layout";
    public const string ProfileKey = "overview.profile";
    /// <summary>The profile whose layout is the base, so Reset can name it again.</summary>
    public const string BaseProfileKey = "overview.profile.base";
    public const string FavoritesKey = "overview.favorites";

    private readonly Func<string, string?> read;
    private readonly Action<string, string?> write;

    /// <param name="write">Stores a value; null removes it.</param>
    public OverviewLayoutStore(Func<string, string?> read, Action<string, string?> write) {
      this.read = read;
      this.write = write;
    }

    public static string KeyFor(WidthClass width) {
      return BaseKey + "." + width.ToString().ToLowerInvariant();
    }

    /// <summary>The profile last applied, or <see cref="DisplayProfiles.CustomId"/> after edits.</summary>
    public string ProfileId {
      get { return read(ProfileKey) ?? DisplayProfiles.StandardId; }
      private set { write(ProfileKey, value); }
    }

    public LayoutSpec Base {
      get { return LayoutSpec.Parse(read(BaseKey)) ?? LayoutSpec.Default(); }
    }

    /// <summary>True when this width has a layout of its own.</summary>
    public bool HasOwn(WidthClass width) {
      return LayoutSpec.Parse(read(KeyFor(width))) != null;
    }

    /// <summary>
    /// The layout for a width: its own, else the one edited for the nearest
    /// width (so arranging once carries over until a width is edited), else
    /// the base.
    /// </summary>
    public LayoutSpec Resolve(WidthClass width) {
      LayoutSpec? own = LayoutSpec.Parse(read(KeyFor(width)));
      if (own != null)
        return own;
      int w = (int)width;
      for (int distance = 1; distance <= 2; distance++)
        foreach (int candidate in new[] { w - distance, w + distance }) {
          if (candidate < 0 || candidate > (int)WidthClass.Wide)
            continue;
          LayoutSpec? near = LayoutSpec.Parse(read(KeyFor((WidthClass)candidate)));
          if (near != null)
            return near;
        }
      return Base;
    }

    /// <summary>Keeps an edited layout for one width; the profile becomes Custom.</summary>
    public void Save(WidthClass width, LayoutSpec spec) {
      write(KeyFor(width), spec.Serialize());
      ProfileId = DisplayProfiles.CustomId;
    }

    /// <summary>The layout of this width goes back to the base (the profile's).</summary>
    public void Reset(WidthClass width) {
      string baseText = Base.Serialize();
      write(KeyFor(width), baseText);
      // Back to the profile's layout everywhere: the profile is named again
      // instead of Custom.
      foreach (WidthClass w in new[] { WidthClass.Narrow, WidthClass.Medium, WidthClass.Wide }) {
        string? own = read(KeyFor(w));
        if (own != null && own != baseText)
          return;
      }
      ProfileId = read(BaseProfileKey) ?? DisplayProfiles.StandardId;
    }

    /// <summary>
    /// The profile's layout becomes the base for every width; widths edited
    /// before are forgotten. The theme part is the caller's (it applies at
    /// the next start).
    /// </summary>
    public void Apply(DisplayProfile profile) {
      write(BaseKey, profile.Layout.Serialize());
      foreach (WidthClass width in new[] { WidthClass.Narrow, WidthClass.Medium, WidthClass.Wide })
        write(KeyFor(width), null);
      ProfileId = profile.Id;
      write(BaseProfileKey, profile.Id);
    }

    /// <summary>The sensor identifiers of the favourites module, in order.</summary>
    public IReadOnlyList<string> Favorites {
      get {
        string? text = read(FavoritesKey);
        if (string.IsNullOrEmpty(text))
          return Array.Empty<string>();
        return text!.Split('|').Where(s => s.Length > 0).Distinct(StringComparer.Ordinal).ToArray();
      }
      set {
        write(FavoritesKey, value.Count == 0 ? null : string.Join("|", value.Where(s => s.Length > 0 && s.IndexOf('|') < 0)));
      }
    }
  }

  /// <summary>
  /// The column heights of the overview's masonry: each module goes into the
  /// shortest column, a wide module into the two neighbouring columns that
  /// are free soonest. One instance is reused for every layout pass, so a
  /// steady update allocates nothing.
  /// </summary>
  public sealed class MasonryColumns {

    private int[] heights = new int[1];

    public int Columns { get; private set; } = 1;

    /// <summary>Starts a pass with <paramref name="columns"/> empty columns.</summary>
    public void Reset(int columns) {
      columns = Math.Max(1, columns);
      if (heights.Length < columns)
        heights = new int[columns];
      Array.Clear(heights, 0, heights.Length);
      Columns = columns;
    }

    /// <summary>Where the next module of a column would start (its height so far, gaps included).</summary>
    public int Height(int column) {
      return heights[column];
    }

    public int Tallest {
      get {
        int tallest = 0;
        for (int i = 0; i < Columns; i++)
          tallest = Math.Max(tallest, heights[i]);
        return tallest;
      }
    }

    /// <summary>The top of the shortest column, the leftmost of equals.</summary>
    public int Shortest(out int column) {
      column = 0;
      for (int i = 1; i < Columns; i++)
        if (heights[i] < heights[column])
          column = i;
      return heights[column];
    }

    /// <summary>Where a wide module would start, and its left column; a single column when there is one.</summary>
    public int WideStart(out int column) {
      if (Columns < 2)
        return Shortest(out column);
      column = 0;
      int top = int.MaxValue;
      for (int i = 0; i + 1 < Columns; i++) {
        int start = Math.Max(heights[i], heights[i + 1]);
        if (start < top) {
          top = start;
          column = i;
        }
      }
      return top;
    }

    /// <summary>Places a module of one column; returns its top.</summary>
    public int PlaceNormal(int height, int gap, out int column) {
      int top = Shortest(out column);
      heights[column] = top + height + gap;
      return top;
    }

    /// <summary>Places a module that spans two columns (one when there is one); returns its top.</summary>
    public int PlaceWide(int height, int gap, out int column) {
      if (Columns < 2)
        return PlaceNormal(height, gap, out column);
      int top = WideStart(out column);
      heights[column] = heights[column + 1] = top + height + gap;
      return top;
    }

    /// <summary>
    /// The empty space a wide module placed now would leave above itself:
    /// how far the shortest of its two columns ends before it starts.
    /// </summary>
    public int WideHole(out int column) {
      column = 0;
      if (Columns < 2)
        return 0;
      int top = WideStart(out int left);
      column = heights[left] <= heights[left + 1] ? left : left + 1;
      return top - heights[column];
    }

    /// <summary>
    /// Whether a one-column module that comes later in the order should go
    /// first, into the hole a wide module would leave (the Gaming profile's
    /// empty top-right slot at four columns). Only when that module lands in
    /// the hole (it is the shortest column), the hole is at least
    /// <paramref name="minimumHole"/> tall, and the module does not overshoot
    /// it by more than half, so the wide module moves down little and the
    /// user's order changes as little as it can.
    /// </summary>
    public bool ShouldFillBeforeWide(int normalHeight, int gap, int minimumHole) {
      if (Columns < 2)
        return false;
      int hole = WideHole(out int holeColumn);
      if (hole < Math.Max(1, minimumHole))
        return false;
      Shortest(out int shortest);
      if (shortest != holeColumn)
        return false;
      return (long)normalHeight + gap <= hole + (long)hole / 2;
    }
  }
}
