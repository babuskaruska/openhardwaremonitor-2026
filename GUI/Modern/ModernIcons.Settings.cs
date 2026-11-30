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
using System.Drawing.Imaging;

namespace OpenHardwareMonitor.GUI.Modern {

  /// <summary>The glyphs of the settings categories.</summary>
  public enum SettingsGlyph {
    General,
    Appearance,
    Access,
    Fans,
    Lighting,
    Alerts,
    Health,
    Energy,
    Network,
    Logging,
    Integrations,
    Updates,
    Data,
    About,
    Search,
    Trust,
    Games,
    Widgets
  }

  public static partial class ModernIcons {

    /// <summary>
    /// Draws a settings glyph into a square at any size and colour: the rail
    /// paints it live so the selected and hovered states can change its ink.
    /// </summary>
    public static void DrawSettingsGlyph(Graphics g, SettingsGlyph glyph, RectangleF box, Color color) {
      float s = box.Width / 16f;
      GraphicsState state = g.Save();
      g.SmoothingMode = SmoothingMode.AntiAlias;
      g.PixelOffsetMode = PixelOffsetMode.HighQuality;
      g.TranslateTransform(box.X, box.Y);
      using (Pen pen = new Pen(color, 1.35f * s))
      using (SolidBrush brush = new SolidBrush(color)) {
        pen.StartCap = LineCap.Round;
        pen.EndCap = LineCap.Round;
        pen.LineJoin = LineJoin.Round;
        Draw(glyph)(g, s, pen, brush);
      }
      g.Restore(state);
    }

    /// <summary>A bitmap of a settings glyph, for menus.</summary>
    public static Image SettingsGlyphImage(SettingsGlyph glyph, Color color, int dpi) {
      int size = Math.Max(16, (int)Math.Round(16 * dpi / 96f));
      Bitmap bitmap = new Bitmap(size, size, PixelFormat.Format32bppArgb);
      using (Graphics g = Graphics.FromImage(bitmap))
        DrawSettingsGlyph(g, glyph, new RectangleF(0, 0, size, size), color);
      return bitmap;
    }

    private static Glyph Draw(SettingsGlyph glyph) {
      switch (glyph) {
        case SettingsGlyph.General: return DrawSliders;
        case SettingsGlyph.Appearance: return DrawContrast;
        case SettingsGlyph.Access: return DrawShield;
        case SettingsGlyph.Fans: return DrawFan;
        case SettingsGlyph.Lighting: return DrawSun;
        case SettingsGlyph.Alerts: return DrawBell;
        case SettingsGlyph.Health: return DrawPulse;
        case SettingsGlyph.Energy: return DrawPlug;
        case SettingsGlyph.Network: return DrawArrows;
        case SettingsGlyph.Logging: return DrawDocument;
        case SettingsGlyph.Integrations: return DrawLink;
        case SettingsGlyph.Updates: return DrawRefresh;
        case SettingsGlyph.Data: return DrawArchive;
        case SettingsGlyph.About: return DrawInfo;
        case SettingsGlyph.Search: return DrawMagnifier;
        case SettingsGlyph.Trust: return DrawLock;
        case SettingsGlyph.Games: return DrawGamepad;
        case SettingsGlyph.Widgets: return DrawWidgets;
        default: return DrawDevice;
      }
    }

    /// <summary>A gamepad outline with a cross and two buttons.</summary>
    private static void DrawGamepad(Graphics g, float s, Pen pen, Brush brush) {
      Rounded(g, pen, 2.2f, 4.6f, 11.6f, 7.2f, 3.2f, s);
      g.DrawLine(pen, P(5.2f, 6.9f, s), P(5.2f, 9.5f, s));
      g.DrawLine(pen, P(3.9f, 8.2f, s), P(6.5f, 8.2f, s));
      g.FillEllipse(brush, R(9.6f, 6.6f, 1.5f, 1.5f, s));
      g.FillEllipse(brush, R(11, 8.3f, 1.5f, 1.5f, s));
    }

    private static void DrawContrast(Graphics g, float s, Pen pen, Brush brush) {
      g.DrawEllipse(pen, R(3.5f, 3.5f, 9, 9, s));
      g.FillPie(brush, 3.5f * s, 3.5f * s, 9 * s, 9 * s, 90, 180);
    }

    private static void DrawShield(Graphics g, float s, Pen pen, Brush brush) {
      using (GraphicsPath path = new GraphicsPath()) {
        path.AddLine(P(8, 2.8f, s), P(12.4f, 4.6f, s));
        path.AddBezier(P(12.4f, 4.6f, s), P(12.4f, 9.4f, s), P(11, 11.8f, s), P(8, 13.2f, s));
        path.AddBezier(P(8, 13.2f, s), P(5, 11.8f, s), P(3.6f, 9.4f, s), P(3.6f, 4.6f, s));
        path.CloseFigure();
        g.DrawPath(pen, path);
      }
      g.DrawLines(pen, new[] { P(6.1f, 8.1f, s), P(7.5f, 9.5f, s), P(10.1f, 6.7f, s) });
    }

