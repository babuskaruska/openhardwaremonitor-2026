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
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics.Arm;
using System.Runtime.Intrinsics.X86;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using OpenHardwareMonitor.Hardware.Gpu;

namespace OpenHardwareMonitor.Hardware.Reports {

  /// <summary>What Windows knows about a graphics adapter: memory, driver and PCI Express link.</summary>
  public sealed class GraphicsAdapterFacts {
    public string Name { get; init; } = "";
    public int VendorId { get; init; } = -1;
    public bool Integrated { get; init; }
    public long DedicatedMemoryBytes { get; init; }
    public string? DriverVersion { get; init; }
    public DateTime? DriverDate { get; init; }
    /// <summary>PCI Express generation (1–6) and lanes now; 0 when unknown.</summary>
    public int LinkGeneration { get; init; }
    public int LinkWidth { get; init; }
    public int MaxLinkGeneration { get; init; }
    public int MaxLinkWidth { get; init; }

    /// <summary>"PCIe 4.0 x16", or null when Windows does not report it.</summary>
    public static string? Link(int generation, int width) {
      if (generation <= 0 || width <= 0)
        return null;
      string version;
      switch (generation) {
        case 1: version = "1.1"; break;
        case 2: version = "2.0"; break;
        case 3: version = "3.0"; break;
        case 4: version = "4.0"; break;
        case 5: version = "5.0"; break;
        case 6: version = "6.0"; break;
        default: version = generation.ToString(CultureInfo.InvariantCulture); break;
      }
      return "PCIe " + version + " x" + width.ToString(CultureInfo.InvariantCulture);
    }
  }

  /// <summary>One processor cache level, summed over its instances.</summary>
  public sealed class CacheFacts {
    public int Level { get; init; }
    /// <summary>"Data", "Instruction" or "Unified".</summary>
    public string Type { get; init; } = "";
    public long SizeBytes { get; init; }
    public int Count { get; init; }
  }

  /// <summary>
  /// Small read-only facts from Windows that no sensor carries: device
  /// properties of graphics adapters, processor caches, instruction sets,
  /// file signatures and hashes. None needs administrator rights or a driver.
  /// </summary>
  public static class SystemFacts {

    // ---- graphics adapters ---------------------------------------------------------------

    /// <summary>Hardware graphics adapters (software renderers left out). Never throws.</summary>
    public static IReadOnlyList<GraphicsAdapterFacts> GraphicsAdapters() {
      List<GraphicsAdapterFacts> list = new List<GraphicsAdapterFacts>();
      try {
        if (!D3DDisplayDevice.IsSupported)
          return list;
        foreach (D3DAdapter adapter in D3DDisplayDevice.GetAdapters()) {
          string? description = adapter.GetDescription();
          string instance = adapter.InstanceId;
          list.Add(new GraphicsAdapterFacts {
            Name = description ?? "Graphics adapter",
            VendorId = adapter.VendorId,
            Integrated = adapter.Integrated,
            DedicatedMemoryBytes = (long)Math.Min(adapter.DedicatedVideoMemory, (ulong)long.MaxValue),
            DriverVersion = Pnp.GetString(instance, Pnp.DriverVersion),
            DriverDate = Pnp.GetFileTime(instance, Pnp.DriverDate),
            LinkGeneration = Pnp.GetInt(instance, Pnp.CurrentLinkSpeed) ?? 0,
            LinkWidth = Pnp.GetInt(instance, Pnp.CurrentLinkWidth) ?? 0,
            MaxLinkGeneration = Pnp.GetInt(instance, Pnp.MaxLinkSpeed) ?? 0,
            MaxLinkWidth = Pnp.GetInt(instance, Pnp.MaxLinkWidth) ?? 0
          });
        }
      } catch (Exception ex) when (ex is DllNotFoundException || ex is EntryPointNotFoundException ||
        ex is ExternalException || ex is InvalidOperationException) {
        // The report lists what it could read.
      }
      return list;
    }

    /// <summary>Device properties through the Configuration Manager (cfgmgr32), by PnP instance id.</summary>
    internal static class Pnp {

