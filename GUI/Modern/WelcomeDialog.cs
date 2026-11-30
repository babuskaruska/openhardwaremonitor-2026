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
using Microsoft.Win32;

namespace OpenHardwareMonitor.GUI.Modern {

  /// <summary>
  /// The first-run welcome: four short steps in the instrument language. What
  /// the overview shows, the two levels of sensor access (with the guided
  /// PawnIO setup one click away), the first preferences, and where Record
  /// and Export for AI are. Every step can be skipped; the choices are the
  /// real settings, bound through <see cref="Bindings"/>. Choosing a theme
  /// repaints the welcome in it at once, as a preview of the next start.
  /// </summary>
  internal sealed class WelcomeDialog : Form {

    /// <summary>The settings and actions the welcome offers, supplied by the main window.</summary>
    internal sealed class Bindings {
      public Func<int> GetTheme { get; set; } = () => 0;
      public Action<int> SetTheme { get; set; } = _ => { };
      public Func<bool> GetFahrenheit { get; set; } = () => false;
      public Action<bool> SetFahrenheit { get; set; } = _ => { };
      /// <summary>Null where starting with Windows is not available.</summary>
      public Func<bool>? GetAutoStart { get; set; }
      public Action<bool>? SetAutoStart { get; set; }
      public Func<bool> GetUpdateChecks { get; set; } = () => true;
      public Action<bool> SetUpdateChecks { get; set; } = _ => { };
      public Func<bool> FullAccess { get; set; } = () => false;
      /// <summary>Runs the guided PawnIO setup; true when it asked to restart as administrator.</summary>
      public Func<IWin32Window, bool>? SetUpFullAccess { get; set; }
    }

    private static string[] StepNames => new[] {
      Tr("Welcome"), Tr("Sensor access"), Tr("Preferences"), Tr("Record and export")
    };

    private readonly Bindings bindings;
    private Theme theme;
    private int step;
    private Action<int>? layoutPage;
    private Panel? page;

    public WelcomeDialog(Theme theme, Bindings bindings) {
      this.theme = theme;
      this.bindings = bindings;
      Text = Tr("Welcome");
      AutoScaleMode = AutoScaleMode.None;
      FormBorderStyle = FormBorderStyle.FixedDialog;
      MaximizeBox = false;
      MinimizeBox = false;
      ShowIcon = false;
      ShowInTaskbar = false;
      StartPosition = FormStartPosition.CenterParent;
      KeyPreview = true;
      ClientSize = new Size(Px(760), Px(620));
      Rebuild();
    }

    /// <summary>True when the PawnIO setup asked to restart as administrator.</summary>
    public bool RestartRequested { get; private set; }

    /// <summary>The step shown, from 0; for tests and previews.</summary>
    public int Step {
      get { return step; }
      set {
        step = Math.Max(0, Math.Min(StepNames.Length - 1, value));
        Rebuild();
      }
    }

    private int Px(float logical) {
      return (int)Math.Round(logical * DeviceDpi / 96f);
    }

    protected override void OnHandleCreated(EventArgs e) {
      base.OnHandleCreated(e);
      theme.ApplyWindowChrome(this);
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e) {
      base.OnDpiChanged(e);
      Rebuild();
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData) {
      switch (keyData) {
        case Keys.Escape:
          Close();
          return true;
        case Keys.Alt | Keys.Right:
        case Keys.PageDown:
          Next();
          return true;
        case Keys.Alt | Keys.Left:
        case Keys.PageUp:
          GoTo(step - 1);
          return true;
      }
      return base.ProcessCmdKey(ref msg, keyData);
    }

    private void GoTo(int index) {
      if (index < 0 || index >= StepNames.Length || index == step)
        return;
      step = index;
      Rebuild();
    }

    private void Next() {
      if (step == StepNames.Length - 1)
        Close();
      else
        GoTo(step + 1);
    }

    // ---- building -------------------------------------------------------------------

