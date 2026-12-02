# Building from source

How to build, test and publish OHM Bench.

[Back to the README](../README.md)

Requires the [.NET 10 SDK](https://dotnet.microsoft.com/download), feature
band 10.0.4xx: `global.json` pins 10.0.401 and accepts later patches of it, so
every build uses the same compiler.

```bash
dotnet build OpenHardwareMonitor.slnx -c Release
```

```bash
dotnet test tests/OpenHardwareMonitor.Tests/OpenHardwareMonitor.Tests.csproj -c Release
```

Self-contained single-file build. The output goes to `artifacts/publish/win-x64/`;
it runs on a PC without .NET installed and is precompiled (ReadyToRun) and
uncompressed (about 120 MB), so it starts quickly:

```bash
dotnet publish OpenHardwareMonitor.csproj -c Release -p:PublishProfile=SelfContained-win-x64
```

A `SelfContained-win-arm64` profile also exists. It is **experimental and
untested** on ARM hardware.

`tools/SensorDump` is a console tool that prints every detected sensor. It is
useful for bug reports and for checking hardware support without the GUI:

```bash
dotnet run --project tools/SensorDump/SensorDump.csproj -c Release
```

GitHub Actions (`.github/workflows/build.yml`) builds and tests every pull
request and checks it for driver files, and does nothing more for it. A push to
`master` also publishes the x64 build and the installer as a downloadable
workflow artifact. Only a `v*` tag builds ARM64 as well, signs the checksums
and attaches the executable, installer and zipped builds with SHA-256
checksums to a release. Tests that need something the build agent lacks (a
GPU, user rights without administrator, `OHM_STRESS_SMOKE=1`) report as
skipped, never as passed. `packaging/winget` holds
winget manifests for the portable executable; `update-manifest.ps1` fills in a
release's download address and checksum before submission.