      [StructLayout(LayoutKind.Sequential)]
      internal struct DevPropKey {
        public Guid Category;
        public uint Id;
        public DevPropKey(string category, uint id) {
          Category = new Guid(category);
          Id = id;
        }
      }

      internal static readonly DevPropKey DriverDate = new DevPropKey("a8b865dd-2e3d-4094-ad97-e593a70c75d6", 2);
      internal static readonly DevPropKey DriverVersion = new DevPropKey("a8b865dd-2e3d-4094-ad97-e593a70c75d6", 3);
      internal static readonly DevPropKey CurrentLinkSpeed = new DevPropKey("3ab22e31-8264-4b4e-9af5-a8d2d8e33e62", 9);
      internal static readonly DevPropKey CurrentLinkWidth = new DevPropKey("3ab22e31-8264-4b4e-9af5-a8d2d8e33e62", 10);
      internal static readonly DevPropKey MaxLinkSpeed = new DevPropKey("3ab22e31-8264-4b4e-9af5-a8d2d8e33e62", 11);
      internal static readonly DevPropKey MaxLinkWidth = new DevPropKey("3ab22e31-8264-4b4e-9af5-a8d2d8e33e62", 12);

      private const int CrSuccess = 0;
      private const uint TypeUInt32 = 0x7;
      private const uint TypeFileTime = 0x10;
      private const uint TypeString = 0x12;