    /// <summary>Recreates the rail, the page and the footer, for a new step or theme.</summary>
    private void Rebuild() {
      SuspendLayout();
      List<Control> old = new List<Control>();
      foreach (Control control in Controls)
        old.Add(control);
      Controls.Clear();
      foreach (Control control in old)
        control.Dispose();

      BackColor = theme.Background;
      ForeColor = theme.Text;
      if (IsHandleCreated)
        theme.ApplyWindowChrome(this);

      StepRail rail = new StepRail(theme, StepNames) { Dock = DockStyle.Top, Height = Px(50) };
      rail.StepClicked += (sender, index) => GoTo(index);

      Panel footer = new Panel { Dock = DockStyle.Bottom, Height = Px(64), BackColor = theme.Background };
      footer.Paint += (sender, e) =>
        e.Graphics.DrawLine(PaintCache.Pen(theme.Border, 1), 0, 0, footer.Width, 0);
      bool last = step == StepNames.Length - 1;
      ModernButton next = Button(last ? Tr("Done") : Tr("Next"), ButtonKind.Primary, Next);
      ModernButton back = Button(Tr("Back"), ButtonKind.Secondary, () => GoTo(step - 1));
      ModernButton skip = Button(Tr("Skip the tour"), ButtonKind.Subtle, Close);
      back.Visible = step > 0;
      skip.Visible = !last;
      // Tab goes from left to right: Skip, Back, Next.
      footer.Controls.AddRange(new Control[] { skip, back, next });
      footer.Resize += delegate {
        int x = footer.ClientSize.Width - Px(24);
        // Visible reads false until the window shows, so the step decides.
        foreach (ModernButton button in step > 0 ? new[] { next, back } : new[] { next }) {
          Size size = button.GetPreferredSize(Size.Empty);
          size.Width = Math.Max(size.Width, Px(96));
          x -= size.Width;
          button.Bounds = new Rectangle(x, (footer.ClientSize.Height - size.Height) / 2, size.Width, size.Height);
          x -= Px(10);
        }
        Size skipSize = skip.GetPreferredSize(Size.Empty);
        skip.Bounds = new Rectangle(Px(24), (footer.ClientSize.Height - skipSize.Height) / 2,
          skipSize.Width, skipSize.Height);
      };

      page = new Panel { Dock = DockStyle.Fill, BackColor = theme.Background };
      layoutPage = null;
      switch (step) {
        case 0: BuildWelcome(page); break;
        case 1: BuildAccess(page); break;
        case 2: BuildPreferences(page); break;
        default: BuildRecord(page); break;
      }
      Panel host = page;
      host.Resize += delegate { layoutPage?.Invoke(host.ClientSize.Width); };

      Controls.Add(page);
      Controls.Add(footer);
      Controls.Add(rail);
      rail.Current = step;
      ResumeLayout(true);
      layoutPage?.Invoke(page.ClientSize.Width);
      AccessibleDescription = TrF("Step {0} of {1}", step + 1, StepNames.Length);
      next.Focus();
    }

    private ModernButton Button(string text, ButtonKind kind, Action click) {
      ModernButton button = new ModernButton {
        Text = text, Kind = kind, Theme = theme, SurfaceColor = theme.Background
      };
      button.Click += delegate { click(); };
      return button;
    }

    /// <summary>Adds the page heading and lead and returns where the content starts.</summary>
    private Func<int, int> Heading(Panel host, string title, string lead) {
      TextBlock heading = new TextBlock(theme, TextBlock.Role.Heading, title);
      TextBlock text = new TextBlock(theme, TextBlock.Role.Lead, lead);
      host.Controls.Add(heading);
      host.Controls.Add(text);
      return width => {
        int inner = width - 2 * Px(32);
        int y = Px(26);
        int h = heading.MeasureHeight(inner);
        heading.Bounds = new Rectangle(Px(32), y, inner, h);
        y += h + Px(6);
        h = text.MeasureHeight(Math.Min(inner, Px(600)));
        text.Bounds = new Rectangle(Px(32), y, Math.Min(inner, Px(600)), h);
        return y + h + Px(22);
      };
    }

    // ---- step 1: what the overview shows ------------------------------------------------

