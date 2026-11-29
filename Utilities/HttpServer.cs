/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2012 Prince Samuel <prince.samuel@gmail.com>
  Copyright (C) 2012-2013 Michael Möller <mmoeller@openhardwaremonitor.org>
  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using OpenHardwareMonitor.GUI;
using OpenHardwareMonitor.Hardware;
using OpenHardwareMonitor.Hardware.Diagnostics;
using OpenHardwareMonitor.Hardware.Energy;
using OpenHardwareMonitor.Hardware.Health;
using OpenHardwareMonitor.Hardware.Integrations;
using OpenHardwareMonitor.Hardware.Maintenance;

namespace OpenHardwareMonitor.Utilities {

  /// <summary>
  /// The embedded web server: the dashboard, a JSON API, and the legacy
  /// data.json that third-party integrations consume.
  ///
  /// Changes from the 2012 original, which was reachable by anyone on the
  /// network and injectable:
  ///  - Binds to localhost by default. It used to bind http://+:port/, every
  ///    interface, from an elevated process, with no authentication at all.
  ///  - Remote connections are opt-in and need an access token.
  ///  - JSON is written with Utf8JsonWriter. It used to be string
  ///    concatenation with no escaping, and sensor names are user-editable, so
  ///    a renamed sensor could break the payload or inject script into the
  ///    page that rendered it.
  ///  - Only a fixed set of embedded files is served, under a strict
  ///    Content-Security-Policy. An unused helper that read arbitrary paths
  ///    from disk was removed.
  ///  - The sensor tree belongs to the UI thread. Snapshots used to be read
  ///    from the listener thread while the update timer mutated the tree;
  ///    they are now marshalled onto the UI thread.
  /// </summary>
  public class HttpServer {

    private const string RemoteSetting = "webServer.allowRemote";
    private const string TokenSetting = "webServer.accessToken";
    private const string PrometheusSetting = "webServer.prometheus";

    // Shorter than the join in StopHTTPListener, so a request waiting on the
    // UI thread while that thread is shutting the server down gives up first
    // instead of deadlocking.
    private static readonly TimeSpan SnapshotTimeout = TimeSpan.FromSeconds(1);
    // A diagnostics capture also builds the full text report, which queries
    // drives, so it gets longer - but still less than StopTimeout.
    private static readonly TimeSpan DiagnosticsTimeout = TimeSpan.FromSeconds(1.5);
    private static readonly TimeSpan StopTimeout = TimeSpan.FromSeconds(2);

    // Snapshots waiting for or running on the UI thread; more get 503.
    private const int MaxQueuedSnapshots = 8;
    private int queuedSnapshots;

    private const string ContentSecurityPolicy =
      "default-src 'self'; img-src 'self'; style-src 'self'; " +
      "script-src 'self'; connect-src 'self'; base-uri 'none'; " +
      "form-action 'none'; frame-ancestors 'none'";

    private static readonly string[] WebFiles = {
      "index.html", "app.js", "app.css", "images/transparent.png", "images/mark.png"
    };

    private readonly object sync = new object();
    private readonly Node root;
    private readonly Computer computer;
    private readonly ISynchronizeInvoke uiThread;

    /// <summary>
    /// Held while capturing diagnostics, which reads hardware. The
    /// application sets it to the sensor thread's lock.
    /// </summary>
    public object? HardwareLock { get; set; }

    /// <summary>
    /// Cooling health for GET /api/v1/cooling and the diagnostics; null
    /// answers that endpoint with 404. Set by the application.
    /// </summary>
    public CoolingHealthService? CoolingHealth { get; set; }

    /// <summary>
    /// Power and energy for GET /api/v1/energy, the diagnostics and two
    /// Prometheus metrics; null answers that endpoint with 404. Set by the application.
    /// </summary>
    public EnergyService? Energy { get; set; }
    /// <summary>Network data usage for GET /api/v1/network-usage; null answers 404. Set by the application.</summary>
    public Hardware.Network.NetworkUsageService? NetworkUsage { get; set; }

    /// <summary>The drive wear forecast and throttling log for the diagnostics; set by the application.</summary>
    public DriveWearService? DriveWear { get; set; }

    /// <inheritdoc cref="DriveWear"/>
    public ThrottleLogService? Throttling { get; set; }

