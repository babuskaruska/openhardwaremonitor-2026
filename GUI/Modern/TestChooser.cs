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
using System.Windows.Forms;
using OpenHardwareMonitor.Hardware.Stress;

namespace OpenHardwareMonitor.GUI.Modern {

  /// <summary>What the Test page knows about this PC, given by the owner.</summary>
  public sealed class TestEnvironment {
    /// <summary>The processor's name, for the live view's caption.</summary>
    public string CpuName { get; set; } = "";
    /// <summary>"AVX2 + FMA3", "AVX-512"; empty when unknown.</summary>
    public string CpuInstructionSet { get; set; } = "";
    /// <summary>"P", "E" or "" per core, in the order the engine numbers cores.</summary>
    public IReadOnlyList<string> CoreKinds { get; set; } = Array.Empty<string>();
    public IReadOnlyList<(string Name, long VideoMemoryBytes)> GpuAdapters { get; set; } =
      Array.Empty<(string, long)>();
    public IReadOnlyList<(string Volume, string Label, long FreeBytes)> Volumes { get; set; } =
      Array.Empty<(string, string, long)>();
    /// <summary>Where the engine stops the processor when no limit is chosen (°C).</summary>
    public double CpuLimitDefault { get; set; } = 95;
    /// <summary>Where the engine stops the graphics card's core when no limit is chosen (°C).</summary>
    public double GpuLimitDefault { get; set; } = 90;
    /// <summary>Where the engine stops the graphics card's hot spot (°C).</summary>
    public double GpuHotSpotLimitDefault { get; set; } = 105;
    public bool Fahrenheit { get; set; }
  }

  /// <summary>
  /// The five tests as large selectable cards: a caption code, the name, what
  /// it is for, and a detail about this PC (instruction set, cores, adapter).
  /// One tab stop; the arrow keys move the choice, as in a radio group.
  /// </summary>
  internal sealed class TestKindPicker : ModernControl {

    private const TextFormatFlags Wrap = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix |
      TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis;

    private readonly string[] details = new string[TestText.Kinds.Length];
    private readonly bool[] available = { true, true, true, true, true };
    private int selected;
    private int hover = -1;
    private int columns = 5, cardHeight;
    private Rectangle[] cards = Array.Empty<Rectangle>();
    private int layoutWidth = -1;
    private Font? badgeFont, titleFont, blurbFont, detailFont;
    private int fontDpi;

    public TestKindPicker() {
      AccessibleRole = AccessibleRole.List;
      AccessibleName = Tr("Choose a test");
      for (int i = 0; i < details.Length; i++)
        details[i] = "";
    }

    public event EventHandler? SelectedChanged;

    public StressKind Kind {
      get { return TestText.Kinds[selected]; }
      set {
        int index = Array.IndexOf(TestText.Kinds, value);
        if (index >= 0)
          Select(index, false);
      }
    }

    /// <summary>A line about this PC under each card.</summary>
    public void SetDetail(StressKind kind, string text, bool isAvailable = true) {
      int index = Array.IndexOf(TestText.Kinds, kind);
      if (index < 0 || (details[index] == text && available[index] == isAvailable))
        return;
      details[index] = text;
      available[index] = isAvailable;
      Invalidate();
    }

    private void Select(int index, bool byUser) {
      if (index < 0 || index >= TestText.Kinds.Length || index == selected)
        return;
      selected = index;
      AccessibleDescription = TestText.KindTitle(Kind);
      Invalidate();
      if (byUser)
        SelectedChanged?.Invoke(this, EventArgs.Empty);
    }

    private void EnsureOwnFonts() {
      if (fontDpi == DeviceDpi && titleFont != null)
        return;
      foreach (Font? f in new[] { badgeFont, titleFont, blurbFont, detailFont })
        f?.Dispose();
      fontDpi = DeviceDpi;
      badgeFont = Theme.CaptionFont(DeviceDpi, 7.5f);
      titleFont = Theme.CreateFont(Theme.SemiboldFamily, 10.5f, FontStyle.Regular, DeviceDpi);
      blurbFont = Theme.CreateFont(Theme.TextFamily, 8.5f, FontStyle.Regular, DeviceDpi);
      detailFont = Theme.CaptionFont(DeviceDpi, 7.5f);
      layoutWidth = -1;
    }

    protected override void OnDpiChangedAfterParent(EventArgs e) {
      fontDpi = 0;
      base.OnDpiChangedAfterParent(e);
    }

    /// <summary>The height the cards need at <paramref name="width"/>; also lays them out.</summary>
    public int MeasureHeight(int width) {
      EnsureOwnFonts();
      if (width == layoutWidth)
        return cards.Length > 0 ? cards[cards.Length - 1].Bottom + (int)S(2) : 0;
      layoutWidth = width;
      int gap = (int)Math.Round(S(10));
      int n = TestText.Kinds.Length;
      columns = width >= S(5 * 176 + 4 * 10) ? 5 : width >= S(3 * 190 + 2 * 10) ? 3 : 2;
      int cardWidth = (width - gap * (columns - 1)) / columns;
      int pad = (int)Math.Round(S(14));
      int textWidth = cardWidth - 2 * pad;
      int blurb = 0;
      foreach (StressKind kind in TestText.Kinds)
        blurb = Math.Max(blurb, TextRenderer.MeasureText(TestText.KindBlurb(kind), blurbFont!,
          new Size(Math.Max(1, textWidth), int.MaxValue), Wrap).Height);
      blurb = Math.Min(blurb, blurbFont!.Height * 4);
      cardHeight = pad + (int)Math.Round(S(18)) + (int)Math.Round(S(12)) + titleFont!.Height + (int)Math.Round(S(4)) +
        blurb + (int)Math.Round(S(12)) + detailFont!.Height + pad;
      cards = new Rectangle[n];
      for (int i = 0; i < n; i++) {
        int row = i / columns, col = i % columns;
        cards[i] = new Rectangle((int)S(2) + col * (cardWidth + gap), (int)S(2) + row * (cardHeight + gap),
          cardWidth, cardHeight);
      }
      return cards[n - 1].Bottom + (int)S(2);
    }

