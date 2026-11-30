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
using System.Globalization;
using System.Linq;
using System.Windows.Forms;
using OpenHardwareMonitor.Hardware;

namespace OpenHardwareMonitor.GUI.Modern {

  /// <summary>Shared painting helpers of the tuner's views.</summary>
  internal abstract class TunerView : Control {

    protected const TextFormatFlags Flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix |
      TextFormatFlags.SingleLine;

    private Theme theme = Theme.Current;
    private int fontDpi;
    private Font? caption, body, figure, display, strong;

    protected TunerView() {
      SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
        ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
      TabStop = false;
    }

    public Theme Theme {
      get { return theme; }
      set {
        theme = value;
        Invalidate();
      }
    }

    protected float S(float logical) {
      return logical * DeviceDpi / 96f;
    }

    protected Font CaptionFont { get { Ensure(); return caption!; } }
    protected Font BodyFont { get { Ensure(); return body!; } }
    protected Font StrongFont { get { Ensure(); return strong!; } }
    protected Font FigureFont { get { Ensure(); return figure!; } }
    protected Font DisplayFont { get { Ensure(); return display!; } }

    private void Ensure() {
      if (fontDpi == DeviceDpi && caption != null)
        return;
      foreach (Font? f in new[] { caption, body, figure, display, strong })
        f?.Dispose();
      fontDpi = DeviceDpi;
      caption = Theme.CaptionFont(DeviceDpi, 7.5f);
      body = Theme.CreateFont(Theme.TextFamily, 9f, FontStyle.Regular, DeviceDpi);
      strong = Theme.CreateFont(Theme.SemiboldFamily, 9f, FontStyle.Regular, DeviceDpi);
      figure = Theme.FigureFont(DeviceDpi, 11f);
      display = Theme.CreateFont(Theme.FigureLightFamily, 22f, FontStyle.Regular, DeviceDpi);
    }

    protected void Label(Graphics g, string text, Font font, Rectangle bounds, Color color,
      TextFormatFlags extra = TextFormatFlags.Default) {
      TextRenderer.DrawText(g, text, font, bounds, color, Flags | TextFormatFlags.EndEllipsis | extra);
    }

    protected static string Number(float value, string format) {
      return value.ToString(format, CultureInfo.CurrentCulture);
    }

    protected override void Dispose(bool disposing) {
      if (disposing)
        foreach (Font? f in new[] { caption, body, figure, display, strong })
          f?.Dispose();
      base.Dispose(disposing);
    }
  }

  /// <summary>
  /// The run as it happens: the temperature (signal line), the fan duty the
  /// tuner commands (a stepped band on its own scale), the target, and a
  /// hairline where each step began.
  /// </summary>
  internal sealed class TunerChart : TunerView {

    private FanTunerProgress? progress;
    private float target = 80;

    public TunerChart() {
      AccessibleRole = AccessibleRole.Chart;
      AccessibleName = Tr("Temperature and fan duty during the run");
    }

