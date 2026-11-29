/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace OpenHardwareMonitor.Hardware.Maintenance {

  /// <summary>
  /// Removes personal details from text that may end up in a public bug
  /// report: crash reports, the application log and prefilled issue fields.
  ///
  /// Exception messages and stack traces routinely contain file paths, and a
  /// path under C:\Users carries the account name. Those become
  /// %USERPROFILE%. The account and computer names are also replaced where
  /// they appear as whole words; names shorter than three characters are left
  /// alone, because replacing "PC" would also mangle unrelated text, and so
  /// are names that are ordinary hardware or account words ("Intel", "Admin"):
  /// replacing those would blank the hardware names and, by doing so, show the
  /// name anyway. Network addresses (MAC, IPv6, IPv4 apart from loopback and
  /// version-like numbers) and Windows product IDs and keys are masked too.
  /// </summary>
  public sealed class PrivacyFilter {

    public const string ProfileToken = "%USERPROFILE%";
    public const string UserNameToken = "%USERNAME%";
    public const string ComputerNameToken = "%COMPUTERNAME%";

    private const int MinimumNameLength = 3;
    private static readonly TimeSpan MatchTimeout = TimeSpan.FromMilliseconds(250);

    // Any other profile folder, including another account's (an elevated
    // process can run under a different one). Stops at a separator, quote or
    // line end, so a name with spaces is removed completely.
    private static readonly Regex UsersFolder = new Regex(
      @"\b[A-Za-z]:[\\/]Users[\\/](?!(?:Public|Default|All Users)(?:[\\/]|$))[^\\/:*?""<>|'\r\n]+",
      RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, MatchTimeout);

    public const string EmailToken = "%EMAIL%";
    public const string SidToken = "%SID%";

    // An e-mail address in an exception message (a Microsoft account name in
    // a path or an error from Windows), and an account's security identifier,
    // which identifies the user across systems. Machine-wide SIDs such as
    // S-1-5-18 are not personal and stay.
    private static readonly Regex EmailAddress = new Regex(
      @"\b[A-Za-z0-9._%+-]+@[A-Za-z0-9-]+(?:\.[A-Za-z0-9-]+)*\.[A-Za-z]{2,}\b",
      RegexOptions.CultureInvariant, MatchTimeout);
    private static readonly Regex AccountSid = new Regex(
      @"\bS-1-5-21(?:-\d+){3,4}\b", RegexOptions.CultureInvariant, MatchTimeout);

    public const string MacToken = "%MAC%";
    public const string IpToken = "%IP%";
    public const string ProductIdToken = "%PRODUCTID%";

    // Six hex pairs joined by ':' or '-' (the same separator throughout).
    private static readonly Regex MacAddress = new Regex(
      @"(?<![\w:-])[0-9A-Fa-f]{2}([:-])(?:[0-9A-Fa-f]{2}\1){4}[0-9A-Fa-f]{2}(?![\w:-])",
      RegexOptions.CultureInvariant, MatchTimeout);

    // Full and "::"-compressed IPv6 addresses (at least one group before "::",
    // so the loopback "::1" stays). Times such as 12:30:45 never match.
    private static readonly Regex Ipv6Address = new Regex(
      @"(?<![\w:])(?:(?:[0-9A-Fa-f]{1,4}:){7}[0-9A-Fa-f]{1,4}|" +
      @"(?:[0-9A-Fa-f]{1,4}:){1,6}:(?:[0-9A-Fa-f]{1,4}(?::[0-9A-Fa-f]{1,4}){0,5})?)(?:%\w+)?(?![\w:])",
      RegexOptions.CultureInvariant, MatchTimeout);

    // A dotted quad, with an optional port.
    private static readonly Regex Ipv4Address = new Regex(
      @"(?<![\w.])((?:25[0-5]|2[0-4]\d|1\d\d|[1-9]?\d)(?:\.(?:25[0-5]|2[0-4]\d|1\d\d|[1-9]?\d)){3})(:\d{1,5})?(?![\w.])",
      RegexOptions.CultureInvariant, MatchTimeout);

    // Windows product IDs (00330-80000-00000-AA466) and product keys.
    private static readonly Regex ProductId = new Regex(
      @"(?<![\w-])[0-9A-Z]{5}(?:-[0-9A-Z]{5}){3,4}(?![\w-])",
      RegexOptions.CultureInvariant, MatchTimeout);

    // Account and computer names that are also everyday words in a hardware
    // report. Replacing them would wreck the report and still give the name
    // away (the reader sees "%USERNAME% Core i7"), so they are left alone.
    private static readonly HashSet<string> CommonWords = new HashSet<string>(
      StringComparer.OrdinalIgnoreCase) {
      "admin", "administrator", "user", "users", "owner", "guest", "default",
      "public", "home", "test", "system", "desktop", "laptop", "computer",
      "gaming", "gamer", "server", "workstation", "windows", "microsoft",
      "intel", "amd", "nvidia", "radeon", "geforce", "ryzen", "core", "cpu",
      "gpu", "ram", "ssd", "hdd", "nvme", "fan", "fans", "pump", "power",
      "memory", "board", "mainboard", "asus", "msi", "gigabyte", "asrock",
      "corsair", "samsung", "kingston", "crucial", "dell", "lenovo", "acer",
      "package", "total", "load", "temperature", "sensor", "sensors", "data",
      "device", "monitor", "hardware", "open", "max", "min", "average",
      "value", "auto", "manual", "battery", "network", "ethernet", "wifi",
      "controller", "clock", "voltage", "processor", "graphics", "drive"
    };

    private static PrivacyFilter? current;

    private readonly bool enabled;
    private readonly Regex? profile;
    private readonly Regex? userName;
    private readonly Regex? computerName;

    private PrivacyFilter() {
      enabled = false;
    }

    public PrivacyFilter(string? userProfile, string? userName, string? computerName) {
      enabled = true;
      if (!string.IsNullOrWhiteSpace(userProfile) && userProfile.Trim().Length > 3) {
        string trimmed = userProfile.Trim().TrimEnd('\\', '/');
        string pattern = Regex.Escape(trimmed).Replace(@"\\", @"[\\/]") + @"(?![\w])";
        profile = new Regex(pattern, RegexOptions.IgnoreCase |
          RegexOptions.CultureInvariant, MatchTimeout);
      }
      this.userName = WholeWord(userName);
      this.computerName = WholeWord(computerName);
    }

    /// <summary>The filter for the current account and computer.</summary>
    public static PrivacyFilter Current {
      get { return current ??= CreateCurrent(); }
    }

    /// <summary>Leaves text unchanged.</summary>
    public static PrivacyFilter None { get; } = new PrivacyFilter();

    private static PrivacyFilter CreateCurrent() {
      string? profilePath = null, user = null, machine = null;
      try {
        profilePath = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
      } catch (Exception) { }
      try {
        user = Environment.UserName;
      } catch (Exception) { }
      try {
        machine = Environment.MachineName;
      } catch (Exception) { }
      return new PrivacyFilter(profilePath, user, machine);
    }

    private static Regex? WholeWord(string? name) {
      if (string.IsNullOrWhiteSpace(name) || name.Trim().Length < MinimumNameLength ||
        CommonWords.Contains(name.Trim()))
        return null;
      return new Regex(@"(?<![\w%])" + Regex.Escape(name.Trim()) + @"(?![\w%])",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, MatchTimeout);
    }

    public string Scrub(string? text) {
      if (string.IsNullOrEmpty(text))
        return "";
      if (!enabled)
        return text;
      try {
        string result = text;
        if (profile != null)
          result = profile.Replace(result, ProfileToken);
        result = UsersFolder.Replace(result, ProfileToken);
        // Before the names: an address often contains the account name.
        result = EmailAddress.Replace(result, EmailToken);
        result = AccountSid.Replace(result, SidToken);
        result = MacAddress.Replace(result, MacToken);
        result = Ipv6Address.Replace(result, IpToken);
        result = Ipv4Address.Replace(result, MaskIpv4);
        result = ProductId.Replace(result, ProductIdToken);
        if (userName != null)
          result = userName.Replace(result, UserNameToken);
        if (computerName != null)
          result = computerName.Replace(result, ComputerNameToken);
        return result;
      } catch (RegexMatchTimeoutException) {
        // Pathological input. Dropping the text is the private choice.
        return "(text removed: it could not be checked for personal details)";
      }
    }

    /// <summary>
    /// <see cref="Scrub"/> line by line, for long text such as a whole
    /// report: input that times out the check loses one line, not all of it.
    /// </summary>
    public string ScrubLines(string? text) {
      if (string.IsNullOrEmpty(text))
        return "";
      if (!enabled)
        return text;
      string[] lines = text.Split('\n');
      for (int i = 0; i < lines.Length; i++)
        lines[i] = Scrub(lines[i]);
      return string.Join("\n", lines);
    }

    /// <summary>False for <see cref="None"/>, which leaves text unchanged.</summary>
    public bool IsEnabled {
      get { return enabled; }
    }

    /// <summary>
    /// UTF-8 JSON with every string value and property name scrubbed. The
    /// text has to be checked value by value: in the serialized form a path's
    /// backslashes are escaped and the path patterns would not see it.
    /// </summary>
    public byte[] ScrubJson(byte[] utf8Json, bool indented = true) {
      if (utf8Json == null)
        throw new ArgumentNullException(nameof(utf8Json));
      if (!enabled)
        return utf8Json;
      using (JsonDocument document = JsonDocument.Parse(utf8Json))
      using (MemoryStream output = new MemoryStream(utf8Json.Length + 256)) {
        using (Utf8JsonWriter w = new Utf8JsonWriter(output,
          new JsonWriterOptions { Indented = indented }))
          WriteScrubbed(w, document.RootElement);
        return output.ToArray();
      }
    }

    private void WriteScrubbed(Utf8JsonWriter w, JsonElement element) {
      switch (element.ValueKind) {
        case JsonValueKind.Object:
          w.WriteStartObject();
          foreach (JsonProperty property in element.EnumerateObject()) {
            w.WritePropertyName(Scrub(property.Name));
            WriteScrubbed(w, property.Value);
          }
          w.WriteEndObject();
          break;
        case JsonValueKind.Array:
          w.WriteStartArray();
          foreach (JsonElement item in element.EnumerateArray())
            WriteScrubbed(w, item);
          w.WriteEndArray();
          break;
        case JsonValueKind.String:
          w.WriteStringValue(Scrub(element.GetString()));
          break;
        default:
          element.WriteTo(w);
          break;
      }
    }

    /// <summary>
    /// Keeps loopback, unspecified and broadcast addresses, and dotted
    /// numbers that are more likely versions ("1.0.0.0", "2.2.0.0": first part
    /// below 10 and no port). Every other address becomes %IP%.
    /// </summary>
    private static string MaskIpv4(Match match) {
      string address = match.Groups[1].Value;
      bool port = match.Groups[2].Success;
      if (address.StartsWith("127.", StringComparison.Ordinal) ||
        address == "0.0.0.0" || address == "255.255.255.255")
        return match.Value;
      int dot = address.IndexOf('.');
      if (!port && int.Parse(address.Substring(0, dot), System.Globalization.CultureInfo.InvariantCulture) < 10)
        return match.Value;
      return port ? IpToken + match.Groups[2].Value : IpToken;
    }
  }
}
