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
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Windows.Forms;
using OpenHardwareMonitor.Collections;
using OpenHardwareMonitor.Hardware;
using OpenHardwareMonitor.Hardware.Maintenance;
using OpenHardwareMonitor.Utilities;

namespace OpenHardwareMonitor.GUI.Modern {

  /// <summary>
  /// The application's mark, the same everywhere: the window, the taskbar,
  /// the notification area, About, the web dashboard and the README. A
  /// graphite tile holds a processor die with a live reading crossing it
  /// that ends in the "now" dot of the overview's trends: hardware, watched.
  /// Below 28 pixels the pins are left out so the reading stays legible.
  /// Resources/icon.ico and smallicon.ico are rendered from this code.
  /// </summary>
  internal static class Mark {
    public static readonly Color Tile = Color.FromArgb(0x1B, 0x1E, 0x23);
    public static readonly Color Ink = Color.FromArgb(0xEE, 0xEE, 0xEA);
    public static readonly Color Reading = Color.FromArgb(0x4F, 0xD1, 0xB5);

    public static void Draw(Graphics g, Theme theme, RectangleF box) {
      Draw(g, box);
    }

    public static void Draw(Graphics g, RectangleF b) {
      SmoothingMode smoothing = g.SmoothingMode;
      PixelOffsetMode offset = g.PixelOffsetMode;
      g.SmoothingMode = SmoothingMode.AntiAlias;
      g.PixelOffsetMode = PixelOffsetMode.HighQuality;
      float s = b.Width;
      bool tiny = s < 28, small = s < 56;
      using (GraphicsPath tile = Theme.RoundedRect(b, s * 0.22f)) {
        g.FillPath(PaintCache.Brush(Tile), tile);
        // A hairline edge keeps the tile visible on dark surfaces.
        if (s >= 20)
          using (Pen edge = new Pen(Color.FromArgb(60, Ink), Math.Max(1f, s / 64f)))
            g.DrawPath(edge, tile);
      }
      float dieSize = s * (tiny ? 0.58f : 0.48f);
      RectangleF die = new RectangleF(b.X + (s - dieSize) / 2, b.Y + (s - dieSize) / 2,
        dieSize, dieSize);
      float stroke = tiny ? Math.Max(1.5f, s * 0.09f) : Math.Max(1.5f, s * 0.042f);
      using (Pen pen = new Pen(Ink, stroke) { LineJoin = LineJoin.Round })
      using (GraphicsPath outline = Theme.RoundedRect(die, dieSize * 0.12f))
        g.DrawPath(pen, outline);
      if (!tiny) {
        int pins = small ? 2 : 3;
        float length = s * 0.06f, width = Math.Max(1.2f, s * 0.03f);
        float gap = stroke / 2 + s * 0.018f;
        using (Pen pen = new Pen(Ink, width) { StartCap = LineCap.Round, EndCap = LineCap.Round }) {
          for (int i = 0; i < pins; i++) {
            float x = die.X + die.Width * (i + 1) / (pins + 1);
            float y = die.Y + die.Height * (i + 1) / (pins + 1);
            g.DrawLine(pen, x, die.Y - gap, x, die.Y - gap - length);
            g.DrawLine(pen, x, die.Bottom + gap, x, die.Bottom + gap + length);
            g.DrawLine(pen, die.X - gap, y, die.X - gap - length, y);
            g.DrawLine(pen, die.Right + gap, y, die.Right + gap + length, y);
          }
        }
      }
      // The reading: flat, a rise to a peak, settling, and the "now" dot.
      float left = die.X + die.Width * 0.18f, span = die.Width * 0.58f;
      float low = die.Y + die.Height * 0.68f, high = die.Y + die.Height * 0.30f;
      PointF[] points = tiny
        ? new[] {
            new PointF(left, low), new PointF(left + span * 0.38f, low),
            new PointF(left + span * 0.66f, high), new PointF(left + span, high + (low - high) * 0.40f) }
        : new[] {
            new PointF(left, low), new PointF(left + span * 0.30f, low),
            new PointF(left + span * 0.50f, high),
            new PointF(left + span * 0.70f, low - (low - high) * 0.30f),
            new PointF(left + span, high + (low - high) * 0.32f) };
      float trace = tiny ? Math.Max(1.6f, s * 0.10f) : Math.Max(1.6f, s * 0.05f);
      using (Pen pen = new Pen(Reading, trace) {
        LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round })
        g.DrawLines(pen, points);
      float dot = tiny ? Math.Max(3f, s * 0.19f) : s * 0.095f;
      PointF end = points[points.Length - 1];
      g.FillEllipse(PaintCache.Brush(Reading), end.X - dot / 2, end.Y - dot / 2, dot, dot);
      g.SmoothingMode = smoothing;
      g.PixelOffsetMode = offset;
    }
  }