    protected override void OnSizeChanged(EventArgs e) {
      base.OnSizeChanged(e);
      MeasureHeight(Width - (int)S(4));
    }

    protected override void OnPaint(PaintEventArgs e) {
      Graphics g = e.Graphics;
      PaintBackground(g);
      EnsureOwnFonts();
      if (layoutWidth != Width - (int)S(4))
        MeasureHeight(Width - (int)S(4));
      int pad = (int)Math.Round(S(14));
      for (int i = 0; i < cards.Length; i++) {
        StressKind kind = TestText.Kinds[i];
        Rectangle card = cards[i];
        bool isSelected = i == selected;
        bool hot = i == hover && Enabled && available[i];
        RectangleF shape = new RectangleF(card.X + 0.5f, card.Y + 0.5f, card.Width - 1, card.Height - 1);
        Color fill = isSelected ? (Theme.IsDark ? Theme.Blend(Theme.Surface, Theme.Text, 0.05f) : Theme.Surface)
          : hot ? Theme.SurfaceHover : Behind;
        using (GraphicsPath path = Theme.RoundedRect(shape, S(Theme.RadiusModule))) {
          g.FillPath(PaintCache.Brush(fill), path);
          g.DrawPath(PaintCache.Pen(isSelected ? Theme.Accent : hot ? Theme.BorderStrong : Theme.Border,
            isSelected ? Math.Max(1.5f, S(1.5f)) : Math.Max(1f, S(1))), path);
        }
        Color text = available[i] && Enabled ? Theme.Text : Theme.TextTertiary;
        int x = card.Left + pad, y = card.Top + pad;
        TestPaint.Badge(g, Theme, TestText.KindBadge(kind), badgeFont!, x, y, S(1),
          isSelected ? Theme.Accent : null);
        // The choice: an ink square with a tick, like a lit selector key.
        int mark = (int)Math.Round(S(14));
        Rectangle box = new Rectangle(card.Right - pad - mark, y + (int)S(2), mark, mark);
        using (GraphicsPath path = Theme.RoundedRect(new RectangleF(box.X + 0.5f, box.Y + 0.5f, box.Width - 1,
          box.Height - 1), S(Theme.RadiusSmall))) {
          if (isSelected) {
            g.FillPath(PaintCache.Brush(Theme.Accent), path);
            using (Pen tick = new Pen(Theme.OnAccent, Math.Max(1.5f, S(1.6f))) {
              StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round
            })
              g.DrawLines(tick, new[] {
                new PointF(box.Left + mark * 0.25f, box.Top + mark * 0.52f),
                new PointF(box.Left + mark * 0.43f, box.Top + mark * 0.70f),
                new PointF(box.Left + mark * 0.76f, box.Top + mark * 0.32f)
              });
          } else {
            g.DrawPath(PaintCache.Pen(Theme.BorderStrong, Math.Max(1f, S(1))), path);
          }
        }
        y += (int)Math.Round(S(18)) + (int)Math.Round(S(12));
        int width = card.Width - 2 * pad;
        TextRenderer.DrawText(g, TestText.KindTitle(kind), titleFont!, new Rectangle(x, y, width, titleFont!.Height),
          text, TextFlags | TextFormatFlags.EndEllipsis);
        y += titleFont.Height + (int)Math.Round(S(4));
        int detailTop = card.Bottom - pad - detailFont!.Height;
        TextRenderer.DrawText(g, TestText.KindBlurb(kind), blurbFont!,
          new Rectangle(x, y, width, Math.Max(1, detailTop - (int)Math.Round(S(10)) - y)),
          available[i] ? Theme.TextSecondary : Theme.TextTertiary, Wrap);
        if (details[i].Length > 0)
          TextRenderer.DrawText(g, Theme.Caption(details[i]), detailFont,
            new Rectangle(x, detailTop, width, detailFont.Height),
            available[i] ? (isSelected ? Theme.TextSecondary : Theme.TextTertiary) : TestPaint.ToneText(Theme, TestTone.Warm),
            TextFlags | TextFormatFlags.EndEllipsis);
        if (isSelected && Focused && ShowFocusCues)
          DrawFocusRing(g, shape, S(Theme.RadiusModule));
      }
    }

    private int HitTest(Point p) {
      for (int i = 0; i < cards.Length; i++)
        if (cards[i].Contains(p))
          return i;
      return -1;
    }

    protected override void OnMouseMove(MouseEventArgs e) {
      base.OnMouseMove(e);
      int index = HitTest(e.Location);
      if (index != hover) {
        hover = index;
        Cursor = index >= 0 && available[index] ? Cursors.Hand : Cursors.Default;
        Invalidate();
      }
    }

    protected override void OnMouseLeave(EventArgs e) {
      base.OnMouseLeave(e);
      hover = -1;
      Invalidate();
    }

    protected override void OnMouseUp(MouseEventArgs e) {
      base.OnMouseUp(e);
      int index = HitTest(e.Location);
      if (e.Button == MouseButtons.Left && Enabled && index >= 0 && available[index])
        Select(index, true);
    }

