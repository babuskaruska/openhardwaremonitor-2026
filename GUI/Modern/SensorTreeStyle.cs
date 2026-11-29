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
using OpenHardwareMonitor.Hardware;

namespace OpenHardwareMonitor.GUI.Modern {

  /// <summary>
  /// The Sensors page in the Bench language: caption column heads, devices
  /// as raised bands with a hairline above, sensor groups in caption type,
  /// readings right-aligned in figure type, an inline meter under load-like
  /// readings, hover and an ink selection mark. Everything is drawn through
  /// the tree's own hooks, so the list keeps its editing, drag and plot
  /// features.
  /// </summary>
  public sealed class SensorTreeStyle {

    private readonly TreeViewAdv tree;
    private readonly Theme theme;
    private readonly NodeTextBox nameControl;
    private readonly TreeColumn valueColumn;
    private TreeNodeAdv? hot;
    private Font? hardwareFont, typeFont, valueFont, secondaryFont;
    private int fontDpi;

    private SensorTreeStyle(TreeViewAdv tree, Theme theme, NodeTextBox nameControl,
      TreeColumn valueColumn) {
      this.tree = tree;
      this.theme = theme;
      this.nameControl = nameControl;
      this.valueColumn = valueColumn;
    }

    /// <summary>
    /// Styles <paramref name="tree"/>. <paramref name="valueControls"/> are the
    /// text boxes of the value, min and max columns, which become right-aligned.
    /// </summary>
    public static SensorTreeStyle Attach(TreeViewAdv tree, Theme theme, NodeTextBox nameControl,
      NodeTextBox[] valueControls) {
      TreeColumn valueColumn = valueControls.Length > 0 && valueControls[0].ParentColumn != null
        ? valueControls[0].ParentColumn : tree.Columns[Math.Min(1, tree.Columns.Count - 1)];
      SensorTreeStyle style = new SensorTreeStyle(tree, theme, nameControl, valueColumn);
      int dpi = tree.DeviceDpi;

      tree.BackColor = theme.Background;
      tree.ForeColor = theme.Text;
      tree.LineColor = theme.Border;
      tree.GridLineStyle = GridLineStyle.None;
      tree.ShowLines = false;
      tree.BorderStyle = BorderStyle.None;
      tree.FullRowSelect = true;
      tree.SelectionColor = theme.Selection;
      tree.SelectionMarkColor = theme.Accent;

      TreeColumn.FlatHeaders = true;
      TreeColumn.CaptionHeaders = true;
      TreeColumn.HeaderBackground = theme.Background;
      TreeColumn.HeaderForeground = theme.Text;
      style.ApplyMetrics();
      // Also once the handle exists: a window that opens on a monitor with
      // another scale than the primary one gets its DPI only then.
      tree.DpiChangedAfterParent += delegate { style.ApplyMetrics(); };
      tree.HandleCreated += delegate { style.ApplyMetrics(); };

      foreach (NodeTextBox control in valueControls) {
        control.TextAlign = HorizontalAlignment.Right;
        if (control.ParentColumn != null)
          control.ParentColumn.TextAlign = HorizontalAlignment.Right;
      }

      tree.RowDraw += style.OnRowDraw;
      tree.MouseMove += style.OnMouseMove;
      tree.MouseLeave += delegate { style.SetHot(null); };
      foreach (Control child in tree.Controls)
        if (child is ScrollBar)
          theme.ApplyScrollbars(child);
      return style;
    }

    /// <summary>
    /// The list font, row height and header for the list's DPI. Point-sized
    /// fonts follow the system DPI only, so on a second monitor with another
    /// scale the rows and the header disagreed; pixel fonts made for the
    /// list's own DPI keep them together.
    /// </summary>
    private void ApplyMetrics() {
      int dpi = tree.DeviceDpi;
      if (dpi == metricsDpi)
        return;
      metricsDpi = dpi;
      // The previous fonts are left to the collector: the tree's measuring
      // context and node controls may still hold them until the next layout.
      listFont = Theme.CreateFont(Theme.TextFamily, 9.5f, FontStyle.Regular, dpi);
      tree.Font = listFont;
      tree.RowHeight = listFont.Height + (int)Math.Round(14 * dpi / 96f);
      TreeColumn.HeaderFont = Theme.CaptionFont(dpi, 7.5f);
      tree.SetColumnHeaderHeight((int)Math.Round(30 * dpi / 96f));
      fontDpi = 0;
      tree.Invalidate();
    }

    private Font? listFont;
    private int metricsDpi;

