# Signing OHM Bench releases

Two different signatures protect a release:

1. **The update signature** (in use since 1.0.1): the release workflow signs
   the checksum list, and the application refuses an update whose checksum
   list is not signed by the OHM Bench key.
2. **Authenticode code signing** (not yet): a certificate, so Windows and
   SmartScreen can see who published `OHMBench.exe`. The
   [SignPath Foundation](https://signpath.org) open-source programme declined
   the first application in December 2026 because the project is not yet
   widely known (stars, forks, articles, discussions); it can be made again
   once it is. A paid certificate is the other way.

## 1. The update signature

### Format

| | |
|---|---|
| Signed file | `SHA256SUMS.txt`, exactly the bytes published in the release |
| Algorithm | ECDSA on the NIST P-256 curve, SHA-256 |
| Signature encoding | DER (RFC 3279 `Ecdsa-Sig-Value`; .NET `DSASignatureFormat.Rfc3279DerSequence`), then base64, one line, ending in a line feed |
| Signature file | `SHA256SUMS.txt.sig`, a release asset next to `SHA256SUMS.txt` |
| Private key | GitHub Actions secret `UPDATE_SIGNING_KEY`: PKCS#8, base64 |
| Public keys | `UpdateSignature.TrustedPublicKeys` in `Hardware/Maintenance/UpdateSignature.cs`: SubjectPublicKeyInfo, base64 |

The `Sign checksums` step in `.github/workflows/build.yml` runs only for a
`v*` tag. It fails the build when the secret is missing, when the key is not
P-256, when its public half is not in `TrustedPublicKeys`, or when the new
signature does not verify. The release job refuses to publish without
`SHA256SUMS.txt.sig`.

### What the application does

Before installing (Settings › Updates › Install, and automatic updates):

1. It reads the release from the GitHub API of `babuskaruska/ohm-bench`
   or, if that answers 404, of the name up to 1.1.2,
   `babuskaruska/openhardwaremonitor-2026` (following GitHub's redirect). Asset
   addresses must be `https://github.com/<one of those two>/releases/download/…`.
2. It downloads `SHA256SUMS.txt` and `SHA256SUMS.txt.sig` and verifies the
   signature against every trusted public key.
3. A release **newer than 1.0.1** without a valid signature is not installed.
   Settings › Updates says "The update is not signed by OHM Bench. It was not
   installed." and the application log has a line. A signature that is
   present but wrong is refused for any version.
4. It downloads `OHMBench.exe` and compares its SHA-256 with the
   line in `SHA256SUMS.txt`, as before.

1.0.0 has no key and installs 1.0.1 by its checksum alone; that is why 1.0.1
itself may be unsigned. Every later version must be signed.

### Checking a release by hand

```powershell
$key = [Convert]::FromBase64String("MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEpmsi1+DWPaXTRJ/OOrSljQpcuz1klcrc4EEndD2LmvQL3dwCUBuq3gmYJBgOnxg1r/OHmc+8p99KX50sx9o/DQ==")
$ecdsa = [System.Security.Cryptography.ECDsa]::Create()
$read = 0; $ecdsa.ImportSubjectPublicKeyInfo($key, [ref]$read)
$sums = [IO.File]::ReadAllBytes("SHA256SUMS.txt")
$sig = [Convert]::FromBase64String((Get-Content SHA256SUMS.txt.sig -Raw).Trim())
$ecdsa.VerifyData($sums, $sig, "SHA256", "Rfc3279DerSequence")   # True
```

Then compare `Get-FileHash OHMBench.exe` with its line in
`SHA256SUMS.txt`.

### Rotating the key

1. Make a new P-256 key outside the repository; keep the private key offline
   as well as in the secret.
2. Release N: add the new public key to `TrustedPublicKeys` next to the old
   one; still sign with the old key.
3. Release N+1: put the new private key in `UPDATE_SIGNING_KEY`. Clients on
   N accept it.
4. A later release removes the old public key.

If the private key is lost, clients cannot be moved to a new key by an
update: users would have to download the new version by hand once.

## 2. Authenticode through the SignPath Foundation

**Status:** the first application (December 2026) was declined for lack of
public visibility, not for anything in the project. Apply again when OHM Bench
has outside users and is discussed elsewhere; the steps below stay valid.

The SignPath Foundation signs releases of open-source projects for free,
with a certificate issued to the Foundation, if the build runs in a public CI
system from the public repository. Check the current conditions at
<https://signpath.org> before applying; at the time of writing they include
an OSI-approved licence, no proprietary components, a released and
maintained project, two-factor authentication for the team, and a code
signing policy shown on the project page.

### What the owner does

1. Apply at <https://signpath.org/apply> with:
   - **Repository:** https://github.com/babuskaruska/ohm-bench (called
     openhardwaremonitor-2026 up to 1.1.2; GitHub forwards the old address)
   - **Project name:** OHM Bench (formerly Open Hardware Monitor 2026)
   - **Description:** "Free, open-source hardware monitor, stress test and
     energy cost tool for Windows. A modernised fork of Open Hardware Monitor
     0.9.6 for .NET 10 that ships no kernel driver; it reads sensors, controls
     fans and RGB lighting, runs stability tests and estimates what the PC
     costs to run."
   - **Licence:** MPL-2.0
   - **Build:** GitHub Actions, `.github/workflows/build.yml`, on `v*` tags;
     one self-contained `OHMBench.exe` (win-x64), plus an
     experimental win-arm64 build
   - **Team:** babuskaruska (author, reviewer and approver)
2. Turn on two-factor authentication on GitHub if it is not on already.
3. Add a code signing policy to the README once approved, in the words
   SignPath asks for (for example "Free code signing provided by SignPath.io,
   certificate by SignPath Foundation"), with who approves releases and a
   privacy note (the update check is the only connection made by default).
4. In SignPath, create the project `ohm-bench`, the signing policy
   `release-signing` and the artifact configuration `exe` below, connect the
   GitHub repository (the SignPath GitHub App) and create a CI user token.
5. In the repository: secret `SIGNPATH_API_TOKEN` and variable
   `SIGNPATH_ORGANIZATION_ID`.
6. Uncomment the steps below in `build.yml`, run a test tag, check the
   result, then update the "Not code-signed yet" text in Trust and privacy,
   the README and SECURITY.md.

Artifact configuration `exe` (the uploaded artifact is a ZIP holding the
executable):

```xml
<artifact-configuration xmlns="http://signpath.io/artifact-configuration/v1">
  <zip-file>
    <pe-file path="OHMBench.exe">
      <authenticode-sign />
    </pe-file>
  </zip-file>
</artifact-configuration>
```

### Prepared workflow steps (not enabled)

Signing changes the executable, so these steps belong in the `build` job
after "Publish win-x64" and before "Package": the checksums and their
signature must be made from the signed file.

```yaml
      # ---- Authenticode through SignPath (not enabled; see docs/code-signing.md) ----
      # - name: Upload the unsigned executable for signing
      #   id: unsigned
      #   if: startsWith(github.ref, 'refs/tags/v')
      #   uses: actions/upload-artifact@cf430e030ddbb5b0abf93d22962f4752f3646cd9 # v7.0.2
      #   with:
      #     name: unsigned-win-x64
      #     path: artifacts/publish/win-x64/OHMBench.exe
      #     if-no-files-found: error
      #
      # - name: Sign with SignPath
      #   if: startsWith(github.ref, 'refs/tags/v')
      #   uses: signpath/github-action-submit-signing-request@a2c5b60d9c75f073142b653c354b632eedce097b # v3.2
      #   with:
      #     connector-url: https://app.signpath.io/Api
      #     api-token: ${{ secrets.SIGNPATH_API_TOKEN }}
      #     organization-id: ${{ vars.SIGNPATH_ORGANIZATION_ID }}
      #     project-slug: ohm-bench
      #     signing-policy-slug: release-signing
      #     artifact-configuration-slug: exe
      #     github-artifact-id: ${{ steps.unsigned.outputs.artifact-id }}
      #     wait-for-completion: true
      #     output-artifact-directory: artifacts/signed/win-x64
      #
      # - name: Use the signed executable
      #   if: startsWith(github.ref, 'refs/tags/v')
      #   shell: pwsh
      #   run: |
      #     $signed = "artifacts/signed/win-x64/OHMBench.exe"
      #     $status = (Get-AuthenticodeSignature $signed).Status
      #     if ($status -ne 'Valid') { Write-Error "The signed executable is not valid: $status"; exit 1 }
      #     Copy-Item $signed artifacts/publish/win-x64/OHMBench.exe -Force
```

The action names and inputs are those of
`signpath/github-action-submit-signing-request` v3.2; compare them with
SignPath's documentation when enabling. The experimental arm64 build can get
the same steps later. The release asset keeps the name
`OHMBench.exe`.