  /// <summary>About: the mark, the version as a reading, and the facts as a spec sheet.</summary>
  internal sealed class AboutDialog : ModernDialog {

    public AboutDialog(Theme theme)
      : base(theme, Tr("About"), "") {
      ClientSize = new Size(Px(560), Px(700));
      MinimumSize = new Size(Px(460), Px(440));
      Header.Visible = false;

      SettingsPanel sheet = new SettingsPanel { Theme = theme, ShowHeader = false };
      SettingsSection version = sheet.AddSection("Version");
      version.AddInfo("Sensor access", () => HardwareAccess.Tier == AccessTier.Deep
        ? TrF("Full, through {0}.", HardwareAccess.BackendName) : Tr("Basic."));
      version.AddButton("Release notes", "Every version and what changed.", "Open",
        () => ShellLauncher.OpenUrl(UpdateChecker.ReleasesPageUrl));

      SettingsSection legal = sheet.AddSection("Licence",
        "© 2009-2020 Michael Möller, © 2020-2026 contributors. Formerly Open Hardware Monitor 2026, " +
        "a fork of Open Hardware Monitor by Michael Möller.");
      legal.AddButton("Mozilla Public License 2.0", "The licence of OHM Bench and the bundled components.",
        "Read", () => {
          string license = Path.Combine(AppContext.BaseDirectory, "License.html");
          if (File.Exists(license))
            ShellLauncher.OpenFile(license);
          else
            ShellLauncher.OpenUrl("https://www.mozilla.org/MPL/2.0/");
        });
      legal.AddButton("Project", "Source code, issues and discussions on GitHub.", "Open",
        () => ShellLauncher.OpenUrl("https://github.com/" + UpdateChecker.Repository));
      SetContent(sheet);
      AboutHero hero = new AboutHero(theme) { Dock = DockStyle.Top, Height = Px(150) };
      Controls.Add(hero);
      Controls.SetChildIndex(hero, Controls.Count - 1);
      AddButton("Close", ButtonKind.Primary, Close);
    }

    /// <summary>The mark, the name and the version set as a reading.</summary>
    private sealed class AboutHero : Control {
      private readonly Theme theme;

      public AboutHero(Theme theme) {
        SetStyle(ControlStyles.Selectable, false);
        TabStop = false;
        this.theme = theme;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
          ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
      }

      protected override void OnPaint(PaintEventArgs e) {
        Graphics g = e.Graphics;
        g.Clear(theme.Background);
        float s = DeviceDpi / 96f;
        RectangleF mark = new RectangleF(24 * s, 28 * s, 56 * s, 56 * s);
        Mark.Draw(g, theme, mark);
        using (Font name = Theme.CreateFont(Theme.HeadingFamily, 17f, FontStyle.Regular, DeviceDpi))
        using (Font version = Theme.CreateFont(Theme.DisplayFamily, 24f, FontStyle.Regular, DeviceDpi))
        using (Font caption = Theme.CaptionFont(DeviceDpi, 7.5f)) {
          float x = mark.Right + 18 * s;
          TextRenderer.DrawText(g, "OHM Bench", name, new Point((int)x, (int)(mark.Y - 4 * s)), theme.Text,
            TextFormatFlags.NoPadding);
          TextRenderer.DrawText(g, Application.ProductVersion.Split('+')[0], version,
            new Point((int)x, (int)(mark.Y + name.Height - 2 * s)), theme.Text, TextFormatFlags.NoPadding);
          TextRenderer.DrawText(g, TrF("VERSION  ·  .NET {0}", Environment.Version.ToString(3)), caption,
            new Point((int)x, (int)(mark.Y + name.Height + version.Height - 4 * s)), theme.TextTertiary,
            TextFormatFlags.NoPadding);
        }
      }
    }
  }

  /// <summary>Port and connection link of the web server.</summary>
  internal sealed class WebServerDialog : ModernDialog {

