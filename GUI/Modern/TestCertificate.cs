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
using System.Globalization;
using System.IO;
using System.Windows.Forms;
using OpenHardwareMonitor.Hardware.Stress;

namespace OpenHardwareMonitor.GUI.Modern {

  /// <summary>
  /// Draws a stability certificate, at any size: like the calibration
  /// certificate of a bench instrument. A double hairline frame with
  /// registration marks; the mark and the certificate number; the test in
  /// large type with one sentence; a seal made of one tick per minute of
  /// the run, every tick lit; the system and the results as a spec sheet;
  /// the processor temperature over the run; and the date and checksum.
  /// The layout is fixed on a 960 × 640 canvas and scaled, so the page,
  /// the viewer and the saved image show the same certificate.
  /// </summary>
  public static class CertificateRenderer {

    public const float CanvasWidth = 960, CanvasHeight = 640;

    /// <summary>Height over width.</summary>
    public const float Aspect = CanvasHeight / CanvasWidth;

    private const TextFormatFlags Flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix |
      TextFormatFlags.SingleLine;

    private static Font F(string family, float points, float scale, FontStyle style = FontStyle.Regular) {
      return new Font(family, points * 96f / 72f * scale, style, GraphicsUnit.Pixel);
    }

    /// <summary>The certificate as an image, light ("Paper") unless another theme is given.</summary>
    public static Bitmap Render(StressCertificate certificate, Theme? theme = null, float scale = 2f) {
      Bitmap bitmap = new Bitmap((int)Math.Round(CanvasWidth * scale), (int)Math.Round(CanvasHeight * scale),
        PixelFormat.Format32bppArgb);
      using (Graphics g = Graphics.FromImage(bitmap)) {
        Theme t = theme ?? Theme.Light;
        g.Clear(t.Background);
        Draw(g, new RectangleF(0, 0, bitmap.Width, bitmap.Height), certificate, t, t.Background);
      }
      return bitmap;
    }

