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
using OpenHardwareMonitor.Hardware.Remote;

namespace OpenHardwareMonitor.GUI.Modern {

  /// <summary>
  /// The PCs page: other PCs running OHM Bench on the home network, one
  /// module each, with its state, processor and graphics temperature and
  /// load, power, energy today, cooling verdict and the latest alert.
  /// Clicking a module opens that PC's web dashboard. Not a navigation tab:
  /// it opens from "⋯" and goes back like the sensor history.
  ///
  /// Everything shown from another PC was cleaned by the parser
  /// (RemoteSummaryParser) and is drawn as text with ellipses, so a long or
  /// odd name can neither break the layout nor pretend to be something else.
  /// </summary>
  public sealed class PcsPanel : UserControl {

    private const TextFormatFlags Flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix |
      TextFormatFlags.SingleLine;
    private static string PlainTextWarning => Tr("There is no HTTPS on the local web server, so pairing codes and " +
      "readings travel unencrypted on your network. Pair only on a network you trust.");

    private readonly ModernButton addButton;
    private readonly ModernButton pairButton;
    private readonly CardsView cards;
    private readonly AnimatedValue backHover;
    private Theme theme = Theme.Current;
    private string backText = Tr("Overview");
    private Rectangle backBounds;
    private int fontDpi;
    private Font? buttonFont, titleFont, subtitleFont, noticeFont;

    public PcsPanel() {
      SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
        ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
      backHover = new AnimatedValue(this, 0.18f);
      backHover.Set(0);
      addButton = new ModernButton { Text = Tr("Add a PC"), Kind = ButtonKind.Primary };
      pairButton = new ModernButton { Text = Tr("Pair this PC"), Kind = ButtonKind.Secondary };
      cards = new CardsView(this);
      addButton.Click += delegate { AddClicked?.Invoke(this, EventArgs.Empty); };
      pairButton.Click += delegate { PairClicked?.Invoke(this, EventArgs.Empty); };
      Controls.Add(cards);
      Controls.Add(addButton);
      Controls.Add(pairButton);
      ApplyTheme();
    }

    public event EventHandler? BackClicked;
    public event EventHandler? AddClicked;
    public event EventHandler? PairClicked;
    /// <summary>Open the PC's web dashboard.</summary>
    public event EventHandler<RemotePeer>? OpenRequested;
    public event EventHandler<RemotePeer>? RenameRequested;
    public event EventHandler<RemotePeer>? RemoveRequested;
    public event EventHandler<RemotePeer>? CopyAddressRequested;
    /// <summary>Add a PC that was found on the network (the code is still asked for).</summary>
    public event EventHandler<DiscoveredPc>? AddFoundRequested;

    public Theme Theme {
      get { return theme; }
      set {
        theme = value;
        ApplyTheme();
      }
    }

    public string BackText {
      get { return backText; }
      set {
        backText = value ?? "";
        Invalidate();
      }
    }

    /// <summary>Temperatures in °F.</summary>
    public bool Fahrenheit {
      get { return cards.Fahrenheit; }
      set {
        cards.Fahrenheit = value;
        cards.Invalidate();
      }
    }

    /// <summary>A line under the found PCs, such as why finding is off.</summary>
    public string? DiscoveryNote {
      get { return cards.DiscoveryNote; }
      set {
        cards.DiscoveryNote = value;
        cards.Relayout();
      }
    }

    public void SetStates(IReadOnlyList<RemotePeerState> states, DateTime nowUtc) {
      cards.States = states;
      cards.NowUtc = nowUtc;
      cards.Relayout();
    }

    public void SetFound(IReadOnlyList<DiscoveredPc> found) {
      cards.Found = found;
      cards.Relayout();
    }

    private void ApplyTheme() {
      BackColor = theme.Background;
      addButton.Theme = theme;
      pairButton.Theme = theme;
      addButton.SurfaceColor = theme.Background;
      pairButton.SurfaceColor = theme.Background;
      cards.BackColor = theme.Background;
      theme.ApplyScrollbars(cards);
      Invalidate(true);
    }

    private float S(float logical) {
      return logical * DeviceDpi / 96f;
    }

    private void EnsureFonts() {
      if (fontDpi == DeviceDpi && buttonFont != null)
        return;
      foreach (Font? font in new[] { buttonFont, titleFont, subtitleFont, noticeFont })
        font?.Dispose();
      fontDpi = DeviceDpi;
      buttonFont = Theme.CreateFont(Theme.SemiboldFamily, 9.5f, FontStyle.Regular, DeviceDpi);
      titleFont = Theme.CreateFont(Theme.HeadingFamily, 17f, FontStyle.Regular, DeviceDpi);
      subtitleFont = Theme.CreateFont(Theme.TextFamily, 9f, FontStyle.Regular, DeviceDpi);
      noticeFont = Theme.CreateFont(Theme.TextFamily, 8.75f, FontStyle.Regular, DeviceDpi);
    }

