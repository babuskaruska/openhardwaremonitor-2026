/*
 
  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.
 
  Copyright (C) 2009-2020 Michael Möller <mmoeller@openhardwaremonitor.org>
	Copyright (C) 2010 Paul Werelds <paul@werelds.net>
	Copyright (C) 2012 Prince Samuel <prince.samuel@gmail.com>

*/

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Windows.Forms;
using Aga.Controls.Tree;
using Aga.Controls.Tree.NodeControls;
using OpenHardwareMonitor.GUI.Modern;
using OpenHardwareMonitor.Hardware;
using OpenHardwareMonitor.Utilities;

namespace OpenHardwareMonitor.GUI {
  public partial class MainForm : Form {

    private PersistentSettings settings;
    private UnitManager unitManager;
    private Computer computer;
    private Node root;
    private TreeModel treeModel;
    private SystemTray systemTray;    
    private StartupManager startupManager = new StartupManager();
    private UpdateVisitor updateVisitor = new UpdateVisitor();

    private UserOption showHiddenSensors;
    private UserOption showValue;
    private UserOption showMin;
    private UserOption showMax;
    private UserOption startMinimized;
    private UserOption minimizeToTray;
    private UserOption minimizeOnClose;
    private UserOption autoStart;

    private UserOption readMainboardSensors;
    private UserOption readCpuSensors;
    private UserOption readRamSensors;
    private UserOption readGpuSensors;
    private UserOption readFanControllersSensors;
    private UserOption readHddSensors;

    private UserOption showGadget;
    private UserRadioGroup theme;

    private UserOption runWebServer;
    private HttpServer server;

    private UserOption logSensors;
    private UserRadioGroup loggingInterval;
    private Logger logger;
    private FanCurveController fanCurves;

    private bool selectionDragging = false;

