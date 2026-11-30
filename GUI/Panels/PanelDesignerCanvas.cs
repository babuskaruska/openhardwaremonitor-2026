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
using System.Windows.Forms;
using OpenHardwareMonitor.GUI.Modern;
using OpenHardwareMonitor.Hardware.Panels;

namespace OpenHardwareMonitor.GUI.Panels {

  /// <summary>
  /// The designer's work area: the panel at a scale that fits, with the snap
  /// grid, the selection, eight resize handles, a marquee, and drops from
  /// the element palette or a PNG file from Explorer.
  /// </summary>
  internal sealed class PanelDesignerCanvas : Control {

    public const string DragFormat = "OHMBench.PanelElementType";

    private readonly PanelDesigner designer;
    private float scale = 1;
    private PointF origin;

    private enum Mode { None, Move, Resize, Marquee }
    private Mode mode;
    private int handle;
    private PointF downCanvas;
    private RectangleF marquee;
    private readonly Dictionary<PanelElement, RectangleF> start = new Dictionary<PanelElement, RectangleF>();
    private PanelElement? primary;
    private bool changed;

    public PanelDesignerCanvas(PanelDesigner designer) {
      this.designer = designer;
      SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint |
        ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
      TabStop = true;
      AllowDrop = true;
      AccessibleName = Tr("Panel canvas");
      AccessibleRole = AccessibleRole.Graphic;
    }

    private Theme Theme {
      get { return designer.UiTheme; }
    }

    private PanelDocument Doc {
      get { return designer.Document; }
    }

    public bool ShowGrid { get; set; } = true;

    public bool Snap { get; set; } = true;

    private float S(float logical) {
      return logical * DeviceDpi / 96f;
    }

    private void Fit() {
      float margin = S(32);
      float w = Math.Max(1, Width - 2 * margin), h = Math.Max(1, Height - 2 * margin);
      scale = Math.Min(w / Doc.Width, h / Doc.Height);
      if (scale <= 0)
        scale = 0.01f;
      origin = new PointF((Width - Doc.Width * scale) / 2, (Height - Doc.Height * scale) / 2);
    }

    public PointF ToCanvas(Point p) {
      return new PointF((p.X - origin.X) / scale, (p.Y - origin.Y) / scale);
    }

    private RectangleF ToView(RectangleF r) {
      return new RectangleF(origin.X + r.X * scale, origin.Y + r.Y * scale, r.Width * scale, r.Height * scale);
    }

    /// <summary>The centre of the visible canvas, for elements added with a click.</summary>
    public PointF CanvasCentre {
      get { return new PointF(Doc.Width / 2f, Doc.Height / 2f); }
    }

    private float SnapValue(float v) {
      if (!Snap || Doc.Grid <= 1)
        return (float)Math.Round(v);
      return (float)Math.Round(v / Doc.Grid) * Doc.Grid;
    }

    // ---- Painting ----

    protected override void OnPaint(PaintEventArgs e) {
      Graphics g = e.Graphics;
      Fit();
      g.Clear(Theme.Background);
      PanelRenderer? renderer = designer.Renderer;
      RectangleF view = ToView(new RectangleF(0, 0, Doc.Width, Doc.Height));
      if (renderer != null) {
        GraphicsState state = g.Save();
        g.SetClip(view);
        g.TranslateTransform(origin.X, origin.Y);
        g.ScaleTransform(scale, scale);
        PanelRenderer.Prepare(g);
        renderer.DrawAll(g, scale);
        if (ShowGrid && Doc.Grid >= 2)
          DrawGrid(g);
        g.Restore(state);
      }
      g.SmoothingMode = SmoothingMode.None;
      g.DrawRectangle(PaintCache.Pen(Theme.BorderStrong, 1), view.X - 1, view.Y - 1, view.Width + 1, view.Height + 1);
      DrawSelection(g);
      if (mode == Mode.Marquee) {
        RectangleF m = ToView(Normalize(marquee));
        using Pen dash = new Pen(Theme.Accent, 1) { DashStyle = DashStyle.Dash };
        g.DrawRectangle(dash, m.X, m.Y, m.Width, m.Height);
      }
      if (Focused && ShowFocusCues)
        ControlPaint.DrawFocusRectangle(g, new Rectangle(2, 2, Width - 4, Height - 4));
    }