    protected override bool IsInputKey(Keys keyData) {
      switch (keyData) {
        case Keys.Left:
        case Keys.Right:
        case Keys.Up:
        case Keys.Down:
          return true;
      }
      return base.IsInputKey(keyData);
    }

    protected override void OnKeyDown(KeyEventArgs e) {
      base.OnKeyDown(e);
      if (!Enabled)
        return;
      int step;
      switch (e.KeyCode) {
        case Keys.Left: step = -1; break;
        case Keys.Right: step = 1; break;
        case Keys.Up: step = -columns; break;
        case Keys.Down: step = columns; break;
        case Keys.Home: step = -selected; break;
        case Keys.End: step = cards.Length - 1 - selected; break;
        default: return;
      }
      e.Handled = true;
      int next = selected + step;
      // Skip a test this PC cannot run.
      while (next >= 0 && next < cards.Length && !available[next])
        next += Math.Sign(step);
      if (next >= 0 && next < cards.Length)
        Select(next, true);
    }

    protected override void Dispose(bool disposing) {
      if (disposing)
        foreach (Font? f in new[] { badgeFont, titleFont, blurbFont, detailFont })
          f?.Dispose();
      base.Dispose(disposing);
    }
  }

  /// <summary>
  /// The length of a run as chips on a sunken channel: 5 and 10 minutes,
  /// 30 and 60 minutes with a CERTIFICATE caption under them, and Custom.
  /// </summary>
  internal sealed class TestDurationChips : ModernControl {

    private static string[]? labelTexts;
    private static string[] Labels => labelTexts ??= new[] { "5 min", "10 min", "30 min", "60 min", Tr("Custom") };
    private int selected = 1;
    private int hover = -1;
    private RectangleF[] segments = Array.Empty<RectangleF>();
    private Font? captionFont;
    private int captionDpi;

    public TestDurationChips() {
      AccessibleRole = AccessibleRole.PageTabList;
      AccessibleName = Tr("Length");
    }

    public event EventHandler? SelectedChanged;

    /// <summary>0–3 for the fixed lengths, 4 for Custom.</summary>
    public int SelectedIndex {
      get { return selected; }
      set {
        if (value < 0 || value >= Labels.Length || value == selected)
          return;
        selected = value;
        AccessibleDescription = Labels[value];
        Invalidate();
      }
    }

    public const int Custom = 4;

    private Font Caption {
      get {
        if (captionFont == null || captionDpi != DeviceDpi) {
          captionFont?.Dispose();
          captionDpi = DeviceDpi;
          captionFont = Theme.CaptionFont(DeviceDpi, 6.5f);
        }
        return captionFont;
      }
    }

    private void LayoutSegments() {
      float pad = S(14);
      float x = S(3);
      segments = new RectangleF[Labels.Length];
      for (int i = 0; i < Labels.Length; i++) {
        float w = TextRenderer.MeasureText(Labels[i], SemiboldFont, Size.Empty, TextFlags).Width;
        if (i == 2 || i == 3)
          w = Math.Max(w, TextRenderer.MeasureText(Tr("CERTIFICATE"), Caption, Size.Empty, TextFlags).Width + S(14));
        segments[i] = new RectangleF(x, S(3), w + 2 * pad, Height - S(6));
        x += w + 2 * pad;
      }
    }

    public override Size GetPreferredSize(Size proposedSize) {
      LayoutSegments();
      return new Size((int)Math.Ceiling(segments[segments.Length - 1].Right + S(3)), (int)Math.Round(S(46)));
    }

    protected override void OnSizeChanged(EventArgs e) {
      base.OnSizeChanged(e);
      LayoutSegments();
    }

    protected override void OnPaint(PaintEventArgs e) {
      Graphics g = e.Graphics;
      PaintBackground(g);
      LayoutSegments();
      RectangleF track = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
      using (GraphicsPath path = Theme.RoundedRect(track, S(Theme.RadiusControl)))
        g.FillPath(PaintCache.Brush(Theme.SurfaceSunken), path);
      for (int i = 0; i < segments.Length; i++) {
        bool isSelected = i == selected;
        RectangleF seg = segments[i];
        if (isSelected) {
          using (GraphicsPath path = Theme.RoundedRect(seg, S(Theme.RadiusControl - 1))) {
            g.FillPath(PaintCache.Brush(Theme.IsDark ? Theme.Blend(Theme.Surface, Theme.Text, 0.07f) : Theme.Surface), path);
            g.DrawPath(PaintCache.Pen(Theme.BorderStrong, Math.Max(1f, S(1))), path);
          }
        }
        Color color = isSelected ? Theme.Text
          : i == hover ? Theme.Blend(Theme.TextSecondary, Theme.Text, 0.5f) : Theme.TextSecondary;
        if (!Enabled)
          color = Theme.Blend(color, Behind, 0.45f);
        bool certificate = i == 2 || i == 3;
        Font font = isSelected ? SemiboldFont : RegularFont;
        int textHeight = font.Height + (certificate ? Caption.Height + (int)S(1) : 0);
        int top = (int)(seg.Top + (seg.Height - textHeight) / 2);
        TextRenderer.DrawText(g, Labels[i], font, new Rectangle((int)seg.Left, top, (int)seg.Width, font.Height), color,
          TextFlags | TextFormatFlags.HorizontalCenter);
        if (certificate) {
          string cap = Tr("CERTIFICATE");
          Size size = TextRenderer.MeasureText(cap, Caption, Size.Empty, TextFlags);
          float tickWidth = S(8);
          float total = tickWidth + S(4) + size.Width;
          float cx = seg.Left + (seg.Width - total) / 2;
          float cy = top + font.Height + S(1);
          Color capColor = Enabled ? TestPaint.ToneText(Theme, TestTone.Good) : Theme.TextTertiary;
          using (Pen tick = new Pen(capColor, Math.Max(1.2f, S(1.3f))) {
            StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round
          })
            g.DrawLines(tick, new[] {
              new PointF(cx, cy + Caption.Height * 0.52f),
              new PointF(cx + tickWidth * 0.38f, cy + Caption.Height * 0.78f),
              new PointF(cx + tickWidth, cy + Caption.Height * 0.22f)
            });
          TextRenderer.DrawText(g, cap, Caption, new Point((int)(cx + tickWidth + S(4)), (int)cy), capColor, TextFlags);
        }
      }
      DrawFocusRing(g, track, S(Theme.RadiusControl));
    }

