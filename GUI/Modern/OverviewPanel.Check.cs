/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace OpenHardwareMonitor.GUI.Modern {

  /// <summary>
  /// "Check my PC" on the overview header, to the left of the PC power
  /// readout: a small outlined button with a check mark in the accent
  /// colour. On a narrow window it shortens to "Check", then to the mark.
  /// </summary>
  partial class OverviewPanel {

    /// <summary>Raised when Check my PC is clicked.</summary>
    public event EventHandler? CheckRequested;

    /// <summary>Whether the header shows Check my PC.</summary>
    public bool ShowCheckButton {
      get { return header.ShowCheck; }
      set { header.ShowCheck = value; }
    }

    /// <summary>While a check runs the button reads "Checking…" and ignores clicks.</summary>
    public bool CheckBusy {
      get { return header.CheckBusy; }
      set { header.CheckBusy = value; }
    }
  }

  partial class OverviewHeader {

    internal static string CheckText => Tr("Check my PC");
    private static string CheckShortText => Tr("Check");
    private static string CheckBusyText => Tr("Checking…");

    private Rectangle checkBounds;
    private bool checkHover, showCheck, checkBusy;
    private Font? checkFont;
    private int checkDpi;

    public event EventHandler? CheckClicked;

    public bool ShowCheck {
      get { return showCheck; }
      set {
        if (showCheck == value)
          return;
        showCheck = value;
        Invalidate();
      }
    }

    public bool CheckBusy {
      get { return checkBusy; }
      set {
        if (checkBusy == value)
          return;
        checkBusy = value;
        Invalidate();
      }
    }

    /// <summary>Where the button is drawn, for tests and renders; empty when hidden.</summary>
    internal Rectangle CheckBounds {
      get { return checkBounds; }
    }

    private void SetCheckHover(bool value) {
      if (checkHover == value)
        return;
      checkHover = value;
      if (!checkBounds.IsEmpty)
        Invalidate(checkBounds);
    }

    private void EnsureCheckFont() {
      if (checkFont != null && checkDpi == DeviceDpi)
        return;
      checkFont?.Dispose();
      checkDpi = DeviceDpi;
      checkFont = Theme.CreateFont(Theme.SemiboldFamily, 9.5f, FontStyle.Regular, DeviceDpi);
    }

    private void DisposeCheckFont() {
      checkFont?.Dispose();
      checkFont = null;
    }

    void IUiCacheOwner.ReleaseCaches() {
      DisposePowerFonts();
      DisposeCheckFont();
    }

    private float MarkSize => S(14);

    private float CheckWidth(string? text) {
      EnsureCheckFont();
      float pad = S(12);
      if (text == null)
        return pad + MarkSize + pad;
      return pad + MarkSize + S(8) + TextRenderer.MeasureText(text, checkFont!, Size.Empty, Flags).Width + S(14);
    }

    /// <summary>The room the full button takes, so the power readout makes way for it first.</summary>
    private float CheckReserve(Graphics g) {
      return showCheck ? CheckWidth(checkBusy ? CheckBusyText : CheckText) + S(10) : 0;
    }

    /// <summary>Draws the button right-aligned just left of <paramref name="right"/>; it shortens or hides when there is no room.</summary>
    private void DrawCheck(Graphics g, float right, float top, float height, float leftExtent) {
      checkBounds = Rectangle.Empty;
      if (!showCheck)
        return;
      right -= S(10);
      float available = right - leftExtent - S(16);
      string full = checkBusy ? CheckBusyText : CheckText;
      string? text = full;
      float width = CheckWidth(text);
      if (width > available) {
        text = checkBusy ? CheckBusyText : CheckShortText;
        width = CheckWidth(text);
      }
      if (width > available) {
        text = null;
        width = CheckWidth(null);
      }
      if (width > available)
        return;
      RectangleF box = new RectangleF(right - width, top, width, height);
      if (pressed == 6)
        box.Inflate(-S(1), -S(1));
      checkBounds = Rectangle.Ceiling(box);
      AccessibleCheck(full);

      Color accent = theme.Accent;
      Color fill = Theme.Blend(theme.Background, accent, checkHover ? (theme.IsDark ? 0.20f : 0.14f) : (theme.IsDark ? 0.10f : 0.07f));
      SmoothingMode mode = g.SmoothingMode;
      g.SmoothingMode = SmoothingMode.AntiAlias;
      using (GraphicsPath path = Theme.RoundedRect(new RectangleF(box.X + 0.5f, box.Y + 0.5f, box.Width - 1, box.Height - 1),
        S(Theme.RadiusControl))) {
        g.FillPath(PaintCache.Brush(fill), path);
        g.DrawPath(PaintCache.Pen(Theme.Blend(theme.Background, accent, checkHover ? 0.85f : 0.6f), Math.Max(1f, S(1))), path);
      }

      // The mark: a ring with a check, or three dots while busy.
      float mark = MarkSize;
      RectangleF ring = new RectangleF(box.Left + S(12), box.Top + (box.Height - mark) / 2, mark, mark);
      using (Pen pen = new Pen(accent, Math.Max(1.4f, S(1.6f))) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round }) {
        g.DrawEllipse(pen, ring);
        if (checkBusy) {
          float d = Math.Max(1.5f, S(2));
          for (int i = -1; i <= 1; i++)
            g.FillEllipse(PaintCache.Brush(accent), ring.X + ring.Width / 2 + i * S(3.5f) - d / 2, ring.Y + ring.Height / 2 - d / 2, d, d);
        } else {
          g.DrawLines(pen, new[] {
            new PointF(ring.Left + mark * 0.28f, ring.Top + mark * 0.52f),
            new PointF(ring.Left + mark * 0.44f, ring.Top + mark * 0.68f),
            new PointF(ring.Left + mark * 0.73f, ring.Top + mark * 0.36f)
          });
        }
      }
      g.SmoothingMode = mode;
      if (text != null) {
        Color ink = Theme.Blend(accent, theme.Text, theme.IsDark ? 0.35f : 0.45f);
        TextRenderer.DrawText(g, text, checkFont!, new Rectangle((int)(ring.Right + S(8)), (int)box.Top,
          (int)(box.Right - ring.Right - S(8)), (int)box.Height), ink,
          Flags | TextFormatFlags.VerticalCenter);
      }
    }

    private string accessibleCheck = "";

    private void AccessibleCheck(string text) {
      if (accessibleCheck == text)
        return;
      accessibleCheck = text;
      AccessibleDescription = text;
    }
  }
}