    private void DrawGrid(Graphics g) {
      // Dots at the grid, thinned until they are at least 8 px apart on screen.
      float step = Doc.Grid;
      while (step * scale < S(8))
        step *= 2;
      Color dot = Color.FromArgb(Doc.IsDark ? 40 : 55, Doc.IsDark ? Color.White : Color.Black);
      Brush brush = PaintCache.Brush(dot);
      float size = 1.2f / scale;
      for (float y = 0; y <= Doc.Height; y += step)
        for (float x = 0; x <= Doc.Width; x += step)
          g.FillRectangle(brush, x - size / 2, y - size / 2, size, size);
    }

    private void DrawSelection(Graphics g) {
      List<PanelElement> selected = designer.Selection;
      foreach (PanelElement e in Doc.Elements) {
        if (!selected.Contains(e) && !e.Hidden)
          continue;
        RectangleF r = ToView(new RectangleF(e.X, e.Y, e.W, e.H));
        if (!selected.Contains(e)) {
          using Pen hidden = new Pen(Theme.TextTertiary, 1) { DashStyle = DashStyle.Dot };
          g.DrawRectangle(hidden, r.X, r.Y, r.Width, r.Height);
          continue;
        }
        Color accent = Theme.IsDark ? Color.FromArgb(0x4F, 0xD1, 0xB5) : Color.FromArgb(0x0E, 0x81, 0x6B);
        g.DrawRectangle(PaintCache.Pen(accent, 1), r.X, r.Y, r.Width, r.Height);
        if (selected.Count == 1 && !e.Locked) {
          foreach (RectangleF h in Handles(r))
            {
              g.FillRectangle(PaintCache.Brush(Theme.Surface), h);
              g.DrawRectangle(PaintCache.Pen(accent, 1), h.X, h.Y, h.Width, h.Height);
            }
        }
        if (e.Locked) {
          string text = "LOCKED";
          using Font f = Theme.CaptionFont(DeviceDpi);
          TextRenderer.DrawText(g, text, f, new Point((int)r.X, (int)(r.Y - f.Height - 2)), accent);
        }
      }
    }

    private RectangleF[] Handles(RectangleF r) {
      float s = S(7);
      float h = s / 2;
      float cx = r.X + r.Width / 2, cy = r.Y + r.Height / 2;
      return new[] {
        new RectangleF(r.X - h, r.Y - h, s, s), new RectangleF(cx - h, r.Y - h, s, s),
        new RectangleF(r.Right - h, r.Y - h, s, s), new RectangleF(r.Right - h, cy - h, s, s),
        new RectangleF(r.Right - h, r.Bottom - h, s, s), new RectangleF(cx - h, r.Bottom - h, s, s),
        new RectangleF(r.X - h, r.Bottom - h, s, s), new RectangleF(r.X - h, cy - h, s, s)
      };
    }

    private static readonly Cursor[] HandleCursors = {
      Cursors.SizeNWSE, Cursors.SizeNS, Cursors.SizeNESW, Cursors.SizeWE,
      Cursors.SizeNWSE, Cursors.SizeNS, Cursors.SizeNESW, Cursors.SizeWE
    };

    private static RectangleF Normalize(RectangleF r) {
      return RectangleF.FromLTRB(Math.Min(r.Left, r.Right), Math.Min(r.Top, r.Bottom),
        Math.Max(r.Left, r.Right), Math.Max(r.Top, r.Bottom));
    }

    // ---- Hit testing ----

    private int HandleAt(Point p) {
      List<PanelElement> selected = designer.Selection;
      if (selected.Count != 1 || selected[0].Locked)
        return -1;
      PanelElement e = selected[0];
      RectangleF[] handles = Handles(ToView(new RectangleF(e.X, e.Y, e.W, e.H)));
      for (int i = 0; i < handles.Length; i++)
        if (RectangleF.Inflate(handles[i], S(3), S(3)).Contains(p))
          return i;
      return -1;
    }