    private int HitTest(Point p) {
      for (int i = 0; i < segments.Length; i++)
        if (segments[i].Contains(p))
          return i;
      return -1;
    }

    protected override void OnMouseMove(MouseEventArgs e) {
      base.OnMouseMove(e);
      int index = HitTest(e.Location);
      if (index != hover) {
        hover = index;
        Invalidate();
      }
    }

    protected override void OnMouseLeave(EventArgs e) {
      base.OnMouseLeave(e);
      hover = -1;
      Invalidate();
    }

    private void Choose(int index) {
      if (index < 0 || index >= Labels.Length || index == selected)
        return;
      SelectedIndex = index;
      SelectedChanged?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnMouseUp(MouseEventArgs e) {
      base.OnMouseUp(e);
      if (e.Button == MouseButtons.Left && Enabled)
        Choose(HitTest(e.Location));
    }

    protected override bool IsInputKey(Keys keyData) {
      return keyData == Keys.Left || keyData == Keys.Right || base.IsInputKey(keyData);
    }

    protected override void OnKeyDown(KeyEventArgs e) {
      base.OnKeyDown(e);
      if (!Enabled)
        return;
      if (e.KeyCode == Keys.Left) {
        Choose(Math.Max(0, selected - 1));
        e.Handled = true;
      } else if (e.KeyCode == Keys.Right) {
        Choose(Math.Min(Labels.Length - 1, selected + 1));
        e.Handled = true;
      }
    }

    protected override void Dispose(bool disposing) {
      if (disposing)
        captionFont?.Dispose();
      base.Dispose(disposing);
    }
  }

  /// <summary>
  /// Choose a test: the five tests as cards, then the options for the chosen
  /// one (length, intensity, memory share, graphics card, what happens at an
  /// error, safety limits), and a big Start.
  /// </summary>
  internal sealed class TestChooserCard : EnergyModule {

    private readonly TestKindPicker picker;
    private readonly TestDurationChips duration;
    private readonly ModernTextField customField;
    private readonly SegmentedControl intensity;
    private readonly ModernSlider memory;
    private readonly ModernButton adapterButton;
    private readonly ToggleSwitch stopOnError;
    private readonly ModernTextField cpuLimitField;
    private readonly ModernTextField gpuLimitField;
    private readonly ModernButton startButton;
    private TestEnvironment environment = new TestEnvironment();
    private int adapter;
    private bool cpuLimitEdited, gpuLimitEdited, settingFields;
    private string? blockedReason;

    // Layout, from Arrange.
    private Rectangle pickerBounds, startTextBounds, ruleBounds;
    private readonly List<(string Caption, string? Note, Rectangle Label, Rectangle Note2)> rows =
      new List<(string, string?, Rectangle, Rectangle)>();
    private enum Style { Label, Note, WarmNote, Memory }
    private readonly List<(string Text, Rectangle Bounds, Style Style)> labels = new List<(string, Rectangle, Style)>();
    private int optionsTop;

    public TestChooserCard() {
      AccessibleName = Tr("Choose a test");
      picker = new TestKindPicker();
      picker.SelectedChanged += delegate { OnOptionsChanged(true); };
      customField = new ModernTextField { LogicalWidth = 76, Text = "20", Visible = false, AccessibleName = Tr("Custom length in minutes") };
      customField.TextChanged += delegate { OnOptionsChanged(false); };
      duration = new TestDurationChips();
      duration.SelectedChanged += delegate {
        bool custom = duration.SelectedIndex == TestDurationChips.Custom;
        if (!custom)
          Hide(customField);
        OnOptionsChanged(true);
        if (custom)
          customField.Focus();
      };
      intensity = new SegmentedControl { Items = new[] { Tr("Small"), Tr("Medium"), Tr("Extreme") }, SelectedIndex = 1, AccessibleName = Tr("Intensity") };
      intensity.SelectedIndexChanged += delegate { OnOptionsChanged(true); };
      memory = new ModernSlider { Minimum = 10, Maximum = 90, Value = 75, AccessibleName = Tr("Share of the free memory to test") };
      memory.ValueChanged += delegate { OnOptionsChanged(false); };
      adapterButton = new ModernButton { AccessibleName = Tr("Graphics card") };
      adapterButton.Click += delegate { ShowAdapterMenu(); };
      stopOnError = new ToggleSwitch { Checked = true, AccessibleName = Tr("Stop at the first error") };
      stopOnError.CheckedChanged += delegate { OnOptionsChanged(false); };
      cpuLimitField = new ModernTextField { LogicalWidth = 64, AccessibleName = Tr("Processor temperature limit") };
      cpuLimitField.TextChanged += delegate {
        if (!settingFields)
          cpuLimitEdited = true;
        OnOptionsChanged(false);
      };
      gpuLimitField = new ModernTextField { LogicalWidth = 64, AccessibleName = Tr("Graphics card temperature limit") };
      gpuLimitField.TextChanged += delegate {
        if (!settingFields)
          gpuLimitEdited = true;
        OnOptionsChanged(false);
      };
      startButton = new ModernButton { Kind = ButtonKind.Primary, Text = Tr("Start test") };
      startButton.Click += delegate {
        if (StartAllowed)
          StartClicked?.Invoke(this, EventArgs.Empty);
      };
      Control[] order = { picker, duration, customField, intensity, memory, adapterButton, stopOnError,
        cpuLimitField, gpuLimitField, startButton };
      for (int i = 0; i < order.Length; i++) {
        order[i].TabIndex = i;
        Controls.Add(order[i]);
      }
      SetLimitFields();
    }

