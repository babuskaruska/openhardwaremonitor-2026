/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 Open Hardware Monitor contributors

*/

#nullable enable

using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

namespace OpenHardwareMonitor.Hardware.Integrations {

  /// <summary>
  /// Encrypts secrets such as the MQTT password with Windows DPAPI for the
  /// current user (CryptProtectData), so the settings file holds only a
  /// blob that other users and other computers cannot decrypt. Called
  /// directly through crypt32 to avoid a package for two functions.
  /// </summary>
  public static class SecretProtector {

    private const string Prefix = "dpapi:";
    private const int CRYPTPROTECT_UI_FORBIDDEN = 0x1;
    // Ties the blobs to this purpose, so another program's DPAPI blob cannot
    // be passed off as ours.
    private static readonly byte[] Entropy =
      Encoding.UTF8.GetBytes("OpenHardwareMonitor.Integrations.Secret.v1");

    /// <summary>"dpapi:" followed by base64, or "" for an empty secret.</summary>
    public static string Protect(string? secret) {
      if (string.IsNullOrEmpty(secret))
        return "";
      byte[] plain = Encoding.UTF8.GetBytes(secret);
      try {
        return Prefix + Convert.ToBase64String(Transform(plain, true));
      } finally {
        Array.Clear(plain);
      }
    }

    /// <summary>
    /// The secret, or null when there is none or it cannot be decrypted
    /// (copied from another user or computer, or damaged).
    /// </summary>
    public static string? Unprotect(string? stored) {
      if (string.IsNullOrEmpty(stored) || !stored.StartsWith(Prefix, StringComparison.Ordinal))
        return null;
      try {
        byte[] blob = Convert.FromBase64String(stored.Substring(Prefix.Length));
        byte[] plain = Transform(blob, false);
        try {
          return Encoding.UTF8.GetString(plain);
        } finally {
          Array.Clear(plain);
        }
      } catch (Exception ex) when (ex is FormatException || ex is Win32Exception) {
        return null;
      }
    }

    private static byte[] Transform(byte[] data, bool protect) {
      DataBlob input = default, entropy = default, output = default;
      GCHandle dataHandle = GCHandle.Alloc(data, GCHandleType.Pinned);
      GCHandle entropyHandle = GCHandle.Alloc(Entropy, GCHandleType.Pinned);
      try {
        input.cbData = data.Length;
        input.pbData = dataHandle.AddrOfPinnedObject();
        entropy.cbData = Entropy.Length;
        entropy.pbData = entropyHandle.AddrOfPinnedObject();
        bool ok = protect
          ? CryptProtectData(ref input, null, ref entropy, IntPtr.Zero, IntPtr.Zero,
              CRYPTPROTECT_UI_FORBIDDEN, out output)
          : CryptUnprotectData(ref input, IntPtr.Zero, ref entropy, IntPtr.Zero, IntPtr.Zero,
              CRYPTPROTECT_UI_FORBIDDEN, out output);
        if (!ok)
          throw new Win32Exception(Marshal.GetLastWin32Error());
        byte[] result = new byte[output.cbData];
        Marshal.Copy(output.pbData, result, 0, output.cbData);
        return result;
      } finally {
        dataHandle.Free();
        entropyHandle.Free();
        if (output.pbData != IntPtr.Zero) {
          // Wipe the decrypted copy before handing the memory back.
          for (int i = 0; i < output.cbData; i++)
            Marshal.WriteByte(output.pbData, i, 0);
          LocalFree(output.pbData);
        }
      }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob {
      public int cbData;
      public IntPtr pbData;
    }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptProtectData(ref DataBlob dataIn, string? description,
      ref DataBlob entropy, IntPtr reserved, IntPtr prompt, int flags, out DataBlob dataOut);

    [DllImport("crypt32.dll", SetLastError = true)]
    private static extern bool CryptUnprotectData(ref DataBlob dataIn, IntPtr description,
      ref DataBlob entropy, IntPtr reserved, IntPtr prompt, int flags, out DataBlob dataOut);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr memory);
  }
}