    private PanelElement? ElementAt(PointF canvas) {
      for (int i = Doc.Elements.Count - 1; i >= 0; i--) {
        PanelElement e = Doc.Elements[i];
        if (e.Hidden)
          continue;
        RectangleF r = new RectangleF(e.X, e.Y, Math.Max(e.W, 4 / scale), Math.Max(e.H, 4 / scale));
        if (r.Contains(canvas))
          return e;
      }
      return null;
    }

    // ---- Mouse ----

    protected override void OnMouseDown(MouseEventArgs e) {
      base.OnMouseDown(e);
      Focus();
      if (e.Button != MouseButtons.Left)
        return;
      Fit();
      PointF canvas = ToCanvas(e.Location);
      downCanvas = canvas;
      changed = false;
      int h = HandleAt(e.Location);
      bool additive = (ModifierKeys & (Keys.Control | Keys.Shift)) != 0;
      if (h >= 0) {
        mode = Mode.Resize;
        handle = h;
        primary = designer.Selection[0];
        Remember();
        return;
      }
      PanelElement? hit = ElementAt(canvas);
      if (hit == null) {
        if (!additive)
          designer.Select(null);
        mode = Mode.Marquee;
        marquee = new RectangleF(canvas, SizeF.Empty);
        return;
      }
      if (additive) {
        designer.ToggleSelect(hit);
        mode = Mode.None;
        return;
      }
      if (!designer.Selection.Contains(hit))
        designer.Select(hit);
      mode = Mode.Move;
      primary = hit;
      Remember();
    }

    private void Remember() {
      start.Clear();
      foreach (PanelElement s in designer.Selection)
        start[s] = new RectangleF(s.X, s.Y, s.W, s.H);
    }

    protected override void OnMouseMove(MouseEventArgs e) {
      base.OnMouseMove(e);
      Fit();
      PointF canvas = ToCanvas(e.Location);
      switch (mode) {
        case Mode.None: {
          int h = HandleAt(e.Location);
          Cursor = h >= 0 ? HandleCursors[h] : ElementAt(canvas) != null ? Cursors.SizeAll : Cursors.Default;
          break;
        }
        case Mode.Move: {
          if (primary == null || !start.TryGetValue(primary, out RectangleF p))
            break;
          float dx = SnapValue(p.X + canvas.X - downCanvas.X) - p.X;
          float dy = SnapValue(p.Y + canvas.Y - downCanvas.Y) - p.Y;
          foreach (KeyValuePair<PanelElement, RectangleF> pair in start) {
            if (pair.Key.Locked)
              continue;
            if (pair.Key.X != pair.Value.X + dx || pair.Key.Y != pair.Value.Y + dy)
              changed = true;
            pair.Key.X = pair.Value.X + dx;
            pair.Key.Y = pair.Value.Y + dy;
          }
          designer.LiveChange();
          break;
        }
        case Mode.Resize: {
          if (primary == null || !start.TryGetValue(primary, out RectangleF r))
            break;
          float left = r.Left, top = r.Top, right = r.Right, bottom = r.Bottom;
          if (handle == 0 || handle == 6 || handle == 7)
            left = SnapValue(r.Left + canvas.X - downCanvas.X);
          if (handle == 2 || handle == 3 || handle == 4)
            right = SnapValue(r.Right + canvas.X - downCanvas.X);
          if (handle == 0 || handle == 1 || handle == 2)
            top = SnapValue(r.Top + canvas.Y - downCanvas.Y);
          if (handle == 4 || handle == 5 || handle == 6)
            bottom = SnapValue(r.Bottom + canvas.Y - downCanvas.Y);
          // Gauges stay round with Shift.
          const float min = 4;
          if (right - left < min) {
            if (handle == 0 || handle == 6 || handle == 7) left = right - min; else right = left + min;
          }
          if (bottom - top < min) {
            if (handle == 0 || handle == 1 || handle == 2) top = bottom - min; else bottom = top + min;
          }
          primary.X = left;
          primary.Y = top;
          primary.W = right - left;
          primary.H = bottom - top;
          if ((ModifierKeys & Keys.Shift) != 0) {
            float side = Math.Max(primary.W, primary.H);
            primary.W = primary.H = side;
          }
          changed = true;
          designer.LiveChange();
          break;
        }
        case Mode.Marquee:
          marquee = RectangleF.FromLTRB(marquee.Left, marquee.Top, canvas.X, canvas.Y);
          Invalidate();
          break;
      }
    }