    /// <summary>Start was pressed with valid options.</summary>
    public event EventHandler? StartClicked;

    /// <summary>Any option changed, to remember them.</summary>
    public event EventHandler? OptionsChanged;

    public StressKind Kind {
      get { return picker.Kind; }
    }

    /// <summary>Why Start is unavailable (a benchmark runs, not available), or null.</summary>
    public string? BlockedReason {
      get { return blockedReason; }
      set {
        if (blockedReason == value)
          return;
        blockedReason = value;
        UpdateStart();
      }
    }

    public void Bind(TestEnvironment value) {
      bool unitChanged = value.Fahrenheit != environment.Fahrenheit;
      environment = value;
      if (adapter >= value.GpuAdapters.Count)
        adapter = 0;
      string set = value.CpuInstructionSet.Length > 0 ? value.CpuInstructionSet : "";
      int p = 0, e = 0;
      foreach (string k in value.CoreKinds) {
        if (k == "P")
          p++;
        else if (k == "E")
          e++;
      }
      int cores = value.CoreKinds.Count;
      string coreCount = TrN(cores, "{0:N0}\u00A0core", "{0:N0}\u00A0cores");
      picker.SetDetail(StressKind.Cpu, set.Length > 0 ? set : cores > 0 ? coreCount : "");
      picker.SetDetail(StressKind.CpuCoreCycle, p > 0 && e > 0
        ? coreCount + "  ·  " + p.ToString(CultureInfo.CurrentCulture) + " P + " +
          e.ToString(CultureInfo.CurrentCulture) + " E"
        : cores > 0 ? coreCount : Tr("One core at a time"));
      picker.SetDetail(StressKind.Memory, Tr("Patterns verified"));
      bool gpu = value.GpuAdapters.Count > 0;
      picker.SetDetail(StressKind.Gpu, gpu ? AdapterShort(value.GpuAdapters[Math.Min(adapter, value.GpuAdapters.Count - 1)])
        : Tr("No Direct3D 11 card found"), gpu);
      picker.SetDetail(StressKind.Power, gpu ? Tr("CPU + GPU  ·  most heat") : Tr("Needs a graphics card"), gpu);
      if (!gpu && TestText.UsesGpu(picker.Kind))
        picker.Kind = StressKind.Cpu;
      if (unitChanged || !cpuLimitEdited || !gpuLimitEdited)
        SetLimitFields(unitChanged);
      UpdateAdapterText();
      OnOptionsChanged(true, false);
    }

    private static string AdapterShort((string Name, long VideoMemoryBytes) a) {
      string name = a.Name.Replace("NVIDIA ", "").Replace("GeForce ", "").Replace("AMD ", "").Replace("Radeon ", "Radeon ");
      return a.VideoMemoryBytes > 0 ? name + "  ·  " + TestText.Bytes(a.VideoMemoryBytes) : name;
    }

    private void SetLimitFields(bool convert = false) {
      settingFields = true;
      bool f = environment.Fahrenheit;
      if (!cpuLimitEdited || convert)
        cpuLimitField.Text = Math.Round(TestText.ToDisplayTemperature(
          cpuLimitEdited && TestText.TryParseLimit(cpuLimitField.Text, !f, out double c) ? c : environment.CpuLimitDefault, f))
          .ToString("0", CultureInfo.CurrentCulture);
      if (!gpuLimitEdited || convert)
        gpuLimitField.Text = Math.Round(TestText.ToDisplayTemperature(
          gpuLimitEdited && TestText.TryParseLimit(gpuLimitField.Text, !f, out double gc) ? gc : environment.GpuLimitDefault, f))
          .ToString("0", CultureInfo.CurrentCulture);
      settingFields = false;
    }

    private void UpdateAdapterText() {
      IReadOnlyList<(string Name, long VideoMemoryBytes)> list = environment.GpuAdapters;
      adapterButton.Text = list.Count == 0 ? Tr("No graphics card found")
        : AdapterShort(list[Math.Min(adapter, list.Count - 1)]) + (list.Count > 1 ? "   ▾" : "");
      adapterButton.Enabled = list.Count > 1;
    }

    private void ShowAdapterMenu() {
      IReadOnlyList<(string Name, long VideoMemoryBytes)> list = environment.GpuAdapters;
      if (list.Count < 2)
        return;
      ContextMenuStrip menu = new ContextMenuStrip();
      for (int i = 0; i < list.Count; i++) {
        int index = i;
        ToolStripMenuItem item = new ToolStripMenuItem(list[i].Name +
          (list[i].VideoMemoryBytes > 0 ? "  ·  " + TestText.Bytes(list[i].VideoMemoryBytes) : "")) {
          Checked = i == adapter
        };
        item.Click += delegate {
          adapter = index;
          UpdateAdapterText();
          picker.SetDetail(StressKind.Gpu, AdapterShort(list[index]));
          OnOptionsChanged(true);
        };
        menu.Items.Add(item);
      }
      menu.Closed += delegate { BeginInvoke((Action)menu.Dispose); };
      menu.Show(adapterButton, new Point(0, adapterButton.Height + (int)SF(2)));
    }

