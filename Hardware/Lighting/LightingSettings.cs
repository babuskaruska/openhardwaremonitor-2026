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
using OpenHardwareMonitor.Hardware.Lighting.OpenRgb;

namespace OpenHardwareMonitor.Hardware.Lighting {

  /// <summary>A named set of effects: one for all devices plus per-device ones.</summary>
  public sealed class LightingProfile {

    public LightingProfile(string name, LightingEffect allDevices,
      IReadOnlyDictionary<string, LightingEffect>? perDevice = null) {
      Name = name;
      AllDevices = allDevices;
      PerDevice = perDevice != null
        ? new Dictionary<string, LightingEffect>(perDevice, StringComparer.Ordinal)
        : new Dictionary<string, LightingEffect>(StringComparer.Ordinal);
    }

    public string Name { get; }

    public LightingEffect AllDevices { get; }

    public IReadOnlyDictionary<string, LightingEffect> PerDevice { get; }
  }

  /// <summary>
  /// Every lighting setting, stored through <see cref="ISettings"/> under
  /// "lighting.*". Control defaults to off: a fresh installation never sends
  /// anything to a device.
  /// </summary>
  public sealed class LightingSettings {

    public const int MaxProfiles = 12;

    private const string Prefix = "lighting.";
    private readonly ISettings settings;

    public LightingSettings(ISettings settings) {
      this.settings = settings;
    }

    public bool ControlEnabled {
      get { return GetBool("enabled", false); }
      set { SetBool("enabled", value); }
    }

    public bool OpenRgbEnabled {
      get { return GetBool("openrgb.enabled", true); }
      set { SetBool("openrgb.enabled", value); }
    }

    public string OpenRgbHost {
      get {
        string host = settings.GetValue(Prefix + "openrgb.host", "127.0.0.1").Trim();
        return host.Length > 0 ? host : "127.0.0.1";
      }
      set { settings.SetValue(Prefix + "openrgb.host", (value ?? "").Trim()); }
    }

    public int OpenRgbPort {
      get {
        return int.TryParse(settings.GetValue(Prefix + "openrgb.port", ""), NumberStyles.Integer,
          CultureInfo.InvariantCulture, out int port) && port > 0 && port < 65536
          ? port : OpenRgbClient.DefaultPort;
      }
      set { settings.SetValue(Prefix + "openrgb.port", value.ToString(CultureInfo.InvariantCulture)); }
    }

    public bool DynamicLightingEnabled {
      get { return GetBool("dynamic.enabled", true); }
      set { SetBool("dynamic.enabled", value); }
    }

    public LightingReleaseMode ReleaseMode {
      get {
        return Enum.TryParse(settings.GetValue(Prefix + "release", ""), true, out LightingReleaseMode mode) &&
          Enum.IsDefined(typeof(LightingReleaseMode), mode) ? mode : LightingReleaseMode.LeaveAsIs;
      }
      set { settings.SetValue(Prefix + "release", value.ToString()); }
    }

    /// <summary>The effect for all devices; a gentle rainbow wave until the user picks one.</summary>
    public LightingEffect AllDevicesEffect {
      get {
        return LightingEffect.TryParse(settings.GetValue(Prefix + "all", ""), out LightingEffect effect)
          ? effect : new LightingEffect(LightingEffectKind.RainbowWave, speed: 0.35f);
      }
      set { settings.SetValue(Prefix + "all", value.Serialize()); }
    }

    public Dictionary<string, LightingEffect> DeviceEffects {
      get { return ReadEffects(Prefix + "device."); }
      set { WriteEffects(Prefix + "device.", value); }
    }