    private void BuildWelcome(Panel host) {
      Func<int, int> top = Heading(host, Tr("Welcome to OHM Bench"),
        Tr("It reads the sensors in your PC (temperatures, loads, clocks, fans and power) and " +
        "shows each part as a module on the Overview. This is how to read one."));
      FactList legend = new FactList(theme, new[] {
        new FactList.Item(Tr("1  The headline"), Tr("The reading that matters most for the part. It turns " +
          "amber or red only when something needs attention.")),
        new FactList.Item(Tr("2  The trend"), Tr("The last five minutes, drawn to scale. Click it to open " +
          "the history of that sensor.")),
        new FactList.Item(Tr("3  Details"), Tr("Unfolds every specification in place. Click anywhere else " +
          "on the module to see all of its sensors."))
      }) { Framed = false };
      SensorCard sample = new SensorCard { Theme = theme, Enabled = false, TabStop = false };
      sample.Model = SampleModel(bindings.GetFahrenheit());
      host.Controls.Add(legend);
      host.Controls.Add(sample);
      layoutPage = width => {
        int y = top(width);
        int inner = width - 2 * Px(32);
        int cardWidth = Math.Min(Px(340), inner / 2);
        int legendWidth = inner - cardWidth - Px(28);
        sample.Bounds = new Rectangle(width - Px(32) - cardWidth, y, cardWidth,
          sample.GetPreferredHeight(cardWidth));
        legend.Bounds = new Rectangle(Px(32), y, legendWidth, legend.MeasureHeight(legendWidth));
      };
    }

    private static CardModel SampleModel(bool fahrenheit) {
      float F(float c) => fahrenheit ? c * 1.8f + 32 : c;
      CardModel model = new CardModel {
        Badge = "CPU", Title = Tr("Processor"), Subtitle = TrN(8, "{0} core", "{0} cores"),
        HeroNumber = F(54), HeroUnit = fahrenheit ? "°F" : "°C",
        HeroLabel = Tr("Package temperature"), TrendLabel = Tr("Last 5 minutes"),
        ScaleMin = F(20), ScaleMax = F(100), ScaleWarm = F(80), ScaleHot = F(90),
        ScaleStep = fahrenheit ? 18 : 10
      };
      float[] trend = new float[120];
      for (int i = 0; i < trend.Length; i++)
        trend[i] = F(50 + 4 * (float)Math.Sin(i / 9.0) + 2 * (float)Math.Sin(i / 3.1));
      model.Trend = trend;
      model.Metrics.Add(new CardMetric(Tr("Load"), "18 %", fraction: 0.18f));
      model.Metrics.Add(new CardMetric(Tr("Power"), "46.2 W"));
      return model;
    }

    // ---- step 2: the two levels of access ----------------------------------------------

    private void BuildAccess(Panel host) {
      Func<int, int> top = Heading(host, Tr("Two levels of sensor access"),
        Tr("OHM Bench works without installing anything. A small driver adds the " +
        "sensors that Windows keeps to itself."));
      bool full = bindings.FullAccess();
      TierCard basic = new TierCard(theme, Tr("Basic"), Tr("Works right away"), !full, new[] {
        Tr("Graphics cards"), Tr("Drives and their health"), Tr("Memory, network and battery"),
        Tr("Processor load and clocks")
      }, Tr("No driver, no administrator rights."));
      TierCard deep = new TierCard(theme, Tr("Full"), Tr("Everything the hardware reports"), full, new[] {
        Tr("Processor temperatures and power"), Tr("Motherboard fans and voltages"),
        Tr("Board and memory temperatures"), Tr("Fan control")
      }, Tr("Needs PawnIO, a small signed driver, and running as administrator."));
      host.Controls.Add(basic);
      host.Controls.Add(deep);

      ModernButton? setup = null;
      TextBlock note;
      if (!full && bindings.SetUpFullAccess != null) {
        setup = Button(Tr("Set up full access…"), ButtonKind.Primary, () => {
          if (bindings.SetUpFullAccess(this)) {
            RestartRequested = true;
            Close();
          } else {
            Rebuild();
          }
        });
        host.Controls.Add(setup);
        note = new TextBlock(theme, TextBlock.Role.Body, Tr("Three guided steps; Windows asks for your " +
          "permission. You can also do this later in Settings › Hardware access."));
      } else {
        note = new TextBlock(theme, TextBlock.Role.Body, full
          ? Tr("Full access is on: every sensor the hardware reports is shown.")
          : Tr("Settings › Hardware access explains how to set it up."));
      }
      host.Controls.Add(note);

      layoutPage = width => {
        int y = top(width);
        int inner = width - 2 * Px(32);
        int gap = Px(12);
        int cardWidth = (inner - gap) / 2;
        int height = Math.Max(basic.MeasureHeight(cardWidth), deep.MeasureHeight(cardWidth));
        basic.Bounds = new Rectangle(Px(32), y, cardWidth, height);
        deep.Bounds = new Rectangle(Px(32) + cardWidth + gap, y, cardWidth, height);
        y += height + Px(20);
        int x = Px(32);
        if (setup != null) {
          Size size = setup.GetPreferredSize(Size.Empty);
          setup.Bounds = new Rectangle(x, y, size.Width, size.Height);
          x += size.Width + Px(16);
          int noteWidth = Px(32) + inner - x;
          int noteHeight = note.MeasureHeight(noteWidth);
          note.Bounds = new Rectangle(x, y + Math.Max(0, (size.Height - noteHeight) / 2), noteWidth, noteHeight);
        } else {
          note.Bounds = new Rectangle(x, y, inner, note.MeasureHeight(inner));
        }
      };
    }