    public MainForm() {      
      InitializeComponent();
      // The version in the title bar too, so it shows in Alt+Tab and the taskbar preview.
      // "public beta": made by one person and checked on one PC so far (ROADMAP, 1.1.3).
      Text = "OHM Bench " + Modern.NavigationBar.ShortVersion(Application.ProductVersion) + " " + Tr("public beta");

      // check if the OpenHardwareMonitorLib assembly has the correct version
      if (Assembly.GetAssembly(typeof(Computer)).GetName().Version !=
        Assembly.GetExecutingAssembly().GetName().Version) {
        MessageBox.Show(
          Tr("The version of the file OpenHardwareMonitorLib.dll is incompatible."),
          Tr("Error"), MessageBoxButtons.OK, MessageBoxIcon.Error);
        Environment.Exit(0);
      }

      this.settings = new PersistentSettings();      
      this.settings.Load(GetConfigurationPath());
      if (settings.LoadProblem != null)
        Hardware.Maintenance.ApplicationLog.Warning(settings.LoadProblem);
      // Asked now, before the window is shown and its position saved.
      usedBefore = settings.Contains("mainForm.Location.X");
      // Settings a newer version wrote are copied to Backups before this one uses them.
      Hardware.Maintenance.SettingsVersionGuard.Check(settings, GetConfigurationPath(),
        Application.ProductVersion, Hardware.Maintenance.AppDataPaths.Root, DateTime.Now);

      this.unitManager = new UnitManager(settings);

      // make sure the buffers used for double buffering are not disposed 
      // after each draw call
      BufferedGraphicsManager.Current.MaximumBuffer =
        Screen.PrimaryScreen.Bounds.Size;  

      // set the DockStyle here, to avoid conflicts with the MainMenu
      this.splitContainer.Dock = DockStyle.Fill;
            
      this.Font = SystemFonts.MessageBoxFont;
      treeView.Font = SystemFonts.MessageBoxFont;

      
      nodeCheckBox.IsVisibleValueNeeded += nodeCheckBox_IsVisibleValueNeeded;
      nodeTextBoxText.DrawText += nodeTextBoxText_DrawText;
      nodeTextBoxValue.DrawText += nodeTextBoxText_DrawText;
      nodeTextBoxMin.DrawText += nodeTextBoxText_DrawText;
      nodeTextBoxMax.DrawText += nodeTextBoxText_DrawText;
      nodeTextBoxText.EditorShowing += nodeTextBoxText_EditorShowing;

      this.sensor.Width = DpiHelper.LogicalToDeviceUnits(250);
      this.value.Width = DpiHelper.LogicalToDeviceUnits(100);
      this.min.Width = DpiHelper.LogicalToDeviceUnits(100);
      this.max.Width = DpiHelper.LogicalToDeviceUnits(100);

      foreach (TreeColumn column in treeView.Columns) 
        column.Width = Math.Max(DpiHelper.LogicalToDeviceUnits(20), Math.Min(
          DpiHelper.LogicalToDeviceUnits(400),
          settings.GetValue("treeView.Columns." + column.Header + ".Width",
          column.Width)));

      treeModel = new TreeModel();
      root = new Node(System.Environment.MachineName);
      root.Image = Utilities.EmbeddedResources.GetImage("computer.png");
      
      treeModel.Nodes.Add(root);
      treeView.Model = treeModel;

      this.computer = new Computer(settings);

      systemTray = new SystemTray(computer, settings, unitManager);
      systemTray.HideShowCommand += hideShowClick;
      systemTray.ExitCommand += exitClick;
      systemTray.ExportDiagnosticsCommand += exportDiagnosticsMenuItem_Click;

      if (Hardware.OperatingSystem.IsUnix) { // Unix
        treeView.RowHeight = Math.Max(treeView.RowHeight,
          DpiHelper.LogicalToDeviceUnits(18)); 
        splitContainer.BorderStyle = BorderStyle.None;
        splitContainer.Border3DStyle = Border3DStyle.Adjust;
        splitContainer.SplitterWidth = 4;
        treeView.BorderStyle = BorderStyle.Fixed3D;
        gadgetMenuItem.Visible = false;
        minCloseMenuItem.Visible = false;
        minTrayMenuItem.Visible = false;
        startMinMenuItem.Visible = false;
      } else { // Windows
        treeView.RowHeight = Math.Max(treeView.Font.Height +
          DpiHelper.LogicalToDeviceUnits(1),
          DpiHelper.LogicalToDeviceUnits(18)); 

        InitializeWidgets(); // MainForm.Widgets.cs
      }

      logger = new Logger(computer);

      // Temperature-driven fan curves, set from a fan control context menu.
      // Every fan this drove is handed back to the hardware however the process
      // ends, including Environment.Exit from the crash handler, which never
      // reaches FormClosed.
      fanCurves = new FanCurveController(computer, settings);
      AppDomain.CurrentDomain.ProcessExit += delegate { fanCurves.Release(); };
      // The watchdog that hands the fans back if this process dies or hangs.
      InitializeFanSafety(); // MainForm.FanSafety.cs

      InitializeSensorColumns(); // MainForm.SensorCustomization.cs
      InitializeModernInterface();

      computer.HardwareAdded += new HardwareEventHandler(HardwareAdded);
      computer.HardwareRemoved += new HardwareEventHandler(HardwareRemoved);        

      // Detecting hardware takes from half a second to several seconds, so the
      // computer is opened on the sensor thread once the window exists.
      CreateSensorPoller();

      Microsoft.Win32.SystemEvents.PowerModeChanged += PowerModeChanged;

      showHiddenSensors = new UserOption("hiddenMenuItem", false,
        hiddenMenuItem, settings);
      showHiddenSensors.Changed += delegate(object sender, EventArgs e) {
        treeModel.ForceVisible = showHiddenSensors.Value;
      };

      showValue = new UserOption("valueMenuItem", true, valueMenuItem,
        settings);
      showValue.Changed += delegate(object sender, EventArgs e) {
        treeView.Columns[1].IsVisible = showValue.Value;
      };

      showMin = new UserOption("minMenuItem", false, minMenuItem, settings);
      showMin.Changed += delegate(object sender, EventArgs e) {
        treeView.Columns[2].IsVisible = showMin.Value;
      };

      showMax = new UserOption("maxMenuItem", true, maxMenuItem, settings);
      showMax.Changed += delegate(object sender, EventArgs e) {
        treeView.Columns[3].IsVisible = showMax.Value;
      };

      startMinimized = new UserOption("startMinMenuItem", false,
        startMinMenuItem, settings);

      minimizeToTray = new UserOption("minTrayMenuItem", true,
        minTrayMenuItem, settings);
      minimizeToTray.Changed += delegate(object sender, EventArgs e) {
        systemTray.IsMainIconEnabled = minimizeToTray.Value;
      };

      minimizeOnClose = new UserOption("minCloseMenuItem", false,
        minCloseMenuItem, settings);

      autoStart = new UserOption(null, startupManager.Startup,
        startupMenuItem, settings);
      autoStart.Changed += delegate(object sender, EventArgs e) {
        try {
          startupManager.Startup = autoStart.Value;
          if (autoStart.Value && startupManager.NeedsProtectedCopy)
            _ = KeepProtectedCopyAsync(true, updateCancellation.Token);
        } catch (InvalidOperationException) {
          ModernMessage.Show(Visible ? this : null, Tr("Start with Windows"),
            Tr("The setting could not be changed. Windows refused to update the start-up task."),
            Tr("Not changed"), Severity.Hot);
          autoStart.Value = startupManager.Startup;
        }
      };

      readMainboardSensors = new UserOption("mainboardMenuItem", true, 
        mainboardMenuItem, settings);
      readMainboardSensors.Changed += delegate(object sender, EventArgs e) {
        poller.RunLocked(() => computer.MainboardEnabled = readMainboardSensors.Value);
      };

      readCpuSensors = new UserOption("cpuMenuItem", true,
        cpuMenuItem, settings);
      readCpuSensors.Changed += delegate(object sender, EventArgs e) {
        poller.RunLocked(() => computer.CPUEnabled = readCpuSensors.Value);
      };

      readRamSensors = new UserOption("ramMenuItem", true,
        ramMenuItem, settings);
      readRamSensors.Changed += delegate(object sender, EventArgs e) {
        poller.RunLocked(() => computer.RAMEnabled = readRamSensors.Value);
      };

      readGpuSensors = new UserOption("gpuMenuItem", true,
        gpuMenuItem, settings);
      readGpuSensors.Changed += delegate(object sender, EventArgs e) {
        poller.RunLocked(() => computer.GPUEnabled = readGpuSensors.Value);
      };

      // Off by default: looking for these old serial devices opens every COM
      // port (and every FTDI adapter), which can reset an Arduino or disturb
      // a 3D printer or UPS on that port. A PC where one was found before
      // keeps it on (its sensors left their saved values behind).
      readFanControllersSensors = new UserOption("fanControllerMenuItem",
        ExternalFanControllerSeenBefore(settings), fanControllerMenuItem, settings);
      readFanControllersSensors.Changed += delegate(object sender, EventArgs e) {
        poller.RunLocked(() => computer.FanControllerEnabled = readFanControllersSensors.Value);
      };

      readHddSensors = new UserOption("hddMenuItem", true, hddMenuItem,
        settings);
      readHddSensors.Changed += delegate(object sender, EventArgs e) {
        poller.RunLocked(() => computer.HDDEnabled = readHddSensors.Value);
      };

      InitializeDeviceOptions(); // MainForm.Devices.cs

      showGadget = new UserOption("gadgetMenuItem", false, gadgetMenuItem,
        settings);
      showGadget.Changed += delegate(object sender, EventArgs e) {
        if (widgets != null)
          widgets.Visible = showGadget.Value;
      };

      celsiusMenuItem.Checked = 
        unitManager.TemperatureUnit == TemperatureUnit.Celsius;
      fahrenheitMenuItem.Checked = !celsiusMenuItem.Checked;

      // Theme. WinForms applies the colour mode only to windows created
      // after it is set (see Program.ReadColorMode), so a change applies on
      // the next start rather than immediately.
      ToolStripMenuItem themeMenuItem = new ToolStripMenuItem(Tr("Theme"));
      ToolStripMenuItem[] themeItems = {
        new ToolStripMenuItem(Tr("Follow Windows")),
        new ToolStripMenuItem(Tr("Light")),
        new ToolStripMenuItem(Tr("Dark")) };
      themeMenuItem.DropDownItems.AddRange(themeItems);
      optionsMenuItem.DropDownItems.Insert(
        optionsMenuItem.DropDownItems.IndexOf(temperatureUnitsMenuItem),
        themeMenuItem);
      // The colour mode is read before any window exists (Program.cs), so a
      // new theme applies at the next start; Settings and the welcome say so
      // next to the choice instead of in a message box.
      theme = new UserRadioGroup("theme", 0, themeItems, settings);

      server = new HttpServer(root, computer, this, settings);
      server.HardwareLock = poller.Sync;
      if (server.PlatformNotSupported) {
        webMenuItemSeparator.Visible = false;
        webMenuItem.Visible = false;
      }

      runWebServer = new UserOption("runWebServerMenuItem", false,
        runWebServerMenuItem, settings);
      // Adding the handler runs it once with the saved value; safe mode does
      // not start the web server then (the saved choice is kept).
      bool webServerSaved = true;
      runWebServer.Changed += delegate(object sender, EventArgs e) {
        if (webServerSaved && Hardware.Maintenance.SafeMode.IsActive)
          return;
        if (runWebServer.Value) {
          // Starting used to fail silently (port in use, no rights to bind),
          // leaving Run checked with nothing listening.
          if (!server.StartHTTPListener()) {
            string error = server.LastError;
            runWebServer.Value = false;
            if (Visible && error != null)
              ModernMessage.Show(this, Tr("Web server"), TrF("The web server could not be started: {0}",
                error), Tr("Not started"), Severity.Warm);
          }
        } else {
          server.StopHTTPListener();
        }
      };

      // Remote access is opt-in and token-protected; see HttpServer.
      // The classic menu is hidden; this item asks the same question as Settings.
      ToolStripMenuItem allowRemoteMenuItem =
        new ToolStripMenuItem(Tr("Allow connections from other devices"));
      allowRemoteMenuItem.Checked = server.AllowRemoteConnections;
      allowRemoteMenuItem.Click += delegate(object sender, EventArgs e) {
        SetAllowRemoteConnections(!server.AllowRemoteConnections); // MainForm.Settings.cs
        allowRemoteMenuItem.Checked = server.AllowRemoteConnections;
      };
      webServerSaved = false;
      webMenuItem.DropDownItems.Insert(1, allowRemoteMenuItem);

      logSensors = new UserOption("logSensorsMenuItem", false, logSensorsMenuItem,
        settings);

      // Logs now live under %LOCALAPPDATA% (see Logger), not beside the
      // executable, so give people a way to find them.
      ToolStripMenuItem openLogFolderMenuItem =
        new ToolStripMenuItem(Tr("Open log folder"));
      openLogFolderMenuItem.Click += delegate(object sender, EventArgs e) {
        OpenFolder(Logger.LogDirectory); // MainForm.Settings.cs
      };
      optionsMenuItem.DropDownItems.Insert(
        optionsMenuItem.DropDownItems.IndexOf(loggingIntervalMenuItem) + 1,
        openLogFolderMenuItem);

      loggingInterval = new UserRadioGroup("loggingInterval", 0,
        new[] { log1sMenuItem, log2sMenuItem, log5sMenuItem, log10sMenuItem,
        log30sMenuItem, log1minMenuItem, log2minMenuItem, log5minMenuItem, 
        log10minMenuItem, log30minMenuItem, log1hMenuItem, log2hMenuItem, 
        log6hMenuItem},
        settings);
      loggingInterval.Changed += (sender, e) => {
        switch (loggingInterval.Value) {
          case 0: logger.LoggingInterval = new TimeSpan(0, 0, 1); break;
          case 1: logger.LoggingInterval = new TimeSpan(0, 0, 2); break;
          case 2: logger.LoggingInterval = new TimeSpan(0, 0, 5); break;
          case 3: logger.LoggingInterval = new TimeSpan(0, 0, 10); break;
          case 4: logger.LoggingInterval = new TimeSpan(0, 0, 30); break;
          case 5: logger.LoggingInterval = new TimeSpan(0, 1, 0); break;
          case 6: logger.LoggingInterval = new TimeSpan(0, 2, 0); break;
          case 7: logger.LoggingInterval = new TimeSpan(0, 5, 0); break;
          case 8: logger.LoggingInterval = new TimeSpan(0, 10, 0); break;
          case 9: logger.LoggingInterval = new TimeSpan(0, 30, 0); break;
          case 10: logger.LoggingInterval = new TimeSpan(1, 0, 0); break;
          case 11: logger.LoggingInterval = new TimeSpan(2, 0, 0); break;
          case 12: logger.LoggingInterval = new TimeSpan(6, 0, 0); break;
        }
      };

      startupMenuItem.Visible = startupManager.IsAvailable;
      
      if (startMinMenuItem.Checked) {
        if (!minTrayMenuItem.Checked) {
          WindowState = FormWindowState.Minimized;
          Show();
        }
      } else {
        Show();
      }

      InitializePages();
      InitializeHistory();
      InitializeSensorPanel(); // MainForm.SensorPanel.cs

      // Create a handle, otherwise calling Close() does not fire FormClosed     
      IntPtr handle = Handle;

      // Sensors are polled only once the window is fully built. Starting earlier
      // made every sensor option above wait for the first update to release
      // the hardware lock, which delayed the window by several seconds.
      StartSensorPolling();
      WatchShowSignal();
      System.Net.NetworkInformation.NetworkChange.NetworkAddressChanged += OnNetworkAddressChanged;
      FormClosed += delegate {
        System.Net.NetworkInformation.NetworkChange.NetworkAddressChanged -= OnNetworkAddressChanged;
      };

      // Make sure the settings are saved when the user logs off
      Microsoft.Win32.SystemEvents.SessionEnded += delegate {
        // A running stress test stops before the sensors it watches close,
        // as on a normal exit (OnFormClosing).
        DisposeStress();
        StopSensorPolling();
        // Waits for the sensor thread if it is still opening the hardware.
        poller.RunLocked(() => {
          fanCurves.Release();
          computer.Close();
          fanSafety?.EndClean();
        });
        SaveConfiguration();
        if (runWebServer.Value) 
          server.Quit();
        Program.SessionEndedCleanly();
      };
    }