    public void SetProgress(FanTunerProgress? value, float targetTemperature) {
      progress = value;
      target = targetTemperature;
      if (value != null && value.SeriesCount > 0) {
        FanTunerPoint last = value.SeriesAt(value.SeriesCount - 1);
        AccessibleDescription = TrF("{0:0.0} °C at {1:0} %, after {2:0} s",
          last.Temperature, last.Duty, last.Seconds);
      }
      Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e) {
      Graphics g = e.Graphics;
      g.Clear(Theme.Surface);
      g.SmoothingMode = SmoothingMode.AntiAlias;
      RectangleF plot = new RectangleF(S(44), S(22), Math.Max(S(40), Width - S(44) - S(44)),
        Math.Max(S(40), Height - S(22) - S(26)));
      Color ground = Theme.Blend(Theme.Surface, Theme.SurfaceSunken, Theme.IsDark ? 0.45f : 0.55f);
      using (GraphicsPath path = Theme.RoundedRect(RectangleF.Inflate(plot, S(2), S(2)), S(Theme.RadiusSmall)))
        g.FillPath(PaintCache.Brush(ground), path);

      FanTunerProgress? p = progress;
      int n = p?.SeriesCount ?? 0;
      double span = Math.Max(p?.EstimatedSeconds ?? 900, n > 0 ? p!.SeriesAt(n - 1).Seconds + 30 : 0);
      float low = target - 15, high = target + 8;
      for (int i = 0; i < n; i++) {
        float t = p!.SeriesAt(i).Temperature;
        low = Math.Min(low, t - 3);
        high = Math.Max(high, t + 3);
      }
      low = (float)Math.Floor(low / 5) * 5;
      high = (float)Math.Ceiling(high / 5) * 5;
      float XOf(double seconds) => plot.Left + (float)(seconds / span) * plot.Width;
      float YOfT(float t) => plot.Bottom - (t - low) / (high - low) * plot.Height;
      float YOfD(float d) => plot.Bottom - Math.Clamp(d, 0, 100) / 100f * plot.Height;

      // Grid and scales.
      Pen grid = PaintCache.Pen(Theme.Blend(ground, Theme.Border, 1f), Math.Max(1f, S(1)));
      float every = high - low > 40 ? 10 : 5;
      for (float t = low; t <= high + 0.01f; t += every) {
        float y = YOfT(t);
        g.DrawLine(grid, plot.Left, y, plot.Right, y);
        Label(g, Number(t, "0") + "°", CaptionFont, new Rectangle(0, (int)(y - CaptionFont.Height / 2f),
          (int)(plot.Left - S(6)), CaptionFont.Height), Theme.TextTertiary, TextFormatFlags.Right);
      }
      for (int d = 0; d <= 100; d += 50) {
        float y = YOfD(d);
        Label(g, d.ToString(CultureInfo.CurrentCulture) + " %", CaptionFont, new Rectangle((int)(plot.Right + S(6)),
          (int)(y - CaptionFont.Height / 2f), (int)S(40), CaptionFont.Height), Theme.TextTertiary);
      }
      double minuteStep = span > 1200 ? 300 : span > 600 ? 120 : 60;
      for (double s = 0; s <= span; s += minuteStep) {
        float x = XOf(s);
        Label(g, Number((float)(s / 60), "0") + " min", CaptionFont,
          new Rectangle((int)(x - S(30)), (int)(plot.Bottom + S(6)), (int)S(60), CaptionFont.Height),
          Theme.TextTertiary, TextFormatFlags.HorizontalCenter);
      }
      Label(g, Theme.Caption(Tr("Temperature")), CaptionFont, new Rectangle((int)plot.Left, 0, (int)S(160), (int)S(16)),
        Theme.TextTertiary);
      Label(g, Theme.Caption(Tr("Fan duty")), CaptionFont, new Rectangle((int)(plot.Right - S(160)), 0, (int)S(160) + (int)S(40),
        (int)S(16)), Theme.TextTertiary, TextFormatFlags.Right);

      GraphicsState state = g.Save();
      g.SetClip(plot);

      // Duty: a stepped band on its own scale.
      if (n > 1) {
        List<PointF> duty = new List<PointF>();
        for (int i = 0; i < n; i++) {
          FanTunerPoint pt = p!.SeriesAt(i);
          if (!float.IsFinite(pt.Duty))
            continue;
          float x = XOf(pt.Seconds), y = YOfD(pt.Duty);
          if (duty.Count > 0)
            duty.Add(new PointF(x, duty[duty.Count - 1].Y));
          duty.Add(new PointF(x, y));
        }
        if (duty.Count > 1) {
          using (GraphicsPath area = new GraphicsPath()) {
            area.AddLines(duty.ToArray());
            area.AddLine(duty[duty.Count - 1].X, plot.Bottom, duty[0].X, plot.Bottom);
            area.CloseFigure();
            g.FillPath(PaintCache.Brush(ColorMath.WithAlpha(Theme.Text, Theme.IsDark ? 0.07f : 0.06f)), area);
          }
          g.DrawLines(PaintCache.Pen(ColorMath.WithAlpha(Theme.TextTertiary, 0.8f), Math.Max(1f, S(1))), duty.ToArray());
        }
      }

      // Step boundaries.
      if (p != null) {
        double t0 = 0;
        foreach (ThermalObservation o in p.Observations) {
          t0 += o.Seconds;
          float x = XOf(t0);
          using (Pen pen = new Pen(Theme.BorderStrong, Math.Max(1f, S(1))) { DashStyle = DashStyle.Dot })
            g.DrawLine(pen, x, plot.Top, x, plot.Bottom);
        }
      }

      // Target.
      {
        float y = YOfT(target);
        using (Pen pen = new Pen(Theme.TextSecondary, Math.Max(1f, S(1))) { DashStyle = DashStyle.Dash })
          g.DrawLine(pen, plot.Left, y, plot.Right, y);
        Label(g, Theme.Caption(Tr("Target") + " ") + Number(target, "0") + " °C", CaptionFont,
          new Rectangle((int)(plot.Left + S(6)), (int)(y - CaptionFont.Height - S(3)), (int)S(160), CaptionFont.Height),
          Theme.TextSecondary);
      }

      // Temperature.
      if (n > 1) {
        PointF[] line = new PointF[n];
        for (int i = 0; i < n; i++) {
          FanTunerPoint pt = p!.SeriesAt(i);
          line[i] = new PointF(XOf(pt.Seconds), YOfT(pt.Temperature));
        }
        using (Pen pen = new Pen(Theme.Signal, S(1.5f)) { LineJoin = LineJoin.Round })
          g.DrawLines(pen, line);
        PointF now = line[n - 1];
        float r = S(3);
        g.FillEllipse(PaintCache.Brush(Theme.Signal), now.X - r, now.Y - r, 2 * r, 2 * r);
      }
      g.Restore(state);
    }
  }

