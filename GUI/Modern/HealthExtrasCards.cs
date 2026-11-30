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
using OpenHardwareMonitor.Hardware.Health;

namespace OpenHardwareMonitor.GUI.Modern {

  /// <summary>
  /// One solid state drive on the Health page: how long its rated endurance
  /// lasts at the owner's pace, in a big figure; the counters behind it as
  /// a fact table; the forecast and anything worth knowing in sentences; and
  /// the writes per day as bars. Wide modules put the bars beside the table.
  /// </summary>
  internal sealed class DriveWearCard : HealthBlock {

    private DriveWear? drive;
    private string? signature;

    public string DriveId {
      get { return drive?.Id ?? ""; }
    }

    public void Bind(DriveWear value) {
      drive = value;
      AccessibleName = value.Name + ", " + Tr(DriveWearText.Verdict(value.Verdict));
      AccessibleDescription = value.Forecast;
      string next = Signature(value);
      if (next == signature)
        return;
      signature = next;
      Changed();
    }

    private static string Signature(DriveWear d) {
      StringBuilder b = new StringBuilder(256);
      b.Append(d.Verdict).Append('|').Append(d.Forecast).Append('|').Append(d.Basis).Append('|')
        .Append(Math.Round(d.WrittenGigabytes)).Append('|').Append(d.LifeRemaining).Append('|').Append(d.Spare)
        .Append('|').Append(d.MediaErrors).Append('|').Append(d.UnsafeShutdowns).Append('|').Append(d.ThrottleEvents)
        .Append('|').Append(Math.Round(d.Rate30, 1)).Append('|').Append(Math.Round(d.Rate90, 1)).Append('|')
        .Append(d.Daily.Count);
      foreach (DriveWearFinding f in d.Findings)
        b.Append('|').Append(f.Message);
      return b.ToString();
    }

    private Color StateColor(DriveWearVerdict verdict) {
      switch (verdict) {
        case DriveWearVerdict.Worse: return T.Hot;
        case DriveWearVerdict.Watch: return T.Warm;
        case DriveWearVerdict.Good: return T.Signal;
        default: return T.TextTertiary;
      }
    }

    private Color FindingColor(DriveFindingKind kind) {
      switch (kind) {
        case DriveFindingKind.Worse: return T.Hot;
        case DriveFindingKind.Watch: return T.Warm;
        case DriveFindingKind.Good: return T.Signal;
        default: return T.TextTertiary;
      }
    }

    /// <summary>The figure: years of endurance left, else the wear used, else the writes so far.</summary>
    private (string Number, string Unit, string Caption) HeroText(DriveWear d) {
      CultureInfo c = CultureInfo.CurrentCulture;
      if (!double.IsNaN(d.YearsLeft)) {
        if (d.YearsLeft >= 100)
          return ("100+", Tr("years"), Tr("rated endurance left at your pace"));
        if (d.YearsLeft < 1)
          return (Math.Max(1, Math.Round(d.YearsLeft * 12)).ToString("0", c), Tr("months"), Tr("rated endurance left at your pace"));
        return (d.YearsLeft.ToString(d.YearsLeft < 3 ? "0.#" : "0", c), Tr("years"), Tr("rated endurance left at your pace"));
      }
      if (d.IsIdle)
        return ("0", Tr("GB a day"), Tr("written lately"));
      if (!double.IsNaN(d.UsedPercent))
        return (d.UsedPercent.ToString("0", c), Tr("% used"), Tr("the drive's own wear indicator"));
      if (!double.IsNaN(d.WrittenGigabytes)) {
        string tb = DriveWearText.Terabytes(d.WrittenGigabytes);
        int space = tb.LastIndexOf(' ');
        return (tb.Substring(0, space), TrF("{0} written", tb.Substring(space + 1)), Tr("so far"));
      }
      return ("–", "", Tr("nothing read yet"));
    }

