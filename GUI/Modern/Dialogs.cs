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
  /// The instrument mark drawn at any size: an ink tile with three level
  /// bars, the tallest in the signal colour.
  /// </summary>
  internal static class Mark {
    public static void Draw(Graphics g, Theme theme, RectangleF box) {
      g.SmoothingMode = SmoothingMode.AntiAlias;
      using (GraphicsPath path = Theme.RoundedRect(box, box.Width * 0.2f))
        g.FillPath(PaintCache.Brush(theme.Accent), path);
      float bar = box.Width * 0.14f, gap = box.Width * 0.11f;
      float left = box.X + (box.Width - 3 * bar - 2 * gap) / 2;
      float bottom = box.Bottom - box.Height * 0.22f;
      float[] heights = { 0.40f, 0.62f, 0.86f };
      for (int i = 0; i < 3; i++) {
        float h = box.Height * 0.56f * heights[i];
        g.FillRectangle(PaintCache.Brush(i == 2 ? theme.Signal : theme.OnAccent),
          left + i * (bar + gap), bottom - h, bar, h);
      }
    }
  }

  /// <summary>About: the mark, the version as a reading, and the facts as a spec sheet.</summary>
  internal sealed class AboutDialog : ModernDialog {

    public AboutDialog(Theme theme)
      : base(theme, "About", "") {
      ClientSize = new Size(Px(560), Px(700));
      MinimumSize = new Size(Px(460), Px(440));
      Header.Visible = false;

      SettingsPanel sheet = new SettingsPanel { Theme = theme, ShowHeader = false };
      SettingsSection version = sheet.AddSection("Version");
      version.AddInfo("Sensor access", () => HardwareAccess.Tier == AccessTier.Deep
        ? "Full, through " + HardwareAccess.BackendName + "." : "Basic.");
      version.AddButton("Release notes", "Every version and what changed.", "Open",
        () => ShellLauncher.OpenUrl(UpdateChecker.ReleasesPageUrl));

      SettingsSection legal = sheet.AddSection("Licence",
        "© 2009-2020 Michael Möller, © 2020-2026 contributors.");
      legal.AddButton("Mozilla Public License 2.0", "The licence of Open Hardware Monitor and the bundled components.",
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
          TextRenderer.DrawText(g, "Open Hardware Monitor", name, new Point((int)x, (int)(mark.Y - 4 * s)), theme.Text,
            TextFormatFlags.NoPadding);
          TextRenderer.DrawText(g, Application.ProductVersion.Split('+')[0], version,
            new Point((int)x, (int)(mark.Y + name.Height - 2 * s)), theme.Text, TextFormatFlags.NoPadding);
          TextRenderer.DrawText(g, "VERSION  ·  .NET " + Environment.Version.ToString(3), caption,
            new Point((int)x, (int)(mark.Y + name.Height + version.Height - 4 * s)), theme.TextTertiary,
            TextFormatFlags.NoPadding);
        }
        g.DrawLine(PaintCache.Pen(theme.Border, 1), 24 * s, Height - 1, Width - 24 * s, Height - 1);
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
      : base(theme, "Web server", "A live dashboard and JSON API at this address.") {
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
        ? "Anyone on your network who has this link. The port must also be allowed through the firewall."
        : "Only this computer. Allow connections from other devices in Settings › Web server to share it.");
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
      : base(theme, "Parameters", sensor.Hardware.Name + "  ·  " + sensor.Name) {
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
        string description = parameter.Description +
          "  Default: " + parameter.DefaultValue.ToString("0.####", CultureInfo.CurrentCulture) + ".";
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
          ModernMessage.Show(this, "Parameters", "\u201c" + field.Text + "\u201d is not a number (" +
            parameter.Name + ").", "Not saved", Severity.Warm);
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
      : base(theme, "Technical report", "Every detected device and its raw data, for bug reports and forums.") {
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
      : base(theme, "Fan curve", control.Hardware.Name + "  ·  " + control.Name) {
      ClientSize = new Size(Px(680), Px(560));
      MinimumSize = new Size(Px(520), Px(460));
      useCurve = existing != null;
      FanCurve? curve = existing ?? starting;
      hasStart = curve != null;

      Panel body = new Panel { BackColor = theme.Background, Padding = new Padding(Px(24), Px(4), Px(24), Px(12)) };
      SettingsSection section = new SettingsSection("Control", null) { Theme = theme, Dock = DockStyle.Top };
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
          ModernMessage.Show(this, "Fan curve",
            "The curve needs a temperature source and at least two points.", "Not saved",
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
      : base(theme, "Install version " + update.Version,
        "From the official release on GitHub. You have version " + runningVersion + ".") {
      ClientSize = new Size(Px(640), Px(600));
      MinimumSize = new Size(Px(520), Px(560));

      SettingsPanel sheet = new SettingsPanel { Theme = theme, ShowHeader = false };
      SettingsSection details = sheet.AddSection("What happens");
      details.AddInfo("Source", () => "github.com/" + UpdateChecker.Repository + ", release " +
        update.Tag + ". Open Hardware Monitor downloads only from this address.");
      details.AddInfo("Check", () => "The file is compared with the release's SHA-256 " +
        "checksums. If it differs in any way, nothing is installed.");
      details.AddInfo("Safety net", () => "Your current version is kept until the new one has " +
        "run for a minute. If the new one fails to start, the current one comes back by itself.");
      details.AddInfo("While it restarts", () => "Fans are on automatic control for a few " +
        "seconds. Your settings, history and profiles stay as they are.");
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