  /// <summary>The steps measured so far: duty, speed, where the temperature settled, and how long it took.</summary>
  internal sealed class TunerSteps : TunerView {

    private IReadOnlyList<ThermalObservation> rows = Array.Empty<ThermalObservation>();
    private string? current;

    public void SetRows(IReadOnlyList<ThermalObservation> observations, string? running) {
      rows = observations;
      current = running;
      Height = PreferredHeight;
      Invalidate();
    }

    public int PreferredHeight {
      get { return (int)Math.Ceiling(S(22) + S(24) * (rows.Count + (current != null ? 1 : 0)) + S(4)); }
    }

    protected override void OnPaint(PaintEventArgs e) {
      Graphics g = e.Graphics;
      g.Clear(Theme.Surface);
      float[] columns = { 0, 0.26f, 0.44f, 0.66f, 1f };
      string[] heads = { Tr("Step"), Tr("Duty"), Tr("Speed"), Tr("Temperature") };
      int w = Width;
      for (int i = 0; i < heads.Length; i++) {
        Rectangle r = new Rectangle((int)(columns[i] * w), 0, (int)((columns[i + 1] - columns[i]) * w), (int)S(18));
        Label(g, Theme.Caption(heads[i]), CaptionFont, r, Theme.TextTertiary, i == 0 ? TextFormatFlags.Default : TextFormatFlags.Right);
      }
      g.DrawLine(PaintCache.Pen(Theme.Border, Math.Max(1f, S(1))), 0, S(20), w, S(20));
      float y = S(22);
      int step = 0;
      foreach (ThermalObservation o in rows) {
        string name = o.IsBaseline ? Tr("Your setting") : TrF("Step {0}", (++step).ToString(CultureInfo.CurrentCulture));
        string duty = float.IsFinite(o.Duty) ? Number(o.Duty, "0") + " %" : Tr("automatic");
        string rpm = o.Rpm.HasValue ? Number(o.Rpm.Value, "N0") + " RPM" : "–";
        string temp = (o.Settled ? "" : "≈ ") + Number(o.SteadyTemperature, "0.0") + " °C";
        string[] cells = { name, duty, rpm, temp };
        for (int i = 0; i < cells.Length; i++) {
          Rectangle r = new Rectangle((int)(columns[i] * w), (int)y, (int)((columns[i + 1] - columns[i]) * w), (int)S(24));
          Label(g, cells[i], i == 0 ? BodyFont : StrongFont, r, i == 0 ? Theme.TextSecondary : Theme.Text,
            TextFormatFlags.VerticalCenter | (i == 0 ? TextFormatFlags.Default : TextFormatFlags.Right));
        }
        y += S(24);
      }
      if (current != null) {
        Label(g, current, BodyFont, new Rectangle(0, (int)y, w, (int)S(24)), Theme.TextTertiary,
          TextFormatFlags.VerticalCenter);
      }
    }
  }

  /// <summary>
  /// Before and after: where the user's own setting settled under the load
  /// (measured), and where the proposed curve settles (predicted), with the
  /// fan speed as the noise proxy, and both curves on one small graph.
  /// </summary>
  internal sealed class TunerComparison : TunerView {

    private FanTunerResult? result;
    private FanCurve? currentCurve;

    public TunerComparison() {
      AccessibleRole = AccessibleRole.Grouping;
      AccessibleName = Tr("Before and after");
    }