    /// <summary>Stress tests and benchmarks for GET /api/v1/stress; null answers 404. Set by the application.</summary>
    public Hardware.Stress.StressService? Stress { get; set; }
    private readonly PersistentSettings settings;
    private readonly Dictionary<string, string> resources;
    private readonly string accessToken;

    private HttpListener? listener;
    private Thread? listenerThread;
    private int listenerPort;
    private bool allowRemoteConnections;
    private volatile bool prometheusEnabled;

    public HttpServer(Node root, Computer computer, ISynchronizeInvoke uiThread,
      PersistentSettings settings) {
      this.root = root;
      this.computer = computer;
      this.uiThread = uiThread;
      this.settings = settings;

      listenerPort = settings.GetValue("listenerPort", 8085);
      allowRemoteConnections = settings.GetValue(RemoteSetting, false);
      prometheusEnabled = settings.GetValue(PrometheusSetting, false);

      string token = settings.GetValue(TokenSetting, "");
      if (token.Length < 32) {
        token = Convert.ToHexString(RandomNumberGenerator.GetBytes(16))
          .ToLowerInvariant();
        settings.SetValue(TokenSetting, token);
      }
      accessToken = token;

      resources = IndexResources();
    }

    public bool PlatformNotSupported {
      get { return !HttpListener.IsSupported; }
    }

    public bool IsListening {
      get {
        lock (sync)
          return listener != null && listener.IsListening;
      }
    }

    /// <summary>Why the last start attempt failed, for display.</summary>
    public string? LastError { get; private set; }

    public int ListenerPort {
      get { return listenerPort; }
      set { listenerPort = value; }
    }

    /// <summary>
    /// Whether devices other than this computer may connect. Restarts the
    /// listener if it is running; check <see cref="IsListening"/> and
    /// <see cref="LastError"/> afterwards.
    /// </summary>
    public bool AllowRemoteConnections {
      get { return allowRemoteConnections; }
      set {
        if (allowRemoteConnections == value)
          return;
        allowRemoteConnections = value;
        settings.SetValue(RemoteSetting, value);
        if (IsListening) {
          StopHTTPListener();
          StartHTTPListener();
        }
      }
    }

    /// <summary>
    /// Whether GET /metrics serves Prometheus metrics. Off by default; the
    /// endpoint answers 404 until it is turned on. It follows the same access
    /// rules as the API: this PC only, or the token from other devices.
    /// </summary>
    public bool PrometheusEnabled {
      get { return prometheusEnabled; }
      set {
        prometheusEnabled = value;
        settings.SetValue(PrometheusSetting, value);
      }
    }

    public string GetUrl(string host, int port, bool includeToken) {
      string url = "http://" + host + ":" +
        port.ToString(CultureInfo.InvariantCulture) + "/";
      return includeToken ? url + "?token=" + accessToken : url;
    }

    public bool StartHTTPListener() {
      if (PlatformNotSupported) {
        LastError = "HTTP listening is not supported on this system.";
        return false;
      }

      lock (sync) {
        if (listener != null && listener.IsListening)
          return true;

        // A fresh listener each time: one whose Start failed cannot be reused.
        HttpListener candidate = new HttpListener();
        candidate.IgnoreWriteExceptions = true;
        candidate.Prefixes.Add(allowRemoteConnections
          ? "http://+:" + listenerPort.ToString(CultureInfo.InvariantCulture) + "/"
          : GetUrl("localhost", listenerPort, false));

        try {
          candidate.Start();
        } catch (HttpListenerException ex) {
          try { candidate.Close(); } catch (Exception) { }
          LastError = DescribeStartFailure(ex);
          ApplicationLog.Warning("The web server could not start: " + LastError);
          return false;
        }

        LastError = null;
        listener = candidate;
        listenerThread = new Thread(() => HandleRequests(candidate)) {
          IsBackground = true,
          Name = "HTTP listener"
        };
        listenerThread.Start();
        return true;
      }
    }

    private string DescribeStartFailure(HttpListenerException ex) {
      const int ErrorAccessDenied = 5;
      const int ErrorSharingViolation = 32;
      const int ErrorAlreadyExists = 183;

      switch (ex.ErrorCode) {
        case ErrorAccessDenied:
          return allowRemoteConnections
            ? "Listening on the network requires running Open Hardware Monitor " +
              "as administrator. Turn off Allow Remote Connections to serve " +
              "this computer only, which needs no special rights."
            : "Access to the port was denied.";
        case ErrorSharingViolation:
        case ErrorAlreadyExists:
          return "Port " + listenerPort.ToString(CultureInfo.InvariantCulture) +
            " is already in use by another program.";
        default:
          return ex.Message;
      }
    }