      [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
      private static extern int CM_Locate_DevNodeW(out uint devInst, string deviceId, uint flags);

      [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
      private static extern int CM_Get_DevNode_PropertyW(uint devInst, ref DevPropKey key, out uint type,
        byte[]? buffer, ref uint size, uint flags);

      private static byte[]? Read(string instanceId, DevPropKey key, uint expectedType) {
        if (string.IsNullOrEmpty(instanceId))
          return null;
        if (CM_Locate_DevNodeW(out uint node, instanceId, 0) != CrSuccess)
          return null;
        uint size = 0;
        CM_Get_DevNode_PropertyW(node, ref key, out uint type, null, ref size, 0);
        if (size == 0 || size > 4096 || type != expectedType)
          return null;
        byte[] buffer = new byte[size];
        if (CM_Get_DevNode_PropertyW(node, ref key, out type, buffer, ref size, 0) != CrSuccess || type != expectedType)
          return null;
        return buffer;
      }

      public static string? GetString(string instanceId, DevPropKey key) {
        byte[]? data = Read(instanceId, key, TypeString);
        if (data == null)
          return null;
        string text = System.Text.Encoding.Unicode.GetString(data).TrimEnd('\0').Trim();
        return text.Length == 0 ? null : text;
      }

      public static int? GetInt(string instanceId, DevPropKey key) {
        byte[]? data = Read(instanceId, key, TypeUInt32);
        return data != null && data.Length >= 4 ? (int)BitConverter.ToUInt32(data, 0) : null;
      }

      public static DateTime? GetFileTime(string instanceId, DevPropKey key) {
        byte[]? data = Read(instanceId, key, TypeFileTime);
        if (data == null || data.Length < 8)
          return null;
        long ticks = BitConverter.ToInt64(data, 0);
        try {
          return DateTime.FromFileTimeUtc(ticks);
        } catch (ArgumentOutOfRangeException) {
          return null;
        }
      }
    }

    // ---- processor ----------------------------------------------------------------------

    /// <summary>The instruction set extensions this processor and Windows both support, oldest first.</summary>
    public static IReadOnlyList<string> InstructionSets() {
      List<string> list = new List<string>();
      void Add(bool supported, string name) {
        if (supported)
          list.Add(name);
      }
      if (X86Base.IsSupported) {
        Add(Sse.IsSupported, "SSE");
        Add(Sse2.IsSupported, "SSE2");
        Add(Sse3.IsSupported, "SSE3");
        Add(Ssse3.IsSupported, "SSSE3");
        Add(Sse41.IsSupported, "SSE4.1");
        Add(Sse42.IsSupported, "SSE4.2");
        Add(Popcnt.IsSupported, "POPCNT");
        Add(System.Runtime.Intrinsics.X86.Aes.IsSupported, "AES-NI");
        Add(Pclmulqdq.IsSupported, "CLMUL");
        Add(Avx.IsSupported, "AVX");
        Add(Avx2.IsSupported, "AVX2");
        Add(Fma.IsSupported, "FMA3");
        Add(Bmi1.IsSupported, "BMI1");
        Add(Bmi2.IsSupported, "BMI2");
        Add(Lzcnt.IsSupported, "LZCNT");
        Add(AvxVnni.IsSupported, "AVX-VNNI");
        Add(Avx512F.IsSupported, "AVX-512");
        Add(X86Serialize.IsSupported, "SERIALIZE");
      } else if (ArmBase.IsSupported) {
        Add(AdvSimd.IsSupported, "NEON");
        Add(System.Runtime.Intrinsics.Arm.Aes.IsSupported, "AES");
        Add(Crc32.IsSupported, "CRC32");
        Add(Dp.IsSupported, "DotProd");
        Add(Rdm.IsSupported, "RDM");
        Add(Sha256.IsSupported, "SHA2");
      }
      return list;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetLogicalProcessorInformationEx(int relationship, IntPtr buffer, ref int length);

    private const int RelationCache = 2;

    /// <summary>Processor caches by level and type, summed over their instances. Empty when Windows does not say.</summary>
    public static IReadOnlyList<CacheFacts> Caches() {
      List<CacheFacts> list = new List<CacheFacts>();
      int length = 0;
      try {
        GetLogicalProcessorInformationEx(RelationCache, IntPtr.Zero, ref length);
        if (length <= 0 || length > 1 << 20)
          return list;
        IntPtr buffer = Marshal.AllocHGlobal(length);
        try {
          if (!GetLogicalProcessorInformationEx(RelationCache, buffer, ref length))
            return list;
          Dictionary<(int, int), (long Size, int Count)> sums = new Dictionary<(int, int), (long, int)>();
          int offset = 0;
          while (offset + 8 <= length) {
            int relationship = Marshal.ReadInt32(buffer, offset);
            int size = Marshal.ReadInt32(buffer, offset + 4);
            if (size <= 0)
              break;
            if (relationship == RelationCache && offset + 20 <= length) {
              // CACHE_RELATIONSHIP: Level (byte), Associativity (byte), LineSize (word), CacheSize (dword), Type (enum).
              int level = Marshal.ReadByte(buffer, offset + 8);
              long cacheSize = (uint)Marshal.ReadInt32(buffer, offset + 12);
              int type = Marshal.ReadInt32(buffer, offset + 16);
              (long s, int n) = sums.TryGetValue((level, type), out var v) ? v : (0, 0);
              sums[(level, type)] = (s + cacheSize, n + 1);
            }
            offset += size;
          }
          foreach (var pair in sums) {
            list.Add(new CacheFacts {
              Level = pair.Key.Item1,
              Type = pair.Key.Item2 == 1 ? "Instruction" : pair.Key.Item2 == 2 ? "Data" : "Unified",
              SizeBytes = pair.Value.Size,
              Count = pair.Value.Count
            });
          }
          list.Sort((a, b) => a.Level != b.Level ? a.Level.CompareTo(b.Level) : string.CompareOrdinal(a.Type, b.Type));
        } finally {
          Marshal.FreeHGlobal(buffer);
        }
      } catch (Exception ex) when (ex is EntryPointNotFoundException || ex is OutOfMemoryException) {
      }
      return list;
    }

    /// <summary>"L2 · Unified: 28 MB in 11 caches".</summary>
    public static string Describe(CacheFacts cache) {
      CultureInfo c = CultureInfo.InvariantCulture;
      string size = cache.SizeBytes >= 1024 * 1024
        ? (cache.SizeBytes / (1024.0 * 1024)).ToString("0.#", c) + " MB"
        : (cache.SizeBytes / 1024.0).ToString("0", c) + " KB";
      return cache.Count > 1 ? string.Format(c, TrNFormat(cache.Count, "{1} in {0} cache", "{1} in {0} caches"), cache.Count, size) : size;
    }

    // ---- files --------------------------------------------------------------------------

    /// <summary>The file's SHA-256 as lower-case hex. Throws IOException or UnauthorizedAccessException.</summary>
    public static string Sha256OfFile(string path) {
      using (FileStream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete,
        1 << 16, FileOptions.SequentialScan)) {
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
      }
    }

    /// <summary>
    /// Whether a file carries a valid Authenticode signature that Windows
    /// trusts, and who signed it. Looks only at the file (no revocation
    /// check over the network).
    /// </summary>
    public static (bool Signed, bool Valid, string? Signer) Signature(string path) {
      bool signed = false;
      string? signer = null;
      try {
#pragma warning disable SYSLIB0057 // The signer certificate of an Authenticode file, not a certificate to load.
        using (X509Certificate certificate = X509Certificate.CreateFromSignedFile(path)) {
#pragma warning restore SYSLIB0057
          signed = true;
          signer = SimpleName(certificate.Subject);
        }
      } catch (CryptographicException) {
        return (false, false, null);
      } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException) {
        return (false, false, null);
      }
      return (signed, signed && WinTrust.Verify(path), signer);
    }