    public void SetResult(FanTunerResult? value, FanCurve? current) {
      result = value;
      currentCurve = current;
      AccessibleDescription = value?.Message;
      Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e) {
      Graphics g = e.Graphics;
      g.Clear(Theme.Surface);
      g.SmoothingMode = SmoothingMode.AntiAlias;
      FanTunerResult? r = result;
      if (r?.Plan == null)
        return;
      FanCurvePlan plan = r.Plan;
      float graphWidth = Math.Min(S(300), Width * 0.42f);
      float columnWidth = (Width - graphWidth - S(24)) / 2;

      FanTunerPrediction? before = r.Before;
      Column(g, new RectangleF(0, 0, columnWidth - S(8), Height), Tr("Before"), before?.Label ?? Tr("Your setting"),
        before?.Measured == true ? Tr("measured") : "", before, null, r.NoiseBeforeDb);
      Column(g, new RectangleF(columnWidth + S(8), 0, columnWidth - S(8), Height), Tr("After"), Tr("Proposed curve"),
        Tr("predicted"), plan.After, before, r.NoiseAfterDb);
      g.DrawLine(PaintCache.Pen(Theme.Border, Math.Max(1f, S(1))), columnWidth, S(4), columnWidth, Height - S(4));

      MiniGraph(g, new RectangleF(Width - graphWidth, 0, graphWidth, Height), plan);
    }