    private List<(string Label, string Value, Color Color, double Fraction, Color Meter)> Facts(DriveWear d) {
      CultureInfo c = CultureInfo.CurrentCulture;
      var facts = new List<(string, string, Color, double, Color)>();
      string pace = !double.IsNaN(d.Rate30) ? DriveWearText.PerDay(d.Rate30) +
        " (" + TrN(d.Rate30Days < 30 ? d.Rate30Days : 30, "{0} day", "{0} days") + ")" : Tr("learning");
      facts.Add((Tr("Written a day"), pace, double.IsNaN(d.Rate30) ? T.TextTertiary : T.Text, double.NaN, default));
      if (!double.IsNaN(d.Rate90) && d.Rate90Days >= 45)
        facts.Add((Tr("Over 90 days"), TrF("{0} a day", DriveWearText.PerDay(d.Rate90)), T.Text, double.NaN, default));
      if (!double.IsNaN(d.WrittenGigabytes))
        facts.Add((Tr("Written in total"), DriveWearText.Terabytes(d.WrittenGigabytes), T.Text, double.NaN, default));
      if (!double.IsNaN(d.UsedPercent)) {
        Color meter = d.LifeRemaining <= 5 ? T.Hot : d.LifeRemaining <= 20 ? T.Warm : T.Signal;
        facts.Add((Tr("Wear indicator"), TrF("{0} % used", d.UsedPercent.ToString("0", c)), T.Text, d.UsedPercent / 100, meter));
      }
      if (!double.IsNaN(d.Spare)) {
        bool low = !double.IsNaN(d.SpareThreshold) && d.Spare <= d.SpareThreshold + 10;
        facts.Add((Tr("Spare blocks"), d.Spare.ToString("0", c) + " %", low ? T.Warm : T.Text, double.NaN, default));
      }
      if (!double.IsNaN(d.MediaErrors))
        facts.Add((Tr("Media errors"), Counter(d.MediaErrors, d.MediaErrorsRecent),
          d.MediaErrorsRecent > 0 ? T.Hot : d.MediaErrors > 0 ? T.Warm : T.Text, double.NaN, default));
      if (!double.IsNaN(d.UnsafeShutdowns))
        facts.Add((Tr("Unsafe shutdowns"), Counter(d.UnsafeShutdowns, d.UnsafeShutdownsRecent), T.Text, double.NaN, default));
      if (!double.IsNaN(d.ThrottleEvents))
        facts.Add((Tr("Slowed by heat"), Counter(d.ThrottleEvents, d.ThrottleEventsRecent),
          d.ThrottleEventsRecent > 0 ? T.Warm : T.Text, double.NaN, default));
      return facts;
    }

    private static string Counter(double total, double recent) {
      CultureInfo c = CultureInfo.CurrentCulture;
      string text = total.ToString("0", c);
      if (recent > 0)
        text += "  ·  " + TrF("+{0} in 30 days", recent.ToString("0", c));
      return text;
    }

    protected override int Render(Graphics? g, int width) {
      EnsureFonts();
      DriveWear? d = drive;
      if (d == null)
        return S(60);
      if (g != null)
        Frame(g);
      int pad = S(Theme.ModulePadding);
      int inner = Math.Max(S(200), width - 2 * pad);
      string subtitle = (double.IsNaN(d.CapacityGigabytes) ? "" : DriveWearText.Capacity(d.CapacityGigabytes) + "  ·  ") +
        TrF("since {0}", HealthText.Date(d.FirstDate));
      int y = Header(g, width, "SSD", d.Name, subtitle, Tr(DriveWearText.Verdict(d.Verdict)), StateColor(d.Verdict),
        d.Verdict == DriveWearVerdict.Learning) + S(16);

      (string number, string unit, string caption) = HeroText(d);
      // The figure is about endurance: coloured only when endurance itself is the finding.
      Color heroColor = T.Text;
      foreach (DriveWearFinding f in d.Findings)
        if (f.Key == "life-low" || f.Key == "endurance-soon")
          heroColor = f.Kind == DriveFindingKind.Worse ? T.Hot : f.Kind == DriveFindingKind.Watch ? T.Warm : heroColor;
      var facts = Facts(d);
      bool chart = d.Daily.Count >= 3;
      // Without bars yet (the first days) the table keeps a readable width.
      bool twoColumns = inner >= S(760) && chart;
      int factsHeight = facts.Count * RowHeight;

      if (twoColumns) {
        int left = Math.Max(S(330), Math.Min(S(440), (int)(inner * 0.4)));
        int gap = S(32);
        int heroHeight = Hero(g, pad, y, left, number, unit, caption, heroColor);
        int factsTop = y + heroHeight + S(14);
        DrawFacts(g, facts, pad, factsTop, left);
        int columnBottom = factsTop + factsHeight;
        if (chart && g != null)
          DrawWrites(g, new Rectangle(pad + left + gap, y, inner - left - gap, columnBottom - y), d);
        y = columnBottom;
      } else {
        y += Hero(g, pad, y, inner, number, unit, caption, heroColor) + S(14);
        DrawFacts(g, facts, pad, y, chart ? inner : Math.Min(inner, S(440)));
        y += factsHeight;
        if (chart) {
          y += S(18);
          if (g != null)
            DrawWrites(g, new Rectangle(pad, y, inner, S(140)), d);
          y += S(140);
        }
      }

      // The forecast, what it rests on, and anything worth knowing.
      y += S(18);
      y += Paragraph(g, d.Forecast, BodyFont!, pad, y, inner, T.Text);
      if (d.Basis.Length > 0) {
        y += S(6);
        y += Paragraph(g, d.Basis, BodyFont!, pad, y, inner, T.TextSecondary);
      }
      int shown = 0;
      foreach (DriveWearFinding f in d.Findings) {
        if (f.Kind == DriveFindingKind.Good && d.Findings.Count > 1)
          continue;
        if (shown++ >= 3)
          break;
        y += S(8);
        y += Lamped(g, f.Message, FindingColor(f.Kind), pad, y, inner,
          f.Kind >= DriveFindingKind.Watch ? T.Text : T.TextSecondary);
      }
      return y + pad;
    }