    private static string SimpleName(string subject) {
      foreach (string part in subject.Split(','))
        if (part.TrimStart().StartsWith("CN=", StringComparison.OrdinalIgnoreCase))
          return part.Trim().Substring(3).Trim('"');
      return subject;
    }

    private static class WinTrust {

      private static readonly Guid GenericVerifyV2 = new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");

      [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
      private struct FileInfo {
        public uint StructSize;
        public string FilePath;
        public IntPtr File;
        public IntPtr KnownSubject;
      }

      [StructLayout(LayoutKind.Sequential)]
      private struct TrustData {
        public uint StructSize;
        public IntPtr PolicyCallbackData;
        public IntPtr SipClientData;
        public uint UiChoice;
        public uint RevocationChecks;
        public uint UnionChoice;
        public IntPtr FileInfo;
        public uint StateAction;
        public IntPtr StateData;
        public IntPtr UrlReference;
        public uint ProviderFlags;
        public uint UiContext;
        public IntPtr SignatureSettings;
      }

      [DllImport("wintrust.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
      private static extern int WinVerifyTrust(IntPtr window, ref Guid action, ref TrustData data);

      private const uint UiNone = 2;
      private const uint RevokeNone = 0;
      private const uint ChoiceFile = 1;
      private const uint StateVerify = 1;
      private const uint StateClose = 2;
      // Cache only, no network: a revocation check would reach the internet.
      private const uint CacheOnlyUrlRetrieval = 0x1000;

      public static bool Verify(string path) {
        FileInfo file = new FileInfo { StructSize = (uint)Marshal.SizeOf<FileInfo>(), FilePath = path };
        IntPtr filePointer = Marshal.AllocHGlobal(Marshal.SizeOf<FileInfo>());
        try {
          Marshal.StructureToPtr(file, filePointer, false);
          TrustData data = new TrustData {
            StructSize = (uint)Marshal.SizeOf<TrustData>(),
            UiChoice = UiNone,
            RevocationChecks = RevokeNone,
            UnionChoice = ChoiceFile,
            FileInfo = filePointer,
            StateAction = StateVerify,
            ProviderFlags = CacheOnlyUrlRetrieval
          };
          Guid action = GenericVerifyV2;
          int result = WinVerifyTrust(new IntPtr(-1), ref action, ref data);
          data.StateAction = StateClose;
          WinVerifyTrust(new IntPtr(-1), ref action, ref data);
          return result == 0;
        } catch (Exception ex) when (ex is DllNotFoundException || ex is EntryPointNotFoundException) {
          return false;
        } finally {
          Marshal.DestroyStructure<FileInfo>(filePointer);
          Marshal.FreeHGlobal(filePointer);
        }
      }
    }
  }
}