    private void PowerModeChanged(object sender,
      Microsoft.Win32.PowerModeChangedEventArgs e) {

      if (e.Mode == Microsoft.Win32.PowerModes.Resume) {
        poller.RunLocked(() => computer.Reset());
      }
    }

    private void InsertSorted(Collection<Node> nodes, HardwareNode node) {
      int i = 0;
      while (i < nodes.Count && nodes[i] is HardwareNode &&
        ((HardwareNode)nodes[i]).Hardware.HardwareType <= 
          node.Hardware.HardwareType)
        i++;
      nodes.Insert(i, node);
    }
    
    private void SubHardwareAdded(IHardware hardware, Node node) {
      HardwareNode hardwareNode = 
        new HardwareNode(hardware, settings, unitManager);

      InsertSorted(node.Nodes, hardwareNode);

      foreach (IHardware subHardware in hardware.SubHardware)
        SubHardwareAdded(subHardware, hardwareNode);  
    }

    private void HardwareAdded(IHardware hardware) {
      // Raised on the sensor thread while it opens the hardware.
      if (UiThread.Redirect(() => HardwareAdded(hardware)))
        return;
      SubHardwareAdded(hardware, root);
    }

    private void HardwareRemoved(IHardware hardware) {
      if (UiThread.Redirect(() => HardwareRemoved(hardware)))
        return;
      List<HardwareNode> nodesToRemove = new List<HardwareNode>();
      foreach (Node node in root.Nodes) {
        HardwareNode hardwareNode = node as HardwareNode;
        if (hardwareNode != null && hardwareNode.Hardware == hardware)
          nodesToRemove.Add(hardwareNode);
      }
      foreach (HardwareNode hardwareNode in nodesToRemove) {
        root.Nodes.Remove(hardwareNode);
      }
    }