    private void DrawFacts(Graphics? g, List<(string Label, string Value, Color Color, double Fraction, Color Meter)> facts,
      int x, int y, int width) {
      for (int i = 0; i < facts.Count; i++) {
        var f = facts[i];
        y += Fact(g, x, y, width, f.Label, f.Value, f.Color, f.Fraction, f.Meter, i > 0);
      }
    }

    private void DrawWrites(Graphics g, Rectangle area, DriveWear d) {
      var days = new List<(DateTime, double, double)>();
      foreach (DriveWritePoint p in d.Daily)
        days.Add((p.Date, p.Gigabytes, 0));
      int count = days.Count;
      Bars(g, area, Tr("Written per day") + "  ·  " + TrN(count, "last {0} day", "last {0} days"), days,
        Theme.Blend(T.Surface, T.Text, T.IsDark ? 0.42f : 0.36f), T.Text,
        v => v >= 1000 ? (v / 1000).ToString("0.#", CultureInfo.CurrentCulture) + " TB"
          : v.ToString("0", CultureInfo.CurrentCulture) + " GB", d.Pace);
    }
  }

  /// <summary>
  /// The throttling log on the Health page: what held the processor and
  /// graphics card back today, in sentences; time held back per day for a
  /// month as bars, heat on top; the latest episodes; and what is watched.
  /// </summary>
  internal sealed class ThrottleCard : HealthBlock {

    private ThrottleReport? report;
    private bool fullAccess = true;
    private string? signature;
    private const int MaxToday = 4;
    private const int MaxRecent = 5;

    public void Bind(ThrottleReport value, bool hasFullAccess) {
      report = value;
      fullAccess = hasFullAccess;
      AccessibleName = Tr("Throttling");
      string next = Signature(value) + hasFullAccess;
      if (next == signature)
        return;
      signature = next;
      Changed();
    }

    private static string Signature(ThrottleReport r) {
      StringBuilder b = new StringBuilder(256);
      b.Append(r.Enabled).Append('|').Append(r.EpisodeCount).Append('|').Append(r.Today.Ticks).Append('|')
        .Append(string.Join(",", r.Watched));
      foreach (ThrottleSummary s in r.TodaySummary)
        b.Append('|').Append(s.Sentence);
      foreach (ThrottleDay d in r.Daily)
        b.Append('|').Append(Math.Round(d.CpuSeconds + d.GpuSeconds));
      return b.ToString();
    }

    private (string Lamp, Color Tint, bool Neutral) LampState(ThrottleReport r) {
      if (!r.Enabled)
        return (Tr("Off"), T.TextTertiary, true);
      if (r.Watched.Count == 0)
        return (Tr("Not available"), T.TextTertiary, true);
      bool concern = false;
      foreach (ThrottleSummary s in r.TodaySummary)
        concern |= s.IsConcern;
      if (concern)
        return (Tr("Heat today"), T.Warm, false);
      if (r.TodaySummary.Count > 0)
        return (Tr("Limited today"), T.TextTertiary, true);
      return (Tr("None today"), T.Signal, false);
    }