    private readonly HttpServer server;
    private readonly ModernTextField port;
    private readonly string localAddress;
    private string url = "";

    public WebServerDialog(Theme theme, HttpServer server)
      : base(theme, Tr("Web server"), Tr("A live dashboard and JSON API at this address.")) {
      this.server = server;
      localAddress = GetLocalAddress();
      ClientSize = new Size(Px(600), Px(470));
      MinimumSize = new Size(Px(480), Px(400));

      port = new ModernTextField { LogicalWidth = 110, Text = server.ListenerPort.ToString(CultureInfo.InvariantCulture) };
      SettingsPanel sheet = new SettingsPanel { Theme = theme, ShowHeader = false };
      SettingsSection connection = sheet.AddSection("Connection");
      connection.AddEditor("Port", "A number from 1024 to 65535. Takes effect when the server restarts.", port);
      connection.AddInfo("Link", () => url);
      connection.AddInfo("Who can connect", () => server.AllowRemoteConnections
        ? Tr("Anyone on your network who has this link. The port must also be allowed through the firewall.")
        : Tr("Only this computer. Allow connections from other devices in Settings › Integrations › Web server to share it."));
      connection.AddButton("Use the link", null, "Copy", () => {
        try {
          Clipboard.SetText(url);
        } catch (Exception) {
          // The clipboard can be held by another program; copying is best effort.
        }
      });
      connection.AddButton("Open in a browser", null, "Open", () => ShellLauncher.OpenUrl(url));
      port.TextChanged += delegate {
        UpdateLink();
        sheet.RefreshValues();
      };
      UpdateLink();
      SetContent(sheet);

      AddButton("Save", ButtonKind.Primary, () => {
        if (TryPort(out int value)) {
          server.ListenerPort = value;
          DialogResult = DialogResult.OK;
          Close();
        }
      });
      AddButton("Cancel", ButtonKind.Secondary, Close);
    }

    private bool TryPort(out int value) {
      return int.TryParse(port.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value) &&
        value >= 1024 && value <= 65535;
    }

    private void UpdateLink() {
      int value = TryPort(out int parsed) ? parsed : server.ListenerPort;
      url = server.AllowRemoteConnections
        ? server.GetUrl(localAddress, value, true)
        : server.GetUrl("localhost", value, false);
    }

    private static string GetLocalAddress() {
      try {
        foreach (IPAddress ip in Dns.GetHostEntry(Dns.GetHostName()).AddressList)
          if (ip.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(ip))
            return ip.ToString();
      } catch (SocketException) {
      }
      return "localhost";
    }
  }

  /// <summary>
  /// Sensor parameters (calibration factors, offsets, TjMax) as a spec sheet
  /// with an input per value. Applied when saved; Reset restores defaults.
  /// </summary>
  internal sealed class ParametersDialog : ModernDialog {

    private readonly List<(IParameter Parameter, ModernTextField Field)> fields =
      new List<(IParameter, ModernTextField)>();

    private readonly Action<Action> runLocked;

    /// <param name="runLocked">Runs the changes under the hardware lock, so
    /// the sensor thread never reads a half-applied set.</param>
    public ParametersDialog(Theme theme, ISensor sensor, Action<Action> runLocked)
      : base(theme, Tr("Parameters"), sensor.Hardware.Name + "  ·  " + sensor.Name) {
      this.runLocked = runLocked;
      ClientSize = new Size(Px(620), Px(520));
      MinimumSize = new Size(Px(480), Px(360));
      SettingsPanel sheet = new SettingsPanel { Theme = theme, ShowHeader = false };
      SettingsSection section = sheet.AddSection("Values",
        "These adjust how the raw reading is converted. Change them only when you know the correct value for your hardware.");
      foreach (IParameter parameter in sensor.Parameters) {
        ModernTextField field = new ModernTextField {
          LogicalWidth = 110,
          Text = parameter.Value.ToString("0.####", CultureInfo.CurrentCulture)
        };
        string description = parameter.Description + "  " +
          TrF("Default: {0}.", parameter.DefaultValue.ToString("0.####", CultureInfo.CurrentCulture));
        section.AddEditor(parameter.Name, description, field);
        fields.Add((parameter, field));
      }
      SetContent(sheet);
      AddButton("Save", ButtonKind.Primary, () => {
        if (Apply()) {
          DialogResult = DialogResult.OK;
          Close();
        }
      });
      AddButton("Cancel", ButtonKind.Secondary, Close);
      AddButton("Reset to defaults", ButtonKind.Subtle, () => {
        foreach ((IParameter parameter, ModernTextField field) in fields)
          field.Text = parameter.DefaultValue.ToString("0.####", CultureInfo.CurrentCulture);
      });
    }

