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
using System.Text;

namespace OpenHardwareMonitor.GUI.Widgets {

  /// <summary>
  /// Where everything sits on a card, in device pixels for one DPI. Pure
  /// arithmetic so it can be tested; the renderer only follows it.
  /// </summary>
  public readonly struct WidgetLayout {

    public Size Size { get; init; }
    public int Padding { get; init; }
    /// <summary>The badge and title line.</summary>
    public Rectangle Header { get; init; }
    /// <summary>The headline reading; empty for a Sensors widget.</summary>
    public Rectangle Hero { get; init; }
    /// <summary>The sparkline; empty when the card has none at this size.</summary>
    public Rectangle Spark { get; init; }
    public int RowsTop { get; init; }
    public int RowHeight { get; init; }
    public int HeadingHeight { get; init; }
    public int Rows { get; init; }
    public int Headings { get; init; }
    public float Scale { get; init; }

    /// <summary>Logical widths at 96 DPI.</summary>
    public static int LogicalWidth(WidgetSize size) {
      return size == WidgetSize.Compact ? 172 : size == WidgetSize.Large ? 280 : 220;
    }

    /// <summary>How many reading rows a card of this size shows under its headline.</summary>
    public static int MaxRows(WidgetSize size) {
      return size == WidgetSize.Compact ? 2 : size == WidgetSize.Large ? 6 : 4;
    }

    /// <summary>Hero figure size in points at 96 DPI.</summary>
    public static float HeroPoints(WidgetSize size) {
      return size == WidgetSize.Compact ? 19f : size == WidgetSize.Large ? 30f : 24f;
    }

    /// <summary>Reading rows and captions in points at 96 DPI.</summary>
    public static float RowPoints(WidgetSize size) {
      return size == WidgetSize.Compact ? 8.5f : size == WidgetSize.Large ? 10.5f : 9.5f;
    }

    public static float CaptionPoints(WidgetSize size) {
      return size == WidgetSize.Compact ? 7f : size == WidgetSize.Large ? 8.5f : 7.5f;
    }

    /// <summary>
    /// Lays out a card. <paramref name="rows"/> reading rows (clamped to the
    /// size's maximum for the hardware cards), <paramref name="headings"/>
    /// device captions (Sensors widget only).
    /// </summary>
    public static WidgetLayout Compute(WidgetKind kind, WidgetSize size, int dpi, int rows, int headings,
      bool hasSpark) {
      float s = Math.Max(48, dpi) / 96f;
      int P(float logical) => (int)Math.Round(logical * s);

      bool custom = kind == WidgetKind.Custom;
      int padding = P(size == WidgetSize.Compact ? 10 : size == WidgetSize.Large ? 16 : 12);
      int width = P(LogicalWidth(size));
      int headerHeight = P(size == WidgetSize.Compact ? 14 : size == WidgetSize.Large ? 18 : 16);
      int rowHeight = P(size == WidgetSize.Compact ? 16 : size == WidgetSize.Large ? 22 : 19);
      int headingHeight = P(size == WidgetSize.Compact ? 18 : size == WidgetSize.Large ? 24 : 21);
      int heroHeight = P(HeroPoints(size) * 96f / 72f * 1.12f);
      int sparkHeight = P(size == WidgetSize.Compact ? 0 : size == WidgetSize.Large ? 34 : 26);
      int gap = P(size == WidgetSize.Compact ? 4 : 6);

      rows = Math.Max(0, rows);
      headings = custom ? Math.Max(0, headings) : 0;
      if (!custom)
        rows = Math.Min(rows, MaxRows(size));

      int y = padding;
      Rectangle header = new Rectangle(padding, y, width - 2 * padding, headerHeight);
      y += headerHeight + gap;

      Rectangle hero = Rectangle.Empty, spark = Rectangle.Empty;
      if (!custom) {
        if (size == WidgetSize.Compact) {
          // The trend shares the headline's line, to its right.
          hero = new Rectangle(padding, y, width - 2 * padding, heroHeight);
          if (hasSpark) {
            int sparkWidth = (width - 2 * padding) * 2 / 5;
            spark = new Rectangle(width - padding - sparkWidth, y + heroHeight / 4, sparkWidth, heroHeight / 2);
          }
          y += heroHeight + gap;
        } else {
          hero = new Rectangle(padding, y, width - 2 * padding, heroHeight);
          y += heroHeight + gap / 2;
          if (hasSpark) {
            spark = new Rectangle(padding, y, width - 2 * padding, sparkHeight);
            y += sparkHeight + gap / 2;
          }
        }
      }

      int rowsTop = y;
      y += rows * rowHeight + headings * headingHeight;
      if (custom && rows == 0)
        y += 3 * rowHeight; // room for the hint on an empty Sensors widget
      y += padding - (rows > 0 ? P(2) : 0);
      return new WidgetLayout {
        Size = new Size(width, y),
        Padding = padding,
        Header = header,
        Hero = hero,
        Spark = spark,
        RowsTop = rowsTop,
        RowHeight = rowHeight,
        HeadingHeight = headingHeight,
        Rows = rows,
        Headings = headings,
        Scale = s
      };
    }
  }