    private void nodeTextBoxText_DrawText(object sender, DrawEventArgs e) {       
      treeStyle?.StyleText(sender, e);
      Node node = e.Node.Tag as Node;
      if (node != null) {
        if (!node.IsVisible) {
          e.TextColor = uiTheme != null ? uiTheme.TextTertiary : Color.DarkGray;
        }
      }
    }

    private void nodeTextBoxText_EditorShowing(object sender,
      CancelEventArgs e) 
    {
      e.Cancel = !(treeView.CurrentNode != null &&
        (treeView.CurrentNode.Tag is SensorNode || 
         treeView.CurrentNode.Tag is HardwareNode));
    }

    private void nodeCheckBox_IsVisibleValueNeeded(object sender, 
      NodeControlValueEventArgs e) {
      SensorNode node = e.Node.Tag as SensorNode;
      // The plot checkboxes belonged to the retired plot window.
      e.Value = false;
    }

    private void exitClick(object sender, EventArgs e) {
      Close();
    }

    private int delayCount = 0;
    private void timer_Tick(object sender, EventArgs e) {
      // Sensors are polled on a background thread; see StartSensorPolling.
      // This timer is no longer started.
    }

    /// <summary>
    /// Settings live under %LOCALAPPDATA%. They used to be written next to
    /// the executable, which inside Program Files only worked because the
    /// process ran elevated, and left the file owned by the elevated token.
    /// An existing file beside the executable is migrated once, so upgrading
    /// users keep their configuration.
    /// </summary>
    internal static string GetConfigurationPath() {
      string directory = Hardware.Maintenance.AppDataPaths.Root;
      string path = Path.Combine(directory, "OpenHardwareMonitor.config");
      try {
        Directory.CreateDirectory(directory);
        if (!File.Exists(path)) {
          // Versions before 0.12 kept it next to the program, which was
          // called OpenHardwareMonitor.exe then.
          string legacy = Path.Combine(Path.GetDirectoryName(Application.ExecutablePath) ?? "",
            "OpenHardwareMonitor.config");
          if (File.Exists(legacy)) {
            Hardware.Maintenance.DataPathGuard.Check(path);
            File.Copy(legacy, path);
          }
        }
      } catch (IOException) {
      } catch (UnauthorizedAccessException) {
      }
      return path;
    }