    private bool Apply() {
      List<(IParameter, float)> values = new List<(IParameter, float)>();
      foreach ((IParameter parameter, ModernTextField field) in fields) {
        if (!float.TryParse(field.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out float value)) {
          ModernMessage.Show(this, Tr("Parameters"), TrF("\u201c{0}\u201d is not a number ({1}).", field.Text,
            parameter.Name), Tr("Not saved"), Severity.Warm);
          field.Focus();
          return false;
        }
        values.Add((parameter, value));
      }
      runLocked(() => {
        foreach ((IParameter parameter, float value) in values) {
          if (Math.Abs(value - parameter.DefaultValue) < 1e-6f)
            parameter.IsDefault = true;
          else
            parameter.Value = value;
        }
      });
      return true;
    }
  }

  /// <summary>The technical report: monospaced, scrollable, saved or copied.</summary>
  internal sealed class ReportDialog : ModernDialog {

    public ReportDialog(Theme theme, string report)
      : base(theme, Tr("Technical report"), Tr("Every detected device and its raw data, for bug reports and forums.")) {
      ClientSize = new Size(Px(820), Px(640));
      MinimumSize = new Size(Px(520), Px(400));

      Panel frame = new Panel {
        BackColor = theme.Background,
        Padding = new Padding(Px(24), Px(4), Px(24), Px(16))
      };
      Panel well = new Panel {
        Dock = DockStyle.Fill,
        BackColor = theme.Surface,
        Padding = new Padding(Px(14), Px(10), Px(4), Px(4))
      };
      well.Paint += delegate(object? sender, PaintEventArgs e) {
        e.Graphics.DrawRectangle(PaintCache.Pen(theme.Border, 1), 0, 0, well.Width - 1, well.Height - 1);
      };
      TextBox text = new TextBox {
        Dock = DockStyle.Fill,
        Multiline = true,
        ReadOnly = true,
        WordWrap = false,
        ScrollBars = ScrollBars.Both,
        BorderStyle = BorderStyle.None,
        BackColor = theme.Surface,
        ForeColor = theme.Text,
        Font = Theme.CreateFont(Theme.MonoFamily, 9f, FontStyle.Regular, DeviceDpi),
        Text = report
      };
      DpiChanged += delegate {
        text.Font = Theme.CreateFont(Theme.MonoFamily, 9f, FontStyle.Regular, DeviceDpi);
      };
      theme.ApplyScrollbars(text);
      well.Controls.Add(text);
      frame.Controls.Add(well);
      SetContent(frame);

      AddButton("Save…", ButtonKind.Primary, () => {
        if (ReportFile.SaveAndNotify(this, "hardware", report, "", ""))
          Close();
      });
      AddButton("Copy", ButtonKind.Secondary, () => {
        try {
          Clipboard.SetText(report);
        } catch (Exception) {
          // Best effort, as with every clipboard write.
        }
      });
      AddButton("Close", ButtonKind.Subtle, Close);
    }
  }

  /// <summary>
  /// Fan curve for one control, opened from the sensor list: the same editor
  /// as the Fans page, in a dialog. Saving with the curve switched off hands
  /// the fan back to automatic control.
  /// </summary>
  internal sealed class FanCurveDialog : ModernDialog {

    private readonly FanCurveEditor editor;
    private readonly bool hasStart;
    private bool useCurve;

    /// <summary>The curve to apply, or null to return the fan to automatic control.</summary>
    public FanCurve? Curve { get; private set; }