    protected override int Render(Graphics? g, int width) {
      EnsureFonts();
      ThrottleReport? r = report;
      if (r == null)
        return S(60);
      if (g != null)
        Frame(g);
      int pad = S(Theme.ModulePadding);
      int inner = Math.Max(S(200), width - 2 * pad);
      (string lamp, Color tint, bool neutral) = LampState(r);
      int y = Header(g, width, "LIM", Tr("Throttling"), Tr("What held the processor and graphics card back"), lamp, tint,
        neutral) + S(16);

      if (r.Watched.Count == 0) {
        string text = fullAccess
          ? Tr("Neither the processor nor the graphics card reports its limits on this PC, so throttling cannot be logged.")
          : Tr("The processor reports its limits through the PawnIO driver, which is not set up. Graphics cards from " +
            "NVIDIA report theirs without it; none was found here.");
        y += Paragraph(g, text, BodyFont!, pad, y, inner, T.TextSecondary);
        return y + pad;
      }

      double today = 0;
      bool concernToday = false;
      foreach (ThrottleSummary s in r.TodaySummary) {
        today += s.Seconds;
        concernToday |= s.IsConcern;
      }
      string number, unit;
      if (today <= 0) {
        number = "0";
        unit = "min";
      } else {
        string duration = ThrottleText.Duration(today);
        int space = duration.IndexOf(' ');
        number = duration.Substring(0, space);
        unit = duration.Substring(space + 1);
      }
      bool twoColumns = inner >= S(760);
      int left = twoColumns ? Math.Max(S(330), Math.Min(S(440), (int)(inner * 0.4))) : inner;
      int gap = S(32);
      int top = y;
      y += Hero(g, pad, y, left, number, unit, Tr("held back today"), T.Text) + S(14);

      // Today's sentences.
      if (r.TodaySummary.Count == 0) {
        y += Paragraph(g, Tr("Nothing held the processor or graphics card back today."), BodyFont!, pad, y, left,
          T.TextSecondary);
      } else {
        for (int i = 0; i < r.TodaySummary.Count && i < MaxToday; i++) {
          ThrottleSummary s = r.TodaySummary[i];
          if (i > 0)
            y += S(8);
          y += Lamped(g, s.Sentence + Peaks(s), s.IsConcern ? T.Warm : T.TextTertiary, pad, y, left,
            s.IsConcern ? T.Text : T.TextSecondary);
        }
        if (r.TodaySummary.Count > MaxToday) {
          y += S(6);
          y += Paragraph(g, TrF("and {0} more", (r.TodaySummary.Count - MaxToday).ToString(CultureInfo.CurrentCulture)),
            BodyFont!, pad + S(16), y, left - S(16), T.TextTertiary);
        }
      }

      int chartHeight = S(150);
      if (twoColumns) {
        int columnBottom = Math.Max(y, top + chartHeight);
        if (g != null)
          DrawDays(g, new Rectangle(pad + left + gap, top, inner - left - gap, Math.Max(chartHeight, y - top)), r);
        y = columnBottom;
      } else {
        y += S(18);
        if (g != null)
          DrawDays(g, new Rectangle(pad, y, inner, chartHeight), r);
        y += chartHeight;
      }

      // The week, when it holds more than today.
      if (r.Last7Days.Count > 0 && r.EpisodeCount > CountToday(r)) {
        y += S(18);
        if (g != null)
          Write(g, Theme.Caption(Tr("Last 7 days")), CaptionFont!, new Rectangle(pad, y, inner, CaptionFont!.Height),
            T.TextTertiary);
        y += CaptionFont!.Height + S(8);
        for (int i = 0; i < r.Last7Days.Count && i < 3; i++) {
          ThrottleSummary s = r.Last7Days[i];
          if (i > 0)
            y += S(6);
          y += Lamped(g, s.Sentence + "  ·  " + TrN(s.Episodes, "{0} episode", "{0} episodes"),
            s.IsConcern ? T.Warm : T.TextTertiary, pad, y, inner, T.TextSecondary);
        }
      }

      // The latest episodes.
      if (r.Recent.Count > 0) {
        y += S(18);
        y += RecentTable(g, pad, y, inner, r);
      }

      // What is watched, and the reasons in a sentence.
      y += S(16);
      string watched = TrF("Watched: {0}.", string.Join("  ·  ", r.Watched)) + " " + Tr("Power and current limits are designed " +
        "behaviour under full load; heat and board slowdowns point at cooling. Stays on this PC, in throttle-log.json.");
      y += Paragraph(g, watched, CaptionFont!, pad, y, inner, T.TextTertiary);
      return y + pad;
    }

    private static int CountToday(ThrottleReport r) {
      int n = 0;
      foreach (ThrottleSummary s in r.TodaySummary)
        n += s.Episodes;
      return n;
    }