    private void SaveConfiguration() {
      if (settings == null)
        return;

      foreach (TreeColumn column in treeView.Columns)
        settings.SetValue("treeView.Columns." + column.Header + ".Width",
          column.Width);

      if (server != null) {
        this.settings.SetValue("listenerPort", server.ListenerPort);
      }

      string fileName = GetConfigurationPath();
      try {
        settings.Save(fileName);
      } catch (UnauthorizedAccessException) {
        ModernMessage.Show(this, Tr("Settings not saved"), TrF("Access to {0} is denied, so the " +
          "current settings could not be saved.", fileName), Tr("Not saved"), Severity.Hot);
      } catch (IOException) {
        ModernMessage.Show(this, Tr("Settings not saved"), TrF("{0} cannot be written, so the current " +
          "settings could not be saved.", fileName), Tr("Not saved"), Severity.Hot);
      }
    }

    private void MainForm_Load(object sender, EventArgs e) {
      Rectangle newBounds = new Rectangle {
        X = settings.GetValue("mainForm.Location.X", Location.X),
        Y = settings.GetValue("mainForm.Location.Y", Location.Y),
        Width = settings.GetValue("mainForm.Width",
          DpiHelper.LogicalToDeviceUnits(1120)),
        Height = settings.GetValue("mainForm.Height",
          DpiHelper.LogicalToDeviceUnits(780))
      };

      Rectangle fullWorkingArea = new Rectangle(int.MaxValue, int.MaxValue,
        int.MinValue, int.MinValue);

      foreach (Screen screen in Screen.AllScreens)
        fullWorkingArea = Rectangle.Union(fullWorkingArea, screen.Bounds);

      Rectangle intersection = Rectangle.Intersect(fullWorkingArea, newBounds);
      if (intersection.Width < 20 || intersection.Height < 20 ||
        !settings.Contains("mainForm.Location.X")
      ) {
        newBounds.X = (Screen.PrimaryScreen.WorkingArea.Width / 2) -
                      (newBounds.Width/2);

        newBounds.Y = (Screen.PrimaryScreen.WorkingArea.Height / 2) -
                      (newBounds.Height / 2);
      }

      // Read before the bounds are set: moving the window raises Move, whose
      // handler saves "not maximized" for a normal window, and the window
      // then never came back maximized.
      bool maximized = settings.GetValue("mainForm.Maximized", false);
      restoringBounds = true;
      try {
        ApplyMinimumSize(); // MainForm.Pages.cs
        this.Bounds = newBounds;
      } finally {
        restoringBounds = false;
      }
      if (maximized) {
        if (WindowState == FormWindowState.Normal)
          WindowState = FormWindowState.Maximized;
        else
          maximizeWhenRestored = true;   // started minimized to the taskbar
      }
    }

    /// <summary>
    /// The settings held a window position when they were loaded, so an
    /// earlier session ran. Showing the window saves a position, and asking
    /// afterwards took every first start for an update: no welcome, and an
    /// "Updated" notice on a fresh installation.
    /// </summary>
    private readonly bool usedBefore;

    // True while MainForm_Load places the window, so that placing it is not
    // taken for the user moving it.
    private bool restoringBounds;
    // The window was maximized when it last closed and has started
    // minimized: it is maximized when it is first brought back.
    private bool maximizeWhenRestored;
    
