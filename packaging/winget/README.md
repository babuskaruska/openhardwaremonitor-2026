# winget package

These are the manifests for publishing OHM Bench to the
[Windows Package Manager](https://learn.microsoft.com/windows/package-manager/)
as `babuskaruska.OHMBench`. They are prepared here and have
**not** been submitted.

```
manifests/b/babuskaruska/OHMBench/<version>/
  babuskaruska.OHMBench.yaml               version manifest
  babuskaruska.OHMBench.installer.yaml     installer: portable x64 exe
  babuskaruska.OHMBench.locale.en-US.yaml  name, description, licence
```

The folder layout matches the
[winget-pkgs](https://github.com/microsoft/winget-pkgs) repository, so a
version folder can be copied there unchanged.

The package installs `OHMBench.exe` (`OpenHardwareMonitor.exe` up to 1.1.2) from the GitHub release as a
*portable* app: winget copies the executable and adds the command
`ohmbench` to the path. There is no installer, and uninstalling
removes the file. Settings, logs and crash reports in
`%LOCALAPPDATA%\OHMBench` stay.

## 1. Fill in the hash

The 1.1.2 manifests are complete: the hash of `OpenHardwareMonitor.exe`
comes from the v1.1.2 release (GitHub reports it as the asset's
`sha256` digest, and it matches `SHA256SUMS.txt`).

For a later release, after the release workflow has published it, run from
this folder:

```powershell
./update-manifest.ps1 -Version 1.1.2
```

The script downloads that release's `SHA256SUMS.txt` (not the executable),
takes the hash of `OHMBench.exe` and writes it into the manifest.
For a new version, for example `-Version 1.1.2`, it copies the newest
existing version folder and updates the version, download URL, hash and
release notes link. Check the description and tags by hand if the release
changed what the app does.

## 2. Validate

With winget installed (it ships with Windows 10 and 11 as App Installer):

```powershell
winget validate --manifest manifests\b\babuskaruska\OHMBench\1.1.2
```

To try the package locally before submitting, allow local manifests once
(this needs an administrator terminal) and install from the folder:

```powershell
winget settings --enable LocalManifestFiles
winget install --manifest manifests\b\babuskaruska\OHMBench\1.1.2
ohmbench
winget uninstall babuskaruska.OHMBench
```

The application asks for administrator permission when it starts, and
SmartScreen may warn because the executable is not code-signed. Both are
expected.

## 3. Submit

The simplest way is [wingetcreate](https://github.com/microsoft/winget-create)
(`winget install Microsoft.WingetCreate`). It forks winget-pkgs and opens the
pull request with a GitHub token that has the `public_repo` scope:

```powershell
wingetcreate submit --token <github-token> manifests\b\babuskaruska\OHMBench\1.1.2
```

Alternatively, copy the version folder to the same path in a fork of
`microsoft/winget-pkgs` and open a pull request yourself.

A bot validates the pull request and installs the package in a sandbox; a
moderator then merges it. For later releases, either run
`update-manifest.ps1` and submit again, or let wingetcreate update the
published package directly:

```powershell
wingetcreate update babuskaruska.OHMBench --version 1.1.2 --urls https://github.com/babuskaruska/openhardwaremonitor-2026/releases/download/v1.1.2/OpenHardwareMonitor.exe --submit --token <github-token>
```
