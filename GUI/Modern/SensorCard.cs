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
using System.Windows.Forms;
using OpenHardwareMonitor.Hardware;

namespace OpenHardwareMonitor.GUI.Modern {

  public sealed class CardMetric {

    public CardMetric(string label, string value,
      Severity severity = Severity.Normal, float? fraction = null,
      Severity? meterSeverity = null) {
      Label = label;
      Value = value;
      Severity = severity;
      MeterSeverity = meterSeverity ?? severity;
      Fraction = fraction.HasValue
        ? Math.Max(0, Math.Min(1, fraction.Value)) : (float?)null;
    }

    public string Label { get; }
    public string Value { get; }
    public Severity Severity { get; }

    /// <summary>
    /// State of the meter alone, when it measures something other than the
    /// value text (a drive's fill level beside its temperature).
    /// </summary>
    public Severity MeterSeverity { get; }

    /// <summary>Optional 0..1 fill drawn as a segmented meter.</summary>
    public float? Fraction { get; }

    /// <summary>
    /// Drawn in a quieter ink: an estimate rather than a measurement (its
    /// text starts with "≈").
    /// </summary>
    public bool Quiet { get; set; }
  }

  /// <summary>
  /// One group of a module's spec sheet: label/value pairs, or a small table
  /// when <see cref="Columns"/> is set (per-core clocks, for example).
  /// </summary>
  public sealed class SpecGroup {

    public SpecGroup(string title, params string[] columns) {
      Title = title;
      Columns = columns.Length > 0 ? columns : null;
    }

    public string Title { get; }
    public string[]? Columns { get; }

    /// <summary>A device name above the groups that follow, drawn as a title without rows.</summary>
    public bool Heading { get; set; }
    public List<string[]> Rows { get; } = new List<string[]>();

    /// <summary>Adds a label/value pair; skipped when the value is unknown.</summary>
    public SpecGroup Add(string label, string? value) {
      if (!string.IsNullOrEmpty(value))
        Rows.Add(new[] { label, value! });
      return this;
    }

    public SpecGroup AddRow(params string[] cells) {
      Rows.Add(cells);
      return this;
    }
  }

  /// <summary>What one overview module shows. Built fresh on every update.</summary>
  public sealed class CardModel {
    public string Badge { get; set; } = "";
    public string Title { get; set; } = "";
    public string Subtitle { get; set; } = "";

    /// <summary>
    /// Numeric hero reading; when set it rolls between updates and
    /// <see cref="HeroValue"/> is ignored.
    /// </summary>
    public float? HeroNumber { get; set; }
    public int HeroDecimals { get; set; }

    /// <summary>Text hero reading. Empty, with no number, hides the hero row.</summary>
    public string HeroValue { get; set; } = "";
    public string HeroUnit { get; set; } = "";
    public string HeroLabel { get; set; } = "";
    public Severity HeroSeverity { get; set; }

    /// <summary>
    /// Optional scale under the hero, in display units: a tick every
    /// <see cref="ScaleStep"/>, warm and hot zones and a needle at the reading.
    /// </summary>
    public float? ScaleMin { get; set; }
    public float? ScaleMax { get; set; }
    /// <summary>Where the amber zone starts; it runs to <see cref="ScaleHot"/>.</summary>
    public float? ScaleWarm { get; set; }
    /// <summary>Where the red zone starts; it runs to the end of the scale.</summary>
    public float? ScaleHot { get; set; }
    public float ScaleStep { get; set; } = 10;

    public List<CardMetric> Metrics { get; } = new List<CardMetric>();
    public List<CardMetric> Rows { get; } = new List<CardMetric>();

    /// <summary>Oldest to newest; null hides the trend.</summary>
    public float[]? Trend { get; set; }
    public string TrendLabel { get; set; } = "";

    /// <summary>The sensor behind the trend; clicking the trend opens its history.</summary>
    public ISensor? TrendSensor { get; set; }

    public string? Note { get; set; }

    /// <summary>The spec sheet, filled only while the module is expanded.</summary>
    public List<SpecGroup> Specs { get; } = new List<SpecGroup>();

    internal bool HasHero {
      get { return HeroNumber.HasValue || !string.IsNullOrEmpty(HeroValue); }
    }

    internal bool HasScale {
      get { return HeroNumber.HasValue && ScaleMin.HasValue && ScaleMax.HasValue && ScaleMax > ScaleMin; }
    }
  }

  /// <summary>
  /// A module of the overview rack: a flat surface with a hairline frame, a
  /// headline reading in large DIN figures that roll like an odometer, a
  /// sparkline, an optional scale with a needle, segmented meters, and a spec
  /// sheet that unfolds in place for enthusiasts.
  ///
  /// The steady state is engineered to cost almost nothing: the surface is
  /// rendered once into a cached bitmap, a changing value repaints only its
  /// own region, and everything outside that region is skipped while drawing.
  /// </summary>
  public sealed class SensorCard : Control {

    private const string DetailsText = "DETAILS";
    private const string OpenHistoryText = "OPEN HISTORY";
    private const string AllSensorsText = "ALL SENSORS";
    private const int MeterSegments = 20;

    private const TextFormatFlags Flags = TextFormatFlags.NoPadding |
      TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine |
      TextFormatFlags.PreserveGraphicsTranslateTransform |
      TextFormatFlags.PreserveGraphicsClipping;

    private const TextFormatFlags WrapFlags = TextFormatFlags.NoPadding |
      TextFormatFlags.NoPrefix | TextFormatFlags.WordBreak |
      TextFormatFlags.PreserveGraphicsTranslateTransform |
      TextFormatFlags.PreserveGraphicsClipping;

    private CardModel model = new CardModel();
    private bool hasModel;
    private Theme theme = Theme.Current;
    private bool expanded;
    private bool compact;

    private readonly AnimatedValue hover;
    private readonly AnimatedValue press;
    private readonly AnimatedValue needle;
    private readonly AnimatedValue severityMix;
    private readonly AnimatedValue trendReveal;
    private readonly AnimatedValue ping;
    private readonly AnimatedValue chevron;
    private readonly AnimatedValue detailsHover;
    private readonly Odometer odometer;
    private readonly List<AnimatedValue> metricBars = new List<AnimatedValue>();
    private readonly List<AnimatedValue> rowBars = new List<AnimatedValue>();
    private Severity previousSeverity;

    // Regions in control coordinates, recorded by the last full render, so an
    // animated value can repaint just the pixels it affects.
    private RectangleF heroRegion, trendRegion, scaleRegion;

    // Click targets: the trend opens history, the header toggle opens the
    // spec sheet, the footer link opens the full sensor list.
    private RectangleF trendHitRegion, detailsHitRegion, allSensorsHitRegion;
    private bool trendHover, allSensorsHover;
    private Point pointerDownAt;
    private readonly List<RectangleF> metricBarRegions = new List<RectangleF>();
    private readonly List<RectangleF> rowBarRegions = new List<RectangleF>();
    // Whole metric cells and list rows, so a changed reading repaints only itself.
    private readonly List<RectangleF> metricCellRegions = new List<RectangleF>();
    private readonly List<RectangleF> rowRegions = new List<RectangleF>();

    // Text of a paint is drawn in one batch (see TextBatch). Painting is
    // single-threaded and never nested, so the modules share one.
    private static readonly TextBatch textBatch = new TextBatch();

    // The height for the last width asked, until the layout changes.
    private int preferredWidth = -1;
    private int preferredHeight;

    private string? noteMeasured;
    private Font? noteMeasuredFont;
    private int noteMeasuredWidth;
    private Size noteSize;

    private string? unitMeasured;
    private Font? unitMeasuredFont;
    private int unitWidth;

    private string? badgeMeasured;
    private Font? badgeMeasuredFont;
    private Size badgeTextSize;

    // Per paint: the dirty rectangle (empty means everything) and where the
    // content origin sits in control coordinates.
    private Rectangle paintClip;
    private PointF contentOrigin;