    /// <summary>Draws into <paramref name="bounds"/>, which should have the certificate's aspect.</summary>
    public static void Draw(Graphics g, RectangleF bounds, StressCertificate c, Theme t, Color behind) {
      float s = bounds.Width / CanvasWidth;
      GraphicsState state = g.Save();
      g.TranslateTransform(bounds.X, bounds.Y);
      g.SmoothingMode = SmoothingMode.AntiAlias;
      g.PixelOffsetMode = PixelOffsetMode.Half;
      float P(float logical) {
        return logical * s;
      }
      int I(float logical) {
        return (int)Math.Round(logical * s);
      }
      Font caption = F(Theme.CaptionFamily, 7.5f, s), captionLarge = F(Theme.CaptionFamily, 9f, s),
        title = F(Theme.HeadingFamily, 25f, s), sentence = F(Theme.TextFamily, 10.5f, s),
        key = F(Theme.TextFamily, 9f, s), value = F(Theme.FigureFamily, 9.5f, s),
        mono = F(Theme.MonoFamily, 8f, s), sealNumber = F(Theme.DisplayFamily, 30f, s),
        sealCaption = F(Theme.CaptionFamily, 8f, s), brand = F(Theme.SemiboldFamily, 10.5f, s);
      try {
        // The sheet: a surface with a hairline, an inner rule and corner marks.
        RectangleF sheet = new RectangleF(P(0.5f), P(0.5f), P(CanvasWidth) - P(1), P(CanvasHeight) - P(1));
        using (GraphicsPath path = Theme.RoundedRect(sheet, P(Theme.RadiusModule))) {
          g.FillPath(PaintCache.Brush(t.Surface), path);
          g.DrawPath(PaintCache.Pen(t.Border, Math.Max(1f, P(1))), path);
        }
        RectangleF frame = RectangleF.Inflate(sheet, -P(14), -P(14));
        g.DrawRectangle(PaintCache.Pen(t.Border, Math.Max(1f, P(1))), frame.X, frame.Y, frame.Width, frame.Height);
        using (Pen mark = new Pen(t.TextSecondary, Math.Max(1f, P(1.5f)))) {
          float m = P(14);
          foreach ((float x, float y, float dx, float dy) in new[] {
            (frame.Left, frame.Top, 1f, 1f), (frame.Right, frame.Top, -1f, 1f),
            (frame.Left, frame.Bottom, 1f, -1f), (frame.Right, frame.Bottom, -1f, -1f) }) {
            g.DrawLine(mark, x, y, x + dx * m, y);
            g.DrawLine(mark, x, y, x, y + dy * m);
          }
        }

        float left = P(44), right = P(CanvasWidth - 44);
        // Top: the mark and the name; the number and the date on the right.
        Mark.Draw(g, new RectangleF(left, P(42), P(30), P(30)));
        TextRenderer.DrawText(g, "OHM Bench", brand, new Point(I(84), I(41)), t.Text, Flags);
        TextRenderer.DrawText(g, TestText.CertificateCaption(c), caption, new Point(I(84), I(41) + brand.Height + I(1)),
          c.Experimental ? TestPaint.ToneText(t, TestTone.Warm) : t.TextTertiary, Flags);
        string number = TrF("No. {0}", c.Id.Length > 0 ? c.Id : TestText.Dash);
        Size numberSize = TextRenderer.MeasureText(number, mono, Size.Empty, Flags);
        TextRenderer.DrawText(g, number, mono, new Point((int)right - numberSize.Width, I(43)), t.TextSecondary, Flags);
        string issued = TrF("ISSUED {0}", TestText.DateTimeText(c.IssuedUtc.ToLocalTime()).ToUpperInvariant());
        Size issuedSize = TextRenderer.MeasureText(issued, caption, Size.Empty, Flags);
        TextRenderer.DrawText(g, issued, caption, new Point((int)right - issuedSize.Width, I(43) + mono.Height + I(3)),
          t.TextTertiary, Flags);

        // The test in large type, one sentence, and the seal.
        float sealRadius = P(70);
        PointF sealCenter = new PointF(right - sealRadius - P(6), P(110) + sealRadius);
        int textWidth = (int)(sealCenter.X - sealRadius - P(36) - left);
        TextRenderer.DrawText(g, TestText.CertificateHeading(c.Kind), title, new Point((int)left, I(108)), t.Text, Flags);
        string line = TestText.CertificateSentence(c);
        Rectangle lineBounds = new Rectangle((int)left, I(108) + title.Height + I(6), textWidth, sentence.Height * 3);
        TextRenderer.DrawText(g, line, sentence, lineBounds, t.TextSecondary, Flags & ~TextFormatFlags.SingleLine |
          TextFormatFlags.WordBreak);
        int lineHeight = TextRenderer.MeasureText(line, sentence, new Size(textWidth, int.MaxValue),
          TextFormatFlags.NoPadding | TextFormatFlags.WordBreak).Height;
        string facts = TestText.CertificateTitle(c).ToUpperInvariant();
        TextRenderer.DrawText(g, facts, caption, new Point((int)left, lineBounds.Top + lineHeight + I(12)), t.TextTertiary, Flags);

        int minutes = Math.Max(1, (int)Math.Round(c.Duration.TotalMinutes));
        RectangleF ring = new RectangleF(sealCenter.X - sealRadius, sealCenter.Y - sealRadius, 2 * sealRadius, 2 * sealRadius);
        TestPaint.Ring(g, t, ring, 1, minutes <= 60 ? minutes : 60, t.Signal, t.Surface, s * 1.05f);
        using (Pen inner = new Pen(Theme.Blend(t.Surface, t.Signal, 0.45f), Math.Max(1f, P(1))))
          g.DrawEllipse(inner, RectangleF.Inflate(ring, -P(22), -P(22)));
        string passed = Tr("PASSED");
        Color sealText = TestPaint.ToneText(t, TestTone.Good);
        Size passedSize = TextRenderer.MeasureText(passed, sealCaption, Size.Empty, Flags);
        Size minSize = TextRenderer.MeasureText(minutes.ToString(CultureInfo.InvariantCulture), sealNumber, Size.Empty, Flags);
        float stack = passedSize.Height + minSize.Height + passedSize.Height;
        float sy = sealCenter.Y - stack / 2;
        TextRenderer.DrawText(g, passed, sealCaption, new Point((int)(sealCenter.X - passedSize.Width / 2f), (int)sy), sealText, Flags);
        TextRenderer.DrawText(g, minutes.ToString(CultureInfo.InvariantCulture), sealNumber,
          new Point((int)(sealCenter.X - minSize.Width / 2f), (int)(sy + passedSize.Height - P(2))), t.Text, Flags);
        string unit = Tr("MINUTES");
        Size unitSize = TextRenderer.MeasureText(unit, sealCaption, Size.Empty, Flags);
        TextRenderer.DrawText(g, unit, sealCaption, new Point((int)(sealCenter.X - unitSize.Width / 2f),
          (int)(sy + passedSize.Height + minSize.Height - P(6))), t.TextTertiary, Flags);

        // The system and the results, as a spec sheet in two columns.
        float top = P(272);
        g.DrawLine(PaintCache.Pen(t.Border, Math.Max(1f, P(1))), left, top, right, top);
        float columnGap = P(40);
        float columnWidth = (right - left - columnGap) / 2;
        float rowHeight = P(23);
        // Results have long names and short values ("Processor temperature
        // average", "63 °C"); the system the other way round.
        int Column(string heading, IReadOnlyList<KeyValuePair<string, string>> rows, float x, int maxRows, float keyShare) {
          TextRenderer.DrawText(g, heading, caption, new Point((int)x, (int)(top + P(16))), t.TextTertiary, Flags);
          float y = top + P(16) + caption.Height + P(8);
          int shown = 0;
          for (int i = 0; i < rows.Count && shown < maxRows; i++, shown++) {
            if (i > 0)
              g.DrawLine(PaintCache.Pen(Theme.Blend(t.Surface, t.Border, 0.8f), Math.Max(1f, P(1))), x, y - P(4),
                x + columnWidth, y - P(4));
            int keyWidth = (int)(columnWidth * keyShare);
            TextRenderer.DrawText(g, Tr(rows[i].Key), key, new Rectangle((int)x, (int)y, keyWidth - I(8), key.Height),
              t.TextTertiary, Flags | TextFormatFlags.EndEllipsis);
            TextRenderer.DrawText(g, rows[i].Value, value, new Rectangle((int)x + keyWidth, (int)y,
              (int)columnWidth - keyWidth, value.Height), t.Text, Flags | TextFormatFlags.EndEllipsis);
            y += rowHeight;
          }
          return shown;
        }
        int maxRows = 7;
        Column(Tr("SYSTEM"), c.System, left, maxRows, 0.38f);
        Column(Tr("RESULTS"), c.Results, left + columnWidth + columnGap, maxRows, 0.66f);

        // The processor (or graphics card) temperature over the run.
        float chartTop = top + P(16) + caption.Height + P(8) + maxRows * rowHeight + P(10);
        StressSeries? temp = null;
        foreach (string id in new[] { "cpu-temp", "gpu-temp", "gpu-hotspot" }) {
          foreach (StressSeries series in c.Series)
            if (series.Id == id && TestText.Stats(series.Values).Count > 1) {
              temp = series;
              break;
            }
          if (temp != null)
            break;
        }
        float footerTop = P(CanvasHeight - 62);
        // Throttling notes sit just above the footer; the chart takes the room between.
        float notesTop = footerTop - P(12) - key.Height;
        float chartBottom = c.Notes.Count > 0 ? notesTop - P(10) : footerTop - P(16);
        if (temp != null) {
          SeriesStats stats = TestText.Stats(temp.Values);
          string label = TrF("{0} OVER THE RUN", (temp.Label.Length > 0 ? temp.Label : Tr("Temperature")).ToUpperInvariant()) + "  ·  " +
            TestText.Reading(stats.Min, temp.Unit) + " " + TestText.Dash + " " + TestText.Reading(stats.Max, temp.Unit);
          TextRenderer.DrawText(g, EnergyText.Caption(label), caption, new Point((int)left, (int)chartTop), t.TextTertiary, Flags);
          RectangleF plot = new RectangleF(left, chartTop + caption.Height + P(6), right - left,
            Math.Max(P(16), chartBottom - (chartTop + caption.Height + P(6))));
          g.FillRectangle(PaintCache.Brush(Theme.Blend(t.Surface, t.SurfaceSunken, 0.35f)), plot);
          TestPaint.Sparkline(g, t, RectangleF.Inflate(plot, -P(4), -P(5)), temp.Values, t.Signal, s, 0.12f);
        }
        if (c.Notes.Count > 0) {
          string note = string.Join("  ·  ", c.Notes);
          float dot = P(6);
          g.FillRectangle(PaintCache.Brush(t.Warm), left, notesTop + (key.Height - dot) / 2 + P(1), dot, dot);
          TextRenderer.DrawText(g, note, key, new Rectangle((int)(left + P(14)), (int)notesTop, (int)(right - left - P(14)),
            key.Height), t.TextSecondary, Flags | TextFormatFlags.EndEllipsis);
        }

        // Footer: the version on the left, the checksum on the right.
        g.DrawLine(PaintCache.Pen(t.Border, Math.Max(1f, P(1))), left, footerTop, right, footerTop);
        string version = "OHM Bench " + (c.AppVersion.Length > 0 ? c.AppVersion : "");
        TextRenderer.DrawText(g, version.Trim(), key, new Point((int)left, (int)(footerTop + P(12))), t.TextTertiary, Flags);
        string check = "SHA-256 " + TestText.ShortChecksum(c.Checksum);
        Size checkSize = TextRenderer.MeasureText(check, mono, Size.Empty, Flags);
        TextRenderer.DrawText(g, check, mono, new Point((int)right - checkSize.Width, (int)(footerTop + P(12))), t.TextSecondary, Flags);
        string why = Tr("SHOWS WHETHER THIS FILE WAS EDITED");
        Size whySize = TextRenderer.MeasureText(why, caption, Size.Empty, Flags);
        TextRenderer.DrawText(g, why, caption, new Point((int)right - whySize.Width, (int)(footerTop + P(12)) + mono.Height + I(2)),
          t.TextTertiary, Flags);
      } finally {
        foreach (Font f in new[] { caption, captionLarge, title, sentence, key, value, mono, sealNumber, sealCaption, brand })
          f.Dispose();
        g.Restore(state);
      }
    }
  }