    /// <summary>The options as chosen; Duration is zero when the custom length cannot be read.</summary>
    public StressOptions Options {
      get {
        StressKind kind = picker.Kind;
        TimeSpan length = TimeSpan.Zero;
        if (duration.SelectedIndex < TestDurationChips.Custom)
          length = TestText.Durations[duration.SelectedIndex];
        else if (TestText.TryParseDuration(customField.Text, out TimeSpan custom))
          length = custom;
        bool f = environment.Fahrenheit;
        double? cpu = cpuLimitEdited && TestText.TryParseLimit(cpuLimitField.Text, f, out double c) ? c : (double?)null;
        double? gpu = gpuLimitEdited && TestText.TryParseLimit(gpuLimitField.Text, f, out double gc) ? gc : (double?)null;
        return new StressOptions {
          Kind = kind,
          Intensity = (StressIntensity)Math.Max(0, intensity.SelectedIndex),
          Duration = length,
          MemoryShare = Math.Round(memory.Value) / 100.0,
          GpuAdapter = adapter,
          StopOnError = stopOnError.Checked,
          CpuTemperatureLimit = TestText.UsesCpu(kind) ? cpu : null,
          GpuTemperatureLimit = TestText.UsesGpu(kind) ? gpu : null
        };
      }
    }

    /// <summary>Restores remembered options; a length not among the chips becomes Custom.</summary>
    public void SetOptions(StressOptions options) {
      picker.Kind = options.Kind;
      intensity.SelectedIndex = (int)options.Intensity;
      int chip = Array.IndexOf(TestText.Durations, options.Duration);
      if (chip < 0) {
        duration.SelectedIndex = TestDurationChips.Custom;
        customField.Text = Math.Round(options.Duration.TotalMinutes).ToString("0", CultureInfo.CurrentCulture);
      } else {
        duration.SelectedIndex = chip;
      }
      if (duration.SelectedIndex != TestDurationChips.Custom)
        Hide(customField);
      memory.Value = (float)Math.Round(Math.Max(0.1, Math.Min(0.9, options.MemoryShare)) * 100);
      adapter = Math.Max(0, options.GpuAdapter);
      stopOnError.Checked = options.StopOnError;
      bool f = environment.Fahrenheit;
      settingFields = true;
      cpuLimitEdited = options.CpuTemperatureLimit.HasValue;
      gpuLimitEdited = options.GpuTemperatureLimit.HasValue;
      if (options.CpuTemperatureLimit is double c)
        cpuLimitField.Text = Math.Round(TestText.ToDisplayTemperature(c, f)).ToString("0", CultureInfo.CurrentCulture);
      if (options.GpuTemperatureLimit is double g)
        gpuLimitField.Text = Math.Round(TestText.ToDisplayTemperature(g, f)).ToString("0", CultureInfo.CurrentCulture);
      settingFields = false;
      SetLimitFields();
      UpdateAdapterText();
      OnOptionsChanged(true, false);
    }

    private bool StartAllowed {
      get { return blockedReason == null && Problem() == null; }
    }

    /// <summary>What keeps the options from starting: an unreadable length or limit.</summary>
    private string? Problem() {
      StressKind kind = picker.Kind;
      if (duration.SelectedIndex == TestDurationChips.Custom && !TestText.TryParseDuration(customField.Text, out _))
        return Tr("Type a length between 1 minute and 24 hours, for example 45 or 1:30.");
      string low = environment.Fahrenheit ? "104" : "40";
      string high = environment.Fahrenheit ? "230 °F" : "110 °C";
      if (TestText.UsesCpu(kind) && cpuLimitEdited && !TestText.TryParseLimit(cpuLimitField.Text, environment.Fahrenheit, out _))
        return TrF("The processor limit must be between {0} and {1}.", low, high);
      if (TestText.UsesGpu(kind) && gpuLimitEdited && !TestText.TryParseLimit(gpuLimitField.Text, environment.Fahrenheit, out _))
        return TrF("The graphics card limit must be between {0} and {1}.", low, high);
      if (TestText.UsesGpu(kind) && environment.GpuAdapters.Count == 0)
        return Tr("No graphics card that supports Direct3D 11 compute was found.");
      return null;
    }

    private void UpdateStart() {
      startButton.Enabled = StartAllowed;
      Invalidate(startTextBounds);
    }

    private void OnOptionsChanged(bool relayout, bool raise = true) {
      UpdateStart();
      if (relayout)
        Changed(Signature());
      else
        Invalidate();
      if (raise)
        OptionsChanged?.Invoke(this, EventArgs.Empty);
    }

    private string Signature() {
      return picker.Kind + "|" + duration.SelectedIndex + "|" + intensity.SelectedIndex + "|" + adapter + "|" +
        environment.GpuAdapters.Count + "|" + environment.Fahrenheit;
    }

    protected override void OnThemeChanged() {
      layoutWidth = -1;
    }

    // ---- layout ---------------------------------------------------------------------