  /// <summary>Snapping while a widget is dragged: to the edges of the screen and to the other widgets.</summary>
  public static class WidgetSnap {

    /// <summary>
    /// The top-left corner for <paramref name="proposed"/> after snapping each
    /// axis on its own to the nearest candidate within
    /// <paramref name="threshold"/> pixels: the working-area edges (inset by
    /// <paramref name="margin"/>), and the other widgets, side by side with
    /// <paramref name="gap"/> between them or edge-aligned when stacked.
    /// </summary>
    public static Point Snap(Rectangle proposed, IReadOnlyList<Rectangle> workAreas, IReadOnlyList<Rectangle> others,
      int threshold, int gap, int margin) {
      int bestX = proposed.X, bestY = proposed.Y;
      int bestDx = threshold + 1, bestDy = threshold + 1;

      void TryX(int candidate) {
        int d = Math.Abs(candidate - proposed.X);
        if (d < bestDx) {
          bestDx = d;
          bestX = candidate;
        }
      }
      void TryY(int candidate) {
        int d = Math.Abs(candidate - proposed.Y);
        if (d < bestDy) {
          bestDy = d;
          bestY = candidate;
        }
      }

      foreach (Rectangle area in workAreas) {
        // Only the screen the widget is on (or near).
        Rectangle near = Rectangle.Inflate(area, threshold, threshold);
        if (!near.IntersectsWith(proposed))
          continue;
        TryX(area.Left + margin);
        TryX(area.Right - margin - proposed.Width);
        TryY(area.Top + margin);
        TryY(area.Bottom - margin - proposed.Height);
      }

      foreach (Rectangle other in others) {
        bool verticalOverlap = proposed.Top < other.Bottom + threshold && proposed.Bottom > other.Top - threshold;
        bool horizontalOverlap = proposed.Left < other.Right + threshold && proposed.Right > other.Left - threshold;
        if (verticalOverlap) {
          // Side by side.
          TryX(other.Right + gap);
          TryX(other.Left - gap - proposed.Width);
        }
        if (horizontalOverlap) {
          // Stacked.
          TryY(other.Bottom + gap);
          TryY(other.Top - gap - proposed.Height);
        }
        bool stacked = horizontalOverlap && (Math.Abs(proposed.Top - (other.Bottom + gap)) <= threshold ||
          Math.Abs(proposed.Bottom + gap - other.Top) <= threshold);
        bool beside = verticalOverlap && (Math.Abs(proposed.Left - (other.Right + gap)) <= threshold ||
          Math.Abs(proposed.Right + gap - other.Left) <= threshold);
        if (stacked) {
          // Line up the edges of a column.
          TryX(other.Left);
          TryX(other.Right - proposed.Width);
        }
        if (beside) {
          // Line up the tops and bottoms of a row.
          TryY(other.Top);
          TryY(other.Bottom - proposed.Height);
        }
      }
      return new Point(bestX, bestY);
    }
  }

  /// <summary>Identifies a monitor configuration, so positions can be remembered per setup.</summary>
  public static class MonitorLayout {

    /// <summary>
    /// A short stable key ("m" and 8 hex digits) for a set of monitors, from
    /// their bounds and DPI, independent of the order Windows lists them in.
    /// Not string.GetHashCode, which changes from run to run.
    /// </summary>
    public static string Key(IEnumerable<(Rectangle Bounds, int Dpi)> monitors) {
      List<string> parts = new List<string>();
      foreach ((Rectangle bounds, int dpi) in monitors)
        parts.Add(string.Format(CultureInfo.InvariantCulture, "{0},{1},{2},{3}@{4}", bounds.X, bounds.Y,
          bounds.Width, bounds.Height, dpi));
      parts.Sort(StringComparer.Ordinal);
      uint hash = 2166136261;
      foreach (byte b in Encoding.UTF8.GetBytes(string.Join(";", parts))) {
        hash ^= b;
        hash *= 16777619;
      }
      return "m" + hash.ToString("x8", CultureInfo.InvariantCulture);
    }
  }

  /// <summary>Where a widget goes when it is shown or the monitors change.</summary>
  public static class WidgetPlacement {

    /// <summary>
    /// The remembered spot for this configuration; else the last spot if it
    /// is still on a screen; else <paramref name="fallback"/>. The result is
    /// always kept on a screen.
    /// </summary>
    public static Point Resolve(WidgetConfig config, string layoutKey, IReadOnlyList<Rectangle> workAreas,
      Size size, Point fallback) {
      if (config.Positions.TryGetValue(layoutKey, out Point remembered))
        return KeepOnScreen(new Rectangle(remembered, size), workAreas);
      if (config.LastPosition.HasValue && IsVisible(new Rectangle(config.LastPosition.Value, size), workAreas))
        return KeepOnScreen(new Rectangle(config.LastPosition.Value, size), workAreas);
      return KeepOnScreen(new Rectangle(fallback, size), workAreas);
    }