  /// <summary>A certificate drawn to fit the control's width; Enter or a click opens it larger.</summary>
  internal sealed class CertificateView : Control {

    private Theme theme = Theme.Current;
    private StressCertificate? certificate;
    private bool hover;

    public CertificateView() {
      SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
        ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
      TabStop = true;
      AccessibleRole = AccessibleRole.Graphic;
    }

    public event EventHandler? Clicked;

    /// <summary>Whether clicking opens it (false inside the viewer).</summary>
    public bool Clickable { get; set; } = true;

    public Theme Theme {
      get { return theme; }
      set {
        theme = value;
        Invalidate();
      }
    }

    /// <summary>The colour around the certificate.</summary>
    public Color Behind { get; set; } = Color.Empty;

    public StressCertificate? Certificate {
      get { return certificate; }
      set {
        if (ReferenceEquals(certificate, value))
          return;
        certificate = value;
        AccessibleName = value == null ? Tr("Certificate") : TrF("Certificate: {0}, {1}, number {2}",
          TestText.CertificateHeading(value.Kind), TestText.CertificateTitle(value), value.Id);
        Cursor = Clickable && value != null ? Cursors.Hand : Cursors.Default;
        Invalidate();
      }
    }

    protected override void OnPaint(PaintEventArgs e) {
      Color behind = Behind.IsEmpty ? theme.Surface : Behind;
      e.Graphics.Clear(behind);
      if (certificate == null)
        return;
      float width = Math.Min(Width, Height / CertificateRenderer.Aspect);
      RectangleF bounds = new RectangleF((Width - width) / 2, 0, width, width * CertificateRenderer.Aspect);
      CertificateRenderer.Draw(e.Graphics, bounds, certificate, theme, behind);
      if (Clickable && (hover || Focused && ShowFocusCues)) {
        using (GraphicsPath path = Theme.RoundedRect(RectangleF.Inflate(bounds, -0.5f, -0.5f), Theme.RadiusModule * DeviceDpi / 96f))
        using (Pen pen = new Pen(Focused ? theme.Accent : theme.BorderStrong, Math.Max(1f, 1.5f * DeviceDpi / 96f))) {
          e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
          e.Graphics.DrawPath(pen, path);
        }
      }
    }