    protected override int Arrange(int width) {
      int pad = S(Theme.ModulePadding);
      int inner = width - 2 * pad;
      int y = pad + HeadHeight + S(14);
      int pickerHeight = picker.MeasureHeight(inner);
      pickerBounds = new Rectangle(pad - S(2), y - S(2), inner + S(4), pickerHeight);
      Place(picker, pickerBounds);
      y += pickerHeight + S(16);
      ruleBounds = new Rectangle(pad, y, inner, 1);
      y += S(16);
      optionsTop = y;

      StressKind kind = picker.Kind;
      rows.Clear();
      labels.Clear();
      bool twoColumns = inner >= S(980);
      int labelWidth = S(twoColumns ? 132 : 140);
      int columnGap = S(32);
      int columnWidth = twoColumns ? (inner - columnGap) / 2 : inner;
      int[] tops = { y, y };
      Size fieldSize = cpuLimitField.GetPreferredSize(Size.Empty);

      // Each row: a caption on the left, the control on the right, a note under it.
      int Row(int column, string caption, int controlHeight, Func<Rectangle, int> place) {
        int x = pad + column * (columnWidth + columnGap);
        int top = tops[column];
        bool stacked = columnWidth < S(560);
        Rectangle label = new Rectangle(x, top + (stacked ? 0 : S(8)), labelWidth, CaptionFont.Height);
        Rectangle area = stacked
          ? new Rectangle(x, top + CaptionFont.Height + S(8), columnWidth, controlHeight)
          : new Rectangle(x + labelWidth + S(12), top, columnWidth - labelWidth - S(12), controlHeight);
        int used = place(area);
        rows.Add((caption, null, label, Rectangle.Empty));
        int bottom = Math.Max(area.Top + used, label.Bottom);
        tops[column] = bottom + S(18);
        return bottom;
      }

      int right = twoColumns ? 1 : 0;

      Size chips = duration.GetPreferredSize(Size.Empty);
      Row(0, Tr("Length"), chips.Height, area => {
        Rectangle b = new Rectangle(area.Left, area.Top, Math.Min(chips.Width, area.Width), chips.Height);
        Place(duration, b);
        int used = chips.Height;
        if (duration.SelectedIndex == TestDurationChips.Custom) {
          bool beside = area.Width - b.Width >= fieldSize.Width + S(60);
          Rectangle f = beside
            ? new Rectangle(b.Right + S(12), b.Top + (b.Height - fieldSize.Height) / 2, fieldSize.Width, fieldSize.Height)
            : new Rectangle(area.Left, b.Bottom + S(8), fieldSize.Width, fieldSize.Height);
          Place(customField, f);
          labels.Add((Tr("minutes"), new Rectangle(f.Right + S(8), f.Top + (f.Height - BodyFont.Height) / 2, S(80), BodyFont.Height), Style.Label));
          if (!beside)
            used += S(8) + fieldSize.Height;
        }
        used += S(8);
        string note = TestText.EarnsCertificate(Options.Duration)
          ? Tr("Passing earns a certificate with your system, the run and its peaks.")
          : Tr("30 and 60 minutes earn a certificate when they pass.");
        int h = WrapHeight(note, SmallFont, area.Width);
        labels.Add((note, new Rectangle(area.Left, area.Top + used, area.Width, h), Style.Note));
        return used + h;
      });

      if (TestText.UsesIntensity(kind)) {
        Size seg = intensity.GetPreferredSize(Size.Empty);
        Row(0, Tr("Intensity"), seg.Height, area => {
          Place(intensity, new Rectangle(area.Left, area.Top, Math.Min(seg.Width, area.Width), seg.Height));
          string note = TestText.IntensityBlurb((StressIntensity)Math.Max(0, intensity.SelectedIndex));
          int h = WrapHeight(note, SmallFont, area.Width);
          labels.Add((note, new Rectangle(area.Left, area.Top + seg.Height + S(8), area.Width, h),
            intensity.SelectedIndex == 2 ? Style.WarmNote : Style.Note));
          return seg.Height + S(8) + h;
        });
      } else {
        Hide(intensity);
      }

      if (kind == StressKind.Memory) {
        Size slider = memory.GetPreferredSize(Size.Empty);
        Row(0, Tr("Memory to test"), slider.Height, area => {
          int w = Math.Min(S(320), area.Width - S(70));
          Place(memory, new Rectangle(area.Left - S(10), area.Top, w + S(20), slider.Height));
          labels.Add(("@memory", new Rectangle(area.Left + w + S(20), area.Top + (slider.Height - ValueFont.Height) / 2, S(60),
            ValueFont.Height), Style.Memory));
          string note = Tr("Of the memory that is free when the test starts. Close other programs to test more of it.");
          int h = WrapHeight(note, SmallFont, area.Width);
          labels.Add((note, new Rectangle(area.Left, area.Top + slider.Height + S(6), area.Width, h), Style.Note));
          return slider.Height + S(6) + h;
        });
      } else {
        Hide(memory);
      }

      if (TestText.UsesGpu(kind)) {
        Size button = adapterButton.GetPreferredSize(Size.Empty);
        Row(0, Tr("Graphics card"), button.Height, area => {
          Place(adapterButton, new Rectangle(area.Left, area.Top, Math.Min(button.Width, area.Width), button.Height));
          return button.Height;
        });
      } else {
        Hide(adapterButton);
      }

      Size toggle = stopOnError.GetPreferredSize(Size.Empty);
      Row(right, Tr("When an error is found"), Math.Max(toggle.Height, BodyFont.Height), area => {
        Place(stopOnError, new Rectangle(area.Left, area.Top + S(5), toggle.Width, toggle.Height));
        labels.Add((Tr("Stop at the first error"), new Rectangle(area.Left + toggle.Width + S(10),
          area.Top + S(5) + (toggle.Height - BodyFont.Height) / 2, area.Width - toggle.Width - S(10), BodyFont.Height), Style.Label));
        string note = stopOnError.Checked
          ? Tr("Ends the test as soon as a result is wrong, and shows where.")
          : Tr("Keeps going to the end and counts every wrong result.");
        int h = WrapHeight(note, SmallFont, area.Width);
        labels.Add((note, new Rectangle(area.Left, area.Top + S(5) + toggle.Height + S(6), area.Width, h), Style.Note));
        return S(5) + toggle.Height + S(6) + h;
      });

      Row(right, Tr("Safety limits"), fieldSize.Height, area => {
        int ly = area.Top;
        string unit = environment.Fahrenheit ? "°F" : "°C";
        void Field(ModernTextField field, string text, string? after) {
          int textWidth = Measure(text, BodyFont).Width;
          labels.Add((text, new Rectangle(area.Left, ly + (fieldSize.Height - BodyFont.Height) / 2, textWidth, BodyFont.Height), Style.Label));
          Rectangle f = new Rectangle(area.Left + Math.Max(textWidth, S(150)) + S(10), ly, fieldSize.Width, fieldSize.Height);
          Place(field, f);
          labels.Add((unit + (after ?? ""), new Rectangle(f.Right + S(8), ly + (fieldSize.Height - BodyFont.Height) / 2,
            Math.Max(S(40), area.Right - f.Right - S(8)), BodyFont.Height), Style.Label));
          ly += fieldSize.Height + S(8);
        }
        if (TestText.UsesCpu(kind))
          Field(cpuLimitField, Tr("Processor stops at"), null);
        else
          Hide(cpuLimitField);
        if (TestText.UsesGpu(kind))
          Field(gpuLimitField, Tr("Graphics card stops at"), "  ·  " +
            TrF("hot spot {0}", TestText.Temperature(environment.GpuHotSpotLimitDefault, environment.Fahrenheit)));
        else
          Hide(gpuLimitField);
        string note = Tr("A stopped fan or a power problem also ends the test. The processor's default is just above " +
          "its own thermal limit (TjMax), which it is built to run at; the graphics card's is a few degrees under its limit.");
        int h = WrapHeight(note, SmallFont, area.Width);
        labels.Add((note, new Rectangle(area.Left, ly, area.Width, h), Style.Note));
        return ly - area.Top + h;
      });

      y = Math.Max(tops[0], tops[1]) - S(18) + S(20);
      // Start: a large ink button, what will run beside it.
      Size start = startButton.GetPreferredSize(Size.Empty);
      Rectangle startBounds = new Rectangle(pad, y + S(16), Math.Max(start.Width + S(24), S(150)), S(40));
      Place(startButton, startBounds);
      startTextBounds = new Rectangle(startBounds.Right + S(16), startBounds.Top - S(2), Math.Max(S(40),
        width - pad - startBounds.Right - S(16)), startBounds.Height + S(4));
      rows.Add(("@rule", null, new Rectangle(pad, y, inner, 1), Rectangle.Empty));
      return startBounds.Bottom + pad;
    }