    private void MainForm_FormClosed(object sender, FormClosedEventArgs e) {
      Visible = false;      
      systemTray.IsMainIconEnabled = false;
      timer.Enabled = false;            
      StopSensorPolling();
      // Waits for the sensor thread if it is still opening the hardware.
      poller.RunLocked(() => {
        fanCurves.Release();
        computer.Close();
        fanSafety?.EndClean();
      });
      SaveConfiguration();
      if (runWebServer.Value)
          server.Quit();
      systemTray.Dispose();
    }

    private void aboutMenuItem_Click(object sender, EventArgs e) {
      using (AboutDialog dialog = new AboutDialog(uiTheme))
        dialog.ShowDialog(this);
    }

    private void treeView_Click(object sender, EventArgs e) {

      MouseEventArgs m = e as MouseEventArgs;
      if (m == null || m.Button != MouseButtons.Right)
        return;

      NodeControlInfo info = treeView.GetNodeControlInfoAt(
        new Point(m.X, m.Y)
      );
      treeView.SelectedNode = info.Node;
      ShowTreeContextMenu(info.Node, new Point(m.X, m.Y));
    }

    /// <summary>
    /// The menu key (or Shift+F10) opens the selected sensor's menu, as a
    /// right-click does, under its row.
    /// </summary>
    private bool ShowTreeContextMenuFromKeyboard() {
      TreeNodeAdv selected = treeView.SelectedNode;
      if (selected == null)
        return false;
      treeView.EnsureVisible(selected);
      int x = Math.Min(treeView.ClientSize.Width / 4, 200);
      for (int y = 0; y < treeView.ClientSize.Height; y += 2) {
        if (treeView.GetNodeAt(new Point(x, y)) == selected) {
          ShowTreeContextMenu(selected, new Point(x, y + Math.Max(4, treeView.RowHeight - 2)));
          return true;
        }
      }
      ShowTreeContextMenu(selected, new Point(x, 0));
      return true;
    }

    private void ShowTreeContextMenu(TreeNodeAdv treeNode, Point location) {
      if (treeNode != null) {
        SensorNode node = treeNode.Tag as SensorNode;
        if (node != null && node.Sensor != null) {
          treeContextMenu.Items.Clear();
          treeContextMenu.Items.Add(new ToolStripMenuItem(Tr("Show history"), null,
            delegate { ShowHistory(node.Sensor); }));
          treeContextMenu.Items.Add(new ToolStripSeparator());
          if (node.Sensor.Parameters.Length > 0) {
            ToolStripMenuItem item = new ToolStripMenuItem(Tr("Parameters…"));
            item.Click += delegate(object obj, EventArgs args) {
              ShowParameterForm(node.Sensor);
            };
            treeContextMenu.Items.Add(item);
          }
          if (nodeTextBoxText.EditEnabled) {
            ToolStripMenuItem item = new ToolStripMenuItem(Tr("Rename"));
            item.Click += delegate(object obj, EventArgs args) {
              nodeTextBoxText.BeginEdit();
            };
            treeContextMenu.Items.Add(item);
          }
          if (node.IsVisible) {
            ToolStripMenuItem item = new ToolStripMenuItem(Tr("Hide"));
            item.Click += delegate(object obj, EventArgs args) {
              node.IsVisible = false;
            };
            treeContextMenu.Items.Add(item);
          } else {
            ToolStripMenuItem item = new ToolStripMenuItem(Tr("Unhide"));
            item.Click += delegate(object obj, EventArgs args) {
              node.IsVisible = true;
            };
            treeContextMenu.Items.Add(item);
          }
          AddCustomizationMenuItems(treeContextMenu, node); // MainForm.SensorCustomization.cs
          treeContextMenu.Items.Add(new ToolStripSeparator());
          {
            ToolStripMenuItem item = new ToolStripMenuItem(Tr("Show in tray"));
            item.Checked = systemTray.Contains(node.Sensor);
            item.Click += delegate(object obj, EventArgs args) {
              if (item.Checked)
                systemTray.Remove(node.Sensor);
              else
                systemTray.Add(node.Sensor, true);
            };
            treeContextMenu.Items.Add(item);
          }
          AddWidgetMenuItems(treeContextMenu, node.Sensor); // MainForm.Widgets.cs
          AddIntegrationMenuItems(treeContextMenu, node.Sensor); // MainForm.Integrations.cs
          if (node.Sensor.Control != null) {
            treeContextMenu.Items.Add(new ToolStripSeparator());
            IControl control = node.Sensor.Control;
            ToolStripMenuItem controlItem = new ToolStripMenuItem(Tr("Control"));
            ToolStripMenuItem defaultItem = new ToolStripMenuItem(Tr("Default"));
            defaultItem.Checked = control.ControlMode == ControlMode.Default;
            controlItem.DropDownItems.Add(defaultItem);
            defaultItem.Click += delegate(object obj, EventArgs args) {
              poller.RunLocked(() => {
                fanCurves.RemoveCurve(node.Sensor);
                control.SetDefault();
              });
            };
            ToolStripMenuItem manualItem = new ToolStripMenuItem(Tr("Manual"));
            controlItem.DropDownItems.Add(manualItem);
            manualItem.Checked = control.ControlMode == ControlMode.Software;
            for (int i = 0; i <= 100; i += 5) {
              if (i <= control.MaxSoftwareValue &&
                  i >= control.MinSoftwareValue) {
                ToolStripMenuItem item = new ToolStripMenuItem(i + " %");
                manualItem.DropDownItems.Add(item);
                item.Checked = control.ControlMode == ControlMode.Software &&
                  Math.Round(control.SoftwareValue) == i;
                int softwareValue = i;
                item.Click += delegate(object obj, EventArgs args) {
                  poller.RunLocked(() => {
                    fanCurves.RemoveCurve(node.Sensor);
                    control.SetSoftware(fanCurves.LimitDuty(node.Sensor, softwareValue, false));
                  });
                };
              }
            }
            ToolStripMenuItem curveItem = new ToolStripMenuItem(Tr("Curve…"));
            curveItem.Checked = fanCurves.HasCurve(node.Sensor);
            curveItem.Click += delegate(object obj, EventArgs args) {
              ShowFanCurveForm(node.Sensor);
            };
            controlItem.DropDownItems.Add(new ToolStripSeparator());
            controlItem.DropDownItems.Add(curveItem);
            // Unverified hardware without the user's consent: nothing would be written.
            if (FanControlSettings.IsExperimental(control) && !FanControlSettings.ExperimentalAllowed(settings)) {
              manualItem.Enabled = false;
              curveItem.Enabled = false;
              controlItem.DropDownItems.Add(new ToolStripMenuItem(
                Tr("Not checked on this hardware yet. Allow experimental fan control in Settings to change it.")) {
                Enabled = false
              });
            }
            treeContextMenu.Items.Add(controlItem);
          }

          treeContextMenu.Show(treeView, location);
        }

        HardwareNode hardwareNode = treeNode.Tag as HardwareNode;
        if (hardwareNode != null && hardwareNode.Hardware != null) {
          treeContextMenu.Items.Clear();

          if (nodeTextBoxText.EditEnabled) {
            ToolStripMenuItem item = new ToolStripMenuItem(Tr("Rename"));
            item.Click += delegate(object obj, EventArgs args) {
              nodeTextBoxText.BeginEdit();
            };
            treeContextMenu.Items.Add(item);
          }

          treeContextMenu.Show(treeView, location);
        }
      }
    }