    protected override void OnMouseEnter(EventArgs e) {
      base.OnMouseEnter(e);
      hover = true;
      Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e) {
      base.OnMouseLeave(e);
      hover = false;
      Invalidate();
    }

    protected override void OnGotFocus(EventArgs e) {
      base.OnGotFocus(e);
      Invalidate();
    }

    protected override void OnLostFocus(EventArgs e) {
      base.OnLostFocus(e);
      Invalidate();
    }

    protected override void OnMouseUp(MouseEventArgs e) {
      base.OnMouseUp(e);
      if (Clickable && e.Button == MouseButtons.Left && certificate != null)
        Clicked?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnKeyDown(KeyEventArgs e) {
      base.OnKeyDown(e);
      if (Clickable && certificate != null && (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space)) {
        e.Handled = true;
        Clicked?.Invoke(this, EventArgs.Empty);
      }
    }
  }

  /// <summary>Saving, copying and opening a certificate, shared by the page and the viewer.</summary>
  internal static class CertificateActions {

    /// <summary>Saves the image as PNG where the user chooses; light, at twice the size, for printing.</summary>
    public static void SaveImage(IWin32Window? owner, StressCertificate certificate) {
      using (SaveFileDialog dialog = new SaveFileDialog {
        Title = Tr("Save certificate image"),
        Filter = Tr("PNG image (*.png)") + "|*.png",
        FileName = FileName(certificate) + ".png",
        AddExtension = true,
        OverwritePrompt = true
      }) {
        if (dialog.ShowDialog(owner) != DialogResult.OK)
          return;
        try {
          using (Bitmap bitmap = CertificateRenderer.Render(certificate))
            bitmap.Save(dialog.FileName, ImageFormat.Png);
        } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException ||
          ex is System.Runtime.InteropServices.ExternalException) {
          ModernMessage.Show(owner, Tr("Image not saved"), TrF("The certificate could not be saved: {0}", ex.Message), Tr("Not saved"),
            Severity.Hot);
        }
      }
    }

