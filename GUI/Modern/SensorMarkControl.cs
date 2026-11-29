/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Drawing;
using System.Windows.Forms;
using Aga.Controls.Tree;
using Aga.Controls.Tree.NodeControls;

namespace OpenHardwareMonitor.GUI.Modern {

  /// <summary>
  /// A small caption before a reading on the Sensors page: EST for an
  /// estimate, CAL for a corrected reading, and STUCK, GAPS, JUMPS or RANGE
  /// in amber when recent readings look wrong. A plain measured reading has
  /// no mark and takes no room, so the list stays quiet. The tooltip
  /// explains it in words.
  /// </summary>
  internal sealed class SensorMarkControl : NodeControl {

    private const TextFormatFlags Flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix |
      TextFormatFlags.SingleLine | TextFormatFlags.PreserveGraphicsTranslateTransform |
      TextFormatFlags.VerticalCenter | TextFormatFlags.Left;

    private readonly Func<Theme?> theme;
    private Font? font;
    private int fontDpi;

    public SensorMarkControl(Func<Theme?> theme) {
      this.theme = theme;
    }

    /// <summary>Off hides every mark (Settings › Appearance › Sensor list).</summary>
    public bool Enabled { get; set; } = true;

    private Font CaptionFont(int dpi) {
      if (font == null || fontDpi != dpi) {
        font?.Dispose();
        fontDpi = dpi;
        font = Theme.CaptionFont(dpi, 7f);
      }
      return font;
    }

    private static string? MarkFor(TreeNodeAdv node, out bool warning) {
      warning = false;
      return node.Tag is SensorNode s ? SensorText.Mark(s.Sensor, out warning) : null;
    }

    public override Size MeasureSize(TreeNodeAdv node, DrawContext context) {
      if (!Enabled)
        return Size.Empty;
      string? mark = MarkFor(node, out bool warning);
      if (mark == null)
        return Size.Empty;
      int dpi = Parent?.DeviceDpi ?? 96;
      Size text = TextRenderer.MeasureText(mark, CaptionFont(dpi), Size.Empty, Flags);
      int dot = warning ? Px(dpi, 9) : 0;
      return new Size(Px(dpi, 8) + dot + text.Width + Px(dpi, 4), text.Height);
    }

    public override void Draw(TreeNodeAdv node, DrawContext context) {
      Theme? t = theme();
      if (!Enabled || t == null)
        return;
      string? mark = MarkFor(node, out bool warning);
      if (mark == null)
        return;
      int dpi = Parent?.DeviceDpi ?? 96;
      Rectangle r = context.Bounds;
      int x = r.X + Px(dpi, 8);
      Color color = warning ? t.Warm : t.TextTertiary;
      if (warning) {
        int d = Px(dpi, 5);
        context.Graphics.FillRectangle(PaintCache.Brush(color), x, r.Y + (r.Height - d) / 2, d, d);
        x += Px(dpi, 9);
      }
      TextRenderer.DrawText(context.Graphics, mark, CaptionFont(dpi),
        new Rectangle(x, r.Y, Math.Max(0, r.Right - x), r.Height), color, Flags);
    }

    private static int Px(int dpi, float logical) {
      return (int)Math.Round(logical * dpi / 96f);
    }

    protected override void Dispose(bool disposing) {
      if (disposing)
        font?.Dispose();
      base.Dispose(disposing);
    }
  }

  /// <summary>Sensor tooltips on every column of the Sensors page.</summary>
  internal sealed class SensorToolTipProvider : IToolTipProvider {
    public string? GetToolTip(TreeNodeAdv node, NodeControl nodeControl) {
      return node.Tag is SensorNode s ? s.ToolTip : null;
    }
  }
}