    public bool StopHTTPListener() {
      HttpListener? current;
      Thread? thread;
      lock (sync) {
        current = listener;
        thread = listenerThread;
        listener = null;
        listenerThread = null;
      }

      // This used to call Thread.Abort, which throws on .NET 5 and later.
      // Closing the listener completes the pending BeginGetContext, and the
      // request loop exits once IsListening goes false.
      if (current != null) {
        try {
          current.Close();
        } catch (ObjectDisposedException) {
        }
      }
      if (thread != null && thread != Thread.CurrentThread)
        thread.Join(StopTimeout);
      return true;
    }

    public void Quit() {
      StopHTTPListener();
    }

    private void HandleRequests(HttpListener active) {
      while (active.IsListening) {
        try {
          IAsyncResult pending = active.BeginGetContext(ListenerCallback, active);
          pending.AsyncWaitHandle.WaitOne();
        } catch (Exception ex) when (ex is HttpListenerException ||
          ex is ObjectDisposedException || ex is InvalidOperationException) {
          break;
        }
      }
    }

    private void ListenerCallback(IAsyncResult result) {
      HttpListener? active = result.AsyncState as HttpListener;
      if (active == null || !active.IsListening)
        return;

      HttpListenerContext context;
      try {
        context = active.EndGetContext(result);
      } catch (Exception) {
        return;
      }

      try {
        HandleContext(context);
      } catch (Exception) {
        try {
          context.Response.Abort();
        } catch (Exception) {
        }
      }
    }

    private void HandleContext(HttpListenerContext context) {
      HttpListenerRequest request = context.Request;
      HttpListenerResponse response = context.Response;

      response.AddHeader("X-Content-Type-Options", "nosniff");
      response.AddHeader("Referrer-Policy", "no-referrer");
      response.AddHeader("X-Frame-Options", "DENY");

      bool headOnly = request.HttpMethod == "HEAD";

      // HttpListener leaves Url null for a request line it cannot turn into a
      // URI. Reject that as malformed up front; otherwise the authorization
      // check below would see no loopback URL and treat a local client as
      // remote.
      if (request.Url == null) {
        SendText(response, 400, "Bad request.", headOnly);
        return;
      }

      if (request.HttpMethod != "GET" && !headOnly) {
        response.AddHeader("Allow", "GET, HEAD");
        SendText(response, 405, "Method not allowed.", headOnly);
        return;
      }

      switch (Authorize(request)) {
        case Access.RemoteDisabled:
          SendText(response, 403, "Remote connections are disabled.", headOnly);
          return;
        case Access.TokenRequired:
          SendText(response, 401, "An access token is required.", headOnly);
          return;
      }

      string path = Uri.UnescapeDataString(request.Url?.AbsolutePath ?? "/")
        .TrimStart('/');

      switch (path) {
        case "api/v1/sensors":
          SendJson(response, BuildSensorsDocument, headOnly);
          return;
        case "data.json":
          SendJson(response, BuildLegacyDocument, headOnly);
          return;
        case "api/v1/cooling":
          SendCooling(response, headOnly);
          return;
        case "api/v1/energy":
          SendEnergy(response, headOnly);
          return;
        case "api/v1/network-usage":
          SendNetworkUsage(response, headOnly);
          return;
        case "api/v1/stress":
          SendStress(response, headOnly);
          return;
        case "api/v1/diagnostics":
          SendDiagnostics(response, false, headOnly);
          return;
        case "api/v1/diagnostics.md":
          SendDiagnostics(response, true, headOnly);
          return;
        case "metrics":
          if (!prometheusEnabled)
            break;
          SendMetrics(response, headOnly);
          return;
      }

      if (resources.TryGetValue(path, out string? resourceName)) {
        SendResource(response, resourceName, path, headOnly);
        return;
      }

      SendText(response, 404, "Not found.", headOnly);
    }

    private enum Access {
      Granted,
      RemoteDisabled,
      TokenRequired
    }