    public FanCurveDialog(Theme theme, ISensor control, FanCurve? existing, FanCurve? starting,
      Func<IReadOnlyList<ISensor>> temperatures, Func<string, string?> describeSource)
      : base(theme, Tr("Fan curve"), control.Hardware.Name + "  ·  " + control.Name) {
      ClientSize = new Size(Px(680), Px(560));
      MinimumSize = new Size(Px(520), Px(460));
      useCurve = existing != null;
      FanCurve? curve = existing ?? starting;
      hasStart = curve != null;

      Panel body = new Panel { BackColor = theme.Background, Padding = new Padding(Px(24), Px(4), Px(24), Px(12)) };
      SettingsSection section = new SettingsSection(Tr("Control"), null) { Theme = theme, Dock = DockStyle.Top };
      body.Resize += delegate {
        section.Height = section.MeasureHeight(body.ClientSize.Width - body.Padding.Horizontal);
      };
      Panel gap = new Panel { Dock = DockStyle.Top, Height = Px(16), BackColor = theme.Background };
      section.AddToggle("Follow a temperature curve",
        hasStart ? "Off returns the fan to automatic control by the hardware."
          : "No temperature sensor is available to follow.",
        () => useCurve, value => {
          useCurve = value;
          editor!.Enabled = value;
        }, () => hasStart);

      editor = new FanCurveEditor {
        Dock = DockStyle.Fill,
        Theme = theme,
        BackColor = theme.Background,
        TemperatureSensors = temperatures,
        Enabled = useCurve
      };
      // Names of the other temperatures a multi-source curve follows.
      IReadOnlyList<ISensor>? known = null;
      editor.ResolveSensor = id => (known ??= temperatures()).FirstOrDefault(t => t.Identifier.ToString() == id);
      if (control.Control != null) {
        editor.MinimumDuty = control.Control.MinSoftwareValue;
        editor.MaximumDuty = control.Control.MaxSoftwareValue;
      }
      if (curve != null)
        editor.Load(curve, describeSource(curve.SourceSensorIdentifier));
      body.Controls.Add(editor);
      body.Controls.Add(gap);
      body.Controls.Add(section);
      SetContent(body);

      AddButton("Save", ButtonKind.Primary, () => {
        Curve = useCurve ? editor.BuildCurve() : null;
        if (useCurve && Curve == null) {
          ModernMessage.Show(this, Tr("Fan curve"),
            Tr("The curve needs a temperature source and at least two points."), Tr("Not saved"),
            Severity.Warm);
          return;
        }
        DialogResult = DialogResult.OK;
        Close();
      });
      AddButton("Cancel", ButtonKind.Secondary, Close);
    }
  }
}

namespace OpenHardwareMonitor.GUI.Modern {

  /// <summary>
  /// Confirms installing an update and says exactly where it comes from and
  /// what protects the user, so installing from inside the application is as
  /// trustworthy as downloading from the release page (which it also offers).
  /// </summary>
  internal sealed class UpdateDialog : ModernDialog {

    public enum Choice { Cancel, Install, ReleasePage }

    private Choice choice = Choice.Cancel;

    public UpdateDialog(Theme theme, ReleaseInfo update, string runningVersion)
      : base(theme, TrF("Install version {0}", update.Version),
        TrF("From the official release on GitHub. You have version {0}.", runningVersion)) {
      ClientSize = new Size(Px(640), Px(600));
      MinimumSize = new Size(Px(520), Px(560));

      SettingsPanel sheet = new SettingsPanel { Theme = theme, ShowHeader = false };
      SettingsSection details = sheet.AddSection("What happens");
      details.AddInfo("Source", () => TrF("{0}, release {1}. OHM Bench downloads only from this address.",
        "github.com/" + UpdateChecker.Repository, update.Tag));
      details.AddInfo("Check", () => Tr("The file is compared with the release's SHA-256 " +
        "checksums. If it differs in any way, nothing is installed."));
      details.AddInfo("Safety net", () => Tr("Your current version is kept until the new one has " +
        "run for a minute. If the new one fails to start, the current one comes back by itself."));
      details.AddInfo("While it restarts", () => Tr("Fans are on automatic control for a few " +
        "seconds. Your settings, history and profiles stay as they are."));
      details.AddButton("What is new", null, "Release page", () => {
        choice = Choice.ReleasePage;
        DialogResult = DialogResult.OK;
        Close();
      });
      SetContent(sheet);

      AddButton("Install and restart", ButtonKind.Primary, () => {
        choice = Choice.Install;
        DialogResult = DialogResult.OK;
        Close();
      });
      AddButton("Cancel", ButtonKind.Secondary, Close);
    }

    public Choice Ask(IWin32Window owner) {
      choice = Choice.Cancel;
      ShowDialog(owner);
      return choice;
    }
  }
}