    private void saveReportMenuItem_Click(object sender, EventArgs e) {
      // The report opens for reading first; saving and copying are there.
      ShowReport();
    }

    private void SysTrayHideShow() {
      Visible = !Visible;
      if (Visible)
        Activate();    
    }

    protected override void WndProc(ref Message m) {
      // A device arrived or left (a USB drive, a network adapter): the
      // sensor thread looks for drives and adapters again.
      const int WM_DEVICECHANGE = 0x0219;
      if (m.Msg == WM_DEVICECHANGE) {
        long what = m.WParam.ToInt64();
        if (what == 0x0007 || what == 0x8000 || what == 0x8004)   // nodes changed, arrival, removal
          RequestDeviceRescan();
      }
      // While the window is dragged or resized, hold animations so nothing
      // competes with the move; they land where they belong afterwards.
      const int WM_ENTERSIZEMOVE = 0x0231;
      const int WM_EXITSIZEMOVE = 0x0232;
      if (m.Msg == WM_ENTERSIZEMOVE)
        Modern.Animator.Paused = true;
      else if (m.Msg == WM_EXITSIZEMOVE)
        Modern.Animator.Paused = false;

      const int WM_SYSCOMMAND = 0x112;
      const int SC_MINIMIZE = 0xF020;
      const int SC_CLOSE = 0xF060;

      if (minimizeToTray.Value && 
        m.Msg == WM_SYSCOMMAND && (m.WParam.ToInt64() & 0xFFF0) == SC_MINIMIZE) {
        SysTrayHideShow();
      } else if (minimizeOnClose.Value &&
        m.Msg == WM_SYSCOMMAND && (m.WParam.ToInt64() & 0xFFF0) == SC_CLOSE) {
        /*
         * Apparently the user wants to minimize rather than close
         * Now we still need to check if we're going to the tray or not
         * 
         * Note: the correct way to do this would be to send out SC_MINIMIZE,
         * but since the code here is so simple,
         * that would just be a waste of time.
         */
        if (minimizeToTray.Value)
          SysTrayHideShow();
        else
          WindowState = FormWindowState.Minimized;
      } else {      
        base.WndProc(ref m);
      }
    }

    private void hideShowClick(object sender, EventArgs e) {
      SysTrayHideShow();
    }

    private void ShowFanCurveForm(ISensor controlSensor) {
      IFanControlHost host = this;
      using (FanCurveDialog form = new FanCurveDialog(uiTheme, controlSensor,
        fanCurves.GetCurve(controlSensor), host.CreateDefaultCurve(controlSensor),
        host.GetTemperatureSensors, FindSensorName)) {
        if (form.ShowDialog(this) != DialogResult.OK)
          return;
        if (form.Curve != null) {
          fanCurves.SetCurve(controlSensor, form.Curve);
        } else if (fanCurves.HasCurve(controlSensor)) {
          fanCurves.RemoveCurve(controlSensor);
          poller.RunLocked(() => controlSensor.Control?.SetDefault());
        }
      }
    }