    private Bitmap? chrome;
    private double entranceStart = double.NaN;
    private float entranceDelay;
    private bool pointerDown;

    private int fontDpi;
    private Font? badgeFont, titleFont, captionFont, heroFont, unitFont, valueFont,
      rowFont, rowValueFont, noteFont, specFont, specValueFont, monoFont,
      compactHeroFont, compactUnitFont;
    private Size detailsSize;
    private int titleFontHeight, captionFontHeight, heroFontHeight, valueFontHeight, rowFontHeight,
      rowValueFontHeight, specFontHeight, specValueFontHeight;

    // Reused per paint so a trend costs no allocations in the steady state.
    private PointF[] trendPoints = Array.Empty<PointF>();

    public SensorCard() {
      SetStyle(ControlStyles.AllPaintingInWmPaint |
        ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint |
        ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
      TabStop = true;
      Cursor = Cursors.Hand;
      AccessibleRole = AccessibleRole.PushButton;

      hover = new AnimatedValue(this, Motion.Micro * 1.5f);
      hover.Set(0);
      press = new AnimatedValue(this, Motion.Micro);
      press.Set(0);
      odometer = new Odometer(this) { InvalidateRegion = () => RegionFor(DigitsRegion()) };
      needle = new AnimatedValue(this, Motion.Medium, Easing.Spring) {
        InvalidateRegion = () => RegionFor(scaleRegion)
      };
      severityMix = new AnimatedValue(this, 0.4f) {
        InvalidateRegion = () => RegionFor(RectangleF.Union(heroRegion, trendRegion))
      };
      severityMix.Set(1);
      trendReveal = new AnimatedValue(this, Motion.Long * 1.6f, Easing.OutQuint) {
        InvalidateRegion = () => RegionFor(trendRegion)
      };
      trendReveal.Set(0);
      ping = new AnimatedValue(this, 0.9f) {
        InvalidateRegion = () => RegionFor(trendRegion)
      };
      ping.Set(1);
      chevron = new AnimatedValue(this, Motion.Short, Easing.Spring) {
        InvalidateRegion = () => RegionFor(detailsHitRegion)
      };
      chevron.Set(0);
      detailsHover = new AnimatedValue(this, Motion.Micro) {
        InvalidateRegion = () => RegionFor(detailsHitRegion)
      };
      detailsHover.Set(0);
    }

    /// <summary>The module body was clicked: show this hardware in the sensor list.</summary>
    public event EventHandler? MoreInfoClicked;

    /// <summary>
    /// The trend was clicked on a module whose model has a
    /// <see cref="CardModel.TrendSensor"/>.
    /// </summary>
    public event EventHandler? TrendClicked;

    /// <summary>The spec sheet was opened or closed; the owner refills the model and reflows.</summary>
    public event EventHandler? ExpandedChanged;

    private bool TrendClickable {
      get { return TrendClicked != null && model.TrendSensor != null && !trendHitRegion.IsEmpty; }
    }

    public CardModel Model {
      get { return model; }
      set { ApplyModel(value ?? new CardModel()); }
    }

    /// <summary>True while the spec sheet is open.</summary>
    public bool Expanded {
      get { return expanded; }
      set {
        if (expanded == value)
          return;
        expanded = value;
        preferredWidth = -1;
        chevron.Set(value ? 1 : 0);
        Invalidate();
        ExpandedChanged?.Invoke(this, EventArgs.Empty);
      }
    }

    /// <summary>
    /// Folds the module to a strip: the header and the headline reading with
    /// its trend. The Details toggle unfolds the full module and its spec
    /// sheet. Used for secondary modules when the overview is crowded.
    /// </summary>
    public bool Compact {
      get { return compact; }
      set {
        if (compact == value)
          return;
        compact = value;
        Invalidate();
      }
    }

    /// <summary>Drawn as a strip right now: compact, closed, and with a reading to show.</summary>
    private bool Folded {
      get { return compact && !expanded && model.HasHero; }
    }

    public Theme Theme {
      get { return theme; }
      set {
        theme = value;
        BackColor = theme.Background;
        preferredWidth = -1;
        DiscardChrome();
        Invalidate();
      }
    }

    private bool largeFigures;

    /// <summary>A larger headline reading, for small screens (the Small screen profile).</summary>
    public bool LargeFigures {
      get { return largeFigures; }
      set {
        if (largeFigures == value)
          return;
        largeFigures = value;
        fontDpi = 0;
        preferredWidth = -1;
        DiscardChrome();
        Invalidate();
      }
    }

    /// <summary>
    /// Drawn over the module after everything else, in control coordinates:
    /// the handles of the overview's layout editor (OverviewPanel.Edit.cs).
    /// </summary>
    public Action<Graphics>? Overlay { get; set; }

    /// <summary>
    /// Room around the visible module. Modules have no shadow; the layout
    /// still asks so a future elevation needs no layout change.
    /// </summary>
    public Padding ShadowPadding {
      get { return Padding.Empty; }
    }

    /// <summary>Height of the module at a given width.</summary>
    public int GetPreferredHeight(int width) {
      // The overview asks after every update; the answer only changes with
      // the layout, so the measuring pass runs only then.
      if (width != preferredWidth || fontDpi != DeviceDpi) {
        preferredHeight = (int)Math.Ceiling(Render(null, width));
        preferredWidth = width;
      }
      return preferredHeight;
    }

    /// <summary>Fades the module in and lets it rise into place after <paramref name="delaySeconds"/>.</summary>
    public void PlayEntrance(float delaySeconds) {
      if (!Animator.Enabled || !Animator.IsOnScreen(this))
        return;
      entranceStart = Animator.Now;
      entranceDelay = delaySeconds;
      trendReveal.Set(0, false);
      Animator.Run(() => {
        if (IsDisposed)
          return false;
        Invalidate();
        float progress = EntranceProgress;
        if (progress > 0.3f && trendReveal.Target < 1 && model.Trend != null)
          trendReveal.Set(1);
        return progress < 1;
      });
    }

    private float EntranceProgress {
      get {
        if (double.IsNaN(entranceStart))
          return 1;
        return Easing.OutQuint(
          (float)((Animator.Now - entranceStart - entranceDelay) / Motion.Long));
      }
    }

    private float S(float logical) {
      return logical * DeviceDpi / 96f;
    }

    private Rectangle RegionFor(RectangleF region) {
      if (region.IsEmpty)
        return ClientRectangle;
      return Rectangle.Ceiling(RectangleF.Inflate(region, S(3), S(3)));
    }

    // ---- model changes ------------------------------------------------------

    private void ApplyModel(CardModel next) {
      CardModel previous = model;
      bool layout = !hasModel || LayoutChanged(previous, next);
      string previousText = odometer.Text;
      if (next.HeroNumber.HasValue) {
        bool animate = hasModel && model.HeroNumber.HasValue;
        float number = next.HeroNumber.Value;
        odometer.Set(number.ToString(HeroFormat(next.HeroDecimals),
          CultureInfo.CurrentCulture), number, animate);
        // The needle exists only on a scale. Without one, moving it would
        // repaint the whole module on every frame for nothing; one that
        // would move by less than half a pixel stays put as well.
        if (next.HasScale && (!animate || layout || NeedleMoves(next, number)))
          needle.Set(number, animate && !layout);
      } else {
        odometer.Set(next.HeroValue, float.NaN, false);
      }

      bool severityChanged = hasModel && next.HeroSeverity != model.HeroSeverity;
      if (!hasModel) {
        previousSeverity = next.HeroSeverity;
      } else if (severityChanged) {
        // Colour cross-fade and a single soft ping when a reading moves into
        // (or out of) a warm or hot range - not on every change, which with
        // readings updating each second would mean constant motion.
        previousSeverity = model.HeroSeverity;
        severityMix.Set(0, false);
        severityMix.Set(1);
        ping.Set(0, false);
        ping.Set(1);
      }

      SyncBars(metricBars, next.Metrics, metricBarRegions);
      SyncBars(rowBars, next.Rows, rowBarRegions);

      if (next.Trend != null && next.Trend.Length > 1 && trendReveal.Target < 1 &&
        double.IsNaN(entranceStart))
        trendReveal.Set(1);

      model = next;
      hasModel = true;
      if (layout || !ReferenceEquals(previousText, odometer.Text)) {
        AccessibleName = next.Title;
        AccessibleDescription = (odometer.Text + " " + next.HeroUnit + " " +
          next.HeroLabel).Trim();
      }

      if (layout) {
        preferredWidth = -1;
        Invalidate();
        return;
      }
      // The same layout: repaint only what changed. The odometer, the needle
      // and the meters repaint their own regions as they move.
      if (severityChanged && !scaleRegion.IsEmpty)
        Invalidate(RegionFor(scaleRegion));
      if (next.Trend != null && !TrendEquals(previous.Trend, next.Trend))
        InvalidateRegion(trendRegion);
      for (int i = 0; i < next.Metrics.Count; i++)
        if (!SameReading(previous.Metrics[i], next.Metrics[i]))
          InvalidateRegion(i < metricCellRegions.Count ? metricCellRegions[i] : RectangleF.Empty);
      for (int i = 0; i < next.Rows.Count; i++)
        if (!SameReading(previous.Rows[i], next.Rows[i]))
          InvalidateRegion(i < rowRegions.Count ? rowRegions[i] : RectangleF.Empty);
    }

    private static readonly string[] heroFormats = { "F0", "F1", "F2", "F3" };

    private static string HeroFormat(int decimals) {
      return decimals >= 0 && decimals < heroFormats.Length
        ? heroFormats[decimals] : "F" + decimals.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>A region recorded by the last paint, or everything if there is none yet.</summary>
    private void InvalidateRegion(RectangleF region) {
      if (region.IsEmpty)
        Invalidate();
      else
        Invalidate(RegionFor(region));
    }

    private bool NeedleMoves(CardModel next, float target) {
      if (scaleRegion.IsEmpty)
        return true;
      float min = next.ScaleMin!.Value, max = next.ScaleMax!.Value;
      float from = Math.Max(min, Math.Min(max, needle.Target));
      float to = Math.Max(min, Math.Min(max, target));
      return Math.Abs(to - from) / (max - min) * scaleRegion.Width >= 0.5f;
    }

    private static bool SameReading(CardMetric a, CardMetric b) {
      return a.Value == b.Value && a.Severity == b.Severity &&
        a.MeterSeverity == b.MeterSeverity && a.Quiet == b.Quiet;
    }

    private static bool TrendEquals(float[]? a, float[]? b) {
      if (a == null || b == null || a.Length != b.Length)
        return false;
      return a.AsSpan().SequenceEqual(b);
    }

    /// <summary>
    /// True when the next model needs a new layout and a full repaint:
    /// anything other than readings, severities and the trend changed.
    /// </summary>
    internal static bool LayoutChanged(CardModel a, CardModel b) {
      if (a.Badge != b.Badge || a.Title != b.Title || a.Subtitle != b.Subtitle ||
        a.HeroNumber.HasValue != b.HeroNumber.HasValue || a.HasHero != b.HasHero ||
        a.HeroUnit != b.HeroUnit || a.HeroLabel != b.HeroLabel ||
        a.HasScale != b.HasScale || a.ScaleMin != b.ScaleMin || a.ScaleMax != b.ScaleMax ||
        a.ScaleWarm != b.ScaleWarm || a.ScaleHot != b.ScaleHot || a.ScaleStep != b.ScaleStep ||
        a.Note != b.Note || a.TrendLabel != b.TrendLabel ||
        !ReferenceEquals(a.TrendSensor, b.TrendSensor) ||
        (a.Trend != null && a.Trend.Length > 1) != (b.Trend != null && b.Trend.Length > 1) ||
        a.Specs.Count > 0 || b.Specs.Count > 0 ||
        a.Metrics.Count != b.Metrics.Count || a.Rows.Count != b.Rows.Count)
        return true;
      for (int i = 0; i < a.Metrics.Count; i++)
        if (a.Metrics[i].Label != b.Metrics[i].Label ||
          a.Metrics[i].Fraction.HasValue != b.Metrics[i].Fraction.HasValue)
          return true;
      for (int i = 0; i < a.Rows.Count; i++)
        if (a.Rows[i].Label != b.Rows[i].Label ||
          a.Rows[i].Fraction.HasValue != b.Rows[i].Fraction.HasValue)
          return true;
      return false;
    }

    private void SyncBars(List<AnimatedValue> bars, List<CardMetric> items,
      List<RectangleF> regions) {
      while (bars.Count < items.Count) {
        int index = bars.Count;
        AnimatedValue bar = new AnimatedValue(this, Motion.Medium) {
          InvalidateRegion = () => RegionFor(index < regions.Count ? regions[index] : RectangleF.Empty)
        };
        bar.Set(0);
        bars.Add(bar);
      }
      for (int i = 0; i < items.Count; i++) {
        if (!items[i].Fraction.HasValue)
          continue;
        float target = items[i].Fraction!.Value;
        // A meter only moves when a segment would change.
        bars[i].Set(target, Math.Abs(bars[i].Target - target) >= 0.5f / MeterSegments);
      }
    }

    private Color HeroColor(Severity severity) {
      return severity == Severity.Normal ? theme.Text : theme.ForSeverity(severity);
    }

    // ---- fonts ----------------------------------------------------------------

    private void EnsureFonts() {
      if (fontDpi == DeviceDpi && badgeFont != null)
        return;
      DisposeFonts();
      int dpi = DeviceDpi;
      fontDpi = dpi;
      badgeFont = Theme.CaptionFont(dpi, 7.5f);
      titleFont = Theme.CreateFont(Theme.SemiboldFamily, 10.5f, FontStyle.Regular, dpi);
      captionFont = Theme.CaptionFont(dpi, 7.5f);
      float figure = largeFigures ? 1.3f : 1f;
      heroFont = Theme.CreateFont(Theme.DisplayFamily, 34f * figure, FontStyle.Regular, dpi);
      unitFont = Theme.CreateFont(Theme.FigureLightFamily, 15f * figure, FontStyle.Regular, dpi);
      valueFont = Theme.FigureFont(dpi, 13f);
      rowFont = Theme.CreateFont(Theme.TextFamily, 9f, FontStyle.Regular, dpi);
      rowValueFont = Theme.FigureFont(dpi, 10.5f);
      noteFont = Theme.CreateFont(Theme.TextFamily, 8.5f, FontStyle.Regular, dpi);
      specFont = Theme.CreateFont(Theme.TextFamily, 8.5f, FontStyle.Regular, dpi);
      specValueFont = Theme.FigureFont(dpi, 10f);
      monoFont = Theme.CreateFont(Theme.MonoFamily, 8.5f, FontStyle.Regular, dpi);
      compactHeroFont = Theme.CreateFont(Theme.DisplayFamily, 21f * figure * figure, FontStyle.Regular, dpi);
      compactUnitFont = Theme.CreateFont(Theme.FigureLightFamily, 11f * figure, FontStyle.Regular, dpi);
      detailsSize = TextRenderer.MeasureText(DetailsText, captionFont, Size.Empty, Flags);
      // Font.Height creates a screen device context on every call; a paint
      // asks dozens of times, so the heights are read once per font.
      titleFontHeight = titleFont.Height;
      captionFontHeight = captionFont.Height;
      heroFontHeight = heroFont.Height;
      valueFontHeight = valueFont.Height;
      rowFontHeight = rowFont.Height;
      rowValueFontHeight = rowValueFont.Height;
      specFontHeight = specFont.Height;
      specValueFontHeight = specValueFont.Height;
    }

    private void DisposeFonts() {
      foreach (Font? font in new[] { badgeFont, titleFont, captionFont, heroFont, unitFont,
        valueFont, rowFont, rowValueFont, noteFont, specFont, specValueFont, monoFont,
        compactHeroFont, compactUnitFont })
        font?.Dispose();
      badgeFont = null;
    }

    private void DiscardChrome() {
      chrome?.Dispose();
      chrome = null;
    }

    protected override void OnDpiChangedAfterParent(EventArgs e) {
      base.OnDpiChangedAfterParent(e);
      fontDpi = 0;
      preferredWidth = -1;
      DiscardChrome();
      Invalidate();
    }

    protected override void OnSizeChanged(EventArgs e) {
      base.OnSizeChanged(e);
      DiscardChrome();
    }

    protected override void Dispose(bool disposing) {
      if (disposing) {
        DisposeFonts();
        DiscardChrome();
      }
      base.Dispose(disposing);
    }

    // ---- painting -------------------------------------------------------------

    protected override void OnPaint(PaintEventArgs e) {
      Graphics g = e.Graphics;
      float hoverAmount = hover.Value;
      float pressAmount = press.Value;
      float enter = EntranceProgress;

      bool steady = hoverAmount < 0.001f && pressAmount < 0.001f && enter > 0.999f;
      float offsetY = (1 - enter) * S(10);
      RectangleF surface = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
      if (pressAmount > 0)
        surface.Inflate(-S(1) * pressAmount, -S(1) * pressAmount);
      surface.Offset(0, offsetY);

      if (steady) {
        Bitmap background = GetChrome(surface);
        g.DrawImage(background, e.ClipRectangle, e.ClipRectangle, GraphicsUnit.Pixel);
      } else {
        DrawChrome(g, surface, hoverAmount);
      }

      g.SmoothingMode = SmoothingMode.AntiAlias;
      g.PixelOffsetMode = PixelOffsetMode.Half;

      if (Focused && ShowFocusCues) {
        RectangleF ring = RectangleF.Inflate(surface, -S(2), -S(2));
        using (GraphicsPath path = Theme.RoundedRect(ring, S(Theme.RadiusModule - 2)))
          g.DrawPath(PaintCache.Pen(theme.Accent, Math.Max(1f, S(1.5f))), path);
      }

      float originX = (float)Math.Round(surface.X - 0.5f);
      float originY = (float)Math.Round(surface.Y - 0.5f);
      contentOrigin = new PointF(originX, originY);
      paintClip = e.ClipRectangle == ClientRectangle ? Rectangle.Empty : e.ClipRectangle;

      GraphicsState state = g.Save();
      g.TranslateTransform(originX, originY);
      textBatch.Begin();
      textBatch.Offset = new Point((int)originX, (int)originY);
      try {
        Render(g, (int)Math.Round(surface.Width + 1), hoverAmount);
      } catch {
        textBatch.Cancel();
        throw;
      } finally {
        g.Restore(state);
        paintClip = Rectangle.Empty;
      }
      // Text goes on top of the shapes, through one device context.
      textBatch.Flush(g, e.ClipRectangle);
      Overlay?.Invoke(g);

      if (enter < 1)
        g.FillRectangle(PaintCache.Brush(Color.FromArgb((int)Math.Round((1 - enter) * 255),
          theme.Background)), ClientRectangle);
    }

    private Bitmap GetChrome(RectangleF surface) {
      if (chrome != null && chrome.Width == Width && chrome.Height == Height)
        return chrome;
      DiscardChrome();
      Bitmap bitmap = new Bitmap(Math.Max(1, Width), Math.Max(1, Height),
        PixelFormat.Format32bppPArgb);
      using (Graphics g = Graphics.FromImage(bitmap))
        DrawChrome(g, surface, 0);
      chrome = bitmap;
      return bitmap;
    }

    /// <summary>Flat surface and hairline frame; hover steps the tone and strengthens the line.</summary>
    private void DrawChrome(Graphics g, RectangleF surface, float hoverAmount) {
      g.Clear(theme.Background);
      g.SmoothingMode = SmoothingMode.AntiAlias;
      g.PixelOffsetMode = PixelOffsetMode.Half;
      using (GraphicsPath path = Theme.RoundedRect(surface, S(Theme.RadiusModule))) {
        g.FillPath(PaintCache.Brush(ColorMath.Lerp(theme.Surface, theme.SurfaceHover, hoverAmount)), path);
        g.DrawPath(PaintCache.Pen(ColorMath.Lerp(theme.Border, theme.BorderStrong, hoverAmount),
          Math.Max(1f, S(1))), path);
      }
    }

    /// <summary>True when a content-space rectangle needs drawing this paint.</summary>
    private bool Dirty(RectangleF content) {
      if (paintClip.IsEmpty)
        return true;
      content.Offset(contentOrigin);
      content.Inflate(S(2), S(2));
      return content.IntersectsWith(paintClip);
    }

    private RectangleF ToControl(RectangleF content) {
      content.Offset(contentOrigin);
      return content;
    }

    private static void Write(Graphics g, string text, Font font, float x, float y, Color color) {
      Point at = new Point((int)Math.Round(x), (int)Math.Round(y));
      if (textBatch.Active)
        textBatch.Draw(text, font, at, color, Flags);
      else
        TextRenderer.DrawText(g, text, font, at, color, Flags);
    }

    private static void Write(Graphics g, string text, Font font, RectangleF bounds, Color color,
      TextFormatFlags extra = TextFormatFlags.Default) {
      Write(g, text, font, Rectangle.Round(bounds), color,
        Flags | TextFormatFlags.EndEllipsis | extra);
    }

    private static void Write(Graphics g, string text, Font font, Rectangle bounds, Color color,
      TextFormatFlags flags) {
      if (textBatch.Active)
        textBatch.Draw(text, font, bounds, color, flags);
      else
        TextRenderer.DrawText(g, text, font, bounds, color, flags);
    }

    /// <summary>
    /// The rolling digits and the unit after them, old and new text alike:
    /// all an odometer frame repaints. The rest of the hero line, and the
    /// trend beside it, stay untouched.
    /// </summary>
    private RectangleF DigitsRegion() {
      if (heroRegion.IsEmpty || heroFont == null || unitFont == null)
        return heroRegion;
      if (!ReferenceEquals(unitMeasured, model.HeroUnit) ||
        !ReferenceEquals(unitMeasuredFont, unitFont)) {
        unitWidth = TextRenderer.MeasureText(model.HeroUnit, unitFont, Size.Empty, Flags).Width;
        unitMeasured = model.HeroUnit;
        unitMeasuredFont = unitFont;
      }
      float width = S(1) + odometer.MeasureWidest(heroFont) + S(4) + unitWidth + S(2);
      return new RectangleF(heroRegion.X - S(1), heroRegion.Y,
        Math.Min(width, heroRegion.Width + S(1)), heroRegion.Height);
    }

    private Size NoteSize(string note, int width) {
      if (!ReferenceEquals(noteMeasured, note) || noteMeasuredWidth != width ||
        !ReferenceEquals(noteMeasuredFont, noteFont)) {
        noteSize = TextRenderer.MeasureText(note, noteFont!, new Size(width, int.MaxValue),
          TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.WordBreak);
        noteMeasured = note;
        noteMeasuredWidth = width;
        noteMeasuredFont = noteFont;
      }
      return noteSize;
    }

    private Size BadgeTextSize() {
      if (!ReferenceEquals(badgeMeasured, model.Badge) ||
        !ReferenceEquals(badgeMeasuredFont, badgeFont)) {
        badgeTextSize = TextRenderer.MeasureText(model.Badge, badgeFont!, Size.Empty, Flags);
        badgeMeasured = model.Badge;
        badgeMeasuredFont = badgeFont;
      }
      return badgeTextSize;
    }

    private void Rule(Graphics g, float y, float width) {
      float ry = (float)Math.Round(y) + 0.5f;
      g.DrawLine(PaintCache.Pen(theme.Border, Math.Max(1f, S(1))), S(1), ry, width - S(1), ry);
    }

    /// <summary>
    /// Lays out and, when a Graphics is supplied, draws the module contents
    /// at the origin. Measuring and drawing share one pass so the preferred
    /// height always matches what is drawn. Sections outside the dirty
    /// rectangle are skipped.
    /// </summary>
    private float Render(Graphics? g, int width, float hoverAmount = 0) {
      EnsureFonts();
      System.Diagnostics.Debug.Assert(badgeFont != null && titleFont != null &&
        captionFont != null && heroFont != null && unitFont != null && valueFont != null &&
        rowFont != null && rowValueFont != null && noteFont != null && specFont != null &&
        specValueFont != null && monoFont != null);
      bool drawing = g != null;
      float pad = S(Theme.ModulePadding);
      float x = pad;
      float y = pad;
      float inner = Math.Max(S(120), width - 2 * pad);

      // Header: code box, title, caption subtitle, Details toggle.
      float headerHeight = titleFontHeight + S(2) + captionFontHeight;
      float toggleWidth = detailsSize.Width + S(26);
      Size badgeText = BadgeTextSize();
      float badgeWidth = Math.Max(S(30), badgeText.Width + S(10));
      float titleX = x + badgeWidth + S(10);
      float titleWidth = Math.Max(S(40), width - pad - titleX - toggleWidth - S(10));
      RectangleF toggle = new RectangleF(width - pad - toggleWidth + S(4), y - S(4),
        toggleWidth, captionFontHeight + S(8));
      if (drawing) {
        detailsHitRegion = ToControl(RectangleF.Inflate(toggle, S(6), S(4)));
        if (Dirty(new RectangleF(0, 0, width, pad + headerHeight))) {
          RectangleF badge = new RectangleF(x, y + S(1), badgeWidth, S(18));
          using (GraphicsPath path = Theme.RoundedRect(badge, S(Theme.RadiusSmall)))
            g!.DrawPath(PaintCache.Pen(theme.BorderStrong, Math.Max(1f, S(1))), path);
          Write(g!, model.Badge, badgeFont!, badge, theme.TextSecondary,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
          Write(g!, model.Title, titleFont, new RectangleF(titleX, y - S(2), titleWidth, titleFontHeight),
            theme.Text);
          Write(g!, Theme.Caption(model.Subtitle), captionFont,
            new RectangleF(titleX, y - S(2) + titleFontHeight + S(2), titleWidth, captionFontHeight),
            theme.TextTertiary);
          DrawDetailsToggle(g!, toggle);
        }
      }
      y += headerHeight;
      if (Folded)
        return RenderFolded(g, width, x, y, inner, hoverAmount) + pad;
      bool anything = false;

      // Hero reading with its trend and optional scale.
      if (model.HasHero) {
        y += S(14);
        anything = true;
        float trendWidth = model.Trend != null && model.Trend.Length > 1
          ? Math.Min(S(240), inner * 0.44f) : 0;
        float heroHeight = heroFontHeight + captionFontHeight;
        RectangleF heroBlock = new RectangleF(x, y,
          inner - (trendWidth > 0 ? trendWidth + S(12) : 0), heroHeight);
        RectangleF area = trendWidth > 0
          ? new RectangleF(width - pad - trendWidth, y + S(10), trendWidth,
            heroFontHeight - S(14))
          : RectangleF.Empty;

        if (drawing) {
          heroRegion = ToControl(new RectangleF(x, y, heroBlock.Width, heroFontHeight));
          trendRegion = trendWidth > 0
            ? ToControl(RectangleF.Inflate(area, S(10), S(10)))
            : RectangleF.Empty;
          trendHitRegion = trendWidth > 0
            ? ToControl(RectangleF.FromLTRB(area.Left - S(8), area.Top - S(8),
              area.Right + S(8), y + heroHeight + S(2)))
            : RectangleF.Empty;
        }

        float mix = severityMix.Value;
        if (drawing && Dirty(heroBlock)) {
          Color heroColor = ColorMath.Lerp(HeroColor(previousSeverity),
            HeroColor(model.HeroSeverity), mix);
          Color behind = ColorMath.Lerp(theme.Surface, theme.SurfaceHover, hoverAmount);
          odometer.Draw(g!, heroFont, new PointF(x - S(1), y), heroColor, behind, textBatch);
          float heroWidth = odometer.Measure(heroFont);
          float baseline = y + Theme.Ascent(heroFont);
          Write(g!, model.HeroUnit, unitFont!, x + heroWidth + S(4),
            baseline - Theme.Ascent(unitFont!), theme.TextTertiary);
          Write(g!, Theme.Caption(model.HeroLabel), captionFont,
            new RectangleF(x, y + heroFontHeight - S(2), Math.Max(S(40), heroBlock.Width), captionFontHeight),
            theme.TextTertiary);
        }

        if (drawing && trendWidth > 0 && Dirty(RectangleF.FromLTRB(area.Left - S(10),
          area.Top - S(10), area.Right + S(10), y + heroHeight + S(2)))) {
          Color trendColor = ColorMath.Lerp(theme.ForSeverity(previousSeverity),
            theme.ForSeverity(model.HeroSeverity), mix);
          DrawTrend(g!, area, model.Trend!, trendColor, MinimumTrendRange(), trendReveal.Value);
          bool opens = trendHover && TrendClickable;
          Write(g!, opens ? OpenHistoryText + "  ›" : Theme.Caption(model.TrendLabel), captionFont,
            new RectangleF(area.Left, y + heroFontHeight - S(2), area.Width, captionFontHeight),
            opens ? theme.Text : theme.TextTertiary, TextFormatFlags.Right);
        }
        y += heroHeight;

        if (model.HasScale) {
          y += S(10);
          RectangleF scale = new RectangleF(x, y, inner, S(12));
          if (drawing) {
            scaleRegion = ToControl(RectangleF.Inflate(scale, S(4), S(4)));
            if (Dirty(scale))
              DrawScale(g!, scale);
          }
          y += scale.Height;
        } else if (drawing) {
          scaleRegion = RectangleF.Empty;
        }
      } else if (drawing) {
        heroRegion = RectangleF.Empty;
        trendRegion = RectangleF.Empty;
        trendHitRegion = RectangleF.Empty;
        scaleRegion = RectangleF.Empty;
      }

      // Secondary readings in a grid under a rule.
      if (drawing) {
        metricBarRegions.Clear();
        metricCellRegions.Clear();
      }
      if (model.Metrics.Count > 0) {
        y += S(14);
        if (drawing && anything && Dirty(new RectangleF(0, y - S(1), width, S(2))))
          Rule(g!, y, width);
        y += anything ? S(14) : 0;
        anything = true;
        int count = model.Metrics.Count;
        float columnGap = S(16);
        int columns = count % 3 == 0 && inner >= S(300) &&
          MetricsFit((inner - 2 * columnGap) / 3) ? 3 : Math.Min(2, count);
        float cellWidth = (inner - (columns - 1) * columnGap) / columns;
        bool bars = model.Metrics.Exists(m => m.Fraction.HasValue);
        float cellHeight = captionFontHeight + S(3) + valueFontHeight + (bars ? S(10) : 0);
        for (int i = 0; i < count; i++) {
          CardMetric metric = model.Metrics[i];
          float cx = x + (i % columns) * (cellWidth + columnGap);
          float cy = y + (i / columns) * (cellHeight + S(12));
          RectangleF barRect = new RectangleF(cx,
            cy + captionFontHeight + S(3) + valueFontHeight + S(5), cellWidth, S(4));
          if (!drawing)
            continue;
          metricBarRegions.Add(metric.Fraction.HasValue ? ToControl(barRect) : RectangleF.Empty);
          RectangleF cell = new RectangleF(cx, cy, cellWidth, cellHeight);
          metricCellRegions.Add(ToControl(cell));
          if (!Dirty(cell))
            continue;
          // Each part on its own, so a moving meter does not redraw the text above it.
          RectangleF captionRect = new RectangleF(cx, cy, cellWidth, captionFontHeight);
          if (Dirty(captionRect))
            Write(g!, Theme.Caption(metric.Label), captionFont, captionRect, theme.TextTertiary);
          RectangleF valueRect = new RectangleF(cx, cy + captionFontHeight + S(3), cellWidth,
            valueFontHeight);
          if (Dirty(valueRect)) {
            Color valueColor = metric.Severity == Severity.Normal
              ? (metric.Quiet ? theme.TextSecondary : theme.Text) : theme.ForSeverity(metric.Severity);
            Write(g!, metric.Value, valueFont, valueRect, valueColor);
          }
          if (metric.Fraction.HasValue && i < metricBars.Count && Dirty(barRect))
            DrawMeter(g!, barRect, metricBars[i].Value, metric.MeterSeverity);
        }
        int rows = (count + columns - 1) / columns;
        y += rows * cellHeight + (rows - 1) * S(12);
      }

      // List rows (fans, drives, rails).
      if (drawing) {
        rowBarRegions.Clear();
        rowRegions.Clear();
      }
      if (model.Rows.Count > 0) {
        y += S(14);
        if (drawing && anything && Dirty(new RectangleF(0, y - S(1), width, S(2))))
          Rule(g!, y, width);
        y += anything ? S(12) : 0;
        anything = true;
        for (int i = 0; i < model.Rows.Count; i++) {
          CardMetric row = model.Rows[i];
          float lineHeight = Math.Max(rowFontHeight, rowValueFontHeight);
          float rowHeight = lineHeight + (row.Fraction.HasValue ? S(7) : 0);
          RectangleF barRect = new RectangleF(x, y + lineHeight + S(4), inner, S(3));
          if (drawing) {
            rowBarRegions.Add(row.Fraction.HasValue ? ToControl(barRect) : RectangleF.Empty);
            rowRegions.Add(ToControl(new RectangleF(x, y, inner, rowHeight)));
            if (Dirty(new RectangleF(x, y, inner, rowHeight))) {
              Size valueSize = TextRenderer.MeasureText(row.Value, rowValueFont, Size.Empty, Flags);
              Write(g!, row.Label, rowFont,
                new RectangleF(x, y + (lineHeight - rowFontHeight) / 2,
                  inner - valueSize.Width - S(12), rowFontHeight), theme.TextSecondary);
              Color valueColor = row.Severity == Severity.Normal
                ? (row.Quiet ? theme.TextSecondary : theme.Text) : theme.ForSeverity(row.Severity);
              Write(g!, row.Value, rowValueFont, x + inner - valueSize.Width,
                y + (lineHeight - rowValueFontHeight) / 2, valueColor);
              if (row.Fraction.HasValue && i < rowBars.Count)
                DrawMeter(g!, barRect, rowBars[i].Value, row.MeterSeverity);
            }
          }
          y += rowHeight + S(9);
        }
        y -= S(9);
      }

      // Footnote.
      if (!string.IsNullOrEmpty(model.Note)) {
        y += anything ? S(14) : S(12);
        Size noteSize = NoteSize(model.Note!, (int)inner);
        if (drawing && Dirty(new RectangleF(x, y, inner, noteSize.Height)))
          Write(g!, model.Note!, noteFont!,
            new Rectangle((int)x, (int)y, (int)inner, noteSize.Height),
            theme.TextSecondary, WrapFlags);
        y += noteSize.Height;
      }

      // Spec sheet.
      if (expanded) {
        y = RenderSpecs(g, width, x, y, inner);
      } else if (drawing) {
        allSensorsHitRegion = RectangleF.Empty;
      }

      return y + pad;
    }

    /// <summary>Whether every metric value fits a cell of the given width without an ellipsis.</summary>
    private bool MetricsFit(float cellWidth) {
      foreach (CardMetric metric in model.Metrics)
        if (TextRenderer.MeasureText(metric.Value, valueFont!, Size.Empty, Flags).Width > cellWidth)
          return false;
      return true;
    }

    /// <summary>
    /// The strip of a folded module: the headline reading in smaller figures,
    /// its caption with the one other reading that matters most (a warm or
    /// hot one first), and the trend. Returns the bottom of the content.
    /// </summary>
    private float RenderFolded(Graphics? g, int width, float x, float y, float inner,
      float hoverAmount) {
      bool drawing = g != null;
      Font hero = compactHeroFont!;
      Font caption = captionFont!;
      float pad = S(Theme.ModulePadding);
      y += S(12);
      float trendWidth = model.Trend != null && model.Trend.Length > 1
        ? Math.Min(S(150), inner * 0.36f) : 0;
      float blockWidth = inner - (trendWidth > 0 ? trendWidth + S(12) : 0);
      float height = hero.Height + caption.Height;
      RectangleF area = trendWidth > 0
        ? new RectangleF(width - pad - trendWidth, y + S(6), trendWidth, hero.Height - S(10))
        : RectangleF.Empty;
      RectangleF trendBox = trendWidth > 0
        ? RectangleF.FromLTRB(area.Left - S(8), area.Top - S(8), area.Right + S(8), y + height + S(2))
        : RectangleF.Empty;

      if (drawing) {
        heroRegion = ToControl(new RectangleF(x, y, blockWidth, hero.Height));
        trendRegion = trendWidth > 0 ? ToControl(RectangleF.Inflate(area, S(10), S(10))) : RectangleF.Empty;
        trendHitRegion = trendWidth > 0 ? ToControl(trendBox) : RectangleF.Empty;
        scaleRegion = RectangleF.Empty;
        metricBarRegions.Clear();
        rowBarRegions.Clear();
        allSensorsHitRegion = RectangleF.Empty;
      }

      float mix = severityMix.Value;
      if (drawing && Dirty(new RectangleF(x, y, blockWidth, height))) {
        Color heroColor = ColorMath.Lerp(HeroColor(previousSeverity),
          HeroColor(model.HeroSeverity), mix);
        Color behind = ColorMath.Lerp(theme.Surface, theme.SurfaceHover, hoverAmount);
        odometer.Draw(g!, hero, new PointF(x - S(1), y), heroColor, behind);
        float heroWidth = odometer.Measure(hero);
        float baseline = y + Theme.Ascent(hero);
        Write(g!, model.HeroUnit, compactUnitFont!, x + heroWidth + S(3),
          baseline - Theme.Ascent(compactUnitFont!), theme.TextTertiary);

        float captionY = y + hero.Height - S(2);
        string label = Theme.Caption(model.HeroLabel);
        Size labelSize = TextRenderer.MeasureText(label, caption, Size.Empty, Flags);
        Write(g!, label, caption, new RectangleF(x, captionY, blockWidth, caption.Height),
          theme.TextTertiary);
        CardMetric? aside = FoldedAside();
        float asideX = x + labelSize.Width + S(4);
        if (aside != null && asideX < x + blockWidth - S(24)) {
          Color color = aside.Severity == Severity.Normal ? theme.TextTertiary
            : theme.ForSeverity(aside.Severity);
          Write(g!, "·  " + Theme.Caption(aside.Label + " " + aside.Value), caption,
            new RectangleF(asideX, captionY, x + blockWidth - asideX, caption.Height), color);
        }
      }

      if (drawing && trendWidth > 0 && Dirty(trendBox)) {
        Color trendColor = ColorMath.Lerp(theme.ForSeverity(previousSeverity),
          theme.ForSeverity(model.HeroSeverity), mix);
        DrawTrend(g!, area, model.Trend!, trendColor, MinimumTrendRange(), trendReveal.Value);
        if (trendHover && TrendClickable)
          Write(g!, OpenHistoryText + "  ›", caption,
            new RectangleF(area.Left, y + hero.Height - S(2), area.Width, caption.Height),
            theme.Text, TextFormatFlags.Right);
      }
      return y + height;
    }

    /// <summary>The reading a folded module mentions beside its headline: the worst warm or hot one, else the first.</summary>
    private CardMetric? FoldedAside() {
      CardMetric? first = null, worst = null;
      foreach (List<CardMetric> list in new[] { model.Metrics, model.Rows })
        foreach (CardMetric metric in list) {
          if (metric.Value == "–")
            continue;
          first ??= metric;
          if (metric.Severity != Severity.Normal && (worst == null || metric.Severity > worst.Severity))
            worst = metric;
        }
      return worst ?? first;
    }

    private void DrawDetailsToggle(Graphics g, RectangleF toggle) {
      float h = Math.Max(detailsHover.Value, expanded ? 1 : 0);
      if (h > 0.01f) {
        using (GraphicsPath path = Theme.RoundedRect(toggle, S(Theme.RadiusSmall)))
          g.FillPath(PaintCache.Brush(ColorMath.WithAlpha(theme.SurfaceSunken, h)), path);
      }
      Color color = ColorMath.Lerp(theme.TextSecondary, theme.Text, h);
      Write(g!, DetailsText, captionFont!, toggle.X + S(6), toggle.Y + (toggle.Height - captionFontHeight) / 2, color);
      // Chevron: points down when closed, up when open, turned on a spring.
      float cx = toggle.Right - S(9), cy = toggle.Y + toggle.Height / 2;
      float t = chevron.Value;
      float arm = S(3);
      float dy = arm * (1 - 2 * t);
      Pen pen = PaintCache.Pen(color, Math.Max(1f, S(1.25f)));
      g.DrawLine(pen, cx - arm, cy - dy / 2, cx, cy + dy / 2);
      g.DrawLine(pen, cx, cy + dy / 2, cx + arm, cy - dy / 2);
    }

    /// <summary>
    /// The spec sheet: grouped label/value rows separated by hairlines, and
    /// small tables right-aligned in figure type.
    /// </summary>
    private float RenderSpecs(Graphics? g, int width, float x, float y, float inner) {
      System.Diagnostics.Debug.Assert(titleFont != null && captionFont != null &&
        specFont != null && specValueFont != null && monoFont != null);
      bool drawing = g != null;
      y += S(14);
      if (drawing && Dirty(new RectangleF(0, y - S(1), width, S(2))))
        Rule(g!, y, width);
      y += S(4);
      float rowHeight = Math.Max(specFontHeight, specValueFontHeight) + S(7);
      Pen hairline = PaintCache.Pen(ColorMath.WithAlpha(theme.Border, 0.7f), Math.Max(1f, S(1)));
      foreach (SpecGroup group in model.Specs) {
        if (group.Heading) {
          y += S(18);
          if (drawing && Dirty(new RectangleF(x, y, inner, titleFontHeight)))
            Write(g!, group.Title, titleFont!, new RectangleF(x, y, inner, titleFontHeight), theme.Text);
          y += titleFontHeight - S(4);
          continue;
        }
        if (group.Rows.Count == 0)
          continue;
        y += S(12);
        if (drawing && Dirty(new RectangleF(x, y, inner, captionFontHeight)))
          Write(g!, Theme.Caption(group.Title), captionFont!, new RectangleF(x, y, inner, captionFontHeight),
            theme.TextTertiary);
        y += captionFontHeight + S(4);
        if (group.Columns != null) {
          int n = group.Columns.Length;
          float first = inner * (n > 3 ? 0.34f : 0.44f);
          float column = n > 1 ? (inner - first) / (n - 1) : 0;
          if (drawing && Dirty(new RectangleF(x, y, inner, rowHeight))) {
            for (int c = 0; c < n; c++) {
              RectangleF cell = c == 0 ? new RectangleF(x, y, first, rowHeight)
                : new RectangleF(x + first + (c - 1) * column, y, column, rowHeight);
              Write(g!, Theme.Caption(group.Columns[c]), captionFont!, cell, theme.TextTertiary,
                TextFormatFlags.VerticalCenter | (c == 0 ? TextFormatFlags.Left : TextFormatFlags.Right));
            }
            g!.DrawLine(hairline, x, (float)Math.Round(y + rowHeight) - 0.5f, x + inner, (float)Math.Round(y + rowHeight) - 0.5f);
          }
          y += rowHeight;
          foreach (string[] row in group.Rows) {
            if (drawing && Dirty(new RectangleF(x, y, inner, rowHeight))) {
              for (int c = 0; c < n && c < row.Length; c++) {
                RectangleF cell = c == 0 ? new RectangleF(x, y, first, rowHeight)
                  : new RectangleF(x + first + (c - 1) * column, y, column, rowHeight);
                Write(g!, row[c], c == 0 ? specFont! : specValueFont!, cell,
                  c == 0 ? theme.TextSecondary : theme.Text,
                  TextFormatFlags.VerticalCenter | (c == 0 ? TextFormatFlags.Left : TextFormatFlags.Right));
              }
            }
            y += rowHeight;
          }
        } else {
          foreach (string[] row in group.Rows) {
            if (drawing && Dirty(new RectangleF(x, y, inner, rowHeight))) {
              string value = row.Length > 1 ? row[1] : "";
              bool mono = value.StartsWith("0x", StringComparison.Ordinal);
              Font valueFont = mono ? monoFont! : specValueFont;
              Size valueSize = TextRenderer.MeasureText(value, valueFont, Size.Empty, Flags);
              float valueWidth = Math.Min(valueSize.Width, inner * 0.62f);
              Write(g!, row[0], specFont, new RectangleF(x, y, inner - valueWidth - S(12), rowHeight),
                theme.TextSecondary, TextFormatFlags.VerticalCenter);
              Write(g!, value, valueFont, new RectangleF(x + inner - valueWidth, y, valueWidth, rowHeight),
                theme.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.Right);
              g!.DrawLine(hairline, x, (float)Math.Round(y + rowHeight) - 0.5f, x + inner, (float)Math.Round(y + rowHeight) - 0.5f);
            }
            y += rowHeight;
          }
        }
      }

      // Footer link to the full list.
      y += S(14);
      Size linkSize = TextRenderer.MeasureText(AllSensorsText + "  ›", captionFont!, Size.Empty, Flags);
      RectangleF link = new RectangleF(x, y, linkSize.Width, captionFontHeight);
      if (drawing) {
        allSensorsHitRegion = ToControl(RectangleF.Inflate(link, S(6), S(6)));
        if (Dirty(link))
          Write(g!, AllSensorsText + "  ›", captionFont, x, y, allSensorsHover ? theme.Text : theme.TextSecondary);
      }
      return y + captionFontHeight;
    }

    /// <summary>
    /// Smallest vertical span a trend covers, so a one-degree wobble does not
    /// fill the whole graph and look like a spike.
    /// </summary>
    private float MinimumTrendRange() {
      if (model.HeroUnit.IndexOf('°') >= 0)
        return 8f;
      if (model.HeroUnit == "%")
        return 20f;
      return 1f;
    }

    /// <summary>
    /// A segmented meter: lit segments in the state colour, unlit ones
    /// sunken. A partly reached segment glows in proportion, so the meter
    /// still moves smoothly between segments.
    /// </summary>
    private void DrawMeter(Graphics g, RectangleF track, float fraction, Severity severity) {
      float gap = Math.Max(1f, S(2));
      float segment = (track.Width - gap * (MeterSegments - 1)) / MeterSegments;
      if (segment < S(2)) {
        segment = S(4);
      }
      Color on = theme.ForSeverity(severity);
      SolidBrush off = PaintCache.Brush(theme.SurfaceSunken);
      float lit = Math.Max(0, Math.Min(1, fraction)) * MeterSegments;
      g.SmoothingMode = SmoothingMode.None;
      for (int i = 0; i < MeterSegments; i++) {
        float sx = track.X + i * (segment + gap);
        if (sx + segment > track.Right + 0.5f)
          break;
        RectangleF cell = new RectangleF((float)Math.Round(sx), (float)Math.Round(track.Y),
          (float)Math.Max(1, Math.Round(segment)), (float)Math.Max(1, Math.Round(track.Height)));
        float amount = Math.Max(0, Math.Min(1, lit - i));
        if (amount >= 0.999f)
          g.FillRectangle(PaintCache.Brush(on), cell);
        else if (amount > 0.001f)
          g.FillRectangle(PaintCache.Brush(ColorMath.Lerp(theme.SurfaceSunken, on, amount)), cell);
        else
          g.FillRectangle(off, cell);
      }
      g.SmoothingMode = SmoothingMode.AntiAlias;
    }

    /// <summary>
    /// The instrument scale under a hero temperature: a hairline, ticks,
    /// amber and red zones toward the limit, and a needle at the reading.
    /// </summary>
    private void DrawScale(Graphics g, RectangleF area) {
      float min = model.ScaleMin!.Value, max = model.ScaleMax!.Value;
      float span = max - min;
      float X(float v) => area.X + (Math.Max(min, Math.Min(max, v)) - min) / span * area.Width;
      float baseY = (float)Math.Round(area.Y + S(7)) + 0.5f;
      float stroke = Math.Max(1f, S(1));
      g.SmoothingMode = SmoothingMode.None;
      g.DrawLine(PaintCache.Pen(theme.BorderStrong, stroke), area.X, baseY, area.Right, baseY);
      if (model.ScaleWarm.HasValue)
        g.FillRectangle(PaintCache.Brush(theme.Warm), RectangleF.FromLTRB(X(model.ScaleWarm.Value),
          baseY - S(1), X(model.ScaleHot ?? max), baseY + S(1.5f)));
      if (model.ScaleHot.HasValue)
        g.FillRectangle(PaintCache.Brush(theme.Hot), RectangleF.FromLTRB(X(model.ScaleHot.Value),
          baseY - S(1), X(max), baseY + S(1.5f)));
      Pen tick = PaintCache.Pen(theme.BorderStrong, stroke);
      float step = model.ScaleStep > 0 ? model.ScaleStep : 10;
      for (float v = (float)Math.Ceiling(min / step) * step; v <= max + 0.01f; v += step) {
        float tx = (float)Math.Round(X(v)) + 0.5f;
        bool major = Math.Abs(v % (step * 5)) < 0.01f;
        g.DrawLine(tick, tx, baseY + S(2), tx, baseY + S(major ? 6 : 4));
      }
      g.SmoothingMode = SmoothingMode.AntiAlias;
      float nx = X(needle.Value);
      Color color = HeroColor(model.HeroSeverity);
      PointF[] triangle = {
        new PointF(nx - S(4), area.Y), new PointF(nx + S(4), area.Y), new PointF(nx, baseY - S(1))
      };
      g.FillPolygon(PaintCache.Brush(color), triangle);
    }

    private void DrawTrend(Graphics g, RectangleF area, float[] values,
      Color color, float minimumRange, float reveal) {
      float min = float.MaxValue, max = float.MinValue;
      int finite = 0;
      foreach (float value in values) {
        if (float.IsNaN(value) || float.IsInfinity(value))
          continue;
        min = Math.Min(min, value);
        max = Math.Max(max, value);
        finite++;
      }
      if (finite < 2 || area.Width < 4 || area.Height < 4 || reveal <= 0)
        return;
      float low = min, high = max;
      if (max - min < minimumRange) {
        float middle = (max + min) / 2;
        min = middle - minimumRange / 2;
        max = middle + minimumRange / 2;
      } else {
        float margin = (max - min) * 0.12f;
        min -= margin;
        max += margin;
      }

      if (trendPoints.Length != finite)
        trendPoints = new PointF[finite];
      float step = area.Width / (values.Length - 1);
      int n = 0;
      for (int i = 0; i < values.Length; i++) {
        float value = values[i];
        if (float.IsNaN(value) || float.IsInfinity(value))
          continue;
        trendPoints[n++] = new PointF(area.Left + i * step,
          area.Bottom - (value - min) / (max - min) * area.Height);
      }

      GraphicsState state = g.Save();
      g.SetClip(new RectangleF(area.Left - S(8), area.Top - S(10),
        area.Width * reveal + S(16), area.Height + S(20)), CombineMode.Intersect);

      // The observed band, low to high, as a faint field behind the line.
      float bandTop = area.Bottom - (high - min) / (max - min) * area.Height;
      float bandBottom = area.Bottom - (low - min) / (max - min) * area.Height;
      g.FillRectangle(PaintCache.Brush(ColorMath.WithAlpha(color, theme.IsDark ? 0.07f : 0.06f)),
        RectangleF.FromLTRB(area.Left, bandTop, area.Right, Math.Max(bandTop + 1, bandBottom)));

      using (Pen pen = new Pen(color, Math.Max(1f, S(1.25f)))) {
        pen.LineJoin = LineJoin.Round;
        g.DrawLines(pen, trendPoints);
      }

      PointF end = trendPoints[n - 1];
      float dot = S(3f);
      if (ping.IsAnimating) {
        float p = ping.Value;
        float ring = dot + S(9) * p;
        g.FillEllipse(PaintCache.Brush(Color.FromArgb((int)Math.Round(90 * (1 - p)), color)),
          end.X - ring, end.Y - ring, ring * 2, ring * 2);
      }
      g.FillEllipse(PaintCache.Brush(color), end.X - dot, end.Y - dot, dot * 2, dot * 2);

      g.Restore(state);
    }

    // ---- interaction ------------------------------------------------------------

    protected override void OnMouseEnter(EventArgs e) {
      base.OnMouseEnter(e);
      hover.Set(1);
    }

    protected override void OnMouseLeave(EventArgs e) {
      base.OnMouseLeave(e);
      hover.Set(0);
      press.Set(0);
      detailsHover.Set(0);
      pointerDown = false;
      SetTrendHover(false);
      SetAllSensorsHover(false);
    }

    protected override void OnMouseMove(MouseEventArgs e) {
      base.OnMouseMove(e);
      SetTrendHover(TrendClickable && trendHitRegion.Contains(e.Location));
      detailsHover.Set(detailsHitRegion.Contains(e.Location) ? 1 : 0);
      SetAllSensorsHover(!allSensorsHitRegion.IsEmpty && allSensorsHitRegion.Contains(e.Location));
    }

    private void SetTrendHover(bool value) {
      if (value == trendHover)
        return;
      trendHover = value;
      if (!trendHitRegion.IsEmpty)
        Invalidate(RegionFor(trendHitRegion));
    }

    private void SetAllSensorsHover(bool value) {
      if (value == allSensorsHover)
        return;
      allSensorsHover = value;
      if (!allSensorsHitRegion.IsEmpty)
        Invalidate(RegionFor(allSensorsHitRegion));
    }

    protected override void OnMouseDown(MouseEventArgs e) {
      base.OnMouseDown(e);
      if (e.Button != MouseButtons.Left)
        return;
      pointerDown = true;
      pointerDownAt = e.Location;
      if (!detailsHitRegion.Contains(e.Location))
        press.Set(1);
    }

    protected override void OnMouseUp(MouseEventArgs e) {
      base.OnMouseUp(e);
      if (e.Button != MouseButtons.Left)
        return;
      press.Set(0);
      bool click = pointerDown && ClientRectangle.Contains(e.Location);
      pointerDown = false;
      if (!click)
        return;
      if (detailsHitRegion.Contains(e.Location) && detailsHitRegion.Contains(pointerDownAt))
        Expanded = !Expanded;
      else if (TrendClickable && trendHitRegion.Contains(e.Location) &&
        trendHitRegion.Contains(pointerDownAt))
        TrendClicked?.Invoke(this, EventArgs.Empty);
      else
        MoreInfoClicked?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnKeyDown(KeyEventArgs e) {
      base.OnKeyDown(e);
      if (e.KeyCode == Keys.Enter) {
        e.Handled = true;
        MoreInfoClicked?.Invoke(this, EventArgs.Empty);
      } else if (e.KeyCode == Keys.Space) {
        e.Handled = true;
        Expanded = !Expanded;
      }
    }

    protected override void OnGotFocus(EventArgs e) {
      base.OnGotFocus(e);
      Invalidate();
    }

    protected override void OnLostFocus(EventArgs e) {
      base.OnLostFocus(e);
      Invalidate();
    }
  }
}
