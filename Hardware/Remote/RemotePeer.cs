/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Text.Json;
using OpenHardwareMonitor.Hardware.Integrations;

namespace OpenHardwareMonitor.Hardware.Remote {

  /// <summary>Another PC running OHM Bench, added by address and access token.</summary>
  public sealed class RemotePeer {

    public RemotePeer(string id, string alias, string host, int port, string token) {
      Id = id;
      Alias = alias;
      Host = host;
      Port = port;
      Token = token;
    }

    /// <summary>A random identifier, stable across renames.</summary>
    public string Id { get; }
    /// <summary>The name the user gave it; empty to use the PC's own name.</summary>
    public string Alias { get; set; }
    public string Host { get; }
    public int Port { get; }
    /// <summary>The access token, in memory only; the settings hold it encrypted.</summary>
    public string Token { get; }

    /// <summary>"192.168.1.20:8085", with brackets around an IPv6 address.</summary>
    public string Address {
      get { return PairingLink.FormatAddress(Host, Port); }
    }

    public Uri BaseUri {
      get { return new Uri("http://" + Address + "/"); }
    }

    /// <summary>The web dashboard with the token, for a browser on this PC.</summary>
    public string DashboardUrl {
      get { return PairingLink.Format(Host, Port, Token); }
    }

    public static string NewId() {
      return Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(8))
        .ToLowerInvariant();
    }
  }

  /// <summary>
  /// The list of PCs in the settings, as one JSON value. Tokens are stored
  /// encrypted with Windows DPAPI for the current user, like the MQTT
  /// password, so a copied settings file does not give access to the other
  /// PCs. A token that cannot be decrypted (another user or computer) drops
  /// that PC from the list, keeping the rest.
  /// </summary>
  public static class RemotePeerStore {

    public const string Setting = "multiPc.peers";
    public const int MaxPeers = 16;

    public static List<RemotePeer> Load(ISettings settings) {
      List<RemotePeer> result = new List<RemotePeer>();
      string json = settings.GetValue(Setting, "");
      if (string.IsNullOrEmpty(json) || json.Length > 64 * 1024)
        return result;
      try {
        using (JsonDocument document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 4 })) {
          if (document.RootElement.ValueKind != JsonValueKind.Array)
            return result;
          HashSet<string> ids = new HashSet<string>(StringComparer.Ordinal);
          foreach (JsonElement item in document.RootElement.EnumerateArray()) {
            if (result.Count >= MaxPeers)
              break;
            if (item.ValueKind != JsonValueKind.Object)
              continue;
            string id = String(item, "id");
            string host = String(item, "host");
            string alias = RemoteText.Clean(String(item, "alias"), RemoteLimits.MachineLength);
            int port = item.TryGetProperty("port", out JsonElement p) && p.ValueKind == JsonValueKind.Number &&
              p.TryGetInt32(out int value) ? value : 0;
            string? token = SecretProtector.Unprotect(String(item, "token"));
            if (!IsId(id) || !ids.Add(id) || !PairingLink.IsValidHost(host) || port < 1 || port > 65535 ||
              token == null || !PairingLink.IsValidToken(token))
              continue;
            result.Add(new RemotePeer(id, alias, host, port, token));
          }
        }
      } catch (JsonException) {
      }
      return result;
    }

    public static void Save(ISettings settings, IReadOnlyList<RemotePeer> peers) {
      if (peers.Count == 0) {
        settings.Remove(Setting);
        return;
      }
      using (MemoryStream stream = new MemoryStream())
      using (Utf8JsonWriter w = new Utf8JsonWriter(stream)) {
        w.WriteStartArray();
        int count = 0;
        foreach (RemotePeer peer in peers) {
          if (count++ >= MaxPeers)
            break;
          w.WriteStartObject();
          w.WriteString("id", peer.Id);
          w.WriteString("alias", peer.Alias);
          w.WriteString("host", peer.Host);
          w.WriteNumber("port", peer.Port);
          w.WriteString("token", SecretProtector.Protect(peer.Token));
          w.WriteEndObject();
        }
        w.WriteEndArray();
        w.Flush();
        settings.SetValue(Setting, Encoding.UTF8.GetString(stream.ToArray()));
      }
    }

    private static string String(JsonElement item, string name) {
      return item.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String
        ? value.GetString() ?? "" : "";
    }

    private static bool IsId(string id) {
      if (id.Length < 8 || id.Length > 32)
        return false;
      foreach (char c in id)
        if (!Uri.IsHexDigit(c))
          return false;
      return true;
    }
  }

  /// <summary>
  /// The pairing link, "http://192.168.1.20:8085/?token=…", which the host PC
  /// shows as a QR code and as text. A phone opens it as it is; another PC
  /// pastes it (or types the address and the code) to add the host.
  /// </summary>
  public static class PairingLink {

    public static string Format(string host, int port, string token) {
      return "http://" + FormatAddress(host, port) + "/?token=" + Uri.EscapeDataString(token);
    }

    public static string FormatAddress(string host, int port) {
      string shown = host.Contains(':') ? "[" + host + "]" : host;
      return shown + ":" + port.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// The token in groups of four for reading out or typing:
    /// "7f3a-9c1e-…". Parsing accepts it with or without the dashes.
    /// </summary>
    public static string GroupToken(string token) {
      StringBuilder builder = new StringBuilder();
      for (int i = 0; i < token.Length; i++) {
        if (i > 0 && i % 4 == 0)
          builder.Append('-');
        builder.Append(token[i]);
      }
      return builder.ToString();
    }

    /// <summary>
    /// A token as the web server makes them (32 hex digits) or one set by
    /// hand: 16 to 128 letters, digits, '-' or '_'.
    /// </summary>
    public static bool IsValidToken(string? token) {
      if (token == null || token.Length < 16 || token.Length > 128)
        return false;
      foreach (char c in token)
        if (!(c >= 'a' && c <= 'z' || c >= 'A' && c <= 'Z' || c >= '0' && c <= '9' || c == '-' || c == '_'))
          return false;
      return true;
    }

    /// <summary>An IPv4 or IPv6 address, or a host name (letters, digits, '-' and '.').</summary>
    public static bool IsValidHost(string? host) {
      if (string.IsNullOrEmpty(host) || host.Length > 253)
        return false;
      if (host.Contains(':'))
        return IPAddress.TryParse(host, out IPAddress? address) &&
          address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6 && host.IndexOf('%') < 0;
      foreach (string label in host.Split('.')) {
        if (label.Length == 0 || label.Length > 63 || label[0] == '-' || label[label.Length - 1] == '-')
          return false;
        foreach (char c in label)
          if (!(c >= 'a' && c <= 'z' || c >= 'A' && c <= 'Z' || c >= '0' && c <= '9' || c == '-'))
            return false;
      }
      return true;
    }

    /// <summary>
    /// Reads what the user pasted: the full link, or "address:port" with the
    /// code given separately (<paramref name="code"/>; dashes and spaces are
    /// ignored). The port defaults to 8085.
    /// </summary>
    public static bool TryParse(string? text, string? code, out string host, out int port, out string token,
      out string? error) {
      host = "";
      port = 8085;
      token = "";
      error = null;
      string input = (text ?? "").Trim();
      if (input.Length == 0 || input.Length > 512) {
        error = "Enter the address shown on the other PC, or paste its pairing link.";
        return false;
      }

      string? linkToken = null;
      if (input.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
        input.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) {
        if (!Uri.TryCreate(input, UriKind.Absolute, out Uri? uri) || uri.Scheme != Uri.UriSchemeHttp) {
          error = "The link must start with http:// (the web server has no HTTPS).";
          return false;
        }
        if (uri.UserInfo.Length > 0) {
          error = "The link is not a pairing link.";
          return false;
        }
        host = uri.HostNameType == UriHostNameType.IPv6 ? uri.Host.Trim('[', ']') : uri.Host;
        port = uri.Port;
        linkToken = QueryValue(uri.Query, "token");
      } else {
        string address = input;
        int portStart = -1;
        if (address.StartsWith("[", StringComparison.Ordinal)) {
          int close = address.IndexOf(']');
          if (close < 0) {
            error = "The address is not valid.";
            return false;
          }
          host = address.Substring(1, close - 1);
          if (close + 1 < address.Length) {
            if (address[close + 1] != ':') {
              error = "The address is not valid.";
              return false;
            }
            portStart = close + 2;
          }
        } else {
          int colon = address.LastIndexOf(':');
          if (colon >= 0 && address.IndexOf(':') == colon) {
            host = address.Substring(0, colon);
            portStart = colon + 1;
          } else {
            host = address;   // a host name, or an IPv6 address without a port
          }
        }
        if (portStart >= 0 && (!int.TryParse(address.Substring(portStart), NumberStyles.None,
          CultureInfo.InvariantCulture, out port) || port < 1 || port > 65535)) {
          error = "The port must be a number from 1 to 65535.";
          return false;
        }
      }

      if (!IsValidHost(host)) {
        error = "The address is not valid.";
        return false;
      }
      string supplied = linkToken ?? StripCode(code);
      if (supplied.Length == 0) {
        error = "Enter the pairing code shown on the other PC.";
        return false;
      }
      if (!IsValidToken(supplied)) {
        error = "The pairing code is not valid. It is shown on the other PC under Settings › Integrations › " +
          "Web server › Pair a phone or PC.";
        return false;
      }
      token = supplied;
      return true;
    }

    private static string StripCode(string? code) {
      if (string.IsNullOrWhiteSpace(code))
        return "";
      StringBuilder builder = new StringBuilder();
      foreach (char c in code.Trim())
        if (c != ' ' && c != '-')
          builder.Append(c);
      // The grouped form uses dashes, which a hand-made token may contain
      // too; a 32-digit result is the web server's form.
      string stripped = builder.ToString();
      bool hex = stripped.Length == 32;
      foreach (char c in stripped)
        hex &= Uri.IsHexDigit(c);
      return hex ? stripped.ToLowerInvariant() : code.Trim().Replace(" ", "");
    }

    private static string? QueryValue(string query, string name) {
      foreach (string part in query.TrimStart('?').Split('&')) {
        int equals = part.IndexOf('=');
        if (equals > 0 && part.Substring(0, equals) == name)
          return Uri.UnescapeDataString(part.Substring(equals + 1));
      }
      return null;
    }
  }
}