    public List<LightingProfile> Profiles {
      get {
        List<LightingProfile> profiles = new List<LightingProfile>();
        int count = GetInt("profiles", 0);
        for (int i = 0; i < Math.Min(count, MaxProfiles); i++) {
          string key = Prefix + "profile." + i.ToString(CultureInfo.InvariantCulture) + ".";
          string name = settings.GetValue(key + "name", "").Trim();
          if (name.Length == 0 ||
            !LightingEffect.TryParse(settings.GetValue(key + "all", ""), out LightingEffect all))
            continue;
          profiles.Add(new LightingProfile(name, all, ReadEffects(key + "device.")));
        }
        return profiles;
      }
      set {
        int old = GetInt("profiles", 0);
        for (int i = 0; i < old; i++) {
          string key = Prefix + "profile." + i.ToString(CultureInfo.InvariantCulture) + ".";
          settings.Remove(key + "name");
          settings.Remove(key + "all");
          WriteEffects(key + "device.", new Dictionary<string, LightingEffect>());
        }
        int n = 0;
        foreach (LightingProfile profile in value) {
          if (n >= MaxProfiles)
            break;
          string key = Prefix + "profile." + n.ToString(CultureInfo.InvariantCulture) + ".";
          settings.SetValue(key + "name", profile.Name);
          settings.SetValue(key + "all", profile.AllDevices.Serialize());
          WriteEffects(key + "device.", profile.PerDevice);
          n++;
        }
        settings.SetValue(Prefix + "profiles", n.ToString(CultureInfo.InvariantCulture));
      }
    }

    /// <summary>The profile applied last, so the page can highlight it.</summary>
    public string? ActiveProfile {
      get {
        string name = settings.GetValue(Prefix + "activeProfile", "");
        return name.Length > 0 ? name : null;
      }
      set {
        if (string.IsNullOrEmpty(value))
          settings.Remove(Prefix + "activeProfile");
        else
          settings.SetValue(Prefix + "activeProfile", value);
      }
    }

    private Dictionary<string, LightingEffect> ReadEffects(string prefix) {
      Dictionary<string, LightingEffect> effects = new Dictionary<string, LightingEffect>(StringComparer.Ordinal);
      int count = GetIntRaw(prefix + "count", 0);
      for (int i = 0; i < Math.Min(count, 512); i++) {
        string key = prefix + i.ToString(CultureInfo.InvariantCulture);
        string id = settings.GetValue(key + ".id", "");
        if (id.Length > 0 && LightingEffect.TryParse(settings.GetValue(key + ".effect", ""),
          out LightingEffect effect))
          effects[id] = effect;
      }
      return effects;
    }

    private void WriteEffects(string prefix, IReadOnlyDictionary<string, LightingEffect> effects) {
      int old = GetIntRaw(prefix + "count", 0);
      for (int i = 0; i < old; i++) {
        string key = prefix + i.ToString(CultureInfo.InvariantCulture);
        settings.Remove(key + ".id");
        settings.Remove(key + ".effect");
      }
      int n = 0;
      foreach (KeyValuePair<string, LightingEffect> pair in effects) {
        string key = prefix + n.ToString(CultureInfo.InvariantCulture);
        settings.SetValue(key + ".id", pair.Key);
        settings.SetValue(key + ".effect", pair.Value.Serialize());
        n++;
      }
      if (n == 0)
        settings.Remove(prefix + "count");
      else
        settings.SetValue(prefix + "count", n.ToString(CultureInfo.InvariantCulture));
    }

    private bool GetBool(string name, bool fallback) {
      string value = settings.GetValue(Prefix + name, "");
      return bool.TryParse(value, out bool result) ? result : fallback;
    }

    private void SetBool(string name, bool value) {
      settings.SetValue(Prefix + name, value ? "true" : "false");
    }

    private int GetInt(string name, int fallback) {
      return GetIntRaw(Prefix + name, fallback);
    }

    private int GetIntRaw(string key, int fallback) {
      return int.TryParse(settings.GetValue(key, ""), NumberStyles.Integer,
        CultureInfo.InvariantCulture, out int value) && value >= 0 ? value : fallback;
    }
  }
}