    private Access Authorize(HttpListenerRequest request) {
      // Local means both a loopback peer AND a loopback Host header. Checking
      // the peer alone is not enough in remote mode: with DNS rebinding, a web
      // page the user visits can make their own browser send requests from
      // this machine under an attacker's host name.
      bool local = request.IsLocal && request.Url != null && request.Url.IsLoopback;
      if (local)
        return Access.Granted;

      if (!allowRemoteConnections)
        return Access.RemoteDisabled;

      string? supplied = request.QueryString["token"];
      if (supplied == null) {
        string? authorization = request.Headers["Authorization"];
        if (authorization != null &&
          authorization.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
          supplied = authorization.Substring(7).Trim();
      }

      if (supplied != null && CryptographicOperations.FixedTimeEquals(
        Encoding.UTF8.GetBytes(supplied), Encoding.UTF8.GetBytes(accessToken)))
        return Access.Granted;

      return Access.TokenRequired;
    }

    // ---- snapshots ------------------------------------------------------------

    private T? OnUiThread<T>(Func<T> build, TimeSpan timeout) where T : class {
      if (!uiThread.InvokeRequired)
        return build();

      // A snapshot that timed out still runs on the UI thread later. Without
      // a cap, a client (or a web page in the user's browser, which may send
      // requests to localhost) asking faster than the UI thread answers
      // would queue unbounded work there and freeze the window.
      if (Interlocked.Increment(ref queuedSnapshots) > MaxQueuedSnapshots) {
        Interlocked.Decrement(ref queuedSnapshots);
        return null;
      }
      Func<T> counted = () => {
        try {
          return build();
        } finally {
          Interlocked.Decrement(ref queuedSnapshots);
        }
      };

      IAsyncResult pending;
      try {
        pending = uiThread.BeginInvoke(counted, null);
      } catch (Exception ex) when (ex is InvalidOperationException ||
        ex is ObjectDisposedException) {
        Interlocked.Decrement(ref queuedSnapshots);
        return null;   // the form is closing
      }

      if (!pending.AsyncWaitHandle.WaitOne(timeout))
        return null;

      try {
        return uiThread.EndInvoke(pending) as T;
      } catch (Exception) {
        return null;
      }
    }

    /// <summary>
    /// /api/v1/sensors: a flat list of hardware, each with its sensors, as
    /// plain numbers in canonical units. This is the format to integrate with.
    /// </summary>
    private byte[] BuildSensorsDocument() {
      using (MemoryStream stream = new MemoryStream())
      using (Utf8JsonWriter w = new Utf8JsonWriter(stream)) {
        w.WriteStartObject();
        w.WriteNumber("apiVersion", 1);
        w.WriteString("application", "Open Hardware Monitor");
        w.WriteString("version", GetVersion());
        w.WriteString("machine", Environment.MachineName);
        w.WriteString("timestamp", DateTimeOffset.UtcNow);
        w.WriteString("accessTier", HardwareAccess.Tier.ToString());
        string? note = HardwareAccess.UnavailableReason;
        if (note != null)
          w.WriteString("accessNote", note);
        else
          w.WriteNull("accessNote");

        w.WriteStartArray("hardware");
        foreach (IHardware hardware in computer.Hardware)
          WriteHardware(w, hardware);
        w.WriteEndArray();

        w.WriteEndObject();
        w.Flush();
        return stream.ToArray();
      }
    }

    private static void WriteHardware(Utf8JsonWriter w, IHardware hardware) {
      w.WriteStartObject();
      w.WriteString("id", hardware.Identifier.ToString());
      w.WriteString("name", hardware.Name);
      w.WriteString("type", hardware.HardwareType.ToString());
      if (hardware.Parent != null)
        w.WriteString("parentId", hardware.Parent.Identifier.ToString());
      else
        w.WriteNull("parentId");

      w.WriteStartArray("sensors");
      foreach (ISensor sensor in hardware.Sensors) {
        w.WriteStartObject();
        w.WriteString("id", sensor.Identifier.ToString());
        w.WriteString("name", sensor.Name);
        w.WriteString("type", sensor.SensorType.ToString());
        w.WriteNumber("index", sensor.Index);
        w.WriteString("unit", GetUnit(sensor.SensorType));
        WriteReading(w, "value", sensor.Value);
        WriteReading(w, "min", sensor.Min);
        WriteReading(w, "max", sensor.Max);
        WriteReading(w, "average", sensor.Average);
        // Where the reading comes from and what looks wrong with it; the
        // original name when the user renamed the sensor; the correction.
        w.WriteString("source", Hardware.Integrations.SensorSample.SourceLabel(sensor.Source));
        string? detail = sensor.SourceDetail;
        if (detail != null)
          w.WriteString("sourceDetail", detail);
        SensorQuality quality = sensor.Quality;
        w.WriteString("quality", Hardware.Integrations.SensorSample.QualityLabel(quality));
        if (quality != SensorQuality.Good)
          w.WriteString("qualityReason", sensor.QualityReason);
        if (sensor.DefaultName != sensor.Name)
          w.WriteString("originalName", sensor.DefaultName);
        SensorCorrection correction = sensor.Correction;
        if (!correction.IsNone) {
          w.WriteStartObject("correction");
          w.WriteNumber("multiplier", correction.Multiplier);
          w.WriteNumber("offset", correction.Offset);
          if (correction.CalibratedUtc.HasValue)
            w.WriteString("calibrated", correction.CalibratedUtc.Value);
          if (correction.Method != null)
            w.WriteString("method", correction.Method);
          w.WriteEndObject();
        }
        w.WriteEndObject();
      }
      w.WriteEndArray();
      w.WriteEndObject();

      foreach (IHardware subHardware in hardware.SubHardware)
        WriteHardware(w, subHardware);
    }

    private static void WriteReading(Utf8JsonWriter w, string name, float? value) {
      // Utf8JsonWriter rejects NaN and infinity, which JSON cannot represent.
      if (value.HasValue && float.IsFinite(value.Value))
        w.WriteNumber(name, Math.Round((double)value.Value, 3));
      else
        w.WriteNull(name);
    }

    /// <summary>
    /// Canonical unit per sensor type. These match what the desktop tree shows,
    /// except that temperatures are always Celsius here.
    /// </summary>
    private static string GetUnit(SensorType type) {
      switch (type) {
        case SensorType.Voltage: return "V";
        case SensorType.Clock: return "MHz";
        case SensorType.Temperature: return "°C";
        case SensorType.Load: return "%";
        case SensorType.Fan: return "RPM";
        case SensorType.Flow: return "L/h";
        case SensorType.Control: return "%";
        case SensorType.Level: return "%";
        case SensorType.Power: return "W";
        case SensorType.Data: return "GB";
        case SensorType.SmallData: return "MB";
        case SensorType.Throughput: return "MB/s";
        default: return SensorTypeInfo.Unit(type);
      }
    }

    private static string GetVersion() {
      Assembly assembly = typeof(HttpServer).Assembly;
      AssemblyInformationalVersionAttribute? informational =
        assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>();
      return informational?.InformationalVersion ??
        assembly.GetName().Version?.ToString() ?? "";
    }

    /// <summary>
    /// data.json, byte-for-byte the same shape as before - field names, order
    /// and preformatted strings - because Rainmeter skins, Home Assistant
    /// integrations and scripts parse it. It is now correctly escaped.
    /// </summary>
    private byte[] BuildLegacyDocument() {
      using (MemoryStream stream = new MemoryStream())
      using (Utf8JsonWriter w = new Utf8JsonWriter(stream)) {
        w.WriteStartObject();
        w.WriteNumber("id", 0);
        w.WriteString("Text", "Sensor");
        w.WriteStartArray("Children");
        int nextId = 1;
        WriteLegacyNode(w, root, ref nextId);
        w.WriteEndArray();
        w.WriteString("Min", "Min");
        w.WriteString("Value", "Value");
        w.WriteString("Max", "Max");
        w.WriteString("ImageURL", "");
        w.WriteEndObject();
        w.Flush();
        return stream.ToArray();
      }
    }

    private static void WriteLegacyNode(Utf8JsonWriter w, Node node,
      ref int nextId) {
      w.WriteStartObject();
      w.WriteNumber("id", nextId++);
      w.WriteString("Text", node.Text);
      w.WriteStartArray("Children");
      foreach (Node child in node.Nodes)
        WriteLegacyNode(w, child, ref nextId);
      w.WriteEndArray();

      SensorNode? sensorNode = node as SensorNode;
      if (sensorNode != null) {
        w.WriteString("Min", sensorNode.Min);
        w.WriteString("Value", sensorNode.Value);
        w.WriteString("Max", sensorNode.Max);
        w.WriteString("ImageURL", "images/transparent.png");
      } else {
        w.WriteString("Min", "");
        w.WriteString("Value", "");
        w.WriteString("Max", "");
        HardwareNode? hardwareNode = node as HardwareNode;
        TypeNode? typeNode = node as TypeNode;
        string image = hardwareNode != null ? GetHardwareImageFile(hardwareNode)
          : typeNode != null ? GetTypeImageFile(typeNode)
          : "computer.png";
        w.WriteString("ImageURL", "images_icon/" + image);
      }

      w.WriteEndObject();
    }

    private static string GetHardwareImageFile(HardwareNode node) {
      switch (node.Hardware.HardwareType) {
        case HardwareType.CPU: return "cpu.png";
        case HardwareType.GpuNvidia: return "nvidia.png";
        case HardwareType.GpuAti: return "ati.png";
        case HardwareType.HDD: return "hdd.png";
        case HardwareType.Heatmaster: return "bigng.png";
        case HardwareType.Mainboard: return "mainboard.png";
        case HardwareType.SuperIO: return "chip.png";
        case HardwareType.TBalancer: return "bigng.png";
        case HardwareType.RAM: return "ram.png";
        default: return "cpu.png";
      }
    }

    private static string GetTypeImageFile(TypeNode node) {
      switch (node.SensorType) {
        case SensorType.Voltage: return "voltage.png";
        case SensorType.Clock: return "clock.png";
        case SensorType.Load: return "load.png";
        case SensorType.Temperature: return "temperature.png";
        case SensorType.Fan: return "fan.png";
        case SensorType.Flow: return "flow.png";
        case SensorType.Control: return "control.png";
        case SensorType.Level: return "level.png";
        case SensorType.Power: return "power.png";
        case SensorType.Data: return "data.png";
        case SensorType.SmallData: return "data.png";
        case SensorType.Throughput: return "throughput.png";
        case SensorType.Factor:
        case SensorType.Limit: return "factor.png";
        default: return "power.png";
      }
    }

    // ---- files ----------------------------------------------------------------

    /// <summary>
    /// Maps request paths to embedded resources. Only these paths can ever be
    /// served; nothing is looked up from the request itself.
    /// </summary>
    private static Dictionary<string, string> IndexResources() {
      Dictionary<string, string> map =
        new Dictionary<string, string>(StringComparer.Ordinal);
      HashSet<string> names = new HashSet<string>(
        typeof(HttpServer).Assembly.GetManifestResourceNames(),
        StringComparer.Ordinal);

      foreach (string file in WebFiles) {
        string resource = "OpenHardwareMonitor.Resources.Web." +
          file.Replace('/', '.');
        if (names.Contains(resource))
          map[file] = resource;
      }
      if (map.TryGetValue("index.html", out string? index))
        map[""] = index;

      // Hardware and sensor type icons, e.g. Resources/cpu.png, which the
      // legacy data.json refers to as images_icon/cpu.png.
      const string iconPrefix = "OpenHardwareMonitor.Resources.";
      foreach (string name in names) {
        if (!name.StartsWith(iconPrefix, StringComparison.Ordinal) ||
          !name.EndsWith(".png", StringComparison.Ordinal))
          continue;
        string file = name.Substring(iconPrefix.Length);
        if (file.IndexOf('.') != file.Length - 4)
          continue;   // nested resource such as Web.images.transparent.png
        map["images_icon/" + file] = name;
      }

      return map;
    }

    private static void SendResource(HttpListenerResponse response,
      string resourceName, string path, bool headOnly) {
      byte[] body;
      using (Stream? stream =
        typeof(HttpServer).Assembly.GetManifestResourceStream(resourceName)) {
        if (stream == null) {
          SendText(response, 404, "Not found.", headOnly);
          return;
        }
        using (MemoryStream memory = new MemoryStream()) {
          stream.CopyTo(memory);
          body = memory.ToArray();
        }
      }

      string extension = Path.GetExtension(path.Length == 0 ? "index.html" : path)
        .ToLowerInvariant();
      string contentType;
      switch (extension) {
        case ".html": contentType = "text/html; charset=utf-8"; break;
        case ".js": contentType = "text/javascript; charset=utf-8"; break;
        case ".css": contentType = "text/css; charset=utf-8"; break;
        case ".png": contentType = "image/png"; break;
        default: contentType = "application/octet-stream"; break;
      }

      if (extension == ".html")
        response.AddHeader("Content-Security-Policy", ContentSecurityPolicy);
      response.AddHeader("Cache-Control",
        extension == ".png" ? "public, max-age=86400" : "no-cache");

      Send(response, 200, contentType, body, headOnly);
    }

    private void SendJson(HttpListenerResponse response, Func<byte[]> build,
      bool headOnly) {
      byte[]? body = OnUiThread(build, SnapshotTimeout);
      if (body == null) {
        SendText(response, 503, "Sensor data is temporarily unavailable.",
          headOnly);
        return;
      }
      response.AddHeader("Cache-Control", "no-store");
      Send(response, 200, "application/json; charset=utf-8", body, headOnly);
    }

    /// <summary>
    /// /api/v1/diagnostics (JSON) and /api/v1/diagnostics.md (Markdown): the
    /// same snapshot as the desktop "Export for AI" command. Only the capture
    /// and its quick rule pass run on the UI thread; serialization works on
    /// the copy, on this thread.
    /// </summary>
    private T CaptureLocked<T>(Func<T> capture) {
      object? hardwareLock = HardwareLock;
      if (hardwareLock == null)
        return capture();
      lock (hardwareLock)
        return capture();
    }

    private void SendDiagnostics(HttpListenerResponse response, bool markdown,
      bool headOnly) {
      DiagnosticSnapshot? snapshot = OnUiThread(
        () => CaptureLocked(() => DiagnosticSnapshot.Capture(computer, new DiagnosticCaptureOptions {
          ApplicationName = "Open Hardware Monitor",
          Cooling = CoolingHealth?.LatestReport,
          Energy = EnergyReportOrNull(),
          DriveWear = DriveWear?.LatestReport,
          Throttling = Throttling?.LatestReport,
          NetworkUsage = NetworkUsage?.LatestReport
        })), DiagnosticsTimeout);
      if (snapshot == null) {
        SendText(response, 503, "Sensor data is temporarily unavailable.",
          headOnly);
        return;
      }

      byte[] body;
      try {
        body = markdown
          ? Encoding.UTF8.GetBytes(DiagnosticMarkdownWriter.ToMarkdown(snapshot))
          : DiagnosticJsonWriter.ToUtf8Bytes(snapshot);
      } catch (Exception) {
        SendText(response, 500, "The diagnostics could not be generated.",
          headOnly);
        return;
      }

      response.AddHeader("Cache-Control", "no-store");
      Send(response, 200, markdown
        ? "text/markdown; charset=utf-8"
        : "application/json; charset=utf-8", body, headOnly);
    }

    /// <summary>
    /// /api/v1/cooling: what cooling health learned, with verdicts, findings
    /// and weekly trends. It reads only the engine's own copy of its data,
    /// so it runs on this thread; a report less than a minute old is reused,
    /// so a client polling fast costs nothing.
    /// </summary>
    private void SendCooling(HttpListenerResponse response, bool headOnly) {
      CoolingHealthService? health = CoolingHealth;
      if (health == null) {
        SendText(response, 404, "Cooling health is not available.", headOnly);
        return;
      }
      byte[] body;
      try {
        CoolingReport? report = health.LatestReport;
        if (report == null || (DateTime.UtcNow - report.GeneratedUtc).Duration() > TimeSpan.FromMinutes(1))
          report = health.Evaluate();
        body = CoolingFormat.ToUtf8Bytes(report);
      } catch (Exception) {
        SendText(response, 500, "The cooling report could not be generated.", headOnly);
        return;
      }
      response.AddHeader("Cache-Control", "no-store");
      Send(response, 200, "application/json; charset=utf-8", body, headOnly);
    }

    private EnergyReport? EnergyReportOrNull() {
      try {
        return Energy?.Report();
      } catch (Exception) {
        return null;
      }
    }

    /// <summary>
    /// /api/v1/energy: power now, energy and costs per hour, day and month,
    /// prices and typical figures. The engine keeps its own copy of its data
    /// and builds the report cheaply, so it runs on this thread.
    /// </summary>
    private void SendEnergy(HttpListenerResponse response, bool headOnly) {
      EnergyService? energy = Energy;
      if (energy == null) {
        SendText(response, 404, "Energy is not available.", headOnly);
        return;
      }
      byte[] body;
      try {
        body = EnergyFormat.ToUtf8Bytes(energy.Report());
      } catch (Exception) {
        SendText(response, 500, "The energy report could not be generated.", headOnly);
        return;
      }
      response.AddHeader("Cache-Control", "no-store");
      Send(response, 200, "application/json; charset=utf-8", body, headOnly);
    }

    /// <summary>
    /// /api/v1/network-usage: bytes downloaded and uploaded today, this
    /// billing cycle and over the last 30 days, per adapter and per day, with
    /// the data cap. Built from the service's own copy of its data, on this
    /// thread; a report less than a minute old is reused.
    /// </summary>
    private void SendNetworkUsage(HttpListenerResponse response, bool headOnly) {
      Hardware.Network.NetworkUsageService? usage = NetworkUsage;
      if (usage == null) {
        SendText(response, 404, "Network data usage is not available.", headOnly);
        return;
      }
      byte[] body;
      try {
        Hardware.Network.NetworkUsageReport? report = usage.LatestReport;
        if (report == null || (DateTime.UtcNow - report.GeneratedUtc).Duration() > TimeSpan.FromMinutes(1))
          report = usage.Evaluate();
        body = Hardware.Network.NetworkUsageFormat.ToUtf8Bytes(report);
      } catch (Exception) {
        SendText(response, 500, "The network usage report could not be generated.", headOnly);
        return;
      }
      response.AddHeader("Cache-Control", "no-store");
      Send(response, 200, "application/json; charset=utf-8", body, headOnly);
    }

    /// <summary>
    /// /api/v1/stress: the stability test running now (or the last one),
    /// the latest benchmarks, recent runs and certificates. The engine keeps
    /// its own copies, so it runs on this thread.
    /// </summary>
    private void SendStress(HttpListenerResponse response, bool headOnly) {
      Hardware.Stress.StressService? stress = Stress;
      if (stress == null) {
        SendText(response, 404, "Stress tests are not available.", headOnly);
        return;
      }
      byte[] body;
      try {
        body = Hardware.Stress.StressFormat.ToUtf8Bytes(stress);
      } catch (Exception) {
        SendText(response, 500, "The stress test status could not be generated.", headOnly);
        return;
      }
      response.AddHeader("Cache-Control", "no-store");
      Send(response, 200, "application/json; charset=utf-8", body, headOnly);
    }

    /// <summary>
    /// /metrics: every sensor in the Prometheus text format. The samples are
    /// copied on the UI thread, like the JSON API; the text is written here.
    /// </summary>
    private void SendMetrics(HttpListenerResponse response, bool headOnly) {
      List<SensorSample>? samples = OnUiThread(
        () => SensorSamples.Collect(computer.Hardware), SnapshotTimeout);
      if (samples == null) {
        SendText(response, 503, "Sensor data is temporarily unavailable.",
          headOnly);
        return;
      }
      string text = PrometheusExporter.Write(samples, GetVersion());
      EnergyService? energy = Energy;
      if (energy != null && energy.Enabled) {
        try {
          text += PrometheusExporter.WriteEnergy(energy.Current?.WallWatts, energy.TotalKWh);
        } catch (Exception) {
          // The sensor metrics are still worth sending.
        }
      }
      byte[] body = Encoding.UTF8.GetBytes(text);
      response.AddHeader("Cache-Control", "no-store");
      Send(response, 200, PrometheusExporter.ContentType, body, headOnly);
    }

    private static void SendText(HttpListenerResponse response, int status,
      string text, bool headOnly) {
      Send(response, status, "text/plain; charset=utf-8",
        Encoding.UTF8.GetBytes(text), headOnly);
    }

    private static void Send(HttpListenerResponse response, int status,
      string contentType, byte[] body, bool headOnly) {
      try {
        response.StatusCode = status;
        response.ContentType = contentType;
        response.ContentLength64 = body.Length;
        if (!headOnly)
          response.OutputStream.Write(body, 0, body.Length);
      } catch (Exception ex) when (ex is HttpListenerException ||
        ex is ObjectDisposedException || ex is InvalidOperationException ||
        ex is IOException) {
        // The client went away; nothing to report to.
      } finally {
        try {
          response.Close();
        } catch (Exception) {
        }
      }
    }
  }
}