    protected override void OnDpiChangedAfterParent(EventArgs e) {
      base.OnDpiChangedAfterParent(e);
      fontDpi = 0;
      PerformLayout();
      Invalidate();
    }

    protected override void Dispose(bool disposing) {
      if (disposing)
        foreach (Font? font in new[] { buttonFont, titleFont, subtitleFont, noticeFont })
          font?.Dispose();
      base.Dispose(disposing);
    }

    private float RowTop { get { return S(16); } }
    private float RowHeight { get { return S(34); } }
    private float TitleTop { get { return RowTop + RowHeight + S(14); } }

    private float NoticeTop {
      get { return TitleTop + titleFont!.Height + S(4) + subtitleFont!.Height + S(16); }
    }

    private int NoticeHeight {
      get {
        int width = Math.Max(1, Width - (int)S(48) - (int)S(40));
        Size size = TextRenderer.MeasureText(PlainTextWarning, noticeFont!, new Size(width, 0),
          TextFormatFlags.NoPadding | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
        return size.Height + (int)S(20);
      }
    }

    protected override void OnLayout(LayoutEventArgs e) {
      base.OnLayout(e);
      EnsureFonts();
      int margin = (int)Math.Round(S(Theme.PageMargin));
      int top = (int)Math.Round(RowTop);
      int right = Width - margin;
      Size size = addButton.GetPreferredSize(Size.Empty);
      addButton.Bounds = new Rectangle(right - size.Width, top, size.Width, size.Height);
      right = addButton.Left - (int)Math.Round(S(8));
      size = pairButton.GetPreferredSize(Size.Empty);
      pairButton.Bounds = new Rectangle(right - size.Width, top, size.Width, size.Height);
      int cardsTop = (int)Math.Ceiling(NoticeTop + NoticeHeight + S(16));
      cards.Bounds = new Rectangle(0, cardsTop, Width, Math.Max(1, Height - cardsTop));
    }

    protected override void OnPaint(PaintEventArgs e) {
      EnsureFonts();
      Graphics g = e.Graphics;
      g.Clear(theme.Background);
      g.SmoothingMode = SmoothingMode.AntiAlias;
      float margin = S(Theme.PageMargin);

      // Back, as on the history page.
      Size labelSize = TextRenderer.MeasureText(backText, buttonFont!, Size.Empty, Flags);
      float chevron = S(8);
      float pillHeight = buttonFont!.Height + S(14);
      RectangleF back = new RectangleF(margin, RowTop + (RowHeight - pillHeight) / 2,
        S(14) + chevron + S(8) + labelSize.Width + S(16), pillHeight);
      float h = backHover.Value;
      using (GraphicsPath path = Theme.RoundedRect(back, S(Theme.RadiusControl))) {
        g.FillPath(PaintCache.Brush(ColorMath.Lerp(theme.Surface, theme.SurfaceSunken, h)), path);
        g.DrawPath(PaintCache.Pen(ColorMath.Lerp(theme.Border, Theme.Blend(theme.Border, theme.Text, 0.18f), h),
          Math.Max(1f, S(1))), path);
      }
      float cx = back.Left + S(14) + chevron / 2 - S(2) * h, cy = back.Top + back.Height / 2;
      using (Pen pen = new Pen(theme.Text, Math.Max(1.5f, S(1.75f))) {
        StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
        g.DrawLines(pen, new[] { new PointF(cx + S(2.5f), cy - S(5)), new PointF(cx - S(2.5f), cy),
          new PointF(cx + S(2.5f), cy + S(5)) });
      TextRenderer.DrawText(g, backText, buttonFont, new Point((int)(back.Left + S(14) + chevron + S(8)),
        (int)(back.Top + (back.Height - labelSize.Height) / 2)), theme.Text, Flags);
      backBounds = Rectangle.Round(back);

      int width = (int)Math.Max(1, Width - 2 * margin);
      TextRenderer.DrawText(g, Tr("PCs on your network"), titleFont!, new Rectangle((int)margin, (int)TitleTop, width,
        titleFont!.Height), theme.Text, Flags);
      TextRenderer.DrawText(g, Tr("Other PCs running OHM Bench on your network. Updated every 5 seconds while " +
        "this page is open; click one to open its dashboard."), subtitleFont!,
        new Rectangle((int)margin, (int)(TitleTop + titleFont.Height + S(4)), width, subtitleFont!.Height),
        theme.TextSecondary, Flags | TextFormatFlags.EndEllipsis);

      // The plain-text warning, always visible: the honest limit of pairing.
      RectangleF notice = new RectangleF(margin, NoticeTop, width, NoticeHeight);
      using (GraphicsPath path = Theme.RoundedRect(notice, S(Theme.RadiusModule))) {
        g.FillPath(PaintCache.Brush(Theme.Blend(theme.Surface, theme.Warm, 0.08f)), path);
        g.DrawPath(PaintCache.Pen(Theme.Blend(theme.Border, theme.Warm, 0.45f), Math.Max(1f, S(1))), path);
      }
      float dot = S(7);
      g.FillEllipse(PaintCache.Brush(theme.Warm), notice.Left + S(14), notice.Top + S(10) +
        (noticeFont!.Height - dot) / 2, dot, dot);
      TextRenderer.DrawText(g, PlainTextWarning, noticeFont, Rectangle.Round(new RectangleF(notice.Left + S(30),
        notice.Top + S(10), notice.Width - S(44), notice.Height - S(14))), theme.TextSecondary,
        TextFormatFlags.NoPadding | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
    }

    protected override void OnMouseMove(MouseEventArgs e) {
      base.OnMouseMove(e);
      bool over = backBounds.Contains(e.Location);
      backHover.Set(over ? 1 : 0);
      Cursor = over ? Cursors.Hand : Cursors.Default;
    }

    protected override void OnMouseLeave(EventArgs e) {
      base.OnMouseLeave(e);
      backHover.Set(0);
      Cursor = Cursors.Default;
    }

    protected override void OnMouseUp(MouseEventArgs e) {
      base.OnMouseUp(e);
      if (e.Button == MouseButtons.Left && backBounds.Contains(e.Location))
        BackClicked?.Invoke(this, EventArgs.Empty);
    }

    // ---- the modules ----------------------------------------------------------------

    /// <summary>Text of a state, and its colour.</summary>
    public static (string Text, Severity Severity, bool Live) Describe(RemotePeerState state, DateTime nowUtc) {
      switch (state.Status) {
        case RemoteStatus.Online:
          return (Tr("Online"), Severity.Normal, true);
        case RemoteStatus.Waiting:
          return (Tr("Connecting…"), Severity.Normal, false);
        case RemoteStatus.Refused:
          return (Tr("Code refused"), Severity.Hot, false);
        case RemoteStatus.Incompatible:
          return (Tr("Needs an update"), Severity.Warm, false);
        default:
          return (state.LastSuccessUtc.HasValue
            ? TrF("Offline · seen {0}", Ago(nowUtc - state.LastSuccessUtc.Value))
            : Tr("Offline"), Severity.Warm, false);
      }
    }

    public static string Ago(TimeSpan span) {
      if (span < TimeSpan.FromMinutes(1))
        return Tr("just now");
      if (span < TimeSpan.FromHours(1))
        return TrF("{0} min ago", ((int)span.TotalMinutes).ToString(CultureInfo.CurrentCulture));
      if (span < TimeSpan.FromDays(1))
        return TrF("{0} h ago", ((int)span.TotalHours).ToString(CultureInfo.CurrentCulture));
      return TrF("{0} d ago", ((int)span.TotalDays).ToString(CultureInfo.CurrentCulture));
    }

    private sealed class CardsView : ScrollableControl {

      private readonly PcsPanel owner;
      private readonly List<(Rectangle Bounds, RemotePeer Peer, Rectangle More)> hits =
        new List<(Rectangle, RemotePeer, Rectangle)>();
      private readonly List<(Rectangle Bounds, DiscoveredPc Pc)> foundHits = new List<(Rectangle, DiscoveredPc)>();
      private int hover = -1, hoverFound = -1;
      // The card or found PC chosen with the keyboard: cards first, then the found PCs (RowKeys.cs).
      private int keyIndex = -1;
      private int fontDpi;
      private Font? title, body, caption, figure, small, unit;

      public CardsView(PcsPanel owner) {
        this.owner = owner;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
          ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        AutoScroll = true;
        TabStop = true;
        AccessibleName = Tr("PCs on your network");
        AccessibleRole = AccessibleRole.List;
      }

      // ---- keyboard: arrows choose, Enter opens or adds, the menu key opens the menu ----

      protected override bool IsInputKey(Keys keyData) {
        return RowKeys.IsRowKey(keyData, true) || keyData == Keys.Enter || base.IsInputKey(keyData);
      }

      protected override void OnKeyDown(KeyEventArgs e) {
        base.OnKeyDown(e);
        int total = States.Count + Found.Count;
        if (total == 0)
          return;
        if (e.KeyData == Keys.Enter || e.KeyData == Keys.Space) {
          e.Handled = true;
          if (keyIndex >= 0 && keyIndex < States.Count)
            owner.OpenRequested?.Invoke(owner, States[keyIndex].Peer);
          else if (keyIndex >= States.Count && keyIndex < total)
            owner.AddFoundRequested?.Invoke(owner, Found[keyIndex - States.Count]);
          return;
        }
        if (e.KeyData == Keys.Apps || e.KeyData == (Keys.Shift | Keys.F10)) {
          e.Handled = true;
          if (keyIndex >= 0 && keyIndex < States.Count && keyIndex < hits.Count) {
            Rectangle card = hits[keyIndex].Bounds;
            ShowMenu(States[keyIndex].Peer, new Point(card.Left + (int)S(24) + AutoScrollPosition.X,
              card.Top + (int)S(24) + AutoScrollPosition.Y));
          }
          return;
        }
        int next = RowKeys.Next(e.KeyCode, keyIndex, total);
        if (next < 0)
          return;
        e.Handled = true;
        keyIndex = next;
        AccessibleDescription = keyIndex < States.Count
          ? States[keyIndex].Peer.Alias + ", " + Describe(States[keyIndex], NowUtc).Text
          : TrF("{0}, found on your network", Found[keyIndex - States.Count].Address);
        ScrollToKeyItem();
        Invalidate();
      }

      private void ScrollToKeyItem() {
        Rectangle item = keyIndex < States.Count
          ? (keyIndex < hits.Count ? hits[keyIndex].Bounds : Rectangle.Empty)
          : (keyIndex - States.Count < foundHits.Count ? foundHits[keyIndex - States.Count].Bounds : Rectangle.Empty);
        if (item.IsEmpty)
          return;
        int top = -AutoScrollPosition.Y;
        if (item.Top < top)
          AutoScrollPosition = new Point(0, Math.Max(0, item.Top - (int)S(8)));
        else if (item.Bottom > top + ClientSize.Height)
          AutoScrollPosition = new Point(0, item.Bottom - ClientSize.Height + (int)S(8));
      }

      protected override void OnGotFocus(EventArgs e) {
        base.OnGotFocus(e);
        Invalidate();
      }

      protected override void OnLostFocus(EventArgs e) {
        base.OnLostFocus(e);
        Invalidate();
      }

      private bool KeyFocus(int index) {
        return index == keyIndex && Focused && ShowFocusCues;
      }

      public IReadOnlyList<RemotePeerState> States { get; set; } = Array.Empty<RemotePeerState>();
      public IReadOnlyList<DiscoveredPc> Found { get; set; } = Array.Empty<DiscoveredPc>();
      public DateTime NowUtc { get; set; } = DateTime.UtcNow;
      public bool Fahrenheit { get; set; }
      public string? DiscoveryNote { get; set; }

      private Theme T { get { return owner.theme; } }

      private float S(float logical) {
        return logical * DeviceDpi / 96f;
      }

      private void EnsureFonts() {
        if (fontDpi == DeviceDpi && title != null)
          return;
        foreach (Font? f in new[] { title, body, caption, figure, small, unit })
          f?.Dispose();
        fontDpi = DeviceDpi;
        title = Theme.CreateFont(Theme.SemiboldFamily, 10.5f, FontStyle.Regular, DeviceDpi);
        body = Theme.CreateFont(Theme.TextFamily, 9f, FontStyle.Regular, DeviceDpi);
        caption = Theme.CaptionFont(DeviceDpi, 7.5f);
        figure = Theme.CreateFont(Theme.FigureLightFamily, 20f, FontStyle.Regular, DeviceDpi);
        small = Theme.CreateFont(Theme.FigureFamily, 10f, FontStyle.Regular, DeviceDpi);
        unit = Theme.CreateFont(Theme.TextFamily, 8.5f, FontStyle.Regular, DeviceDpi);
      }

      protected override void Dispose(bool disposing) {
        if (disposing)
          foreach (Font? f in new[] { title, body, caption, figure, small, unit })
            f?.Dispose();
        base.Dispose(disposing);
      }

      protected override void OnDpiChangedAfterParent(EventArgs e) {
        base.OnDpiChangedAfterParent(e);
        fontDpi = 0;
        Relayout();
      }

      /// <summary>Title, address, readings, two status lines and a problem line.</summary>
      private float CardHeight {
        get {
          EnsureFonts();
          return S(14) + title!.Height + S(4) + body!.Height + S(12) + S(10) + caption!.Height + S(4) +
            figure!.Height + S(2) + body.Height + S(12) + S(10) + 3 * (body.Height + S(6)) + S(10);
        }
      }

      private int Columns(float width) {
        float min = S(300), gutter = S(Theme.Gutter);
        return Math.Max(1, (int)((width + gutter) / (min + gutter)));
      }

      public void Relayout() {
        EnsureFonts();
        keyIndex = Math.Min(keyIndex, States.Count + Found.Count - 1);
        float margin = S(Theme.PageMargin), gutter = S(Theme.Gutter);
        float width = Math.Max(1, ClientSize.Width - 2 * margin);
        int columns = Columns(width);
        int rows = States.Count == 0 ? 0 : (States.Count + columns - 1) / columns;
        float height = States.Count == 0 ? S(150) : rows * CardHeight + (rows - 1) * gutter;
        if (Found.Count > 0 || DiscoveryNote != null)
          height += S(40) + Found.Count * S(44) + (DiscoveryNote != null ? S(28) : 0);
        AutoScrollMinSize = new Size(0, (int)(height + margin));
        Invalidate();
      }

      protected override void OnResize(EventArgs e) {
        base.OnResize(e);
        Relayout();
      }

      protected override void OnPaint(PaintEventArgs e) {
        EnsureFonts();
        Graphics g = e.Graphics;
        g.Clear(T.Background);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TranslateTransform(AutoScrollPosition.X, AutoScrollPosition.Y);
        hits.Clear();
        foundHits.Clear();
        float margin = S(Theme.PageMargin), gutter = S(Theme.Gutter);
        float width = Math.Max(1, ClientSize.Width - 2 * margin);
        int columns = Columns(width);
        float cardWidth = (width - (columns - 1) * gutter) / columns;
        float y = 0;

        if (States.Count == 0) {
          PaintEmpty(g, new RectangleF(margin, 0, width, S(150)));
          y = S(150);
        } else {
          for (int i = 0; i < States.Count; i++) {
            RectangleF bounds = new RectangleF(margin + (i % columns) * (cardWidth + gutter),
              (i / columns) * (CardHeight + gutter), cardWidth, CardHeight);
            PaintCard(g, States[i], bounds, i == hover);
            if (KeyFocus(i))
              RowKeys.DrawFocus(g, T, RectangleF.Inflate(bounds, S(2.5f), S(2.5f)), S(Theme.RadiusModule + 2.5f), S(1));
            y = bounds.Bottom;
          }
        }

        if (Found.Count > 0 || DiscoveryNote != null) {
          y += S(28);
          TextRenderer.DrawText(g, Theme.Caption(Tr("Found on your network")), caption!, new Point((int)margin, (int)y),
            T.TextTertiary, Flags);
          y += S(18);
          for (int i = 0; i < Found.Count; i++) {
            RectangleF row = new RectangleF(margin, y, width, S(40));
            PaintFound(g, Found[i], row, i == hoverFound);
            if (KeyFocus(States.Count + i))
              RowKeys.DrawFocus(g, T, RectangleF.Inflate(row, S(2.5f), S(2.5f)), S(Theme.RadiusModule + 2.5f), S(1));
            y += S(44);
          }
          if (DiscoveryNote != null)
            TextRenderer.DrawText(g, DiscoveryNote, body!, new Rectangle((int)margin, (int)(y + S(4)), (int)width,
              body!.Height), T.TextTertiary, Flags | TextFormatFlags.EndEllipsis);
        }
      }

      private void PaintEmpty(Graphics g, RectangleF r) {
        using (GraphicsPath path = Theme.RoundedRect(r, S(Theme.RadiusModule))) {
          g.FillPath(PaintCache.Brush(T.Surface), path);
          using (Pen dash = new Pen(T.BorderStrong, Math.Max(1f, S(1))) { DashStyle = DashStyle.Dash })
            g.DrawPath(dash, path);
        }
        float x = r.Left + S(Theme.ModulePadding), y = r.Top + S(20);
        TextRenderer.DrawText(g, Tr("No other PCs yet"), title!, new Point((int)x, (int)y), T.Text, Flags);
        y += title!.Height + S(8);
        string[] lines = {
          Tr("1.  On the other PC: Settings › Integrations › Web server, turn on the web server and connections from " +
            "other devices."),
          Tr("2.  There, choose Pair a phone or PC. It shows an address, a pairing code and a QR code."),
          Tr("3.  Here, choose Add a PC and enter them (or paste the pairing link).")
        };
        foreach (string line in lines) {
          TextRenderer.DrawText(g, line, body!, new Rectangle((int)x, (int)y, (int)(r.Width - 2 * S(16)),
            body!.Height), T.TextSecondary, Flags | TextFormatFlags.EndEllipsis);
          y += body.Height + S(6);
        }
      }

      private void PaintFound(Graphics g, DiscoveredPc pc, RectangleF r, bool hovered) {
        using (GraphicsPath path = Theme.RoundedRect(r, S(Theme.RadiusModule))) {
          g.FillPath(PaintCache.Brush(hovered ? T.SurfaceHover : T.Surface), path);
          g.DrawPath(PaintCache.Pen(hovered ? T.BorderStrong : T.Border, Math.Max(1f, S(1))), path);
        }
        float x = r.Left + S(Theme.ModulePadding);
        string name = pc.Name.Length > 0 ? pc.Name : "OHM Bench";
        Size nameSize = TextRenderer.MeasureText(name, title!, Size.Empty, Flags);
        int nameWidth = (int)Math.Min(nameSize.Width, r.Width * 0.5f);
        TextRenderer.DrawText(g, name, title!, new Rectangle((int)x, (int)(r.Top + (r.Height - title!.Height) / 2),
          nameWidth, title.Height), T.Text, Flags | TextFormatFlags.EndEllipsis);
        TextRenderer.DrawText(g, pc.Address, body!, new Point((int)(x + nameWidth + S(12)),
          (int)(r.Top + (r.Height - body!.Height) / 2)), T.TextTertiary, Flags);
        string action = Tr("Add…");
        Size actionSize = TextRenderer.MeasureText(action, title, Size.Empty, Flags);
        TextRenderer.DrawText(g, action, title, new Point((int)(r.Right - S(16) - actionSize.Width),
          (int)(r.Top + (r.Height - title.Height) / 2)), T.Text, Flags);
        foundHits.Add((Rectangle.Round(r), pc));
      }

      private string Temperature(double? celsius) {
        if (!celsius.HasValue)
          return "—";
        double value = Fahrenheit ? celsius.Value * 1.8 + 32 : celsius.Value;
        return Math.Round(value).ToString("0", CultureInfo.CurrentCulture);
      }

      private void PaintCard(Graphics g, RemotePeerState state, RectangleF r, bool hovered) {
        RemoteSummary? s = state.Summary;
        (string stateText, Severity severity, bool live) = Describe(state, NowUtc);
        bool stale = !live && s != null;

        using (GraphicsPath path = Theme.RoundedRect(r, S(Theme.RadiusModule))) {
          g.FillPath(PaintCache.Brush(hovered ? T.SurfaceHover : T.Surface), path);
          g.DrawPath(PaintCache.Pen(hovered ? T.BorderStrong : T.Border, Math.Max(1f, S(1))), path);
        }
        float pad = S(Theme.ModulePadding);
        float x = r.Left + pad, right = r.Right - pad, y = r.Top + S(14);

        // Badge, name and state.
        string badge = "PC";
        Size badgeSize = TextRenderer.MeasureText(badge, caption!, Size.Empty, Flags);
        RectangleF badgeBox = new RectangleF(x, y + (title!.Height - badgeSize.Height - S(6)) / 2,
          badgeSize.Width + S(10), badgeSize.Height + S(6));
        using (GraphicsPath box = Theme.RoundedRect(badgeBox, S(Theme.RadiusSmall)))
          g.DrawPath(PaintCache.Pen(T.BorderStrong, Math.Max(1f, S(1))), box);
        TextRenderer.DrawText(g, badge, caption!, new Point((int)(badgeBox.Left + S(5)), (int)(badgeBox.Top + S(3))),
          T.TextTertiary, Flags);

        Color stateColor = live ? T.Signal : state.Status == RemoteStatus.Waiting ? T.TextTertiary :
          T.ForSeverity(severity);
        Size stateSize = TextRenderer.MeasureText(stateText, body!, Size.Empty, Flags);
        float stateX = right - stateSize.Width;
        TextRenderer.DrawText(g, stateText, body!, new Point((int)stateX, (int)(y + (title.Height - body!.Height) / 2)),
          live ? T.TextSecondary : stateColor, Flags);
        float dot = S(7);
        g.FillEllipse(PaintCache.Brush(stateColor), stateX - S(8) - dot, y + (title.Height - dot) / 2, dot, dot);

        float nameX = badgeBox.Right + S(10);
        string name = state.Peer.Alias.Length > 0 ? state.Peer.Alias
          : s != null && s.Machine.Length > 0 ? s.Machine : state.Peer.Host;
        TextRenderer.DrawText(g, name, title, new Rectangle((int)nameX, (int)y,
          (int)Math.Max(1, stateX - S(20) - dot - nameX), title.Height), T.Text, Flags | TextFormatFlags.EndEllipsis);
        y += title.Height + S(4);

        string address = state.Peer.Address;
        if (s != null && s.Machine.Length > 0 && !string.Equals(s.Machine, name, StringComparison.OrdinalIgnoreCase))
          address += "  ·  " + s.Machine;
        if (s != null && s.Version.Length > 0)
          address += "  ·  " + s.Version;
        TextRenderer.DrawText(g, address, body!, new Rectangle((int)x, (int)y, (int)(right - x), body!.Height),
          T.TextTertiary, Flags | TextFormatFlags.EndEllipsis);
        y += body.Height + S(12);

        g.DrawLine(PaintCache.Pen(T.Border, Math.Max(1f, S(1))), x, y, right, y);
        y += S(10);

        if (s == null) {
          // Never reached: say why instead of empty readings.
          string problem = state.Problem ?? (state.Status == RemoteStatus.Waiting
            ? Tr("Asking for its readings…") : Tr("No readings yet."));
          TextRenderer.DrawText(g, problem, body, Rectangle.Round(new RectangleF(x, y, right - x, r.Bottom - y - pad)),
            state.Status == RemoteStatus.Waiting ? T.TextTertiary : T.ForSeverity(severity),
            TextFormatFlags.NoPadding | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix |
            TextFormatFlags.EndEllipsis);
          AddHit(r);
          return;
        }

        // Readings: CPU, GPU, power. Dimmed when they are the last known ones.
        Color ink = stale ? T.TextTertiary : T.Text;
        float column = (right - x) / 3;
        PaintReading(g, x, y, column, "CPU", Temperature(s.Cpu?.Temperature), Fahrenheit ? "°F" : "°C",
          LoadText(s.Cpu), ink, TemperatureSeverity(s.Cpu?.Temperature, 85, 95, stale));
        PaintReading(g, x + column, y, column, "GPU", Temperature(s.Gpu?.Temperature), Fahrenheit ? "°F" : "°C",
          LoadText(s.Gpu), ink, TemperatureSeverity(s.Gpu?.Temperature, 80, 87, stale));
        PaintReading(g, x + 2 * column, y, column, Tr("Power"), s.PowerWatts.HasValue
          ? Math.Round(s.PowerWatts.Value).ToString("0", CultureInfo.CurrentCulture) : "—", "W",
          PowerSourceText(s), ink, null);
        y += caption!.Height + S(4) + figure!.Height + S(2) + body.Height + S(12);

        g.DrawLine(PaintCache.Pen(T.Border, Math.Max(1f, S(1))), x, y, right, y);
        y += S(10);

        // Cooling verdict and the latest alert.
        (string verdict, Color verdictColor) = Verdict(s.HealthVerdict);
        g.FillEllipse(PaintCache.Brush(verdictColor), x, y + (body.Height - dot) / 2, dot, dot);
        string health = TrF("Cooling: {0}", verdict);
        TextRenderer.DrawText(g, health, body, new Point((int)(x + dot + S(8)), (int)y), T.TextSecondary, Flags);
        string energy = EnergyText(s);
        Size energySize = TextRenderer.MeasureText(energy, body, Size.Empty, Flags);
        float healthWidth = TextRenderer.MeasureText(health, body, Size.Empty, Flags).Width + dot + S(20);
        if (energySize.Width < right - x - healthWidth)
          TextRenderer.DrawText(g, energy, body, new Point((int)(right - energySize.Width), (int)y), T.TextTertiary, Flags);
        y += body.Height + S(6);

        RemoteAlert? latest = s.Alerts.Count > 0 ? s.Alerts[0] : null;
        Color alertColor = latest == null ? T.TextTertiary
          : latest.Severity == "Critical" ? T.Hot : latest.Severity == "Warning" ? T.Warm : T.TextTertiary;
        g.FillEllipse(PaintCache.Brush(alertColor), x, y + (body.Height - dot) / 2, dot, dot);
        string alert = latest == null ? Tr("No alerts in the last 24 hours")
          : (s.Alerts.Count > 1 ? TrN(s.Alerts.Count, "{0} alert", "{0} alerts") + "  ·  " : "") +
            latest.Title + (latest.Time.HasValue ? "  ·  " + Ago(NowUtc - latest.Time.Value.UtcDateTime) : "");
        TextRenderer.DrawText(g, alert, body, new Rectangle((int)(x + dot + S(8)), (int)y,
          (int)(right - x - dot - S(36)), body.Height), latest == null ? T.TextTertiary : T.Text,
          Flags | TextFormatFlags.EndEllipsis);

        if (stale && state.Problem != null) {
          y += body.Height + S(6);
          TextRenderer.DrawText(g, state.Problem, body, new Rectangle((int)x, (int)y, (int)(right - x - S(28)),
            body.Height), T.TextTertiary, Flags | TextFormatFlags.EndEllipsis);
        }
        AddHit(r);

        void AddHit(RectangleF bounds) {
          // "⋯" in the bottom right corner: the same menu as a right click.
          RectangleF more = new RectangleF(bounds.Right - S(40), bounds.Bottom - S(32), S(32), S(24));
          float d = S(3), cy = more.Top + more.Height / 2;
          for (int k = 0; k < 3; k++)
            g.FillEllipse(PaintCache.Brush(hovered ? T.TextSecondary : T.TextTertiary),
              more.Left + S(7) + k * S(6) - d / 2, cy - d / 2, d, d);
          hits.Add((Rectangle.Round(bounds), state.Peer, Rectangle.Round(more)));
        }
      }

      private Severity? TemperatureSeverity(double? celsius, double warm, double hot, bool stale) {
        if (!celsius.HasValue || stale)
          return null;
        return celsius.Value >= hot ? Severity.Hot : celsius.Value >= warm ? Severity.Warm : (Severity?)null;
      }

      private static string LoadText(RemoteChip? chip) {
        if (chip == null)
          return Tr("Not present");
        return chip.Load.HasValue
          ? TrF("{0} % load", Math.Round(chip.Load.Value).ToString("0", CultureInfo.CurrentCulture)) : Tr("Load unknown");
      }

      private static string PowerSourceText(RemoteSummary s) {
        switch (s.PowerSource) {
          case "Estimated": return Tr("Estimated");
          case "Calibrated": return Tr("Calibrated");
          case "MeasuredPsu": return Tr("Measured");
          default: return s.PowerWatts.HasValue ? "" : Tr("Energy off");
        }
      }

      private static string EnergyText(RemoteSummary s) {
        if (!s.EnergyTodayKWh.HasValue)
          return "";
        string text = TrF("Today {0} kWh", s.EnergyTodayKWh.Value.ToString(s.EnergyTodayKWh.Value < 10 ? "0.00" : "0.0",
          CultureInfo.CurrentCulture));
        if (s.CostToday.HasValue)
          text += "  ·  " + s.CurrencySymbol + s.CostToday.Value.ToString("0.00", CultureInfo.CurrentCulture);
        return text;
      }

      private (string, Color) Verdict(string? verdict) {
        switch (verdict) {
          case "Good": return (Tr("good"), T.Signal);
          case "Watch": return (Tr("worth watching"), T.Warm);
          case "Worse": return (Tr("worse than it was"), T.Hot);
          case "Learning": return (Tr("still learning"), T.TextTertiary);
          case null: return (Tr("not tracked"), T.TextTertiary);
          default: return (Tr("unknown"), T.TextTertiary);
        }
      }

      private void PaintReading(Graphics g, float x, float y, float width, string label, string value, string unitText,
        string sub, Color ink, Severity? severity) {
        TextRenderer.DrawText(g, Theme.Caption(label), caption!, new Point((int)x, (int)y), T.TextTertiary, Flags);
        y += caption!.Height + S(4);
        Color color = severity.HasValue ? T.ForSeverity(severity.Value) : ink;
        Size valueSize = TextRenderer.MeasureText(value, figure!, Size.Empty, Flags);
        TextRenderer.DrawText(g, value, figure!, new Point((int)x, (int)y), color, Flags);
        if (value != "—")
          TextRenderer.DrawText(g, unitText, unit!, new Point((int)(x + valueSize.Width + S(3)),
            (int)(y + Theme.Ascent(figure!) - Theme.Ascent(unit!))), T.TextTertiary, Flags);
        y += figure!.Height + S(2);
        TextRenderer.DrawText(g, sub, body!, new Rectangle((int)x, (int)y, (int)(width - S(8)), body!.Height),
          T.TextTertiary, Flags | TextFormatFlags.EndEllipsis);
      }

      private Point Logical(Point p) {
        return new Point(p.X - AutoScrollPosition.X, p.Y - AutoScrollPosition.Y);
      }

      protected override void OnMouseMove(MouseEventArgs e) {
        base.OnMouseMove(e);
        Point p = Logical(e.Location);
        int card = hits.FindIndex(h => h.Bounds.Contains(p));
        int found = foundHits.FindIndex(h => h.Bounds.Contains(p));
        if (card != hover || found != hoverFound) {
          hover = card;
          hoverFound = found;
          Invalidate();
        }
        Cursor = card >= 0 || found >= 0 ? Cursors.Hand : Cursors.Default;
      }

      protected override void OnMouseLeave(EventArgs e) {
        base.OnMouseLeave(e);
        if (hover >= 0 || hoverFound >= 0) {
          hover = hoverFound = -1;
          Invalidate();
        }
      }

      protected override void OnMouseUp(MouseEventArgs e) {
        base.OnMouseUp(e);
        Point p = Logical(e.Location);
        foreach ((Rectangle bounds, RemotePeer peer, Rectangle more) in hits) {
          if (!bounds.Contains(p))
            continue;
          if (e.Button == MouseButtons.Right || (e.Button == MouseButtons.Left && more.Contains(p)))
            ShowMenu(peer, e.Location);
          else if (e.Button == MouseButtons.Left)
            owner.OpenRequested?.Invoke(owner, peer);
          return;
        }
        foreach ((Rectangle bounds, DiscoveredPc pc) in foundHits)
          if (bounds.Contains(p) && e.Button == MouseButtons.Left) {
            owner.AddFoundRequested?.Invoke(owner, pc);
            return;
          }
      }

      private void ShowMenu(RemotePeer peer, Point location) {
        ContextMenuStrip menu = new ContextMenuStrip();
        menu.Items.Add(new ToolStripMenuItem(Tr("Open its dashboard"), null,
          delegate { owner.OpenRequested?.Invoke(owner, peer); }));
        menu.Items.Add(new ToolStripMenuItem(Tr("Rename…"), null, delegate { owner.RenameRequested?.Invoke(owner, peer); }));
        menu.Items.Add(new ToolStripMenuItem(Tr("Copy the address"), null,
          delegate { owner.CopyAddressRequested?.Invoke(owner, peer); }));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem(Tr("Remove"), null, delegate { owner.RemoveRequested?.Invoke(owner, peer); }));
        menu.Closed += delegate { BeginInvoke((Action)menu.Dispose); };
        menu.Show(this, location);
      }
    }
  }
}