    private void ShowParameterForm(ISensor sensor) {
      using (ParametersDialog dialog = new ParametersDialog(uiTheme, sensor,
        apply => poller.RunLocked(apply)))
        dialog.ShowDialog(this);
    }

    private void treeView_NodeMouseDoubleClick(object sender, 
      TreeNodeAdvMouseEventArgs e) {
      // Parameters remain in the context menu.
      SensorNode node = e.Node.Tag as SensorNode;
      if (node != null && node.Sensor != null)
        ShowHistory(node.Sensor);
    }

    private void celsiusMenuItem_Click(object sender, EventArgs e) {
      celsiusMenuItem.Checked = true;
      fahrenheitMenuItem.Checked = false;
      unitManager.TemperatureUnit = TemperatureUnit.Celsius;
    }

    private void fahrenheitMenuItem_Click(object sender, EventArgs e) {
      celsiusMenuItem.Checked = false;
      fahrenheitMenuItem.Checked = true;
      unitManager.TemperatureUnit = TemperatureUnit.Fahrenheit;
    }

    private void sumbitReportMenuItem_Click(object sender, EventArgs e)
    {
      ShowReport();
    }

    private void ShowReport() {
      // Meant for bug reports and forums: the raw SMBIOS table comes without
      // serial numbers, and names, paths and addresses are replaced.
      string report = OpenHardwareMonitor.Hardware.Maintenance.PrivacyFilter.Current.ScrubLines(
        poller.RunLocked(() => computer.GetReport()));
      using (ReportDialog dialog = new ReportDialog(uiTheme, report))
        dialog.ShowDialog(this);
    }

    /// <summary>
    /// Menu bar "Export for AI", File > Export Diagnostics and the tray item.
    /// Runs on the UI thread, which owns the sensor tree.
    /// </summary>
    private void exportDiagnosticsMenuItem_Click(object sender, EventArgs e) {
      DiagnosticsExport.Run(Visible ? this : null, computer, poller.Sync,
        alerts.GetRecentAlerts());
    }

    private void resetMinMaxMenuItem_Click(object sender, EventArgs e) {
      poller.RunLocked(() => computer.Accept(new SensorVisitor(
        delegate(ISensor sensor) {
          sensor.ResetMin();
          sensor.ResetMax();
          sensor.ResetAverage();
        })));
    }

    private void MainForm_MoveOrResize(object sender, EventArgs e) {
      if (restoringBounds)
        return;
      if (maximizeWhenRestored && WindowState == FormWindowState.Normal) {
        maximizeWhenRestored = false;
        // Not from inside the move itself.
        BeginInvoke((Action)(() => {
          if (!IsDisposed && WindowState == FormWindowState.Normal)
            WindowState = FormWindowState.Maximized;
        }));
        return;
      }
      // Only the normal bounds: saving the maximized ones brought the window
      // back as an oversized normal window hanging 8 pixels off the screen.
      if (WindowState == FormWindowState.Normal) {
        settings.SetValue("mainForm.Location.X", Bounds.X);
        settings.SetValue("mainForm.Location.Y", Bounds.Y);
        settings.SetValue("mainForm.Width", Bounds.Width);
        settings.SetValue("mainForm.Height", Bounds.Height);
      }
      if (WindowState != FormWindowState.Minimized)
        settings.SetValue("mainForm.Maximized", WindowState == FormWindowState.Maximized);
    }

    private void resetClick(object sender, EventArgs e) {
      // disable the fallback MainIcon during reset, otherwise icon visibility
      // might be lost 
      systemTray.IsMainIconEnabled = false;
      poller.RunLocked(() => computer.Reset());
      // restore the MainIcon setting
      systemTray.IsMainIconEnabled = minimizeToTray.Value;
    }

    private void treeView_MouseMove(object sender, MouseEventArgs e) {
      selectionDragging = selectionDragging &
        (e.Button & (MouseButtons.Left | MouseButtons.Right)) > 0; 

      if (selectionDragging)
        treeView.SelectedNode = treeView.GetNodeAt(e.Location);     
    }

    private void treeView_MouseDown(object sender, MouseEventArgs e) {
      selectionDragging = true;
    }

    private void treeView_MouseUp(object sender, MouseEventArgs e) {
      selectionDragging = false;
    }

    private void serverPortMenuItem_Click(object sender, EventArgs e) {
      using (WebServerDialog dialog = new WebServerDialog(uiTheme, server))
        dialog.ShowDialog(this);
    }

    public HttpServer Server {
      get { return server; }
    }

    /// <summary>
    /// True when a T-Balancer (identifier /bigng/) or Heatmaster was found
    /// on this PC before: its sensors keep settings under those prefixes.
    /// </summary>
    internal static bool ExternalFanControllerSeenBefore(PersistentSettings settings) {
      foreach (string name in settings.GetNames())
        if (name.StartsWith("/bigng/", StringComparison.Ordinal) ||
            name.StartsWith("/heatmaster/", StringComparison.Ordinal))
          return true;
      return false;
    }

  }
}
