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
using System.Windows.Forms;
using OpenHardwareMonitor.GUI.Modern;
using OpenHardwareMonitor.Hardware;

namespace OpenHardwareMonitor.GUI.Panels {

  /// <summary>Picks the sensor of a panel element: every sensor by hardware, with a search.</summary>
  internal sealed class SensorPickerDialog : ModernDialog {

    private readonly List<ISensor> sensors;
    private readonly ListBox list;
    private readonly ModernTextField search;
    private readonly Font rowFont, captionFont;

    public SensorPickerDialog(Theme theme, List<ISensor> sensors, ISensor? current)
      : base(theme, Tr("Choose a sensor"), Tr("The panel remembers the sensor itself, so renaming it later changes nothing.")) {
      this.sensors = sensors;
      rowFont = Theme.CreateFont(Theme.TextFamily, 9.5f, FontStyle.Regular, DeviceDpi);
      captionFont = Theme.CaptionFont(DeviceDpi);
      ClientSize = new Size(Px(560), Px(620));
      MinimumSize = new Size(Px(420), Px(400));

      Panel content = new Panel { BackColor = theme.Background, Padding = new Padding(Px(24), Px(4), Px(24), Px(8)) };
      search = new ModernTextField { Theme = theme, Dock = DockStyle.Top, TextAlign = HorizontalAlignment.Left,
        Placeholder = Tr("Search sensors"), AccessibleName = Tr("Search sensors"), Height = Px(32) };
      search.TextChanged += delegate { Fill(); };
      list = new ListBox {
        Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, BackColor = theme.Surface, ForeColor = theme.Text,
        DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = Px(30), IntegralHeight = false, AccessibleName = Tr("Sensors")
      };
      list.DrawItem += DrawItem;
      list.DoubleClick += delegate {
        if (list.SelectedItem is ISensor) {
          DialogResult = DialogResult.OK;
          Close();
        }
      };
      Panel gap = new Panel { Dock = DockStyle.Top, Height = Px(10), BackColor = theme.Background };
      content.Controls.Add(list);
      content.Controls.Add(gap);
      content.Controls.Add(search);
      SetContent(content);
      AddButton(Tr("Choose"), ButtonKind.Primary, () => {
        if (list.SelectedItem is ISensor) {
          DialogResult = DialogResult.OK;
          Close();
        }
      });
      AddButton(Tr("Cancel"), ButtonKind.Secondary, () => {
        DialogResult = DialogResult.Cancel;
        Close();
      });
      Fill();
      if (current != null)
        list.SelectedItem = current;
      ActiveControl = search;
    }

    public ISensor? Sensor {
      get { return list.SelectedItem as ISensor; }
    }

    private void Fill() {
      string query = search.Text.Trim();
      list.BeginUpdate();
      list.Items.Clear();
      IHardware? last = null;
      foreach (ISensor s in sensors) {
        string text = s.Hardware?.Name + " " + s.Name + " " + s.DefaultName + " " + s.SensorType + " " +
          SensorTypeInfo.Title(s.SensorType, false) + (s.Hardware?.HardwareType == HardwareType.HDD ? " " + Tr("drive disk storage") : "");
        if (query.Length > 0 && text.IndexOf(query, StringComparison.CurrentCultureIgnoreCase) < 0)
          continue;
        if (s.Hardware != last) {
          list.Items.Add(s.Hardware?.Name ?? "");
          last = s.Hardware;
        }
        list.Items.Add(s);
      }
      list.EndUpdate();
    }

    private void DrawItem(object? sender, DrawItemEventArgs e) {
      if (e.Index < 0)
        return;
      object item = list.Items[e.Index];
      bool selected = (e.State & DrawItemState.Selected) != 0 && item is ISensor;
      e.Graphics.FillRectangle(PaintCache.Brush(selected ? UiTheme.Selection : UiTheme.Surface), e.Bounds);
      Rectangle b = Rectangle.Inflate(e.Bounds, -Px(10), 0);
      const TextFormatFlags flags = TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix |
        TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine;
      if (item is ISensor s) {
        string value = s.Value.HasValue ? s.Value.Value.ToString("0.#", CultureInfo.CurrentCulture) + " " +
          SensorTypeInfo.Unit(s.SensorType) : "–";
        Size vs = TextRenderer.MeasureText(value, rowFont);
        TextRenderer.DrawText(e.Graphics, s.Name + (s.Name != s.DefaultName ? "  (" + s.DefaultName + ")" : ""), rowFont,
          new Rectangle(b.X + Px(12), b.Y, b.Width - vs.Width - Px(110), b.Height), UiTheme.Text, flags);
        TextRenderer.DrawText(e.Graphics, Theme.Caption(SensorTypeInfo.Title(s.SensorType, false)), captionFont,
          new Rectangle(b.Right - vs.Width - Px(100), b.Y, Px(90), b.Height), UiTheme.TextTertiary, flags);
        TextRenderer.DrawText(e.Graphics, value, rowFont, new Rectangle(b.Right - vs.Width, b.Y, vs.Width, b.Height),
          UiTheme.TextSecondary, flags | TextFormatFlags.Right);
      } else {
        TextRenderer.DrawText(e.Graphics, Theme.Caption(item.ToString() ?? ""), captionFont, b, UiTheme.TextTertiary, flags);
      }
    }

    protected override void Dispose(bool disposing) {
      if (disposing) {
        rowFont.Dispose();
        captionFont.Dispose();
      }
      base.Dispose(disposing);
    }
  }
}