    /// <summary>True when enough of the widget is on some screen to see and grab it.</summary>
    public static bool IsVisible(Rectangle bounds, IReadOnlyList<Rectangle> workAreas) {
      int needW = Math.Min(32, bounds.Width), needH = Math.Min(32, bounds.Height);
      foreach (Rectangle area in workAreas) {
        Rectangle overlap = Rectangle.Intersect(area, bounds);
        if (overlap.Width >= needW && overlap.Height >= needH)
          return true;
      }
      return false;
    }

    /// <summary>Moves the widget fully inside the screen it overlaps most (or the first one).</summary>
    public static Point KeepOnScreen(Rectangle bounds, IReadOnlyList<Rectangle> workAreas) {
      if (workAreas.Count == 0)
        return bounds.Location;
      Rectangle best = workAreas[0];
      long bestArea = -1;
      foreach (Rectangle area in workAreas) {
        Rectangle overlap = Rectangle.Intersect(area, bounds);
        long a = overlap.IsEmpty ? 0 : (long)overlap.Width * overlap.Height;
        if (a > bestArea) {
          bestArea = a;
          best = area;
        }
      }
      if (bestArea == 0) {
        // Nowhere on a screen: the nearest screen by centre.
        long bestDistance = long.MaxValue;
        Point centre = new Point(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2);
        foreach (Rectangle area in workAreas) {
          long dx = Math.Max(area.Left - centre.X, Math.Max(0, centre.X - area.Right));
          long dy = Math.Max(area.Top - centre.Y, Math.Max(0, centre.Y - area.Bottom));
          long distance = dx * dx + dy * dy;
          if (distance < bestDistance) {
            bestDistance = distance;
            best = area;
          }
        }
      }
      int x = Math.Max(best.Left, Math.Min(bounds.X, best.Right - bounds.Width));
      int y = Math.Max(best.Top, Math.Min(bounds.Y, best.Bottom - bounds.Height));
      return new Point(x, y);
    }

    /// <summary>
    /// A first place for the n-th new widget: a column at the right of the
    /// primary screen, below the widgets already there.
    /// </summary>
    public static Point Default(Rectangle primaryWorkArea, IReadOnlyList<Rectangle> existing, Size size, int margin,
      int gap) {
      int x = primaryWorkArea.Right - margin - size.Width;
      int y = primaryWorkArea.Top + margin;
      bool moved = true;
      while (moved) {
        moved = false;
        Rectangle candidate = new Rectangle(x, y, size.Width, size.Height);
        foreach (Rectangle other in existing) {
          if (Rectangle.Inflate(other, gap / 2, gap / 2).IntersectsWith(candidate)) {
            y = other.Bottom + gap;
            moved = true;
          }
        }
        if (y + size.Height > primaryWorkArea.Bottom - margin) {
          // The column is full: start another to its left.
          x -= size.Width + gap;
          y = primaryWorkArea.Top + margin;
          if (x < primaryWorkArea.Left)
            return new Point(primaryWorkArea.Left + margin, primaryWorkArea.Top + margin);
          moved = true;
        }
      }
      return new Point(x, y);
    }
  }

  /// <summary>Decides when a full-screen program covers a monitor, so widgets there step aside.</summary>
  public static class FullScreenRule {

    // SHQueryUserNotificationState results.
    public const int Busy = 2;
    public const int RunningD3DFullScreen = 3;
    public const int PresentationMode = 4;

    /// <summary>
    /// The monitor taken by a full-screen program, or null. The shell says so
    /// for exclusive full screen and presentations; a borderless game shows as
    /// a foreground window that covers its whole monitor (not the desktop or
    /// the taskbar itself, and not a maximized window with a title bar, which
    /// covers it when the taskbar hides itself).
    /// </summary>
    public static Rectangle? Covered(int notificationState, Rectangle? foreground, Rectangle foregroundMonitor,
      bool foregroundIsShell, bool foregroundHasTitleBar = false) {
      if (foregroundIsShell)
        return null;
      if (notificationState == RunningD3DFullScreen || notificationState == PresentationMode)
        return foregroundMonitor.IsEmpty ? (Rectangle?)null : foregroundMonitor;
      // "Busy" alone decides nothing: the shell also says it for a
      // full-screen overlay that is not in front (a screen recorder's frame,
      // a remote control tool), and the widgets then vanished while an
      // ordinary window was being used. The window in front has to cover
      // its monitor, as below.
      if (foreground.HasValue && !foregroundMonitor.IsEmpty && !foregroundHasTitleBar &&
        foreground.Value.Contains(foregroundMonitor))
        return foregroundMonitor;
      return null;
    }
  }
}