    private static void DrawSun(Graphics g, float s, Pen pen, Brush brush) {
      g.DrawEllipse(pen, R(5.6f, 5.6f, 4.8f, 4.8f, s));
      for (int i = 0; i < 8; i++) {
        double a = i * Math.PI / 4;
        float c = (float)Math.Cos(a), n = (float)Math.Sin(a);
        g.DrawLine(pen, P(8 + c * 4.4f, 8 + n * 4.4f, s), P(8 + c * 5.6f, 8 + n * 5.6f, s));
      }
    }

    private static void DrawBell(Graphics g, float s, Pen pen, Brush brush) {
      using (GraphicsPath path = new GraphicsPath()) {
        path.AddLine(P(3.6f, 11.2f, s), P(4.8f, 9.6f, s));
        path.AddBezier(P(4.8f, 9.6f, s), P(4.8f, 4.2f, s), P(6, 3.4f, s), P(8, 3.4f, s));
        path.AddBezier(P(8, 3.4f, s), P(10, 3.4f, s), P(11.2f, 4.2f, s), P(11.2f, 9.6f, s));
        path.AddLine(P(11.2f, 9.6f, s), P(12.4f, 11.2f, s));
        path.CloseFigure();
        g.DrawPath(pen, path);
      }
      g.DrawArc(pen, R(6.6f, 11.4f, 2.8f, 2.2f, s), 0, 180);
    }

    private static void DrawPulse(Graphics g, float s, Pen pen, Brush brush) {
      g.DrawLines(pen, new[] {
        P(2.8f, 8.6f, s), P(5.4f, 8.6f, s), P(6.8f, 4.6f, s), P(9, 12, s), P(10.4f, 8.6f, s), P(13.2f, 8.6f, s)
      });
    }

    private static void DrawDocument(Graphics g, float s, Pen pen, Brush brush) {
      Rounded(g, pen, 4.2f, 2.8f, 7.6f, 10.4f, 1.2f, s);
      g.DrawLine(pen, P(6.2f, 6, s), P(9.8f, 6, s));
      g.DrawLine(pen, P(6.2f, 8.2f, s), P(9.8f, 8.2f, s));
      g.DrawLine(pen, P(6.2f, 10.4f, s), P(8.4f, 10.4f, s));
    }

    private static void DrawLink(Graphics g, float s, Pen pen, Brush brush) {
      g.DrawEllipse(pen, R(2.8f, 5.6f, 4.8f, 4.8f, s));
      g.DrawEllipse(pen, R(8.4f, 5.6f, 4.8f, 4.8f, s));
      g.FillEllipse(brush, R(4.4f, 7.2f, 1.6f, 1.6f, s));
      g.FillEllipse(brush, R(10, 7.2f, 1.6f, 1.6f, s));
    }

    private static void DrawRefresh(Graphics g, float s, Pen pen, Brush brush) {
      g.DrawArc(pen, R(3.6f, 3.6f, 8.8f, 8.8f, s), -60, 290);
      g.DrawLines(pen, new[] { P(10.2f, 3, s), P(10.6f, 4.6f, s), P(9, 5.2f, s) });
    }

    private static void DrawArchive(Graphics g, float s, Pen pen, Brush brush) {
      Rounded(g, pen, 3, 3.6f, 10, 3, 0.8f, s);
      Rounded(g, pen, 3.8f, 6.6f, 8.4f, 6.2f, 0.8f, s);
      g.DrawLine(pen, P(6.8f, 9, s), P(9.2f, 9, s));
    }

    private static void DrawInfo(Graphics g, float s, Pen pen, Brush brush) {
      g.DrawEllipse(pen, R(3, 3, 10, 10, s));
      g.DrawLine(pen, P(8, 7.4f, s), P(8, 10.8f, s));
      g.FillEllipse(brush, R(7.25f, 4.9f, 1.5f, 1.5f, s));
    }

    private static void DrawLock(Graphics g, float s, Pen pen, Brush brush) {
      Rounded(g, pen, 3.8f, 7.2f, 8.4f, 6, 1, s);
      g.DrawArc(pen, R(5.4f, 2.8f, 5.2f, 6.8f, s), 180, 180);
      g.DrawLine(pen, P(5.4f, 6.2f, s), P(5.4f, 7.2f, s));
      g.DrawLine(pen, P(10.6f, 6.2f, s), P(10.6f, 7.2f, s));
      g.FillEllipse(brush, R(7.25f, 9.3f, 1.5f, 1.5f, s));
    }

    private static void DrawMagnifier(Graphics g, float s, Pen pen, Brush brush) {
      g.DrawEllipse(pen, R(3.2f, 3.2f, 7, 7, s));
      g.DrawLine(pen, P(9.3f, 9.3f, s), P(12.8f, 12.8f, s));
    }
  }
}
