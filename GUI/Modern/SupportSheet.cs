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
using System.Text;
using System.Windows.Forms;
using OpenHardwareMonitor.Hardware.Reports;

namespace OpenHardwareMonitor.GUI.Modern {

  /// <summary>
  /// "What is supported on this PC": every part, what it reads, whether that
  /// is verified on real hardware or only recognised, and what needs PawnIO
  /// or administrator rights; with the way to help verify it.
  /// </summary>
  internal sealed class SupportDialog : BlockDialog {

    public const string Title = "What is supported on this PC";

    public SupportDialog(Theme theme, IReadOnlyList<PartSupport> parts)
      : base(theme, Title, Subtitle(parts), 680) {
      TextBlock intro = new TextBlock(theme, TextBlock.Role.Body,
        "Verified: someone ran it on that hardware and checked the readings. Recognised: the code knows it and tests " +
        "cover it, but no report from a real PC yet; it will probably read right. A hardware report moves it to verified.");
      Add(intro, w => intro.MeasureHeight(w));
      SupportTable table = new SupportTable(theme, parts);
      Add(table, w => table.MeasureHeight(w), 16);
      AddButton("Close", ButtonKind.Primary, Close);
      AddButton("Help verify your hardware…", ButtonKind.Secondary, () => {
        VerifyRequested = true;
        Close();
      });
      AddButton("Full list", ButtonKind.Secondary, () => ListRequested?.Invoke());
    }

    /// <summary>True after "Help verify your hardware" was chosen; the owner starts it once this closes.</summary>
    public bool VerifyRequested { get; private set; }

    public Action? ListRequested { get; set; }

    private static string Subtitle(IReadOnlyList<PartSupport> parts) {
      int verified = 0, recognised = 0;
      foreach (PartSupport p in parts) {
        if (p.Level == SupportLevel.Verified)
          verified++;
        else if (p.Level == SupportLevel.Recognised)
          recognised++;
      }
      int other = parts.Count - verified - recognised;
      StringBuilder b = new StringBuilder();
      b.Append(parts.Count).Append(parts.Count == 1 ? " part" : " parts").Append(": ")
        .Append(verified).Append(" verified, ").Append(recognised).Append(" recognised");
      if (other > 0)
        b.Append(", ").Append(other).Append(" not on the list");
      return b.ToString();
    }
  }

  /// <summary>The parts, one block each: name and level, why, what it reads and what it needs.</summary>
  internal sealed class SupportTable : Control {

    private const TextFormatFlags Flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;
    private const TextFormatFlags Wrap = Flags | TextFormatFlags.WordBreak;

    private readonly Theme theme;
    private readonly IReadOnlyList<PartSupport> parts;
    private Font? nameFont, bodyFont, captionFont;
    private int fontDpi;

    public SupportTable(Theme theme, IReadOnlyList<PartSupport> parts) {
      this.theme = theme;
      this.parts = parts;
      SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint |
        ControlStyles.ResizeRedraw, true);
      AccessibleRole = AccessibleRole.List;
      AccessibleName = "Parts and their support";
      StringBuilder text = new StringBuilder();
      foreach (PartSupport p in parts)
        text.Append(p.Part).Append(": ").Append(HardwareSupport.LevelName(p.Level)).Append(". ");
      AccessibleDescription = text.ToString();
    }

    private int Px(float v) {
      return (int)Math.Round(v * DeviceDpi / 96f);
    }

    private void EnsureFonts() {
      if (nameFont != null && fontDpi == DeviceDpi)
        return;
      nameFont?.Dispose();
      bodyFont?.Dispose();
      captionFont?.Dispose();
      fontDpi = DeviceDpi;
      nameFont = Theme.CreateFont(Theme.SemiboldFamily, 10.5f, FontStyle.Regular, fontDpi);
      bodyFont = Theme.CreateFont(Theme.TextFamily, 9f, FontStyle.Regular, fontDpi);
      captionFont = Theme.CaptionFont(fontDpi, 7.5f);
    }

    /// <summary>The lines under a part's name: (text, tone), tone 0 secondary, 1 body, 2 warm.</summary>
    private static List<(string Text, int Tone)> Lines(PartSupport p) {
      List<(string, int)> lines = new List<(string, int)> { (p.Basis, 0) };
      foreach (SupportChip chip in p.Chips)
        lines.Add(("Sensor chip: " + chip.Name + "  ·  " + HardwareSupport.LevelName(chip.Level), 1));
      lines.Add((p.Reads.Count > 0 ? "Reads: " + string.Join(", ", p.Reads) : "Reads nothing yet.", 1));
      if (p.Estimated.Count > 0)
        lines.Add(("Estimated: " + string.Join(", ", p.Estimated), 1));
      if (p.Missing.Count > 0)
        lines.Add(("Not read: " + string.Join(", ", p.Missing), p.NeedsDeepAccess ? 2 : 1));
      lines.Add((p.Access, p.NeedsDeepAccess ? 2 : 0));
      return lines;
    }