    private static string Peaks(ThrottleSummary s) {
      CultureInfo c = CultureInfo.CurrentCulture;
      List<string> parts = new List<string>();
      if (!double.IsNaN(s.PeakTemperature))
        parts.Add(s.PeakTemperature.ToString("0", c) + " °C");
      if (!double.IsNaN(s.PeakPower))
        parts.Add(s.PeakPower.ToString("0", c) + " W");
      return parts.Count == 0 ? "" : "  ·  " + TrF("peak {0}", string.Join(", ", parts));
    }

    private int RecentTable(Graphics? g, int x, int y, int width, ThrottleReport r) {
      int start = y;
      CultureInfo c = CultureInfo.CurrentCulture;
      int when = x, what = x + Math.Min(S(150), width / 5);
      int longRight = x + (int)(width * 0.66), peakRight = x + (int)(width * 0.8);
      bool narrow = width < S(520);
      if (g != null) {
        Write(g, Theme.Caption(Tr("Latest")), CaptionFont!, new Rectangle(when, y, S(120), CaptionFont!.Height), T.TextTertiary);
        Write(g, Theme.Caption(Tr("What")), CaptionFont!, new Rectangle(what, y, S(120), CaptionFont.Height), T.TextTertiary);
        TextRight(g, Theme.Caption(Tr("How long")), CaptionFont, narrow ? x + width : longRight, y, T.TextTertiary);
        if (!narrow) {
          TextRight(g, Theme.Caption(Tr("Peak")), CaptionFont, peakRight, y, T.TextTertiary);
          TextRight(g, Theme.Caption(Tr("In front")), CaptionFont, x + width, y, T.TextTertiary);
        }
      }
      y += CaptionFont!.Height + S(6);
      int row = S(26);
      for (int i = 0; i < r.Recent.Count && i < MaxRecent; i++) {
        ThrottleEvent e = r.Recent[i];
        if (g != null) {
          Rule(g, y, x, x + width);
          DateTime local = e.StartUtc.ToLocalTime();
          string day = local.Date == DateTime.Today ? local.ToString("t", c)
            : local.ToString(Tr("d MMM"), c) + "  " + local.ToString("t", c);
          int ty = y + (row - RowFont!.Height) / 2;
          Write(g, day, RowFont, new Rectangle(when, ty, what - when - S(8), RowFont.Height), T.TextSecondary);
          string reason = ThrottleText.DeviceName(e.Device) + " " + ThrottleText.Noun(e.Reason) +
            (e.Detail != null && e.Reason != ThrottleReason.Other ? " (" + e.Detail + ")" : "");
          int whatRight = narrow ? x + width - S(70) : longRight - S(70);
          Write(g, reason, RowFont, new Rectangle(what, ty, whatRight - what, RowFont.Height),
            ThrottleText.IsConcern(e.Reason) ? T.Text : T.TextSecondary);
          TextRight(g, ThrottleText.Duration(e.Seconds), ValueFont!, narrow ? x + width : longRight,
            y + (row - ValueFont!.Height) / 2, T.Text);
          if (!narrow) {
            string peak = !double.IsNaN(e.PeakTemperature) ? e.PeakTemperature.ToString("0", c) + " °C" : "–";
            TextRight(g, peak, ValueFont, peakRight, y + (row - ValueFont.Height) / 2, T.TextSecondary);
            string app = e.App ?? "–";
            int appWidth = x + width - peakRight - S(16);
            Size size = Measure(app, RowFont);
            Write(g, app, RowFont, new Rectangle(x + width - Math.Min(size.Width, appWidth), ty,
              Math.Min(size.Width, appWidth), RowFont.Height), T.TextSecondary);
          }
        }
        y += row;
      }
      return y - start;
    }

    private void DrawDays(Graphics g, Rectangle area, ThrottleReport r) {
      var days = new List<(DateTime, double, double)>();
      foreach (ThrottleDay d in r.Daily)
        days.Add((d.Date, (d.CpuSeconds + d.GpuSeconds) / 60, d.ConcernSeconds / 60));
      Bars(g, area, Tr("Held back per day  ·  minutes, heat on top"), days,
        Theme.Blend(T.Surface, T.Text, T.IsDark ? 0.30f : 0.24f), T.Warm,
        v => v.ToString(v < 10 ? "0.#" : "0", CultureInfo.CurrentCulture));
    }
  }
}