    private void Column(Graphics g, RectangleF bounds, string caption, string label, string kind,
      FanTunerPrediction? p, FanTunerPrediction? compare, float? noiseDb) {
      int x = (int)bounds.X;
      int w = (int)bounds.Width;
      float y = bounds.Y;
      Label(g, Theme.Caption(caption) + (kind.Length > 0 ? "  ·  " + Theme.Caption(kind) : ""), CaptionFont,
        new Rectangle(x, (int)y, w, CaptionFont.Height), Theme.TextTertiary);
      y += CaptionFont.Height + S(4);
      Label(g, label, BodyFont, new Rectangle(x, (int)y, w, BodyFont.Height), Theme.TextSecondary);
      y += BodyFont.Height + S(6);
      if (p == null || !float.IsFinite(p.Temperature)) {
        Label(g, Tr("Not measured"), FigureFont, new Rectangle(x, (int)y, w, FigureFont.Height), Theme.TextTertiary);
        return;
      }
      Label(g, Number(p.Temperature, "0.0"), DisplayFont, new Rectangle(x, (int)y, w, DisplayFont.Height), Theme.Text);
      Size big = TextRenderer.MeasureText(g, Number(p.Temperature, "0.0"), DisplayFont, Size.Empty, Flags);
      Label(g, "°C", BodyFont, new Rectangle(x + big.Width + (int)S(3), (int)(y + DisplayFont.Height - BodyFont.Height - S(4)),
        (int)S(30), BodyFont.Height), Theme.TextTertiary);
      y += DisplayFont.Height + S(6);
      Row(g, x, ref y, w, Tr("Duty"), float.IsFinite(p.Duty) ? Number(p.Duty, "0") + " %" : Tr("automatic"));
      Row(g, x, ref y, w, Tr("Speed"), p.Rpm.HasValue ? Number(p.Rpm.Value, "N0") + " RPM" : Tr("no speed reading"));
      if (noiseDb.HasValue)
        Row(g, x, ref y, w, Tr("Meter"), Number(noiseDb.Value, "0.0") + " dB(A)");
      if (compare?.Rpm != null && p.Rpm.HasValue && compare.Rpm.Value > 0) {
        float delta = p.Rpm.Value - compare.Rpm.Value;
        float share = delta / compare.Rpm.Value * 100;
        string text = delta <= 0
          ? TrF("Quieter: {0} RPM ({1} %)", Number(Math.Abs(delta), "N0"), Number(share, "+0;−0"))
          : TrF("Louder: {0} RPM ({1} %)", Number(Math.Abs(delta), "N0"), Number(share, "+0;−0"));
        Color color = delta <= 0 ? Theme.Signal : Theme.Warm;
        y += S(4);
        Size size = TextRenderer.MeasureText(g, text, StrongFont, Size.Empty, Flags);
        RectangleF chip = new RectangleF(x, y, Math.Min(w, size.Width + S(14)), StrongFont.Height + S(8));
        using (GraphicsPath path = Theme.RoundedRect(chip, S(Theme.RadiusSmall))) {
          g.FillPath(PaintCache.Brush(Theme.Blend(Theme.Surface, color, Theme.IsDark ? 0.14f : 0.10f)), path);
          g.DrawPath(PaintCache.Pen(Theme.Blend(Theme.Surface, color, 0.55f), Math.Max(1f, S(1))), path);
        }
        Label(g, text, StrongFont, Rectangle.Round(chip), Theme.Blend(color, Theme.Text, Theme.IsDark ? 0.2f : 0.3f),
          TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
      }
    }

    private void Row(Graphics g, int x, ref float y, int w, string caption, string value) {
      Label(g, Theme.Caption(caption), CaptionFont, new Rectangle(x, (int)(y + S(2)), (int)S(56), CaptionFont.Height),
        Theme.TextTertiary);
      Label(g, value, FigureFont, new Rectangle(x + (int)S(56), (int)y, w - (int)S(56), FigureFont.Height), Theme.Text);
      y += FigureFont.Height + S(4);
    }

    private void MiniGraph(Graphics g, RectangleF bounds, FanCurvePlan plan) {
      RectangleF plot = new RectangleF(bounds.X + S(30), bounds.Y + S(20), bounds.Width - S(36), bounds.Height - S(42));
      Color ground = Theme.Blend(Theme.Surface, Theme.SurfaceSunken, Theme.IsDark ? 0.45f : 0.55f);
      using (GraphicsPath path = Theme.RoundedRect(RectangleF.Inflate(plot, S(2), S(2)), S(Theme.RadiusSmall)))
        g.FillPath(PaintCache.Brush(ground), path);
      Label(g, Theme.Caption(Tr("Curves")), CaptionFont, new Rectangle((int)plot.X, (int)bounds.Y, (int)plot.Width, CaptionFont.Height),
        Theme.TextTertiary);
      Label(g, Tr("— proposed   ··· current   ¦ target"), CaptionFont,
        new Rectangle((int)plot.X, (int)bounds.Y, (int)plot.Width, CaptionFont.Height), Theme.TextTertiary, TextFormatFlags.Right);
      const float low = 20, high = 100;
      float XOf(float t) => plot.Left + (Math.Clamp(t, low, high) - low) / (high - low) * plot.Width;
      float YOf(float d) => plot.Bottom - Math.Clamp(d, 0, 100) / 100f * plot.Height;
      for (float t = 40; t <= 80; t += 20)
        Label(g, Number(t, "0") + "°", CaptionFont, new Rectangle((int)(XOf(t) - S(16)), (int)(plot.Bottom + S(5)), (int)S(32),
          CaptionFont.Height), Theme.TextTertiary, TextFormatFlags.HorizontalCenter);
      for (int d = 0; d <= 100; d += 50)
        Label(g, d.ToString(CultureInfo.CurrentCulture), CaptionFont, new Rectangle((int)bounds.X, (int)(YOf(d) - CaptionFont.Height / 2f),
          (int)S(24), CaptionFont.Height), Theme.TextTertiary, TextFormatFlags.Right);

      GraphicsState state = g.Save();
      g.SetClip(plot);
      // Target.
      using (Pen pen = new Pen(Theme.TextSecondary, Math.Max(1f, S(1))) { DashStyle = DashStyle.Dash })
        g.DrawLine(pen, XOf(plan.Target), plot.Top, XOf(plan.Target), plot.Bottom);
      if (currentCurve != null)
        DrawCurve(g, currentCurve.Sources.FirstOrDefault(s => s.Identifier == plan.Curve.SourceSensorIdentifier) ??
          currentCurve.Sources[0], XOf, YOf, plot, new Pen(Theme.TextTertiary, S(1.5f)) { DashStyle = DashStyle.Dot });
      DrawCurve(g, plan.Curve.Sources[0], XOf, YOf, plot, new Pen(Theme.Accent, S(2)) { LineJoin = LineJoin.Round });
      if (float.IsFinite(plan.After.Temperature)) {
        float x = XOf(plan.After.Temperature), y = YOf(plan.After.Duty), r = S(4);
        g.FillEllipse(PaintCache.Brush(Theme.Surface), x - r - S(1.5f), y - r - S(1.5f), 2 * (r + S(1.5f)), 2 * (r + S(1.5f)));
        g.FillEllipse(PaintCache.Brush(Theme.Signal), x - r, y - r, 2 * r, 2 * r);
      }
      g.Restore(state);
    }

    private static void DrawCurve(Graphics g, FanCurveSource source, Func<float, float> x, Func<float, float> y,
      RectangleF plot, Pen pen) {
      using (pen) {
        List<PointF> line = new List<PointF> { new PointF(plot.Left, y(source.Evaluate(-100))) };
        for (float t = 20; t <= 100; t += 1)
          line.Add(new PointF(x(t), y(source.Evaluate(t))));
        g.DrawLines(pen, line.ToArray());
      }
    }
  }
}
