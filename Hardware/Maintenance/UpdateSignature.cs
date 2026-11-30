/*

  This Source Code Form is subject to the terms of the Mozilla Public
  License, v. 2.0. If a copy of the MPL was not distributed with this
  file, You can obtain one at http://mozilla.org/MPL/2.0/.

  Copyright (C) 2026 OHM Bench contributors

*/

#nullable enable

using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;

namespace OpenHardwareMonitor.Hardware.Maintenance {

  /// <summary>
  /// Checks that a release's checksum list was signed by the OHM Bench
  /// release workflow.
  ///
  /// Format (see docs/code-signing.md and .github/workflows/build.yml): the
  /// release asset "SHA256SUMS.txt.sig" holds one line of base64 text, the
  /// ECDSA P-256 signature over SHA-256 of the exact bytes of
  /// "SHA256SUMS.txt", DER-encoded (RFC 3279 Ecdsa-Sig-Value, .NET
  /// <see cref="DSASignatureFormat.Rfc3279DerSequence"/>). The private key is
  /// only in the GitHub Actions secret UPDATE_SIGNING_KEY.
  ///
  /// The public keys are an array so the key can be rotated: a release made
  /// while two keys are trusted is accepted with either, and a later release
  /// drops the old one.
  /// </summary>
  public static class UpdateSignature {

    public const string SignatureName = UpdateInstaller.ChecksumsName + ".sig";

    /// <summary>The message Settings › Updates shows when a signature is missing or wrong.</summary>
    public const string NotSignedMessage = "The update is not signed by OHM Bench. It was not installed.";

    /// <summary>ECDSA P-256 public keys, SubjectPublicKeyInfo, base64.</summary>
    public static readonly IReadOnlyList<string> TrustedPublicKeys = new[] {
      // 2026-11-30, the first key.
      "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEpmsi1+DWPaXTRJ/OOrSljQpcuz1klcrc4EEndD2LmvQL3dwCUBuq3gmYJBgOnxg1r/OHmc+8p99KX50sx9o/DQ=="
    };

    /// <summary>
    /// The last version that may be installed without a signature. 1.0.0 has
    /// no key and checks 1.0.1 by its checksums alone; every later release
    /// must be signed.
    /// </summary>
    public static readonly SemanticVersion LastUnsignedVersion = new SemanticVersion(1, 0, 1);

    // A DER P-256 signature is at most 72 bytes, 96 characters of base64.
    private const int MaxSignatureText = 512;

    /// <summary>True when <paramref name="version"/> may only be installed with a valid signature.</summary>
    public static bool IsRequired(SemanticVersion version) {
      if (version == null)
        throw new ArgumentNullException(nameof(version));
      return version.CompareTo(LastUnsignedVersion) > 0;
    }

    /// <summary>
    /// True when <paramref name="signatureText"/> (the .sig file's content)
    /// is a valid signature of <paramref name="data"/> by one of
    /// <paramref name="publicKeys"/>. Never throws for bad input.
    /// </summary>
    public static bool Verify(byte[] data, byte[]? signatureText, IReadOnlyList<string> publicKeys) {
      if (data == null || signatureText == null || publicKeys == null ||
        signatureText.Length == 0 || signatureText.Length > MaxSignatureText)
        return false;
      byte[] signature;
      try {
        string text = Encoding.ASCII.GetString(signatureText).Trim().TrimStart((char)0xFEFF).Trim();
        signature = Convert.FromBase64String(text);
      } catch (FormatException) {
        return false;
      }
      foreach (string key in publicKeys) {
        try {
          using (ECDsa ecdsa = ECDsa.Create()) {
            ecdsa.ImportSubjectPublicKeyInfo(Convert.FromBase64String(key), out _);
            if (ecdsa.KeySize != 256)
              continue;
            if (ecdsa.VerifyData(data, signature, HashAlgorithmName.SHA256,
              DSASignatureFormat.Rfc3279DerSequence))
              return true;
          }
        } catch (CryptographicException) {
          // A malformed key or signature: try the next key.
        } catch (FormatException) {
        }
      }
      return false;
    }
  }

  /// <summary>The release's signature is missing or does not match a trusted key.</summary>
  public sealed class UpdateSignatureException : UpdateInstallException {
    public UpdateSignatureException() : base(UpdateSignature.NotSignedMessage) { }
  }
}