    private void EnsureFonts() {
      if (fontDpi == tree.DeviceDpi && hardwareFont != null)
        return;
      foreach (Font? font in new[] { hardwareFont, typeFont, valueFont, secondaryFont })
        font?.Dispose();
      int dpi = tree.DeviceDpi;
      fontDpi = dpi;
      hardwareFont = Theme.CreateFont(Theme.SemiboldFamily, 10f, FontStyle.Regular, dpi);
      typeFont = Theme.CaptionFont(dpi, 7.5f);
      valueFont = Theme.CreateFont(Theme.FigureFamily, 10f, FontStyle.Regular, dpi);
      secondaryFont = Theme.CreateFont(Theme.FigureFamily, 9.5f, FontStyle.Regular, dpi);
    }

    /// <summary>
    /// Fonts and colours per row. Call from every text box's DrawText event
    /// before application rules (plot colours, hidden sensors) are applied.
    /// </summary>
    public void StyleText(object? sender, DrawEventArgs e) {
      EnsureFonts();
      bool isName = ReferenceEquals(sender, nameControl);
      bool selected = e.Context.DrawSelection != DrawSelectionMode.None;
      object? tag = e.Node.Tag;
      if (tag is HardwareNode) {
        if (isName)
          e.Font = hardwareFont!;
        e.TextColor = theme.Text;
      } else if (tag is TypeNode) {
        if (isName) {
          e.Font = typeFont!;
          e.Text = Theme.Caption(e.Text ?? "");
        }
        e.TextColor = theme.TextTertiary;
      } else if (tag is SensorNode) {
        if (isName) {
          e.TextColor = selected ? theme.Text : theme.TextSecondary;
        } else {
          bool primary = sender is NodeTextBox box && box.ParentColumn == valueColumn;
          e.Font = primary ? valueFont! : secondaryFont!;
          // An estimate reads quieter than a measurement (its mark says EST).
          bool estimate = primary && ((SensorNode)tag).Sensor.Source == SensorSource.Estimated;
          e.TextColor = primary && !estimate ? theme.Text : theme.TextSecondary;
        }
      } else {
        e.TextColor = theme.Text;
        if (isName)
          e.Font = hardwareFont!;
      }
    }

    private void OnRowDraw(object? sender, TreeViewRowDrawEventArgs e) {
      Graphics g = e.Graphics;
      Rectangle row = new Rectangle(0, e.RowRect.Y, tree.ClientSize.Width, e.RowRect.Height);
      object? tag = e.Node.Tag;
      if (tag is HardwareNode) {
        // A device reads as a band, with a hairline that starts its section.
        g.FillRectangle(PaintCache.Brush(theme.Surface), row);
        g.DrawLine(PaintCache.Pen(theme.Border, 1), row.Left, row.Top, row.Right, row.Top);
      }
      if (e.Node == hot && !e.Node.IsSelected)
        g.FillRectangle(PaintCache.Brush(ColorMath.WithAlpha(theme.SurfaceHover, 0.9f)), row);

      // Load, fan duty and levels get a hairline meter under the value.
      if (tag is SensorNode sensorNode && valueColumn.IsVisible) {
        ISensor sensor = sensorNode.Sensor;
        if ((sensor.SensorType == SensorType.Load || sensor.SensorType == SensorType.Control ||
          sensor.SensorType == SensorType.Level) && sensor.Value.HasValue) {
          int left = -tree.OffsetX;
          foreach (TreeColumn column in tree.Columns) {
            if (column == valueColumn)
              break;
            if (column.IsVisible)
              left += column.Width;
          }
          int pad = (int)Math.Round(8 * tree.DeviceDpi / 96f);
          int width = valueColumn.Width - 2 * pad;
          if (width > 8) {
            float fraction = Math.Max(0, Math.Min(1, sensor.Value.Value / 100f));
            int y = row.Bottom - Math.Max(3, row.Height / 8);
            int height = Math.Max(2, (int)Math.Round(2 * tree.DeviceDpi / 96f));
            g.FillRectangle(PaintCache.Brush(theme.SurfaceSunken), left + pad, y, width, height);
            g.FillRectangle(PaintCache.Brush(theme.Signal), left + pad, y, width * fraction, height);
          }
        }
      }
    }

    private void OnMouseMove(object? sender, MouseEventArgs e) {
      SetHot(tree.GetNodeAt(e.Location));
    }

    private void SetHot(TreeNodeAdv? node) {
      if (node == hot)
        return;
      hot = node;
      tree.Invalidate();
    }
  }
}