    protected override void OnMouseUp(MouseEventArgs e) {
      base.OnMouseUp(e);
      if (mode == Mode.Marquee) {
        RectangleF m = Normalize(marquee);
        if (m.Width * scale > 3 || m.Height * scale > 3) {
          List<PanelElement> inside = new List<PanelElement>();
          foreach (PanelElement el in Doc.Elements)
            if (!el.Hidden && m.Contains(new RectangleF(el.X, el.Y, el.W, el.H)))
              inside.Add(el);
          designer.SelectMany(inside, (ModifierKeys & (Keys.Control | Keys.Shift)) != 0);
        }
      } else if ((mode == Mode.Move || mode == Mode.Resize) && changed) {
        designer.Commit(mode == Mode.Move ? "Move" : "Resize");
      }
      mode = Mode.None;
      start.Clear();
      primary = null;
      Invalidate();
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e) {
      base.OnMouseDoubleClick(e);
      designer.FocusFirstProperty();
    }

    // ---- Keys ----

    protected override bool IsInputKey(Keys keyData) {
      switch (keyData & Keys.KeyCode) {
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
      float step = e.Shift ? Math.Max(1, Doc.Grid) : 1;
      float dx = 0, dy = 0;
      switch (e.KeyCode) {
        case Keys.Left: dx = -step; break;
        case Keys.Right: dx = step; break;
        case Keys.Up: dy = -step; break;
        case Keys.Down: dy = step; break;
        default: return;
      }
      bool moved = false;
      foreach (PanelElement el in designer.Selection) {
        if (el.Locked)
          continue;
        el.X += dx;
        el.Y += dy;
        moved = true;
      }
      if (moved)
        designer.Commit("Nudge");
      e.Handled = true;
    }

    protected override void OnGotFocus(EventArgs e) {
      base.OnGotFocus(e);
      Invalidate();
    }

    protected override void OnLostFocus(EventArgs e) {
      base.OnLostFocus(e);
      Invalidate();
    }

    // ---- Drag and drop ----

    protected override void OnDragEnter(DragEventArgs e) {
      base.OnDragEnter(e);
      e.Effect = Accepts(e.Data) ? DragDropEffects.Copy : DragDropEffects.None;
    }

    private static bool Accepts(IDataObject? data) {
      if (data == null)
        return false;
      if (data.GetDataPresent(DragFormat))
        return true;
      if (data.GetDataPresent(DataFormats.FileDrop) && data.GetData(DataFormats.FileDrop) is string[] files) {
        foreach (string f in files)
          if (f.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ||
            f.EndsWith(PanelPackage.Extension, StringComparison.OrdinalIgnoreCase))
            return true;
      }
      return false;
    }

    protected override void OnDragDrop(DragEventArgs e) {
      base.OnDragDrop(e);
      Fit();
      PointF canvas = ToCanvas(PointToClient(new Point(e.X, e.Y)));
      PointF snapped = new PointF(SnapValue(canvas.X), SnapValue(canvas.Y));
      if (e.Data?.GetData(DragFormat) is string typeName && PanelJson.TryParseType(typeName, out PanelElementType type)) {
        designer.AddElement(type, snapped);
        return;
      }
      if (e.Data?.GetData(DataFormats.FileDrop) is string[] files) {
        foreach (string f in files) {
          if (f.EndsWith(PanelPackage.Extension, StringComparison.OrdinalIgnoreCase)) {
            designer.ImportPackage(f);
            return;
          }
          if (f.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) {
            designer.AddImageFile(f, snapped);
            return;
          }
        }
      }
    }
  }
}