    // Visible is set every time: while the page is hidden it reads false whatever the control's own state.
    private static void Place(Control control, Rectangle bounds) {
      if (control.Bounds != bounds)
        control.Bounds = bounds;
      control.Visible = true;
    }

    private static void Hide(Control control) {
      control.Visible = false;
    }

    // ---- paint ----------------------------------------------------------------------

    protected override void PaintContent(Graphics g, Rectangle clip) {
      int pad = S(Theme.ModulePadding);
      DrawHead(g, Tr("Choose a test"), Tr("Verified results, safety limits on, the rest of the app stays usable"),
        pad, pad, Width - 2 * pad);
      Rule(g, ruleBounds.Top, ruleBounds.Left, ruleBounds.Right);
      foreach ((string caption, string? _, Rectangle label, Rectangle _) in rows) {
        if (caption == "@rule") {
          Rule(g, label.Top, label.Left, label.Right);
          continue;
        }
        Write(g, Theme.Caption(caption), CaptionFont, label, Theme.TextTertiary);
      }
      foreach ((string text, Rectangle bounds, Style style) in labels) {
        switch (style) {
          case Style.Memory:
            Write(g, TestText.Percent(memory.Value / 100.0), ValueFont, bounds, Theme.Text);
            break;
          case Style.Label:
            Write(g, text, BodyFont, bounds, Theme.TextSecondary);
            break;
          default:
            Wrap(g, text, SmallFont, bounds, style == Style.WarmNote ? TestPaint.ToneText(Theme, TestTone.Warm) : Theme.TextTertiary);
            break;
        }
      }

      // Beside Start: what will run, or what keeps it from starting.
      Rectangle t = startTextBounds;
      string? problem = blockedReason ?? Problem();
      StressOptions options = Options;
      string top = problem == null || options.Duration > TimeSpan.Zero ? TestText.Summary(options) : Tr("Length not set");
      Write(g, top, BodyFont, new Rectangle(t.Left, t.Top + S(2), t.Width, BodyFont.Height), Theme.Text);
      string below = problem ?? (TestText.NeedsConfirmation(options)
        ? Tr("Runs hot and loud for a while. You will be asked to confirm.")
        : Tr("Stop it any time with Stop or Esc."));
      int y = t.Top + S(2) + BodyFont.Height + S(3);
      if (problem != null)
        Lamp(g, t.Left, y, SmallFont, Theme.Warm);
      Write(g, below, SmallFont, new Rectangle(t.Left + (problem != null ? S(12) : 0), y, t.Width, SmallFont.Height),
        problem != null ? TestPaint.ToneText(Theme, TestTone.Warm) : Theme.TextTertiary);
    }

    protected override void OnPaintBackground(PaintEventArgs e) {
      // OnPaint clears.
    }
  }
}