    private int ChipWidth(PartSupport p) {
      return TextRenderer.MeasureText(Theme.Caption(HardwareSupport.LevelName(p.Level)), captionFont!, Size.Empty, Flags).Width + Px(16);
    }

    private int TextLeft => Px(44);

    private int PartHeight(PartSupport p, int width) {
      EnsureFonts();
      int text = Math.Max(Px(80), width - TextLeft);
      int h = Px(12) + nameFont!.Height + Px(4);
      foreach ((string line, int _) in Lines(p))
        h += TextRenderer.MeasureText(line, bodyFont!, new Size(text, int.MaxValue), Wrap).Height + Px(3);
      return h + Px(10);
    }

    public int MeasureHeight(int width) {
      int h = 0;
      foreach (PartSupport p in parts)
        h += PartHeight(p, width);
      return Math.Max(Px(40), h + Px(2));
    }

    private Color LevelColor(SupportLevel level) {
      switch (level) {
        case SupportLevel.Verified: return theme.Signal;
        case SupportLevel.Recognised: return theme.Accent;
        default: return theme.TextTertiary;
      }
    }

    protected override void OnPaint(PaintEventArgs e) {
      EnsureFonts();
      Graphics g = e.Graphics;
      g.Clear(theme.Background);
      if (parts.Count == 0) {
        TextRenderer.DrawText(g, "No parts were found.", bodyFont!, new Point(0, Px(8)), theme.TextTertiary, Flags);
        return;
      }
      int y = 0, width = Width;
      int text = Math.Max(Px(80), width - TextLeft);
      for (int i = 0; i < parts.Count; i++) {
        PartSupport p = parts[i];
        int height = PartHeight(p, width);
        if (i > 0)
          g.DrawLine(PaintCache.Pen(theme.Border, Math.Max(1f, Px(1))), 0, y, width, y);
        int top = y + Px(12);
        TextRenderer.DrawText(g, p.Kind, captionFont!, new Point(0, top + (nameFont!.Height - captionFont!.Height) / 2),
          theme.TextTertiary, Flags);

        // The level as a small pill at the right.
        int chipWidth = ChipWidth(p);
        Rectangle chip = new Rectangle(width - chipWidth - Px(1), top + (nameFont.Height - Px(20)) / 2, chipWidth, Px(20));
        Color tint = LevelColor(p.Level);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (GraphicsPath path = Theme.RoundedRect(chip, Px(10))) {
          g.FillPath(PaintCache.Brush(Theme.Blend(theme.Background, tint, theme.IsDark ? 0.22f : 0.14f)), path);
          g.DrawPath(PaintCache.Pen(Theme.Blend(theme.Background, tint, 0.55f), Math.Max(1f, Px(1))), path);
        }
        g.SmoothingMode = SmoothingMode.None;
        TextRenderer.DrawText(g, Theme.Caption(HardwareSupport.LevelName(p.Level)), captionFont, chip,
          p.Level == SupportLevel.Unlisted ? theme.TextSecondary : Theme.Blend(theme.Text, tint, 0.55f),
          Flags | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);

        TextRenderer.DrawText(g, p.Part, nameFont, new Rectangle(TextLeft, top, Math.Max(0, chip.Left - TextLeft - Px(10)),
          nameFont.Height), theme.Text, Flags | TextFormatFlags.EndEllipsis);
        int ly = top + nameFont.Height + Px(4);
        foreach ((string line, int tone) in Lines(p)) {
          int lh = TextRenderer.MeasureText(line, bodyFont!, new Size(text, int.MaxValue), Wrap).Height;
          Color color = tone == 2 ? theme.Warm : tone == 1 ? theme.Text : theme.TextSecondary;
          TextRenderer.DrawText(g, line, bodyFont, new Rectangle(TextLeft, ly, text, lh), color, Wrap);
          ly += lh + Px(3);
        }
        y += height;
      }
    }

    protected override void Dispose(bool disposing) {
      if (disposing) {
        nameFont?.Dispose();
        bodyFont?.Dispose();
        captionFont?.Dispose();
      }
      base.Dispose(disposing);
    }
  }
}