    // ---- step 3: preferences ----------------------------------------------------------

    private void BuildPreferences(Panel host) {
      Func<int, int> top = Heading(host, Tr("Preferences"),
        Tr("A few choices to start with. Everything else, and these again, are in Settings."));
      SettingsSection look = new SettingsSection(Tr("Appearance"), null) { Theme = theme };
      look.AddChoice("Theme", "The window follows at the next start; this welcome shows it now.",
        new[] { "Follow Windows", "Light", "Dark" }, bindings.GetTheme, index => {
          bindings.SetTheme(index);
          Theme preview = index == 1 ? Theme.Light : index == 2 ? Theme.Dark
            : SystemUsesDarkMode() ? Theme.Dark : Theme.Light;
          if (preview != theme) {
            theme = preview;
            // The choice control raised this; rebuild once it has returned.
            BeginInvoke((Action)Rebuild);
          }
        });
      look.AddChoice("Temperature unit", null, new[] { "°C", "°F" },
        () => bindings.GetFahrenheit() ? 1 : 0, index => bindings.SetFahrenheit(index == 1));
      SettingsSection start = new SettingsSection(Tr("Starting and updates"), null) { Theme = theme };
      if (bindings.GetAutoStart != null && bindings.SetAutoStart != null)
        start.AddToggle("Start with Windows", "OHM Bench starts when you sign in.",
          bindings.GetAutoStart, bindings.SetAutoStart);
      start.AddToggle("Check for updates",
        "Looks for a new release on GitHub once a day and tells you when there is one.",
        bindings.GetUpdateChecks, bindings.SetUpdateChecks);
      host.Controls.Add(look);
      host.Controls.Add(start);
      layoutPage = width => {
        int y = top(width) - Px(6);
        int inner = width - 2 * Px(32);
        int h = look.MeasureHeight(inner);
        look.Bounds = new Rectangle(Px(32), y, inner, h);
        y += h + Px(12);
        start.Bounds = new Rectangle(Px(32), y, inner, start.MeasureHeight(inner));
      };
    }

