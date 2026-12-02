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
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using OpenHardwareMonitor.Hardware.Stress;

namespace OpenHardwareMonitor.Utilities {

  /// <summary>
  /// Draws a stability certificate as a PNG with System.Drawing, in the
  /// look of the HTML copy: dark graphite, a teal accent, plain type, the
  /// verdict, the system and the results, and a temperature chart. The Test
  /// page may use <see cref="Render(StressCertificate, int)"/> for a preview;
  /// the application sets <see cref="StressService.CertificateImageWriter"/>
  /// to <see cref="Save"/>.
  /// </summary>
  public static class StressCertificateImage {

    private static readonly Color Background = Color.FromArgb(0x0E, 0x0F, 0x11);
    private static readonly Color Surface = Color.FromArgb(0x16, 0x17, 0x1A);
    private static readonly Color Border = Color.FromArgb(0x26, 0x28, 0x2D);
    private static readonly Color Text = Color.FromArgb(0xEC, 0xEB, 0xE7);
    private static readonly Color Text2 = Color.FromArgb(0xA3, 0xA2, 0x9C);
    private static readonly Color Text3 = Color.FromArgb(0x84, 0x83, 0x7F);
    private static readonly Color Signal = Color.FromArgb(0x4F, 0xD1, 0xB5);
    private static readonly Color[] Lines = {
      Signal, Color.FromArgb(0xF2, 0xB3, 0x3D), Color.FromArgb(0xFF, 0x5A, 0x4E)
    };

    /// <summary>Writes the PNG; returns false when it could not be drawn.</summary>
    public static bool Save(StressCertificate certificate, string path) {
      Hardware.Maintenance.DataPathGuard.Check(path);
      using Bitmap image = Render(certificate, 1200);
      image.Save(path, ImageFormat.Png);
      return true;
    }

    /// <summary>The certificate drawn <paramref name="width"/> pixels wide (the height follows the content).</summary>
    public static Bitmap Render(StressCertificate c, int width = 1200) {
      float scale = width / 1200f;
      int rows = Math.Max(c.System.Count, c.Results.Count);
      int height = (int)((300 + rows * 30 + 60 + 300 + Math.Min(4, c.Notes.Count) * 26 + 80) * scale);
      var bitmap = new Bitmap(width, height, PixelFormat.Format32bppArgb);
      using Graphics g = Graphics.FromImage(bitmap);
      g.SmoothingMode = SmoothingMode.AntiAlias;
      g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
      g.ScaleTransform(scale, scale);
      g.Clear(Background);
      float w = 1200, y = 40;
      using var title = new Font("Segoe UI Semibold", 26, GraphicsUnit.Pixel);
      using var big = new Font("Segoe UI Semibold", 22, GraphicsUnit.Pixel);
      using var body = new Font("Segoe UI", 17, GraphicsUnit.Pixel);
      using var small = new Font("Segoe UI", 14, GraphicsUnit.Pixel);
      using var heading = new Font("Segoe UI Semibold", 13, GraphicsUnit.Pixel);
      using var text = new SolidBrush(Text);
      using var text2 = new SolidBrush(Text2);
      using var text3 = new SolidBrush(Text3);
      using var signal = new SolidBrush(Signal);
      using var border = new Pen(Border, 1);
      using var surface = new SolidBrush(Surface);

      // Mark and title.
      using (var path = Rounded(new RectangleF(48, y, 48, 48), 10)) {
        g.FillPath(surface, path);
        g.DrawPath(border, path);
      }
      using (var pen = new Pen(Signal, 3) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round })
        g.DrawLines(pen, new[] {
          new PointF(56, y + 31), new PointF(63, y + 31), new PointF(67, y + 18), new PointF(73, y + 37),
          new PointF(78, y + 13), new PointF(82, y + 31), new PointF(88, y + 31)
        });
      g.DrawString(Hardware.Stress.StressService.CertificateEnglishTitle(c), title, text, 112, y + 2);
      g.DrawString("OHM Bench · " + c.Id, body, text2, 113, y + 36);
      y += 90;

      // Verdict card.
      Card(g, surface, border, new RectangleF(48, y, w - 96, 110));
      g.FillEllipse(signal, 72, y + 30, 14, 14);
      string verdict = "Passed: " + KindName(c.Kind) + " · " + StressTextDuration(c.Duration.TotalSeconds);
      g.DrawString(verdict, big, text, 96, y + 22);
      g.DrawString(c.Summary, body, text2, 72, y + 60);
      g.DrawString("Issued " + c.IssuedUtc.ToString("d MMMM yyyy, HH:mm 'UTC'", CultureInfo.InvariantCulture) +
        " · version " + c.AppVersion, small, text3, 72, y + 84);
      y += 130;

      // System and results.
      float colWidth = (w - 96 - 20) / 2;
      float tableHeight = 50 + rows * 30;
      Table(g, surface, border, heading, body, text2, text, text3, new RectangleF(48, y, colWidth, tableHeight), "SYSTEM", c.System);
      Table(g, surface, border, heading, body, text2, text, text3, new RectangleF(48 + colWidth + 20, y, colWidth, tableHeight), "RESULTS", c.Results);
      y += tableHeight + 20;