    /// <summary>Puts the image on the clipboard; true when it worked.</summary>
    public static bool CopyImage(StressCertificate certificate) {
      try {
        using (Bitmap bitmap = CertificateRenderer.Render(certificate))
          Clipboard.SetImage(bitmap);
        return true;
      } catch (Exception ex) when (ex is System.Runtime.InteropServices.ExternalException ||
        ex is System.Threading.ThreadStateException) {
        return false;
      }
    }

    public static void OpenHtml(IWin32Window? owner, StressCertificate certificate) {
      string? path = certificate.HtmlPath;
      if (path == null || !File.Exists(path)) {
        ModernMessage.Show(owner, Tr("Certificate file not found"),
          Tr("The HTML copy of this certificate is no longer in the certificates folder."), Tr("Missing"), Severity.Warm);
        return;
      }
      ShellLauncher.OpenFile(path);
    }

    public static void OpenFolder(StressCertificate? certificate, string folder) {
      string? file = certificate?.HtmlPath ?? certificate?.ImagePath;
      if (file != null && File.Exists(file)) {
        ShellLauncher.ShowInExplorer(file);
        return;
      }
      try {
        Directory.CreateDirectory(folder);
      } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
        return;
      }
      ShellLauncher.OpenFolder(folder);
    }

    /// <summary>"OHM-certificate-processor-60min-20261129".</summary>
    public static string FileName(StressCertificate certificate) {
      string kind = certificate.Kind switch {
        StressKind.CpuCoreCycle => "cores",
        StressKind.Memory => "memory",
        StressKind.Gpu => "graphics",
        StressKind.Power => "power",
        _ => "processor"
      };
      return "OHM-certificate-" + kind + "-" + Math.Round(certificate.Duration.TotalMinutes).ToString("0", CultureInfo.InvariantCulture) +
        "min-" + certificate.IssuedUtc.ToLocalTime().ToString("yyyyMMdd-HHmm", CultureInfo.InvariantCulture);
    }
  }

  /// <summary>A certificate at a comfortable size, with Save image, Copy image, Open HTML and Open folder.</summary>
  internal sealed class CertificateDialog : ModernDialog {

    private readonly CertificateView view;

    public CertificateDialog(Theme theme, StressCertificate certificate, string folder)
      : base(theme, TestText.CertificateHeading(certificate.Kind),
        TestText.CertificateTitle(certificate) + "  ·  " + TrF("No. {0}", certificate.Id)) {
      view = new CertificateView {
        Theme = theme,
        Certificate = certificate,
        Clickable = false,
        Behind = theme.Background,
        TabStop = false
      };
      Panel host = new Panel { BackColor = theme.Background, Padding = new Padding(Px(24), Px(4), Px(24), Px(16)) };
      view.Dock = DockStyle.Fill;
      host.Controls.Add(view);
      SetContent(host);
      ClientSize = new Size(Px(960), Px(780));
      MinimumSize = new Size(Px(560), Px(480));
      AddButton(Tr("Close"), ButtonKind.Primary, Close);
      AddButton(Tr("Open folder"), ButtonKind.Subtle, () => CertificateActions.OpenFolder(certificate, folder));
      if (!string.IsNullOrEmpty(certificate.HtmlPath))
        AddButton(Tr("Open HTML"), ButtonKind.Secondary, () => CertificateActions.OpenHtml(this, certificate));
      ModernButton? copy = null;
      copy = AddButton(Tr("Copy image"), ButtonKind.Secondary, () => {
        copy!.Text = CertificateActions.CopyImage(certificate) ? Tr("Copied") : Tr("Clipboard busy");
      });
      AddButton(Tr("Save image…"), ButtonKind.Secondary, () => CertificateActions.SaveImage(this, certificate));
    }
  }
}