    /// <summary>Whether Windows is set to dark mode for apps, for the "Follow Windows" preview.</summary>
    private static bool SystemUsesDarkMode() {
      try {
        using (RegistryKey? key = Registry.CurrentUser.OpenSubKey(
          @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
          return key?.GetValue("AppsUseLightTheme") is int light && light == 0;
      } catch (Exception) {
        return false;
      }
    }

    // ---- step 4: record and export ----------------------------------------------------

    private void BuildRecord(Panel host) {
      Func<int, int> top = Heading(host, Tr("Record a run, export for AI"),
        Tr("Two buttons in the top bar turn readings into something you can ask about."));
      FeatureRow record = new FeatureRow(theme, FeatureRow.Replica.Record, Tr("Record"),
        Tr("Press Record, run a benchmark or a game, then press Stop. A summary opens and the full " +
        "report is copied, ready to paste into an AI assistant."), new[] { Tr("Ctrl"), Tr("Shift"), "R" });
      FeatureRow export = new FeatureRow(theme, FeatureRow.Replica.Export, Tr("Export for AI"),
        Tr("Saves every sensor with automatic findings, such as a fan that stopped or a drive near " +
        "its limit, as text an assistant understands."), new[] { Tr("Ctrl"), "E" });
      TextBlock more = new TextBlock(theme, TextBlock.Role.Body,
        Tr("The ⋯ menu holds history, reports and this welcome, if you want to see it again."));
      host.Controls.Add(record);
      host.Controls.Add(export);
      host.Controls.Add(more);
      layoutPage = width => {
        int y = top(width);
        int inner = width - 2 * Px(32);
        int h = record.MeasureHeight(inner);
        record.Bounds = new Rectangle(Px(32), y, inner, h);
        y += h + Px(12);
        h = export.MeasureHeight(inner);
        export.Bounds = new Rectangle(Px(32), y, inner, h);
        y += h + Px(20);
        more.Bounds = new Rectangle(Px(32), y, inner, more.MeasureHeight(inner));
      };
    }
  }

  /// <summary>
  /// One level of sensor access on a module surface: a caption, a lamp when
  /// it is the level in use, a title, what it covers and what it needs.
  /// </summary>
  internal sealed class TierCard : Control {

    private const TextFormatFlags Flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;

    private readonly Theme theme;
    private readonly string caption, title, footnote;
    private readonly bool current;
    private readonly string[] items;
    private int fontDpi;
    private Font? captionFont, titleFont, itemFont, noteFont;

    public TierCard(Theme theme, string caption, string title, bool current, string[] items,
      string footnote) {
      SetStyle(ControlStyles.Selectable, false);
      TabStop = false;
      this.theme = theme;
      this.caption = caption;
      this.title = title;
      this.current = current;
      this.items = items;
      this.footnote = footnote;
      SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
        ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
      BackColor = theme.Background;
      AccessibleRole = AccessibleRole.Grouping;
      AccessibleName = current ? TrF("{0} sensor access, in use", caption) : TrF("{0} sensor access", caption);
      AccessibleDescription = title + ". " + string.Join(", ", items) + ". " + footnote;
    }

    private float S(float logical) {
      return logical * DeviceDpi / 96f;
    }

    private void EnsureFonts() {
      if (captionFont != null && fontDpi == DeviceDpi)
        return;
      foreach (Font? font in new[] { captionFont, titleFont, itemFont, noteFont })
        font?.Dispose();
      fontDpi = DeviceDpi;
      captionFont = Theme.CaptionFont(fontDpi, 7.5f);
      titleFont = Theme.CreateFont(Theme.SemiboldFamily, 10.5f, FontStyle.Regular, fontDpi);
      itemFont = Theme.CreateFont(Theme.TextFamily, 9.5f, FontStyle.Regular, fontDpi);
      noteFont = Theme.CreateFont(Theme.TextFamily, 8.5f, FontStyle.Regular, fontDpi);
    }

    private int Note(float width) {
      return TextRenderer.MeasureText(footnote, noteFont!, new Size((int)width, int.MaxValue),
        Flags | TextFormatFlags.WordBreak).Height;
    }

    public int MeasureHeight(int width) {
      EnsureFonts();
      float pad = S(Theme.ModulePadding);
      float y = pad + S(22) + S(10) + titleFont!.Height + S(10);
      y += items.Length * (itemFont!.Height + S(8));
      y += S(6) + Note(width - 2 * pad);
      return (int)Math.Ceiling(y + pad);
    }

    protected override void OnPaint(PaintEventArgs e) {
      EnsureFonts();
      Graphics g = e.Graphics;
      g.Clear(theme.Background);
      g.SmoothingMode = SmoothingMode.AntiAlias;
      float pad = S(Theme.ModulePadding);
      using (GraphicsPath path = Theme.RoundedRect(new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f),
        S(Theme.RadiusModule))) {
        g.FillPath(PaintCache.Brush(theme.Surface), path);
        g.DrawPath(PaintCache.Pen(current ? theme.BorderStrong : theme.Border, Math.Max(1f, S(1))), path);
      }
      float y = pad;
      TextRenderer.DrawText(g, Theme.Caption(caption), captionFont!,
        new Point((int)pad, (int)(y + (S(22) - captionFont!.Height) / 2)), theme.TextTertiary, Flags);
      if (current) {
        SizeF lamp = Lamp.Measure(Tr("In use"), captionFont!, S(1));
        Lamp.Draw(g, theme, new PointF(Width - pad - lamp.Width, y), Tr("In use"), captionFont!,
          theme.Signal, S(1), theme.Surface);
      }
      y += S(22) + S(10);
      TextRenderer.DrawText(g, title, titleFont!, new Point((int)pad, (int)y), theme.Text, Flags);
      y += titleFont!.Height + S(10);
      float square = S(4);
      foreach (string item in items) {
        g.FillRectangle(PaintCache.Brush(current ? theme.Signal : theme.TextTertiary),
          pad, y + (itemFont!.Height - square) / 2, square, square);
        TextRenderer.DrawText(g, item, itemFont!,
          new Rectangle((int)(pad + S(14)), (int)y, (int)(Width - 2 * pad - S(14)), itemFont!.Height),
          theme.Text, Flags | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
        y += itemFont!.Height + S(8);
      }
      y += S(6);
      TextRenderer.DrawText(g, footnote, noteFont!,
        new Rectangle((int)pad, (int)y, (int)(Width - 2 * pad), Note(Width - 2 * pad)),
        theme.TextSecondary, Flags | TextFormatFlags.WordBreak);
    }

    protected override void Dispose(bool disposing) {
      if (disposing)
        foreach (Font? font in new[] { captionFont, titleFont, itemFont, noteFont })
          font?.Dispose();
      base.Dispose(disposing);
    }
  }

  /// <summary>
  /// A feature explained beside a drawn replica of the control that starts
  /// it, with its keyboard shortcut set as key caps.
  /// </summary>
  internal sealed class FeatureRow : Control {

    public enum Replica { Record, Export }

    private const TextFormatFlags Flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;

    private readonly Theme theme;
    private readonly Replica replica;
    private readonly string title, text;
    private readonly string[] keys;
    private int fontDpi;
    private Font? buttonFont, titleFont, bodyFont, keyFont;

    public FeatureRow(Theme theme, Replica replica, string title, string text, string[] keys) {
      SetStyle(ControlStyles.Selectable, false);
      TabStop = false;
      this.theme = theme;
      this.replica = replica;
      this.title = title;
      this.text = text;
      this.keys = keys;
      SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
        ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
      BackColor = theme.Background;
      AccessibleRole = AccessibleRole.StaticText;
      AccessibleName = title;
      AccessibleDescription = text + " " + TrF("Shortcut: {0}.", string.Join("+", keys));
    }

    private float S(float logical) {
      return logical * DeviceDpi / 96f;
    }

    private void EnsureFonts() {
      if (buttonFont != null && fontDpi == DeviceDpi)
        return;
      foreach (Font? font in new[] { buttonFont, titleFont, bodyFont, keyFont })
        font?.Dispose();
      fontDpi = DeviceDpi;
      buttonFont = Theme.CreateFont(Theme.SemiboldFamily, 9.5f, FontStyle.Regular, fontDpi);
      titleFont = Theme.CreateFont(Theme.SemiboldFamily, 10.5f, FontStyle.Regular, fontDpi);
      bodyFont = Theme.CreateFont(Theme.TextFamily, 9f, FontStyle.Regular, fontDpi);
      keyFont = Theme.CaptionFont(fontDpi, 7.5f);
    }

    private float TextLeft {
      get { return S(Theme.ModulePadding) + S(150) + S(20); }
    }

    private int Body(float width) {
      return TextRenderer.MeasureText(text, bodyFont!, new Size((int)width, int.MaxValue),
        Flags | TextFormatFlags.WordBreak).Height;
    }

    public int MeasureHeight(int width) {
      EnsureFonts();
      float pad = S(Theme.ModulePadding);
      float textHeight = titleFont!.Height + S(4) + Body(width - TextLeft - pad) + S(10) +
        keyFont!.Height + S(8);
      return (int)Math.Ceiling(Math.Max(textHeight, S(34)) + 2 * pad);
    }

    protected override void OnPaint(PaintEventArgs e) {
      EnsureFonts();
      Graphics g = e.Graphics;
      g.Clear(theme.Background);
      g.SmoothingMode = SmoothingMode.AntiAlias;
      float pad = S(Theme.ModulePadding);
      using (GraphicsPath path = Theme.RoundedRect(new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f),
        S(Theme.RadiusModule))) {
        g.FillPath(PaintCache.Brush(theme.Surface), path);
        g.DrawPath(PaintCache.Pen(theme.Border, Math.Max(1f, S(1))), path);
      }
      DrawReplica(g, new RectangleF(pad, pad, S(150), S(32)));

      float x = TextLeft;
      float width = Width - x - pad;
      float y = pad;
      TextRenderer.DrawText(g, title, titleFont!, new Point((int)x, (int)y), theme.Text, Flags);
      y += titleFont!.Height + S(4);
      int body = Body(width);
      TextRenderer.DrawText(g, text, bodyFont!, new Rectangle((int)x, (int)y, (int)width, body),
        theme.TextSecondary, Flags | TextFormatFlags.WordBreak);
      y += body + S(10);
      foreach (string key in keys) {
        string label = Theme.Caption(key);
        Size size = TextRenderer.MeasureText(label, keyFont!, Size.Empty, Flags | TextFormatFlags.SingleLine);
        RectangleF cap = new RectangleF(x, y, Math.Max(S(20), size.Width + S(12)), keyFont!.Height + S(8));
        using (GraphicsPath path = Theme.RoundedRect(cap, S(Theme.RadiusSmall))) {
          g.FillPath(PaintCache.Brush(theme.SurfaceSunken), path);
          g.DrawPath(PaintCache.Pen(theme.BorderStrong, Math.Max(1f, S(1))), path);
        }
        TextRenderer.DrawText(g, label, keyFont!, Rectangle.Round(cap), theme.TextSecondary,
          Flags | TextFormatFlags.SingleLine | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        x += cap.Width + S(6);
      }
    }

    /// <summary>The button as it appears in the top bar, at the same size.</summary>
    private void DrawReplica(Graphics g, RectangleF area) {
      string label = replica == Replica.Record ? Tr("Record") : Tr("Export for AI");
      Size text = TextRenderer.MeasureText(label, buttonFont!, Size.Empty, Flags | TextFormatFlags.SingleLine);
      float dot = S(8);
      float width = replica == Replica.Record ? dot + S(8) + text.Width + S(28) : text.Width + S(28);
      RectangleF button = new RectangleF(area.Left, area.Top, width, S(30));
      float radius = S(Theme.RadiusControl);
      using (GraphicsPath path = Theme.RoundedRect(button, radius)) {
        if (replica == Replica.Export) {
          g.FillPath(PaintCache.Brush(theme.Accent), path);
          TextRenderer.DrawText(g, label, buttonFont!, Rectangle.Round(button), theme.OnAccent,
            Flags | TextFormatFlags.SingleLine | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
          return;
        }
        g.FillPath(PaintCache.Brush(theme.Surface), path);
        g.DrawPath(PaintCache.Pen(theme.BorderStrong, Math.Max(1f, S(1))), path);
      }
      g.FillEllipse(PaintCache.Brush(theme.Hot), button.Left + S(14), button.Top + (button.Height - dot) / 2, dot, dot);
      TextRenderer.DrawText(g, label, buttonFont!,
        new Rectangle((int)(button.Left + S(14) + dot + S(8)), (int)button.Top, text.Width + (int)S(2), (int)button.Height),
        theme.Text, Flags | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter);
    }

    protected override void Dispose(bool disposing) {
      if (disposing)
        foreach (Font? font in new[] { buttonFont, titleFont, bodyFont, keyFont })
          font?.Dispose();
      base.Dispose(disposing);
    }
  }
}