      // Temperature chart.
      Card(g, surface, border, new RectangleF(48, y, w - 96, 280));
      g.DrawString("TEMPERATURES (°C)", heading, text3, 72, y + 18);
      Chart(g, c, new RectangleF(110, y + 50, w - 96 - 90, 180), small, text3, new[] { "cpu-temp", "gpu-temp", "gpu-hotspot" });
      y += 300;

      for (int i = 0; i < Math.Min(4, c.Notes.Count); i++) {
        g.DrawString("• " + c.Notes[i], small, text2, new RectangleF(56, y, w - 112, 26));
        y += 26;
      }
      g.DrawString("Checksum " + c.Checksum + " — shows whether the certificate's files were changed; it is not a signature.",
        small, text3, new RectangleF(48, y + 12, w - 96, 40));
      return bitmap;
    }

    private static string KindName(StressKind kind) {
      switch (kind) {
        case StressKind.Cpu: return "Processor";
        case StressKind.CpuCoreCycle: return "Processor, core by core";
        case StressKind.Memory: return "Memory";
        case StressKind.Gpu: return "Graphics card";
        default: return "Power";
      }
    }

    private static string StressTextDuration(double seconds) {
      long minutes = (long)Math.Round(seconds / 60);
      return minutes >= 60 && minutes % 60 == 0
        ? (minutes / 60).ToString(CultureInfo.InvariantCulture) + " h"
        : minutes.ToString(CultureInfo.InvariantCulture) + " min";
    }

    private static GraphicsPath Rounded(RectangleF r, float radius) {
      var path = new GraphicsPath();
      float d = radius * 2;
      path.AddArc(r.X, r.Y, d, d, 180, 90);
      path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
      path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
      path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
      path.CloseFigure();
      return path;
    }

    private static void Card(Graphics g, Brush fill, Pen border, RectangleF r) {
      using GraphicsPath path = Rounded(r, 12);
      g.FillPath(fill, path);
      g.DrawPath(border, path);
    }

    private static void Table(Graphics g, Brush fill, Pen border, Font heading, Font body, Brush keyBrush, Brush valueBrush,
      Brush headingBrush, RectangleF r, string title, IReadOnlyList<KeyValuePair<string, string>> rows) {
      Card(g, fill, border, r);
      g.DrawString(title, heading, headingBrush, r.X + 24, r.Y + 18);
      float y = r.Y + 46;
      using var format = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
      float keyWidth = r.Width * 0.45f;
      foreach (var row in rows) {
        g.DrawString(row.Key, body, keyBrush, new RectangleF(r.X + 24, y, keyWidth - 30, 26), format);
        g.DrawString(row.Value, body, valueBrush, new RectangleF(r.X + keyWidth, y, r.Width - keyWidth - 20, 26), format);
        y += 30;
      }
    }

    private static void Chart(Graphics g, StressCertificate c, RectangleF r, Font font, Brush label, string[] ids) {
      var lines = new List<StressSeries>();
      foreach (string id in ids)
        foreach (StressSeries s in c.Series)
          if (s.Id == id)
            lines.Add(s);
      double min = double.MaxValue, max = double.MinValue;
      int count = 0;
      foreach (StressSeries s in lines) {
        count = Math.Max(count, s.Values.Count);
        foreach (float v in s.Values)
          if (!float.IsNaN(v)) {
            min = Math.Min(min, v);
            max = Math.Max(max, v);
          }
      }
      if (count < 2 || min > max) {
        g.DrawString("No temperature was recorded.", font, label, r.X, r.Y + r.Height / 2 - 10);
        return;
      }
      double lo = Math.Floor((min - 2) / 10) * 10, hi = Math.Ceiling((max + 2) / 10) * 10;
      using var grid = new Pen(Border, 1);
      using var right = new StringFormat { Alignment = StringAlignment.Far };
      for (double v = lo; v <= hi + 0.1; v += (hi - lo) / 4) {
        float py = r.Bottom - (float)((v - lo) / (hi - lo)) * r.Height;
        g.DrawLine(grid, r.X, py, r.Right, py);
        g.DrawString(v.ToString("0", CultureInfo.InvariantCulture), font, label, new RectangleF(r.X - 50, py - 9, 42, 20), right);
      }
      double minutes = count * c.SeriesStepSeconds / 60.0;
      g.DrawString("0 min", font, label, r.X, r.Bottom + 6);
      g.DrawString(minutes.ToString("0", CultureInfo.InvariantCulture) + " min", font, label,
        new RectangleF(r.Right - 100, r.Bottom + 6, 100, 20), right);
      for (int k = 0; k < lines.Count; k++) {
        var points = new List<PointF>();
        using var pen = new Pen(Lines[k % Lines.Length], 2.2f) { LineJoin = LineJoin.Round };
        for (int i = 0; i < lines[k].Values.Count; i++) {
          float v = lines[k].Values[i];
          if (float.IsNaN(v)) {
            if (points.Count > 1)
              g.DrawLines(pen, points.ToArray());
            points.Clear();
            continue;
          }
          points.Add(new PointF(r.X + r.Width * i / (count - 1), r.Bottom - (float)((v - lo) / (hi - lo)) * r.Height));
        }
        if (points.Count > 1)
          g.DrawLines(pen, points.ToArray());
      }
    }
  }
}
